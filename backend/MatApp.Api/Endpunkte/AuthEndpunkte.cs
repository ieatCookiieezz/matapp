using System.Security.Claims;
using MatApp.Api.Daten;
using MatApp.Api.Dienste;
using MatApp.Api.Sicherheit;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.EntityFrameworkCore;

namespace MatApp.Api.Endpunkte;

public record AnmeldeEingabe(string Benutzername, string Kennwort);
public record PinAnmeldeEingabe(uint BenutzerId, string Pin);
public record PinEingabe(string Pin);

public static class AuthEndpunkte
{
    public const string GeraeteHeader = "X-Geraete-Token";

    public static void Map(RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Anmeldung");

        auth.MapPost("/token", Token).AllowAnonymous()
            .WithSummary("AD-Benutzer und Kennwort prüfen, Token ausgeben (Handy, Büro-Ausweichweg)");
        auth.MapGet("/windows", Windows)
            .RequireAuthorization(p => p.AddAuthenticationSchemes(NegotiateDefaults.AuthenticationScheme).RequireAuthenticatedUser())
            .WithSummary("Automatische Windows-Anmeldung (Kerberos/NTLM) am Büro-PC, gibt Token aus");
        auth.MapPost("/erneuern", Erneuern).RequireAuthorization()
            .WithSummary("Token erneuern; liest dabei die AD-Gruppen neu");
        auth.MapPost("/pin", Pin).AllowAnonymous()
            .WithSummary("Wandtablet: Profil und PIN prüfen, kurze Sitzung starten; Sperre nach 5/10 Fehlversuchen");

        var me = api.MapGroup("/me").WithTags("Anmeldung").RequireAuthorization();
        me.MapGet("", Ich).WithSummary("Eigener Name und Rollen; bestimmt die Startseite");
        me.MapPut("/pin", PinSetzen).WithSummary("Entfallen: Die PIN richtet nur der Administrator ein (PUT /benutzer/{id}/pin) – antwortet 403");
    }

    private static async Task<IResult> Ausgeben(BenutzerDienst bd, TokenDienst td, AdKonto ad)
    {
        if (!ad.Aktiv) return Fehler.Antwort(401, "Das Windows-Konto ist gesperrt oder abgelaufen.", "KONTO_GESPERRT");
        var (b, rollen) = await bd.AbgleichenAsync(ad);
        if (rollen.Count == 0)
            return Fehler.Antwort(403, "Ihr Konto ist für die MatApp nicht freigeschaltet (keine Gruppe GG_MatApp_*).", "KEINE_ROLLE");
        var (token, ablauf) = td.Ausstellen(b.Id, b.AdLogin, b.Anzeigename, rollen, "ad");
        return Results.Ok(new
        {
            token, ablauf,
            benutzer = new { b.Id, login = b.AdLogin, name = b.Anzeigename, rollen, pinGesetzt = b.PinHash != null },
            startseite = BenutzerDienst.Startseite(rollen),
        });
    }

    private static async Task<IResult> Token(AnmeldeEingabe e, AdDienst ad, BenutzerDienst bd, TokenDienst td)
    {
        if (string.IsNullOrWhiteSpace(e.Benutzername) || string.IsNullOrEmpty(e.Kennwort))
            return Fehler.Eingabe("Benutzername und Kennwort eingeben.");
        AdKonto? konto;
        try { konto = ad.Anmelden(e.Benutzername, e.Kennwort); }
        catch (AdNichtErreichbarException) { return Fehler.Antwort(503, "Anmeldeserver nicht erreichbar. Bitte später erneut versuchen.", "AD"); }
        if (konto is null) return Fehler.Antwort(401, "Benutzername oder Kennwort falsch.", "ANMELDUNG");
        return await Ausgeben(bd, td, konto);
    }

    private static async Task<IResult> Windows(ClaimsPrincipal u, AdDienst ad, BenutzerDienst bd, TokenDienst td)
    {
        var konto = ad.Lesen(u.Identity?.Name ?? "");
        if (konto is null) return Fehler.Antwort(401, "Windows-Konto unbekannt.", "ANMELDUNG");
        return await Ausgeben(bd, td, konto);
    }

    private static async Task<IResult> Erneuern(ClaimsPrincipal u, AdDienst ad, BenutzerDienst bd, TokenDienst td)
    {
        if (u.IstPinSitzung()) return Fehler.Verboten("PIN-Sitzungen werden nicht erneuert.");
        var konto = ad.Lesen(u.Login());
        if (konto is null) return Fehler.Antwort(401, "Konto nicht mehr vorhanden.", "ANMELDUNG");
        return await Ausgeben(bd, td, konto);
    }

    private static async Task<IResult> Ich(ClaimsPrincipal u, MatAppDb db)
    {
        var b = await db.Benutzer.AsNoTracking().FirstAsync(x => x.Id == u.BenutzerId());
        var rollen = u.FindAll(Claims.Rolle).Select(c => c.Value).ToList();
        return Results.Ok(new
        {
            b.Id, login = b.AdLogin, name = b.Anzeigename, rollen,
            art = u.FindFirstValue(Claims.Art), geraet = u.GeraetId(),
            pinGesetzt = b.PinHash != null,
            startseite = BenutzerDienst.Startseite(rollen),
        });
    }

