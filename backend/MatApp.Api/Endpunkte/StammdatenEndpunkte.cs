using System.Globalization;
using System.Security.Claims;
using System.Text;
using MatApp.Api.Daten;
using MatApp.Api.Dienste;
using MatApp.Api.Sicherheit;
using Microsoft.EntityFrameworkCore;

namespace MatApp.Api.Endpunkte;

public record ArtikelEingabe(string? ArtikelNr, string? Bezeichnung, string? Typ, string? Einheit,
    ushort? LagerortId, decimal? Mindestbestand, decimal? Einzelpreis, bool? Aktiv);
public record ProjektEingabe(string? ProjektNr, string? Bezeichnung, string? BaustelleOrt, ushort? KostenstelleId,
    bool? Aktiv, DateOnly? Beginn, DateOnly? Ende);
public record KostenstelleEingabe(string Nummer, string Bezeichnung);
public record LagerortEingabe(string Bezeichnung);

public static class StammdatenEndpunkte
{
    public static void Map(RouteGroupBuilder api)
    {
        var alle = new[] { Rollen.Monteur, Rollen.Buero, Rollen.GF, Rollen.Lager };

        var art = api.MapGroup("/artikel").WithTags("Stammdaten");
        art.MapGet("", ArtikelListe).RequireAuthorization(p => p.RequireRole(alle))
            .WithSummary("Artikelliste; mit geaendertSeit nur Änderungen (inkl. deaktivierter) seit dem letzten Abruf");
        art.MapPost("", ArtikelNeu).RequireAuthorization(p => p.RequireRole(Rollen.Buero)).WithSummary("Artikel anlegen (Büro)");
        art.MapPut("/{id:int}", ArtikelAendern).RequireAuthorization(p => p.RequireRole(Rollen.Buero, Rollen.Lager))
            .WithSummary("Artikel ändern (Büro); Lager darf nur den Lagerort ändern");
        art.MapPost("/import", ArtikelImport).RequireAuthorization(p => p.RequireRole(Rollen.Buero)).DisableAntiforgery()
            .WithSummary("CSV-Import (Excel-Werkzeugliste), Spalten: artikel_nr;bezeichnung;typ;einheit;lagerort;mindestbestand;einzelpreis");

        var prj = api.MapGroup("/projekte").WithTags("Stammdaten");
        prj.MapGet("", ProjektListe).RequireAuthorization(p => p.RequireRole(alle)).WithSummary("Aktive Projekte und Kostenstellen (alle=true: auch abgeschlossene, nur Büro/GF)");
        prj.MapPost("", ProjektNeu).RequireAuthorization(p => p.RequireRole(Rollen.Buero)).WithSummary("Projekt anlegen (Büro)");
        prj.MapPut("/{id:int}", ProjektAendern).RequireAuthorization(p => p.RequireRole(Rollen.Buero)).WithSummary("Projekt ändern/abschließen (Büro)");

        api.MapGet("/kostenstellen", async (MatAppDb db) => Results.Ok(await db.Kostenstelle.AsNoTracking().OrderBy(k => k.Nummer).ToListAsync()))
            .WithTags("Stammdaten").RequireAuthorization(p => p.RequireRole(Rollen.Buero, Rollen.GF)).WithSummary("Kostenstellen");
        api.MapPost("/kostenstellen", KostenstelleNeu).WithTags("Stammdaten")
            .RequireAuthorization(p => p.RequireRole(Rollen.Buero)).WithSummary("Kostenstelle anlegen (Büro)");
        api.MapGet("/lagerorte", async (MatAppDb db) => Results.Ok(await db.Lagerort.AsNoTracking().OrderBy(l => l.Bezeichnung).ToListAsync()))
            .WithTags("Stammdaten").RequireAuthorization(p => p.RequireRole(Rollen.Buero, Rollen.GF, Rollen.Lager)).WithSummary("Lagerorte");
        api.MapPost("/lagerorte", LagerortNeu).WithTags("Stammdaten")
            .RequireAuthorization(p => p.RequireRole(Rollen.Buero)).WithSummary("Lagerort anlegen (Büro)");

        var ben = api.MapGroup("/benutzer").WithTags("Benutzer");
        ben.MapGet("", BenutzerListe).RequireAuthorization(p => p.RequireRole(Rollen.Buero, Rollen.GF, Rollen.Admin))
            .WithSummary("Personen mit Rollen und PIN-Zustand (rolle=MONTEUR für »erfassen für«)");
        ben.MapPost("/{id:int}/pin-entsperren", PinEntsperren).RequireAuthorization(p => p.RequireRole(Rollen.Buero, Rollen.Admin))
            .WithSummary("PIN-Sperre aufheben (Büro, Admin)");
        // PIN richtet nur der Administrator ein oder ändert sie
        ben.MapPut("/{id:int}/pin", PinVergeben).RequireAuthorization(p => p.RequireRole(Rollen.Admin))
            .WithSummary("PIN (4–6 Ziffern) für eine Person festlegen oder ändern (nur Admin, nicht per PIN-Sitzung)");
        ben.MapDelete("/{id:int}/pin", PinEntfernen).RequireAuthorization(p => p.RequireRole(Rollen.Admin))
            .WithSummary("PIN einer Person entfernen – Profil am Wandtablet ist dann gesperrt (nur Admin)");
        ben.MapPost("/abgleichen", Abgleichen).RequireAuthorization(p => p.RequireRole(Rollen.Admin))
            .WithSummary("Personen aus den AD-Gruppen GG_MatApp_* sofort übernehmen (läuft sonst alle 15 min)");
    }

