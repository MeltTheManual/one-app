using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Threading;

namespace OneApp;

public partial class MainWindow
{
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(6);
    // For example when Windows starts One App before the network is ready.
    private static readonly TimeSpan UpdateCheckRetryInterval = TimeSpan.FromMinutes(10);
    private Updater? updater;
    private DispatcherTimer? updateTimer;
    private UpdatePhase announcedUpdatePhase;

    /// <summary>Only the installed app calls this, so tests and development builds stay offline.</summary>
    internal void UseUpdater(Updater value, bool checkNow = true)
    {
        updater = value;
        updater.Changed += UpdateUpdatePresentation;
        SettingsUpdateCard.Visibility = Visibility.Visible;
        SettingsVersionText.Visibility = Visibility.Collapsed;
        UpdateUpdatePresentation();
        if (!checkNow) return;
        updateTimer = new DispatcherTimer();
        updateTimer.Tick += (_, _) => CheckForUpdatesQuietly();
        Closed += (_, _) => updateTimer.Stop();
        CheckForUpdatesQuietly();
    }

    private async void CheckForUpdatesQuietly()
    {
        if (updater is null || updateTimer is null) return;
        updateTimer.Stop();
        var succeeded = await updater.CheckAsync(quiet: true);
        if (isClosed) return;
        updateTimer.Interval = succeeded ? UpdateCheckInterval : UpdateCheckRetryInterval;
        updateTimer.Start();
    }

    // The start screen and Settings show the same button.
    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (updater is null || isClosed) return;
        switch (updater.Phase)
        {
            case UpdatePhase.Idle or UpdatePhase.UpToDate or UpdatePhase.CheckFailed:
                await updater.CheckAsync(quiet: false);
                break;
            case UpdatePhase.Available or UpdatePhase.DownloadFailed:
                await updater.DownloadAsync();
                break;
            case UpdatePhase.Ready or UpdatePhase.StartFailed:
                if (await updater.StartSetupAsync()) QuitApplication();
                break;
        }
    }

    private void UpdateNotes_Click(object sender, RoutedEventArgs e) =>
        OpenInDefaultBrowser(updater?.Release?.Page.AbsoluteUri ?? Updater.ReleasesAddress);

    // An update that waits comes first in Settings; otherwise the card stays at the end.
    private void PlaceUpdateCard()
    {
        SettingsContent.Children.Remove(SettingsUpdateCard);
        SettingsContent.Children.Insert(updater is { HasUpdate: true }
            ? SettingsContent.Children.IndexOf(SettingsServicesCard)
            : SettingsContent.Children.IndexOf(SettingsStatus), SettingsUpdateCard);
    }

    private void UpdateUpdatePresentation()
    {
        if (updater is null || isClosed) return;
        var version = updater.Release?.Version.ToString();
        var isBusy = updater.Phase is UpdatePhase.Checking or UpdatePhase.Downloading or UpdatePhase.Starting;
        var action = updater.Phase switch
        {
            UpdatePhase.Checking => "Checking\u2026",
            UpdatePhase.Available => $"Update to {version}",
            UpdatePhase.Downloading => $"Downloading {updater.Progress:P0}",
            UpdatePhase.DownloadFailed or UpdatePhase.StartFailed => "Try again",
            UpdatePhase.Ready => "Restart to update",
            UpdatePhase.Starting => "Restarting\u2026",
            _ => "Check for updates",
        };
        UpdateCardTitle.Text = updater.Phase switch
        {
            UpdatePhase.Ready or UpdatePhase.Starting or UpdatePhase.StartFailed => $"One App {version} is ready",
            _ when version is not null => $"One App {version} is available",
            _ => $"One App {AppVersionText}",
        };
        UpdateCardText.Text = updater.Phase switch
        {
            UpdatePhase.Checking => "Looking for a new version.",
            UpdatePhase.CheckFailed => "Could not look for a new version. Check your internet connection, then try again.",
            UpdatePhase.UpToDate => "You have the newest version.",
            UpdatePhase.Available => $"You have {AppVersionText}. Your sign-ins and settings stay.",
            UpdatePhase.Downloading => "You can keep using One App.",
            UpdatePhase.DownloadFailed => "The download did not finish. Check your internet connection and free disk space, then try again.",
            UpdatePhase.Ready or UpdatePhase.Starting => "One App closes, installs the update and opens again. Finish open drafts first.",
            UpdatePhase.StartFailed => "Windows did not start Setup. Try again, or get Setup from the download page.",
            _ => "One App looks for a new version by itself.",
        };
        UpdateNotesButton.Content = updater.Phase == UpdatePhase.StartFailed ? "Open the download page" : "See what is new";
        UpdateNotesButton.Visibility = updater.HasUpdate ? Visibility.Visible : Visibility.Collapsed;

        foreach (var button in new[] { UpdateCardButton, StartUpdateButton })
        {
            button.Content = action;
            // Not disabled, because a disabled button loses the keyboard focus. A busy updater ignores it.
            button.IsHitTestVisible = !isBusy;
            button.Background = UpdateButtonFill(updater.Phase, updater.Progress);
            button.Foreground = new SolidColorBrush(updater.Phase is UpdatePhase.Ready
                ? System.Windows.Media.Color.FromRgb(0x06, 0x13, 0x16) : System.Windows.Media.Color.FromRgb(0xF4, 0xF7, 0xFB));
        }
        // The start screen has no other text. The label must stay short for the smallest window.
        if (updater.Phase is UpdatePhase.DownloadFailed or UpdatePhase.StartFailed) StartUpdateButton.Content = "Try update again";
        StartUpdateButton.Visibility = updater.HasUpdate ? Visibility.Visible : Visibility.Collapsed;

        SettingsGearDot.Visibility = updater.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(SettingsGear, updater.HasUpdate ? "Settings, update available" : "Settings");
        if (announcedUpdatePhase != updater.Phase)
        {
            announcedUpdatePhase = updater.Phase;
            // WPF tells a screen reader about new text only when asked.
            if (UpdateCardText.IsVisible)
                UIElementAutomationPeer.CreatePeerForElement(UpdateCardText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            else if (StartUpdateButton.IsVisible)
                UIElementAutomationPeer.CreatePeerForElement(StartUpdateButton)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        // While Settings is open the card keeps its place, so nothing moves under the pointer.
        if (!isSettingsOpen) PlaceUpdateCard();
    }

    // The button itself fills while the download runs.
    private static System.Windows.Media.Brush UpdateButtonFill(UpdatePhase phase, double progress)
    {
        var start = System.Windows.Media.Color.FromRgb(0x1C, 0xEB, 0xD7);
        var end = System.Windows.Media.Color.FromRgb(0x42, 0xD9, 0xF3);
        if (phase == UpdatePhase.Ready) return new LinearGradientBrush(start, end, 0);
        var empty = System.Windows.Media.Color.FromArgb(0xEB, 0x0E, 0x16, 0x26);
        if (phase != UpdatePhase.Downloading) return new SolidColorBrush(empty);
        var filled = System.Windows.Media.Color.FromRgb(0x17, 0x6B, 0x70);
        return new LinearGradientBrush(new GradientStopCollection
        {
            new(filled, 0), new(filled, progress), new(empty, progress), new(empty, 1),
        }, 0);
    }
}
