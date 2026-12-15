using Microsoft.Maui.Controls.Shapes;

namespace MatApp.App.Ui;

/// <summary>
/// Bausteine der Oberfläche. Große Tippflächen für Handschuhe
/// (Handy 64 dp Hauptaktion / 56 dp sonst, Tablet 72 dp), Schrift 18–20 sp,
/// Status immer mit Text + Symbol + Farbe (A2 Kap. 6.1, UA5, UA7).
/// </summary>
public static class Ui
{
    public static readonly Color Blau = Color.FromArgb("#1D4F91");
    public static readonly Color Text = Color.FromArgb("#1B1F24");
    public static readonly Color Grau = Color.FromArgb("#4A525C");
    public static readonly Color Linie = Color.FromArgb("#C9D1DB");
    public static readonly Color Hinter = Color.FromArgb("#F4F6F9");
    public static readonly Color Rot = Color.FromArgb("#B3261E");
    public static readonly Color Gruen = Color.FromArgb("#1E6B34");
    public static readonly Color Gelb = Color.FromArgb("#FFF1C2");

    public static double Grundschrift { get; set; } = 18;
    public static double Haupthoehe { get; set; } = 64;

    /// <summary>Wird bei jedem Tippen auf einen Knopf aufgerufen (Leerlauf-Abmeldung am Wandhandy).</summary>
    public static Action? Aktivitaet { get; set; }

    // Status wie in der Weboberfläche (wwwroot/js/gemeinsam.js)
    public static readonly Dictionary<string, (string Text, string Symbol, Color Farbe)> Status = new()
    {
        ["ANGEFORDERT"]   = ("Angefordert",   "●", Color.FromArgb("#1D4F91")),
        ["RUECKFRAGE"]    = ("Rückfrage",     "?", Color.FromArgb("#8A5A00")),
        ["FREIGEGEBEN"]   = ("Freigegeben",   "✓", Color.FromArgb("#1E6B34")),
        ["ABGELEHNT"]     = ("Abgelehnt",     "✕", Color.FromArgb("#B3261E")),
        ["GEPACKT"]       = ("Gepackt",       "▣", Color.FromArgb("#5B3A91")),
        ["GELIEFERT"]     = ("Geliefert",     "➜", Color.FromArgb("#00636B")),
        ["ABGESCHLOSSEN"] = ("Abgeschlossen", "■", Color.FromArgb("#3D4650")),
        ["STORNIERT"]     = ("Storniert",     "⊘", Color.FromArgb("#6B6B6B")),
    };
    public static readonly string[] StatusWeg = { "ANGEFORDERT", "FREIGEGEBEN", "GEPACKT", "GELIEFERT", "ABGESCHLOSSEN" };

    public static Label Titel(string t, double? groesse = null) => new()
    {
        Text = t, FontSize = groesse ?? Grundschrift + 6, FontAttributes = FontAttributes.Bold, TextColor = Text, Margin = new(0, 0, 0, 6),
    };

    public static Label L(string? t, double? groesse = null, Color? farbe = null, bool fett = false) => new()
    {
        Text = t ?? "", FontSize = groesse ?? Grundschrift, TextColor = farbe ?? Text,
        FontAttributes = fett ? FontAttributes.Bold : FontAttributes.None, LineBreakMode = LineBreakMode.WordWrap,
    };

    public static Label Klein(string? t) => L(t, Grundschrift - 3, Grau);

    public static Button Knopf(string t, Func<Task> klick, Color? hinter = null, Color? schrift = null, bool haupt = false)
    {
        var b = new Button
        {
            Text = t, FontSize = haupt ? Grundschrift + 2 : Grundschrift, FontAttributes = haupt ? FontAttributes.Bold : FontAttributes.None,
            BackgroundColor = hinter ?? Colors.White, TextColor = schrift ?? (hinter is null ? Blau : Colors.White),
            BorderColor = hinter ?? Blau, BorderWidth = 2, CornerRadius = 8,
            MinimumHeightRequest = haupt ? Haupthoehe : Haupthoehe - 8, Padding = new(14, 8),
        };
        b.Clicked += async (_, _) =>
        {
            if (!b.IsEnabled) return;
            Aktivitaet?.Invoke();
            b.IsEnabled = false;
            try { await klick(); }
            catch (Exception ex) { await Hinweis(b, ex.Message); }
            finally { b.IsEnabled = true; }
        };
        return b;
    }

    public static Button Haupt(string t, Func<Task> klick) => Knopf(t, klick, Blau, Colors.White, true);

    public static Border Karte(View inhalt, Color? rand = null, Color? hinter = null) => new()
    {
        Content = inhalt, Stroke = rand ?? Linie, StrokeThickness = rand is null ? 1 : 3,
        StrokeShape = new RoundRectangle { CornerRadius = 8 }, BackgroundColor = hinter ?? Colors.White,
        Padding = new(14, 12), Margin = new(0, 0, 0, 10),
    };

    public static View StatusChip(string status)
    {
        var (text, symbol, farbe) = Status.TryGetValue(status, out var s) ? s : (status, "", Grau);
        var chip = new Border
        {
            Stroke = farbe, StrokeThickness = 2, StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Padding = new(10, 3), HorizontalOptions = LayoutOptions.Start,
            Content = new Label { Text = $"{symbol} {text}", TextColor = farbe, FontAttributes = FontAttributes.Bold, FontSize = Grundschrift + 1 },
        };
        SemanticProperties.SetDescription(chip, "Status " + text);
        return chip;
    }

