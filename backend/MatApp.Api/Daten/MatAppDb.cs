using Microsoft.EntityFrameworkCore;

namespace MatApp.Api.Daten;

// ---------------------------------------------------------------------
// Entitäten – 1:1 zu den Tabellen in db/MatApp_Schema_MariaDB.sql.
// Das Schema legt das SQL-Skript an, nicht EF (keine Migrationen).
// ---------------------------------------------------------------------

public class Rolle
{
    public byte Id { get; set; }
    public string Name { get; set; } = "";
    public string AdGruppe { get; set; } = "";
}

public class Benutzer
{
    public uint Id { get; set; }
    public string AdLogin { get; set; } = "";
    public string Anzeigename { get; set; } = "";
    public bool Aktiv { get; set; } = true;
    public DateTime? LetzteAnmeldung { get; set; }
    public string? PinHash { get; set; }
    public byte PinFehlversuche { get; set; }
    public DateTime? PinGesperrtBis { get; set; }
    public bool PinGesperrt { get; set; }
    public List<BenutzerRolle> Rollen { get; set; } = new();
}

public class BenutzerRolle
{
    public uint BenutzerId { get; set; }
    public byte RolleId { get; set; }
    public Rolle? Rolle { get; set; }
}

public class Geraet
{
    public ushort Id { get; set; }
    public string Bezeichnung { get; set; } = "";
    public string Typ { get; set; } = "WANDTABLET";   // HANDY, WANDTABLET, PC
    public string? Standort { get; set; }
    public string? TokenHash { get; set; }
    public DateTime? RegistriertAm { get; set; }
    public bool Aktiv { get; set; } = true;
    public DateTime? LetzterKontakt { get; set; }
}

public class Kostenstelle
{
    public ushort Id { get; set; }
    public string Nummer { get; set; } = "";
    public string Bezeichnung { get; set; } = "";
}

public class Projekt
{
    public uint Id { get; set; }
    public string ProjektNr { get; set; } = "";
    public string Bezeichnung { get; set; } = "";
    public string BaustelleOrt { get; set; } = "";
    public ushort KostenstelleId { get; set; }
    public Kostenstelle? Kostenstelle { get; set; }
    public bool Aktiv { get; set; } = true;
    public DateOnly? Beginn { get; set; }
    public DateOnly? Ende { get; set; }
}

public class Lagerort
{
    public ushort Id { get; set; }
    public string Bezeichnung { get; set; } = "";
}

public class Artikel
{
    public uint Id { get; set; }
    public string ArtikelNr { get; set; } = "";
    public string Bezeichnung { get; set; } = "";
    public string Typ { get; set; } = "MATERIAL";     // MATERIAL, WERKZEUG
    public string Einheit { get; set; } = "Stk";
    public ushort? LagerortId { get; set; }
    public Lagerort? Lagerort { get; set; }
    public decimal? Mindestbestand { get; set; }
    public decimal? Einzelpreis { get; set; }
    public bool Aktiv { get; set; } = true;
    public DateTime GeaendertAm { get; set; }
}

public class Anforderung
{
    public Guid Id { get; set; }
    public uint AnforderungNr { get; set; }
    public uint? ProjektId { get; set; }
    public Projekt? Projekt { get; set; }
    public uint AngefordertVon { get; set; }
    public Benutzer? Anforderer { get; set; }
    public uint? ErfasstVon { get; set; }
    public Benutzer? Erfasser { get; set; }
    public DateTime ErstelltAm { get; set; }
    public DateTime EingegangenAm { get; set; }
    public DateOnly? BenoetigtBis { get; set; }
    public string Dringlichkeit { get; set; } = "NORMAL"; // NORMAL, EILIG
    public string Status { get; set; } = StatusWerte.Angefordert;
    public string? Bemerkung { get; set; }
    public uint? FreigegebenVon { get; set; }
    public Benutzer? Freigeber { get; set; }
    public DateTime? FreigegebenAm { get; set; }
    public uint? UebernommenVon { get; set; }   // Lagerist hat die Bestellung übernommen (»Zu packen«)
    public Benutzer? Uebernehmer { get; set; }
    public DateTime? UebernommenAm { get; set; }
    public string? Begruendung { get; set; }
    public uint Version { get; set; } = 1;
    public List<AnforderungPosition> Positionen { get; set; } = new();
    public List<Foto> Fotos { get; set; } = new();
    public List<StatusHistorie> Historie { get; set; } = new();
    public List<Nachricht> Nachrichten { get; set; } = new();
}

