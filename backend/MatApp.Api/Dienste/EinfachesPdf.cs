using System.Globalization;
using System.Text;

namespace MatApp.Api.Dienste;

/// <summary>
/// Sehr kleiner PDF-Schreiber für den Monatsreport (nur Text, Helvetica,
/// A4, automatischer Seitenumbruch). Kommt ohne fremde Bibliothek aus,
/// damit keine Lizenzfrage entsteht (A3.3).
/// </summary>
public class EinfachesPdf
{
    private readonly List<List<(float x, float y, float groesse, bool fett, string text)>> _seiten = new();
    private List<(float x, float y, float groesse, bool fett, string text)> _seite = null!;
    private float _y;
    private const float Rand = 50, Oben = 800, Unten = 50;

    static EinfachesPdf() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public EinfachesPdf() => NeueSeite();

    public void NeueSeite()
    {
        _seite = new();
        _seiten.Add(_seite);
        _y = Oben;
    }

    public void Zeile(string text, float groesse = 10, bool fett = false, float x = Rand, float abstand = 1.45f)
    {
        if (_y - groesse * abstand < Unten) NeueSeite();
        _y -= groesse * abstand;
        _seite.Add((x, _y, groesse, fett, text));
    }

    /// <summary>Tabellenzeile: Texte an festen x-Positionen.</summary>
    public void Spalten(float groesse, bool fett, params (float x, string text)[] zellen)
    {
        if (_y - groesse * 1.45f < Unten) NeueSeite();
        _y -= groesse * 1.45f;
        foreach (var (x, t) in zellen) _seite.Add((Rand + x, _y, groesse, fett, t));
    }

    public void Abstand(float pt) => _y -= pt;

    public byte[] Erzeugen()
    {
        var win1252 = Encoding.GetEncoding(1252);
        var objekte = new List<byte[]>();
        int Neu(string inhalt) { objekte.Add(win1252.GetBytes(inhalt)); return objekte.Count; }
        void Setzen(int nr, string inhalt) => objekte[nr - 1] = win1252.GetBytes(inhalt);

        var katalog = Neu("");
        var seitenBaum = Neu("");
        var schrift = Neu("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        var schriftFett = Neu("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");

        var seitenNr = new List<int>();
        for (var i = 0; i < _seiten.Count; i++)
        {
            var sb = new StringBuilder();
            foreach (var (x, y, g, fett, text) in _seiten[i])
                sb.Append(CultureInfo.InvariantCulture, $"BT /{(fett ? "F2" : "F1")} {g} Tf {x:0.##} {y:0.##} Td ({Escape(text)}) Tj ET\n");
            sb.Append(CultureInfo.InvariantCulture, $"BT /F1 8 Tf {Rand} 30 Td (Seite {i + 1} von {_seiten.Count}) Tj ET\n");
            var inhalt = sb.ToString();
            var stream = Neu($"<< /Length {win1252.GetByteCount(inhalt)} >>\nstream\n{inhalt}endstream");
            seitenNr.Add(Neu($"<< /Type /Page /Parent {seitenBaum} 0 R /MediaBox [0 0 595 842] " +
                             $"/Resources << /Font << /F1 {schrift} 0 R /F2 {schriftFett} 0 R >> >> /Contents {stream} 0 R >>"));
        }
        Setzen(katalog, $"<< /Type /Catalog /Pages {seitenBaum} 0 R >>");
        Setzen(seitenBaum, $"<< /Type /Pages /Kids [{string.Join(" ", seitenNr.Select(n => $"{n} 0 R"))}] /Count {seitenNr.Count} >>");

        using var ms = new MemoryStream();
        void Schreibe(string s) { var b = win1252.GetBytes(s); ms.Write(b); }
        Schreibe("%PDF-1.4\n");
        var offsets = new List<long>();
        for (var i = 0; i < objekte.Count; i++)
        {
            offsets.Add(ms.Position);
            Schreibe($"{i + 1} 0 obj\n");
            ms.Write(objekte[i]);
            Schreibe("\nendobj\n");
        }
        var xref = ms.Position;
        Schreibe($"xref\n0 {objekte.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Schreibe($"{o:0000000000} 00000 n \n");
        Schreibe($"trailer\n<< /Size {objekte.Count + 1} /Root {katalog} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)").Replace("\r", "").Replace("\n", " ");
}
