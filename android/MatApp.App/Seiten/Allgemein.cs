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
        catch (Exception ex) { await DisplayAlertAsync("Fehler beim Start", ex.Message, "OK"); App.WurzelSetzen(new EinrichtenSeite()); }
    }
}

/// <summary>
/// Erster Start: Das Gerät ist noch nicht eingerichtet.
///   Wandtablet  → QR-Code scannen, den der Administrator unter »Geräte« erzeugt
///                 (danach nur noch Nutzerauswahl + PIN)
///   Eigenes Handy (Monteur) → mit dem Windows-Konto anmelden
/// </summary>
public class EinrichtenSeite : ContentPage
{
    private readonly Label _meldung = L("", 18, Rot);
    private readonly Entry _token = new() { Placeholder = "Gerätetoken", FontSize = 18, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, IsVisible = false };
    private readonly Button _tokenOk;
    private string? _link;

    /// <param name="link">matapp://einrichten…, wenn die Kamera-App den QR-Code an die App übergeben hat</param>
    public EinrichtenSeite(string? link = null)
    {
        _link = link;
        Title = "Gerät einrichten";
        BackgroundColor = Colors.White;
        ToolbarItems.Add(new ToolbarItem("Einstellungen", null, async () => await Navigation.PushAsync(new EinstellungenSeite()), ToolbarItemOrder.Secondary));
        _tokenOk = Rahmen("Token übernehmen", async () => await EinrichtenAsync(QrLeser.Auswerten(_token.Text)));
        _tokenOk.IsVisible = false;

        var manuell = new Label { Text = "Kein QR-Code? Token von Hand eingeben", FontSize = 17, TextColor = Akzent, TextDecorations = TextDecorations.Underline, Padding = new(0, 8) };
        manuell.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => { _token.IsVisible = _tokenOk.IsVisible = true; _token.Focus(); }) });

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 22, Spacing = 14,
                Children =
                {
                    Titel("Holzbau Rheingau", 28),
                    L("Dieses Gerät ist noch nicht eingerichtet.", 20, Grau),

                    Kachel(new VerticalStackLayout
                    {
                        Spacing = 10,
                        Children =
                        {
                            L("Wandtablet (Lager / Werkstatt)", 21, fett: true),
                            L("Der Administrator zeigt in der Büro-Oberfläche unter »Geräte« einen QR-Code an.", 18, Grau),
                            L("Am einfachsten: mit der normalen Kamera-App scannen und auf den Link tippen – die App richtet sich dann selbst ein. Oder hier den Code fotografieren:", 18, Grau),
                            Gross("📷  QR-Code scannen", ScannenAsync),
                            manuell, _token, _tokenOk,
                        },
                    }),

                    Kachel(new VerticalStackLayout
                    {
                        Spacing = 10,
                        Children =
                        {
                            L("Eigenes Handy (Monteur)", 21, fett: true),
                            L("Mit Ihrem Windows-Konto anmelden. Das Handy bleibt danach angemeldet.", 18, Grau),
                            Rahmen("Mit Windows-Konto anmelden", async () => await Navigation.PushAsync(new AnmeldeSeite())),
                        },
                    }),
                    _meldung,
                },
            },
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_link is not { } link) return;
        _link = null;   // nur einmal auswerten
        var e = QrLeser.Auswerten(link);
        if (e is null) { _meldung.Text = "Der gescannte Code ist kein gültiger MatApp-Einrichtungscode."; return; }
        // Nachfragen: ein fremder QR-Code darf das Tablet nicht unbemerkt auf einen anderen Server umstellen
        var server = e.Server ?? App.Api.Server;
        var schonEingerichtet = !string.IsNullOrEmpty(App.Api.GeraeteToken);
        var frage = $"Dieses Gerät als Wandtablet einrichten?\n\nServer: {server}" +
                    (schonEingerichtet ? "\n\nDie bisherige Einrichtung wird ersetzt." : "");
        if (!await DisplayAlertAsync("Wandtablet einrichten", frage, "Einrichten", "Abbrechen"))
        {
            if (schonEingerichtet) App.WurzelSetzen(new ProfilSeite());
            return;
        }
        await EinrichtenAsync(e);
    }

    private async Task ScannenAsync()
    {
        _meldung.Text = "";
        if (!MediaPicker.Default.IsCaptureSupported) { _meldung.Text = "Dieses Gerät hat keine Kamera – bitte das Token von Hand eingeben."; return; }
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted) { _meldung.Text = "Ohne Kamera-Berechtigung kein QR-Code. Bitte in den Android-Einstellungen erlauben."; return; }
        var foto = await MediaPicker.Default.CapturePhotoAsync();
        if (foto is null) return;
        string? text;
        try { text = await Task.Run(() => QrLeser.AusFoto(foto.FullPath)); }
        finally { try { File.Delete(foto.FullPath); } catch { } }   // das Foto enthält den Zugang – nicht aufheben
        var e = QrLeser.Auswerten(text);
        if (e is null) { _meldung.Text = "Kein MatApp-QR-Code erkannt. Bitte näher heran, den ganzen Code ins Bild und ohne Spiegelung erneut versuchen."; return; }
        await EinrichtenAsync(e);
    }

    private async Task EinrichtenAsync(Einrichtung? e)
    {
        _meldung.Text = "";
        if (e is null) { _meldung.Text = "Bitte das vollständige Gerätetoken eingeben."; return; }
        var serverVorher = App.Api.Server;
        var tokenVorher = App.Api.GeraeteToken;
        if (e.Server is not null) App.Api.Server = e.Server;
        App.Api.GeraeteToken = e.Token;
        try
        {
            var p = await App.Api.ProfileAsync();
            await SecureStorage.Default.SetAsync("geraetToken", e.Token);
            Rueckmeldung();
            await DisplayAlertAsync("Eingerichtet", $"Dieses Gerät ist jetzt »{p.Geraet}«.", "OK");
            App.WurzelSetzen(new ProfilSeite());
        }
        catch (ApiFehler f)
        {
            App.Api.GeraeteToken = tokenVorher;   // bisherige Einrichtung bleibt gültig
            App.Api.Server = serverVorher;
            _meldung.Text = f.Code == "GERAET" ? "Der Code ist nicht (mehr) gültig. Bitte beim Administrator einen neuen QR-Code erzeugen lassen." : f.Message;
        }
    }
}

