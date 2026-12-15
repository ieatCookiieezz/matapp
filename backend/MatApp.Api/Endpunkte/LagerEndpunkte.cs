using System.Security.Claims;
using MatApp.Api.Daten;
using MatApp.Api.Dienste;
using MatApp.Api.Sicherheit;
using Microsoft.EntityFrameworkCore;
using static MatApp.Api.Daten.StatusWerte;

namespace MatApp.Api.Endpunkte;

public record GeraetEingabe(string Bezeichnung, string? Typ, string? Standort);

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
    }

    private static async Task<IResult> Packliste(MatAppDb db, ClaimsPrincipal u, string? status)
    {
        if (!u.IstPinSitzung()) return Fehler.Verboten("Die Packliste gibt es nur am registrierten Wandtablet nach PIN.");
        var s = (status ?? Freigegeben).ToUpperInvariant();
        if (s is not (Freigegeben or Gepackt)) return Fehler.Eingabe("status ist FREIGEGEBEN oder GEPACKT.");
        var heute = DateOnly.FromDateTime(DateTime.Today);

        var liste = await db.Anforderung.AsNoTracking()
            .Where(a => a.Status == s)
            .OrderByDescending(a => a.Dringlichkeit == "EILIG")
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

    private static async Task<IResult> Registrieren(MatAppDb db, GeraetEingabe e)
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
        return Results.Created($"/api/v1/geraete/{g.Id}", new { g.Id, g.Bezeichnung, geraeteToken = token, hinweis = "Token jetzt am Tablet eingeben – es wird nicht noch einmal angezeigt." });
    }

    private static async Task<IResult> Sperren(MatAppDb db, int id)
    {
        var g = await db.Geraet.FindAsync((ushort)id);
        if (g is null) return Fehler.NichtGefunden("Gerät nicht gefunden.");
        g.Aktiv = false;
        await db.SaveChangesAsync();
        return Results.Ok(new { g.Id, g.Bezeichnung, g.Aktiv });
    }

    private static async Task<IResult> NeuesToken(MatAppDb db, int id)
    {
        var g = await db.Geraet.FindAsync((ushort)id);
        if (g is null) return Fehler.NichtGefunden("Gerät nicht gefunden.");
        var token = TokenDienst.NeuesGeraeteToken();
        g.TokenHash = TokenDienst.Sha256Hex(token);
        g.RegistriertAm = DateTime.Now;
        g.Aktiv = true;
        await db.SaveChangesAsync();
        return Results.Ok(new { g.Id, g.Bezeichnung, geraeteToken = token });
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
