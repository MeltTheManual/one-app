using System.Threading;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows;

namespace OneApp;

public partial class App : System.Windows.Application
{
    // Kept separately for compatibility with published Setup/Uninstall versions.
    private Mutex? installerMarker;
    private SingleInstance? singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var name = $"OneApp.Instance.{identity.User!.Value}.{process.SessionId}";
        singleInstance = new SingleInstance(name);
        if (!singleInstance.IsPrimary)
        {
            if (!singleInstance.ActivateExistingAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult())
                System.Windows.MessageBox.Show("One App is already running, but could not be brought forward. Open it from its tray icon and try again.",
                    "One App", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Older versions cannot receive activation. Avoid a competing window during upgrade.
        if (Mutex.TryOpenExisting(@"Local\OneApp.Running", out var existingMarker))
        {
            existingMarker.Dispose();
            System.Windows.MessageBox.Show("An older copy of One App is still running. Quit it from its tray menu, then open One App again.",
                "One App", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        installerMarker = new Mutex(false, @"Local\OneApp.Running");
        singleInstance.Listen(() => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!Dispatcher.HasShutdownStarted && MainWindow is MainWindow window)
                window.ActivateExistingWindow();
        })));
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        singleInstance?.Dispose();
        installerMarker?.Dispose();
        base.OnExit(e);
    }
}

