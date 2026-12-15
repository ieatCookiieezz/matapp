using System.Security.Claims;
using MatApp.Api.Daten;
using MatApp.Api.Sicherheit;
using static MatApp.Api.Daten.StatusWerte;

namespace MatApp.Api.Dienste;

/// <summary>
/// Statusmodell und Rechtematrix aus A2 Kap. 4 – die Regeln stehen nur hier.
///   Rolle darf den Zielstatus grundsätzlich nicht setzen → 403
///   Zielstatus aus dem aktuellen Status nicht erreichbar  → 409
/// </summary>
public static class StatusRegeln
{
    private record Regel(string[] Von, Func<ClaimsPrincipal, Anforderung, bool> Darf, bool BrauchtKommentar);

    private static bool BueroOderGf(ClaimsPrincipal u) => u.HatRolle(Rollen.Buero, Rollen.GF) && !u.IstPinSitzung();
    private static bool Buero(ClaimsPrincipal u) => u.HatRolle(Rollen.Buero) && !u.IstPinSitzung();
    private static bool EigeneMonteur(ClaimsPrincipal u, Anforderung a) =>
        u.HatRolle(Rollen.Monteur) && a.AngefordertVon == u.BenutzerId();   // auch per PIN am Wandhandy
    private static bool LagerAmTablet(ClaimsPrincipal u) => u.HatRolle(Rollen.Lager) && u.IstPinSitzung();

    private static readonly Dictionary<string, Regel> Regeln = new()
    {
        [Rueckfrage]    = new(new[] { Angefordert }, (u, a) => BueroOderGf(u), true),
        [Angefordert]   = new(new[] { Rueckfrage },  (u, a) => EigeneMonteur(u, a) || Buero(u), false),
        [Freigegeben]   = new(new[] { Angefordert, Rueckfrage }, (u, a) => BueroOderGf(u), false),
        [Abgelehnt]     = new(new[] { Angefordert, Rueckfrage }, (u, a) => BueroOderGf(u), true),
        [Gepackt]       = new(new[] { Freigegeben }, (u, a) => LagerAmTablet(u), false),
        [Geliefert]     = new(new[] { Gepackt },     (u, a) => LagerAmTablet(u), false),
        [Abgeschlossen] = new(new[] { Geliefert },   (u, a) => BueroOderGf(u), false),
        // Stornieren: Monteur eigene bis zur Freigabe, Büro bis "Gepackt"
        [Storniert]     = new(new[] { Angefordert, Rueckfrage, Freigegeben, Gepackt },
                              (u, a) => Buero(u) || (EigeneMonteur(u, a) && a.Status is Angefordert or Rueckfrage), true),
    };

    /// <summary>null = erlaubt, sonst die Fehlerantwort.</summary>
    public static IResult? Pruefen(ClaimsPrincipal u, Anforderung a, string neu, string? kommentar)
    {
        if (!Regeln.TryGetValue(neu, out var r))
            return Fehler.Eingabe($"Unbekannter Status '{neu}'.");
        if (!r.Darf(u, a))
            return Fehler.Verboten($"Ihre Rolle darf den Status »{Text(neu)}« hier nicht setzen.");
        if (!r.Von.Contains(a.Status))
            return Fehler.Konflikt($"Von »{Text(a.Status)}« nach »{Text(neu)}« ist nicht möglich.", "STATUSWECHSEL");
        if (neu == Gepackt && a.UebernommenVon is null)
            return Fehler.Konflikt("Bitte die Bestellung zuerst unter »Bestellungen« übernehmen.", "NICHT_UEBERNOMMEN");
        if (r.BrauchtKommentar && string.IsNullOrWhiteSpace(kommentar))
            return Fehler.Eingabe(neu == Rueckfrage ? "Bitte die Rückfrage eintragen." : "Bitte eine Begründung angeben.");

        // Vier-Augen-Prinzip (A31): wer angefordert oder erfasst hat, entscheidet nicht selbst
        if (neu is Freigegeben or Abgelehnt or Rueckfrage)
        {
            var ich = u.BenutzerId();
            if (a.AngefordertVon == ich || a.ErfasstVon == ich)
                return Fehler.Antwort(403, "Vier-Augen-Prinzip: Eine selbst angelegte oder erfasste Anforderung muss jemand anderes entscheiden.", "VIER_AUGEN");
        }
        if (neu == Freigegeben && a.ProjektId is null)
            return Fehler.Eingabe("Freigabe erst, wenn ein Projekt zugeordnet ist.");
        return null;
    }

    public static bool InhaltAenderbar(string status) => status is Angefordert or Rueckfrage;

    public static string Text(string status) => status switch
    {
        Angefordert => "Angefordert",
        Rueckfrage => "Rückfrage",
        Freigegeben => "Freigegeben",
        Abgelehnt => "Abgelehnt",
        Gepackt => "Gepackt",
        Geliefert => "Geliefert",
        Abgeschlossen => "Abgeschlossen",
        Storniert => "Storniert",
        _ => status,
    };
}
