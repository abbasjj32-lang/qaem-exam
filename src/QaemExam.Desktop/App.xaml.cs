using System.Windows;
using System.Windows.Threading;
using QaemExam.Rendering;
using QaemExam.Desktop.Services;

namespace QaemExam.Desktop;

public partial class App : System.Windows.Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(argument => string.Equals(argument, "--activation-test", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(ActivationService.IsActivated() ? 0 : 3);
            return;
        }

        if (e.Args.Any(argument => string.Equals(argument, "--smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var window = new MainWindow();
                window.RunSmokeChecks();

                var ministryLogo = MinistryLogoImage.Get();
                if (ministryLogo.PixelWidth != 143 || ministryLogo.PixelHeight != 115)
                    throw new InvalidOperationException("The embedded Ministry logo has unexpected dimensions.");

                // Show the actual WPF window invisibly and let the dispatcher perform layout/render work.
                window.Opacity = 0;
                window.Show();
                Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                window.Close();

                Shutdown(0);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                Shutdown(1);
            }
            return;
        }

#if !DEBUG
        if (!ActivationService.IsActivated())
        {
            MessageBox.Show(
                "این نسخه از آزمون‌ساز قائم برای این رایانه فعال نشده است.\nلطفاً برنامه را از طریق نصب‌کننده رسمی و با سریال معتبر نصب کنید.",
                "نیاز به فعال‌سازی", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(2);
            return;
        }
#endif

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
        await mainWindow.OfferRestoreLatestAutosaveAsync();
    }
}
