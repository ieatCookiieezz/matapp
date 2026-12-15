using MatApp.Api.Daten;
using MatApp.Api.Sicherheit;
using Microsoft.EntityFrameworkCore;

namespace MatApp.Api.Dienste;

/// <summary>
/// Spiegelt AD-Konto und Rollen in die Tabellen benutzer / benutzer_rolle
/// (Rollen werden nie in der App gepflegt, nur über GG_MatApp_*).
/// </summary>
public class BenutzerDienst(MatAppDb db)
{
    /// <summary>
    /// Alle Mitglieder der GG_MatApp_*-Gruppen aus dem AD übernehmen und Personen,
    /// die keine Gruppe mehr haben, abgleichen. So stehen am Wandtablet alle Profile
    /// bereit, ohne dass sich jemand vorher mit dem Windows-Konto anmelden muss.
    /// </summary>
    public async Task<(int personen, int aktiv)> AdAbgleichAsync(AdDienst ad)
    {
        var gruppen = await db.Rolle.AsNoTracking().Select(r => r.AdGruppe).ToListAsync();
        var konten = ad.KontenInGruppen(gruppen);
        foreach (var k in konten) await AbgleichenAsync(k, anmeldung: false);

        // Wer nicht mehr in einer Gruppe ist: Rollen entfernen bzw. als ausgeschieden markieren
        var gefunden = konten.Select(k => k.Login).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var uebrige = await db.Benutzer.Where(b => b.Aktiv).Select(b => b.AdLogin).ToListAsync();
        foreach (var login in uebrige.Where(l => !gefunden.Contains(l)))
        {
            var k = ad.Lesen(login);
            if (k is not null) await AbgleichenAsync(k, anmeldung: false);
            else
            {
                var b = await db.Benutzer.FirstAsync(x => x.AdLogin == login);
                b.Aktiv = false;
                await db.SaveChangesAsync();
            }
        }
        return (konten.Count, konten.Count(k => k.Aktiv));
    }

    public async Task<(Benutzer benutzer, List<string> rollen)> AbgleichenAsync(AdKonto ad, bool anmeldung = true)
    {
        var alleRollen = await db.Rolle.AsNoTracking().ToListAsync();
        var gruppen = new HashSet<string>(ad.Gruppen, StringComparer.OrdinalIgnoreCase);
        var sollRollen = alleRollen.Where(r => gruppen.Contains(r.AdGruppe)).ToList();

        var b = await db.Benutzer.Include(x => x.Rollen).FirstOrDefaultAsync(x => x.AdLogin == ad.Login);
        if (b is null)
        {
            b = new Benutzer { AdLogin = ad.Login };
            db.Benutzer.Add(b);
        }
        b.Anzeigename = ad.Anzeigename;
        b.Aktiv = ad.Aktiv;
        if (anmeldung) b.LetzteAnmeldung = DateTime.Now;

        var sollIds = sollRollen.Select(r => r.Id).ToHashSet();
        foreach (var weg in b.Rollen.Where(r => !sollIds.Contains(r.RolleId)).ToList())
            b.Rollen.Remove(weg);
        foreach (var id in sollIds.Where(id => b.Rollen.All(r => r.RolleId != id)))
            b.Rollen.Add(new BenutzerRolle { RolleId = id });

        await db.SaveChangesAsync();
        return (b, sollRollen.Select(r => r.Name).ToList());
    }

    public static string? Startseite(IReadOnlyCollection<string> rollen) =>
        rollen.Contains(Rollen.Buero) || rollen.Contains(Rollen.GF) ? "/buero.html"
        : rollen.Contains(Rollen.Admin) ? "/buero.html#geraete"
        : rollen.Contains(Rollen.Monteur) || rollen.Contains(Rollen.Lager) ? "/konto.html"   // Arbeit in der Android-App
        : null;
}

/// <summary>Einheitliche Fehlerantworten: { fehler, code } – die Oberflächen zeigen "fehler" direkt an.</summary>
public static class Fehler
{
    public static IResult Antwort(int status, string text, string? code = null) =>
        Results.Json(new { fehler = text, code }, statusCode: status);

    public static IResult Eingabe(string text) => Antwort(400, text, "EINGABE");
    public static IResult Verboten(string text = "Dafür fehlt die Rolle.") => Antwort(403, text, "ROLLE");
    public static IResult NichtGefunden(string text = "Nicht gefunden.") => Antwort(404, text, "NICHT_GEFUNDEN");
    public static IResult Konflikt(string text, string code = "KONFLIKT") => Antwort(409, text, code);
}
