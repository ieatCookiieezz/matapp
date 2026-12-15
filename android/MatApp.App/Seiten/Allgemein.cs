using MatApp.App.Dienste;
using static MatApp.App.Ui.Ui;

namespace MatApp.App.Seiten;

/// <summary>Kurzer Ladebildschirm, entscheidet dann die Startseite.</summary>
public class LadeSeite : ContentPage
{
    public LadeSeite()
    {
        BackgroundColor = Blau;
        NavigationPage.SetHasNavigationBar(this, false);
        Content = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center, Spacing = 12,
            Children =
            {
                new Label { Text = "Holzbau Rheingau", FontSize = 32, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center },
                new Label { Text = "Materialanforderung", FontSize = 18, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center },
                new ActivityIndicator { IsRunning = true, Color = Colors.White },
            },
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try { await App.StartseiteZeigenAsync(); }
        catch (Exception ex) { await DisplayAlertAsync("Fehler beim Start", ex.Message, "OK"); App.WurzelSetzen(new AnmeldeSeite()); }
    }
}

/// <summary>Anmeldung mit Windows-Benutzername und -Kennwort (einmalig am persönlichen Handy).</summary>
public class AnmeldeSeite : ContentPage
{
    private readonly Entry _benutzer = new() { Placeholder = "z. B. m.brenner", FontSize = 20, Keyboard = Keyboard.Plain, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
    private readonly Entry _kennwort = new() { IsPassword = true, FontSize = 20 };
    private readonly Label _fehler = L("", 17, Rot);

    public AnmeldeSeite()
    {
        Title = "Anmelden";
        BackgroundColor = Hinter;
        ToolbarItems.Add(new ToolbarItem("Einstellungen", null, async () => await Navigation.PushAsync(new EinstellungenSeite())));
        _kennwort.Completed += async (_, _) => await AnmeldenAsync();
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 20, Spacing = 10,
                Children =
                {
                    Titel("Holzbau Rheingau"),
                    Klein("Materialanforderung"),
                    Klein("Mit Ihrem Windows-Konto anmelden. Das Handy bleibt danach angemeldet; Schutz über die Displaysperre."),
                    L("Windows-Benutzername", 16, Grau), _benutzer,
                    L("Windows-Kennwort", 16, Grau), _kennwort,
                    _fehler,
                    Haupt("Anmelden", AnmeldenAsync),
                    new BoxView { HeightRequest = 30, Color = Colors.Transparent },
                    Klein("Wandtablet im Lager? Das Gerät wird einmalig vom Admin registriert:"),
                    Knopf("Dieses Gerät als Wandtablet einrichten", async () => await Navigation.PushAsync(new GeraetEinrichtenSeite())),
                },
            },
        };
    }

    private async Task AnmeldenAsync()
    {
        _fehler.Text = "";
        var b = _benutzer.Text?.Trim() ?? "";
        if (b.Length == 0) { _fehler.Text = "Bitte den Benutzernamen eingeben."; _benutzer.Focus(); return; }
        if (string.IsNullOrEmpty(_kennwort.Text)) { _fehler.Text = "Bitte das Kennwort eingeben."; _kennwort.Focus(); return; }
        try
        {
            var a = await App.Api.AnmeldenAsync(b, _kennwort.Text);
            await App.AnmeldungSpeichernAsync(a);
            _kennwort.Text = "";
            App.WurzelSetzen(a.Benutzer.Rollen.Contains("MONTEUR") ? new MonteurListeSeite() : new KontoSeite());
        }
        catch (ApiFehler f) { _fehler.Text = f.Message; }
    }
}

/// <summary>Server-Adresse (Ü2: https://matapp.&lt;domäne&gt; oder die IP des Servers).</summary>
public class EinstellungenSeite : ContentPage
{
    public EinstellungenSeite()
    {
        Title = "Einstellungen";
        BackgroundColor = Hinter;
        var server = new Entry { Text = App.Api.Server, FontSize = 18, Keyboard = Keyboard.Url };
        var ergebnis = L("");
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 20, Spacing = 10,
                Children =
                {
                    L("Server-Adresse", 16, Grau), server,
                    Klein("Nur HTTPS. Von der Baustelle nur über VPN erreichbar."),
                    Haupt("Speichern und Verbindung testen", async () =>
                    {
                        var s = server.Text?.Trim() ?? "";
                        if (!s.StartsWith("https://")) { ergebnis.Text = "Die Adresse muss mit https:// beginnen."; ergebnis.TextColor = Rot; return; }
                        App.Api.Server = s;
                        try
                        {
                            var h = await App.Api.HealthAsync();
                            ergebnis.Text = $"✓ Verbunden – Server {h.Status}, Version {h.Version}, Datenbank {h.Datenbank}";
                            ergebnis.TextColor = Gruen;
                        }
                        catch (ApiFehler f) { ergebnis.Text = "✕ " + f.Message; ergebnis.TextColor = Rot; }
                    }),
                    ergebnis,
                    new BoxView { HeightRequest = 30, Color = Colors.Transparent },
                    Knopf("App zurücksetzen (alle lokalen Daten löschen)", async () =>
                    {
                        if (!await DisplayAlertAsync("Zurücksetzen?", "Abmelden und alle lokalen Daten löschen – auch noch nicht gesendete Anforderungen.", "Löschen", "Abbrechen")) return;
                        await App.Speicher.InitAsync();
                        await App.Speicher.AllesLoeschenAsync();
                        SecureStorage.Default.RemoveAll();
                        Preferences.Default.Remove("ich");
                        App.Api.GeraeteToken = null; App.Api.Token = null;
                        App.WurzelSetzen(new AnmeldeSeite());
                    }, schrift: Rot),
                    Klein($"App-Version {AppInfo.Current.VersionString}"),
                },
            },
        };
    }
}

