using System.Text.Json;
using SQLite;

namespace MatApp.App.Dienste;

// ---------------------------------------------------------------------
// Lokaler Speicher (SQLite) – damit ohne Netz keine Eingabe verloren geht (UA13)
// Auf dem Gerät liegen nur: eigene, noch nicht gesendete Anforderungen,
// der letzte bekannte Stand der eigenen Anforderungen, Artikel und Projekte.
// ---------------------------------------------------------------------

/// <summary>Anforderung im Ausgang (Sendestatus UA6).</summary>
public class AusgangEintrag
{
    [PrimaryKey] public string Id { get; set; } = "";
    public string Json { get; set; } = "";
    public DateTime ErstelltAm { get; set; }
    /// <summary>WARTET (noch nicht gesendet), SENDET, FOTOS (Daten da, Fotos fehlen), ANGEKOMMEN</summary>
    public string Zustand { get; set; } = "WARTET";
    public uint? Nr { get; set; }
    public string? LetzterFehler { get; set; }
    public string Kurztext { get; set; } = "";
    /// <summary>Für die Karte »Nr. – · Eltville« / »OSB-Platte, Schrauben« solange noch keine Nummer da ist.</summary>
    public string? Ort { get; set; }
    public string? Artikeltext { get; set; }
    /// <summary>Wer die Anforderung erfasst hat. Am Wandhandy (mehrere Personen) wird nur mit
    /// dessen Anmeldung gesendet; null = ältere Einträge vom persönlichen Handy.</summary>
    public uint? BenutzerId { get; set; }
}

public class AusgangFoto
{
    [PrimaryKey] public string Id { get; set; } = "";
    [Indexed] public string AnforderungId { get; set; } = "";
    public string Pfad { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public DateTime AufgenommenAm { get; set; }
    public bool Gesendet { get; set; }
}

public class ArtikelCache
{
    [PrimaryKey] public uint Id { get; set; }
    public string ArtikelNr { get; set; } = "";
    public string Bezeichnung { get; set; } = "";
    public string Einheit { get; set; } = "";
    public string Typ { get; set; } = "";
    public bool Aktiv { get; set; }
    public DateTime? ZuletztVerwendet { get; set; }
}

public class ProjektCache
{
    [PrimaryKey] public uint Id { get; set; }
    public string ProjektNr { get; set; } = "";
    public string Bezeichnung { get; set; } = "";
    public string BaustelleOrt { get; set; } = "";
}

/// <summary>Letzter bekannter Stand vom Server (Anzeige ohne Netz: »Stand 10:42 Uhr«).</summary>
public class StandCache
{
    [PrimaryKey] public string Schluessel { get; set; } = "";
    public string Json { get; set; } = "";
    public DateTime Stand { get; set; }
}

public class Speicher
{
    private readonly SQLiteAsyncConnection _db;

    /// <summary>SQLite-Datei auf dem Gerät (wird in »Auf dem Handy gespeichert« angezeigt).</summary>
    public static string DbPfad => Path.Combine(FileSystem.AppDataDirectory, "matapp.db3");

    public Speicher()
    {
        _db = new SQLiteAsyncConnection(DbPfad);
    }

    public async Task InitAsync()
    {
        await _db.CreateTableAsync<AusgangEintrag>();
        await _db.CreateTableAsync<AusgangFoto>();
        await _db.CreateTableAsync<ArtikelCache>();
        await _db.CreateTableAsync<ProjektCache>();
        await _db.CreateTableAsync<StandCache>();
    }

    public static string FotoOrdner
    {
        get { var p = Path.Combine(FileSystem.AppDataDirectory, "fotos"); Directory.CreateDirectory(p); return p; }
    }

    // ---- Ausgang ----
    public Task<List<AusgangEintrag>> AusgangAsync() => _db.Table<AusgangEintrag>().OrderByDescending(a => a.ErstelltAm).ToListAsync();
    /// <summary>Ausgang einer Person (plus ältere Einträge ohne Zuordnung).</summary>
    public async Task<List<AusgangEintrag>> AusgangAsync(uint? benutzerId) =>
        (await AusgangAsync()).Where(a => a.BenutzerId is null || a.BenutzerId == benutzerId).ToList();
    public Task<List<AusgangFoto>> FotosAsync(string anforderungId) => _db.Table<AusgangFoto>().Where(f => f.AnforderungId == anforderungId).ToListAsync();
    public Task SpeichernAsync(AusgangEintrag e) => _db.InsertOrReplaceAsync(e);
    public Task SpeichernAsync(AusgangFoto f) => _db.InsertOrReplaceAsync(f);

    public async Task AusgangEntfernenAsync(string id)
    {
        foreach (var f in await FotosAsync(id))
        {
            try { File.Delete(f.Pfad); } catch { }
            await _db.DeleteAsync(f);
        }
        await _db.DeleteAsync<AusgangEintrag>(id);
    }

    // ---- Stammdaten ----
    public async Task ArtikelAbgleichenAsync(List<ArtikelDto> liste)
    {
        foreach (var a in liste)
        {
            var alt = await _db.FindAsync<ArtikelCache>(a.Id);
            await _db.InsertOrReplaceAsync(new ArtikelCache
            {
                Id = a.Id, ArtikelNr = a.ArtikelNr, Bezeichnung = a.Bezeichnung, Einheit = a.Einheit, Typ = a.Typ,
                Aktiv = a.Aktiv, ZuletztVerwendet = alt?.ZuletztVerwendet,
            });
        }
    }
    public Task<List<ArtikelCache>> ArtikelAsync() => _db.Table<ArtikelCache>().Where(a => a.Aktiv).ToListAsync();
    public async Task ArtikelVerwendetAsync(uint id)
    {
        var a = await _db.FindAsync<ArtikelCache>(id);
        if (a is null) return;
        a.ZuletztVerwendet = DateTime.Now;
        await _db.UpdateAsync(a);
    }
    public async Task ProjekteSetzenAsync(List<ProjektDto> liste)
    {
        await _db.DeleteAllAsync<ProjektCache>();
        await _db.InsertAllAsync(liste.Select(p => new ProjektCache { Id = p.Id, ProjektNr = p.ProjektNr, Bezeichnung = p.Bezeichnung, BaustelleOrt = p.BaustelleOrt }));
    }
    public Task<List<ProjektCache>> ProjekteAsync() => _db.Table<ProjektCache>().OrderBy(p => p.ProjektNr).ToListAsync();

    // ---- letzter Stand ----
    public Task StandSetzenAsync<T>(string schluessel, T wert) =>
        _db.InsertOrReplaceAsync(new StandCache { Schluessel = schluessel, Json = JsonSerializer.Serialize(wert, ApiClient.Json), Stand = DateTime.Now });
    public async Task<(T? wert, DateTime? stand)> StandAsync<T>(string schluessel)
    {
        var s = await _db.FindAsync<StandCache>(schluessel);
        return s is null ? (default, null) : (JsonSerializer.Deserialize<T>(s.Json, ApiClient.Json), s.Stand);
    }

    public async Task AllesLoeschenAsync()
    {
        await _db.DeleteAllAsync<AusgangEintrag>();
        await _db.DeleteAllAsync<AusgangFoto>();
        await _db.DeleteAllAsync<StandCache>();
        await _db.DeleteAllAsync<ProjektCache>();
        await _db.DeleteAllAsync<ArtikelCache>();
        try { Directory.Delete(FotoOrdner, true); } catch { }
        Preferences.Default.Remove("artikelStand");
    }
}
