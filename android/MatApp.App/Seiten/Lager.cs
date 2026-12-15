using MatApp.App.Dienste;
using static MatApp.App.Ui.Ui;

namespace MatApp.App.Seiten;

// =====================================================================
// Wandhandy/Wandtablet (mehrere Personen an einem Gerät):
//   Profilkachel → PIN → Packliste (Lager) bzw. Monteur-Ansicht (Monteur)
// Lager: Abmeldung nach 2 min ohne Eingabe oder nach »gepackt« (A24)
// Monteur: Abmeldung nach 5 min ohne Eingabe oder bei Ablauf der PIN-Sitzung
// =====================================================================

internal static class LagerSitzung
{
    public static string? Token;
    public static string Name = "";
    public static DateTime LetzteEingabe = DateTime.Now;
    public static TimeSpan Leerlauf = TimeSpan.FromSeconds(120);

    // Monteur-Sitzung am Wandhandy (Token liegt in App.Api.Token, nur im Speicher)
    private static DateTime _monteurAblauf = DateTime.MinValue;
    private static IDispatcherTimer? _wache;
    public static bool MonteurAngemeldet => _monteurAblauf > DateTime.MinValue;
    /// <summary>Kamera o. Ä. ist offen: Leerlauf zählt nicht (nur das Ende der PIN-Sitzung).</summary>
    public static bool Extern;

    /// <summary>Gepufferte Meldungen, falls das WLAN kurz weg ist (A2 Kap. 6.2).</summary>
    public static readonly List<(Guid Id, uint Nr, string Status, uint Version, string Token)> Ausstehend = new();

    public static void Eingabe() => LetzteEingabe = DateTime.Now;

    public static void Abmelden()
    {
        Token = null; Name = "";
        // Monteur-Sitzung beenden: nichts von der Person bleibt angemeldet
        _wache?.Stop();
        _monteurAblauf = DateTime.MinValue;
        App.Api.Token = null;
        App.Ich = null;
        App.WurzelSetzen(new ProfilSeite());
    }

    /// <summary>Monteur per PIN angemeldet: Monteur-Ansicht zeigen, Leerlauf überwachen.</summary>
    public static void MonteurStarten(PinAntwort r, List<string> rollen)
    {
        App.Api.Token = r.Token;
        App.Ich = new BenutzerInfo(r.Benutzer.Id, "", r.Benutzer.Name, rollen, true);
        Name = r.Benutzer.Name;
        Leerlauf = TimeSpan.FromSeconds(Math.Max(r.AbmeldenNachSekunden, 120));
        _monteurAblauf = r.Ablauf.ToLocalTime();
        Eingabe();
        if (_wache is null)
        {
            _wache = Application.Current!.Dispatcher.CreateTimer();
            _wache.Interval = TimeSpan.FromSeconds(10);
            _wache.Tick += (_, _) =>
            {
                if (!MonteurAngemeldet) { _wache.Stop(); return; }
                // 30 s Puffer vor Ablauf des Tokens; unvollständige Eingaben gehen dabei verloren,
                // bereits »gesendete« liegen im Ausgang und gehen bei der nächsten PIN-Anmeldung raus.
                if ((!Extern && DateTime.Now - LetzteEingabe > Leerlauf) || DateTime.Now > _monteurAblauf.AddSeconds(-30)) Abmelden();
            };
        }
        _wache.Start();
        App.WurzelSetzen(new MonteurListeSeite());
    }

    public static async Task NachsendenAsync()
    {
        foreach (var m in Ausstehend.ToList())
        {
            try { await App.Api.StatusAsync(m.Id, m.Status, m.Version, token: m.Token); Ausstehend.Remove(m); }
            catch (ApiFehler f) when (f.KeinNetz) { return; }
            catch (ApiFehler) { Ausstehend.Remove(m); }   // z. B. schon gemeldet oder Sitzung abgelaufen
        }
    }