    private static async Task<IResult> PinVergeben(ClaimsPrincipal u, MatAppDb db, int id, PinEingabe e)
    {
        if (u.IstPinSitzung()) return Fehler.Verboten();
        var fehler = AuthEndpunkte.PinFehler(e.Pin);
        if (fehler is not null) return Fehler.Eingabe(fehler);
        var b = await db.Benutzer.FirstOrDefaultAsync(x => x.Id == (uint)id && x.Aktiv);
        if (b is null) return Fehler.NichtGefunden("Person nicht gefunden.");
        b.PinHash = PinHasher.Hash(e.Pin);
        b.PinFehlversuche = 0;
        b.PinGesperrtBis = null;
        b.PinGesperrt = false;
        await db.SaveChangesAsync();
        return Results.Ok(new { b.Id, meldung = $"PIN für {b.Anzeigename} gespeichert." });
    }

    private static async Task<IResult> PinEntfernen(ClaimsPrincipal u, MatAppDb db, int id)
    {
        if (u.IstPinSitzung()) return Fehler.Verboten();
        var b = await db.Benutzer.FindAsync((uint)id);
        if (b is null) return Fehler.NichtGefunden("Person nicht gefunden.");
        b.PinHash = null;
        b.PinFehlversuche = 0;
        b.PinGesperrtBis = null;
        b.PinGesperrt = false;
        await db.SaveChangesAsync();
        return Results.Ok(new { b.Id, meldung = $"PIN von {b.Anzeigename} entfernt." });
    }

    private static async Task<IResult> Abgleichen(BenutzerDienst bd, AdDienst ad)
    {
        try
        {
            var (personen, aktiv) = await bd.AdAbgleichAsync(ad);
            return Results.Ok(new { personen, aktiv, meldung = $"{personen} Personen aus dem AD übernommen ({aktiv} aktiv)." });
        }
        catch (AdNichtErreichbarException) { return Fehler.Antwort(503, "Active Directory nicht erreichbar.", "AD"); }
    }

    private static bool PreiseSichtbar(ClaimsPrincipal u) => u.HatRolle(Rollen.Buero, Rollen.GF) && !u.IstPinSitzung();

