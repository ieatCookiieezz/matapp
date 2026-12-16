using System.Security.Cryptography;
using System.Text.Json;
using MatApp.App.Dienste;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics.Platform;
using static MatApp.App.Ui.Ui;

namespace MatApp.App.Seiten;

// =====================================================================
// Monteur (Handy, Hochformat) – nach der Vorlage
//   »Montage: Anfordern in vier Schritten, Status immer sichtbar«
//   1 Meine Anforderungen → 2 Projekt → 3 Artikel und Menge → 4 Foto
//   → 5 Prüfen und senden → 6 Detail (Verlauf, Fehlteile nachfordern)
// Persona Markus Brenner: Handschuhe, Lesebrille, oft kein Empfang →
// große Tippflächen (≥ 72 dp), große Schrift, alles erst lokal speichern.
// =====================================================================

public class MonteurListeSeite : ContentPage
{
    private readonly VerticalStackLayout _liste = new() { Spacing = 0 };
    private readonly Label _stand = L("", 16, Grau);
    private const string KeinNetzText = "Kein Netz – neue Anforderungen gehen raus, sobald wieder Empfang da ist.";
    private readonly Label _netz = new() { BackgroundColor = Gelb, Padding = 12, FontSize = 17, IsVisible = false, Text = KeinNetzText };
    private string _netzGrund = KeinNetzText;
    private readonly RefreshView _refresh;
    private IDispatcherTimer? _timer;

    public MonteurListeSeite()
    {
        BackgroundColor = Colors.White;
        Title = "Meine Anforderungen";
        if (App.Wandmodus)
        {
            // Wandtablet: Name im Titel, Abmelden immer sichtbar, keine Einstellungen (nur Admin über die Profilseite)
            Title = $"Meine Anforderungen – {App.Ich?.Name}";
            ToolbarItems.Add(new ToolbarItem("Abmelden", null, () => LagerSitzung.Abmelden()));
        }
        else
        {
            ToolbarItems.Add(new ToolbarItem("Einstellungen", null, async () => await Navigation.PushAsync(new EinstellungenSeite()), ToolbarItemOrder.Secondary));
            ToolbarItems.Add(new ToolbarItem("Abmelden", null, async () =>
            {
                if (await DisplayAlertAsync("Abmelden?", "Noch nicht gesendete Anforderungen bleiben auf dem Handy und werden nach der nächsten Anmeldung gesendet.", "Abmelden", "Abbrechen"))
                    await App.AbmeldenAsync();
            }, ToolbarItemOrder.Secondary));
        }

        // Gelber Hinweis antippen → zeigt, was wirklich auf dem Handy gespeichert ist
        _netz.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Navigation.PushAsync(new LokalGespeichertSeite())) });
        ToolbarItems.Add(new ToolbarItem("Auf dem Handy gespeichert", null, async () => await Navigation.PushAsync(new LokalGespeichertSeite()), ToolbarItemOrder.Secondary));
        _refresh = new RefreshView { Content = new ScrollView { Content = new VerticalStackLayout { Padding = new(18, 14), Children = { _netz, _liste, _stand } } } };
        _refresh.Refreshing += async (_, _) => { await LadenAsync(); _refresh.IsRefreshing = false; };

        // Hauptaktion unten, wo der Daumen sie trifft (Vorlage a)
        var neu = Gross("＋ Neue Anforderung", async () => await Navigation.PushAsync(new NeuSeite()));
        neu.Margin = new(18, 8, 18, 18);
        var g = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        g.Add(_refresh, 0, 0);
        g.Add(neu, 0, 1);
        Content = g;
    }

    // Nur die sichtbare Seite hört zu – am Wandtablet entstehen pro Anmeldung neue Seiten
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
        // Token regelmäßig erneuern (liest die AD-Gruppen neu) – PIN-Sitzungen am Wandtablet werden nicht erneuert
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
        catch (ApiFehler f) when (f.KeinNetz) { _netzGrund = KeinNetzText; _netz.IsVisible = true; }
        catch (ApiFehler f) { _netzGrund = f.Message; _netz.IsVisible = true; }
        await ZeichnenAsync();
    }

    private async Task ZeichnenAsync()
    {
        if (App.Ich is null) return;
        var (liste, stand) = await App.Speicher.StandAsync<List<AnforderungKurz>>(ListeSchluessel);
        var ausgang = await App.Speicher.AusgangAsync(App.Ich.Id);
        // Alles Asynchrone vor dem Leeren laden – sonst können sich zwei Neuzeichnungen überlappen
        var fotoZahl = new Dictionary<string, int>();
        foreach (var e in ausgang) fotoZahl[e.Id] = (await App.Speicher.FotosAsync(e.Id)).Count;
        _liste.Children.Clear();
        _stand.Text = stand is null ? "Noch kein Stand vom Server." : $"Stand {stand:HH:mm} Uhr · zum Aktualisieren nach unten ziehen";
        var offen = ausgang.Count(x => x.Zustand != "ANGEKOMMEN");
        _netz.Text = _netzGrund + (offen > 0 ? $"\n📱 {offen} Anforderung(en) sicher auf dem Handy gespeichert – antippen zum Ansehen." : "");

        // Noch nicht angekommen: gelber Punkt »Wartet auf Netz« (Vorlage a, Nr. 1047)
        foreach (var e in ausgang)
        {
            var (text, farbe) = e.Zustand switch
            {
                "SENDET" => ("Wird gesendet …", Akzent),
                "FOTOS" => ("Fotos werden gesendet …", Akzent),
                "ANGEKOMMEN" => ("Im Büro angekommen", Gruen),
                _ => ("Wartet auf Netz", Orange),
            };
            var punkt = new Ellipse { Fill = farbe, WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
            var zeile = new HorizontalStackLayout { Spacing = 14, Children = { punkt, L(text, 20) } };
            var inhalt = new VerticalStackLayout { Spacing = 8, Children = { L($"{(e.Nr is { } n ? $"Nr. {n}" : "Neu")} · {e.Ort ?? "Baustelle offen"}", 22, fett: true) } };
            if (!string.IsNullOrEmpty(e.Artikeltext)) inhalt.Add(L(e.Artikeltext, 19, Grau));
            inhalt.Add(zeile);
            inhalt.Add(L($"📱 Auf dem Handy gespeichert {e.ErstelltAm:dd.MM. HH:mm} Uhr · {fotoZahl[e.Id]} Foto(s)", 16, Grau));
            if (e.LetzterFehler is not null) inhalt.Add(L(e.LetzterFehler, 17, Rot));
            var karte = Kachel(inhalt);
            karte.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Navigation.PushAsync(new LokalGespeichertSeite())) });
            _liste.Add(karte);
        }

        if (liste is null || liste.Count == 0)
        {
            if (ausgang.Count == 0) _liste.Add(L("Noch keine Anforderungen. Mit »Neue Anforderung« geht es los.", 19, Grau));
            return;
        }
        foreach (var a in liste.Where(a => ausgang.All(x => x.Id != a.Id.ToString())))
            _liste.Add(KarteFuer(a));
    }

    private View KarteFuer(AnforderungKurz a)
    {
        var ort = a.Projekt?.BaustelleOrt ?? "Baustelle offen";
        var artikel = string.Join(", ", (a.Artikel ?? new()).Where(x => !string.IsNullOrEmpty(x)).Take(3)) + (a.Positionen > 3 ? " …" : "");
        var k = new VerticalStackLayout { Spacing = 8, Children = { L($"Nr. {a.Nr} · {ort}{(a.Dringlichkeit == "EILIG" ? "  ⚡" : "")}", 22, fett: true) } };
        if (artikel.Length > 0) k.Add(L(artikel, 19, Grau));

        var (statusText, farbe) = a.Status switch
        {
            "RUECKFRAGE" => ("? Rückfrage vom Büro – bitte antippen", Color.FromArgb("#8A5A00")),
            "ABGELEHNT" => ("✕ Abgelehnt", Rot),
            "STORNIERT" => ("⊘ Storniert", Grau),
            "FREIGEGEBEN" when a.UebernommenVon is not null => ("Freigegeben · im Lager in Arbeit", Text),
            _ => (Status.TryGetValue(a.Status, out var s) ? s.Text : a.Status, Text),
        };
        if (Stufe(a.Status) > 0) k.Add(Balken(Stufe(a.Status), 5));
        k.Add(L(statusText, 20, farbe, true));
        if (a.Ueberfaellig) k.Add(L($"⚠ benötigt bis {Datum(a.BenoetigtBis)}", 17, Rot));

        var karte = Kachel(k, a.Status == "RUECKFRAGE" ? Color.FromArgb("#8A5A00") : null);
        karte.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Navigation.PushAsync(new DetailSeite(a.Id))) });
        SemanticProperties.SetDescription(karte, $"Anforderung {a.Nr}, {ort}, Status {statusText}");
        return karte;
    }
}

