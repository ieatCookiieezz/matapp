using System.Text.Json;

namespace MatApp.App.Dienste;

/// <summary>
/// Sendet den Ausgang: alle 5 Minuten, solange die App offen ist, und sofort,
/// sobald wieder Netz da ist (A2 Kap. 6.2, A29). Dieselbe UUID wird beim
/// Wiederholen erneut gesendet – der Server legt nichts doppelt an (UA13).
/// </summary>
public class SyncDienst(ApiClient api, Speicher speicher)
{
    private readonly SemaphoreSlim _sperre = new(1, 1);
    private bool _gestartet;

    /// <summary>Ausgang hat sich geändert (Liste neu zeichnen).</summary>
    public event Action? Geaendert;
    /// <summary>Anforderung ist im Büro angekommen (Nr).</summary>
    public event Action<uint>? Angekommen;

    public void Starten()
    {
        if (_gestartet) return;
        _gestartet = true;
        Connectivity.Current.ConnectivityChanged += (_, e) =>
        {
            if (e.NetworkAccess == NetworkAccess.Internet) _ = SendenAsync();
        };
        Application.Current!.Dispatcher.StartTimer(TimeSpan.FromMinutes(5), () => { _ = SendenAsync(); return true; });
        _ = SendenAsync();
    }

    public async Task SendenAsync()
    {
        // Token und Person festhalten: Meldet sich am Wandhandy inzwischen jemand anderes an,
        // gehen die Einträge trotzdem mit der Anmeldung dessen raus, der sie erfasst hat.
        var token = api.Token;
        var ich = App.Ich?.Id;
        if (string.IsNullOrEmpty(token)) return;
        if (!await _sperre.WaitAsync(0)) return;   // läuft schon
        try
        {
            // Nur Einträge der angemeldeten Person – am Wandhandy nie unter fremdem Namen senden
            foreach (var e in (await speicher.AusgangAsync(ich)).Where(x => x.Zustand != "ANGEKOMMEN").OrderBy(x => x.ErstelltAm))
            {
                try
                {
                    var id = Guid.Parse(e.Id);
                    if (e.Zustand is "WARTET" or "SENDET")
                    {
                        e.Zustand = "SENDET"; e.LetzterFehler = null;
                        await speicher.SpeichernAsync(e); Geaendert?.Invoke();
                        var daten = JsonSerializer.Deserialize<AnforderungSenden>(e.Json, ApiClient.Json)!;
                        var antwort = await api.AnforderungSpeichernAsync(id, daten, token);
                        e.Nr = antwort.Nr;
                        e.Zustand = "FOTOS";
                        await speicher.SpeichernAsync(e);
                    }
                    foreach (var f in (await speicher.FotosAsync(e.Id)).Where(f => !f.Gesendet))
                    {
                        await api.FotoHochladenAsync(id, Guid.Parse(f.Id), f.Pfad, f.Sha256, f.AufgenommenAm, token);
                        f.Gesendet = true;
                        await speicher.SpeichernAsync(f);
                    }
                    e.Zustand = "ANGEKOMMEN";
                    await speicher.SpeichernAsync(e);
                    Angekommen?.Invoke(e.Nr ?? 0);
                    await speicher.AusgangEntfernenAsync(e.Id);   // Fotos liegen jetzt auf dem Server
                }
                catch (ApiFehler f)
                {
                    e.Zustand = e.Zustand == "SENDET" ? "WARTET" : e.Zustand;
                    e.LetzterFehler = f.KeinNetz ? null : f.Message;
                    await speicher.SpeichernAsync(e);
                    if (f.KeinNetz || f.Status == 401) break;   // ohne Netz/Anmeldung die übrigen nicht versuchen
                }
                finally { Geaendert?.Invoke(); }
            }
        }
        finally { _sperre.Release(); }
    }

    /// <summary>Artikel (nur Änderungen) und Projekte holen – für die Auswahl ohne Netz.</summary>
    public async Task StammdatenAsync()
    {
        try
        {
            DateTime? seit = Preferences.Default.ContainsKey("artikelStand") ? Preferences.Default.Get("artikelStand", DateTime.MinValue) : null;
            var a = await api.ArtikelAsync(seit);
            await speicher.ArtikelAbgleichenAsync(a.Artikel);
            Preferences.Default.Set("artikelStand", a.Stand);
            await speicher.ProjekteSetzenAsync(await api.ProjekteAsync());
        }
        catch (ApiFehler) { /* ohne Netz: lokale Kopie reicht */ }
    }
}