    public static void TabletModus()
    {
        Ui.Ui.Aktivitaet = Eingabe;  // jedes Tippen auf einen Knopf zählt als Eingabe
        DeviceDisplay.Current.KeepScreenOn = true;
        Ui.Ui.Grundschrift = 20;     // Packliste aus 1 m lesbar
        Ui.Ui.Haupthoehe = 72;       // 72 dp Tippflächen
#if ANDROID
        if (Platform.CurrentActivity is { } act)
            act.RequestedOrientation = Android.Content.PM.ScreenOrientation.SensorLandscape;
#endif
    }
}

public class ProfilSeite : ContentPage
{
    private readonly FlexLayout _kacheln = new() { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, JustifyContent = Microsoft.Maui.Layouts.FlexJustify.Center };
    private readonly Label _info = L("", 18, Grau);
    private IDispatcherTimer? _timer;

    public ProfilSeite()
    {
        LagerSitzung.TabletModus();
        Title = "Wer bist du?";
        BackgroundColor = Hinter;
        ToolbarItems.Add(new ToolbarItem("Einstellungen", null, async () =>
        {
            if (await DisplayAlertAsync("Einstellungen", "Nur für den Admin: Server-Adresse ändern oder Gerät zurücksetzen.", "Öffnen", "Abbrechen"))
                await Navigation.PushAsync(new EinstellungenSeite());
        }, ToolbarItemOrder.Secondary));
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 16,
                Children = { Titel("Profil antippen", 30), _info, _kacheln },
            },
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LadenAsync();
        if (_timer is null)
        {
            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(30);
            _timer.Tick += async (_, _) => { await LagerSitzung.NachsendenAsync(); await LadenAsync(); };
        }
        _timer.Start();
    }

    protected override void OnDisappearing() { base.OnDisappearing(); _timer?.Stop(); }

    private async Task LadenAsync()
    {
        ProfileAntwort? p;
        try
        {
            p = await App.Api.ProfileAsync();
            await App.Speicher.StandSetzenAsync("profile", p);
            _info.Text = $"{p.Geraet} · Stand {DateTime.Now:HH:mm}" + (LagerSitzung.Ausstehend.Count > 0 ? $" · {LagerSitzung.Ausstehend.Count} Meldung(en) warten auf Netz" : "");
            _info.TextColor = Grau;
        }
        catch (ApiFehler f) when (f.Code == "GERAET")
        {
            _info.Text = "Dieses Tablet ist nicht (mehr) registriert oder wurde gesperrt. Bitte den Admin fragen.";
            _info.TextColor = Rot;
            _kacheln.Children.Clear();
            return;
        }
        catch (ApiFehler f)
        {
            (p, _) = await App.Speicher.StandAsync<ProfileAntwort>("profile");
            _info.Text = "Offline – " + f.Message;
            _info.TextColor = Rot;
            if (p is null) return;
        }

        _kacheln.Children.Clear();
        foreach (var pr in p.Profile)
        {
            var zusatz = !pr.PinGesetzt ? "keine PIN" : pr.Gesperrt ? "✕ gesperrt" : pr.PauseBis is { } bis ? $"⏸ bis {bis:HH:mm}" : "";
            var rolle = string.Join(" · ", (pr.Rollen ?? new()).Select(r => r == "MONTEUR" ? "Monteur" : r == "LAGER" ? "Lager" : r));
            var knopf = new Button
            {
                Text = pr.Name + (rolle.Length > 0 ? "\n" + rolle : "") + (zusatz.Length > 0 ? "\n" + zusatz : ""),
                FontSize = 24, FontAttributes = FontAttributes.Bold, WidthRequest = 240, HeightRequest = 170, Margin = 12,
                BackgroundColor = pr.Gesperrt || !pr.PinGesetzt ? Color.FromArgb("#E3E6EA") : Blau,
                TextColor = pr.Gesperrt || !pr.PinGesetzt ? Grau : Colors.White, CornerRadius = 14,
            };
            knopf.Clicked += async (_, _) =>
            {
                if (!pr.PinGesetzt) { await DisplayAlertAsync("Keine PIN", "Bitte zuerst mit dem Windows-Konto anmelden (Büro-PC oder Handy → »Mein Konto«) und eine PIN festlegen.", "OK"); return; }
                await Navigation.PushAsync(new PinSeite(pr));
            };
            _kacheln.Add(knopf);
        }
        if (p.Profile.Count == 0) _kacheln.Add(L("Keine Personen mit Rolle Monteur oder Lager (AD-Gruppen GG_MatApp_Monteur / GG_MatApp_Lager). Jede Person meldet sich einmal mit dem Windows-Konto an und legt eine PIN fest.", farbe: Grau));
    }
}

