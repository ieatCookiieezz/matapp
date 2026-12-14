using System.Globalization;
using MatApp.Api.Daten;
using MatApp.Api.Dienste;
using Microsoft.EntityFrameworkCore;
using static MatApp.Api.Daten.StatusWerte;

namespace MatApp.Api.Endpunkte;

public static class BerichtEndpunkte
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/berichte/monat", Monat).WithTags("Berichte")
            .RequireAuthorization(p => p.RequireRole(Rollen.Buero, Rollen.GF))
            .WithSummary("Monatsreport je Baustelle (format=pdf Standard, format=json für die Oberfläche)");
    }

    public record Zeile(string ProjektNr, string Bezeichnung, string Ort, string Kostenstelle,
        int Anforderungen, int Positionen, int Offen, int Geliefert, int Storniert, decimal Kosten, int OhnePreis);

    public static async Task<List<Zeile>> Berechnen(MatAppDb db, int jahr, int monat)
    {
        var von = new DateTime(jahr, monat, 1);
        var bis = von.AddMonths(1);
        var daten = await db.Anforderung.AsNoTracking()
            .Where(a => a.EingegangenAm >= von && a.EingegangenAm < bis)
            .Select(a => new
            {
                a.Status,
                ProjektNr = a.Projekt == null ? "(ohne)" : a.Projekt.ProjektNr,
                Bez = a.Projekt == null ? "noch nicht zugeordnet" : a.Projekt.Bezeichnung,
                Ort = a.Projekt == null ? "" : a.Projekt.BaustelleOrt,
                Ks = a.Projekt == null ? "" : a.Projekt.Kostenstelle!.Nummer,
                Pos = a.Positionen.Select(p => new { Menge = p.MengeGepackt ?? p.Menge, Preis = p.Artikel == null ? null : p.Artikel.Einzelpreis }).ToList(),
            })
            .ToListAsync();

        return daten.GroupBy(d => new { d.ProjektNr, d.Bez, d.Ort, d.Ks })
            .Select(g =>
            {
                var zaehlbar = g.Where(x => x.Status is not (Storniert or Abgelehnt)).ToList();
                var pos = zaehlbar.SelectMany(x => x.Pos).ToList();
                return new Zeile(g.Key.ProjektNr, g.Key.Bez, g.Key.Ort, g.Key.Ks,
                    g.Count(), pos.Count,
                    g.Count(x => x.Status is Angefordert or Rueckfrage or Freigegeben or Gepackt),
                    g.Count(x => x.Status is Geliefert or Abgeschlossen),
                    g.Count(x => x.Status is Storniert or Abgelehnt),
                    pos.Where(p => p.Preis != null).Sum(p => p.Menge * p.Preis!.Value),
                    pos.Count(p => p.Preis == null));
            })
            .OrderBy(z => z.ProjektNr)
            .ToList();
    }

    private static async Task<IResult> Monat(MatAppDb db, int? jahr, int? monat, string? format)
    {
        var heute = DateTime.Today;
        var j = jahr ?? heute.Year;
        var m = monat ?? heute.Month;
        if (m is < 1 or > 12 || j is < 2020 or > 2100) return Fehler.Eingabe("Jahr/Monat ungültig.");
        var zeilen = await Berechnen(db, j, m);
        var monatsName = new DateTime(j, m, 1).ToString("MMMM yyyy", CultureInfo.GetCultureInfo("de-DE"));

        if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            return Results.Ok(new { jahr = j, monat = m, monatsName, baustellen = zeilen,
                summe = new { anforderungen = zeilen.Sum(z => z.Anforderungen), kosten = zeilen.Sum(z => z.Kosten) } });

        var de = CultureInfo.GetCultureInfo("de-DE");
        var pdf = new EinfachesPdf();
        pdf.Zeile("Holzbau Rheingau GmbH – Materialanforderungen", 16, true);
        pdf.Zeile($"Monatsreport je Baustelle: {monatsName}", 12);
        pdf.Zeile($"Erstellt am {DateTime.Now:dd.MM.yyyy HH:mm} aus der MatApp", 8);
        pdf.Abstand(10);
        pdf.Spalten(9, true, (0, "Projekt"), (65, "Baustelle"), (215, "KSt"), (265, "Anf."), (300, "Pos."), (335, "offen"), (372, "geliefert"), (420, "storn."), (455, "Kosten*"));
        foreach (var z in zeilen)
        {
            var baustelle = $"{z.Ort} – {z.Bezeichnung}".Trim(' ', '–');
            if (baustelle.Length > 30) baustelle = baustelle[..29] + "…";
            pdf.Spalten(9, false, (0, z.ProjektNr), (65, baustelle), (215, z.Kostenstelle),
                (265, z.Anforderungen.ToString()), (300, z.Positionen.ToString()), (335, z.Offen.ToString()),
                (372, z.Geliefert.ToString()), (420, z.Storniert.ToString()), (455, z.Kosten.ToString("C", de)));
        }
        pdf.Abstand(4);
        pdf.Spalten(9, true, (0, "Summe"), (265, zeilen.Sum(z => z.Anforderungen).ToString()), (300, zeilen.Sum(z => z.Positionen).ToString()),
            (335, zeilen.Sum(z => z.Offen).ToString()), (372, zeilen.Sum(z => z.Geliefert).ToString()),
            (420, zeilen.Sum(z => z.Storniert).ToString()), (455, zeilen.Sum(z => z.Kosten).ToString("C", de)));
        pdf.Abstand(12);
        pdf.Zeile("* Kosten = (gepackte bzw. angeforderte) Menge × Einzelpreis aus den Stammdaten; stornierte und", 8);
        pdf.Zeile("  abgelehnte Anforderungen zählen nicht. Positionen ohne Preis (Freitext, Preis fehlt): " +
                  zeilen.Sum(z => z.OhnePreis), 8);
        if (zeilen.Count == 0) pdf.Zeile("In diesem Monat sind keine Anforderungen eingegangen.", 10);

        return Results.File(pdf.Erzeugen(), "application/pdf", $"MatApp_Monatsreport_{j}-{m:00}.pdf");
    }
}
