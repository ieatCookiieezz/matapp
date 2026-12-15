namespace MatApp.App.Dienste;

// Datenobjekte wie sie die REST-API liefert (JSON camelCase, siehe docs/REST-Endpunkte.md)

public record BenutzerInfo(uint Id, string Login, string Name, List<string> Rollen, bool PinGesetzt);
public record AnmeldeAntwort(string Token, DateTime Ablauf, BenutzerInfo Benutzer, string? Startseite);

public record ArtikelDto(uint Id, string ArtikelNr, string Bezeichnung, string Typ, string Einheit, string? Lagerort, bool Aktiv);
public record ArtikelListe(DateTime Stand, List<ArtikelDto> Artikel);
public record ProjektDto(uint Id, string ProjektNr, string Bezeichnung, string BaustelleOrt, string? Kostenstelle);

public record ProjektKurz(uint Id, string ProjektNr, string Bezeichnung, string BaustelleOrt);
public record PersonKurz(uint Id, string Name);

public record AnforderungKurz(Guid Id, uint Nr, string Status, string Dringlichkeit, ProjektKurz? Projekt,
    string Anforderer, DateTime ErstelltAm, DateTime EingegangenAm, DateOnly? BenoetigtBis, uint Version,
    int Positionen, int Fotos, bool Ueberfaellig, string? Bemerkung, List<string?>? Artikel = null, string? UebernommenVon = null);

public record PositionDto(uint Id, int Nr, string? Bezeichnung, string? ArtikelNr, bool IstFreitext,
    decimal Menge, decimal? MengeGepackt, string Einheit, string? Lagerort);
public record FotoDto(Guid Id, DateTime AufgenommenAm, string Url);
public record VerlaufDto(string? AlterStatus, string NeuerStatus, string Von, string? Geraet, DateTime GeaendertAm, string? Kommentar);
public record NachrichtDto(string Von, uint VonId, string Text, DateTime ErstelltAm);

public record AnforderungDetail(Guid Id, uint Nr, string Status, string Dringlichkeit, uint Version,
    ProjektKurz? Projekt, PersonKurz Anforderer, string? ErfasstVon, DateTime ErstelltAm, DateTime EingegangenAm,
    DateOnly? BenoetigtBis, string? Bemerkung, string? Begruendung,
    List<PositionDto> Positionen, List<FotoDto> Fotos, List<VerlaufDto> Verlauf, List<NachrichtDto> Nachrichten,
    string? UebernommenVon = null, DateTime? UebernommenAm = null);

public record PositionSenden(uint? ArtikelId, string? Freitext, decimal Menge);
public record AnforderungSenden(uint? ProjektId, DateOnly? BenoetigtBis, string Dringlichkeit, string? Bemerkung,
    DateTime ErstelltAm, List<PositionSenden> Positionen);

// Wandtablet
// Wandhandy: Monteure und Lager melden sich per Profilkachel + PIN an (Rollen nur MONTEUR/LAGER)
public record ProfilDto(uint Id, string Name, bool PinGesetzt, bool Gesperrt, DateTime? PauseBis, List<string>? Rollen = null);
public record ProfileAntwort(string Geraet, List<ProfilDto> Profile);
public record PinAntwort(string Token, DateTime Ablauf, PersonKurz Benutzer, int AbmeldenNachSekunden, List<string>? Rollen = null);
public record PackPosition(uint Id, int Nr, string? Artikel, string? ArtikelNr, decimal Menge, decimal? MengeGepackt, string Einheit, string Lagerort);
public record PackAnforderung(Guid Id, uint Nr, string Status, string Dringlichkeit, DateOnly? BenoetigtBis, uint Version,
    string? Bemerkung, bool Ueberfaellig, string? Projekt, string? Baustelle, string Fuer, DateTime? GepacktAm, List<PackPosition> Positionen,
    string? UebernommenVon = null, bool Eigene = false);
public record Packliste(DateTime Stand, List<PackAnforderung> Anforderungen);

public record Gesundheit(string Status, string Version, string Datenbank);

// Wandtablet: Zugang beim Administrator anfragen (Ticket)
public record ZugangsanfrageSenden(string Name, string? RolleWunsch, string? Nachricht);