    /// <summary>null = PIN in Ordnung, sonst die Meldung für die Oberfläche.</summary>
    public static string? PinFehler(string? pin)
    {
        if (pin is null || !PinHasher.IstGueltig(pin)) return "Die PIN besteht aus 4 bis 6 Ziffern.";
        if (pin.Distinct().Count() == 1 || "0123456789".Contains(pin) || "9876543210".Contains(pin))
            return "Die PIN ist zu einfach (keine 1111 oder 1234).";
        return null;
    }

    // Seit 15.12.2026 richtet nur der Administrator PINs ein (PUT /benutzer/{id}/pin).
    // Der alte Weg antwortet mit einem Hinweis, damit ältere App-Fassungen ihn anzeigen.
    private static IResult PinSetzen() =>
        Fehler.Verboten("Die PIN richtet der Administrator ein (Büro-Oberfläche → Personen / PIN). Bitte dort ein Ticket stellen.");

    // -----------------------------------------------------------------
    // Wandtablet: Gerätetoken im Header + Profil + PIN (A2 Kap. 1.2, 4.2)
    // -----------------------------------------------------------------
    public static async Task<Geraet?> GeraetAusHeader(HttpRequest req, MatAppDb db)
    {
        var token = req.Headers[GeraeteHeader].ToString();
        if (string.IsNullOrEmpty(token)) return null;
        var hash = TokenDienst.Sha256Hex(token);
        var g = await db.Geraet.FirstOrDefaultAsync(x => x.TokenHash == hash && x.Aktiv);
        if (g is not null && (g.LetzterKontakt is null || g.LetzterKontakt < DateTime.Now.AddMinutes(-1)))
        {
            g.LetzterKontakt = DateTime.Now;
            await db.SaveChangesAsync();
        }
        return g;
    }

    private static async Task<IResult> Pin(HttpRequest req, PinAnmeldeEingabe e, MatAppDb db, AdDienst ad, BenutzerDienst bd, TokenDienst td)
    {
        var geraet = await GeraetAusHeader(req, db);
        if (geraet is null || geraet.Typ != "WANDTABLET")
            return Fehler.Antwort(401, "Dieses Gerät ist nicht (mehr) registriert.", "GERAET");

        var b = await db.Benutzer.FirstOrDefaultAsync(x => x.Id == e.BenutzerId && x.Aktiv);
        if (b is null || b.PinHash is null) return Fehler.Antwort(401, "Für dieses Profil ist keine PIN festgelegt.", "KEINE_PIN");

        var jetzt = DateTime.Now;
        if (b.PinGesperrt)
            return Fehler.Antwort(403, "Profil gesperrt nach 10 Fehlversuchen. Büro oder Admin muss entsperren.", "PIN_GESPERRT");
        if (b.PinGesperrtBis > jetzt)
            return Fehler.Antwort(403, $"Zu viele Fehlversuche. Wieder möglich um {b.PinGesperrtBis:HH:mm} Uhr.", "PIN_PAUSE");

        if (!PinHasher.Pruefen(e.Pin ?? "", b.PinHash))
        {
            b.PinFehlversuche++;
            string text;
            if (b.PinFehlversuche >= 10) { b.PinGesperrt = true; text = "PIN falsch. Profil ist jetzt gesperrt – bitte Büro melden."; }
            else if (b.PinFehlversuche % 5 == 0) { b.PinGesperrtBis = jetzt.AddMinutes(5); text = "PIN falsch. Profil für 5 Minuten gesperrt."; }
            else text = $"PIN falsch. Noch {5 - b.PinFehlversuche % 5} Versuch(e) bis zur Pause.";
            await db.SaveChangesAsync();
            return Fehler.Antwort(401, text, "PIN_FALSCH");
        }

        // PIN ersetzt nur das Kennwort, nicht die Prüfung im AD
        AdKonto? konto;
        try { konto = ad.Lesen(b.AdLogin); }
        catch (AdNichtErreichbarException) { return Fehler.Antwort(503, "Anmeldeserver nicht erreichbar.", "AD"); }
        if (konto is null || !konto.Aktiv) return Fehler.Antwort(401, "Windows-Konto gesperrt.", "KONTO_GESPERRT");
        var (_, rollen) = await bd.AbgleichenAsync(konto);
        // Am Wandhandy nur die Rollen, die dort eine Ansicht haben. Büro/GF/Admin bleiben
        // dem Windows-Konto vorbehalten – eine PIN öffnet nie Büro-Rechte.
        var pinRollen = rollen.Where(r => r is Rollen.Monteur or Rollen.Lager).ToArray();
        if (pinRollen.Length == 0) return Fehler.Antwort(403, "Am Wandhandy nur für Monteur oder Lager.", "KEINE_ROLLE");

        b.PinFehlversuche = 0;
        b.PinGesperrtBis = null;
        await db.SaveChangesAsync();
        var monteur = pinRollen.Contains(Rollen.Monteur);
        var (token, ablauf) = td.Ausstellen(b.Id, b.AdLogin, b.Anzeigename, pinRollen, "pin", geraet.Id,
            monteur ? td.Optionen.MinutenPinMonteur : td.Optionen.MinutenPin);
        return Results.Ok(new
        {
            token, ablauf, benutzer = new { b.Id, name = b.Anzeigename }, rollen = pinRollen,
            abmeldenNachSekunden = monteur ? 300 : 120,
        });
    }
}
