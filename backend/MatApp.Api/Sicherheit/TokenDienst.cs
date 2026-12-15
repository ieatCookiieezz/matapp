using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace MatApp.Api.Sicherheit;

public class TokenOptionen
{
    /// <summary>Schlüssel (mind. 32 Zeichen) – aus der Umgebungsvariable MATAPP_JWT_KEY, nie im Repository.</summary>
    public string Schluessel { get; set; } = "";
    public string Aussteller { get; set; } = "MatApp";
    /// <summary>Gültigkeit für Büro-PC und Handy (Token wird regelmäßig erneuert).</summary>
    public int MinutenAd { get; set; } = 12 * 60;
    /// <summary>Gültigkeit einer PIN-Sitzung am Wandtablet; die Oberfläche meldet nach 2 min Leerlauf ab.</summary>
    public int MinutenPin { get; set; } = 10;
    /// <summary>PIN-Sitzung eines Monteurs am Wandhandy (Anforderung mit Foto erfassen dauert länger); die App meldet nach 5 min Leerlauf ab.</summary>
    public int MinutenPinMonteur { get; set; } = 20;
}

/// <summary>Claim-Namen im Token.</summary>
public static class Claims
{
    public const string BenutzerId = "sub";
    public const string Name = "name";
    public const string Login = "login";
    public const string Rolle = "role";
    public const string Art = "art";        // "ad" = AD-Anmeldung, "pin" = PIN am Wandtablet
    public const string Geraet = "geraet";  // Geräte-ID bei PIN-Sitzungen
}

public class TokenDienst(TokenOptionen opt)
{
    public SymmetricSecurityKey Key { get; } = new(Encoding.UTF8.GetBytes(opt.Schluessel));
    public TokenOptionen Optionen => opt;

    public (string token, DateTime ablauf) Ausstellen(uint benutzerId, string login, string name,
        IEnumerable<string> rollen, string art, ushort? geraetId = null, int? minuten = null)
    {
        var ablauf = DateTime.UtcNow.AddMinutes(minuten ?? (art == "pin" ? opt.MinutenPin : opt.MinutenAd));
        var claims = new List<Claim>
        {
            new(Claims.BenutzerId, benutzerId.ToString()),
            new(Claims.Login, login),
            new(Claims.Name, name),
            new(Claims.Art, art),
        };
        claims.AddRange(rollen.Select(r => new Claim(Claims.Rolle, r)));
        if (geraetId is { } g) claims.Add(new Claim(Claims.Geraet, g.ToString()));

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = opt.Aussteller,
            Audience = opt.Aussteller,
            Expires = ablauf,
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        });
        return (token, ablauf);
    }

    /// <summary>Zufälliges Gerätetoken (wird nur einmal angezeigt; gespeichert wird der SHA-256).</summary>
    public static string NeuesGeraeteToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

/// <summary>PIN-Hash mit PBKDF2-SHA256 (Format: pbkdf2$iterationen$salt$hash).</summary>
public static class PinHasher
{
    private const int Iterationen = 100_000;

    public static string Hash(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterationen, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterationen}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Pruefen(string pin, string? gespeichert)
    {
        if (string.IsNullOrEmpty(gespeichert)) return false;
        var teile = gespeichert.Split('$');
        if (teile.Length != 4 || teile[0] != "pbkdf2") return false;
        var iter = int.Parse(teile[1]);
        var salt = Convert.FromBase64String(teile[2]);
        var soll = Convert.FromBase64String(teile[3]);
        var ist = Rfc2898DeriveBytes.Pbkdf2(pin, salt, iter, HashAlgorithmName.SHA256, soll.Length);
        return CryptographicOperations.FixedTimeEquals(ist, soll);
    }

    public static bool IstGueltig(string? pin) =>
        pin is { Length: >= 4 and <= 6 } && pin.All(char.IsAsciiDigit);
}

/// <summary>Bequemer Zugriff auf den angemeldeten Benutzer.</summary>
public static class ClaimsPrincipalErweiterungen
{
    public static uint BenutzerId(this ClaimsPrincipal u) => uint.Parse(u.FindFirstValue(Claims.BenutzerId)!);
    public static string Login(this ClaimsPrincipal u) => u.FindFirstValue(Claims.Login) ?? "";
    public static ushort? GeraetId(this ClaimsPrincipal u) =>
        ushort.TryParse(u.FindFirstValue(Claims.Geraet), out var g) ? g : null;
    public static bool IstPinSitzung(this ClaimsPrincipal u) => u.FindFirstValue(Claims.Art) == "pin";
    public static bool HatRolle(this ClaimsPrincipal u, params string[] rollen) => rollen.Any(u.IsInRole);
}
