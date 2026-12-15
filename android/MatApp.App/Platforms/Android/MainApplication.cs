using Android.App;
using Android.Runtime;

namespace MatApp.App;

[Application]
public class MainApplication : MauiApplication
{
	public MainApplication(IntPtr handle, JniHandleOwnership ownership)
		: base(handle, ownership)
	{
		// so früh wie möglich: Abstürze an den Server melden
		Dienste.Absturz.Einrichten();
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
