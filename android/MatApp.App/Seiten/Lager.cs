using MatApp.App.Dienste;
using static MatApp.App.Ui.Ui;

namespace MatApp.App.Seiten;

// =====================================================================
// Wandhandy/Wandtablet (mehrere Personen an einem Gerät):
//   Profilkachel → PIN → Packliste (Lager) bzw. Monteur-Ansicht (Monteur)
// Lager: Abmeldung nach 2 min ohne Eingabe (A24); nach »gepackt« bleibt man angemeldet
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
                Children =
                {
                    Titel("Profil antippen", 30), _info, _kacheln,
                    // Anmeldung nur über vorgegebene Profile + PIN; wer fehlt, stellt ein Ticket
                    new BoxView { HeightRequest = 10, Color = Colors.Transparent },
                    NeuKnopf(),
                },
            },
        };
    }

    private View NeuKnopf()
    {
        var b = Knopf("Neu hier? Zugang beim Administrator anfragen", async () => await Navigation.PushAsync(new ZugangsanfrageSeite()));
        b.HorizontalOptions = LayoutOptions.Center; b.WidthRequest = 560;
        return b;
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
            var zusatz = !pr.PinGesetzt ? "PIN fehlt – Admin" : pr.Gesperrt ? "✕ gesperrt" : pr.PauseBis is { } bis ? $"⏸ bis {bis:HH:mm}" : "";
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
                if (!pr.PinGesetzt) { await DisplayAlertAsync("Noch keine PIN", "Für dieses Profil hat der Administrator noch keine PIN eingerichtet. Bitte beim Administrator melden.", "OK"); return; }
                if (pr.Gesperrt) { await DisplayAlertAsync("Gesperrt", "Nach 10 falschen PINs gesperrt. Büro oder Administrator entsperrt das Profil.", "OK"); return; }
                await Navigation.PushAsync(new PinSeite(pr));
            };
            _kacheln.Add(knopf);
        }
        if (p.Profile.Count == 0) _kacheln.Add(L("Noch keine Profile. Der Administrator nimmt Personen in die AD-Gruppen GG_MatApp_Monteur / GG_MatApp_Lager auf und richtet die PIN ein.", farbe: Grau));
    }
}

/// <summary>Ticket an den Administrator: Wer am Wandtablet kein Profil hat, fragt den Zugang an.</summary>
public class ZugangsanfrageSeite : ContentPage
{
    public ZugangsanfrageSeite()
    {
        Title = "Zugang anfragen";
        BackgroundColor = Hinter;
        LagerSitzung.Eingabe();
        var name = new Entry { Placeholder = "Vorname Nachname", FontSize = 22, MaxLength = 100 };
        var nachricht = new Editor { Placeholder = "z. B. neu in der Werkstatt seit Montag", FontSize = 20, MaxLength = 500, HeightRequest = 120 };
        string? bereich = null;
        Button? monteur = null, lager = null;
        void Waehlen(string b)
        {
            bereich = b;
            monteur!.BackgroundColor = b == "MONTEUR" ? Blau : Colors.White; monteur.TextColor = b == "MONTEUR" ? Colors.White : Blau;
            lager!.BackgroundColor = b == "LAGER" ? Blau : Colors.White; lager.TextColor = b == "LAGER" ? Colors.White : Blau;
        }
        monteur = Knopf("Montage (Material anfordern)", () => { Waehlen("MONTEUR"); return Task.CompletedTask; });
        lager = Knopf("Werkstatt / Lager (packen)", () => { Waehlen("LAGER"); return Task.CompletedTask; });
        var meldung = L("", 20, Rot);
        var bereiche = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 16 };
        bereiche.Add(monteur, 0, 0); bereiche.Add(lager, 1, 0);

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 28, Spacing = 14, MaximumWidthRequest = 900,
                Children =
                {
                    Titel("Zugang beim Administrator anfragen", 28),
                    L("Der Administrator legt Ihr Profil an und teilt Ihnen die PIN persönlich mit.", 20, Grau),
                    L("Ihr Name *", 18, Grau), name,
                    L("Wofür brauchen Sie das Tablet?", 18, Grau), bereiche,
                    L("Nachricht (freiwillig)", 18, Grau), nachricht,
                    meldung,
                    Haupt("Anfrage senden", async () =>
                    {
                        LagerSitzung.Eingabe();
                        if (string.IsNullOrWhiteSpace(name.Text)) { meldung.Text = "Bitte Ihren Namen eingeben."; return; }
                        try
                        {
                            await App.Api.ZugangAnfragenAsync(new ZugangsanfrageSenden(name.Text.Trim(), bereich, string.IsNullOrWhiteSpace(nachricht.Text) ? null : nachricht.Text.Trim()));
                            Rueckmeldung();
                            await DisplayAlertAsync("Gesendet", "Ihre Anfrage liegt beim Administrator. Sie bekommen die PIN persönlich.", "OK");
                            await Navigation.PopAsync();
                        }
                        catch (ApiFehler f) { meldung.Text = f.Message; }
                    }),
                },
            },
        };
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