    // ---------------- Artikel ----------------
    private static async Task<IResult> ArtikelListe(MatAppDb db, ClaimsPrincipal u, DateTime? geaendertSeit, string? suche, string? typ)
    {
        var q = db.Artikel.AsNoTracking();
        if (geaendertSeit is { } seit) q = q.Where(a => a.GeaendertAm > seit.ToLocalTime());
        else q = q.Where(a => a.Aktiv);
        if (!string.IsNullOrWhiteSpace(suche))
        {
            var s = suche.Trim();
            q = q.Where(a => a.Bezeichnung.Contains(s) || a.ArtikelNr.Contains(s));
        }
        if (!string.IsNullOrWhiteSpace(typ)) q = q.Where(a => a.Typ == typ.ToUpper());
        var preise = PreiseSichtbar(u);
        var daten = await q.OrderBy(a => a.Bezeichnung).Select(a => new
        {
            a.Id, a.ArtikelNr, a.Bezeichnung, a.Typ, a.Einheit, a.LagerortId,
            Lagerort = a.Lagerort == null ? null : a.Lagerort.Bezeichnung,
            a.Mindestbestand, Einzelpreis = preise ? a.Einzelpreis : null, a.Aktiv, a.GeaendertAm,
        }).ToListAsync();
        return Results.Ok(new { stand = DateTime.Now, artikel = daten });
    }

    private static IResult? ArtikelPruefen(ArtikelEingabe e, bool neu)
    {
        if (neu && string.IsNullOrWhiteSpace(e.ArtikelNr)) return Fehler.Eingabe("Artikelnummer fehlt.");
        if (e.ArtikelNr?.Trim().Length > 30) return Fehler.Eingabe("Artikelnummer höchstens 30 Zeichen.");
        if (neu && string.IsNullOrWhiteSpace(e.Bezeichnung)) return Fehler.Eingabe("Bezeichnung fehlt.");
        if (e.Bezeichnung?.Trim().Length > 150) return Fehler.Eingabe("Bezeichnung höchstens 150 Zeichen.");
        if (e.Typ is { } t && t.ToUpper() is not ("MATERIAL" or "WERKZEUG")) return Fehler.Eingabe("Typ ist MATERIAL oder WERKZEUG.");
        if (neu && string.IsNullOrWhiteSpace(e.Einheit)) return Fehler.Eingabe("Einheit fehlt (z. B. Stk, m, m², Pak).");
        if (e.Einheit?.Trim().Length > 10) return Fehler.Eingabe("Einheit höchstens 10 Zeichen.");
        if (e.Mindestbestand < 0 || e.Einzelpreis < 0) return Fehler.Eingabe("Keine negativen Werte.");
        return null;
    }

    private static async Task<IResult> ArtikelNeu(MatAppDb db, ArtikelEingabe e)
    {
        if (ArtikelPruefen(e, true) is { } f) return f;
        var nr = e.ArtikelNr!.Trim();
        if (await db.Artikel.AnyAsync(a => a.ArtikelNr == nr)) return Fehler.Konflikt($"Artikelnummer {nr} gibt es schon.", "DOPPELT");
        if (e.LagerortId is { } l && !await db.Lagerort.AnyAsync(x => x.Id == l)) return Fehler.Eingabe("Lagerort unbekannt.");
        var a = new Artikel
        {
            ArtikelNr = nr, Bezeichnung = e.Bezeichnung!.Trim(), Typ = (e.Typ ?? "MATERIAL").ToUpper(),
            Einheit = e.Einheit!.Trim(), LagerortId = e.LagerortId, Mindestbestand = e.Mindestbestand,
            Einzelpreis = e.Einzelpreis, Aktiv = e.Aktiv ?? true,
        };
        db.Artikel.Add(a);
        await db.SaveChangesAsync();
        return Results.Created($"/api/v1/artikel/{a.Id}", new { a.Id, a.ArtikelNr });
    }