/// <summary>Zugangsanfrage vom Wandtablet (Ticket an den Administrator).</summary>
public class Zugangsanfrage
{
    public uint Id { get; set; }
    public string Name { get; set; } = "";
    public string? RolleWunsch { get; set; }      // MONTEUR, LAGER
    public string? Nachricht { get; set; }
    public ushort? GeraetId { get; set; }
    public Geraet? Geraet { get; set; }
    public DateTime ErstelltAm { get; set; }
    public string Status { get; set; } = "OFFEN"; // OFFEN, ERLEDIGT, ABGELEHNT
    public uint? ErledigtVon { get; set; }
    public Benutzer? Erlediger { get; set; }
    public DateTime? ErledigtAm { get; set; }
    public string? Antwort { get; set; }
}

public class AnforderungPosition
{
    public uint Id { get; set; }
    public Guid AnforderungId { get; set; }
    public byte PositionNr { get; set; }
    public uint? ArtikelId { get; set; }
    public Artikel? Artikel { get; set; }
    public string? Freitext { get; set; }
    public decimal Menge { get; set; }
    public decimal? MengeGepackt { get; set; }
}

public class Foto
{
    public Guid Id { get; set; }
    public Guid AnforderungId { get; set; }
    public string Dateipfad { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public uint GroesseBytes { get; set; }
    public DateTime AufgenommenAm { get; set; }
    public DateTime HochgeladenAm { get; set; }
}

public class StatusHistorie
{
    public ulong Id { get; set; }
    public Guid AnforderungId { get; set; }
    public string? AlterStatus { get; set; }
    public string NeuerStatus { get; set; } = "";
    public uint GeaendertVon { get; set; }
    public Benutzer? Benutzer { get; set; }
    public ushort? GeraetId { get; set; }
    public Geraet? Geraet { get; set; }
    public DateTime GeaendertAm { get; set; }
    public string? Kommentar { get; set; }
}

public class Nachricht
{
    public ulong Id { get; set; }
    public Guid AnforderungId { get; set; }
    public uint VerfasserId { get; set; }
    public Benutzer? Verfasser { get; set; }
    public string Text { get; set; } = "";
    public DateTime ErstelltAm { get; set; }
}

public class Lagerbewegung
{
    public ulong Id { get; set; }
    public uint ArtikelId { get; set; }
    public uint? PositionId { get; set; }
    public string Art { get; set; } = "ABGANG";     // ZUGANG, ABGANG, RUECKGABE, KORREKTUR
    public decimal Menge { get; set; }
    public uint GebuchtVon { get; set; }
    public DateTime GebuchtAm { get; set; }
}

public class Bestand
{
    public uint ArtikelId { get; set; }
    public string ArtikelNr { get; set; } = "";
    public string Bezeichnung { get; set; } = "";
    public string Einheit { get; set; } = "";
    public string? Lagerort { get; set; }
    public decimal BestandMenge { get; set; }
    public decimal? Mindestbestand { get; set; }
}

public static class StatusWerte
{
    public const string Angefordert = "ANGEFORDERT";
    public const string Rueckfrage = "RUECKFRAGE";
    public const string Freigegeben = "FREIGEGEBEN";
    public const string Abgelehnt = "ABGELEHNT";
    public const string Gepackt = "GEPACKT";
    public const string Geliefert = "GELIEFERT";
    public const string Abgeschlossen = "ABGESCHLOSSEN";
    public const string Storniert = "STORNIERT";

    public static readonly string[] Alle =
        { Angefordert, Rueckfrage, Freigegeben, Abgelehnt, Gepackt, Geliefert, Abgeschlossen, Storniert };
}

public static class Rollen
{
    public const string Monteur = "MONTEUR";
    public const string Buero = "BUERO";
    public const string Lager = "LAGER";
    public const string GF = "GF";
    public const string Admin = "ADMIN";
}

public class MatAppDb(DbContextOptions<MatAppDb> options) : DbContext(options)
{
    public DbSet<Rolle> Rolle => Set<Rolle>();
    public DbSet<Benutzer> Benutzer => Set<Benutzer>();
    public DbSet<BenutzerRolle> BenutzerRolle => Set<BenutzerRolle>();
    public DbSet<Geraet> Geraet => Set<Geraet>();
    public DbSet<Kostenstelle> Kostenstelle => Set<Kostenstelle>();
    public DbSet<Projekt> Projekt => Set<Projekt>();
    public DbSet<Lagerort> Lagerort => Set<Lagerort>();
    public DbSet<Artikel> Artikel => Set<Artikel>();
    public DbSet<Anforderung> Anforderung => Set<Anforderung>();
    public DbSet<AnforderungPosition> AnforderungPosition => Set<AnforderungPosition>();
    public DbSet<Foto> Foto => Set<Foto>();
    public DbSet<StatusHistorie> StatusHistorie => Set<StatusHistorie>();
    public DbSet<Nachricht> Nachricht => Set<Nachricht>();
    public DbSet<Lagerbewegung> Lagerbewegung => Set<Lagerbewegung>();
    public DbSet<Bestand> Bestand => Set<Bestand>();
    public DbSet<Zugangsanfrage> Zugangsanfrage => Set<Zugangsanfrage>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        // Tabellen- und Spaltennamen: snake_case wie im SQL-Skript
        m.Entity<Rolle>(e => { e.ToTable("rolle"); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.AdGruppe).HasColumnName("ad_gruppe"); });

