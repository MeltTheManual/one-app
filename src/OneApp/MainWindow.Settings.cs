using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace OneApp;

public partial class MainWindow
{
    private const string FullscreenGlyph = "\uE740";
    private const string RestoreWindowGlyph = "\uE73F";
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string StartupValueName = "OneApp";
    private const string StartupTurnedOffText =
        "Windows turned off startup for One App. To use it, turn One App on in Task Manager > Startup apps.";
    private AppPreferences preferences = new();
    private bool isSettingsOpen;
    private bool isSettingsHovered;
    private bool isFullscreenHovered;
    private string preferencesNotice = string.Empty;
    private bool startupWasEnabled;
    // The settings file could not be read, so it is kept until the user saves a choice.
    private bool isSettingsFileKept;
    private bool isSavingSettings;
    private bool isLoadingSettings;
    private bool pendingSettingsSave;
    private bool returnHomeWhenSaved;
    private WindowState lastVisibleWindowState;

    private ServiceId[] WheelServices => AppPreferences.NormalizeWheelOrder(preferences.WheelOrder)
        .Where(preferences.EnabledServices.Contains).ToArray();

    private string FullscreenActionLabel => isFullScreen ? "Exit full screen" : "Full screen";

    private void UpdateFullscreenActionPresentation()
    {
        var label = FullscreenActionLabel;
        FullscreenIcon.Text = isFullScreen ? RestoreWindowGlyph : FullscreenGlyph;
        FullscreenControl.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(FullscreenControl, label);
    }

    private void RestoreWindowPreferences()
    {
        preferences = preferencesPath is null
            ? AppPreferences.Load(out var recovered)
            : AppPreferences.LoadFrom(preferencesPath, out recovered);
        isSettingsFileKept = recovered;
        if (recovered)
            preferencesNotice = "Saved settings could not be fully read. Defaults are in use; save to keep them.";
        if (preferences.Window is not { IsValid: true } placement)
            return;

        // Keep the title bar reachable even after a monitor or display scale changes.
        var area = ChooseWorkArea(new Rect(placement.Left, placement.Top, placement.Width, placement.Height), ScreenWorkAreas());
        Width = Math.Max(MinWidth, Math.Min(placement.Width, area.Width));
        Height = Math.Max(MinHeight, Math.Min(placement.Height, area.Height));
        Left = Math.Clamp(placement.Left, area.Left, Math.Max(area.Left, area.Right - Width));
        Top = Math.Clamp(placement.Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (placement.Maximized) WindowState = WindowState.Maximized;
    }

    // The primary screen comes first. Windows gives screen pixels; WPF counts in units of the system scale.
    private static List<Rect> ScreenWorkAreas()
    {
        var areas = new List<Rect> { SystemParameters.WorkArea };
        if (System.Windows.Forms.Screen.PrimaryScreen is not { Bounds.Width: > 0 } primary) return areas;
        var scale = SystemParameters.PrimaryScreenWidth / primary.Bounds.Width;
        areas.AddRange(System.Windows.Forms.Screen.AllScreens.Where(screen => !screen.Primary).Select(screen => new Rect(
            screen.WorkingArea.Left * scale, screen.WorkingArea.Top * scale,
            screen.WorkingArea.Width * scale, screen.WorkingArea.Height * scale)));
        return areas;
    }

    /// <summary>The screen that shows most of the window, or the first one when none does.</summary>
    internal static Rect ChooseWorkArea(Rect window, IReadOnlyList<Rect> areas)
    {
        double Shown(Rect area) => Rect.Intersect(window, area) is { IsEmpty: false } shown ? shown.Width * shown.Height : 0;
        return areas.OrderByDescending(Shown).First();
    }

    private WindowPlacement? CurrentWindowPlacement()
    {
        var bounds = isFullScreen ? boundsBeforeFullScreen
            : WindowState == WindowState.Normal
                ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        var result = new WindowPlacement
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = (isFullScreen ? windowStateBeforeFullScreen : lastVisibleWindowState) == WindowState.Maximized,
        };
        return result.IsValid ? result : preferences.Window;
    }

