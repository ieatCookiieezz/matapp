using System.Security.Claims;
using MatApp.Api.Daten;
using MatApp.Api.Dienste;
using MatApp.Api.Sicherheit;
using Microsoft.EntityFrameworkCore;
using static MatApp.Api.Daten.StatusWerte;

namespace MatApp.Api.Endpunkte;

public record GeraetEingabe(string Bezeichnung, string? Typ, string? Standort);
public record UebernahmeEingabe(uint Version);
public record ZugangsanfrageEingabe(string Name, string? RolleWunsch, string? Nachricht);
public record TicketEingabe(string Status, string? Antwort);

public static class LagerEndpunkte
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/packliste", Packliste).WithTags("Lager")
            .RequireAuthorization(p => p.RequireRole(Rollen.Lager))
            .WithSummary("Freigegebene (status=FREIGEGEBEN) oder gepackte (status=GEPACKT) Anforderungen mit Lagerort");

        api.MapGet("/bestand", Bestand).WithTags("Lager")
            .RequireAuthorization(p => p.RequireRole(Rollen.Lager, Rollen.Buero, Rollen.GF))
            .WithSummary("Bestand je Artikel (Summe der Buchungen), Warnung unter Mindestbestand");

        var g = api.MapGroup("/geraete").WithTags("Geräte");
        g.MapGet("", Liste).RequireAuthorization(p => p.RequireRole(Rollen.Admin)).WithSummary("Registrierte Geräte");
        g.MapPost("", Registrieren).RequireAuthorization(p => p.RequireRole(Rollen.Admin))
            .WithSummary("Wandtablet einmalig registrieren, Gerätetoken ausgeben (wird nur einmal angezeigt)");
        g.MapPost("/{id:int}/sperren", Sperren).RequireAuthorization(p => p.RequireRole(Rollen.Admin))
            .WithSummary("Gerät sperren (verloren); alle Sitzungen des Geräts werden ungültig");
        g.MapPost("/{id:int}/token", NeuesToken).RequireAuthorization(p => p.RequireRole(Rollen.Admin))
            .WithSummary("Neues Gerätetoken ausstellen und Gerät wieder aktivieren");
        g.MapGet("/profile", Profile).AllowAnonymous()
            .WithSummary("Wandtablet (Header X-Geraete-Token): Profilkacheln der Personen mit Rolle Lager oder Monteur");
        g.MapPost("/zugangsanfrage", ZugangAnfragen).AllowAnonymous()
            .WithSummary("Wandtablet (Header X-Geraete-Token): Wer kein Profil hat, stellt ein Ticket an den Administrator");

        // Lager: Bestellung übernehmen → »Zu packen«, oder zurückgeben
        api.MapPost("/anforderungen/{id:guid}/uebernehmen", Uebernehmen).WithTags("Lager")
            .RequireAuthorization(p => p.RequireRole(Rollen.Lager))
            .WithSummary("Freigegebene Bestellung übernehmen (nur PIN-Sitzung Lager) – steht dann unter »Zu packen«");
        api.MapPost("/anforderungen/{id:guid}/zurueckgeben", Zurueckgeben).WithTags("Lager")
            .RequireAuthorization(p => p.RequireRole(Rollen.Lager))
            .WithSummary("Übernommene Bestellung zurück in »Bestellungen« legen (nur PIN-Sitzung Lager)");

        // Tickets (Zugangsanfragen) für den Administrator
        var t = api.MapGroup("/zugangsanfragen").WithTags("Geräte").RequireAuthorization(p => p.RequireRole(Rollen.Admin));
        t.MapGet("", Tickets).WithSummary("Zugangsanfragen vom Wandtablet (offen=true: nur offene)");
        t.MapPost("/{id:int}/erledigen", TicketErledigen).WithSummary("Zugangsanfrage erledigen oder ablehnen (status ERLEDIGT|ABGELEHNT, antwort)");
    }

    public const string Bestellungen = "BESTELLUNGEN";

    private static async Task<IResult> Uebernehmen(MatAppDb db, ClaimsPrincipal u, Guid id, UebernahmeEingabe e) =>
        await UebernahmeSetzen(db, u, id, e, uebernehmen: true);

    private static async Task<IResult> Zurueckgeben(MatAppDb db, ClaimsPrincipal u, Guid id, UebernahmeEingabe e) =>
        await UebernahmeSetzen(db, u, id, e, uebernehmen: false);

    private static async Task<IResult> UebernahmeSetzen(MatAppDb db, ClaimsPrincipal u, Guid id, UebernahmeEingabe e, bool uebernehmen)
    {
        if (!u.IstPinSitzung()) return Fehler.Verboten("Bestellungen übernimmt das Lager am Wandtablet nach PIN.");
        var a = await db.Anforderung.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return Fehler.NichtGefunden("Anforderung nicht gefunden.");
        if (a.Status != Freigegeben) return Fehler.Konflikt("Nur freigegebene Bestellungen lassen sich übernehmen oder zurückgeben.", "STATUSWECHSEL");
        if (e.Version != a.Version) return Fehler.Konflikt("Die Anforderung wurde inzwischen geändert. Bitte neu laden.", "VERSION");
        if (uebernehmen && a.UebernommenVon is not null)
            return Fehler.Konflikt("Diese Bestellung hat schon jemand übernommen.", "SCHON_UEBERNOMMEN");
        if (!uebernehmen && a.UebernommenVon is null)
            return Fehler.Konflikt("Diese Bestellung ist nicht übernommen.", "NICHT_UEBERNOMMEN");

        a.UebernommenVon = uebernehmen ? u.BenutzerId() : null;
        a.UebernommenAm = uebernehmen ? DateTime.Now : null;
        a.Version++;
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Fehler.Konflikt("Die Anforderung wurde inzwischen geändert. Bitte neu laden.", "VERSION"); }
        return Results.Ok(new { a.Id, nr = a.AnforderungNr, a.Version, uebernommen = uebernehmen });
    }

    private static async Task<IResult> ZugangAnfragen(HttpRequest req, MatAppDb db, ZugangsanfrageEingabe e)
    {
        var geraet = await AuthEndpunkte.GeraetAusHeader(req, db);
        if (geraet is null || geraet.Typ != "WANDTABLET")
            return Fehler.Antwort(401, "Dieses Gerät ist nicht (mehr) registriert.", "GERAET");
        var name = e.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100) return Fehler.Eingabe("Bitte den Namen eingeben (höchstens 100 Zeichen).");
        var rolle = e.RolleWunsch?.Trim().ToUpperInvariant();
        if (rolle is not (null or "" or Rollen.Monteur or Rollen.Lager)) return Fehler.Eingabe("Bereich ist MONTEUR oder LAGER.");
        var nachricht = e.Nachricht?.Trim();
        if (nachricht?.Length > 500) return Fehler.Eingabe("Nachricht höchstens 500 Zeichen.");
        // Missbrauch begrenzen: höchstens 10 offene Anfragen je Gerät
        if (await db.Zugangsanfrage.CountAsync(z => z.GeraetId == geraet.Id && z.Status == "OFFEN") >= 10)
            return Fehler.Konflikt("Es liegen schon viele offene Anfragen vor. Bitte beim Administrator nachfragen.", "ZU_VIELE");

        var z = new Zugangsanfrage
        {
            Name = name, RolleWunsch = string.IsNullOrEmpty(rolle) ? null : rolle,
            Nachricht = string.IsNullOrEmpty(nachricht) ? null : nachricht, GeraetId = geraet.Id, ErstelltAm = DateTime.Now,
        };
        db.Zugangsanfrage.Add(z);
        await db.SaveChangesAsync();
        return Results.Created($"/api/v1/zugangsanfragen/{z.Id}", new { z.Id, meldung = "Anfrage an den Administrator gesendet." });
    }

    private static async Task<IResult> Tickets(MatAppDb db, bool? offen)
    {
        var q = db.Zugangsanfrage.AsNoTracking();
        if (offen == true) q = q.Where(z => z.Status == "OFFEN");
        return Results.Ok(await q.OrderBy(z => z.Status != "OFFEN").ThenByDescending(z => z.ErstelltAm).Take(200).Select(z => new
        {
            z.Id, z.Name, z.RolleWunsch, z.Nachricht, z.Status, z.ErstelltAm, z.ErledigtAm, z.Antwort,
            Geraet = z.Geraet == null ? null : z.Geraet.Bezeichnung,
            ErledigtVon = z.Erlediger == null ? null : z.Erlediger.Anzeigename,
        }).ToListAsync());
    }

    private static async Task<IResult> TicketErledigen(MatAppDb db, ClaimsPrincipal u, int id, TicketEingabe e)
    {
        var status = e.Status?.Trim().ToUpperInvariant();
        if (status is not ("ERLEDIGT" or "ABGELEHNT")) return Fehler.Eingabe("status ist ERLEDIGT oder ABGELEHNT.");
        if (e.Antwort?.Length > 500) return Fehler.Eingabe("Antwort höchstens 500 Zeichen.");
        var z = await db.Zugangsanfrage.FindAsync((uint)id);
        if (z is null) return Fehler.NichtGefunden("Zugangsanfrage nicht gefunden.");
        z.Status = status;
        z.Antwort = string.IsNullOrWhiteSpace(e.Antwort) ? null : e.Antwort.Trim();
        z.ErledigtVon = u.BenutzerId();
        z.ErledigtAm = DateTime.Now;
        await db.SaveChangesAsync();
        return Results.Ok(new { z.Id, z.Status });
    }

    /// <summary>
    /// Inhalt des QR-Codes für das Wandtablet: Server-Adresse + Gerätetoken.
    /// Die App liest ihn mit der Kamera ein (»QR-Code scannen«).
    /// </summary>
    public static (string inhalt, string qrPng) Einrichtung(HttpRequest req, IConfiguration cfg, string token)
    {
        var server = (cfg["MatApp:AppServer"] is { Length: > 0 } s ? s : $"{req.Scheme}://{req.Host}").TrimEnd('/');
        var inhalt = $"matapp://einrichten?server={Uri.EscapeDataString(server)}&token={Uri.EscapeDataString(token)}";
        using var gen = new QRCoder.QRCodeGenerator();
        // Stufe L = weniger, dafür größere Module – am Bildschirm abfotografiert besser lesbar
        using var daten = gen.CreateQrCode(inhalt, QRCoder.QRCodeGenerator.ECCLevel.L);
        var png = new QRCoder.PngByteQRCode(daten).GetGraphic(10);
        return (inhalt, "data:image/png;base64," + Convert.ToBase64String(png));
    }

    private static async Task<IResult> Packliste(MatAppDb db, ClaimsPrincipal u, string? status)
    {
        if (!u.IstPinSitzung()) return Fehler.Verboten("Die Packliste gibt es nur am registrierten Wandtablet nach PIN.");
        // BESTELLUNGEN = freigegeben, noch von niemandem übernommen
        // FREIGEGEBEN  = »Zu packen«: übernommen (eigene zuerst)
        // GEPACKT      = wartet auf Lieferung
        var s = (status ?? Freigegeben).ToUpperInvariant();
        if (s is not (Bestellungen or Freigegeben or Gepackt)) return Fehler.Eingabe("status ist BESTELLUNGEN, FREIGEGEBEN oder GEPACKT.");
        var heute = DateOnly.FromDateTime(DateTime.Today);
        var ich = u.BenutzerId();

        var q = db.Anforderung.AsNoTracking();
        q = s switch
        {
            Bestellungen => q.Where(a => a.Status == Freigegeben && a.UebernommenVon == null),
            Freigegeben => q.Where(a => a.Status == Freigegeben && a.UebernommenVon != null),
            _ => q.Where(a => a.Status == s),
        };
        var liste = await q
            .OrderByDescending(a => s == Freigegeben && a.UebernommenVon == ich)
            .ThenByDescending(a => a.Dringlichkeit == "EILIG")
            .ThenBy(a => a.BenoetigtBis == null).ThenBy(a => a.BenoetigtBis)
            .ThenBy(a => a.AnforderungNr)
            .Select(a => new
            {
                a.Id, Nr = a.AnforderungNr, a.Status, a.Dringlichkeit, a.BenoetigtBis, a.Version, a.Bemerkung,
                Ueberfaellig = a.BenoetigtBis < heute,
                Projekt = a.Projekt == null ? null : a.Projekt.ProjektNr,
                Baustelle = a.Projekt == null ? null : a.Projekt.BaustelleOrt,
                Fuer = a.Anforderer!.Anzeigename,
                a.FreigegebenAm,
                UebernommenVon = a.Uebernehmer == null ? null : a.Uebernehmer.Anzeigename,
                Eigene = a.UebernommenVon == ich, a.UebernommenAm,
                GepacktAm = a.Historie.Where(h => h.NeuerStatus == Gepackt).Max(h => (DateTime?)h.GeaendertAm),
                Positionen = a.Positionen.OrderBy(p => p.PositionNr).Select(p => new
                {
                    p.Id, Nr = p.PositionNr,
                    Artikel = p.Artikel == null ? p.Freitext : p.Artikel.Bezeichnung,
                    ArtikelNr = p.Artikel == null ? null : p.Artikel.ArtikelNr,
                    p.Menge, p.MengeGepackt,
                    Einheit = p.Artikel == null ? "" : p.Artikel.Einheit,
                    Lagerort = p.Artikel == null || p.Artikel.Lagerort == null ? "– Freitext, im Büro klären –" : p.Artikel.Lagerort.Bezeichnung,
                }).ToList(),
                Fotos = a.Fotos.Select(f => "/api/v1/fotos/" + f.Id).ToList(),
            })
            .ToListAsync();
        return Results.Ok(new { stand = DateTime.Now, anforderungen = liste });
    }

    private static async Task<IResult> Bestand(MatAppDb db, bool? unterMindest)
    {
        var q = db.Bestand.AsNoTracking();
        if (unterMindest == true) q = q.Where(b => b.Mindestbestand != null && b.BestandMenge < b.Mindestbestand);
        var daten = await q.OrderBy(b => b.ArtikelNr).ToListAsync();
        return Results.Ok(daten.Select(b => new
        {
            b.ArtikelId, b.ArtikelNr, b.Bezeichnung, b.Einheit, b.Lagerort, Bestand = b.BestandMenge, b.Mindestbestand,
            UnterMindestbestand = b.Mindestbestand != null && b.BestandMenge < b.Mindestbestand,
        }));
    }

    private static async Task<IResult> Liste(MatAppDb db) =>
        Results.Ok(await db.Geraet.AsNoTracking().OrderBy(g => g.Bezeichnung)
            .Select(g => new { g.Id, g.Bezeichnung, g.Typ, g.Standort, g.Aktiv, g.RegistriertAm, g.LetzterKontakt, Registriert = g.TokenHash != null })
            .ToListAsync());

    private static async Task<IResult> Registrieren(MatAppDb db, GeraetEingabe e, HttpRequest req, IConfiguration cfg)
    {
        var bez = e.Bezeichnung?.Trim();
        if (string.IsNullOrEmpty(bez) || bez.Length > 50) return Fehler.Eingabe("Bezeichnung (1–50 Zeichen) angeben.");
        var typ = (e.Typ ?? "WANDTABLET").ToUpperInvariant();
        if (typ is not ("WANDTABLET" or "HANDY" or "PC")) return Fehler.Eingabe("Typ ist WANDTABLET, HANDY oder PC.");

        var token = TokenDienst.NeuesGeraeteToken();
        var g = await db.Geraet.FirstOrDefaultAsync(x => x.Bezeichnung == bez);
        if (g is not null && g.TokenHash is not null)
            return Fehler.Konflikt("Ein Gerät mit dieser Bezeichnung ist schon registriert. Für ein neues Token: POST /geraete/{id}/token.");
        g ??= db.Geraet.Add(new Geraet { Bezeichnung = bez }).Entity;
        g.Typ = typ;
        g.Standort = e.Standort?.Trim();
        g.TokenHash = TokenDienst.Sha256Hex(token);
        g.RegistriertAm = DateTime.Now;
        g.Aktiv = true;
        await db.SaveChangesAsync();
        var (inhalt, qr) = Einrichtung(req, cfg, token);
        return Results.Created($"/api/v1/geraete/{g.Id}", new { g.Id, g.Bezeichnung, geraeteToken = token, einrichtung = inhalt, qrCode = qr, hinweis = "QR-Code jetzt mit dem Tablet scannen – er wird nicht noch einmal angezeigt." });
    }

    private static async Task<IResult> Sperren(MatAppDb db, int id)
    {
        var g = await db.Geraet.FindAsync((ushort)id);
        if (g is null) return Fehler.NichtGefunden("Gerät nicht gefunden.");
        g.Aktiv = false;
        await db.SaveChangesAsync();
        return Results.Ok(new { g.Id, g.Bezeichnung, g.Aktiv });
    }

    private static async Task<IResult> NeuesToken(MatAppDb db, int id, HttpRequest req, IConfiguration cfg)
    {
        var g = await db.Geraet.FindAsync((ushort)id);
        if (g is null) return Fehler.NichtGefunden("Gerät nicht gefunden.");
        var token = TokenDienst.NeuesGeraeteToken();
        g.TokenHash = TokenDienst.Sha256Hex(token);
        g.RegistriertAm = DateTime.Now;
        g.Aktiv = true;
        await db.SaveChangesAsync();
        var (inhalt, qr) = Einrichtung(req, cfg, token);
        return Results.Ok(new { g.Id, g.Bezeichnung, geraeteToken = token, einrichtung = inhalt, qrCode = qr });
    }

    private static async Task<IResult> Profile(HttpRequest req, MatAppDb db)
    {
        var geraet = await AuthEndpunkte.GeraetAusHeader(req, db);
        if (geraet is null || geraet.Typ != "WANDTABLET")
            return Fehler.Antwort(401, "Dieses Gerät ist nicht (mehr) registriert.", "GERAET");
        var jetzt = DateTime.Now;
        var profile = await db.Benutzer.AsNoTracking()
            .Where(b => b.Aktiv && b.Rollen.Any(r => r.Rolle!.Name == Rollen.Lager || r.Rolle!.Name == Rollen.Monteur))
            .OrderBy(b => b.Anzeigename)
            .Select(b => new
            {
                b.Id, Name = b.Anzeigename, PinGesetzt = b.PinHash != null,
                Rollen = b.Rollen.Where(r => r.Rolle!.Name == Rollen.Lager || r.Rolle!.Name == Rollen.Monteur).Select(r => r.Rolle!.Name).ToList(),
                Gesperrt = b.PinGesperrt, PauseBis = b.PinGesperrtBis > jetzt ? b.PinGesperrtBis : null,
            })
            .ToListAsync();
        return Results.Ok(new { geraet = geraet.Bezeichnung, profile });
    }
}