        m.Entity<Benutzer>(e =>
        {
            e.ToTable("benutzer");
            e.Property(x => x.AdLogin).HasColumnName("ad_login");
            e.Property(x => x.LetzteAnmeldung).HasColumnName("letzte_anmeldung");
            e.Property(x => x.PinHash).HasColumnName("pin_hash");
            e.Property(x => x.PinFehlversuche).HasColumnName("pin_fehlversuche");
            e.Property(x => x.PinGesperrtBis).HasColumnName("pin_gesperrt_bis");
            e.Property(x => x.PinGesperrt).HasColumnName("pin_gesperrt");
            e.HasMany(x => x.Rollen).WithOne().HasForeignKey(x => x.BenutzerId);
        });

        m.Entity<BenutzerRolle>(e =>
        {
            e.ToTable("benutzer_rolle");
            e.HasKey(x => new { x.BenutzerId, x.RolleId });
            e.Property(x => x.BenutzerId).HasColumnName("benutzer_id");
            e.Property(x => x.RolleId).HasColumnName("rolle_id");
            e.HasOne(x => x.Rolle).WithMany().HasForeignKey(x => x.RolleId);
        });

        m.Entity<Geraet>(e =>
        {
            e.ToTable("geraet");
            e.Property(x => x.TokenHash).HasColumnName("token_hash");
            e.Property(x => x.RegistriertAm).HasColumnName("registriert_am");
            e.Property(x => x.LetzterKontakt).HasColumnName("letzter_kontakt");
        });

        m.Entity<Kostenstelle>(e => e.ToTable("kostenstelle"));

        m.Entity<Projekt>(e =>
        {
            e.ToTable("projekt");
            e.Property(x => x.ProjektNr).HasColumnName("projekt_nr");
            e.Property(x => x.BaustelleOrt).HasColumnName("baustelle_ort");
            e.Property(x => x.KostenstelleId).HasColumnName("kostenstelle_id");
            e.HasOne(x => x.Kostenstelle).WithMany().HasForeignKey(x => x.KostenstelleId);
        });

        m.Entity<Lagerort>(e => e.ToTable("lagerort"));

        m.Entity<Artikel>(e =>
        {
            e.ToTable("artikel");
            e.Property(x => x.ArtikelNr).HasColumnName("artikel_nr");
            e.Property(x => x.LagerortId).HasColumnName("lagerort_id");
            e.Property(x => x.GeaendertAm).HasColumnName("geaendert_am").ValueGeneratedOnAddOrUpdate();
            e.HasOne(x => x.Lagerort).WithMany().HasForeignKey(x => x.LagerortId);
        });