    private void SaveWindowPlacement()
    {
        if (isHiddenToTray || !IsLoaded) return;
        preferences.Window = CurrentWindowPlacement();
        try { SavePreferences(preferences, automatic: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            preferencesNotice = "Window position could not be saved. Check access to your local app-data folder.";
        }
    }

    private void UpdateSwitcherHover()
    {
        var gearPoint = Mouse.GetPosition(SettingsGear);
        var overGear = gearPoint.X >= 0 && gearPoint.Y >= 0
            && gearPoint.X <= SettingsGear.ActualWidth && gearPoint.Y <= SettingsGear.ActualHeight;
        var fullscreenPoint = Mouse.GetPosition(FullscreenControl);
        var overFullscreen = fullscreenPoint.X >= 0 && fullscreenPoint.Y >= 0
            && fullscreenPoint.X <= FullscreenControl.ActualWidth
            && fullscreenPoint.Y <= FullscreenControl.ActualHeight;
        var lyricsPoint = Mouse.GetPosition(LyricsControl);
        var overLyrics = LyricsControl.IsVisible && lyricsPoint.X >= 0 && lyricsPoint.Y >= 0
            && lyricsPoint.X <= LyricsControl.ActualWidth && lyricsPoint.Y <= LyricsControl.ActualHeight;
        SetSettingsHovered(overGear);
        SetFullscreenHovered(overFullscreen);
        SetLyricsHovered(overLyrics);
        var overAction = overGear || overFullscreen || overLyrics;
        SetHoveredService(overAction ? null : ServiceFromWheelPoint(Mouse.GetPosition(WheelCanvas)));
        UpdateFullscreenActionPresentation();
        WheelSelectionText.Text = overGear ? (updater is { HasUpdate: true } ? "Update" : "Settings")
            : overFullscreen ? FullscreenActionLabel
            : overLyrics ? LyricsActionLabel
            : hoveredService is { } service ? ServiceDisplayName(service) : string.Empty;
        FitLabelFontSize(WheelSelectionText,
            (overFullscreen && isFullScreen) || (overLyrics && IsLyricsWindowOpen) ? 20 : 26, WheelSelectionText.MaxWidth);
        UpdateCenterRing();
    }

    private void SetSettingsHovered(bool selected)
    {
        isSettingsHovered = selected;
        SettingsGear.Background = new SolidColorBrush(selected
            ? System.Windows.Media.Color.FromRgb(0x16, 0x35, 0x3A)
            : System.Windows.Media.Color.FromArgb(0xEB, 0x0E, 0x16, 0x26));
        SettingsGear.BorderBrush = new SolidColorBrush(selected
            ? System.Windows.Media.Color.FromRgb(0x5C, 0xF0, 0xE0)
            : System.Windows.Media.Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        WheelRoot.Cursor = selected || isFullscreenHovered || isLyricsHovered
            ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
    }

    private void SetFullscreenHovered(bool selected)
    {
        isFullscreenHovered = selected;
        FullscreenControl.Background = new SolidColorBrush(selected
            ? System.Windows.Media.Color.FromRgb(0x16, 0x35, 0x3A)
            : System.Windows.Media.Color.FromArgb(0xEB, 0x0E, 0x16, 0x26));
        FullscreenControl.BorderBrush = new SolidColorBrush(selected
            ? System.Windows.Media.Color.FromRgb(0x5C, 0xF0, 0xE0)
            : System.Windows.Media.Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        WheelRoot.Cursor = selected || isSettingsHovered || isLyricsHovered
            ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
    }

    private void OpenSettings()
    {
        if (!isInitializationComplete || requiresViewRestart || isClosed)
        {
            return;
        }

        // Set this first so closing the popup cannot refocus an underlying native WebView.
        isSettingsOpen = true;
        CloseSwitcher();
        SettingsStatus.Text = preferencesNotice;
        StartupSetting.IsEnabled = true;
        try
        {
            startupWasEnabled = ReadStartupState(out var isTurnedOffByWindows);
            if (isTurnedOffByWindows) SettingsStatus.Text = StartupTurnedOffText;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            startupWasEnabled = false;
            StartupSetting.IsEnabled = false;
            SettingsStatus.Text = "Windows startup settings are unavailable. You can still change the other options.";
        }
        SyncSettingsControls();
        BuildStartOrderEditor();
        BuildWheelLayoutEditor();
        UpdateSettingsHomeTarget();
        SettingsVersionText.Text = $"One App {AppVersionText}";
        PlaceUpdateCard();
        if (updater is { HasUpdate: true }) SettingsScroll.ScrollToTop();
        foreach (var (service, view) in views)
        {
            view.Visibility = Visibility.Hidden;
            HideServiceMedia(service, view);
            if (requiresViewRestart)
            {
                isSettingsOpen = false;
                UpdateActiveServicePresentation();
                return;
            }
        }
        HidePopupMedia();
        UpdatePopupPresentation(show: false);
        ServiceFailureOverlay.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Visible;
        SettingsPanel.Focus();
    }

    private void UpdateSettingsHomeTarget() =>
        SettingsHomeTarget.Text = activeService is { } service ? $"  \u00b7  {ServiceDisplayName(service)}" : string.Empty;

    private static bool ReadStartupState(out bool isTurnedOffByWindows)
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupKey);
        using var approvals = Registry.CurrentUser.OpenSubKey(StartupApprovalKey);
        return IsStartupEnabled(key?.GetValue(StartupValueName) as string, approvals?.GetValue(StartupValueName) as byte[],
            Environment.ProcessPath, out isTurnedOffByWindows);
    }

    /// <summary>
    /// On only when Windows really starts this copy. Task Manager keeps its own off switch in
    /// StartupApproved: an odd first byte means off.
    /// </summary>
    internal static bool IsStartupEnabled(string? command, byte[]? approval, string? processPath, out bool isTurnedOffByWindows)
    {
        var startsThisCopy = !string.IsNullOrWhiteSpace(command)
            && string.Equals(command.Trim().Trim('"'), processPath, StringComparison.OrdinalIgnoreCase);
        isTurnedOffByWindows = startsThisCopy && approval is { Length: > 0 } && (approval[0] & 1) == 1;
        return startsThisCopy && !isTurnedOffByWindows;
    }

    private static string AppVersionText =>
        typeof(MainWindow).Assembly.GetName().Version is { } version
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : string.Empty;

    private void SettingsPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SettingsContent is null) return;
        var sideMargin = Math.Max(24, e.NewSize.Width * 0.08);
        SettingsContent.Width = Math.Min(920, Math.Max(470, e.NewSize.Width * 0.55));
        SettingsContent.Width = Math.Min(SettingsContent.Width, Math.Max(0, e.NewSize.Width - sideMargin - 48));
        SettingsContent.Margin = new Thickness(24, 24, sideMargin, 34);
        // Two service columns when there is room.
        SettingsServicesGrid.Columns = SettingsContent.Width >= 620 ? 2 : 1;
        UpdateStartOrderColumns();
    }

    private void UpdateServicesCount()
    {
        var total = Enum.GetValues<ServiceId>().Length;
        SettingsServicesCount.Text = $"{preferences.EnabledServices.Length} of {total} on";
    }

    private async void SettingsBack_Click(object sender, RoutedEventArgs e) => await CloseSettingsAsync();

    private void SyncSettingsControls()
    {
        isLoadingSettings = true;
        try
        {
            YouTubeSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.YouTube);
            SpotifySetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.Spotify);
            XSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.X);
            RedditSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.Reddit);
            WhatsAppSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.WhatsApp);
            GitHubSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.GitHub);
            InstagramSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.Instagram);
            HackerTubeSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.HackerTube);
            LinkedInSetting.IsChecked = preferences.EnabledServices.Contains(ServiceId.LinkedIn);
            CloseToTraySetting.IsChecked = preferences.CloseToTray;
            KeepMusicPlayingSetting.IsChecked = preferences.KeepSpotifyPlaying;
            StartupSetting.IsChecked = startupWasEnabled;
        }
        finally { isLoadingSettings = false; }
        UpdateServicesCount();
    }

    private async Task CloseSettingsAsync()
    {
        if (isSavingSettings)
        {
            returnHomeWhenSaved = true;
            return;
        }
        isSettingsOpen = false;
        SettingsPanel.Visibility = Visibility.Collapsed;
        UpdateActiveServicePresentation();
        if (activeService is { } service && views.TryGetValue(service, out var view))
            await RestoreServicePlaybackAsync(service, view, preserveMusic: true);
    }

    private async void SettingsOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!isSettingsOpen || isLoadingSettings) return;
        if (isSavingSettings)
        {
            pendingSettingsSave = true;
            return;
        }
        await SaveSettingsAsync(sender as System.Windows.Controls.CheckBox);
    }

    private async Task SaveSettingsAsync(System.Windows.Controls.CheckBox? changedOption)
    {
        isSavingSettings = true;
        try
        {
            do
            {
                pendingSettingsSave = false;
                if (!await SaveCurrentSettingsAsync(changedOption))
                {
                    returnHomeWhenSaved = false;
                    return;
                }
                changedOption = null;
            } while (pendingSettingsSave);
        }
        finally { isSavingSettings = false; }
        if (returnHomeWhenSaved)
        {
            returnHomeWhenSaved = false;
            await CloseSettingsAsync();
        }
    }

    private Task<bool> SaveCurrentSettingsAsync(System.Windows.Controls.CheckBox? changedOption) =>
        Task.FromResult(SaveCurrentSettings(changedOption));

    private bool SaveCurrentSettings(System.Windows.Controls.CheckBox? changedOption)
    {
        var enabled = new List<ServiceId>();
        if (YouTubeSetting.IsChecked == true) enabled.Add(ServiceId.YouTube);
        if (SpotifySetting.IsChecked == true) enabled.Add(ServiceId.Spotify);
        if (XSetting.IsChecked == true) enabled.Add(ServiceId.X);
        if (RedditSetting.IsChecked == true) enabled.Add(ServiceId.Reddit);
        if (WhatsAppSetting.IsChecked == true) enabled.Add(ServiceId.WhatsApp);
        if (GitHubSetting.IsChecked == true) enabled.Add(ServiceId.GitHub);
        if (InstagramSetting.IsChecked == true) enabled.Add(ServiceId.Instagram);
        if (HackerTubeSetting.IsChecked == true) enabled.Add(ServiceId.HackerTube);
        if (LinkedInSetting.IsChecked == true) enabled.Add(ServiceId.LinkedIn);
        if (enabled.Count == 0)
        {
            SettingsStatus.Text = "Keep at least one service on.";
            if (changedOption is null) SyncSettingsControls();
            else
            {
                isLoadingSettings = true;
                try { changedOption.IsChecked = true; }
                finally { isLoadingSettings = false; }
            }
            return false;
        }
        var candidate = new AppPreferences
        {
            SchemaVersion = AppPreferences.CurrentSchemaVersion,
            EnabledServices = enabled.ToArray(),
            CloseToTray = CloseToTraySetting.IsChecked == true,
            KeepSpotifyPlaying = KeepMusicPlayingSetting.IsChecked == true,
            Window = CurrentWindowPlacement(),
            HasSeenQuickGuide = preferences.HasSeenQuickGuide,
            WheelOrder = preferences.WheelOrder,
            StartOrder = preferences.StartOrder,
        };
        var changeStartup = StartupSetting.IsEnabled && (StartupSetting.IsChecked == true) != startupWasEnabled;
        RegistryKey? startupKey = null;
        object? previousStartupValue = null;
        var previousKind = RegistryValueKind.String;
        var startupChanged = false;
        try
        {
            if (changeStartup)
            {
                startupKey = Registry.CurrentUser.CreateSubKey(StartupKey, writable: true)
                    ?? throw new IOException("Startup key unavailable.");
                previousStartupValue = startupKey.GetValue(StartupValueName);
                if (previousStartupValue is not null) previousKind = startupKey.GetValueKind(StartupValueName);
                if (StartupSetting.IsChecked == true)
                {
                    var executable = Environment.ProcessPath;
                    if (string.IsNullOrWhiteSpace(executable)
                        || !string.Equals(Path.GetFileName(executable), "One App.exe", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Use the installed app to enable startup.");
                    startupKey.SetValue(StartupValueName, $"\"{executable}\"", RegistryValueKind.String);
                }
                else startupKey.DeleteValue(StartupValueName, throwOnMissingValue: false);
                startupChanged = true;
            }
            SavePreferences(candidate);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            SettingsStatus.Text = "Changes could not be saved. Check local app-data and Windows startup permissions, then try again.";
            if (startupChanged && startupKey is not null)
            {
                try
                {
                    if (previousStartupValue is null) startupKey.DeleteValue(StartupValueName, false);
                    else startupKey.SetValue(StartupValueName, previousStartupValue, previousKind);
                }
                catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException or SecurityException)
                {
                    SettingsStatus.Text = "Settings were not saved, but Windows startup changed. Reopen Settings to check its current value.";
                }
            }
            SyncSettingsControls();
            return false;
        }
        finally { startupKey?.Dispose(); }

        preferences = candidate;
        if (!preferences.EnabledServices.Contains(ServiceId.Spotify)) CloseLyricsWindow();
        if (!preferences.KeepSpotifyPlaying
            || !preferences.EnabledServices.Contains(ServiceId.Spotify))
        {
            StopMusicContinuation();
            if (views.TryGetValue(ServiceId.Spotify, out var musicView)
                && TrySetViewMuted(musicView, true))
                // Muted already. Waiting here would lock Settings while Spotify's page does not answer.
                _ = PauseMediaAsync(musicView);
        }
        startupWasEnabled = StartupSetting.IsChecked == true;
        preferencesNotice = string.Empty;
        SettingsStatus.Text = string.Empty;
        if (startupChanged && startupWasEnabled) ShowIfWindowsBlocksStartup();
        hoveredService = null;
        BuildWheelGeometry();
        BuildStartOrderEditor();
        BuildWheelLayoutEditor();
        UpdateServicesCount();
        if (activeService is not { } current || !enabled.Contains(current))
            // The switch itself is immediate; waiting for its page would lock Settings while that page is frozen.
            _ = SetActiveServiceAsync(enabled[0]);
        UpdateSettingsHomeTarget();
        return true;
    }

    private void ShowIfWindowsBlocksStartup()
    {
        try
        {
            if (ReadStartupState(out var isTurnedOffByWindows) || !isTurnedOffByWindows) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return;
        }
        startupWasEnabled = false;
        isLoadingSettings = true;
        try { StartupSetting.IsChecked = false; }
        finally { isLoadingSettings = false; }
        SettingsStatus.Text = StartupTurnedOffText;
    }

    private void ClearSettingsNotice()
    {
        preferencesNotice = string.Empty;
        SettingsStatus.Text = string.Empty;
    }

    // An automatic save is the window place or the seen guide, not a choice of settings.
    private void SavePreferences(AppPreferences value, bool automatic = false)
    {
        if (isSettingsFileKept)
        {
            // Another program held the file: the saved choices are still in it, so do not replace them.
            if (automatic && value.IsFileUnavailable) return;
            AppPreferences.BackUp(preferencesPath ?? AppPreferences.SettingsPath);
            isSettingsFileKept = false;
        }
        if (preferencesPath is null) value.Save();
        else value.SaveTo(preferencesPath);
    }
}
