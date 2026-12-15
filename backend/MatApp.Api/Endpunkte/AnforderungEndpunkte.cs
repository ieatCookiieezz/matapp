using System.Security.Claims;
using System.Security.Cryptography;
using MatApp.Api.Daten;
using MatApp.Api.Dienste;
using MatApp.Api.Sicherheit;
using Microsoft.EntityFrameworkCore;
using static MatApp.Api.Daten.StatusWerte;

namespace MatApp.Api.Endpunkte;

public record PositionEingabe(uint? ArtikelId, string? Freitext, decimal Menge);
public record AnforderungEingabe(
    uint? ProjektId, DateOnly? BenoetigtBis, string? Dringlichkeit, string? Bemerkung,
    DateTime? ErstelltAm, uint? AngefordertVon, uint? Version, List<PositionEingabe>? Positionen);
public record GepacktEingabe(uint PositionId, decimal Menge);
public record StatusEingabe(string NeuerStatus, uint Version, string? Kommentar, uint? ProjektId, List<GepacktEingabe>? Gepackt);
public record NachrichtEingabe(string Text);

public static class AnforderungEndpunkte
{
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/anforderungen").WithTags("Anforderungen")
            .RequireAuthorization(p => p.RequireRole(Rollen.Monteur, Rollen.Buero, Rollen.GF, Rollen.Lager));

        g.MapGet("", Liste).WithSummary("Liste, gefiltert nach Rolle (Monteur nur eigene)");
        g.MapGet("/{id:guid}", Detail).WithSummary("Detail mit Positionen, Fotos, Verlauf, Nachrichten");
        g.MapPut("/{id:guid}", Speichern).WithSummary("Anlegen oder ändern mit der UUID der App (idempotent)");
        g.MapPost("/{id:guid}/status", StatusWechsel).WithSummary("Statuswechsel mit Version und Kommentar");
        g.MapPost("/{id:guid}/nachrichten", NachrichtSenden).WithSummary("Rückfrage oder Antwort");
        g.MapPost("/{id:guid}/fotos", FotoHochladen).WithSummary("Foto hochladen (multipart), Prüfsumme SHA-256")
            .DisableAntiforgery();