/// <summary>Großes Zahlenfeld, 4–6-stellige PIN (A2 Kap. 1.2).</summary>
public class PinSeite : ContentPage
{
    private readonly ProfilDto _profil;
    private string _pin = "";
    private readonly Label _anzeige = new() { FontSize = 44, HorizontalOptions = LayoutOptions.Center, TextColor = Text, CharacterSpacing = 12 };
    private readonly Label _fehler = L("", 20, Rot);

    public PinSeite(ProfilDto profil)
    {
        _profil = profil;
        Title = profil.Name;
        BackgroundColor = Hinter;
        var feld = new Grid { ColumnSpacing = 16, RowSpacing = 16, HorizontalOptions = LayoutOptions.Center };
        for (var i = 0; i < 3; i++) feld.ColumnDefinitions.Add(new ColumnDefinition(110));
        for (var i = 0; i < 4; i++) feld.RowDefinitions.Add(new RowDefinition(84));
        string[] tasten = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "⌫", "0", "OK" };
        for (var i = 0; i < tasten.Length; i++)
        {
            var t = tasten[i];
            var b = new Button
            {
                Text = t, FontSize = 32, FontAttributes = FontAttributes.Bold, CornerRadius = 12,
                BackgroundColor = t == "OK" ? Gruen : Colors.White, TextColor = t == "OK" ? Colors.White : Text, BorderColor = Linie, BorderWidth = 2,
            };
            SemanticProperties.SetDescription(b, t == "⌫" ? "Löschen" : t == "OK" ? "Bestätigen" : "Ziffer " + t);
            b.Clicked += async (_, _) => await TasteAsync(t);
            feld.Add(b, i % 3, i / 3);
        }
        var spalten = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, Padding = 24 };
        spalten.Add(new VerticalStackLayout { Spacing = 14, VerticalOptions = LayoutOptions.Center, Children = { Titel(profil.Name, 30), L("PIN eingeben", 22, Grau), _anzeige, _fehler } }, 0, 0);
        spalten.Add(feld, 1, 0);
        Content = spalten;
        Zeichnen();
    }

    private void Zeichnen() => _anzeige.Text = _pin.Length == 0 ? "– – – –" : new string('●', _pin.Length);

    private async Task TasteAsync(string t)
    {
        _fehler.Text = "";
        if (t == "⌫") { if (_pin.Length > 0) _pin = _pin[..^1]; }
        else if (t == "OK") { await PruefenAsync(); return; }
        else if (_pin.Length < 6) _pin += t;
        Zeichnen();
    }

    private async Task PruefenAsync()
    {
        if (_pin.Length < 4) { _fehler.Text = "Mindestens 4 Ziffern."; return; }
        try
        {
            var r = await App.Api.PinAnmeldenAsync(_profil.Id, _pin);
            Rueckmeldung();
            var rollen = r.Rollen ?? new() { "LAGER" };   // ältere Server kennen nur Lager
            const string monteur = "Material anfordern (Monteur)", lager = "Packliste (Lager)";
            var ansicht = rollen.Contains("MONTEUR") && rollen.Contains("LAGER")
                ? await DisplayActionSheetAsync($"Hallo {r.Benutzer.Name} – was möchtest du?", "Abbrechen", null, monteur, lager)
                : rollen.Contains("MONTEUR") ? monteur : lager;
            if (ansicht is not (monteur or lager)) { _pin = ""; Zeichnen(); return; }
            if (ansicht == monteur) { LagerSitzung.MonteurStarten(r, rollen); return; }

            LagerSitzung.Token = r.Token;
            LagerSitzung.Name = r.Benutzer.Name;
            LagerSitzung.Leerlauf = TimeSpan.FromSeconds(120);   // Packliste: 2 min ohne Eingabe (A24)
            LagerSitzung.Eingabe();
            App.WurzelSetzen(new PacklisteSeite());
        }
        catch (ApiFehler f)
        {
            _pin = ""; Zeichnen();
            _fehler.Text = f.Message;
            try { Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(300)); } catch { }
        }
    }
}

