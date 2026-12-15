using MatApp.Api.Sicherheit;

namespace MatApp.Api.Dienste;

/// <summary>
/// Gleicht beim Start und danach alle 15 Minuten die Mitglieder der
/// GG_MatApp_*-Gruppen mit der Tabelle benutzer ab. Neue Personen erscheinen
/// so ohne eigene Anmeldung als Profilkachel am Wandtablet (PIN setzt der Admin).
/// </summary>
public class AdAbgleichDienst(IServiceScopeFactory scopes, AdDienst ad, ILogger<AdAbgleichDienst> log) : BackgroundService
{
    public static readonly TimeSpan Abstand = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stop);   // erst Datenbank und Kestrel starten lassen
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var (personen, aktiv) = await scope.ServiceProvider.GetRequiredService<BenutzerDienst>().AdAbgleichAsync(ad);
                log.LogInformation("AD-Abgleich: {Personen} Personen in GG_MatApp_*, {Aktiv} aktiv", personen, aktiv);
            }
            catch (Exception ex) { log.LogWarning(ex, "AD-Abgleich fehlgeschlagen – nächster Versuch in {Minuten} min", Abstand.TotalMinutes); }
            await Task.Delay(Abstand, stop);
        }
    }
}
