using System.Collections.Concurrent;

namespace MatApp.Api.Dienste;

/// <summary>
/// Logdatei je Tag unter C:\MatApp\logs (Ü2: 30 Tage, ohne Kennwörter und ohne Fotos).
/// Bewusst klein gehalten statt einer zusätzlichen Bibliothek.
/// </summary>
public sealed class DateiLoggerProvider : ILoggerProvider
{
    private readonly string _ordner;
    private readonly object _sperre = new();
    private readonly ConcurrentDictionary<string, DateiLogger> _logger = new();

    public DateiLoggerProvider(string ordner, int tageAufbewahren = 30)
    {
        _ordner = ordner;
        Directory.CreateDirectory(ordner);
        foreach (var alt in Directory.GetFiles(ordner, "matapp-*.log")
                     .Where(f => File.GetLastWriteTime(f) < DateTime.Now.AddDays(-tageAufbewahren)))
        {
            try { File.Delete(alt); } catch { /* egal */ }
        }
    }

    public ILogger CreateLogger(string kategorie) => _logger.GetOrAdd(kategorie, k => new DateiLogger(this, k));

    internal void Schreiben(string zeile)
    {
        var datei = Path.Combine(_ordner, $"matapp-{DateTime.Now:yyyy-MM-dd}.log");
        lock (_sperre)
        {
            try { File.AppendAllText(datei, zeile + Environment.NewLine); } catch { /* Logging darf nie abstürzen */ }
        }
    }

    public void Dispose() { }

    private sealed class DateiLogger(DateiLoggerProvider p, string kategorie) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> fmt)
        {
            if (!IsEnabled(level)) return;
            var kurz = kategorie[(kategorie.LastIndexOf('.') + 1)..];
            p.Schreiben($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level,-11}] {kurz}: {fmt(state, ex)}{(ex is null ? "" : " | " + ex.GetType().Name + ": " + ex.Message)}");
        }
    }
}
