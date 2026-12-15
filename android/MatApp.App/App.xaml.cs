using MatApp.App.Dienste;
using MatApp.App.Seiten;

namespace MatApp.App;

/// <summary>
/// Eine App, zwei Startseiten (Systemarchitektur 1.1):
///   als Wandtablet eingerichtet → Profilkacheln (Monteur und Lager, PIN)
///   mit AD-Konto angemeldet     → Monteur (Liste der eigenen Anforderungen)
///   sonst                       → Einrichten: QR-Code (Wandtablet) oder Windows-Anmeldung (eigenes Handy)
/// </summary>
public partial class App : Application
{
    public static ApiClient Api { get; } = new();
    public static Speicher Speicher { get; } = new();
    public static SyncDienst Sync { get; } = new(Api, Speicher);
    public static BenutzerInfo? Ich { get; set; }

    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Light;
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new NavigationPage(new LadeSeite()) { BarBackgroundColor = Ui.Ui.Blau, BarTextColor = Colors.White });

    /// <summary>Einrichtungs-Link (matapp://einrichten…), den die Kamera-App beim Scannen des QR-Codes öffnet.</summary>
    private static string? _offenerLink;
    private static bool _gestartet;

    public static void LinkEmpfangen(string link)
    {
        _offenerLink = link;
        // App läuft schon: gleich zur Einrichtung; sonst übernimmt StartseiteZeigenAsync den Link
        if (_gestartet) MainThread.BeginInvokeOnMainThread(() => WurzelSetzen(new EinrichtenSeite(LinkAbholen())));
    }

    private static string? LinkAbholen() { var l = _offenerLink; _offenerLink = null; return l; }

    /// <summary>Startseite je nach Modus und Anmeldung wählen.</summary>
    public static async Task StartseiteZeigenAsync()
    {
        await Speicher.InitAsync();
        _gestartet = true;
        if (LinkAbholen() is { } link)
        {
            // gespeichertes Gerätetoken trotzdem laden: schlägt die neue Einrichtung fehl, bleibt die alte
            Api.GeraeteToken = await SecureStorage.Default.GetAsync("geraetToken");
            WurzelSetzen(new EinrichtenSeite(link));
            return;
        }
        Page start;
        var geraet = await SecureStorage.Default.GetAsync("geraetToken");
        if (!string.IsNullOrEmpty(geraet))
        {
            Api.GeraeteToken = geraet;
            start = new ProfilSeite();
        }
        else
        {
            Api.Token = await SecureStorage.Default.GetAsync("token");
            var ich = Preferences.Default.Get("ich", "");
            if (!string.IsNullOrEmpty(Api.Token) && ich.Length > 0)
            {
                Ich = System.Text.Json.JsonSerializer.Deserialize<BenutzerInfo>(ich, ApiClient.Json);
                start = Ich!.Rollen.Contains("MONTEUR") ? new MonteurListeSeite() : new KontoSeite();
            }
            else start = new EinrichtenSeite();   // erster Start: Wandtablet (QR-Code) oder eigenes Handy
        }
        WurzelSetzen(start);
    }

    public static void WurzelSetzen(Page p)
    {
        var w = Current!.Windows[0];
        w.Page = new NavigationPage(p) { BarBackgroundColor = Ui.Ui.Blau, BarTextColor = Colors.White };
    }

    public static async Task AnmeldungSpeichernAsync(AnmeldeAntwort a)
    {
        Api.Token = a.Token;
        Ich = a.Benutzer;
        await SecureStorage.Default.SetAsync("token", a.Token);
        Preferences.Default.Set("ich", System.Text.Json.JsonSerializer.Serialize(a.Benutzer, ApiClient.Json));
        Preferences.Default.Set("tokenAblauf", a.Ablauf);
    }

    /// <summary>Als Wandhandy/Wandtablet eingerichtet: mehrere Personen, Anmeldung per Profilkachel + PIN.</summary>
    public static bool Wandmodus => !string.IsNullOrEmpty(Api.GeraeteToken);

    public static async Task AbmeldenAsync()
    {
        // Am Wandhandy: PIN-Sitzung beenden, zurück zur Profilauswahl (das Gerät bleibt eingerichtet)
        if (Wandmodus) { LagerSitzung.Abmelden(); return; }
        Api.Token = null;
        Ich = null;
        SecureStorage.Default.Remove("token");
        Preferences.Default.Remove("ich");
        await Task.CompletedTask;
        WurzelSetzen(new EinrichtenSeite());
    }
}