/// <summary>Anmeldung mit Windows-Benutzername und -Kennwort (einmalig am persönlichen Handy).</summary>
public class AnmeldeSeite : ContentPage
{
    private readonly Entry _benutzer = new() { Placeholder = "z. B. m.brenner", FontSize = 22, Keyboard = Keyboard.Plain, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
    private readonly Entry _kennwort = new() { IsPassword = true, FontSize = 22 };
    private readonly Label _fehler = L("", 18, Rot);

    public AnmeldeSeite()
    {
        Title = "Anmelden";
        BackgroundColor = Colors.White;
        ToolbarItems.Add(new ToolbarItem("Einstellungen", null, async () => await Navigation.PushAsync(new EinstellungenSeite()), ToolbarItemOrder.Secondary));
        _kennwort.Completed += async (_, _) => await AnmeldenAsync();
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 22, Spacing = 10,
                Children =
                {
                    Titel("Holzbau Rheingau", 28),
                    L("Mit Ihrem Windows-Konto anmelden. Das Handy bleibt danach angemeldet; Schutz über die Displaysperre.", 18, Grau),
                    L("Windows-Benutzername", 17, Grau), _benutzer,
                    L("Windows-Kennwort", 17, Grau), _kennwort,
                    _fehler,
                    Gross("Anmelden", AnmeldenAsync),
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
                    Klein("Nur HTTPS. Von der Baustelle nur über VPN erreichbar. Beim Wandtablet setzt der QR-Code die Adresse selbst."),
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
                        if (!await DisplayAlertAsync("Zurücksetzen?", "Abmelden, Gerät austragen und alle lokalen Daten löschen – auch noch nicht gesendete Anforderungen.", "Löschen", "Abbrechen")) return;
                        await App.Speicher.InitAsync();
                        await App.Speicher.AllesLoeschenAsync();
                        SecureStorage.Default.RemoveAll();
                        Preferences.Default.Remove("ich");
                        App.Api.GeraeteToken = null; App.Api.Token = null;
                        App.WurzelSetzen(new EinrichtenSeite());
                    }, schrift: Rot),
                    Klein($"App-Version {AppInfo.Current.VersionString}"),
                },
            },
        };
    }
}

/// <summary>Am eigenen Handy angemeldet, aber ohne Rolle Monteur (z. B. Lager): Hinweis auf das Wandtablet.</summary>
public class KontoSeite : ContentPage
{
    public KontoSeite()
    {
        Title = "Mein Konto";
        BackgroundColor = Colors.White;
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 22, Spacing = 12,
                Children =
                {
                    Titel($"Hallo {App.Ich?.Name}"),
                    L("Am Handy fordern Monteure Material an. Ihre Arbeit läuft am Wandtablet: Profil antippen, PIN eingeben.", 19),
                    L("Die PIN richtet der Administrator ein. Bitte dort melden, falls Sie noch keine haben.", 19, Grau),
                    new BoxView { HeightRequest = 20, Color = Colors.Transparent },
                    Rahmen("Abmelden", App.AbmeldenAsync),
                },
            },
        };
    }
}
