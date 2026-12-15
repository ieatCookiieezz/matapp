using System.Security.Cryptography;
using System.Text.Json;
using MatApp.App.Dienste;
using Microsoft.Maui.Graphics.Platform;
using static MatApp.App.Ui.Ui;

namespace MatApp.App.Seiten;

// =====================================================================
// Monteur (Handy): Liste → Neue Anforderung (Schritt 1–4) → Detail
// =====================================================================

public class MonteurListeSeite : ContentPage
{
    private readonly VerticalStackLayout _liste = new() { Spacing = 0 };
    private readonly Label _stand = Klein("");
    private readonly Label _netz = new() { BackgroundColor = Gelb, Padding = 10, FontSize = 16, IsVisible = false, Text = "Offline – Anforderungen werden gesendet, sobald wieder Netz da ist." };
    private readonly RefreshView _refresh;
    private IDispatcherTimer? _timer;

    public MonteurListeSeite()
    {
        BackgroundColor = Hinter;
        if (App.Wandmodus)
        {
            // Wandhandy: Name im Titel, Abmelden immer sichtbar, keine Einstellungen (nur Admin über die Profilseite)
            Title = $"Anforderungen – {App.Ich?.Name}";
            ToolbarItems.Add(new ToolbarItem("Abmelden", null, () => LagerSitzung.Abmelden()));
        }
        else
        {
            Title = "Meine Anforderungen";
            ToolbarItems.Add(new ToolbarItem("PIN fürs Wandhandy", null, async () => await Navigation.PushAsync(new KontoSeite()), ToolbarItemOrder.Secondary));
            ToolbarItems.Add(new ToolbarItem("Einstellungen", null, async () => await Navigation.PushAsync(new EinstellungenSeite()), ToolbarItemOrder.Secondary));
            ToolbarItems.Add(new ToolbarItem("Abmelden", null, async () =>
            {
                if (await DisplayAlertAsync("Abmelden?", "Noch nicht gesendete Anforderungen bleiben auf dem Handy und werden nach der nächsten Anmeldung gesendet.", "Abmelden", "Abbrechen"))
                    await App.AbmeldenAsync();
            }, ToolbarItemOrder.Secondary));
        }

        _refresh = new RefreshView { Content = new ScrollView { Content = new VerticalStackLayout { Padding = new(14, 10), Children = { _netz, _stand, _liste } } } };
        _refresh.Refreshing += async (_, _) => { await LadenAsync(); _refresh.IsRefreshing = false; };

        // Hauptaktion unten, wo der Daumen sie trifft (A2 Kap. 5.1)
        var neu = Haupt("＋  Neue Anforderung", async () => await Navigation.PushAsync(new NeuSeite()));
        neu.Margin = new(14, 8, 14, 14);
        var g = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        g.Add(_refresh, 0, 0);
        g.Add(neu, 0, 1);
        Content = g;
    }

    // Nur die sichtbare Seite hört zu – am Wandhandy entstehen pro Anmeldung neue Seiten
    private void SyncGeaendert() => MainThread.BeginInvokeOnMainThread(async () => await ZeichnenAsync());
    private void SyncAngekommen(uint nr) => MainThread.BeginInvokeOnMainThread(() =>
    {
        Rueckmeldung();
        _ = DisplayAlertAsync("Im Büro angekommen", $"Ihre Anforderung Nr. {nr} ist im Büro angekommen.", "OK");
    });

    private string ListeSchluessel => App.Wandmodus ? $"liste-{App.Ich?.Id}" : "liste";

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (App.Ich is null) return;   // inzwischen abgemeldet
        LagerSitzung.Eingabe();
        App.Sync.Geaendert -= SyncGeaendert; App.Sync.Geaendert += SyncGeaendert;
        App.Sync.Angekommen -= SyncAngekommen; App.Sync.Angekommen += SyncAngekommen;
        App.Sync.Starten();
        await ZeichnenAsync();
        await LadenAsync();
        if (_timer is null)
        {
            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(60);
            _timer.Tick += async (_, _) => await LadenAsync();
        }
        _timer.Start();
        // Token regelmäßig erneuern (liest die AD-Gruppen neu) – PIN-Sitzungen am Wandhandy werden nicht erneuert
        if (!App.Wandmodus && Preferences.Default.Get("tokenAblauf", DateTime.MaxValue) < DateTime.UtcNow.AddHours(6))
        {
            try { await App.AnmeldungSpeichernAsync(await App.Api.ErneuernAsync()); } catch (ApiFehler f) when (f.Status == 401) { await App.AbmeldenAsync(); } catch { }
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _timer?.Stop();
        App.Sync.Geaendert -= SyncGeaendert;
        App.Sync.Angekommen -= SyncAngekommen;
    }