/// <summary>Vorbelegung für »Fehlteile nachfordern«: gleiche Baustelle, fehlende Mengen.</summary>
public record Nachforderung(uint? ProjektId, uint BezugNr, List<(uint? ArtikelId, string Text, string Einheit, decimal Menge)> Positionen);

// ---------------------------------------------------------------------
// Neue Anforderung: Schritt 1–4 (Vorlage b)
// ---------------------------------------------------------------------
public class NeuSeite : ContentPage
{
    private class Pos { public uint? ArtikelId; public string Text = ""; public string Einheit = ""; public decimal Menge = 1; }
    private class FotoLokal { public Guid Id; public string Pfad = ""; public string Sha = ""; public DateTime Zeit; }

    private static readonly string[] Schritte = { "Projekt", "Artikel", "Foto", "Prüfen und senden" };
    private int _schritt = 1;
    private ProjektCache? _projekt;
    private bool _projektGewaehlt;
    private readonly List<Pos> _pos = new();
    private readonly List<FotoLokal> _fotos = new();
    private bool _eilig;
    private DateTime _bis = DateTime.Today.AddDays(1);
    private string _bemerkung = "";
    private readonly Guid _id = Guid.NewGuid();   // UUID entsteht schon offline (Idempotenz)
    private readonly Nachforderung? _vorlage;

    private readonly ContentView _bereich = new();
    private readonly ScrollView _scroll = new();
    private readonly Label _schrittText = L("", 19, Grau);
    private readonly ContentView _balken = new();
    private readonly Label _fehler = L("", 18, Rot);
    private readonly Button _weiter, _zurueck;
    private List<ArtikelCache> _artikel = new();

    private string ProjektSchluessel => $"letztesProjekt-{App.Ich?.Id}";

