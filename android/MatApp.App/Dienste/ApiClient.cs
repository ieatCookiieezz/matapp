using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MatApp.App.Dienste;

/// <summary>Fehler der API mit der Meldung, die der Nutzer sehen soll.</summary>
public class ApiFehler(int status, string text, string? code = null) : Exception(text)
{
    public int Status { get; } = status;
    public string? Code { get; } = code;
    /// <summary>true = kein Netz / Server nicht erreichbar → später erneut versuchen</summary>
    public bool KeinNetz => Status == 0;
}

/// <summary>Einziger Zugang zum Server: nur HTTPS zur REST-API, nie direkt zur Datenbank (Systemarchitektur 1.3).</summary>
public class ApiClient
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    // IP statt matapp.holzbauer.local: Android löst ».local« per mDNS auf, nicht über den DNS des DC.
    // Das Serverzertifikat enthält die IP als SAN; änderbar in »Einstellungen«.
    public const string StandardServer = "https://10.93.128.121";

    public string Server
    {
        get => Preferences.Default.Get("server", StandardServer);
        set => Preferences.Default.Set("server", value.Trim().TrimEnd('/'));
    }

    // Token: Monteur (lange Sitzung, sicher gespeichert) bzw. PIN-Sitzung am Tablet (nur im Speicher)
    public string? Token { get; set; }
    public string? GeraeteToken { get; set; }

    private Uri Url(string pfad) => new(Server + "/api/v1" + pfad);

    private async Task<HttpResponseMessage> Senden(HttpMethod m, string pfad, HttpContent? inhalt = null, string? token = null)
    {
        var req = new HttpRequestMessage(m, Url(pfad)) { Content = inhalt };
        var t = token ?? Token;
        if (!string.IsNullOrEmpty(t)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t);
        if (!string.IsNullOrEmpty(GeraeteToken)) req.Headers.Add("X-Geraete-Token", GeraeteToken);
        HttpResponseMessage r;
        try { r = await _http.SendAsync(req); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or WebException)
        {
            throw new ApiFehler(0, "Keine Verbindung zum Server. Die App versucht es automatisch erneut.");
        }
        if (r.IsSuccessStatusCode) return r;

        string text = $"Fehler {(int)r.StatusCode}";
        string? code = null;
        try
        {
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            if (doc.RootElement.TryGetProperty("fehler", out var f)) text = f.GetString() ?? text;
            if (doc.RootElement.TryGetProperty("code", out var c)) code = c.GetString();
        }
        catch { /* keine JSON-Antwort */ }
        if (r.StatusCode == HttpStatusCode.ServiceUnavailable && code is null) throw new ApiFehler(0, "Server in Wartung – später erneut versuchen.");
        throw new ApiFehler((int)r.StatusCode, text, code);
    }

    private async Task<T> Lesen<T>(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<T>(Json))!;

    private static JsonContent Als(object o) => JsonContent.Create(o, o.GetType(), options: Json);

    // ---- Anmeldung ----
    public async Task<Gesundheit> HealthAsync() => await Lesen<Gesundheit>(await Senden(HttpMethod.Get, "/health"));
    public async Task<AnmeldeAntwort> AnmeldenAsync(string benutzer, string kennwort) =>
        await Lesen<AnmeldeAntwort>(await Senden(HttpMethod.Post, "/auth/token", Als(new { benutzername = benutzer, kennwort })));
    public async Task<AnmeldeAntwort> ErneuernAsync() => await Lesen<AnmeldeAntwort>(await Senden(HttpMethod.Post, "/auth/erneuern"));

    // ---- Stammdaten ----
    public async Task<ArtikelListe> ArtikelAsync(DateTime? geaendertSeit) =>
        await Lesen<ArtikelListe>(await Senden(HttpMethod.Get, "/artikel" + (geaendertSeit is { } s ? "?geaendertSeit=" + Uri.EscapeDataString(s.ToUniversalTime().ToString("o")) : "")));
    public async Task<List<ProjektDto>> ProjekteAsync() => await Lesen<List<ProjektDto>>(await Senden(HttpMethod.Get, "/projekte"));

    // ---- Anforderungen (Monteur) ----
    public async Task<List<AnforderungKurz>> AnforderungenAsync() => await Lesen<List<AnforderungKurz>>(await Senden(HttpMethod.Get, "/anforderungen"));
    public async Task<AnforderungDetail> DetailAsync(Guid id) => await Lesen<AnforderungDetail>(await Senden(HttpMethod.Get, $"/anforderungen/{id}"));
    public async Task<AnforderungDetail> AnforderungSpeichernAsync(Guid id, AnforderungSenden a, string? token = null) =>
        await Lesen<AnforderungDetail>(await Senden(HttpMethod.Put, $"/anforderungen/{id}", Als(a), token));
    public async Task FotoHochladenAsync(Guid anforderung, Guid fotoId, string pfad, string sha256, DateTime aufgenommen, string? token = null)
    {
        using var form = new MultipartFormDataContent();
        var datei = new ByteArrayContent(await File.ReadAllBytesAsync(pfad));
        datei.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(datei, "datei", Path.GetFileName(pfad));
        form.Add(new StringContent(fotoId.ToString()), "fotoId");
        form.Add(new StringContent(sha256), "sha256");
        form.Add(new StringContent(aufgenommen.ToUniversalTime().ToString("o")), "aufgenommenAm");
        await Senden(HttpMethod.Post, $"/anforderungen/{anforderung}/fotos", form, token);
    }
    public async Task<AnforderungDetail> NachrichtAsync(Guid id, string text) =>
        await Lesen<AnforderungDetail>(await Senden(HttpMethod.Post, $"/anforderungen/{id}/nachrichten", Als(new { text })));
    public async Task StatusAsync(Guid id, string neuerStatus, uint version, string? kommentar = null, string? token = null) =>
        await Senden(HttpMethod.Post, $"/anforderungen/{id}/status", Als(new { neuerStatus, version, kommentar }), token);

    // ---- Wandtablet ----
    public async Task<ProfileAntwort> ProfileAsync() => await Lesen<ProfileAntwort>(await Senden(HttpMethod.Get, "/geraete/profile", token: ""));
    public async Task<PinAntwort> PinAnmeldenAsync(uint benutzerId, string pin) =>
        await Lesen<PinAntwort>(await Senden(HttpMethod.Post, "/auth/pin", Als(new { benutzerId, pin }), token: ""));
    public async Task<Packliste> PacklisteAsync(string status, string token) =>
        await Lesen<Packliste>(await Senden(HttpMethod.Get, "/packliste?status=" + status, token: token));
    /// <summary>Lager: freigegebene Bestellung übernehmen (→ »Zu packen«) bzw. zurückgeben.</summary>
    public async Task UebernehmenAsync(Guid id, uint version, bool uebernehmen, string token) =>
        await Senden(HttpMethod.Post, $"/anforderungen/{id}/" + (uebernehmen ? "uebernehmen" : "zurueckgeben"), Als(new { version }), token);
    /// <summary>Wer kein Profil hat: Ticket an den Administrator.</summary>
    public async Task ZugangAnfragenAsync(ZugangsanfrageSenden z) =>
        await Senden(HttpMethod.Post, "/geraete/zugangsanfrage", Als(z), token: "");

    // ---- Fotos (mit Anmeldung laden, für die Vorschau im Detail) ----
    public async Task<byte[]> FotoLadenAsync(string url)
    {
        var pfad = url.StartsWith("/api/v1") ? url["/api/v1".Length..] : url;
        return await (await Senden(HttpMethod.Get, pfad)).Content.ReadAsByteArrayAsync();
    }
}