    private async Task LadenAsync()
    {
        if (App.Ich is null) return;
        try
        {
            var liste = await App.Api.AnforderungenAsync();
            await App.Speicher.StandSetzenAsync(ListeSchluessel, liste);
            _netz.IsVisible = false;
            _ = App.Sync.StammdatenAsync();
            await App.Sync.SendenAsync();
        }
        catch (ApiFehler f) when (f.Status == 401) { await DisplayAlertAsync("Anmeldung abgelaufen", "Bitte neu anmelden.", "OK"); await App.AbmeldenAsync(); return; }
        catch (ApiFehler f) when (f.KeinNetz) { _netz.IsVisible = true; }
        catch (ApiFehler f) { _netz.Text = f.Message; _netz.IsVisible = true; }
        await ZeichnenAsync();
    }

    private async Task ZeichnenAsync()
    {
        if (App.Ich is null) return;
        var (liste, stand) = await App.Speicher.StandAsync<List<AnforderungKurz>>(ListeSchluessel);
        var ausgang = await App.Speicher.AusgangAsync(App.Ich.Id);
        _liste.Children.Clear();
        _stand.Text = stand is null ? "Noch kein Stand vom Server." : $"Stand {stand:HH:mm} Uhr – zum Aktualisieren nach unten ziehen";

        foreach (var e in ausgang)
        {
            var (text, farbe) = e.Zustand switch
            {
                "SENDET" => ("⟳ Wird gesendet …", Blau),
                "FOTOS" => ("⟳ Fotos werden gesendet …", Blau),
                "ANGEKOMMEN" => ("✓ Im Büro angekommen", Gruen),
                _ => ("⏳ Noch nicht gesendet – wartet auf Netz", Color.FromArgb("#8A5A00")),
            };
            var inhalt = new VerticalStackLayout { Spacing = 4, Children = { L(e.Kurztext, fett: true), L(text, 17, farbe, true), Klein($"Erfasst {e.ErstelltAm:dd.MM. HH:mm}") } };
            if (e.LetzterFehler is not null) inhalt.Add(L(e.LetzterFehler, 16, Rot));
            _liste.Add(Karte(inhalt, farbe));
        }

        if (liste is null || liste.Count == 0)
        {
            if (ausgang.Count == 0) _liste.Add(L("Noch keine Anforderungen. Mit »Neue Anforderung« geht es los.", farbe: Grau));
            return;
        }
        foreach (var a in liste.Where(a => ausgang.All(x => x.Id != a.Id.ToString())))
        {
            var k = new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    new HorizontalStackLayout { Spacing = 10, Children = { L($"Nr. {a.Nr}", fett: true), StatusChip(a.Status) } },
                    L(a.Projekt is null ? "Projekt: ordnet das Büro zu" : $"{a.Projekt.ProjektNr} · {a.Projekt.BaustelleOrt}", 17),
                    Klein($"{a.Positionen} Position(en) · bis {Datum(a.BenoetigtBis)}{(a.Dringlichkeit == "EILIG" ? " · ⚡ eilig" : "")}"),
                },
            };
            if (a.Status == "RUECKFRAGE") k.Add(L("? Das Büro hat eine Rückfrage – bitte antippen", 17, Color.FromArgb("#8A5A00"), true));
            var karte = Karte(k, a.Status == "RUECKFRAGE" ? Color.FromArgb("#8A5A00") : null);
            karte.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Navigation.PushAsync(new DetailSeite(a.Id))) });
            SemanticProperties.SetDescription(karte, $"Anforderung {a.Nr}, Status {Status[a.Status].Text}");
            _liste.Add(karte);
        }
    }
}

