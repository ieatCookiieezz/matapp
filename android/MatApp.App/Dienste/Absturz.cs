using System.Text;

namespace MatApp.App.Dienste;

/// <summary>
/// Absturzmeldung: Unbehandelte Fehler werden in eine Datei geschrieben und an
/// den Server geschickt (POST /api/v1/absturz → C:\MatApp\logs\app-abstuerze.log).
/// Klappt das Senden nicht mehr, geht die Datei beim nächsten Start raus.
/// Läuft schon im Konstruktor von MainApplication – also ohne MAUI-Dienste.
/// </summary>
public static class Absturz
{
    private static string? _datei;
    private static int _gemeldet;

    public static void Einrichten()
    {
#if ANDROID
        _datei = Path.Combine(Android.App.Application.Context.FilesDir!.AbsolutePath, "absturz.txt");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Melden(e.ExceptionObject as Exception, "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, e) => { Melden(e.Exception, "Task", beenden: false); e.SetObserved(); };
        Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => Melden(e.Exception, "Android");
        var vorher = Java.Lang.Thread.DefaultUncaughtExceptionHandler;
        Java.Lang.Thread.DefaultUncaughtExceptionHandler = new JavaHandler(vorher);
        // Meldung vom letzten Absturz nachsenden
        if (File.Exists(_datei)) Task.Run(() => { if (Senden(File.ReadAllText(_datei))) File.Delete(_datei); });
#endif
    }

    public static void Melden(Exception? ex, string quelle, bool beenden = true)
    {
        if (beenden && Interlocked.Exchange(ref _gemeldet, 1) == 1) return;   // nur der erste Fehler zählt
        try
        {
            var text = new StringBuilder()
                .AppendLine($"Zeit: {DateTime.Now:yyyy-MM-dd HH:mm:ss}  Quelle: {quelle}")
                .AppendLine($"App: {Version()}  Android: {Android.OS.Build.VERSION.Release} (SDK {(int)Android.OS.Build.VERSION.SdkInt})  Gerät: {Android.OS.Build.Manufacturer} {Android.OS.Build.Model}")
                .AppendLine(ex?.ToString() ?? "(kein Fehlerobjekt)")
                .ToString();
            if (_datei is not null) File.WriteAllText(_datei, text);
            if (Senden(text) && _datei is not null && beenden) File.Delete(_datei);
        }
        catch { /* beim Melden darf nichts mehr schiefgehen */ }
    }

    private static string Version()
    {
        try
        {
            var ctx = Android.App.Application.Context;
            return ctx.PackageManager!.GetPackageInfo(ctx.PackageName!, 0)!.VersionName ?? "?";
        }
        catch { return "?"; }
    }

    /// <summary>Synchron senden (höchstens 6 s) – der Prozess endet gleich danach.</summary>
    private static bool Senden(string text)
    {
        try
        {
            var server = ServerAdresse();
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            var antwort = Task.Run(() => http.PostAsync(server + "/api/v1/absturz", new StringContent(text, Encoding.UTF8, "text/plain"))).Result;
            return antwort.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>Server-Adresse wie in ApiClient, aber direkt aus den Android-Einstellungen (MAUI ist evtl. noch nicht bereit).</summary>
    private static string ServerAdresse()
    {
#if ANDROID
        try
        {
            var ctx = Android.App.Application.Context;
            var prefs = ctx.GetSharedPreferences($"{ctx.PackageName}.microsoft.maui.essentials.preferences", Android.Content.FileCreationMode.Private);
            var s = prefs?.GetString("server", null);
            if (!string.IsNullOrEmpty(s)) return s.TrimEnd('/');
        }
        catch { }
#endif
        return ApiClient.StandardServer;
    }

#if ANDROID
    private class JavaHandler(Java.Lang.Thread.IUncaughtExceptionHandler? vorher) : Java.Lang.Object, Java.Lang.Thread.IUncaughtExceptionHandler
    {
        public void UncaughtException(Java.Lang.Thread t, Java.Lang.Throwable e)
        {
            Melden(new Exception("Java: " + e, null), "Java-Thread " + t.Name);
            vorher?.UncaughtException(t, e);
        }
    }
#endif
}
