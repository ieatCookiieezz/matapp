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
        // Groß genug für den Code, klein genug für das Handy: längste Seite ≤ 1600 px
        var opt = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
        Android.Graphics.BitmapFactory.DecodeFile(pfad, opt);
        var faktor = 1;
        while (Math.Max(opt.OutWidth, opt.OutHeight) / faktor > 1600) faktor *= 2;
        using var bild = Android.Graphics.BitmapFactory.DecodeFile(pfad, new Android.Graphics.BitmapFactory.Options { InSampleSize = faktor });
        if (bild is null) return null;

        int b = bild.Width, h = bild.Height;
        var pixel = new int[b * h];
        bild.GetPixels(pixel, 0, b, 0, 0, b, h);
        var bytes = new byte[pixel.Length * 4];
        Buffer.BlockCopy(pixel, 0, bytes, 0, bytes.Length);   // ARGB-Int, little endian → B,G,R,A

        var leser = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions { PossibleFormats = new[] { BarcodeFormat.QR_CODE }, TryHarder = true, TryInverted = true },
        };
        return leser.Decode(new RGBLuminanceSource(bytes, b, h, RGBLuminanceSource.BitmapFormat.BGRA32))?.Text;
#else
        return null;
#endif
    }
}
