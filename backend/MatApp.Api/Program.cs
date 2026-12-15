// =====================================================================
// MatApp – REST-API (ASP.NET Core) für die Materialanforderung
// Holzbau Rheingau GmbH · FIAE-Gruppe 4 · Klasse 12BE15
//
// Eine API für drei Oberflächen (Systemarchitektur 1.1):
//   Büro-PC  → Browser, ausgeliefert aus wwwroot (buero.html)
//   Handy    → Android-App, Ansicht Monteur
//   Tablet   → Android-App, Ansicht Lager (Gerätetoken + PIN)
// Geheimnisse kommen aus Umgebungsvariablen des Dienstes (Ü2):
//   MATAPP_DB        Verbindungszeichenfolge MariaDB (Konto matapp_api)
//   MATAPP_JWT_KEY   Schlüssel für die Tokens (mind. 32 Zeichen)
//   MATAPP_AD_LOGIN / MATAPP_AD_KENNWORT  optional, Lesekonto svc_matapp
// =====================================================================
using System.Reflection;
using MatApp.Api.Daten;
using MatApp.Api.Dienste;
using MatApp.Api.Endpunkte;
using MatApp.Api.Sicherheit;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,   // wichtig als Windows-Dienst
});
builder.Host.UseWindowsService(o => o.ServiceName = "MatApp");
var cfg = builder.Configuration;

// ---------- Logging: Datei je Tag + Ereignisprotokoll bei Fehlern ----------
var logOrdner = cfg["MatApp:Logs"] ?? @"C:\MatApp\logs";
builder.Logging.AddProvider(new DateiLoggerProvider(logOrdner));

// ---------- Datenbank ----------
var verbindung = cfg["MATAPP_DB"] ?? cfg.GetConnectionString("MatApp")
    ?? throw new InvalidOperationException("Verbindung zur Datenbank fehlt (Umgebungsvariable MATAPP_DB).");
builder.Services.AddDbContext<MatAppDb>(o => o.UseMySql(verbindung, new MariaDbServerVersion(new Version(11, 4, 0)),
    my => my.EnableRetryOnFailure(3)));

// ---------- Dienste ----------
var tokenOpt = new TokenOptionen { Schluessel = cfg["MATAPP_JWT_KEY"] ?? cfg["MatApp:JwtKey"] ?? "" };
if (tokenOpt.Schluessel.Length < 32)
    throw new InvalidOperationException("MATAPP_JWT_KEY fehlt oder ist kürzer als 32 Zeichen.");
var tokenDienst = new TokenDienst(tokenOpt);
builder.Services.AddSingleton(tokenDienst);
builder.Services.AddSingleton(new AdOptionen
{
    Domaene = cfg["MatApp:Domaene"],
    DienstkontoLogin = cfg["MATAPP_AD_LOGIN"],
    DienstkontoKennwort = cfg["MATAPP_AD_KENNWORT"],
});
builder.Services.AddSingleton<AdDienst>();
builder.Services.AddScoped<BenutzerDienst>();
builder.Services.AddHostedService<AdAbgleichDienst>();   // Profile am Wandtablet aus den AD-Gruppen

// ---------- Anmeldung: Token (Standard) + Windows-Anmeldung für den Büro-PC ----------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = tokenOpt.Aussteller,
            ValidAudience = tokenOpt.Aussteller,
            IssuerSigningKey = tokenDienst.Key,
            NameClaimType = Claims.Name,
            RoleClaimType = Claims.Rolle,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
        o.Events = new JwtBearerEvents
        {
            // Bei jedem Aufruf: Person noch aktiv? Gerät (Wandtablet) nicht gesperrt? (A2 Kap. 4.2)
            OnTokenValidated = async ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<MatAppDb>();
                var p = ctx.Principal!;
                var id = p.BenutzerId();
                if (!await db.Benutzer.AnyAsync(b => b.Id == id && b.Aktiv)) { ctx.Fail("Benutzer gesperrt"); return; }
                if (p.GeraetId() is { } g && !await db.Geraet.AnyAsync(x => x.Id == g && x.Aktiv)) ctx.Fail("Gerät gesperrt");
            },
        };
    })
    .AddNegotiate();
builder.Services.AddAuthorization();

builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "MatApp REST-API";
    doc.Info.Description = "Materialanforderung Holzbau Rheingau GmbH – Version 1. Anmeldung: POST /api/v1/auth/token, dann Header 'Authorization: Bearer <token>'.";
    return Task.CompletedTask;
}));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

var app = builder.Build();
var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

// Unerwartete Fehler: kurze Meldung an die Oberfläche, Details nur ins Log
app.UseExceptionHandler(e => e.Run(async ctx =>
{
    ctx.Response.StatusCode = 500;
    await ctx.Response.WriteAsJsonAsync(new { fehler = "Interner Fehler – bitte erneut versuchen oder den Admin informieren.", code = "SERVER" });
}));
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
});
// Downloads für die Geräte: App (.apk) und Stammzertifikat (.cer) aus C:\MatApp\download
var downloadOrdner = cfg["MatApp:Download"] ?? @"C:\MatApp\download";
Directory.CreateDirectory(downloadOrdner);
var mime = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
mime.Mappings[".apk"] = "application/vnd.android.package-archive";
mime.Mappings[".cer"] = "application/x-x509-ca-cert";
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(downloadOrdner),
    RequestPath = "/download",
    ContentTypeProvider = mime,
    ServeUnknownFileTypes = false,
});
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi("/openapi/{documentName}.json");
app.UseSwaggerUI(o => { o.SwaggerEndpoint("/openapi/v1.json", "MatApp v1"); o.RoutePrefix = "swagger"; o.DocumentTitle = "MatApp API"; });

var api = app.MapGroup("/api/v1");

api.MapGet("/health", async (MatAppDb db, IConfiguration c) =>
{
    var dbOk = false;
    try { dbOk = await db.Database.CanConnectAsync(); } catch { }
    var ablage = c["MatApp:Fotoablage"] ?? @"C:\MatApp\fotos";
    var fotosOk = Directory.Exists(ablage);
    var ok = dbOk && fotosOk;
    return Results.Json(new
    {
        status = ok ? "ok" : "fehler", version, zeit = DateTime.Now,
        datenbank = dbOk ? "ok" : "nicht erreichbar", fotoablage = fotosOk ? "ok" : "fehlt",
    }, statusCode: ok ? 200 : 503);
}).AllowAnonymous().WithTags("Betrieb").WithSummary("Zustand für die Überwachung (ohne Anmeldung)");

// Absturzmeldungen der Android-App (ohne Anmeldung, die App ist dabei ja abgestürzt).
// Begrenzt auf 32 KB je Meldung und 60 Meldungen je Stunde; landet in logs\app-abstuerze.log.
var absturzZeiten = new System.Collections.Concurrent.ConcurrentQueue<DateTime>();
var absturzSperre = new object();
api.MapPost("/absturz", async (HttpRequest req, ILogger<Program> log) =>
{
    while (absturzZeiten.TryPeek(out var t) && t < DateTime.Now.AddHours(-1)) absturzZeiten.TryDequeue(out _);
    if (absturzZeiten.Count >= 60) return Results.StatusCode(429);
    absturzZeiten.Enqueue(DateTime.Now);
    using var leser = new StreamReader(req.Body);
    var puffer = new char[32 * 1024];
    var n = await leser.ReadBlockAsync(puffer, 0, puffer.Length);
    var text = new string(puffer, 0, n).Replace("\0", "");
    var zeile = $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} von {req.HttpContext.Connection.RemoteIpAddress}{Environment.NewLine}{text}{Environment.NewLine}";
    lock (absturzSperre) File.AppendAllText(Path.Combine(logOrdner, "app-abstuerze.log"), zeile);
    log.LogWarning("Absturzmeldung der App von {Ip} ({Laenge} Zeichen)", req.HttpContext.Connection.RemoteIpAddress, n);
    return Results.Ok();
}).AllowAnonymous().WithTags("Betrieb").WithSummary("Absturzbericht der Android-App (Text, höchstens 32 KB)");

AuthEndpunkte.Map(api);
StammdatenEndpunkte.Map(api);
AnforderungEndpunkte.Map(api);
LagerEndpunkte.Map(api);
BerichtEndpunkte.Map(api);

Directory.CreateDirectory(cfg["MatApp:Fotoablage"] ?? @"C:\MatApp\fotos");
app.Logger.LogInformation("MatApp API {Version} startet", version);
app.Run();
