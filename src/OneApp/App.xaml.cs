using System.Threading;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;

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
        // A copy that is still closing hands over to this one instead of taking the launch with it.
        var answered = singleInstance.IsPrimary || singleInstance.ActivateExistingOrTakeOver(TimeSpan.FromSeconds(10));
        if (!singleInstance.IsPrimary)
        {
            if (!answered)
                System.Windows.MessageBox.Show("One App is already running, but could not be brought forward. Open it from its tray icon and try again.",
                    "One App", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Older versions cannot receive activation. Avoid a competing window during upgrade.
        if (IsOlderVersionRunning())
        {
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
        var main = new MainWindow();
        main.QuitStarted += BeginClose;
        MainWindow = main;
        main.Show();
        if (Updater.IsInstalledCopy(AppContext.BaseDirectory)) main.UseUpdater(new Updater());
        // 20 seconds without an answer: a view waits for a frozen engine.
        EngineWatch.WatchUiThread(answer => Dispatcher.BeginInvoke(DispatcherPriority.Send, answer), TimeSpan.FromSeconds(2), 10);
    }

    // A copy that just ended can hold its marker a moment longer than its instance mutex.
    private static bool IsOlderVersionRunning()
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (!Mutex.TryOpenExisting(@"Local\OneApp.Running", out var existingMarker)) return false;
            existingMarker.Dispose();
            Thread.Sleep(100);
        }
        return true;
    }

    private void BeginClose()
    {
        singleInstance?.StopListening();
        EngineWatch.Arm();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        // Windows closes One App here; hiding to the tray would only delay the shutdown.
        if (!e.Cancel) (MainWindow as MainWindow)?.PrepareToQuit();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (singleInstance is { IsPrimary: true }) EngineWatch.WaitBriefly();
        installerMarker?.Dispose();
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}

