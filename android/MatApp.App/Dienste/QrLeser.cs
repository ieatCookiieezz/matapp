using ZXing;
using ZXing.Common;

namespace MatApp.App.Dienste;

/// <summary>Inhalt des Einrichtungs-QR-Codes aus der Büro-Oberfläche (Admin → Geräte).</summary>
public record Einrichtung(string? Server, string Token);

/// <summary>
/// Liest den QR-Code zum Einrichten des Wandtablets: Die Kamera macht ein Foto,
/// ZXing sucht darin den Code. Inhalt: matapp://einrichten?server=…&amp;token=…
/// (ein reines Token wird auch angenommen).
/// </summary>
public static class QrLeser
{
    public static Einrichtung? Auswerten(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (!text.StartsWith("matapp://", StringComparison.OrdinalIgnoreCase))
            return text.Length >= 20 && !text.Contains(' ') ? new Einrichtung(null, text) : null;

        var frage = text.IndexOf('?') is var i and >= 0 ? text[(i + 1)..] : "";
        string? server = null, token = null;
        foreach (var teil in frage.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = teil.Split('=', 2);
            var wert = kv.Length == 2 ? Uri.UnescapeDataString(kv[1]) : "";
            if (kv[0] == "server") server = wert;
            if (kv[0] == "token") token = wert;
        }
        if (string.IsNullOrEmpty(token)) return null;
        if (server is not null && !server.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) server = null;
        return new Einrichtung(server, token);
    }

    /// <summary>QR-Code in einem Foto suchen. null = keiner gefunden.</summary>
    public static string? AusFoto(string pfad)
    {
#if ANDROID
        // Höchstens ~3200 px laden (Speicher), dann in mehreren Größen und als
        // Bildausschnitt suchen: Fotos vom Bildschirm haben Moiré, hohe Kamera-
        // auflösungen machen die Module zu groß bzw. das Rauschen zu stark.
        var opt = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
        Android.Graphics.BitmapFactory.DecodeFile(pfad, opt);
        var faktor = 1;
        while (Math.Max(opt.OutWidth, opt.OutHeight) / faktor > 3200) faktor *= 2;
        using var bild = Android.Graphics.BitmapFactory.DecodeFile(pfad, new Android.Graphics.BitmapFactory.Options { InSampleSize = faktor });
        if (bild is null) return null;

        var leser = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions { PossibleFormats = new[] { BarcodeFormat.QR_CODE }, TryHarder = true, TryInverted = true },
        };
        string? Lesen(Android.Graphics.Bitmap bm)
        {
            int b = bm.Width, h = bm.Height;
            var pixel = new int[b * h];
            bm.GetPixels(pixel, 0, b, 0, 0, b, h);
            var bytes = new byte[pixel.Length * 4];
            Buffer.BlockCopy(pixel, 0, bytes, 0, bytes.Length);   // ARGB-Int, little endian → B,G,R,A
            return leser.Decode(new RGBLuminanceSource(bytes, b, h, RGBLuminanceSource.BitmapFormat.BGRA32))?.Text;
        }
        string? Skaliert(Android.Graphics.Bitmap quelle, int laengsteSeite)
        {
            var f = (double)laengsteSeite / Math.Max(quelle.Width, quelle.Height);
            if (f >= 1) return Lesen(quelle);
            using var klein = Android.Graphics.Bitmap.CreateScaledBitmap(quelle, (int)(quelle.Width * f), (int)(quelle.Height * f), true)!;
            return Lesen(klein);
        }

        foreach (var groesse in new[] { 1200, 800, 1800, 600, 2600 })
            if (Skaliert(bild, groesse) is { } t) return t;
        // mittlerer Ausschnitt (der Code füllt das Foto oft nicht aus)
        int bw = bild.Width * 3 / 5, bh = bild.Height * 3 / 5;
        using var mitte = Android.Graphics.Bitmap.CreateBitmap(bild, (bild.Width - bw) / 2, (bild.Height - bh) / 2, bw, bh)!;
        foreach (var groesse in new[] { 1000, 700, 1500 })
            if (Skaliert(mitte, groesse) is { } t) return t;
        return null;
#else
        return null;
#endif
    }
}