    public NeuSeite(Nachforderung? vorlage = null)
    {
        _vorlage = vorlage;
        Title = vorlage is null ? "Neue Anforderung" : $"Fehlteile zu Nr. {vorlage.BezugNr}";
        BackgroundColor = Colors.White;
        if (vorlage is not null)
        {
            _bemerkung = $"Fehlteile zu Nr. {vorlage.BezugNr}";
            foreach (var p in vorlage.Positionen) _pos.Add(new Pos { ArtikelId = p.ArtikelId, Text = p.Text, Einheit = p.Einheit, Menge = p.Menge });
        }
        _zurueck = Rahmen("Zurück", async () => { if (_schritt > 1) { _schritt--; await ZeigenAsync(); } else await Navigation.PopAsync(); });
        _weiter = Gross("Weiter", WeiterAsync);
        var unten = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 14, Padding = new(18, 8, 18, 18) };
        unten.Add(_zurueck, 0, 0); unten.Add(_weiter, 1, 0);
        var kopf = new VerticalStackLayout { Padding = new(18, 12, 18, 4), Children = { _schrittText, _balken } };
        var g = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) } };
        g.Add(kopf, 0, 0);
        _scroll.Content = _bereich;
        g.Add(_scroll, 0, 1);
        g.Add(new ContentView { Content = _fehler, Padding = new(18, 0) }, 0, 2);
        g.Add(unten, 0, 3);
        Content = g;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_artikel.Count > 0) return;
        // Lokale Artikelliste sofort zeigen; nur beim allerersten Mal auf den Server warten.
        // Ohne Netz hängt der Schritt so nicht bis zum Timeout.
        _artikel = await App.Speicher.ArtikelAsync();
        if (_artikel.Count == 0) { await App.Sync.StammdatenAsync(); _artikel = await App.Speicher.ArtikelAsync(); }
        else _ = App.Sync.StammdatenAsync();
        // Baustelle vorbelegen (Vorlage: »Projekt wählen – Baustelle vorbelegt«)
        var projekte = await App.Speicher.ProjekteAsync();
        // Preferences kennt kein uint → als long gespeichert
        var vorId = _vorlage?.ProjektId ?? (Preferences.Default.ContainsKey(ProjektSchluessel) ? (uint?)Preferences.Default.Get(ProjektSchluessel, 0L) : null);
        if (vorId is { } id && projekte.FirstOrDefault(p => p.Id == id) is { } vp) { _projekt = vp; _projektGewaehlt = true; }
        if (_vorlage is not null) _schritt = 2;   // Nachforderung: Baustelle steht fest, gleich zu den Artikeln
        await ZeigenAsync();
    }

    private async Task WeiterAsync()
    {
        _fehler.Text = "";
        // Pflichtfelder vor dem Weitergehen prüfen (UA11)
        if (_schritt == 1 && !_projektGewaehlt) { _fehler.Text = "Bitte eine Baustelle wählen oder »Weiß ich nicht«."; return; }
        if (_schritt == 2 && _pos.Count == 0) { _fehler.Text = "Bitte mindestens einen Artikel mit ＋ hinzufügen."; return; }
        if (_schritt == 3 && _fotos.Count == 0) { _fehler.Text = "Mindestens ein Foto ist Pflicht."; return; }
        if (_schritt == 4) { await SendenAsync(); return; }
        _schritt++;
        await ZeigenAsync();
    }

    private async Task ZeigenAsync()
    {
        if (_scroll.ScrollY > 0) await _scroll.ScrollToAsync(0, 0, false);   // jeder Schritt beginnt oben
        _schrittText.Text = $"Schritt {_schritt} von 4: {Schritte[_schritt - 1]}";
        _balken.Content = Balken(_schritt, 4);
        _weiter.Text = _schritt == 4 ? "✓ Senden" : "Weiter";
        _zurueck.Text = _schritt == 1 ? "Abbrechen" : "Zurück";
        _bereich.Content = _schritt switch { 1 => await ProjektAnsicht(), 2 => ArtikelAnsicht(), 3 => FotoAnsicht(), _ => Zusammenfassung() };
    }

    // ---- Schritt 1: Projekt (Baustelle vorbelegt) ----
    private async Task<View> ProjektAnsicht()
    {
        var v = new VerticalStackLayout { Padding = new(18, 10), Spacing = 0, Children = { L("Für welche Baustelle?", 20, fett: true), new BoxView { HeightRequest = 10, Color = Colors.Transparent } } };
        foreach (var p in await App.Speicher.ProjekteAsync())
        {
            var gewaehlt = _projektGewaehlt && _projekt?.Id == p.Id;
            var karte = Kachel(new VerticalStackLayout
            {
                Spacing = 4,
                Children = { L($"{(gewaehlt ? "✓ " : "")}{p.BaustelleOrt}", 22, fett: true), L($"{p.ProjektNr} · {p.Bezeichnung}", 18, Grau) },
            }, gewaehlt ? Akzent : null);
            if (gewaehlt) karte.BackgroundColor = AkzentHell;
            karte.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => { Aktivitaet?.Invoke(); _projekt = p; _projektGewaehlt = true; await ZeigenAsync(); }) });
            v.Add(karte);
        }
        var unbekannt = _projektGewaehlt && _projekt is null;
        var weissNicht = Kachel(L((unbekannt ? "✓ " : "") + "Weiß ich nicht – Büro ordnet zu", 20), unbekannt ? Akzent : null);
        if (unbekannt) weissNicht.BackgroundColor = AkzentHell;
        weissNicht.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => { Aktivitaet?.Invoke(); _projekt = null; _projektGewaehlt = true; await ZeigenAsync(); }) });
        v.Add(weissNicht);
        return v;
    }

    // ---- Schritt 2: Artikel (Suche, zuletzt angefragt, alle Artikel A–Z, − Menge +) ----
    /// <summary>Deutsche Sortierung (Ä bei A, Groß-/Kleinschreibung egal).</summary>
    private static readonly StringComparer Alphabet = StringComparer.Create(new System.Globalization.CultureInfo("de-DE"), ignoreCase: true);

    private View ArtikelAnsicht()
    {
        var treffer = new VerticalStackLayout { Spacing = 0 };
        var karten = new VerticalStackLayout { Spacing = 0 };
        var suche = new SearchBar { Placeholder = "Artikel suchen …", FontSize = 20, HeightRequest = 64 };
        var sucheRahmen = new Border { Content = suche, Stroke = Rand, StrokeThickness = 1.5, StrokeShape = new RoundRectangle { CornerRadius = 14 }, Padding = new(6, 2), Margin = new(0, 0, 0, 14) };

        void Neuzeichnen()
        {
            // Beim − / + in der langen Liste an derselben Stelle bleiben (nicht nach oben springen)
            var y = _scroll.ScrollY;
            if (y > 0) Dispatcher.Dispatch(async () => await _scroll.ScrollToAsync(0, y, false));
            treffer.Children.Clear();
            karten.Children.Clear();
            var s = suche.Text?.Trim() ?? "";
            if (s.Length >= 2)
            {
                foreach (var a in _artikel.Where(a => a.Bezeichnung.Contains(s, StringComparison.OrdinalIgnoreCase) || a.ArtikelNr.Contains(s, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Bezeichnung, Alphabet).Take(12))
                {
                    var k = Kachel(new Grid
                    {
                        ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
                        Children = { L(a.Bezeichnung, 20), },
                    });
                    ((Grid)k.Content!).Add(L("＋", 28, Akzent, true), 1, 0);
                    k.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => { Aktivitaet?.Invoke(); Hinzu(a.Id, a.Bezeichnung, a.Einheit); suche.Text = ""; Rueckmeldung(); }) });
                    treffer.Add(k);
                }
                var frei = Kachel(L($"Nicht in der Liste: »{s}« als Freitext übernehmen", 18, Akzent));
                frei.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => { _pos.Add(new Pos { Text = s.Length > 200 ? s[..200] : s, Einheit = "" }); suche.Text = ""; }) });
                treffer.Add(frei);
                return;
            }

            // Ohne Suche: Freitext-Positionen, »Zuletzt angefragt« und darunter ALLE Artikel A–Z –
            // so sieht man am Handy (mit Handschuhen) schon vorher, was es gibt, und tippt nur − / +
            var zuletzt = _artikel.Where(a => a.ZuletztVerwendet != null).OrderByDescending(a => a.ZuletztVerwendet).Take(5).ToList();
            var freitext = _pos.Where(p => p.ArtikelId is null || _artikel.All(a => a.Id != p.ArtikelId)).ToList();
            if (freitext.Count > 0)
            {
                karten.Add(L("Ausgewählt (Freitext)", 19, Grau, true));
                foreach (var p in freitext) karten.Add(MengenKarte(p.Text, p.Einheit, p.Menge, d => Aendern(p, d)));
            }
            if (zuletzt.Count > 0)
            {
                karten.Add(L("Zuletzt angefragt", 19, Grau, true));
                foreach (var a in zuletzt) karten.Add(ArtikelKarte(a));
            }
            if (_artikel.Count == 0)
            {
                karten.Add(L("Artikelliste noch nicht geladen (kein Netz). Freitext über die Suche ist möglich.", 18, Grau));
                return;
            }
            var gewaehlt = _pos.Count(p => p.ArtikelId is not null);
            karten.Add(L($"Alle Artikel A–Z ({_artikel.Count}){(gewaehlt > 0 ? $" · {gewaehlt} ausgewählt" : "")}", 19, Grau, true));
            string? buchstabe = null;
            foreach (var a in _artikel.OrderBy(a => a.Bezeichnung, Alphabet))
            {
                var b = a.Bezeichnung.Length > 0 ? char.ToUpperInvariant(a.Bezeichnung[0]).ToString() : "#";
                if (b != buchstabe)
                {
                    buchstabe = b;
                    var kopf = L(b, 26, Akzent, true);
                    kopf.Margin = new(4, 6, 0, 6);
                    karten.Add(kopf);
                }
                karten.Add(ArtikelKarte(a));
            }
        }

        View ArtikelKarte(ArtikelCache a)
        {
            var p = _pos.FirstOrDefault(x => x.ArtikelId == a.Id);
            return MengenKarte(a.Bezeichnung, a.Einheit, p?.Menge ?? 0, d =>
            {
                var x = _pos.FirstOrDefault(y => y.ArtikelId == a.Id);
                if (x is null && d > 0) { Hinzu(a.Id, a.Bezeichnung, a.Einheit); return; }
                if (x is not null) Aendern(x, d);
            });
        }

        void Hinzu(uint id, string text, string einheit)
        {
            var x = _pos.FirstOrDefault(p => p.ArtikelId == id);
            if (x is not null) x.Menge++; else _pos.Add(new Pos { ArtikelId = id, Text = text, Einheit = einheit });
            Neuzeichnen();
        }
        void Aendern(Pos p, int d)
        {
            p.Menge += d;
            if (p.Menge <= 0) _pos.Remove(p);
            Rueckmeldung();
            Neuzeichnen();
        }

        suche.TextChanged += (_, _) => { Aktivitaet?.Invoke(); Neuzeichnen(); };
        Neuzeichnen();
        return new VerticalStackLayout { Padding = new(18, 10), Spacing = 0, Children = { sucheRahmen, treffer, karten } };
    }

    /// <summary>Karte »OSB-Platte 18 mm  [–] 12 [+] Stk« – Tasten groß genug für Handschuhe.</summary>
    private static View MengenKarte(string text, string einheit, decimal menge, Action<int> aendern)
    {
        Button Taste(string t, int d, string beschreibung)
        {
            var b = new Button
            {
                Text = t, FontSize = 30, WidthRequest = 96, HeightRequest = 80, CornerRadius = 14,
                BackgroundColor = Colors.White, TextColor = Text, BorderColor = Rand, BorderWidth = 2, Padding = 0,
                IsEnabled = d > 0 || menge > 0,
            };
            b.Clicked += (_, _) => { Aktivitaet?.Invoke(); aendern(d); };
            SemanticProperties.SetDescription(b, beschreibung);
            return b;
        }
        var zahl = L(Menge(menge), 30, fett: true);
        zahl.HorizontalTextAlignment = TextAlignment.Center; zahl.VerticalOptions = LayoutOptions.Center; zahl.WidthRequest = 72;
        var einh = L(einheit, 20, Grau); einh.VerticalOptions = LayoutOptions.Center;
        var zeile = new HorizontalStackLayout { Spacing = 14, Children = { Taste("–", -1, $"{text}: weniger"), zahl, Taste("+", +1, $"{text}: mehr"), einh } };
        return Kachel(new VerticalStackLayout { Spacing = 12, Children = { L(text, 21), zeile } }, menge > 0 ? Akzent : null);
    }

    // ---- Schritt 3: Foto (Kamera öffnet direkt, mindestens 1 Foto) ----
    private View FotoAnsicht()
    {
        var bilder = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var f in _fotos)
        {
            var img = new Image { Source = ImageSource.FromFile(f.Pfad), WidthRequest = 150, HeightRequest = 112, Aspect = Aspect.AspectFill, Margin = 4 };
            var weg = new Button { Text = "✕", BackgroundColor = Rot, TextColor = Colors.White, WidthRequest = 52, HeightRequest = 52, CornerRadius = 26, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start };
            weg.Clicked += async (_, _) => { _fotos.Remove(f); try { File.Delete(f.Pfad); } catch { } await ZeigenAsync(); };
            SemanticProperties.SetDescription(weg, "Foto entfernen");
            bilder.Add(new Grid { Children = { img, weg } });
        }
        return new VerticalStackLayout
        {
            Padding = new(18, 10), Spacing = 14,
            Children =
            {
                L("Foto der Einbausituation – so kommt das Richtige.", 20, fett: true),
                Gross("📷  Foto aufnehmen", FotoAufnehmenAsync),
                bilder,
                L($"{_fotos.Count} Foto(s)", 18, Grau),
            },
        };
    }

    private async Task FotoAufnehmenAsync()
    {
        if (!MediaPicker.Default.IsCaptureSupported) { _fehler.Text = "Dieses Gerät hat keine Kamera."; return; }
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted) { _fehler.Text = "Ohne Kamera-Berechtigung kein Foto. Bitte in den Android-Einstellungen erlauben."; return; }
        FileResult? foto;
        LagerSitzung.Extern = true;   // Zeit in der Kamera zählt nicht als Leerlauf (Wandtablet)
        try { foto = await MediaPicker.Default.CapturePhotoAsync(); }
        finally { LagerSitzung.Extern = false; Aktivitaet?.Invoke(); }
        if (foto is null) return;

        var id = Guid.NewGuid();
        var ziel = System.IO.Path.Combine(Speicher.FotoOrdner, id + ".jpg");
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

    // ---- Schritt 4: Prüfen und senden ----
    private View Zusammenfassung()
    {
        var eilig = new Switch { IsToggled = _eilig, OnColor = Rot, Scale = 1.3 };
        eilig.Toggled += (_, e) => _eilig = e.Value;
        var bis = new DatePicker { Date = _bis, MinimumDate = DateTime.Today, FontSize = 20, Format = "dd.MM.yyyy" };
        bis.DateSelected += (_, e) => _bis = e.NewDate ?? _bis;
        var bem = new Editor { Text = _bemerkung, Placeholder = "z. B. Anlieferung an den Hintereingang", FontSize = 19, AutoSize = EditorAutoSizeOption.TextChanges, MaxLength = 500 };
        bem.TextChanged += (_, e) => { Aktivitaet?.Invoke(); _bemerkung = e.NewTextValue; };

        var liste = new VerticalStackLayout { Spacing = 4 };
        foreach (var p in _pos) liste.Add(L($"{Menge(p.Menge)} × {p.Text}", 20));
        return new VerticalStackLayout
        {
            Padding = new(18, 10), Spacing = 10,
            Children =
            {
                Kachel(new VerticalStackLayout { Spacing = 6, Children =
                {
                    L(_projekt is null ? "Baustelle: ordnet das Büro zu" : $"{_projekt.BaustelleOrt} · {_projekt.ProjektNr}", 21, fett: true),
                    liste, L($"{_fotos.Count} Foto(s)", 18, Grau),
                } }),
                L("Benötigt bis", 17, Grau), bis,
                new HorizontalStackLayout { Spacing = 14, Children = { eilig, L("⚡ Eilig (wird zuerst gepackt)", 20) } },
                L("Bemerkung (freiwillig)", 17, Grau), bem,
                L("Ohne Netz wartet die Anforderung auf dem Handy und geht automatisch raus.", 17, Grau),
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
        var artikeltext = string.Join(", ", _pos.Take(3).Select(p => p.Text)) + (_pos.Count > 3 ? " …" : "");
        await App.Speicher.SpeichernAsync(new AusgangEintrag
        {
            Id = _id.ToString(), Json = JsonSerializer.Serialize(daten, ApiClient.Json), ErstelltAm = DateTime.Now, Kurztext = kurz,
            BenutzerId = App.Ich?.Id, Ort = _projekt?.BaustelleOrt, Artikeltext = artikeltext,
        });
        foreach (var f in _fotos)
            await App.Speicher.SpeichernAsync(new AusgangFoto { Id = f.Id.ToString(), AnforderungId = _id.ToString(), Pfad = f.Pfad, Sha256 = f.Sha, AufgenommenAm = f.Zeit });
        foreach (var p in _pos.Where(p => p.ArtikelId is not null)) await App.Speicher.ArtikelVerwendetAsync(p.ArtikelId!.Value);
        // Baustelle fürs nächste Mal vorbelegen – nur Komfort, darf das Senden nie aufhalten
        if (_projekt is not null) try { Preferences.Default.Set(ProjektSchluessel, (long)_projekt.Id); } catch { }

        Rueckmeldung();
        await Navigation.PopToRootAsync();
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
// Detail mit Verlauf (Vorlage c): Status mit Uhrzeit, Positionen, Foto,
// »Fehlteile nachfordern«, Rückfrage beantworten, stornieren
// ---------------------------------------------------------------------
public class DetailSeite : ContentPage
{
    private readonly Guid _id;
    private readonly VerticalStackLayout _inhalt = new() { Padding = new(18, 12), Spacing = 10 };

    public DetailSeite(Guid id)
    {
        _id = id;
        Title = "Anforderung";
        BackgroundColor = Colors.White;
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
        if (a is null) { _inhalt.Add(L("Ohne Netz und noch nie geladen – bitte später erneut öffnen.", 19, Grau)); return; }
        Title = $"Nr. {a.Nr}";

        var ort = a.Projekt?.BaustelleOrt ?? "Baustelle offen";
        _inhalt.Add(L($"{ort}{(a.BenoetigtBis is { } b ? $" · benötigt bis {b:dd.MM.}" : "")}{(a.Dringlichkeit == "EILIG" ? " · ⚡ eilig" : "")}", 20, Grau));

        // Sonderfälle oben, gut sichtbar
        if (a.Status == "RUECKFRAGE") _inhalt.Add(Kachel(L("? Das Büro hat eine Rückfrage – bitte unten antworten.", 19, Color.FromArgb("#8A5A00"), true), Color.FromArgb("#8A5A00")));
        if (a.Status is "ABGELEHNT" or "STORNIERT")
            _inhalt.Add(Kachel(new VerticalStackLayout { Children = { L(a.Status == "ABGELEHNT" ? "✕ Abgelehnt" : "⊘ Storniert", 21, Rot, true), L(a.Begruendung, 18) } }, Rot));

        _inhalt.Add(Verlauf(a));
        _inhalt.Add(new BoxView { HeightRequest = 1.5, Color = Segment, Margin = new(0, 6) });

        _inhalt.Add(L("Positionen", 21, fett: true));
        foreach (var p in a.Positionen)
        {
            var fehlt = p.MengeGepackt is { } g && g < p.Menge ? $"  (gepackt {Menge(g)})" : "";
            _inhalt.Add(L($"{Menge(p.Menge)} × {p.Bezeichnung}{fehlt}", 20, fehlt.Length > 0 ? Rot : Text));
        }

        // Fotos (Vorschau, mit Anmeldung geladen)
        if (a.Fotos.Count > 0)
        {
            var reihe = new HorizontalStackLayout { Spacing = 10 };
            foreach (var f in a.Fotos.Take(4))
            {
                var rahmen = new Border
                {
                    WidthRequest = 150, HeightRequest = 110, Stroke = Rand, StrokeThickness = 1.5, BackgroundColor = Hinter,
                    StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = L("Foto", 18, Grau),
                };
                ((Label)rahmen.Content).HorizontalOptions = LayoutOptions.Center; ((Label)rahmen.Content).VerticalOptions = LayoutOptions.Center;
                reihe.Add(rahmen);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var bytes = await App.Api.FotoLadenAsync(f.Url);
                        MainThread.BeginInvokeOnMainThread(() => rahmen.Content = new Image { Source = ImageSource.FromStream(() => new MemoryStream(bytes)), Aspect = Aspect.AspectFill });
                    }
                    catch { /* ohne Netz bleibt der Platzhalter */ }
                });
            }
            _inhalt.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = reihe, Margin = new(0, 6) });
        }

        _inhalt.Add(L($"Stand {stand:HH:mm} Uhr", 18, Grau));

        if (a.Status is "GEPACKT" or "GELIEFERT" or "ABGESCHLOSSEN")
        {
            _inhalt.Add(Rahmen("Fehlteile nachfordern", async () =>
            {
                // Vorbelegt: gleiche Baustelle, fehlende Mengen (gepackt < bestellt)
                var artikel = await App.Speicher.ArtikelAsync();
                var fehlend = a.Positionen
                    .Where(p => p.MengeGepackt is { } g && g < p.Menge)
                    .Select(p => (ArtikelId: p.ArtikelNr is { } nr ? artikel.FirstOrDefault(x => x.ArtikelNr == nr)?.Id : null,
                                  Text: p.Bezeichnung ?? "", p.Einheit, Menge: p.Menge - (p.MengeGepackt ?? 0)))
                    .ToList();
                await Navigation.PushAsync(new NeuSeite(new Nachforderung(a.Projekt?.Id, a.Nr, fehlend)));
            }));
        }

        // Nachrichten (statt WhatsApp)
        if (a.Nachrichten.Count > 0 || a.Status is "ANGEFORDERT" or "RUECKFRAGE" or "FREIGEGEBEN" or "GEPACKT")
        {
            _inhalt.Add(new BoxView { HeightRequest = 1.5, Color = Segment, Margin = new(0, 6) });
            _inhalt.Add(L("Nachrichten mit dem Büro", 21, fett: true));
            foreach (var n in a.Nachrichten)
                _inhalt.Add(Kachel(new VerticalStackLayout { Children = { L($"{n.Von} · {Zeit(n.ErstelltAm)}", 16, Grau), L(n.Text, 19) } },
                    n.VonId == App.Ich?.Id ? Akzent : null));
        }
        if (a.Status is "ANGEFORDERT" or "RUECKFRAGE" or "FREIGEGEBEN" or "GEPACKT")
        {
            var antwort = new Editor { Placeholder = a.Status == "RUECKFRAGE" ? "Antwort an das Büro" : "Nachricht an das Büro", FontSize = 19, AutoSize = EditorAutoSizeOption.TextChanges, MaxLength = 1000 };
            antwort.TextChanged += (_, _) => Aktivitaet?.Invoke();
            _inhalt.Add(new Border { Content = antwort, Stroke = Rand, StrokeThickness = 1.5, StrokeShape = new RoundRectangle { CornerRadius = 14 }, Padding = new(8, 2) });
            _inhalt.Add(Gross(a.Status == "RUECKFRAGE" ? "Antwort senden" : "Nachricht senden", async () =>
            {
                if (string.IsNullOrWhiteSpace(antwort.Text)) { await DisplayAlertAsync("Hinweis", "Bitte einen Text eingeben.", "OK"); return; }
                try { await App.Api.NachrichtAsync(_id, antwort.Text.Trim()); Rueckmeldung(); await LadenAsync(); }
                catch (ApiFehler f) { await DisplayAlertAsync("Nicht gesendet", f.Message, "OK"); }
            }));
        }
        if (a.Status is "ANGEFORDERT" or "RUECKFRAGE")
        {
            var storno = Rahmen("⊘ Anforderung stornieren", async () =>
            {
                var grund = await DisplayPromptAsync("Stornieren", "Warum wird die Anforderung nicht mehr gebraucht?", "Stornieren", "Abbrechen", maxLength: 500);
                if (string.IsNullOrWhiteSpace(grund)) return;
                try { await App.Api.StatusAsync(_id, "STORNIERT", a.Version, grund.Trim()); Rueckmeldung(); await LadenAsync(); }
                catch (ApiFehler f) { await DisplayAlertAsync("Nicht storniert", f.Message, "OK"); await LadenAsync(); }
            });
            storno.TextColor = Rot;
            _inhalt.Add(storno);
        }
    }

    /// <summary>Senkrechter Verlauf: gefüllter Punkt = erledigt (mit Uhrzeit), leerer Punkt = kommt noch.</summary>
    private static View Verlauf(AnforderungDetail a)
    {
        var stufe = Stufe(a.Status);
        var g = new Grid { ColumnDefinitions = { new(new GridLength(40)), new(GridLength.Star), new(GridLength.Auto) }, RowSpacing = 0, Margin = new(0, 6) };
        for (var i = 0; i < StatusWeg.Length; i++)
        {
            var s = StatusWeg[i];
            var erreicht = i < stufe;
            var jetzt = i == stufe - 1;
            g.RowDefinitions.Add(new RowDefinition(60));

            // Verbindungslinie zum nächsten Punkt
            if (i < StatusWeg.Length - 1)
                g.Add(new BoxView { WidthRequest = 4, Color = i < stufe - 1 ? Akzent : Segment, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Fill, Margin = new(0, 30, 0, -30) }, 0, i);
            g.Add(new Ellipse
            {
                WidthRequest = 30, HeightRequest = 30, Fill = erreicht ? Akzent : Colors.White,
                Stroke = erreicht ? Akzent : Rand, StrokeThickness = 3, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            }, 0, i);

            var text = Status[s].Text + (s == "FREIGEGEBEN" && a.UebernommenVon is not null && a.Status == "FREIGEGEBEN" ? " · im Lager in Arbeit" : "");
            var lbl = L(text, 21, erreicht ? Text : Grau, jetzt);
            lbl.VerticalOptions = LayoutOptions.Center; lbl.Margin = new(10, 0);
            g.Add(lbl, 1, i);

            var wann = a.Verlauf.Where(h => h.NeuerStatus == s).Select(h => (DateTime?)h.GeaendertAm).FirstOrDefault();
            if (erreicht && wann is { } w)
            {
                var lokal = w.ToLocalTime();
                var zeit = L(lokal.Date == DateTime.Today ? lokal.ToString("HH:mm") : lokal.ToString("dd.MM. HH:mm"), 20, Grau);
                zeit.VerticalOptions = LayoutOptions.Center;
                g.Add(zeit, 2, i);
            }
        }
        return g;
    }
}

