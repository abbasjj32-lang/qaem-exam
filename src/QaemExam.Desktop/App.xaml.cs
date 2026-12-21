using System.Windows;
using QaemExam.Rendering;

namespace QaemExam.Desktop;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(argument => string.Equals(argument, "--smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                // Constructing the real window validates compiled XAML, initial RTL layout,
                // font fallback selection, preview rendering, and the embedded Ministry mark.
                var window = new MainWindow();
                if (window.FlowDirection != FlowDirection.RightToLeft)
                    throw new InvalidOperationException("The main window is not right-to-left.");

                var ministryLogo = MinistryLogoImage.Get();
                if (ministryLogo.PixelWidth != 143 || ministryLogo.PixelHeight != 115)
                    throw new InvalidOperationException("The embedded Ministry logo has unexpected dimensions.");

                Shutdown(0);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                Shutdown(1);
            }
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
