using System.DirectoryServices.AccountManagement;
using System.Runtime.Versioning;

// Die API läuft nur auf dem Windows Server (AD, Windows-Dienst)
[assembly: SupportedOSPlatform("windows")]

namespace MatApp.Api.Sicherheit;

/// <summary>Was die API über ein AD-Konto wissen muss.</summary>
public record AdKonto(string Login, string Anzeigename, bool Aktiv, IReadOnlyCollection<string> Gruppen);

public class AdOptionen
{
    /// <summary>DNS-Name der Domäne, z. B. holzbauer.local. Leer = Domäne des Servers.</summary>
    public string? Domaene { get; set; }
    /// <summary>Lesekonto (svc_matapp). Leer = Konto des Dienstes (LocalSystem auf dem DC).</summary>
    public string? DienstkontoLogin { get; set; }
    public string? DienstkontoKennwort { get; set; }
}

/// <summary>
/// Prüft Benutzername/Kennwort beim Active Directory und liest die Gruppen.
/// Die API läuft auf dem Domänencontroller; die Verbindung ist per
/// Kerberos/Negotiate signiert und verschlüsselt (entspricht LDAPS).
/// </summary>
[SupportedOSPlatform("windows")]
public class AdDienst(AdOptionen opt, ILogger<AdDienst> log)
{
    private PrincipalContext NeuerKontext() =>
        string.IsNullOrEmpty(opt.DienstkontoLogin)
            ? new PrincipalContext(ContextType.Domain, opt.Domaene)
            : new PrincipalContext(ContextType.Domain, opt.Domaene, opt.DienstkontoLogin, opt.DienstkontoKennwort);

    /// <summary>"HOLZBAUER\m.brenner" oder "m.brenner@holzbauer.local" → "m.brenner"</summary>
    public static string NormalisiereLogin(string eingabe)
    {
        var s = eingabe.Trim();
        var i = s.IndexOf('\\');
        if (i >= 0) s = s[(i + 1)..];
        var at = s.IndexOf('@');
        if (at >= 0) s = s[..at];
        return s.ToLowerInvariant();
    }

    /// <summary>Kennwort prüfen. null = falsch, Konto unbekannt oder gesperrt.</summary>
    public AdKonto? Anmelden(string login, string kennwort)
    {
        login = NormalisiereLogin(login);
        if (login.Length == 0 || kennwort.Length == 0) return null;
        try
        {
            using var ctx = NeuerKontext();
            if (!ctx.ValidateCredentials(login, kennwort, ContextOptions.Negotiate | ContextOptions.Signing | ContextOptions.Sealing))
            {
                log.LogInformation("Anmeldung abgelehnt für {Login}", login);
                return null;
            }
            return Lesen(ctx, login);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "AD nicht erreichbar bei Anmeldung von {Login}", login);
            throw new AdNichtErreichbarException(ex);
        }
    }

    /// <summary>Konto ohne Kennwort lesen (Token-Erneuerung, PIN-Sitzung, Windows-Anmeldung).</summary>
    public AdKonto? Lesen(string login)
    {
        login = NormalisiereLogin(login);
        try
        {
            using var ctx = NeuerKontext();
            return Lesen(ctx, login);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "AD nicht erreichbar beim Lesen von {Login}", login);
            throw new AdNichtErreichbarException(ex);
        }
    }

    /// <summary>
    /// Alle Konten, die (auch verschachtelt) Mitglied einer der Gruppen sind – für die
    /// vorgegebene Nutzerauswahl am Wandtablet, ohne dass sich jemand vorher anmelden muss.
    /// </summary>
    public List<AdKonto> KontenInGruppen(IEnumerable<string> gruppen)
    {
        try
        {
            using var ctx = NeuerKontext();
            var logins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in gruppen)
            {
                using var g = GroupPrincipal.FindByIdentity(ctx, IdentityType.SamAccountName, name);
                if (g is null) { log.LogWarning("AD-Gruppe {Gruppe} nicht gefunden", name); continue; }
                foreach (var m in g.GetMembers(recursive: true))
                {
                    try { if (m is UserPrincipal && m.SamAccountName is { } s) logins.Add(s.ToLowerInvariant()); }
                    finally { m.Dispose(); }
                }
            }
            return logins.Select(l => Lesen(ctx, l)).OfType<AdKonto>().ToList();
        }
        catch (Exception ex)
        {
            log.LogError(ex, "AD nicht erreichbar beim Abgleich der Gruppen");
            throw new AdNichtErreichbarException(ex);
        }
    }

    private static AdKonto? Lesen(PrincipalContext ctx, string login)
    {
        using var u = UserPrincipal.FindByIdentity(ctx, IdentityType.SamAccountName, login);
        if (u is null) return null;

        var aktiv = u.Enabled == true
                    && !u.IsAccountLockedOut()
                    && (u.AccountExpirationDate is null || u.AccountExpirationDate > DateTime.UtcNow);

        // GetAuthorizationGroups löst auch verschachtelte Gruppen auf
        var gruppen = new List<string>();
        foreach (var g in u.GetAuthorizationGroups())
        {
            try { if (g.SamAccountName is { } n) gruppen.Add(n); }
            catch { /* nicht auflösbare SIDs überspringen */ }
            finally { g.Dispose(); }
        }
        var name = string.IsNullOrWhiteSpace(u.DisplayName) ? login : u.DisplayName;
        return new AdKonto(login, name, aktiv, gruppen);
    }
}

public class AdNichtErreichbarException(Exception inner) : Exception("Active Directory nicht erreichbar", inner);