// ---------------------------------------------------------------------
// »Auf dem Handy gespeichert«: zeigt den Ausgang direkt aus der SQLite-
// Datenbank des Geräts (UA13) – Datei, Einträge, Positionen, Fotodateien.
// Damit lässt sich vorführen, dass ohne Netz wirklich lokal gespeichert wird:
// Flugmodus an → Anforderung senden → hier ansehen → App schließen und neu
// öffnen (Eintrag ist noch da) → Flugmodus aus → geht raus und wird gelöscht.
// ---------------------------------------------------------------------
public class LokalGespeichertSeite : ContentPage
{
    private readonly VerticalStackLayout _inhalt = new() { Padding = new(18, 12), Spacing = 10 };

    public LokalGespeichertSeite()
    {
        Title = "Auf dem Handy gespeichert";
        BackgroundColor = Colors.White;
        var refresh = new RefreshView { Content = new ScrollView { Content = _inhalt } };
        refresh.Command = new Command(async () => { await ZeichnenAsync(); refresh.IsRefreshing = false; });
        Content = refresh;
    }

    private void SyncGeaendert() => MainThread.BeginInvokeOnMainThread(async () => await ZeichnenAsync());

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        LagerSitzung.Eingabe();
        App.Sync.Geaendert -= SyncGeaendert; App.Sync.Geaendert += SyncGeaendert;
        await ZeichnenAsync();
    }

    protected override void OnDisappearing() { base.OnDisappearing(); App.Sync.Geaendert -= SyncGeaendert; }

    private static string Groesse(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1024d / 1024d:N1} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    private async Task ZeichnenAsync()
    {
        // Erst alles laden, dann neu zeichnen (keine halben Listen bei gleichzeitigen Sync-Meldungen)
        var ausgang = (await App.Speicher.AusgangAsync(App.Ich?.Id)).OrderBy(e => e.ErstelltAm).ToList();
        var fotos = new Dictionary<string, List<AusgangFoto>>();
        foreach (var e in ausgang) fotos[e.Id] = await App.Speicher.FotosAsync(e.Id);
        var artikel = (await App.Speicher.ArtikelAsync()).ToDictionary(a => a.Id);
        var db = new FileInfo(Speicher.DbPfad);

        _inhalt.Children.Clear();
        _inhalt.Add(L("Anforderungen ohne Netz werden zuerst hier auf dem Handy gespeichert (SQLite-Datenbank, Fotos als Dateien). " +
                      "Sobald wieder Empfang da ist, gehen sie automatisch raus und werden danach vom Handy gelöscht.", 18));
        _inhalt.Add(Kachel(new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                L("Datenbank auf dem Gerät", 19, fett: true),
                L(db.FullName, 15, Grau),
                L(db.Exists ? $"{Groesse(db.Length)} · zuletzt geändert {db.LastWriteTime:dd.MM.yyyy HH:mm:ss}" : "noch nicht angelegt", 16, Grau),
                L($"Verbindung: {Connectivity.Current.NetworkAccess switch { NetworkAccess.Internet => "Netz da", NetworkAccess.None => "kein Netz", _ => "eingeschränkt" }}", 16, Grau),
            },
        }));

        if (ausgang.Count == 0)
        {
            _inhalt.Add(L("Zurzeit liegt nichts auf dem Handy – alle Anforderungen sind beim Server angekommen.", 19, Gruen, true));
            return;
        }

        _inhalt.Add(L($"{ausgang.Count} Anforderung(en) im Ausgang", 21, fett: true));
        foreach (var e in ausgang)
        {
            var zustand = e.Zustand switch
            {
                "SENDET" => "wird gerade gesendet",
                "FOTOS" => $"beim Server angekommen (Nr. {e.Nr}), Fotos werden noch gesendet",
                "ANGEKOMMEN" => "angekommen, wird gleich vom Handy gelöscht",
                _ => "wartet auf Netz",
            };
            var k = new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    L($"{(e.Nr is { } n ? $"Nr. {n}" : "Neu")} · {e.Ort ?? "Baustelle offen"}", 21, fett: true),
                    L($"Zustand: {zustand}", 18, e.Zustand == "WARTET" ? Orange : Akzent, true),
                    L($"Gespeichert am {e.ErstelltAm:dd.MM.yyyy} um {e.ErstelltAm:HH:mm:ss} Uhr", 16, Grau),
                    L($"ID {e.Id}", 14, Grau),
                },
            };

            // Positionen aus den gespeicherten Daten (genau das, was später an den Server geht)
            try
            {
                var daten = JsonSerializer.Deserialize<AnforderungSenden>(e.Json, ApiClient.Json);
                foreach (var p in daten?.Positionen ?? new())
                {
                    var name = p.ArtikelId is { } id && artikel.TryGetValue(id, out var a) ? a.Bezeichnung : p.Freitext ?? $"Artikel {p.ArtikelId}";
                    k.Add(L($"{Menge(p.Menge)} × {name}", 18));
                }
                if (daten is not null) k.Add(L($"benötigt bis {daten.BenoetigtBis:dd.MM.yyyy} · {(daten.Dringlichkeit == "EILIG" ? "⚡ eilig" : "normal")}", 16, Grau));
            }
            catch (JsonException) { k.Add(L("Daten nicht lesbar", 16, Rot)); }

            foreach (var f in fotos[e.Id])
            {
                var datei = new FileInfo(f.Pfad);
                k.Add(L($"📷 {datei.Name} · {(datei.Exists ? Groesse(datei.Length) : "Datei fehlt")}{(f.Gesendet ? " · gesendet" : "")}", 15, datei.Exists ? Grau : Rot));
            }
            if (e.LetzterFehler is not null) k.Add(L(e.LetzterFehler, 16, Rot));

            // Rohdaten so, wie sie in der Datenbank stehen
            var roh = L(e.Json, 13, Grau);
            roh.FontFamily = "monospace";
            roh.IsVisible = false;
            var zeigen = Rahmen("Gespeicherte Daten anzeigen", () => { roh.IsVisible = !roh.IsVisible; return Task.CompletedTask; });
            zeigen.FontSize = 17; zeigen.MinimumHeightRequest = 56;
            k.Add(zeigen);
            k.Add(roh);
            _inhalt.Add(Kachel(k, e.Zustand == "WARTET" ? Orange : null));
        }

        _inhalt.Add(Gross("⟳ Jetzt senden versuchen", async () =>
        {
            LagerSitzung.Eingabe();
            await App.Sync.SendenAsync();
            await ZeichnenAsync();
        }));
    }
}