/// <summary>Für Personen ohne Rolle Monteur (z. B. Lager): PIN für das Wandtablet festlegen.</summary>
public class KontoSeite : ContentPage
{
    public KontoSeite()
    {
        Title = "Mein Konto";
        BackgroundColor = Hinter;
        var p1 = new Entry { IsPassword = true, Keyboard = Keyboard.Numeric, MaxLength = 6, FontSize = 22 };
        var p2 = new Entry { IsPassword = true, Keyboard = Keyboard.Numeric, MaxLength = 6, FontSize = 22 };
        var meldung = L("");
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 20, Spacing = 10,
                Children =
                {
                    Titel($"Hallo {App.Ich?.Name}"),
                    L("Am Wandhandy tippen Sie Ihre Profilkachel an und geben nur noch Ihre PIN ein."),
                    L("Neue PIN (4–6 Ziffern)", 16, Grau), p1,
                    L("PIN wiederholen", 16, Grau), p2,
                    Haupt("PIN speichern", async () =>
                    {
                        if (p1.Text is not { Length: >= 4 and <= 6 } || !p1.Text.All(char.IsAsciiDigit)) { meldung.Text = "Die PIN besteht aus 4 bis 6 Ziffern."; meldung.TextColor = Rot; return; }
                        if (p1.Text != p2.Text) { meldung.Text = "Die beiden Eingaben stimmen nicht überein."; meldung.TextColor = Rot; return; }
                        try { await App.Api.PinSetzenAsync(p1.Text); meldung.Text = "✓ PIN gespeichert."; meldung.TextColor = Gruen; p1.Text = p2.Text = ""; Rueckmeldung(); }
                        catch (ApiFehler f) { meldung.Text = f.Message; meldung.TextColor = Rot; }
                    }),
                    meldung,
                    new BoxView { HeightRequest = 30, Color = Colors.Transparent },
                    Knopf("Abmelden", App.AbmeldenAsync),
                },
            },
        };
    }
}

/// <summary>Wandtablet einmalig einrichten: Gerätetoken aus der Büro-Oberfläche (Admin → Geräte) eingeben.</summary>
public class GeraetEinrichtenSeite : ContentPage
{
    public GeraetEinrichtenSeite()
    {
        Title = "Wandtablet einrichten";
        BackgroundColor = Hinter;
        var token = new Entry { Placeholder = "Gerätetoken", FontSize = 18, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        var meldung = L("", 17, Rot);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 20, Spacing = 10,
                Children =
                {
                    L("Der Admin registriert das Tablet in der Büro-Oberfläche unter »Geräte« und erhält ein Gerätetoken. Dieses hier eingeben."),
                    Knopf("Server-Adresse prüfen", async () => await Navigation.PushAsync(new EinstellungenSeite())),
                    L("Gerätetoken", 16, Grau), token,
                    meldung,
                    Haupt("Gerät einrichten", async () =>
                    {
                        var t = token.Text?.Trim() ?? "";
                        if (t.Length < 20) { meldung.Text = "Bitte das vollständige Gerätetoken eingeben."; return; }
                        App.Api.GeraeteToken = t;
                        try
                        {
                            var p = await App.Api.ProfileAsync();
                            await SecureStorage.Default.SetAsync("geraetToken", t);
                            await DisplayAlertAsync("Eingerichtet", $"Dieses Gerät ist jetzt »{p.Geraet}«.", "OK");
                            App.WurzelSetzen(new ProfilSeite());
                        }
                        catch (ApiFehler f) { App.Api.GeraeteToken = null; meldung.Text = f.Message; }
                    }),
                },
            },
        };
    }
}