public class PacklisteSeite : ContentPage
{
    private string _reiter = "FREIGEGEBEN";
    private readonly VerticalStackLayout _liste = new() { Spacing = 0 };
    private readonly Label _kopf = L("", 20, Colors.White, true);
    private readonly Label _offline = new() { BackgroundColor = Gelb, Padding = 10, FontSize = 18, IsVisible = false, Text = "Offline – Meldungen werden nachgesendet" };
    private readonly Button _tabPacken, _tabGepackt;
    private IDispatcherTimer? _leerlauf, _aktualisieren;

    public PacklisteSeite()
    {
        Title = "Packliste";
        BackgroundColor = Hinter;
        NavigationPage.SetHasNavigationBar(this, false);

        _tabPacken = Knopf("▣ Zu packen", () => ReiterAsync("FREIGEGEBEN"));
        _tabGepackt = Knopf("➜ Gepackt", () => ReiterAsync("GEPACKT"));
        var abmelden = Knopf("Abmelden", () => { LagerSitzung.Abmelden(); return Task.CompletedTask; }, Colors.White, Blau);

        var kopf = new Grid { BackgroundColor = Blau, Padding = new(16, 8), ColumnSpacing = 10,
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) } };
        kopf.Add(_kopf, 0, 0); kopf.Add(_tabPacken, 1, 0); kopf.Add(_tabGepackt, 2, 0); kopf.Add(abmelden, 3, 0);
        _kopf.VerticalOptions = LayoutOptions.Center;

        var scroll = new ScrollView { Content = new VerticalStackLayout { Padding = 16, Children = { _offline, _liste } } };
        scroll.Scrolled += (_, _) => LagerSitzung.Eingabe();
        var g = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        g.Add(kopf, 0, 0); g.Add(scroll, 0, 1);
        Content = g;
        // jede Berührung zählt als Eingabe
        g.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(LagerSitzung.Eingabe) });
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _leerlauf = Dispatcher.CreateTimer();
        _leerlauf.Interval = TimeSpan.FromSeconds(5);
        _leerlauf.Tick += (_, _) => { if (DateTime.Now - LagerSitzung.LetzteEingabe > LagerSitzung.Leerlauf) LagerSitzung.Abmelden(); };
        _leerlauf.Start();
        _aktualisieren = Dispatcher.CreateTimer();
        _aktualisieren.Interval = TimeSpan.FromSeconds(60);    // aktualisiert sich alle 60 s selbst
        _aktualisieren.Tick += async (_, _) => { await LagerSitzung.NachsendenAsync(); await LadenAsync(); };
        _aktualisieren.Start();
        await LadenAsync();
    }

    protected override void OnDisappearing() { base.OnDisappearing(); _leerlauf?.Stop(); _aktualisieren?.Stop(); }

    private async Task ReiterAsync(string r) { LagerSitzung.Eingabe(); _reiter = r; await LadenAsync(); }

    private async Task LadenAsync()
    {
        if (LagerSitzung.Token is null) { LagerSitzung.Abmelden(); return; }
        _tabPacken.BackgroundColor = _reiter == "FREIGEGEBEN" ? Colors.White : Blau;
        _tabPacken.TextColor = _reiter == "FREIGEGEBEN" ? Blau : Colors.White;
        _tabGepackt.BackgroundColor = _reiter == "GEPACKT" ? Colors.White : Blau;
        _tabGepackt.TextColor = _reiter == "GEPACKT" ? Blau : Colors.White;

        Packliste? p;
        try
        {
            p = await App.Api.PacklisteAsync(_reiter, LagerSitzung.Token);
            await App.Speicher.StandSetzenAsync("pack-" + _reiter, p);
            _offline.IsVisible = LagerSitzung.Ausstehend.Count > 0;
        }
        catch (ApiFehler f) when (f.Status is 401 or 403) { LagerSitzung.Abmelden(); return; }
        catch (ApiFehler)
        {
            (p, _) = await App.Speicher.StandAsync<Packliste>("pack-" + _reiter);
            _offline.IsVisible = true;
        }
        _kopf.Text = $"{LagerSitzung.Name} · Stand {(p?.Stand ?? DateTime.Now):HH:mm}";
        _liste.Children.Clear();
        var eintraege = p?.Anforderungen.Where(a => LagerSitzung.Ausstehend.All(m => m.Id != a.Id)).ToList() ?? new();
        if (eintraege.Count == 0)
        {
            _liste.Add(L(_reiter == "FREIGEGEBEN" ? "Nichts zu packen. 👍" : "Nichts gepackt, das auf Lieferung wartet.", 24, Grau));
            return;
        }
        foreach (var a in eintraege) _liste.Add(KarteFuer(a));
    }

    private View KarteFuer(PackAnforderung a)
    {
        var eilig = a.Dringlichkeit == "EILIG";
        var kopf = new HorizontalStackLayout { Spacing = 16, Children = { L($"Nr. {a.Nr}", 26, fett: true) } };
        if (eilig) kopf.Add(L("⚡ EILIG", 24, Rot, true));
        kopf.Add(L($"{a.Projekt ?? "ohne Projekt"} · {a.Baustelle} · für {a.Fuer}", 20));
        kopf.Add(L($"bis {Datum(a.BenoetigtBis)}{(a.Ueberfaellig ? " ⚠" : "")}", 20, a.Ueberfaellig ? Rot : Grau));

        var tab = new Grid { ColumnSpacing = 16, RowSpacing = 6, ColumnDefinitions = { new(new GridLength(320)), new(GridLength.Star), new(new GridLength(160)) } };
        var zeile = 0;
        foreach (var pos in a.Positionen)
        {
            tab.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            tab.Add(L(pos.Lagerort, 20, Blau, true), 0, zeile);
            tab.Add(L(pos.Artikel, 20), 1, zeile);
            tab.Add(L($"{Menge(pos.MengeGepackt ?? pos.Menge)} {pos.Einheit}", 22, fett: true), 2, zeile);
            zeile++;
        }
        var inhalt = new VerticalStackLayout { Spacing = 10, Children = { kopf, tab } };
        if (a.Bemerkung is not null) inhalt.Add(L("Bemerkung: " + a.Bemerkung, 18, Grau));

        var neu = a.Status == "FREIGEGEBEN" ? "GEPACKT" : "GELIEFERT";
        var knopf = Knopf(neu == "GEPACKT" ? "▣  Gepackt melden" : "➜  Geliefert melden", () => MeldenAsync(a, neu), neu == "GEPACKT" ? Gruen : Color.FromArgb("#00636B"), Colors.White, true);
        knopf.HorizontalOptions = LayoutOptions.End; knopf.WidthRequest = 360;
        inhalt.Add(knopf);
        return Karte(inhalt, eilig ? Rot : null);
    }

    private async Task MeldenAsync(PackAnforderung a, string neu)
    {
        LagerSitzung.Eingabe();
        var token = LagerSitzung.Token!;
        try
        {
            await App.Api.StatusAsync(a.Id, neu, a.Version, token: token);
        }
        catch (ApiFehler f) when (f.KeinNetz)
        {
            LagerSitzung.Ausstehend.Add((a.Id, a.Nr, neu, a.Version, token));
            _offline.IsVisible = true;
        }
        catch (ApiFehler f)
        {
            await DisplayAlertAsync("Nicht gemeldet", f.Message, "OK");
            await LadenAsync();
            return;
        }
        Rueckmeldung();
        await DisplayAlertAsync(neu == "GEPACKT" ? "▣ Gepackt gemeldet" : "➜ Geliefert gemeldet", $"Anforderung Nr. {a.Nr}", "OK");
        if (neu == "GEPACKT") LagerSitzung.Abmelden();   // nach »gepackt« zurück zur Profilauswahl (A24)
        else await LadenAsync();
    }
}