    /// <summary>Statusleiste mit allen Stufen (UA5).</summary>
    public static View StatusLeiste(string status)
    {
        var g = new Grid { ColumnSpacing = 2, Margin = new(0, 6) };
        var pos = Array.IndexOf(StatusWeg, status);
        for (var i = 0; i < StatusWeg.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var s = Status[StatusWeg[i]];
            var jetzt = i == pos;
            var lbl = new Label
            {
                Text = $"{s.Symbol}\n{s.Text}", FontSize = Grundschrift - 5, HorizontalTextAlignment = TextAlignment.Center,
                Padding = new(2, 6), TextColor = jetzt ? Colors.White : i < pos ? Color.FromArgb("#123F20") : Grau,
                BackgroundColor = jetzt ? Blau : i < pos ? Color.FromArgb("#CFE3D6") : Color.FromArgb("#ECEFF3"),
                FontAttributes = jetzt ? FontAttributes.Bold : FontAttributes.None,
            };
            g.Add(lbl, i, 0);
        }
        if (pos >= 0) return g;
        return new VerticalStackLayout { Children = { g, StatusChip(status) } };
    }

    // ---------------------------------------------------------------
    // Handy-Ansicht nach der Vorlage »Montage: Anfordern in vier Schritten«
    // (weißer Grund, Karten mit grauem Rand, helle Hauptaktion mit blauem Rand)
    // ---------------------------------------------------------------
    public static readonly Color Akzent = Color.FromArgb("#2563EB");
    public static readonly Color AkzentHell = Color.FromArgb("#DCE8FD");
    public static readonly Color Segment = Color.FromArgb("#D9DDE3");
    public static readonly Color Rand = Color.FromArgb("#9AA3AE");
    public static readonly Color Orange = Color.FromArgb("#E3A008");

    /// <summary>Balken aus Segmenten, die ersten <paramref name="voll"/> blau (Status bzw. Schritt).</summary>
    public static View Balken(int voll, int anzahl, double hoehe = 12)
    {
        var g = new Grid { ColumnSpacing = 8, HeightRequest = hoehe, Margin = new(0, 4) };
        for (var i = 0; i < anzahl; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            g.Add(new Border
            {
                BackgroundColor = i < voll ? Akzent : Segment, StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = hoehe / 2 },
            }, i, 0);
        }
        return g;
    }

    /// <summary>Wie weit eine Anforderung auf dem Weg Angefordert → Abgeschlossen ist (0–5).</summary>
    public static int Stufe(string status) => status switch
    {
        "ANGEFORDERT" or "RUECKFRAGE" => 1,
        "FREIGEGEBEN" => 2, "GEPACKT" => 3, "GELIEFERT" => 4, "ABGESCHLOSSEN" => 5,
        _ => 0,
    };

    /// <summary>Karte im Stil der Vorlage (heller Rand, runde Ecken, großer Innenabstand).</summary>
    public static Border Kachel(View inhalt, Color? rand = null) => new()
    {
        Content = inhalt, Stroke = rand ?? Rand, StrokeThickness = rand is null ? 1.5 : 3,
        StrokeShape = new RoundRectangle { CornerRadius = 14 }, BackgroundColor = Colors.White,
        Padding = new(18, 14), Margin = new(0, 0, 0, 14),
    };

    /// <summary>Große Hauptaktion: hellblau mit blauem Rand (»+ Neue Anforderung«, »Weiter«).</summary>
    public static Button Gross(string t, Func<Task> klick)
    {
        var b = Knopf(t, klick, AkzentHell, Text, true);
        b.BorderColor = Akzent; b.BorderWidth = 3; b.CornerRadius = 14; b.MinimumHeightRequest = 72; b.FontSize = 22;
        return b;
    }

    /// <summary>Zweitaktion: weiß mit grauem Rand (»Zurück«, »Fehlteile nachfordern«).</summary>
    public static Button Rahmen(string t, Func<Task> klick)
    {
        var b = Knopf(t, klick, Colors.White, Text);
        b.BorderColor = Rand; b.BorderWidth = 2; b.CornerRadius = 14; b.MinimumHeightRequest = 72; b.FontSize = 22;
        return b;
    }

    public static string Menge(decimal m) => m.ToString("0.##");
    public static string Datum(DateOnly? d) => d?.ToString("dd.MM.yyyy") ?? "–";
    public static string Zeit(DateTime d) => d.ToLocalTime().ToString("dd.MM. HH:mm");

    public static async Task Hinweis(Element von, string text, string titel = "Hinweis")
    {
        var seite = von as Page ?? FindePage(von) ?? Application.Current?.Windows.FirstOrDefault()?.Page;
        if (seite is not null) await seite.DisplayAlertAsync(titel, text, "OK");
    }

    private static Page? FindePage(Element? e)
    {
        while (e is not null and not Page) e = e.Parent;
        return e as Page;
    }

    public static void Rueckmeldung()
    {
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch { }
    }

    public static ContentPage Seite(string titel, View inhalt, bool scrollen = true) => new()
    {
        Title = titel, BackgroundColor = Hinter,
        Content = scrollen ? new ScrollView { Content = inhalt } : inhalt,
    };
}
