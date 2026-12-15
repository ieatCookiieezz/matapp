using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace MatApp.App;

// Einrichtungs-Link aus dem QR-Code (matapp://einrichten?server=…&token=…):
// Scannt die normale Kamera-App den Code, öffnet sie damit diese App.
[IntentFilter(new[] { Intent.ActionView },
    Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = "matapp", DataHost = "einrichten")]
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LinkUebernehmen(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        LinkUebernehmen(intent);
    }

    private static void LinkUebernehmen(Intent? intent)
    {
        if (intent?.Action == Intent.ActionView && intent.DataString is { } link && link.StartsWith("matapp://", StringComparison.OrdinalIgnoreCase))
            App.LinkEmpfangen(link);
    }
}