        m.Entity<Anforderung>(e =>
        {
            e.ToTable("anforderung");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.AnforderungNr).HasColumnName("anforderung_nr").ValueGeneratedOnAdd();
            e.Property(x => x.AnforderungNr).Metadata.SetBeforeSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
            e.Property(x => x.AnforderungNr).Metadata.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
            e.Property(x => x.ProjektId).HasColumnName("projekt_id");
            e.Property(x => x.AngefordertVon).HasColumnName("angefordert_von");
            e.Property(x => x.ErfasstVon).HasColumnName("erfasst_von");
            e.Property(x => x.ErstelltAm).HasColumnName("erstellt_am");
            e.Property(x => x.EingegangenAm).HasColumnName("eingegangen_am");
            e.Property(x => x.BenoetigtBis).HasColumnName("benoetigt_bis");
            e.Property(x => x.FreigegebenVon).HasColumnName("freigegeben_von");
            e.Property(x => x.FreigegebenAm).HasColumnName("freigegeben_am");
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne(x => x.Projekt).WithMany().HasForeignKey(x => x.ProjektId);
            e.HasOne(x => x.Anforderer).WithMany().HasForeignKey(x => x.AngefordertVon);
            e.HasOne(x => x.Erfasser).WithMany().HasForeignKey(x => x.ErfasstVon);
            e.Property(x => x.UebernommenVon).HasColumnName("uebernommen_von");
            e.Property(x => x.UebernommenAm).HasColumnName("uebernommen_am");
            e.HasOne(x => x.Freigeber).WithMany().HasForeignKey(x => x.FreigegebenVon);
            e.HasOne(x => x.Uebernehmer).WithMany().HasForeignKey(x => x.UebernommenVon);
            e.HasMany(x => x.Positionen).WithOne().HasForeignKey(x => x.AnforderungId);
            e.HasMany(x => x.Fotos).WithOne().HasForeignKey(x => x.AnforderungId);
            e.HasMany(x => x.Historie).WithOne().HasForeignKey(x => x.AnforderungId);
            e.HasMany(x => x.Nachrichten).WithOne().HasForeignKey(x => x.AnforderungId);
        });

        m.Entity<AnforderungPosition>(e =>
        {
            e.ToTable("anforderung_position");
            e.Property(x => x.AnforderungId).HasColumnName("anforderung_id");
            e.Property(x => x.PositionNr).HasColumnName("position_nr");
            e.Property(x => x.ArtikelId).HasColumnName("artikel_id");
            e.Property(x => x.MengeGepackt).HasColumnName("menge_gepackt");
            e.HasOne(x => x.Artikel).WithMany().HasForeignKey(x => x.ArtikelId);
        });

        m.Entity<Foto>(e =>
        {
            e.ToTable("foto");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.AnforderungId).HasColumnName("anforderung_id");
            e.Property(x => x.GroesseBytes).HasColumnName("groesse_bytes");
            e.Property(x => x.AufgenommenAm).HasColumnName("aufgenommen_am");
            e.Property(x => x.HochgeladenAm).HasColumnName("hochgeladen_am");
        });

        m.Entity<StatusHistorie>(e =>
        {
            e.ToTable("status_historie");
            e.Property(x => x.AnforderungId).HasColumnName("anforderung_id");
            e.Property(x => x.AlterStatus).HasColumnName("alter_status");
            e.Property(x => x.NeuerStatus).HasColumnName("neuer_status");
            e.Property(x => x.GeaendertVon).HasColumnName("geaendert_von");
            e.Property(x => x.GeraetId).HasColumnName("geraet_id");
            e.Property(x => x.GeaendertAm).HasColumnName("geaendert_am");
            e.HasOne(x => x.Benutzer).WithMany().HasForeignKey(x => x.GeaendertVon);
            e.HasOne(x => x.Geraet).WithMany().HasForeignKey(x => x.GeraetId);
        });

        m.Entity<Nachricht>(e =>
        {
            e.ToTable("nachricht");
            e.Property(x => x.AnforderungId).HasColumnName("anforderung_id");
            e.Property(x => x.VerfasserId).HasColumnName("verfasser_id");
            e.Property(x => x.ErstelltAm).HasColumnName("erstellt_am");
            e.HasOne(x => x.Verfasser).WithMany().HasForeignKey(x => x.VerfasserId);
        });

        m.Entity<Lagerbewegung>(e =>
        {
            e.ToTable("lagerbewegung");
            e.Property(x => x.ArtikelId).HasColumnName("artikel_id");
            e.Property(x => x.PositionId).HasColumnName("position_id");
            e.Property(x => x.GebuchtVon).HasColumnName("gebucht_von");
            e.Property(x => x.GebuchtAm).HasColumnName("gebucht_am");
        });

        m.Entity<Zugangsanfrage>(e =>
        {
            e.ToTable("zugangsanfrage");
            e.Property(x => x.RolleWunsch).HasColumnName("rolle_wunsch");
            e.Property(x => x.GeraetId).HasColumnName("geraet_id");
            e.Property(x => x.ErstelltAm).HasColumnName("erstellt_am").ValueGeneratedOnAdd();
            e.Property(x => x.ErledigtVon).HasColumnName("erledigt_von");
            e.Property(x => x.ErledigtAm).HasColumnName("erledigt_am");
            e.HasOne(x => x.Geraet).WithMany().HasForeignKey(x => x.GeraetId);
            e.HasOne(x => x.Erlediger).WithMany().HasForeignKey(x => x.ErledigtVon);
        });

        m.Entity<Bestand>(e =>
        {
            e.ToView("v_bestand");
            e.HasNoKey();
            e.Property(x => x.ArtikelId).HasColumnName("artikel_id");
            e.Property(x => x.ArtikelNr).HasColumnName("artikel_nr");
            e.Property(x => x.BestandMenge).HasColumnName("bestand");
        });
    }
}