        api.MapGet("/fotos/{id:guid}", FotoLaden).WithTags("Anforderungen")
            .WithSummary("Fotodatei (nur wenn die Anforderung sichtbar ist)")
            .RequireAuthorization(p => p.RequireRole(Rollen.Monteur, Rollen.Buero, Rollen.GF, Rollen.Lager));
    }

    // -----------------------------------------------------------------
    // Sichtbarkeit je Rolle (A2 Kap. 4.1). Fremde → 404 statt 403 (Kap. 4.2)
    // -----------------------------------------------------------------
    public static IQueryable<Anforderung> Sichtbar(IQueryable<Anforderung> q, ClaimsPrincipal u)
    {
        if (u.HatRolle(Rollen.Buero, Rollen.GF) && !u.IstPinSitzung()) return q;
        var ich = u.BenutzerId();
        // Monteur sieht nur eigene – auch am Wandhandy per PIN (dort trägt das Token nur Monteur/Lager)
        var monteur = u.HatRolle(Rollen.Monteur);
        var lager = u.HatRolle(Rollen.Lager);
        return q.Where(a => (monteur && a.AngefordertVon == ich)
                         || (lager && (a.Status == Freigegeben || a.Status == Gepackt)));
    }

    private static bool PreiseSichtbar(ClaimsPrincipal u) => u.HatRolle(Rollen.Buero, Rollen.GF) && !u.IstPinSitzung();

    private static async Task<IResult> Liste(MatAppDb db, ClaimsPrincipal u,
        string? status, uint? projekt, string? suche, bool? offen)
    {
        var q = Sichtbar(db.Anforderung.AsNoTracking(), u);
        if (!string.IsNullOrEmpty(status))
        {
            var liste = status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => s.ToUpperInvariant()).ToList();
            q = q.Where(a => liste.Contains(a.Status));
        }
        if (offen == true) q = q.Where(a => a.Status != Abgeschlossen && a.Status != Storniert && a.Status != Abgelehnt);
        if (projekt is { } p) q = q.Where(a => a.ProjektId == p);
        if (!string.IsNullOrWhiteSpace(suche))
        {
            var s = suche.Trim();
            q = uint.TryParse(s, out var nr)
                ? q.Where(a => a.AnforderungNr == nr)
                : q.Where(a => a.Anforderer!.Anzeigename.Contains(s) || a.Projekt!.ProjektNr.Contains(s)
                            || a.Projekt!.BaustelleOrt.Contains(s) || (a.Bemerkung != null && a.Bemerkung.Contains(s)));
        }

        var heute = DateOnly.FromDateTime(DateTime.Today);
        var daten = await q
            .OrderByDescending(a => a.Dringlichkeit == "EILIG" && (a.Status == Angefordert || a.Status == Freigegeben))
            .ThenByDescending(a => a.EingegangenAm)
            .Take(500)
            .Select(a => new
            {
                a.Id, Nr = a.AnforderungNr, a.Status, a.Dringlichkeit,
                Projekt = a.Projekt == null ? null : new { a.Projekt.Id, a.Projekt.ProjektNr, a.Projekt.Bezeichnung, a.Projekt.BaustelleOrt },
                Anforderer = a.Anforderer!.Anzeigename,
                ErfasstVon = a.Erfasser == null ? null : a.Erfasser.Anzeigename,
                a.ErstelltAm, a.EingegangenAm, a.BenoetigtBis, a.Bemerkung, a.Version,
                Positionen = a.Positionen.Count,
                // Kurztext für die Karte in der App (»OSB-Platte, Schrauben«). Kein Take() hier:
                // MariaDB kennt kein OUTER APPLY – die App zeigt die ersten drei.
                Artikel = a.Positionen.OrderBy(p => p.PositionNr).Select(p => p.Artikel == null ? p.Freitext : p.Artikel.Bezeichnung).ToList(),
                UebernommenVon = a.Uebernehmer == null ? null : a.Uebernehmer.Anzeigename,
                Fotos = a.Fotos.Count,
                Ueberfaellig = a.BenoetigtBis < heute && (a.Status == Angefordert || a.Status == Rueckfrage || a.Status == Freigegeben || a.Status == Gepackt),
                LetzteAenderung = a.Historie.Max(h => (DateTime?)h.GeaendertAm),
            })
            .ToListAsync();
        return Results.Ok(daten);
    }

    public static async Task<object?> DetailLaden(MatAppDb db, ClaimsPrincipal u, Guid id)
    {
        var preise = PreiseSichtbar(u);
        return await Sichtbar(db.Anforderung.AsNoTracking(), u)
            .Where(a => a.Id == id)
            .Select(a => new
            {
                a.Id, Nr = a.AnforderungNr, a.Status, a.Dringlichkeit, a.Version,
                Projekt = a.Projekt == null ? null : new
                {
                    a.Projekt.Id, a.Projekt.ProjektNr, a.Projekt.Bezeichnung, a.Projekt.BaustelleOrt,
                    Kostenstelle = a.Projekt.Kostenstelle!.Nummer + " " + a.Projekt.Kostenstelle.Bezeichnung,
                },
                Anforderer = new { Id = a.AngefordertVon, Name = a.Anforderer!.Anzeigename },
                ErfasstVon = a.Erfasser == null ? null : a.Erfasser.Anzeigename,
                a.ErstelltAm, a.EingegangenAm, a.BenoetigtBis, a.Bemerkung,
                FreigegebenVon = a.Freigeber == null ? null : a.Freigeber.Anzeigename,
                a.FreigegebenAm, a.Begruendung,
                UebernommenVon = a.Uebernehmer == null ? null : a.Uebernehmer.Anzeigename, a.UebernommenAm,
                Positionen = a.Positionen.OrderBy(p => p.PositionNr).Select(p => new
                {
                    p.Id, Nr = p.PositionNr, p.ArtikelId,
                    ArtikelNr = p.Artikel == null ? null : p.Artikel.ArtikelNr,
                    Bezeichnung = p.Artikel == null ? p.Freitext : p.Artikel.Bezeichnung,
                    IstFreitext = p.ArtikelId == null,
                    p.Menge, p.MengeGepackt,
                    Einheit = p.Artikel == null ? "" : p.Artikel.Einheit,
                    Lagerort = p.Artikel == null || p.Artikel.Lagerort == null ? null : p.Artikel.Lagerort.Bezeichnung,
                    Einzelpreis = preise && p.Artikel != null ? p.Artikel.Einzelpreis : null,
                }).ToList(),
                Fotos = a.Fotos.OrderBy(f => f.AufgenommenAm).Select(f => new
                {
                    f.Id, f.AufgenommenAm, f.GroesseBytes, Url = "/api/v1/fotos/" + f.Id,
                }).ToList(),
                Verlauf = a.Historie.OrderBy(h => h.GeaendertAm).ThenBy(h => h.Id).Select(h => new
                {
                    h.AlterStatus, h.NeuerStatus, Von = h.Benutzer!.Anzeigename,
                    Geraet = h.Geraet == null ? null : h.Geraet.Bezeichnung, h.GeaendertAm, h.Kommentar,
                }).ToList(),
                Nachrichten = a.Nachrichten.OrderBy(n => n.ErstelltAm).ThenBy(n => n.Id).Select(n => new
                {
                    n.Id, Von = n.Verfasser!.Anzeigename, VonId = n.VerfasserId, n.Text, n.ErstelltAm,
                }).ToList(),
            })
            .FirstOrDefaultAsync();
    }

    private static async Task<IResult> Detail(MatAppDb db, ClaimsPrincipal u, Guid id)
    {
        var d = await DetailLaden(db, u, id);
        return d is null ? Fehler.NichtGefunden("Anforderung nicht gefunden.") : Results.Ok(d);
    }

    // -----------------------------------------------------------------
    // PUT: anlegen (neue UUID) oder ändern (mit Version)
    // -----------------------------------------------------------------
    private static async Task<IResult> Speichern(MatAppDb db, ClaimsPrincipal u, Guid id, AnforderungEingabe e)
    {
        if (u.IstPinSitzung() && !u.HatRolle(Rollen.Monteur)) return Fehler.Verboten("Am Wandhandy erfassen nur Monteure Anforderungen.");
        var ich = u.BenutzerId();
        var istBuero = u.HatRolle(Rollen.Buero);
        var istMonteur = u.HatRolle(Rollen.Monteur);

        var a = await db.Anforderung.Include(x => x.Positionen).FirstOrDefaultAsync(x => x.Id == id);

        if (a is not null)
        {
            // Sichtbarkeit wie beim Lesen
            if (!await Sichtbar(db.Anforderung, u).AnyAsync(x => x.Id == id))
                return Fehler.NichtGefunden("Anforderung nicht gefunden.");

            // Ohne Version = erneutes Senden derselben Anforderung → nichts doppelt anlegen (UA13)
            if (e.Version is null) return Results.Ok(await DetailLaden(db, u, id));

            if (!(istBuero || (istMonteur && a.AngefordertVon == ich)))
                return Fehler.Verboten("Nur der Monteur selbst oder das Büro darf ändern.");
            if (!StatusRegeln.InhaltAenderbar(a.Status))
                return Fehler.Konflikt($"Bereits {StatusRegeln.Text(a.Status).ToLower()} – Änderung bitte als Rückfrage.", "NICHT_AENDERBAR");
            if (e.Version != a.Version)
                return Fehler.Konflikt("Die Anforderung wurde inzwischen geändert. Bitte neu laden.", "VERSION");
        }
        else
        {
            if (!(istMonteur || istBuero))
                return Fehler.Verboten("Anforderungen legen nur Monteure oder das Büro (für einen Monteur) an.");
        }

        // --- Eingaben prüfen (Fehlermeldung sagt, was fehlt – UA11) ---
        var pos = e.Positionen ?? new();
        if (pos.Count == 0) return Fehler.Eingabe("Mindestens eine Position angeben.");
        if (pos.Count > 50) return Fehler.Eingabe("Höchstens 50 Positionen je Anforderung.");
        var artikelIds = pos.Where(p => p.ArtikelId is not null).Select(p => p.ArtikelId!.Value).Distinct().ToList();
        var vorhandeneArtikel = await db.Artikel.Where(x => artikelIds.Contains(x.Id) && x.Aktiv).Select(x => x.Id).ToListAsync();
        for (var i = 0; i < pos.Count; i++)
        {
            var p = pos[i];
            if (p.Menge <= 0 || p.Menge > 99999) return Fehler.Eingabe($"Position {i + 1}: Menge muss größer als 0 sein.");
            if (p.ArtikelId is { } aid && !vorhandeneArtikel.Contains(aid)) return Fehler.Eingabe($"Position {i + 1}: Artikel unbekannt oder nicht mehr aktiv.");
            if (p.ArtikelId is null && string.IsNullOrWhiteSpace(p.Freitext)) return Fehler.Eingabe($"Position {i + 1}: Artikel wählen oder Freitext eintragen.");
            if (p.Freitext?.Length > 200) return Fehler.Eingabe($"Position {i + 1}: Freitext höchstens 200 Zeichen.");
        }
        var dringlichkeit = (e.Dringlichkeit ?? "NORMAL").ToUpperInvariant();
        if (dringlichkeit is not ("NORMAL" or "EILIG")) return Fehler.Eingabe("Dringlichkeit ist NORMAL oder EILIG.");
        if (e.Bemerkung?.Length > 500) return Fehler.Eingabe("Bemerkung höchstens 500 Zeichen.");
        if (e.ProjektId is { } pid && !await db.Projekt.AnyAsync(x => x.Id == pid && x.Aktiv))
            return Fehler.Eingabe("Projekt unbekannt oder abgeschlossen.");

        if (a is null)
        {
            // --- Neu anlegen ---
            uint fuer = ich;
            uint? erfasst = null;
            if (!istMonteur || (istBuero && e.AngefordertVon is not null && e.AngefordertVon != ich))
            {
                // Büro erfasst für einen Monteur (z. B. nach Anruf)
                if (e.AngefordertVon is not { } m) return Fehler.Eingabe("Bitte den Monteur auswählen, für den erfasst wird.");
                var istMonteurKonto = await db.BenutzerRolle.AnyAsync(r => r.BenutzerId == m && r.Rolle!.Name == Rollen.Monteur);
                if (!istMonteurKonto) return Fehler.Eingabe("Die gewählte Person hat keine Rolle Monteur.");
                fuer = m;
                erfasst = ich;
            }
            var jetzt = DateTime.Now;
            var erstellt = e.ErstelltAm?.ToLocalTime() ?? jetzt;
            if (erstellt > jetzt.AddMinutes(5)) erstellt = jetzt;

            a = new Anforderung
            {
                Id = id, ProjektId = e.ProjektId, AngefordertVon = fuer, ErfasstVon = erfasst,
                ErstelltAm = erstellt, EingegangenAm = jetzt, BenoetigtBis = e.BenoetigtBis,
                Dringlichkeit = dringlichkeit, Bemerkung = Leer(e.Bemerkung), Status = Angefordert, Version = 1,
            };
            byte nr = 1;
            foreach (var p in pos)
                a.Positionen.Add(new AnforderungPosition { PositionNr = nr++, ArtikelId = p.ArtikelId, Freitext = p.ArtikelId is null ? p.Freitext!.Trim() : null, Menge = p.Menge });
            db.Anforderung.Add(a);
            db.StatusHistorie.Add(new StatusHistorie
            {
                AnforderungId = id, AlterStatus = null, NeuerStatus = Angefordert, GeaendertVon = ich,
                GeraetId = u.GeraetId(), GeaendertAm = jetzt, Kommentar = erfasst is null ? null : "vom Büro erfasst",
            });
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                // Zwei gleichzeitige Sendeversuche derselben UUID: der zweite liefert einfach den Stand
                db.ChangeTracker.Clear();
                if (!await db.Anforderung.AsNoTracking().AnyAsync(x => x.Id == id)) throw;
                return Results.Ok(await DetailLaden(db, u, id));
            }
            return Results.Created($"/api/v1/anforderungen/{id}", await DetailLaden(db, u, id));
        }

        // --- Ändern (Positionen ersetzen, Version hochzählen) ---
        if (e.ProjektId is not null || istBuero) a.ProjektId = e.ProjektId ?? a.ProjektId;
        a.BenoetigtBis = e.BenoetigtBis;
        a.Dringlichkeit = dringlichkeit;
        a.Bemerkung = Leer(e.Bemerkung);
        db.AnforderungPosition.RemoveRange(a.Positionen);
        await db.SaveChangesAsync();   // erst löschen, damit (anforderung_id, position_nr) frei wird
        byte n = 1;
        foreach (var p in pos)
            db.AnforderungPosition.Add(new AnforderungPosition { AnforderungId = id, PositionNr = n++, ArtikelId = p.ArtikelId, Freitext = p.ArtikelId is null ? p.Freitext!.Trim() : null, Menge = p.Menge });
        a.Version++;
        db.StatusHistorie.Add(new StatusHistorie
        {
            AnforderungId = id, AlterStatus = a.Status, NeuerStatus = a.Status, GeaendertVon = ich,
            GeraetId = u.GeraetId(), GeaendertAm = DateTime.Now, Kommentar = "Inhalt geändert",
        });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Fehler.Konflikt("Die Anforderung wurde inzwischen geändert. Bitte neu laden.", "VERSION"); }
        return Results.Ok(await DetailLaden(db, u, id));
    }

    // -----------------------------------------------------------------
    // Statuswechsel
    // -----------------------------------------------------------------
    private static async Task<IResult> StatusWechsel(MatAppDb db, ClaimsPrincipal u, Guid id, StatusEingabe e)
    {
        var a = await Sichtbar(db.Anforderung, u).Include(x => x.Positionen).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return Fehler.NichtGefunden("Anforderung nicht gefunden.");
        var neu = (e.NeuerStatus ?? "").Trim().ToUpperInvariant();
        var kommentar = Leer(e.Kommentar);
        if (kommentar?.Length > 500) return Fehler.Eingabe("Kommentar höchstens 500 Zeichen.");

        // Büro ordnet das Projekt beim Freigeben zu (US08)
        if (e.ProjektId is { } pid && u.HatRolle(Rollen.Buero, Rollen.GF) && StatusRegeln.InhaltAenderbar(a.Status))
        {
            if (!await db.Projekt.AnyAsync(x => x.Id == pid && x.Aktiv)) return Fehler.Eingabe("Projekt unbekannt oder abgeschlossen.");
            a.ProjektId = pid;
        }

        if (StatusRegeln.Pruefen(u, a, neu, kommentar) is { } fehler) return fehler;
        if (e.Version != a.Version) return Fehler.Konflikt("Die Anforderung wurde inzwischen geändert. Bitte neu laden.", "VERSION");

        var ich = u.BenutzerId();
        var jetzt = DateTime.Now;
        var alt = a.Status;
        a.Status = neu;
        a.Version++;

        switch (neu)
        {
            case Freigegeben:
                a.FreigegebenVon = ich;
                a.FreigegebenAm = jetzt;
                break;
            case Abgelehnt or Storniert:
                a.Begruendung = kommentar;
                break;
            case Rueckfrage:
                db.Nachricht.Add(new Nachricht { AnforderungId = id, VerfasserId = ich, Text = kommentar!, ErstelltAm = jetzt });
                break;
            case Gepackt:
                // gepackte Menge je Position (Teillieferung möglich, O21); Abgang im Lager buchen
                foreach (var p in a.Positionen)
                {
                    var angabe = e.Gepackt?.FirstOrDefault(x => x.PositionId == p.Id);
                    var menge = angabe?.Menge ?? p.Menge;
                    if (menge < 0 || menge > p.Menge * 10) return Fehler.Eingabe($"Position {p.PositionNr}: gepackte Menge ungültig.");
                    p.MengeGepackt = menge;
                    if (p.ArtikelId is { } aid && menge > 0)
                        db.Lagerbewegung.Add(new Lagerbewegung { ArtikelId = aid, PositionId = p.Id, Art = "ABGANG", Menge = -menge, GebuchtVon = ich, GebuchtAm = jetzt });
                }
                break;
        }

        db.StatusHistorie.Add(new StatusHistorie
        {
            AnforderungId = id, AlterStatus = alt, NeuerStatus = neu, GeaendertVon = ich,
            GeraetId = u.GeraetId(), GeaendertAm = jetzt, Kommentar = kommentar,
        });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Fehler.Konflikt("Die Anforderung wurde inzwischen geändert. Bitte neu laden.", "VERSION"); }

        // Lager sieht nach "Geliefert" die Anforderung nicht mehr → kurze Antwort
        var d = await DetailLaden(db, u, id);
        return Results.Ok(d ?? new { id, status = neu, version = a.Version });
    }

    // -----------------------------------------------------------------
    // Nachrichten (Rückfrage / Antwort statt WhatsApp)
    // -----------------------------------------------------------------
    private static async Task<IResult> NachrichtSenden(MatAppDb db, ClaimsPrincipal u, Guid id, NachrichtEingabe e)
    {
        if (!u.HatRolle(Rollen.Monteur, Rollen.Buero, Rollen.GF))
            return Fehler.Verboten("Nachrichten schreiben Monteur und Büro.");
        var a = await Sichtbar(db.Anforderung, u).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return Fehler.NichtGefunden("Anforderung nicht gefunden.");
        var text = Leer(e.Text);
        if (text is null) return Fehler.Eingabe("Bitte einen Text eingeben.");
        if (text.Length > 1000) return Fehler.Eingabe("Nachricht höchstens 1000 Zeichen.");

        var ich = u.BenutzerId();
        var jetzt = DateTime.Now;
        db.Nachricht.Add(new Nachricht { AnforderungId = id, VerfasserId = ich, Text = text, ErstelltAm = jetzt });

        // Antwort des Monteurs auf eine Rückfrage setzt den Status zurück (US13)
        if (a.Status == Rueckfrage && a.AngefordertVon == ich)
        {
            a.Status = Angefordert;
            a.Version++;
            db.StatusHistorie.Add(new StatusHistorie
            {
                AnforderungId = id, AlterStatus = Rueckfrage, NeuerStatus = Angefordert, GeaendertVon = ich,
                GeraetId = u.GeraetId(), GeaendertAm = jetzt, Kommentar = "Rückfrage beantwortet",
            });
        }
        await db.SaveChangesAsync();
        return Results.Ok(await DetailLaden(db, u, id));
    }

    // -----------------------------------------------------------------
    // Fotos: Datei in C:\MatApp\fotos, in der DB nur Pfad + SHA-256 (A25)
    // -----------------------------------------------------------------
    private const long MaxFotoBytes = 8 * 1024 * 1024;

    private static async Task<IResult> FotoHochladen(MatAppDb db, ClaimsPrincipal u, Guid id, HttpRequest req, IConfiguration cfg)
    {
        if (!u.HatRolle(Rollen.Monteur, Rollen.Buero)) return Fehler.Verboten("Fotos hängt der Monteur an.");
        var a = await Sichtbar(db.Anforderung, u).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return Fehler.NichtGefunden("Anforderung nicht gefunden.");
        if (!req.HasFormContentType) return Fehler.Eingabe("Bitte als multipart/form-data senden.");

        var form = await req.ReadFormAsync();
        var datei = form.Files["datei"];
        if (datei is null || datei.Length == 0) return Fehler.Eingabe("Feld 'datei' fehlt.");
        if (datei.Length > MaxFotoBytes) return Fehler.Eingabe("Foto größer als 8 MB – bitte verkleinern.");
        var endung = datei.ContentType switch { "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", _ => null };
        if (endung is null) return Fehler.Eingabe("Nur JPEG, PNG oder WebP.");
        if (!Guid.TryParse(form["fotoId"], out var fotoId)) fotoId = Guid.NewGuid();
        var aufgenommen = DateTime.TryParse(form["aufgenommenAm"], out var t) ? t.ToLocalTime() : DateTime.Now;
        string? shaClient = form["sha256"];

        await using var ms = new MemoryStream();
        await datei.CopyToAsync(ms);
        var sha = Convert.ToHexStringLower(SHA256.HashData(ms.ToArray()));
        if (!string.IsNullOrEmpty(shaClient) && !string.Equals(sha, shaClient, StringComparison.OrdinalIgnoreCase))
            return Fehler.Antwort(400, "Foto unvollständig angekommen – bitte erneut senden.", "PRUEFSUMME");

        var vorhanden = await db.Foto.AsNoTracking().FirstOrDefaultAsync(f => f.Id == fotoId);
        if (vorhanden is not null)
            return vorhanden.Sha256 == sha && vorhanden.AnforderungId == id
                ? Results.Ok(new { vorhanden.Id, vorhanden.Sha256, Url = "/api/v1/fotos/" + vorhanden.Id })
                : Fehler.Konflikt("Foto-ID schon mit anderem Inhalt vergeben.");

        if (!StatusRegeln.InhaltAenderbar(a.Status))
            return Fehler.Konflikt("Nach der Freigabe können keine Fotos mehr angehängt werden.", "NICHT_AENDERBAR");
        if (await db.Foto.CountAsync(f => f.AnforderungId == id) >= 10) return Fehler.Eingabe("Höchstens 10 Fotos je Anforderung.");

        var ablage = cfg["MatApp:Fotoablage"] ?? @"C:\MatApp\fotos";
        var relativ = Path.Combine(DateTime.Now.ToString("yyyy"), DateTime.Now.ToString("MM"), fotoId + endung);
        var ziel = Path.Combine(ablage, relativ);
        Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);
        await File.WriteAllBytesAsync(ziel, ms.ToArray());

        db.Foto.Add(new Foto
        {
            Id = fotoId, AnforderungId = id, Dateipfad = relativ.Replace('\\', '/'), Sha256 = sha,
            GroesseBytes = (uint)ms.Length, AufgenommenAm = aufgenommen, HochgeladenAm = DateTime.Now,
        });
        await db.SaveChangesAsync();
        return Results.Created($"/api/v1/fotos/{fotoId}", new { Id = fotoId, Sha256 = sha, Url = "/api/v1/fotos/" + fotoId });
    }

    private static async Task<IResult> FotoLaden(MatAppDb db, ClaimsPrincipal u, Guid id, IConfiguration cfg)
    {
        var f = await db.Foto.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (f is null || !await Sichtbar(db.Anforderung, u).AnyAsync(a => a.Id == f.AnforderungId))
            return Fehler.NichtGefunden("Foto nicht gefunden.");
        var ablage = cfg["MatApp:Fotoablage"] ?? @"C:\MatApp\fotos";
        var pfad = Path.GetFullPath(Path.Combine(ablage, f.Dateipfad));
        if (!pfad.StartsWith(Path.GetFullPath(ablage), StringComparison.OrdinalIgnoreCase) || !File.Exists(pfad))
            return Fehler.NichtGefunden("Fotodatei fehlt.");
        var typ = Path.GetExtension(pfad) switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
        return Results.File(pfad, typ);
    }

    private static string? Leer(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