    private static async Task<IResult> ArtikelAendern(MatAppDb db, ClaimsPrincipal u, int id, ArtikelEingabe e)
    {
        var a = await db.Artikel.FindAsync((uint)id);
        if (a is null) return Fehler.NichtGefunden("Artikel nicht gefunden.");
        if (e.LagerortId is { } l && !await db.Lagerort.AnyAsync(x => x.Id == l)) return Fehler.Eingabe("Lagerort unbekannt.");

        if (!u.HatRolle(Rollen.Buero))
        {
            // Lager: nur Lagerort
            if (e.ArtikelNr is not null || e.Bezeichnung is not null || e.Typ is not null || e.Einheit is not null
                || e.Mindestbestand is not null || e.Einzelpreis is not null || e.Aktiv is not null)
                return Fehler.Verboten("Das Lager darf nur den Lagerort ändern.");
            a.LagerortId = e.LagerortId;
            await db.SaveChangesAsync();
            return Results.Ok(new { a.Id, a.LagerortId });
        }

        if (ArtikelPruefen(e, false) is { } f) return f;
        if (e.ArtikelNr is { } nr && nr.Trim() != a.ArtikelNr)
        {
            if (await db.Artikel.AnyAsync(x => x.ArtikelNr == nr.Trim())) return Fehler.Konflikt($"Artikelnummer {nr} gibt es schon.", "DOPPELT");
            a.ArtikelNr = nr.Trim();
        }
        if (e.Bezeichnung is not null) a.Bezeichnung = e.Bezeichnung.Trim();
        if (e.Typ is not null) a.Typ = e.Typ.ToUpper();
        if (e.Einheit is not null) a.Einheit = e.Einheit.Trim();
        a.LagerortId = e.LagerortId ?? a.LagerortId;
        a.Mindestbestand = e.Mindestbestand ?? a.Mindestbestand;
        a.Einzelpreis = e.Einzelpreis ?? a.Einzelpreis;
        if (e.Aktiv is { } akt) a.Aktiv = akt;
        await db.SaveChangesAsync();
        return Results.Ok(new { a.Id, a.ArtikelNr });
    }