/// <summary>
/// Lager am Wandtablet, drei Reiter:
///   Bestellungen – vom Büro freigegeben, noch niemandem zugeordnet; auswählen und »übernehmen«
///   Zu packen    – übernommen (eigene zuerst); packen und »gepackt« melden
///   Gepackt      – wartet auf Lieferung; »geliefert« melden
/// </summary>
public class PacklisteSeite : ContentPage
{
    private const string Bestellungen = "BESTELLUNGEN", ZuPacken = "FREIGEGEBEN", Gepackt = "GEPACKT";
    private string _reiter = Bestellungen;
    private readonly HashSet<Guid> _auswahl = new();
    private List<PackAnforderung> _eintraege = new();
    private readonly VerticalStackLayout _liste = new() { Spacing = 0 };
    private readonly Label _kopf = L("", 20, Colors.White, true);
    private readonly Label _offline = new() { BackgroundColor = Gelb, Padding = 10, FontSize = 18, IsVisible = false, Text = "Offline – Meldungen werden nachgesendet" };
    private readonly Button _tabBestellt, _tabPacken, _tabGepackt, _uebernehmen;
    private IDispatcherTimer? _leerlauf, _aktualisieren;

    public PacklisteSeite()
    {
        Title = "Lager";
        BackgroundColor = Hinter;
        NavigationPage.SetHasNavigationBar(this, false);

        _tabBestellt = Knopf("📥 Bestellungen", () => ReiterAsync(Bestellungen));
        _tabPacken = Knopf("▣ Zu packen", () => ReiterAsync(ZuPacken));
        _tabGepackt = Knopf("➜ Gepackt", () => ReiterAsync(Gepackt));
        var abmelden = Knopf("Abmelden", () => { LagerSitzung.Abmelden(); return Task.CompletedTask; }, Colors.White, Blau);

        var kopf = new Grid { BackgroundColor = Blau, Padding = new(16, 8), ColumnSpacing = 10,
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) } };
        kopf.Add(_kopf, 0, 0); kopf.Add(_tabBestellt, 1, 0); kopf.Add(_tabPacken, 2, 0); kopf.Add(_tabGepackt, 3, 0); kopf.Add(abmelden, 4, 0);
        _kopf.VerticalOptions = LayoutOptions.Center;

        // Leiste unten: ausgewählte Bestellungen auf »Zu packen« weiterleiten
        _uebernehmen = Knopf("Auswahl übernehmen → Zu packen", UebernehmenAsync, Gruen, Colors.White, true);
        _uebernehmen.Margin = new(16, 8, 16, 12);
        _uebernehmen.IsVisible = false;

        var scroll = new ScrollView { Content = new VerticalStackLayout { Padding = 16, Children = { _offline, _liste } } };
        scroll.Scrolled += (_, _) => LagerSitzung.Eingabe();
        var g = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        g.Add(kopf, 0, 0); g.Add(scroll, 0, 1); g.Add(_uebernehmen, 0, 2);
        Content = g;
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

    private async Task ReiterAsync(string r) { LagerSitzung.Eingabe(); _reiter = r; _auswahl.Clear(); await LadenAsync(); }

    private void ReiterFaerben()
    {
        foreach (var (b, r) in new[] { (_tabBestellt, Bestellungen), (_tabPacken, ZuPacken), (_tabGepackt, Gepackt) })
        {
            b.BackgroundColor = _reiter == r ? Colors.White : Blau;
            b.TextColor = _reiter == r ? Blau : Colors.White;
            b.BorderColor = Colors.White;
        }
    }

    private async Task LadenAsync()
    {
        if (LagerSitzung.Token is null) { LagerSitzung.Abmelden(); return; }
        ReiterFaerben();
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
        _eintraege = p?.Anforderungen.Where(a => LagerSitzung.Ausstehend.All(m => m.Id != a.Id)).ToList() ?? new();
        _auswahl.RemoveWhere(id => _eintraege.All(a => a.Id != id));
        Zeichnen();
    }

    private void Zeichnen()
    {
        _liste.Children.Clear();
        _uebernehmen.IsVisible = _reiter == Bestellungen && _auswahl.Count > 0;
        _uebernehmen.Text = $"{_auswahl.Count} Bestellung(en) übernehmen → Zu packen";
        if (_eintraege.Count == 0)
        {
            _liste.Add(L(_reiter switch
            {
                Bestellungen => "Keine neuen Bestellungen. 👍",
                ZuPacken => "Nichts zu packen. Neue Aufträge unter »Bestellungen« übernehmen.",
                _ => "Nichts gepackt, das auf Lieferung wartet.",
            }, 24, Grau));
            return;
        }
        if (_reiter == Bestellungen)
            _liste.Add(L("Bestellungen antippen und auswählen, dann unten »übernehmen«.", 19, Grau));
        foreach (var a in _eintraege) _liste.Add(KarteFuer(a));
    }

    private View KarteFuer(PackAnforderung a)
    {
        var eilig = a.Dringlichkeit == "EILIG";
        var gewaehlt = _auswahl.Contains(a.Id);
        var kopf = new HorizontalStackLayout { Spacing = 16 };
        if (_reiter == Bestellungen) kopf.Add(L(gewaehlt ? "☑" : "☐", 32, gewaehlt ? Gruen : Grau, true));
        kopf.Add(L($"Nr. {a.Nr}", 26, fett: true));
        if (eilig) kopf.Add(L("⚡ EILIG", 24, Rot, true));
        kopf.Add(L($"{a.Projekt ?? "ohne Projekt"} · {a.Baustelle} · für {a.Fuer}", 20));
        kopf.Add(L($"bis {Datum(a.BenoetigtBis)}{(a.Ueberfaellig ? " ⚠" : "")}", 20, a.Ueberfaellig ? Rot : Grau));
        foreach (var k in kopf.Children.OfType<Label>()) k.VerticalOptions = LayoutOptions.Center;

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
        if (_reiter == ZuPacken && a.UebernommenVon is not null)
            inhalt.Add(L(a.Eigene ? "Von Ihnen übernommen" : $"Übernommen von {a.UebernommenVon}", 18, a.Eigene ? Gruen : Grau, a.Eigene));

        var knoepfe = new HorizontalStackLayout { Spacing = 12, HorizontalOptions = LayoutOptions.End };
        switch (_reiter)
        {
            case Bestellungen:
                knoepfe.Add(Knopf("Nur diese übernehmen", () => UebernehmenAsync(new[] { a })));
                break;
            case ZuPacken:
                knoepfe.Add(Knopf("↩ Zurück in Bestellungen", () => ZurueckAsync(a)));
                var gp = Knopf("▣  Gepackt melden", () => MeldenAsync(a, "GEPACKT"), Gruen, Colors.White, true);
                gp.WidthRequest = 340; knoepfe.Add(gp);
                break;
            default:
                var gl = Knopf("➜  Geliefert melden", () => MeldenAsync(a, "GELIEFERT"), Color.FromArgb("#00636B"), Colors.White, true);
                gl.WidthRequest = 340; knoepfe.Add(gl);
                break;
        }
        inhalt.Add(knoepfe);

        var karte = Karte(inhalt, gewaehlt ? Gruen : eilig ? Rot : null, gewaehlt ? Color.FromArgb("#E6F2EA") : null);
        if (_reiter == Bestellungen)
            karte.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
            {
                LagerSitzung.Eingabe();
                if (!_auswahl.Remove(a.Id)) _auswahl.Add(a.Id);
                Zeichnen();
            }) });
        return karte;
    }

    private Task UebernehmenAsync() => UebernehmenAsync(_eintraege.Where(a => _auswahl.Contains(a.Id)).ToList());

    private async Task UebernehmenAsync(IEnumerable<PackAnforderung> liste)
    {
        LagerSitzung.Eingabe();
        var ok = 0; var fehler = new List<string>();
        foreach (var a in liste)
        {
            try { await App.Api.UebernehmenAsync(a.Id, a.Version, true, LagerSitzung.Token!); ok++; }
            catch (ApiFehler f) { fehler.Add($"Nr. {a.Nr}: {f.Message}"); }
        }
        _auswahl.Clear();
        if (ok > 0) Rueckmeldung();
        if (fehler.Count > 0) await DisplayAlertAsync("Nicht alles übernommen", string.Join("\n", fehler), "OK");
        // gleich weiter zu »Zu packen«
        _reiter = ok > 0 ? ZuPacken : _reiter;
        await LadenAsync();
    }

    private async Task ZurueckAsync(PackAnforderung a)
    {
        LagerSitzung.Eingabe();
        try { await App.Api.UebernehmenAsync(a.Id, a.Version, false, LagerSitzung.Token!); Rueckmeldung(); }
        catch (ApiFehler f) { await DisplayAlertAsync("Nicht zurückgelegt", f.Message, "OK"); }
        await LadenAsync();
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
        // Angemeldet bleiben und weiterpacken – abgemeldet wird nur über »Abmelden« oder nach 2 min Leerlauf
        LagerSitzung.Eingabe();
        await LadenAsync();
    }
}