// ---------------------------------------------------------------------
// Neue Anforderung: Assistent Schritt 1–4 (A2 Kap. 5, UA1: max. 4 Bildschirme)
// ---------------------------------------------------------------------
public class NeuSeite : ContentPage
{
    private class Pos { public uint? ArtikelId; public string Text = ""; public string Einheit = ""; public decimal Menge = 1; }
    private class FotoLokal { public Guid Id; public string Pfad = ""; public string Sha = ""; public DateTime Zeit; }

    private int _schritt = 1;
    private ProjektCache? _projekt;
    private bool _projektGewaehlt;
    private readonly List<Pos> _pos = new();
    private readonly List<FotoLokal> _fotos = new();
    private bool _eilig;
    private DateTime _bis = DateTime.Today.AddDays(1);
    private string _bemerkung = "";
    private readonly Guid _id = Guid.NewGuid();   // UUID entsteht schon offline (Idempotenz)

    private readonly ContentView _bereich = new();
    private readonly Label _fortschritt = new() { FontSize = 16, TextColor = Colors.White, BackgroundColor = Blau, Padding = new(14, 6) };
    private readonly Label _fehler = L("", 17, Rot);
    private readonly Button _weiter, _zurueck;
    private List<ArtikelCache> _artikel = new();

    public NeuSeite()
    {
        Title = "Neue Anforderung";
        BackgroundColor = Hinter;
        _zurueck = Knopf("‹ Zurück", async () => { if (_schritt > 1) { _schritt--; await ZeigenAsync(); } else await Navigation.PopAsync(); });
        _weiter = Haupt("Weiter ›", WeiterAsync);
        var unten = new Grid { ColumnDefinitions = { new(GridLength.Star), new(new GridLength(2, GridUnitType.Star)) }, ColumnSpacing = 10, Padding = new(14, 6, 14, 14) };
        unten.Add(_zurueck, 0, 0); unten.Add(_weiter, 1, 0);
        var g = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) } };
        g.Add(_fortschritt, 0, 0);
        g.Add(new ScrollView { Content = _bereich }, 0, 1);
        g.Add(new ContentView { Content = _fehler, Padding = new(14, 0) }, 0, 2);
        g.Add(unten, 0, 3);
        Content = g;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_artikel.Count == 0)
        {
            await App.Sync.StammdatenAsync();
            _artikel = await App.Speicher.ArtikelAsync();
            await ZeigenAsync();
        }
    }

    private async Task WeiterAsync()
    {
        _fehler.Text = "";
        // Pflichtfelder vor dem Weitergehen prüfen (UA11)
        if (_schritt == 1 && !_projektGewaehlt) { _fehler.Text = "Bitte ein Projekt wählen oder »Weiß ich nicht«."; return; }
        if (_schritt == 2 && _pos.Count == 0) { _fehler.Text = "Bitte mindestens einen Artikel hinzufügen."; return; }
        if (_schritt == 3 && _fotos.Count == 0) { _fehler.Text = "Mindestens ein Foto ist Pflicht (UA3)."; return; }
        if (_schritt == 4) { await SendenAsync(); return; }
        _schritt++;
        await ZeigenAsync();
    }

    private async Task ZeigenAsync()
    {
        _fortschritt.Text = $"Schritt {_schritt} von 4 · " + _schritt switch { 1 => "Projekt", 2 => "Artikel und Menge", 3 => "Foto", _ => "Prüfen und senden" };
        _weiter.Text = _schritt == 4 ? "✓ Senden" : "Weiter ›";
        _zurueck.Text = _schritt == 1 ? "Abbrechen" : "‹ Zurück";
        _bereich.Content = _schritt switch { 1 => await ProjektAnsicht(), 2 => ArtikelAnsicht(), 3 => FotoAnsicht(), _ => Zusammenfassung() };
    }

    // ---- Schritt 1: Projekt ----
    private async Task<View> ProjektAnsicht()
    {
        var v = new VerticalStackLayout { Padding = 14, Spacing = 8, Children = { L("Für welche Baustelle?", fett: true) } };
        foreach (var p in await App.Speicher.ProjekteAsync())
        {
            var gewaehlt = _projektGewaehlt && _projekt?.Id == p.Id;
            v.Add(Knopf($"{(gewaehlt ? "✓ " : "")}{p.ProjektNr} · {p.BaustelleOrt}\n{p.Bezeichnung}", async () =>
            {
                _projekt = p; _projektGewaehlt = true; _schritt = 2; await ZeigenAsync();
            }, gewaehlt ? Blau : null));
        }
        v.Add(Knopf((_projektGewaehlt && _projekt is null ? "✓ " : "") + "Weiß ich nicht – Büro ordnet zu", async () =>
        {
            _projekt = null; _projektGewaehlt = true; _schritt = 2; await ZeigenAsync();
        }));
        return v;
    }

    // ---- Schritt 2: Artikel (Suche ab 2 Buchstaben, zuletzt verwendete oben – UA2) ----
    private View ArtikelAnsicht()
    {
        var treffer = new VerticalStackLayout { Spacing = 6 };
        var positionen = new VerticalStackLayout { Spacing = 6 };
        var suche = new SearchBar { Placeholder = "Artikel suchen (ab 2 Buchstaben)", FontSize = 18 };

        void TrefferZeigen()
        {
            treffer.Children.Clear();
            var s = suche.Text?.Trim() ?? "";
            IEnumerable<ArtikelCache> liste = s.Length >= 2
                ? _artikel.Where(a => a.Bezeichnung.Contains(s, StringComparison.OrdinalIgnoreCase) || a.ArtikelNr.Contains(s, StringComparison.OrdinalIgnoreCase)).Take(15)
                : _artikel.Where(a => a.ZuletztVerwendet != null).OrderByDescending(a => a.ZuletztVerwendet).Take(10);
            if (s.Length < 2 && !liste.Any()) { treffer.Add(Klein("Tippen Sie mindestens 2 Buchstaben.")); return; }
            if (s.Length < 2) treffer.Add(Klein("Zuletzt verwendet:"));
            foreach (var a in liste)
                treffer.Add(Knopf($"＋ {a.Bezeichnung}  ({a.Einheit})", () =>
                {
                    var vorhanden = _pos.FirstOrDefault(p => p.ArtikelId == a.Id);
                    if (vorhanden is not null) vorhanden.Menge++; else _pos.Add(new Pos { ArtikelId = a.Id, Text = a.Bezeichnung, Einheit = a.Einheit });
                    suche.Text = ""; PositionenZeigen(); Rueckmeldung(); return Task.CompletedTask;
                }));
            if (s.Length >= 2)
                treffer.Add(Knopf($"Nicht in der Liste: »{s}« als Freitext", () =>
                {
                    _pos.Add(new Pos { Text = s.Length > 200 ? s[..200] : s }); suche.Text = ""; PositionenZeigen(); return Task.CompletedTask;
                }));
        }

        void PositionenZeigen()
        {
            positionen.Children.Clear();
            if (_pos.Count == 0) { positionen.Add(Klein("Noch keine Artikel.")); return; }
            foreach (var p in _pos.ToList())
            {
                var menge = L($"{Menge(p.Menge)} {p.Einheit}", 20, fett: true);
                menge.VerticalOptions = LayoutOptions.Center; menge.MinimumWidthRequest = 80; menge.HorizontalTextAlignment = TextAlignment.Center;
                // Plus/Minus statt Tastatur (Handschuhe)
                var minus = Knopf("−", () => { if (p.Menge > 1) p.Menge--; else _pos.Remove(p); PositionenZeigen(); return Task.CompletedTask; });
                var plus = Knopf("＋", () => { p.Menge++; PositionenZeigen(); return Task.CompletedTask; });
                minus.WidthRequest = plus.WidthRequest = 64;
                SemanticProperties.SetDescription(minus, "Menge verringern"); SemanticProperties.SetDescription(plus, "Menge erhöhen");
                var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 6 };
                g.Add(L(p.Text + (p.ArtikelId is null ? " (Freitext)" : "")), 0, 0); g.Add(minus, 1, 0); g.Add(menge, 2, 0); g.Add(plus, 3, 0);
                positionen.Add(Karte(g));
            }
        }

        suche.TextChanged += (_, _) => { Aktivitaet?.Invoke(); TrefferZeigen(); };
        TrefferZeigen(); PositionenZeigen();
        if (_artikel.Count == 0) treffer.Add(L("Artikelliste noch nicht geladen (kein Netz). Freitext ist möglich.", 16, Rot));
        return new VerticalStackLayout { Padding = 14, Spacing = 8, Children = { L("Ihre Positionen", fett: true), positionen, suche, treffer } };
    }

    // ---- Schritt 3: Foto (Kamera öffnet direkt, mindestens 1 Foto) ----
    private View FotoAnsicht()
    {
        var bilder = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var f in _fotos)
        {
            var img = new Image { Source = ImageSource.FromFile(f.Pfad), WidthRequest = 150, HeightRequest = 112, Aspect = Aspect.AspectFill, Margin = 4 };
            var weg = new Button { Text = "✕", BackgroundColor = Rot, TextColor = Colors.White, WidthRequest = 48, HeightRequest = 48, CornerRadius = 24, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start };
            weg.Clicked += async (_, _) => { _fotos.Remove(f); try { File.Delete(f.Pfad); } catch { } await ZeigenAsync(); };
            SemanticProperties.SetDescription(weg, "Foto entfernen");
            bilder.Add(new Grid { Children = { img, weg } });
        }
        return new VerticalStackLayout
        {
            Padding = 14, Spacing = 10,
            Children =
            {
                L("Foto der Einbausituation – vermeidet Missverständnisse.", fett: true),
                Haupt("📷  Foto aufnehmen", FotoAufnehmenAsync),
                bilder,
                Klein($"{_fotos.Count} Foto(s). Fotos werden auf höchstens ca. 2 MB verkleinert."),
            },
        };
    }

    private async Task FotoAufnehmenAsync()
    {
        if (!MediaPicker.Default.IsCaptureSupported) { _fehler.Text = "Dieses Gerät hat keine Kamera."; return; }
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted) { _fehler.Text = "Ohne Kamera-Berechtigung kein Foto. Bitte in den Android-Einstellungen erlauben."; return; }
        FileResult? foto;
        LagerSitzung.Extern = true;   // Zeit in der Kamera zählt nicht als Leerlauf (Wandhandy)
        try { foto = await MediaPicker.Default.CapturePhotoAsync(); }
        finally { LagerSitzung.Extern = false; Aktivitaet?.Invoke(); }
        if (foto is null) return;

        var id = Guid.NewGuid();
        var ziel = Path.Combine(Speicher.FotoOrdner, id + ".jpg");
        await using (var quelle = await foto.OpenReadAsync())
        {
            var bild = PlatformImage.FromStream(quelle);
            if (Math.Max(bild.Width, bild.Height) > 1600) bild = bild.Downsize(1600, true);
            await using var aus = File.Create(ziel);
            await bild.SaveAsync(aus, ImageFormat.Jpeg, 0.8f);
        }
        var sha = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(ziel)));
        _fotos.Add(new FotoLokal { Id = id, Pfad = ziel, Sha = sha, Zeit = DateTime.Now });
        Rueckmeldung();
        await ZeigenAsync();
    }

    // ---- Schritt 4: Zusammenfassung ----
    private View Zusammenfassung()
    {
        var eilig = new Switch { IsToggled = _eilig, OnColor = Rot };
        eilig.Toggled += (_, e) => _eilig = e.Value;
        var bis = new DatePicker { Date = _bis, MinimumDate = DateTime.Today, FontSize = 18, Format = "dd.MM.yyyy" };
        bis.DateSelected += (_, e) => _bis = e.NewDate ?? _bis;
        var bem = new Editor { Text = _bemerkung, Placeholder = "z. B. Anlieferung an den Hintereingang", FontSize = 18, AutoSize = EditorAutoSizeOption.TextChanges, MaxLength = 500 };
        bem.TextChanged += (_, e) => { Aktivitaet?.Invoke(); _bemerkung = e.NewTextValue; };

        var liste = new VerticalStackLayout { Spacing = 2 };
        foreach (var p in _pos) liste.Add(L($"• {Menge(p.Menge)} {p.Einheit} {p.Text}"));
        return new VerticalStackLayout
        {
            Padding = 14, Spacing = 10,
            Children =
            {
                Karte(new VerticalStackLayout { Spacing = 4, Children =
                {
                    L(_projekt is null ? "Projekt: ordnet das Büro zu" : $"{_projekt.ProjektNr} · {_projekt.BaustelleOrt}", fett: true),
                    liste, Klein($"{_fotos.Count} Foto(s)"),
                } }),
                L("Benötigt bis", 16, Grau), bis,
                new HorizontalStackLayout { Spacing = 10, Children = { eilig, L("⚡ Eilig (wird zuerst gepackt)") } },
                L("Bemerkung (freiwillig)", 16, Grau), bem,
            },
        };
    }

    private async Task SendenAsync()
    {
        // Zuerst lokal speichern – dann senden. Ohne Netz geht nichts verloren (UA13).
        var daten = new AnforderungSenden(_projekt?.Id, DateOnly.FromDateTime(_bis), _eilig ? "EILIG" : "NORMAL",
            string.IsNullOrWhiteSpace(_bemerkung) ? null : _bemerkung.Trim(), DateTime.Now,
            _pos.Select(p => new PositionSenden(p.ArtikelId, p.ArtikelId is null ? p.Text : null, p.Menge)).ToList());
        var kurz = $"{(_projekt is null ? "ohne Projekt" : _projekt.ProjektNr + " " + _projekt.BaustelleOrt)} · {_pos.Count} Position(en)";
        await App.Speicher.SpeichernAsync(new AusgangEintrag { Id = _id.ToString(), Json = JsonSerializer.Serialize(daten, ApiClient.Json), ErstelltAm = DateTime.Now, Kurztext = kurz, BenutzerId = App.Ich?.Id });
        foreach (var f in _fotos)
            await App.Speicher.SpeichernAsync(new AusgangFoto { Id = f.Id.ToString(), AnforderungId = _id.ToString(), Pfad = f.Pfad, Sha256 = f.Sha, AufgenommenAm = f.Zeit });
        foreach (var p in _pos.Where(p => p.ArtikelId is not null)) await App.Speicher.ArtikelVerwendetAsync(p.ArtikelId!.Value);

        Rueckmeldung();
        await Navigation.PopAsync();
        _ = App.Sync.SendenAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        // Android-Zurück: eine Ebene zurück (UA7)
        if (_schritt > 1) { _schritt--; _ = ZeigenAsync(); return true; }
        return base.OnBackButtonPressed();
    }
}