    /// <summary>CSV (; oder ,), erste Zeile Überschrift. Doppelte Artikelnummern werden abgewiesen (US02).</summary>
    private static async Task<IResult> ArtikelImport(MatAppDb db, HttpRequest req)
    {
        string text;
        if (req.HasFormContentType)
        {
            var form = await req.ReadFormAsync();
            var datei = form.Files.FirstOrDefault();
            if (datei is null) return Fehler.Eingabe("Keine Datei gesendet.");
            using var r = new StreamReader(datei.OpenReadStream(), Encoding.UTF8, true);
            text = await r.ReadToEndAsync();
        }
        else
        {
            using var r = new StreamReader(req.Body, Encoding.UTF8, true);
            text = await r.ReadToEndAsync();
        }
        var zeilen = text.Replace("\r", "").Split('\n').Where(z => z.Trim().Length > 0).ToList();
        if (zeilen.Count < 2) return Fehler.Eingabe("Die Datei enthält keine Datenzeilen.");
        var trenner = zeilen[0].Contains(';') ? ';' : ',';
        var kopf = zeilen[0].Split(trenner).Select(k => k.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_")).ToList();
        int Spalte(params string[] namen) => kopf.FindIndex(k => namen.Contains(k));
        int cNr = Spalte("artikel_nr", "artikelnr", "nummer"), cBez = Spalte("bezeichnung", "name"),
            cTyp = Spalte("typ"), cEinh = Spalte("einheit"), cOrt = Spalte("lagerort"),
            cMin = Spalte("mindestbestand"), cPreis = Spalte("einzelpreis", "preis");
        if (cNr < 0 || cBez < 0) return Fehler.Eingabe("Spalten artikel_nr und bezeichnung sind Pflicht.");

        var vorhanden = (await db.Artikel.Select(a => a.ArtikelNr).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var orte = await db.Lagerort.ToDictionaryAsync(l => l.Bezeichnung, StringComparer.OrdinalIgnoreCase);
        var de = CultureInfo.GetCultureInfo("de-DE");
        var fehler = new List<object>();
        var neu = 0;

        for (var i = 1; i < zeilen.Count; i++)
        {
            var f = zeilen[i].Split(trenner).Select(x => x.Trim().Trim('"')).ToArray();
            string Wert(int c) => c >= 0 && c < f.Length ? f[c] : "";
            var nr = Wert(cNr);
            var bez = Wert(cBez);
            if (nr.Length == 0 || bez.Length == 0) { fehler.Add(new { zeile = i + 1, text = "Artikelnummer oder Bezeichnung fehlt" }); continue; }
            if (nr.Length > 30 || bez.Length > 150) { fehler.Add(new { zeile = i + 1, text = "Text zu lang" }); continue; }
            if (!vorhanden.Add(nr)) { fehler.Add(new { zeile = i + 1, text = $"Artikelnummer {nr} doppelt – abgewiesen" }); continue; }
            var typ = Wert(cTyp).ToUpperInvariant();
            if (typ.Length == 0) typ = "MATERIAL";
            if (typ is not ("MATERIAL" or "WERKZEUG")) { fehler.Add(new { zeile = i + 1, text = $"Typ '{typ}' unbekannt" }); vorhanden.Remove(nr); continue; }

            Lagerort? ort = null;
            var ortName = Wert(cOrt);
            if (ortName.Length > 0 && !orte.TryGetValue(ortName, out ort))
            {
                ort = new Lagerort { Bezeichnung = ortName.Length > 50 ? ortName[..50] : ortName };
                db.Lagerort.Add(ort);
                orte[ortName] = ort;
            }
            decimal? Zahl(string s) => decimal.TryParse(s, NumberStyles.Number, de, out var d) ? d
                                     : decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out d) ? d : null;
            db.Artikel.Add(new Artikel
            {
                ArtikelNr = nr, Bezeichnung = bez, Typ = typ,
                Einheit = Wert(cEinh) is { Length: > 0 and <= 10 } e ? e : "Stk",
                Lagerort = ort, Mindestbestand = Zahl(Wert(cMin)), Einzelpreis = Zahl(Wert(cPreis)),
            });
            neu++;
        }
        await db.SaveChangesAsync();
        return Results.Ok(new { importiert = neu, abgewiesen = fehler.Count, fehler });
    }

    // ---------------- Projekte ----------------
    private static async Task<IResult> ProjektListe(MatAppDb db, ClaimsPrincipal u, bool? alle)
    {
        var q = db.Projekt.AsNoTracking();
        if (!(alle == true && u.HatRolle(Rollen.Buero, Rollen.GF))) q = q.Where(p => p.Aktiv);
        return Results.Ok(await q.OrderBy(p => p.ProjektNr).Select(p => new
        {
            p.Id, p.ProjektNr, p.Bezeichnung, p.BaustelleOrt, p.Aktiv, p.Beginn, p.Ende,
            p.KostenstelleId, Kostenstelle = p.Kostenstelle!.Nummer + " " + p.Kostenstelle.Bezeichnung,
        }).ToListAsync());
    }

    private static async Task<IResult> ProjektNeu(MatAppDb db, ProjektEingabe e)
    {
        if (string.IsNullOrWhiteSpace(e.ProjektNr) || string.IsNullOrWhiteSpace(e.Bezeichnung) || string.IsNullOrWhiteSpace(e.BaustelleOrt) || e.KostenstelleId is null)
            return Fehler.Eingabe("Projektnummer, Bezeichnung, Baustellenort und Kostenstelle sind Pflicht.");
        if (await db.Projekt.AnyAsync(p => p.ProjektNr == e.ProjektNr.Trim())) return Fehler.Konflikt("Projektnummer gibt es schon.", "DOPPELT");
        if (!await db.Kostenstelle.AnyAsync(k => k.Id == e.KostenstelleId)) return Fehler.Eingabe("Kostenstelle unbekannt.");
        var p = new Projekt
        {
            ProjektNr = e.ProjektNr.Trim(), Bezeichnung = e.Bezeichnung.Trim(), BaustelleOrt = e.BaustelleOrt.Trim(),
            KostenstelleId = e.KostenstelleId.Value, Aktiv = e.Aktiv ?? true, Beginn = e.Beginn, Ende = e.Ende,
        };
        db.Projekt.Add(p);
        await db.SaveChangesAsync();
        return Results.Created($"/api/v1/projekte/{p.Id}", new { p.Id, p.ProjektNr });
    }

    private static async Task<IResult> ProjektAendern(MatAppDb db, int id, ProjektEingabe e)
    {
        var p = await db.Projekt.FindAsync((uint)id);
        if (p is null) return Fehler.NichtGefunden("Projekt nicht gefunden.");
        if (e.KostenstelleId is { } k && !await db.Kostenstelle.AnyAsync(x => x.Id == k)) return Fehler.Eingabe("Kostenstelle unbekannt.");
        if (e.ProjektNr is { } nr && nr.Trim() != p.ProjektNr && await db.Projekt.AnyAsync(x => x.ProjektNr == nr.Trim()))
            return Fehler.Konflikt("Projektnummer gibt es schon.", "DOPPELT");
        p.ProjektNr = e.ProjektNr?.Trim() ?? p.ProjektNr;
        p.Bezeichnung = e.Bezeichnung?.Trim() ?? p.Bezeichnung;
        p.BaustelleOrt = e.BaustelleOrt?.Trim() ?? p.BaustelleOrt;
        p.KostenstelleId = e.KostenstelleId ?? p.KostenstelleId;
        p.Aktiv = e.Aktiv ?? p.Aktiv;
        p.Beginn = e.Beginn ?? p.Beginn;
        p.Ende = e.Ende ?? p.Ende;
        await db.SaveChangesAsync();
        return Results.Ok(new { p.Id, p.ProjektNr, p.Aktiv });
    }

    private static async Task<IResult> KostenstelleNeu(MatAppDb db, KostenstelleEingabe e)
    {
        if (string.IsNullOrWhiteSpace(e.Nummer) || string.IsNullOrWhiteSpace(e.Bezeichnung)) return Fehler.Eingabe("Nummer und Bezeichnung angeben.");
        if (await db.Kostenstelle.AnyAsync(k => k.Nummer == e.Nummer.Trim())) return Fehler.Konflikt("Kostenstelle gibt es schon.", "DOPPELT");
        var k = new Kostenstelle { Nummer = e.Nummer.Trim(), Bezeichnung = e.Bezeichnung.Trim() };
        db.Kostenstelle.Add(k);
        await db.SaveChangesAsync();
        return Results.Created($"/api/v1/kostenstellen/{k.Id}", k);
    }

    private static async Task<IResult> LagerortNeu(MatAppDb db, LagerortEingabe e)
    {
        var b = e.Bezeichnung?.Trim();
        if (string.IsNullOrEmpty(b) || b.Length > 50) return Fehler.Eingabe("Bezeichnung (1–50 Zeichen) angeben.");
        if (await db.Lagerort.AnyAsync(l => l.Bezeichnung == b)) return Fehler.Konflikt("Lagerort gibt es schon.", "DOPPELT");
        var l = new Lagerort { Bezeichnung = b };
        db.Lagerort.Add(l);
        await db.SaveChangesAsync();
        return Results.Created($"/api/v1/lagerorte/{l.Id}", l);
    }

    // ---------------- Benutzer ----------------
    private static async Task<IResult> BenutzerListe(MatAppDb db, string? rolle)
    {
        var q = db.Benutzer.AsNoTracking().Where(b => b.Aktiv);
        if (!string.IsNullOrEmpty(rolle)) q = q.Where(b => b.Rollen.Any(r => r.Rolle!.Name == rolle.ToUpper()));
        var jetzt = DateTime.Now;
        return Results.Ok(await q.OrderBy(b => b.Anzeigename).Select(b => new
        {
            b.Id, Login = b.AdLogin, Name = b.Anzeigename, b.LetzteAnmeldung,
            Rollen = b.Rollen.Select(r => r.Rolle!.Name).ToList(),
            PinGesetzt = b.PinHash != null, PinGesperrt = b.PinGesperrt,
            PinPauseBis = b.PinGesperrtBis > jetzt ? b.PinGesperrtBis : null, b.PinFehlversuche,
        }).ToListAsync());
    }

    private static async Task<IResult> PinEntsperren(MatAppDb db, int id)
    {
        var b = await db.Benutzer.FindAsync((uint)id);
        if (b is null) return Fehler.NichtGefunden("Person nicht gefunden.");
        b.PinGesperrt = false;
        b.PinGesperrtBis = null;
        b.PinFehlversuche = 0;
        await db.SaveChangesAsync();
        return Results.Ok(new { b.Id, meldung = "PIN-Sperre aufgehoben." });
    }
}