// ---------------------------------------------------------------------
// Detail: Statusleiste, Positionen, Rückfrage beantworten, stornieren
// ---------------------------------------------------------------------
public class DetailSeite : ContentPage
{
    private readonly Guid _id;
    private readonly VerticalStackLayout _inhalt = new() { Padding = 14, Spacing = 8 };

    public DetailSeite(Guid id)
    {
        _id = id;
        Title = "Anforderung";
        BackgroundColor = Hinter;
        Content = new RefreshView { Content = new ScrollView { Content = _inhalt }, Command = new Command(async () => { await LadenAsync(); ((RefreshView)Content).IsRefreshing = false; }) };
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LadenAsync(); }

    private async Task LadenAsync()
    {
        AnforderungDetail? a; DateTime? stand;
        try { a = await App.Api.DetailAsync(_id); stand = DateTime.Now; await App.Speicher.StandSetzenAsync("detail-" + _id, a); }
        catch (ApiFehler f) when (f.KeinNetz) { (a, stand) = await App.Speicher.StandAsync<AnforderungDetail>("detail-" + _id); }
        catch (ApiFehler f) { _inhalt.Children.Clear(); _inhalt.Add(L(f.Message, farbe: Rot)); return; }
        _inhalt.Children.Clear();
        if (a is null) { _inhalt.Add(L("Ohne Netz und noch nie geladen – bitte später erneut öffnen.", farbe: Grau)); return; }
        Title = $"Anforderung {a.Nr}";

        _inhalt.Add(Titel($"Nr. {a.Nr}{(a.Dringlichkeit == "EILIG" ? "  ⚡ eilig" : "")}"));
        _inhalt.Add(StatusLeiste(a.Status));
        _inhalt.Add(Klein($"Stand {stand:HH:mm} Uhr"));
        _inhalt.Add(L(a.Projekt is null ? "Projekt: ordnet das Büro zu" : $"{a.Projekt.ProjektNr} · {a.Projekt.BaustelleOrt}", fett: true));
        _inhalt.Add(Klein($"Benötigt bis {Datum(a.BenoetigtBis)} · erstellt {Zeit(a.ErstelltAm)} · im Büro {Zeit(a.EingegangenAm)}"));
        if (a.Begruendung is not null) _inhalt.Add(Karte(L("Begründung: " + a.Begruendung, farbe: Rot)));

        var pos = new VerticalStackLayout { Spacing = 2 };
        foreach (var p in a.Positionen)
            pos.Add(L($"• {Menge(p.Menge)} {p.Einheit} {p.Bezeichnung}{(p.MengeGepackt is { } g && g != p.Menge ? $" (gepackt {Menge(g)})" : "")}"));
        _inhalt.Add(Karte(pos));
        _inhalt.Add(Klein($"{a.Fotos.Count} Foto(s)"));

        // Nachrichten (statt WhatsApp)
        _inhalt.Add(L("Rückfragen und Nachrichten", fett: true));
        if (a.Nachrichten.Count == 0) _inhalt.Add(Klein("Keine."));
        foreach (var n in a.Nachrichten)
            _inhalt.Add(Karte(new VerticalStackLayout { Children = { Klein($"{n.Von} · {Zeit(n.ErstelltAm)}"), L(n.Text) } },
                hinter: n.VonId == App.Ich?.Id ? Color.FromArgb("#E8EFF9") : Colors.White));

        if (a.Status is "ANGEFORDERT" or "RUECKFRAGE" or "FREIGEGEBEN" or "GEPACKT")
        {
            var antwort = new Editor { Placeholder = a.Status == "RUECKFRAGE" ? "Antwort an das Büro" : "Nachricht an das Büro", FontSize = 18, AutoSize = EditorAutoSizeOption.TextChanges, MaxLength = 1000 };
            antwort.TextChanged += (_, _) => Aktivitaet?.Invoke();
            _inhalt.Add(antwort);
            _inhalt.Add(Haupt(a.Status == "RUECKFRAGE" ? "Antwort senden" : "Nachricht senden", async () =>
            {
                if (string.IsNullOrWhiteSpace(antwort.Text)) { await DisplayAlertAsync("Hinweis", "Bitte einen Text eingeben.", "OK"); return; }
                try { await App.Api.NachrichtAsync(_id, antwort.Text.Trim()); Rueckmeldung(); await LadenAsync(); }
                catch (ApiFehler f) { await DisplayAlertAsync("Nicht gesendet", f.Message, "OK"); }
            }));
        }
        if (a.Status is "ANGEFORDERT" or "RUECKFRAGE")
        {
            _inhalt.Add(Knopf("⊘ Anforderung stornieren", async () =>
            {
                var grund = await DisplayPromptAsync("Stornieren", "Warum wird die Anforderung nicht mehr gebraucht?", "Stornieren", "Abbrechen", maxLength: 500);
                if (string.IsNullOrWhiteSpace(grund)) return;
                try { await App.Api.StatusAsync(_id, "STORNIERT", a.Version, grund.Trim()); Rueckmeldung(); await LadenAsync(); }
                catch (ApiFehler f) { await DisplayAlertAsync("Nicht storniert", f.Message, "OK"); await LadenAsync(); }
            }, schrift: Rot));
        }

        _inhalt.Add(L("Verlauf", fett: true));
        foreach (var h in a.Verlauf)
            _inhalt.Add(Klein($"{Zeit(h.GeaendertAm)} – {(Status.TryGetValue(h.NeuerStatus, out var s) ? s.Symbol + " " + s.Text : h.NeuerStatus)} · {h.Von}{(h.Kommentar is null ? "" : " · " + h.Kommentar)}"));
    }
}
