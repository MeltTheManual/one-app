using System.Runtime.InteropServices;
using System.IO;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace OneApp;

public enum ServiceId
{
    YouTube = 0,
    X = 1,
    Reddit = 2,
    WhatsApp = 3,
    GitHub = 4,
    Spotify = 5,
    Instagram = 6,
    HackerTube = 7,
    LinkedIn = 8,
}

public partial class MainWindow : Window
{
    private const string UserDataFolderName = "OneAppProfile";
    private const double WheelCenter = 250;
    private const double WheelInnerRadius = 75;
    private const double WheelOuterRadius = 246;
    private const double WheelOrbitRadius = 155;
    private const double WheelSweepFraction = 0.5;
    private const double WheelMinVisualSize = 320;
    private const double WheelMaxVisualSize = 440;
    private const double WheelWindowHeightRatio = 0.63;
    private const double WheelPopupPadding = 24;
    private const double WheelActionGutter = 40;
    private const double WheelGlassCropPadding = 56;
    private const double WheelSelectionHysteresisDegrees = 8;
    private const int SwitcherCloseAnimationMilliseconds = 85;

    private sealed record WheelElements(
        System.Windows.Shapes.Path Segment,
        FrameworkElement Icon,
        ScaleTransform IconScale,
        System.Windows.Shapes.Ellipse ActiveDot);

    private const string DarkScrollbarCss = @"
:root {
    --ytd-scrollbar-width: 8px !important;
    --ytd-scrollbar-color: #3a3a3d !important;
    scrollbar-color: #3a3a3d transparent !important;
    scrollbar-width: thin !important;
}
* { scrollbar-color: #3a3a3d transparent !important; scrollbar-width: thin !important; }
::-webkit-scrollbar, *::-webkit-scrollbar { width: 8px !important; height: 8px !important; }
::-webkit-scrollbar-track, *::-webkit-scrollbar-track { background: transparent !important; }
::-webkit-scrollbar-thumb, *::-webkit-scrollbar-thumb {
    background: #3a3a3d !important;
    background-clip: border-box !important;
    border: 0 !important;
    border-radius: 4px !important;
}
::-webkit-scrollbar-thumb:hover, *::-webkit-scrollbar-thumb:hover { background: #55555a !important; }";

    private static readonly string DarkScrollbarCssJson = JsonSerializer.Serialize(DarkScrollbarCss);

    private const string PauseMediaScript = """
        (() => {
            let allPaused = true;
            const found = new Set();
            const collect = (root) => {
                root.querySelectorAll('video, audio').forEach((media) => found.add(media));
                // Some sites, such as Reddit, keep their player inside a web component.
                root.querySelectorAll('*').forEach((element) => {
                    if (element.shadowRoot) collect(element.shadowRoot);
                });
            };
            collect(document);
            // Spotify's player is not part of the page's document; the lyrics script knows it.
            const hook = window.__oneAppLyricsHook;
            if (hook) hook.playing().forEach((media) => found.add(media));
            found.forEach((media) => {
                try {
                    if (!media.paused) {
                        media.pause();
                    }
                    if (!media.paused) {
                        allPaused = false;
                    }
                } catch {
                    allPaused = false;
                }
            });
            return allPaused;
        })();
        """;

    // Child frames of each view, so hidden media inside embedded players can be paused too.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, HashSet<CoreWebView2Frame>> MediaFrames = new();
    private static readonly TimeSpan FramePauseTimeout = TimeSpan.FromSeconds(2);

    private static readonly IReadOnlyDictionary<ServiceId, string> HomeUrls =
        new Dictionary<ServiceId, string>
        {
            [ServiceId.YouTube] = "https://www.youtube.com/",
            [ServiceId.Spotify] = "https://open.spotify.com/",
            [ServiceId.X] = "https://x.com/home",
            [ServiceId.Reddit] = "https://www.reddit.com/",
            [ServiceId.WhatsApp] = "https://web.whatsapp.com/",
            [ServiceId.GitHub] = "https://github.com/",
            [ServiceId.Instagram] = "https://www.instagram.com/",
            [ServiceId.HackerTube] = "https://hackertube.org/",
            [ServiceId.LinkedIn] = "https://www.linkedin.com/",
        };

    // The pointer must move this far after the wheel opens before a release selects anything.
    private const double SwitcherPointerMoveThreshold = 3;

    // A frozen engine never answers; after this time One App offers Try again instead of waiting.
    internal static TimeSpan EngineStartLimit = TimeSpan.FromSeconds(60);

    // A hidden service gives its memory back to Windows after this delay, so a service the
    // user only passes on the wheel, or returns to at once, is not trimmed.
    internal static readonly TimeSpan MemoryTrimDelay = TimeSpan.FromSeconds(5);
    // Low trims only when it is set. A hidden page that touches its memory again (for example
    // in a garbage collection) keeps it, so trimmed services are trimmed again at this interval.
    // Not readonly only so that the checks can shorten it.
    internal static TimeSpan MemoryRetrimInterval = TimeSpan.FromMinutes(2);

    private readonly Dictionary<ServiceId, WebView2> views = new();
    private readonly Dictionary<ServiceId, Task<WebView2?>> pendingViews = new();
    private readonly Dictionary<ServiceId, string> serviceFailures = new();
    // Services whose first page has started to show; until then the loading screen covers them.
    private readonly HashSet<ServiceId> revealedServices = new();
    private readonly SolidColorBrush idleSegmentBrush =
        new(System.Windows.Media.Color.FromArgb(0x52, 0x1B, 0x20, 0x2B));
    private System.Windows.Forms.NotifyIcon? trayIcon;
    private System.Windows.Threading.DispatcherTimer? memoryTrimTimer;
    private System.Windows.Threading.DispatcherTimer? memoryRetrimTimer;
    // When (Environment.TickCount64) each hidden service was first seen hidden; each gets its own full delay.
    private readonly Dictionary<ServiceId, long> hiddenSince = new();
    private System.Drawing.Icon? trayAppIcon;
    private ServiceId? activeService;
    private CoreWebView2Environment? webEnvironment;
    private int viewGeneration;
    private System.Windows.Point switcherPointerStart;
    private bool hasSwitcherPointerMoved;
    private ServiceId? hoveredService;
    private bool isFullScreen;
    private WindowState windowStateBeforeFullScreen;
    private Rect boundsBeforeFullScreen;
    private WindowStyle windowStyleBeforeFullScreen;
    private ResizeMode resizeModeBeforeFullScreen;
    private bool hasInitializationStarted;
    private bool isInitializationComplete;
    private bool isHiddenToTray;
    private bool isQuitRequested;
    private bool isSwitcherShortcutHeld;
    private bool isClosed;
    private bool isStartupFailure;
    private bool requiresViewRestart;
    private int glassCaptureVersion;
    private int switcherAnimationVersion;
    private bool musicCanContinue;
    private const int PlaybackRestoreRetries = 3;
    private static readonly TimeSpan PlaybackRestoreRetryDelay = TimeSpan.FromSeconds(2);
    private int playbackRestoreVersion;
    // Services whose failure screen shows only because their page does not answer now.
    private readonly HashSet<ServiceId> unresponsiveServices = new();
    // The last try for each service whose page fails: its address, and if that try failed too.
    private readonly Dictionary<ServiceId, (string Address, bool Failed)> failedReloads = new();
    // When (Environment.TickCount64) a try started that has not ended yet.
    private readonly Dictionary<ServiceId, long> runningReloads = new();
    private const int RunningReloadLimitMilliseconds = 10_000;
    // WebView2 raises key events without IsRepeat, so a held key is known by the time of its last event.
    private const int KeyRepeatLimitMilliseconds = 1200;
    private readonly Dictionary<Key, long> heldKeys = new();
    // A click on the wheel used the shortcut; it opens again only after the keys are released.
    private bool isSwitcherShortcutUsed;
    private int musicStopVersion;

    private readonly string? preferencesPath;

    /// <summary>A real close begins; closing to the tray does not raise this.</summary>
    internal event Action? QuitStarted;

    public MainWindow() : this(null) { }

    internal MainWindow(string? settingsPath)
    {
        preferencesPath = settingsPath;
        InitializeComponent();
        RestoreWindowPreferences();
        UpdateFullscreenActionPresentation();
        lastVisibleWindowState = WindowState;
        StateChanged += (_, _) =>
        {
            if (!isFullScreen && WindowState != WindowState.Minimized)
                lastVisibleWindowState = WindowState;
        };
        BuildWheelGeometry();
        InitializeTrayIcon();
        Loaded += (_, _) =>
        {
            OpenStartChooser();
            StartEngineWarmup();
            ApplyDarkTitleBar();
        };
        Activated += (_, _) => FocusActiveView();
        Deactivated += (_, _) =>
        {
            CloseSwitcher();
            heldKeys.Clear();
            isSwitcherShortcutUsed = false;
        };
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        PreviewKeyUp += MainWindow_PreviewKeyUp;
        PreviewMouseUp += MainWindow_PreviewMouseUp;
        SwitcherPopup.Closed += (_, _) => FocusActiveView();
        Closing += MainWindow_Closing;
        Closed += (_, _) =>
        {
            isClosed = true;
            isInitializationComplete = false;
            CloseLyricsWindow();
            CloseSwitcher();
            DisposeTrayIcon();
            DisposeViews();
        };
    }

    private void InitializeTrayIcon()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            try
            {
                trayAppIcon = System.Drawing.Icon.ExtractAssociatedIcon(processPath);
            }
            catch (Exception)
            {
                // The standard Windows icon remains available if extraction fails.
            }
        }

        var openItem = new System.Windows.Forms.ToolStripMenuItem("Open One App");
        openItem.Click += (_, _) => RestoreFromTray();

        var quitItem = new System.Windows.Forms.ToolStripMenuItem("Quit");
        quitItem.Click += (_, _) => QuitApplication();

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(openItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(quitItem);

        trayIcon = new System.Windows.Forms.NotifyIcon
        {
            ContextMenuStrip = menu,
            Icon = trayAppIcon ?? System.Drawing.SystemIcons.Application,
            Text = "One App",
            Visible = true,
        };
        trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                RestoreFromTray();
            }
        };
    }

    private void DisposeTrayIcon()
    {
        if (trayIcon is null)
        {
            return;
        }

        trayIcon.Visible = false;
        trayIcon.ContextMenuStrip?.Dispose();
        trayIcon.Dispose();
        trayIcon = null;
        trayAppIcon?.Dispose();
        trayAppIcon = null;
    }

    private void ApplyDarkTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        // DWMWA_USE_IMMERSIVE_DARK_MODE (20); attribute 19 works on some older Windows 10 builds.
        foreach (var attribute in new[] { 20, 19 })
        {
            var value = 1;
            var result = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
            if (result == 0)
            {
                return;
            }
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out CursorPoint point);

    private void DisposeViews()
    {
        ClosePopupPanel(restoreService: false);
        // Also a view that is not in use yet: the warm engine's, or one that is still opening.
        foreach (var view in views.Values
            .Concat(ViewHost.Children.OfType<WebView2>())
            .Concat(PopupViewHost.Children.OfType<WebView2>()).Distinct().ToList())
        {
            DisposeView(view);
        }
        PopupViewHost.Children.Clear();

        views.Clear();
        pendingViews.Clear();
        revealedServices.Clear();
        viewGeneration++;
        webEnvironment = null;
        serviceFailures.Clear();
        unresponsiveServices.Clear();
        failedReloads.Clear();
        runningReloads.Clear();
        ViewHost.Children.Clear();
        activeService = null;
    }

    private static void DisposeView(WebView2 view)
    {
        try
        {
            view.Dispose();
        }
        catch (Exception)
        {
            // The control can throw when its engine ended a moment ago; the view is gone either way.
        }
    }

    internal void PrepareToQuit()
    {
        if (isClosed) return;
        isQuitRequested = true;
        QuitStarted?.Invoke();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        SaveWindowPlacement();
        if (isQuitRequested || !preferences.CloseToTray)
        {
            PrepareToQuit();
            return;
        }

        e.Cancel = true;
        HideToTray();
    }

    private void HideToTray()
    {
        if (isHiddenToTray)
        {
            return;
        }

        if (isFullScreen)
        {
            ExitFullScreen();
        }

        SaveWindowPlacement();
        CloseSwitcher();
        isHiddenToTray = true;
        StopMusicContinuation();
        HideLyricsWithTray();

        foreach (var view in views.Values)
        {
            if (!isInitializationComplete || requiresViewRestart)
            {
                break;
            }

            if (TrySetViewMuted(view, true))
            {
                _ = PauseMediaAsync(view);
            }
        }

        HidePopupMedia();
        ShowInTaskbar = false;
        Hide();
        UpdateMemoryLevels();
    }

    internal void ActivateExistingWindow()
    {
        if (isClosed) return;
        if (isHiddenToTray)
        {
            RestoreFromTray();
            return;
        }

        if (WindowState == WindowState.Minimized)
            WindowState = isFullScreen ? WindowState.Maximized : lastVisibleWindowState;
        Activate();
        FocusActiveView();
    }

    private async void RestoreFromTray()
    {
        if (isClosed)
        {
            return;
        }

        var wasHidden = isHiddenToTray;
        if (wasHidden)
        {
            isHiddenToTray = false;
            UpdateMemoryLevels();
            ShowInTaskbar = true;
            Show();
            ShowLyricsAfterTray();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = isFullScreen ? WindowState.Maximized : lastVisibleWindowState;
        }

        Activate();
        if (!wasHidden)
        {
            // Nothing was paused, so a click on the tray icon must not stop what plays now.
            FocusActiveView();
            return;
        }

        if (!isInitializationComplete || activeService is not { } service
            || !views.TryGetValue(service, out var activeView))
        {
            return;
        }

        UpdateActiveServicePresentation();
        await RestoreServicePlaybackAsync(service, activeView, preserveMusic: false);
    }

    private void QuitApplication()
    {
        if (isClosed)
        {
            return;
        }

        PrepareToQuit();
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private static string ProfileRoot
    {
        get
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dir = Path.Combine(baseDir, "OneApp", UserDataFolderName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private async Task InitializeViewsAsync()
    {
        if (hasInitializationStarted || isClosed)
        {
            return;
        }

        hasInitializationStarted = true;
        isStartupFailure = false;
        requiresViewRestart = false;
        RetryServiceButton.IsEnabled = false;

        try
        {
            var warmup = engineWarmup;
            engineWarmup = null;
            var warmEngine = warmup is null ? null : await warmup.WaitAsync(EngineStartLimit);
            if (warmEngine is { View: { } warm } && !IsEngineAlive(warm))
            {
                // The engine stopped while the start screen waited; start a new one.
                ViewHost.Children.Remove(warm);
                DisposeView(warm);
                warmEngine = null;
            }
            var environment = warmEngine?.Environment ?? await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: ProfileRoot).WaitAsync(EngineStartLimit);

            if (isClosed)
            {
                return;
            }

            webEnvironment = environment;
            var initialService = startService is { } chosen && preferences.EnabledServices.Contains(chosen)
                ? chosen
                : preferences.EnabledServices[0];
            activeService = initialService;
            var initialView = await CreateServiceViewAsync(initialService, environment, warmEngine?.View);
            if (isClosed)
            {
                return;
            }

            if (initialView is null || requiresViewRestart)
            {
                throw new InvalidOperationException("The web engine stopped during initialization.");
            }

            isInitializationComplete = true;
            UpdateActiveServicePresentation();
            await RestoreActiveViewAfterNavigationAsync(initialService, initialView);
            if (!preferences.HasSeenQuickGuide)
                OpenQuickGuide(returnToSettings: false);
        }
        catch (Exception)
        {
            if (isClosed)
            {
                return;
            }

            isInitializationComplete = false;
            DisposeViews();
            hasInitializationStarted = false;
            ShowStartupFailure();
        }
    }

    private static bool IsEngineAlive(WebView2 view)
    {
        try
        {
            return view.CoreWebView2 is { BrowserProcessId: > 0 };
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Each service loads the first time it is opened, then stays alive for the session.
    private async Task<WebView2?> CreateServiceViewAsync(
        ServiceId service, CoreWebView2Environment environment, WebView2? warmView = null)
    {
        var generation = viewGeneration;
        var view = warmView;
        if (view is null)
        {
            view = new WebView2 { Visibility = Visibility.Hidden };
            ViewHost.Children.Add(view);
            try
            {
                await view.EnsureCoreWebView2Async(environment).WaitAsync(EngineStartLimit);
                EngineWatch.Track(view.CoreWebView2.BrowserProcessId);
            }
            catch (Exception)
            {
                ViewHost.Children.Remove(view);
                DisposeView(view);
                throw;
            }
        }

        if (isClosed || requiresViewRestart || generation != viewGeneration)
        {
            ViewHost.Children.Remove(view);
            DisposeView(view);
            return null;
        }

        ConfigureView(service, view);
        views[service] = view;
        // The user may already have moved on; a view that finishes loading hidden is trimmed too.
        UpdateMemoryLevels();
        if (service == ServiceId.Spotify)
        {
            // The lyrics window reads the song through this; it must be in place before the page loads.
            await AddNowPlayingHookAsync(view);
            if (isClosed || requiresViewRestart || generation != viewGeneration) return null;
        }
        view.Source = new Uri(HomeUrls[service]);
        return view;
    }

    private Task<WebView2?> EnsureServiceViewAsync(ServiceId service)
    {
        if (views.TryGetValue(service, out var existing))
        {
            return Task.FromResult<WebView2?>(existing);
        }

        if (pendingViews.TryGetValue(service, out var pending))
        {
            return pending;
        }

        if (webEnvironment is not { } environment)
        {
            return Task.FromResult<WebView2?>(null);
        }

        var created = CreateLaterServiceViewAsync(service, environment);
        if (!created.IsCompleted)
        {
            pendingViews[service] = created;
        }

        return created;
    }

    private async Task<WebView2?> CreateLaterServiceViewAsync(ServiceId service, CoreWebView2Environment environment)
    {
        var generation = viewGeneration;
        try
        {
            return await CreateServiceViewAsync(service, environment);
        }
        catch (Exception)
        {
            if (!isClosed && !requiresViewRestart && generation == viewGeneration)
            {
                serviceFailures[service] =
                    "This service could not open. Try again; your other services stay open.";
            }

            return null;
        }
        finally
        {
            if (generation == viewGeneration)
            {
                pendingViews.Remove(service);
            }
        }
    }

    private void ConfigureView(ServiceId service, WebView2 view)
    {
        view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
        view.CoreWebView2.Settings.AreHostObjectsAllowed = false;
        view.CoreWebView2.Settings.IsWebMessageEnabled = false;
        view.CoreWebView2.Settings.IsZoomControlEnabled = true;
        view.CoreWebView2.Settings.IsStatusBarEnabled = false;
        view.CoreWebView2.Settings.IsBuiltInErrorPageEnabled = true;
        view.CoreWebView2.IsMuted = true;
        // A service page must never close One App; the request is ignored.
        DetachParentWindowClose(view);
        var frames = MediaFrames.GetOrCreateValue(view.CoreWebView2);
        view.CoreWebView2.FrameCreated += (_, args) => TrackMediaFrame(frames, args.Frame);
        view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x20, 0x21, 0x24);

        view.CoreWebView2.DOMContentLoaded += async (_, _) =>
        {
            RevealService(service, view);
            try
            {
                await RunPageScriptAsync(view.CoreWebView2,
                    $"(function(){{var s=document.createElement('style');s.textContent={DarkScrollbarCssJson};document.head.appendChild(s);}})();");
            }
            catch (Exception)
            {
                // Style injection is cosmetic; ignore failures mid-navigation.
            }
        };

        view.CoreWebView2.NavigationCompleted += async (_, args) =>
        {
            if (!IsCurrentView(service, view) || requiresViewRestart)
            {
                return;
            }

            RevealService(service, view);
            runningReloads.Remove(service);

            if (args.IsSuccess || IsPageHandledNavigationOutcome(args))
            {
                serviceFailures.Remove(service);
                unresponsiveServices.Remove(service);
                failedReloads.Remove(service);
            }
            else if (ShouldShowNavigationFailure(args))
            {
                unresponsiveServices.Remove(service);
                if (failedReloads.TryGetValue(service, out var reload) && reload.Address == view.CoreWebView2.Source)
                    failedReloads[service] = reload with { Failed = true };
                serviceFailures[service] =
                    "Check your connection, then try again. Your other services stay open.";
                StopFailedMusic(service, view);
            }

            if (activeService != service && !CanContinueMusic(service))
            {
                return;
            }

            UpdateActiveServicePresentation();
            if (args.IsSuccess || IsPageHandledNavigationOutcome(args))
            {
                await RestoreActiveViewAfterNavigationAsync(service, view);
            }
        };

        view.CoreWebView2.NewWindowRequested += (_, args) => ServiceView_NewWindowRequested(service, args);

        view.CoreWebView2.ProcessFailed += (_, args) =>
        {
            if (!IsCurrentView(service, view) || requiresViewRestart)
            {
                return;
            }

            switch (args.ProcessFailedKind)
            {
                case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                    HandleBrowserProcessExited();
                    return;
                case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                    // The event repeats while the page stays frozen; one check for its return is enough.
                    if (serviceFailures.ContainsKey(service)) return;
                    serviceFailures[service] =
                        "This service does not answer. It comes back by itself if it recovers, or you can load it again.";
                    unresponsiveServices.Add(service);
                    StopFailedMusic(service, view);
                    _ = ShowServiceWhenItAnswersAsync(service, view);
                    break;
                case CoreWebView2ProcessFailedKind.RenderProcessExited:
                    unresponsiveServices.Remove(service);
                    // A crash during a load ends that try without a NavigationCompleted event.
                    runningReloads.Remove(service);
                    serviceFailures[service] =
                        "This service stopped responding. Try loading it again; your other services stay open.";
                    StopFailedMusic(service, view);
                    break;
                default:
                    return;
            }

            if (activeService == service)
            {
                UpdateActiveServicePresentation();
            }
        };
    }

    // A busy page or PC can freeze a page for some seconds. A script runs as soon as the page
    // answers again, so the failure screen does not stay over a page that works.
    private async Task ShowServiceWhenItAnswersAsync(ServiceId service, WebView2 view)
    {
        try
        {
            await RunPageScriptAsync(view.CoreWebView2, "1");
        }
        catch (Exception)
        {
            return;
        }

        if (!IsCurrentView(service, view) || requiresViewRestart || !unresponsiveServices.Remove(service)) return;
        serviceFailures.Remove(service);
        if (activeService != service) return;
        UpdateActiveServicePresentation();
        await RestoreServicePlaybackAsync(service, view, preserveMusic: false);
    }

    private static bool ShouldShowNavigationFailure(
        CoreWebView2NavigationCompletedEventArgs args) =>
        !args.IsSuccess
        && !IsPageHandledNavigationOutcome(args)
        && args.WebErrorStatus is not CoreWebView2WebErrorStatus.OperationCanceled;

    private static bool IsPageHandledNavigationOutcome(
        CoreWebView2NavigationCompletedEventArgs args) =>
        args.HttpStatusCode != 0
        || args.WebErrorStatus is
            CoreWebView2WebErrorStatus.ConnectionAborted
            or CoreWebView2WebErrorStatus.ValidAuthenticationCredentialsRequired
            or CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired;

    private bool IsCurrentView(ServiceId service, WebView2 view) =>
        !isClosed
        && views.TryGetValue(service, out var currentView)
        && ReferenceEquals(currentView, view);

    private void HandleBrowserProcessExited()
    {
        if (isClosed)
        {
            return;
        }

        isInitializationComplete = false;
        requiresViewRestart = true;
        StopMusicContinuation();
        ClosePopupPanel(restoreService: false);
        var affected = activeService is { } active ? views.Keys.Append(active) : views.Keys;
        foreach (var service in affected.Distinct().ToList())
        {
            serviceFailures[service] =
                "One App's web engine stopped. Try again to reopen your services. Your signed-in sessions stay on this PC.";
        }

        CloseSwitcher();
        UpdateActiveServicePresentation();
    }

    private bool TrySetViewMuted(WebView2 view, bool muted)
    {
        if (!isInitializationComplete || requiresViewRestart || isClosed)
        {
            return false;
        }

        try
        {
            var core = view.CoreWebView2;
            if (core is null)
            {
                return false;
            }

            core.IsMuted = muted;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // A browser can close before its ProcessFailed callback reaches the dispatcher.
            HandleBrowserProcessExited();
            return false;
        }
    }

    private void RevealService(ServiceId service, WebView2 view)
    {
        if (!IsCurrentView(service, view) || !revealedServices.Add(service))
        {
            return;
        }

        if (activeService == service)
        {
            UpdateActiveServicePresentation();
        }
    }

    private void ShowStartupFailure()
    {
        isStartupFailure = true;
        HideServiceLoading();
        CloseSwitcher();
        FailureTitle.Text = "One App could not start";
        FailureMessage.Text =
            "Check that Microsoft Edge WebView2 Runtime is installed and the local app-data folder is writable, then try again.";
        RetryServiceButton.Content = "Try again";
        RetryServiceButton.IsEnabled = true;
        ServiceFailureOverlay.Visibility = Visibility.Visible;
    }

    private void UpdateActiveServicePresentation()
    {
        UpdateMemoryLevels();
        if (isSettingsOpen)
        {
            foreach (var view in views.Values)
            {
                view.Visibility = Visibility.Hidden;
            }
            UpdatePopupPresentation(show: false);
            ServiceFailureOverlay.Visibility = Visibility.Collapsed;
            HideServiceLoading();
            return;
        }

        if (isStartupFailure || activeService is not { } service)
        {
            return;
        }

        var hasFailure = serviceFailures.TryGetValue(service, out var message);
        var isReady = !hasFailure && views.ContainsKey(service) && revealedServices.Contains(service);
        var showPopup = IsPopupShownFor(service);
        // The failure screen covers the panel too.
        if (hasFailure && popupService == service && !isPopupMediaHidden) HidePopupMedia();
        foreach (var (id, view) in views)
        {
            // The popup panel replaces its service on screen; native views cannot overlap.
            view.Visibility = id == service && isReady && !showPopup
                ? Visibility.Visible
                : Visibility.Hidden;
        }
        UpdatePopupPresentation(showPopup);

        if (hasFailure || isReady)
        {
            HideServiceLoading();
        }
        else
        {
            ShowServiceLoading(service);
        }

        if (!hasFailure)
        {
            ServiceFailureOverlay.Visibility = Visibility.Collapsed;
            RetryServiceButton.IsEnabled = true;
            return;
        }

        FailureTitle.Text = $"{ServiceDisplayName(service)} could not load";
        FailureMessage.Text = message;
        RetryServiceButton.Content = "Try again";
        RetryServiceButton.IsEnabled = true;
        ServiceFailureOverlay.Visibility = Visibility.Visible;
    }

    private async void RetryServiceButton_Click(object sender, RoutedEventArgs e)
    {
        RetryServiceButton.IsEnabled = false;
        if (isStartupFailure)
        {
            FailureTitle.Text = "Starting One App";
            FailureMessage.Text = "Opening your services…";
            await InitializeViewsAsync();
            return;
        }

        if (requiresViewRestart)
        {
            FailureTitle.Text = "Restarting services";
            FailureMessage.Text = "Reopening your services…";
            isInitializationComplete = false;
            startService = activeService ?? startService;
            DisposeViews();
            hasInitializationStarted = false;
            await InitializeViewsAsync();
            return;
        }

        // A frozen page cannot reload either, so its view is replaced.
        if (activeService is { } frozen && unresponsiveServices.Contains(frozen)) RemoveServiceView(frozen);

        if (activeService is { } unopened && !views.ContainsKey(unopened) && webEnvironment is not null)
        {
            serviceFailures.Remove(unopened);
            UpdateActiveServicePresentation();
            var created = await EnsureServiceViewAsync(unopened);
            UpdateActiveServicePresentation();
            if (created is not null && activeService == unopened)
            {
                await RestoreServicePlaybackAsync(unopened, created, preserveMusic: true);
            }
            return;
        }

        if (activeService is not { } service || !views.TryGetValue(service, out var view))
        {
            RetryServiceButton.IsEnabled = true;
            return;
        }

        FailureTitle.Text = $"Loading {ServiceDisplayName(service)}";
        FailureMessage.Text = "Trying again…";
        try
        {
            ReloadAfterFailure(service, view.CoreWebView2);
        }
        catch (Exception)
        {
            serviceFailures[service] =
                "One App could not restart this service. Quit One App from the tray, reopen it, and try again.";
            UpdateActiveServicePresentation();
        }
    }

    private void RemoveServiceView(ServiceId service)
    {
        if (popupService == service) ClosePopupPanel(restoreService: false);
        unresponsiveServices.Remove(service);
        failedReloads.Remove(service);
        runningReloads.Remove(service);
        revealedServices.Remove(service);
        if (!views.Remove(service, out var view)) return;
        ViewHost.Children.Remove(view);
        DisposeView(view);
    }

    // A dead link, or a blocked sign-in or forwarding site, must not lock its service: reloading
    // that address would only fail again.
    // An address of the service itself gets one more try, because the connection may be back.
    private void ReloadAfterFailure(ServiceId service, CoreWebView2 core)
    {
        // A second F5 during a try must not count as another failure, or go back twice.
        var now = Environment.TickCount64;
        if (runningReloads.TryGetValue(service, out var started) && now - started < RunningReloadLimitMilliseconds) return;
        runningReloads[service] = now;
        var address = core.Source;
        var failedAgain = failedReloads.TryGetValue(service, out var last) && last == (address, true);
        failedReloads[service] = (address, false);
        if (address == HomeUrls[service] || (IsServicePage(service, address) && !failedAgain)) core.Reload();
        else if (core.CanGoBack) core.GoBack();
        else core.Navigate(HomeUrls[service]);
    }

    private async Task RestoreActiveViewAfterNavigationAsync(ServiceId service, WebView2 view)
        => await RestoreServicePlaybackAsync(service, view, preserveMusic: false);

    private bool CanContinueMusic(ServiceId service) => service == ServiceId.Spotify
        && musicCanContinue && preferences.KeepSpotifyPlaying
        && preferences.EnabledServices.Contains(service)
        && isInitializationComplete && !requiresViewRestart && !isClosed && !isQuitRequested
        && !isHiddenToTray && !serviceFailures.ContainsKey(service);

    private void StopMusicContinuation()
    {
        musicCanContinue = false;
        musicStopVersion++;
        UpdateMemoryLevels();
    }

    // The shown service, and Spotify while it may keep playing, keep their memory.
    private bool KeepsFullMemory(ServiceId service) =>
        !isHiddenToTray && (service == activeService || CanContinueMusic(service));

    // Hidden services keep running, so messages still arrive, but Windows may move their
    // memory out of RAM. A service gets full memory back at once when it is shown.
    private void UpdateMemoryLevels()
    {
        if (isClosed) return;
        var now = Environment.TickCount64;
        foreach (var service in hiddenSince.Keys.Where(id => !views.ContainsKey(id)).ToList())
            hiddenSince.Remove(service);
        foreach (var (service, view) in views)
        {
            if (KeepsFullMemory(service))
            {
                hiddenSince.Remove(service);
                SetMemoryLevel(view, CoreWebView2MemoryUsageTargetLevel.Normal);
            }
            else
            {
                hiddenSince.TryAdd(service, now);
            }
        }
        ScheduleMemoryTrim();
    }

    private void ScheduleMemoryTrim()
    {
        if (memoryTrimTimer is null)
        {
            memoryTrimTimer = new System.Windows.Threading.DispatcherTimer();
            memoryTrimTimer.Tick += (_, _) => TrimHiddenServices();
        }
        memoryTrimTimer.Stop();
        if (isClosed || hiddenSince.Count == 0) return;
        var due = TimeSpan.FromMilliseconds(hiddenSince.Values.Min() + (long)MemoryTrimDelay.TotalMilliseconds - Environment.TickCount64);
        memoryTrimTimer.Interval = due > TimeSpan.Zero ? due : TimeSpan.FromMilliseconds(1);
        memoryTrimTimer.Start();
    }

    private void TrimHiddenServices()
    {
        memoryTrimTimer?.Stop();
        if (isClosed) return;
        var now = Environment.TickCount64;
        foreach (var (service, since) in hiddenSince.ToList())
        {
            if (now - since < (long)MemoryTrimDelay.TotalMilliseconds) continue;
            hiddenSince.Remove(service);
            if (views.TryGetValue(service, out var view) && !KeepsFullMemory(service))
            {
                SetMemoryLevel(view, CoreWebView2MemoryUsageTargetLevel.Low);
                StartMemoryRetrim();
            }
        }
        ScheduleMemoryTrim();
    }

    private void StartMemoryRetrim()
    {
        if (memoryRetrimTimer is null)
        {
            memoryRetrimTimer = new System.Windows.Threading.DispatcherTimer();
            memoryRetrimTimer.Tick += (_, _) => RetrimHiddenServices();
        }
        if (memoryRetrimTimer.IsEnabled) return;
        memoryRetrimTimer.Interval = MemoryRetrimInterval;
        memoryRetrimTimer.Start();
    }

    // Setting Normal and then Low at once trims the page again; it costs nothing when the page
    // is already small, and Normal is never kept long enough to matter.
    private void RetrimHiddenServices()
    {
        var trimmed = false;
        if (!isClosed)
        {
            foreach (var (service, view) in views)
            {
                if (KeepsFullMemory(service) || hiddenSince.ContainsKey(service)) continue;
                if (!IsMemoryLevel(view, CoreWebView2MemoryUsageTargetLevel.Low)) continue;
                SetMemoryLevel(view, CoreWebView2MemoryUsageTargetLevel.Normal);
                SetMemoryLevel(view, CoreWebView2MemoryUsageTargetLevel.Low);
                trimmed = true;
            }
        }
        if (!trimmed) memoryRetrimTimer?.Stop();
    }

    private static bool IsMemoryLevel(WebView2 view, CoreWebView2MemoryUsageTargetLevel level)
    {
        try
        {
            return view.CoreWebView2?.MemoryUsageTargetLevel == level;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void SetMemoryLevel(WebView2 view, CoreWebView2MemoryUsageTargetLevel level)
    {
        if (!isInitializationComplete || requiresViewRestart) return;
        try
        {
            if (view.CoreWebView2 is { } core && core.MemoryUsageTargetLevel != level)
                core.MemoryUsageTargetLevel = level;
        }
        catch (Exception)
        {
            // A view or engine that is closing has no memory to keep or give back.
        }
    }

    private void StopFailedMusic(ServiceId service, WebView2 view)
    {
        if (service != ServiceId.Spotify) return;
        StopMusicContinuation();
        if (TrySetViewMuted(view, true)) _ = PauseMediaAsync(view);
    }

    private bool HideServiceMedia(ServiceId service, WebView2 view)
    {
        if (CanContinueMusic(service)) return true;
        if (service == ServiceId.Spotify) StopMusicContinuation();
        if (!TrySetViewMuted(view, true)) return false;
        _ = PauseMediaAsync(view);
        return true;
    }

    private async Task RestoreServicePlaybackAsync(ServiceId service, WebView2 view, bool preserveMusic, int attempt = 0)
    {
        if (!isInitializationComplete || requiresViewRestart || !IsCurrentView(service, view))
        {
            return;
        }

        if (preserveMusic && CanContinueMusic(service))
        {
            FocusActiveView();
            return;
        }

        if (attempt == 0) playbackRestoreVersion++;
        var restoreVersion = playbackRestoreVersion;
        var continuedMusic = CanContinueMusic(service);
        var stopVersion = musicStopVersion;
        if (!TrySetViewMuted(view, true))
        {
            return;
        }

        if (!await PauseMediaAsync(view))
        {
            if (service == ServiceId.Spotify) StopMusicContinuation();
            // A slow embedded player can miss the time limit once. Without another try, the
            // service on screen would stay silent until the next switch.
            if (attempt >= PlaybackRestoreRetries) return;
            await Task.Delay(PlaybackRestoreRetryDelay);
            if (restoreVersion == playbackRestoreVersion && activeService == service)
                await RestoreServicePlaybackAsync(service, view, preserveMusic: false, attempt + 1);
            return;
        }
        if (popupView is not null && popupService == service && !continuedMusic)
        {
            // The popup panel covers this service; it stays silent until the panel closes.
            // Spotify that may keep playing stays audible, as under Settings.
            FocusActiveView();
            return;
        }
        if (!isInitializationComplete || requiresViewRestart || !IsCurrentView(service, view)
            || (activeService != service && !continuedMusic)
            || serviceFailures.ContainsKey(service)
            || isHiddenToTray || isClosed || isQuitRequested
            || (isSettingsOpen && !continuedMusic)
            || (service == ServiceId.Spotify && stopVersion != musicStopVersion))
        {
            return;
        }

        if (TrySetViewMuted(view, false))
        {
            if (service == ServiceId.Spotify) musicCanContinue = true;
            FocusActiveView();
        }
    }

    private static string ServiceDisplayName(ServiceId service) => service switch
    {
        ServiceId.YouTube => "YouTube",
        ServiceId.Spotify => "Spotify",
        ServiceId.X => "X",
        ServiceId.Reddit => "Reddit",
        ServiceId.WhatsApp => "WhatsApp",
        ServiceId.GitHub => "GitHub",
        ServiceId.Instagram => "Instagram",
        ServiceId.HackerTube => "HackerTube",
        ServiceId.LinkedIn => "LinkedIn",
        _ => "Service",
    };

    private void WheelSurface_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (RegisterSwitcherPointerMove(Mouse.GetPosition(RootGrid)))
        {
            UpdateSwitcherHover();
        }
    }

    // A pointer resting where the wheel opens must not choose a service by accident.
    private bool RegisterSwitcherPointerMove(System.Windows.Point position)
    {
        if (!hasSwitcherPointerMoved && (position - switcherPointerStart).Length >= SwitcherPointerMoveThreshold)
        {
            hasSwitcherPointerMoved = true;
        }

        return hasSwitcherPointerMoved;
    }

    private async void WheelSurface_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        UpdateSwitcherHover();
        if (!isSettingsHovered && !isFullscreenHovered && !isLyricsHovered && hoveredService is null)
        {
            return;
        }

        isSwitcherShortcutUsed = isSwitcherShortcutHeld;
        if (isSettingsHovered)
        {
            e.Handled = true;
            OpenSettings();
            return;
        }
        if (isFullscreenHovered)
        {
            e.Handled = true;
            await SelectFullscreenFromSwitcherAsync();
            return;
        }
        if (isLyricsHovered)
        {
            e.Handled = true;
            await SelectLyricsFromSwitcherAsync();
            return;
        }
        if (hoveredService is not { } service)
        {
            return;
        }

        isSwitcherShortcutHeld = false;
        var closeAnimation = CloseSwitcherWithAnimationAsync();
        await SetActiveServiceAsync(service);
        await closeAnimation;
    }

    private bool IsKeyRepeat(Key key)
    {
        var now = Environment.TickCount64;
        var repeats = heldKeys.TryGetValue(key, out var last) && now - last < KeyRepeatLimitMilliseconds;
        heldKeys[key] = now;
        return repeats;
    }

    private void HandleSwitcherShortcut()
    {
        if (!IsKeyRepeat(Key.Space)) isSwitcherShortcutUsed = false;
        if (isSwitcherShortcutHeld || isSwitcherShortcutUsed) return;
        isSwitcherShortcutHeld = true;
        OpenCenteredSwitcher();
    }

    private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // One press of Esc closes one thing, also when the key is held.
        if (e.Key == Key.Escape && IsKeyRepeat(Key.Escape) && (isQuickGuideOpen || isSettingsOpen || isFullScreen))
        {
            e.Handled = true;
            return;
        }

        if (isQuickGuideOpen)
        {
            if (e.Key == Key.Escape)
            {
                _ = CloseQuickGuideAsync();
                e.Handled = true;
            }
            else if (e.Key is Key.Left or Key.Right && Keyboard.Modifiers == ModifierKeys.None)
            {
                MoveQuickGuideStep(e.Key == Key.Right ? 1 : -1);
                e.Handled = true;
            }
            else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
            }

            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && TryChooseStartServiceByKey(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control)
        {
            HandleSwitcherShortcut();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && SwitcherPopup.IsOpen)
        {
            isSwitcherShortcutHeld = false;
            CloseSwitcher();
            e.Handled = true;
            return;
        }

        if (isSettingsOpen)
        {
            if (e.Key == Key.Escape)
            {
                _ = CloseSettingsAsync();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!IsKeyRepeat(Key.F11)) ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && isFullScreen)
        {
            ExitFullScreen();
            e.Handled = true;
            return;
        }

        var reloadShortcut =
            (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control)
            || (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None);

        if (!reloadShortcut)
        {
            return;
        }

        e.Handled = true;
        if (!IsKeyRepeat(e.Key)) RefreshActiveService();
    }

    // The mouse Back side button leaves the guide or Settings, like Back to Settings and Home.
    // It acts on release: a page that shows on the press would get the release and go back too.
    private async void MainWindow_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.XButton1)
        {
            return;
        }

        if (isQuickGuideOpen)
        {
            e.Handled = true;
            await CloseQuickGuideAsync();
        }
        else if (isSettingsOpen)
        {
            e.Handled = true;
            await CloseSettingsAsync();
        }
    }

    private void RefreshActiveService()
    {
        if (!isInitializationComplete || requiresViewRestart || isClosed
            || activeService is not { } service
            || !views.TryGetValue(service, out var view))
        {
            return;
        }

        if (unresponsiveServices.Contains(service))
        {
            RetryServiceButton_Click(this, new RoutedEventArgs());
            return;
        }

        try
        {
            // Refresh what is on screen: a sign-in in the popup panel needs its hidden service page as it is.
            if (IsPopupShownFor(service) && popupView is { } popup) popup.CoreWebView2?.Reload();
            else if (view.CoreWebView2 is not { } core) return;
            else if (serviceFailures.ContainsKey(service)) ReloadAfterFailure(service, core);
            // Reloading before the first page arrives would only reload the empty page under it.
            else if (!revealedServices.Contains(service) && core.Source == "about:blank") core.Navigate(HomeUrls[service]);
            else core.Reload();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            HandleBrowserProcessExited();
        }
    }

    private async void MainWindow_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        heldKeys.Remove(e.Key);
        var switcherKeyReleased = e.Key is Key.Space or Key.LeftCtrl or Key.RightCtrl;
        if (switcherKeyReleased) isSwitcherShortcutUsed = false;
        if (!isSwitcherShortcutHeld || !switcherKeyReleased)
        {
            return;
        }

        if (hasSwitcherPointerMoved)
        {
            UpdateSwitcherHover();
        }
        if (isSettingsHovered)
        {
            e.Handled = true;
            OpenSettings();
            return;
        }
        if (isFullscreenHovered)
        {
            e.Handled = true;
            await SelectFullscreenFromSwitcherAsync();
            return;
        }
        if (isLyricsHovered)
        {
            e.Handled = true;
            await SelectLyricsFromSwitcherAsync();
            return;
        }
        isSwitcherShortcutHeld = false;
        var selectedService = hoveredService;
        var closeAnimation = CloseSwitcherWithAnimationAsync();
        e.Handled = true;

        if (selectedService is { } service)
        {
            await SetActiveServiceAsync(service);
        }

        await closeAnimation;
    }

    private void ToggleFullScreen()
    {
        if (isFullScreen)
        {
            ExitFullScreen();
            return;
        }

        windowStateBeforeFullScreen = WindowState;
        boundsBeforeFullScreen = WindowState == WindowState.Normal
            ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        windowStyleBeforeFullScreen = WindowStyle;
        resizeModeBeforeFullScreen = ResizeMode;

        CloseSwitcher();
        isFullScreen = true;
        UpdateFullscreenActionPresentation();
        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        FocusActiveView();
    }

    private async Task SelectFullscreenFromSwitcherAsync()
    {
        isSwitcherShortcutHeld = false;
        var closeAnimation = CloseSwitcherWithAnimationAsync();
        await closeAnimation;
        ToggleFullScreen();
    }

    private void ExitFullScreen()
    {
        if (!isFullScreen)
        {
            return;
        }

        WindowState = WindowState.Normal;
        WindowStyle = windowStyleBeforeFullScreen;
        ResizeMode = resizeModeBeforeFullScreen;
        Left = boundsBeforeFullScreen.Left;
        Top = boundsBeforeFullScreen.Top;
        Width = boundsBeforeFullScreen.Width;
        Height = boundsBeforeFullScreen.Height;
        WindowState = windowStateBeforeFullScreen;
        isFullScreen = false;
        UpdateFullscreenActionPresentation();
        lastVisibleWindowState = WindowState;
        FocusActiveView();
    }

    private void BuildWheelGeometry()
    {
        // Orbital wheel: tiles sit on one orbit. Sectors stay as invisible hit areas;
        // each service's segment path is the brand arc shown under its tile on hover.
        var enabled = WheelServices;
        var sweep = 360.0 / enabled.Length;
        WheelOrbitMarks.Children.Clear();
        for (var index = 0; enabled.Length > 1 && index < enabled.Length; index++)
        {
            var mark = PointOnCircle(WheelOrbitRadius, -90 + (index + 0.5) * sweep);
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 3.2,
                Height = 3.2,
                Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x47, 0xFF, 0xFF, 0xFF)),
            };
            Canvas.SetLeft(dot, mark.X - 1.6);
            Canvas.SetTop(dot, mark.Y - 1.6);
            WheelOrbitMarks.Children.Add(dot);
        }

        foreach (var service in Enum.GetValues<ServiceId>())
        {
            var elements = GetWheelElements(service);
            var segment = elements.Segment;
            var icon = elements.Icon;
            var index = Array.IndexOf(enabled, service);
            segment.Visibility = icon.Visibility = index < 0 ? Visibility.Collapsed : Visibility.Visible;
            if (index < 0) continue;
            var centerAngle = -90 + index * sweep;
            var halfArc = Math.Min(130, sweep * WheelSweepFraction);
            segment.Data = CreateOrbitArc(centerAngle - halfArc, centerAngle + halfArc);
            var point = PointOnCircle(WheelOrbitRadius, centerAngle);
            Canvas.SetLeft(icon, point.X - icon.Width / 2);
            Canvas.SetTop(icon, point.Y - icon.Height / 2);
        }
        UpdateWheelVisuals(animateIcons: false);
    }

    private WheelElements GetWheelElements(ServiceId service) => service switch
    {
        ServiceId.YouTube => new(YouTubeSegment, YouTubeIcon, YouTubeIconScale, YouTubeActiveDot),
        ServiceId.Spotify => new(SpotifySegment, SpotifyIcon, SpotifyIconScale, SpotifyActiveDot),
        ServiceId.X => new(XSegment, XIcon, XIconScale, XActiveDot),
        ServiceId.Reddit => new(RedditSegment, RedditIcon, RedditIconScale, RedditActiveDot),
        ServiceId.WhatsApp => new(WhatsAppSegment, WhatsAppIcon, WhatsAppIconScale, WhatsAppActiveDot),
        ServiceId.GitHub => new(GitHubSegment, GitHubIcon, GitHubIconScale, GitHubActiveDot),
        ServiceId.Instagram => new(InstagramSegment, InstagramIcon, InstagramIconScale, InstagramActiveDot),
        ServiceId.HackerTube => new(HackerTubeSegment, HackerTubeIcon, HackerTubeIconScale, HackerTubeActiveDot),
        ServiceId.LinkedIn => new(LinkedInSegment, LinkedInIcon, LinkedInIconScale, LinkedInActiveDot),
        _ => throw new ArgumentOutOfRangeException(nameof(service), service, "Unknown service."),
    };

    private static PathGeometry CreateRingSegment(double startDegrees, double sweepDegrees)
    {
        var outerStart = PointOnCircle(WheelOuterRadius, startDegrees);
        var outerEnd = PointOnCircle(WheelOuterRadius, startDegrees + sweepDegrees);
        var innerEnd = PointOnCircle(WheelInnerRadius, startDegrees + sweepDegrees);
        var innerStart = PointOnCircle(WheelInnerRadius, startDegrees);

        var figure = new PathFigure
        {
            StartPoint = outerStart,
            IsClosed = true,
            IsFilled = true,
        };
        figure.Segments.Add(new ArcSegment(
            outerEnd,
            new System.Windows.Size(WheelOuterRadius, WheelOuterRadius),
            0,
            sweepDegrees > 180,
            SweepDirection.Clockwise,
            true));
        figure.Segments.Add(new LineSegment(innerEnd, true));
        figure.Segments.Add(new ArcSegment(
            innerStart,
            new System.Windows.Size(WheelInnerRadius, WheelInnerRadius),
            0,
            sweepDegrees > 180,
            SweepDirection.Counterclockwise,
            true));

        return new PathGeometry(new[] { figure });
    }

    private static PathGeometry CreateOrbitArc(double startDegrees, double endDegrees)
    {
        var figure = new PathFigure { StartPoint = PointOnCircle(WheelOrbitRadius, startDegrees), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(
            PointOnCircle(WheelOrbitRadius, endDegrees),
            new System.Windows.Size(WheelOrbitRadius, WheelOrbitRadius),
            0,
            endDegrees - startDegrees > 180,
            SweepDirection.Clockwise,
            true));
        return new PathGeometry(new[] { figure });
    }

    private static System.Windows.Point PointOnCircle(double radius, double angleDegrees)
    {
        var angle = angleDegrees * Math.PI / 180;
        return new System.Windows.Point(
            WheelCenter + radius * Math.Cos(angle),
            WheelCenter + radius * Math.Sin(angle));
    }

    private void OpenCenteredSwitcher()
    {
        if (!isInitializationComplete || isClosed || isHiddenToTray || isSettingsOpen)
        {
            isSwitcherShortcutHeld = false;
            return;
        }

        switcherAnimationVersion++;
        var availableSize = Math.Min(RootGrid.ActualWidth, RootGrid.ActualHeight);
        var preferredWheelSize = Math.Clamp(
            availableSize * WheelWindowHeightRatio,
            WheelMinVisualSize,
            WheelMaxVisualSize);
        var wheelVisualSize = Math.Min(
            preferredWheelSize,
            Math.Max(1, availableSize - WheelPopupPadding * 2));
        SizeSwitcher(wheelVisualSize);

        WheelGlassSnapshot.BeginAnimation(OpacityProperty, null);
        WheelGlassSnapshot.Source = null;
        WheelGlassSnapshot.Opacity = 0;
        hoveredService = null;
        SetSettingsHovered(false);
        SetFullscreenHovered(false);
        SetLyricsHovered(false);
        UpdateLyricsActionPresentation();
        UpdateWheelVisuals(animateIcons: false);
        // WPF does not know the pointer's place while it is over a web page, so Windows is asked.
        // The capture below can already raise a move; no distance counts until the start is known.
        switcherPointerStart = new System.Windows.Point(double.NaN, double.NaN);
        hasSwitcherPointerMoved = false;
        SwitcherPopup.IsOpen = true;
        WheelRoot.CaptureMouse();
        switcherPointerStart = GetCursorPos(out var cursor)
            ? RootGrid.PointFromScreen(new System.Windows.Point(cursor.X, cursor.Y))
            : Mouse.GetPosition(RootGrid);
        AnimateWheelOpen();

        var captureVersion = ++glassCaptureVersion;
        _ = CaptureWheelGlassSnapshotAsync(captureVersion, wheelVisualSize);
    }

    // The wheel stays centred on the window. The Lyrics, Full screen and Settings buttons
    // sit in a gutter to the right of the wheel, so they never touch its edge.
    private void SizeSwitcher(double wheelVisualSize)
    {
        var wheelBoxSize = wheelVisualSize + WheelPopupPadding * 2;
        var popupWidth = wheelBoxSize + WheelActionGutter;

        WheelViewbox.Width = wheelVisualSize;
        WheelViewbox.Height = wheelVisualSize;
        WheelViewbox.Margin = new Thickness(WheelPopupPadding, 0, 0, 0);
        WheelRoot.Width = popupWidth;
        WheelRoot.Height = wheelBoxSize;
        // Open and close around the wheel's centre, not the centre of the wider popup.
        WheelRoot.RenderTransformOrigin = new System.Windows.Point(wheelBoxSize / 2 / popupWidth, 0.5);
        SwitcherPopup.HorizontalOffset = Math.Max(0, Math.Min(
            (RootGrid.ActualWidth - wheelBoxSize) / 2,
            RootGrid.ActualWidth - popupWidth));
        SwitcherPopup.VerticalOffset = Math.Max(0, (RootGrid.ActualHeight - wheelBoxSize) / 2);
    }

    private void CloseSwitcher()
    {
        isSwitcherShortcutHeld = false;
        switcherAnimationVersion++;
        glassCaptureVersion++;
        ReleaseWheelMouseCapture();
        CloseSwitcherCore();
    }

    private async Task CloseSwitcherWithAnimationAsync()
    {
        if (!SwitcherPopup.IsOpen)
        {
            CloseSwitcher();
            return;
        }

        glassCaptureVersion++;
        ReleaseWheelMouseCapture();
        var animationVersion = ++switcherAnimationVersion;
        var easing = new CubicEase { EasingMode = EasingMode.EaseIn };

        WheelRoot.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(SwitcherCloseAnimationMilliseconds))
            {
                EasingFunction = easing,
            });
        WheelScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.97, TimeSpan.FromMilliseconds(SwitcherCloseAnimationMilliseconds))
            {
                EasingFunction = easing,
            });
        WheelScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.97, TimeSpan.FromMilliseconds(SwitcherCloseAnimationMilliseconds))
            {
                EasingFunction = easing,
            });
        await Task.Delay(SwitcherCloseAnimationMilliseconds);
        if (animationVersion == switcherAnimationVersion)
        {
            CloseSwitcherCore();
        }
    }

    private void ReleaseWheelMouseCapture()
    {
        if (Mouse.Captured == WheelRoot || WheelRoot.IsMouseCaptureWithin)
        {
            Mouse.Capture(null);
        }
    }

    private void CloseSwitcherCore()
    {
        SwitcherPopup.IsOpen = false;
        WheelRoot.BeginAnimation(OpacityProperty, null);
        WheelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        WheelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        WheelGlassSnapshot.BeginAnimation(OpacityProperty, null);
        WheelRoot.Opacity = 1;
        WheelScale.ScaleX = 1;
        WheelScale.ScaleY = 1;
        WheelGlassSnapshot.Source = null;
        WheelGlassSnapshot.Opacity = 0;
        hoveredService = null;
        SetSettingsHovered(false);
        SetFullscreenHovered(false);
        SetLyricsHovered(false);
        UpdateWheelVisuals(animateIcons: false);
    }

    private async Task CaptureWheelGlassSnapshotAsync(
        int captureVersion,
        double wheelVisualSize)
    {
        if (activeService is not { } service || !views.TryGetValue(service, out var view))
        {
            return;
        }

        try
        {
            // JPEG captures faster than PNG and looks the same under the 22-unit blur.
            using var stream = new MemoryStream();
            await view.CoreWebView2.CapturePreviewAsync(
                CoreWebView2CapturePreviewImageFormat.Jpeg,
                stream);

            if (captureVersion != glassCaptureVersion || !SwitcherPopup.IsOpen)
            {
                return;
            }

            // Decode and crop off the UI thread, so the wheel's opening animation keeps its frames.
            var cropDipSize = wheelVisualSize + WheelGlassCropPadding;
            var rootWidth = Math.Max(1, RootGrid.ActualWidth);
            var rootHeight = Math.Max(1, RootGrid.ActualHeight);
            var wheelSnapshot = await Task.Run(() => CropWheelGlass(stream, cropDipSize, rootWidth, rootHeight));
            if (captureVersion != glassCaptureVersion || !SwitcherPopup.IsOpen)
            {
                return;
            }

            WheelGlassSnapshot.Source = wheelSnapshot;
            WheelGlassSnapshot.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, 0.9, TimeSpan.FromMilliseconds(105))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
        }
        catch (Exception)
        {
            // The tinted wheel remains usable if a page is navigating during capture.
        }
    }

    private static BitmapSource CropWheelGlass(MemoryStream stream, double cropDipSize, double rootWidth, double rootHeight)
    {
        stream.Position = 0;
        var snapshot = new BitmapImage();
        snapshot.BeginInit();
        snapshot.CacheOption = BitmapCacheOption.OnLoad;
        snapshot.StreamSource = stream;
        snapshot.EndInit();
        snapshot.Freeze();

        var scaleX = snapshot.PixelWidth / rootWidth;
        var scaleY = snapshot.PixelHeight / rootHeight;
        var cropWidth = Math.Min(
            snapshot.PixelWidth,
            Math.Max(1, (int)Math.Round(cropDipSize * scaleX)));
        var cropHeight = Math.Min(
            snapshot.PixelHeight,
            Math.Max(1, (int)Math.Round(cropDipSize * scaleY)));
        var cropX = Math.Max(0, (snapshot.PixelWidth - cropWidth) / 2);
        var cropY = Math.Max(0, (snapshot.PixelHeight - cropHeight) / 2);
        var wheelSnapshot = new CroppedBitmap(
            snapshot,
            new Int32Rect(cropX, cropY, cropWidth, cropHeight));
        wheelSnapshot.Freeze();
        return wheelSnapshot;
    }

    private void AnimateWheelOpen()
    {
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        WheelRoot.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = easing });
        WheelScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(175)) { EasingFunction = easing });
        WheelScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(175)) { EasingFunction = easing });
    }

    // The sector under a point in 500 x 500 wheel coordinates, without selection hysteresis.
    private ServiceId? WheelSectorAt(System.Windows.Point point)
    {
        var dx = point.X - WheelCenter;
        var dy = point.Y - WheelCenter;
        var radius = Math.Sqrt(dx * dx + dy * dy);
        if (radius < WheelInnerRadius || radius > WheelOuterRadius)
        {
            return null;
        }

        var angle = Math.Atan2(dy, dx) * 180 / Math.PI;
        var enabled = WheelServices;
        var sweep = 360.0 / enabled.Length;
        var offset = (angle + 90 + sweep / 2 + 360) % 360;
        return enabled[Math.Min(enabled.Length - 1, (int)(offset / sweep))];
    }

    private ServiceId? ServiceFromWheelPoint(System.Windows.Point point)
    {
        if (WheelSectorAt(point) is not { } candidate)
        {
            return null;
        }

        var dx = point.X - WheelCenter;
        var dy = point.Y - WheelCenter;
        var angle = Math.Atan2(dy, dx) * 180 / Math.PI;
        if (hoveredService is not { } current || current == candidate)
        {
            return candidate;
        }

        var currentDistance = AngularDistance(angle, ServiceCenterAngle(current));
        var candidateDistance = AngularDistance(angle, ServiceCenterAngle(candidate));
        return candidateDistance + WheelSelectionHysteresisDegrees < currentDistance
            ? candidate
            : current;
    }

    private double ServiceCenterAngle(ServiceId service) =>
        -90 + Array.IndexOf(WheelServices, service) * 360.0 / WheelServices.Length;

    private static double AngularDistance(double first, double second)
    {
        var difference = Math.Abs(first - second) % 360;
        return difference > 180 ? 360 - difference : difference;
    }

    private void SetHoveredService(ServiceId? service)
    {
        if (hoveredService == service)
        {
            return;
        }

        hoveredService = service;
        UpdateWheelVisuals(animateIcons: true);
    }

    private void UpdateWheelVisuals(bool animateIcons)
    {
        foreach (var service in Enum.GetValues<ServiceId>())
        {
            var elements = GetWheelElements(service);
            UpdateSegment(service, elements.Segment);
            UpdateIconScale(service, elements.IconScale, elements.Icon, animateIcons);
            UpdateIndicatorDot(service, elements.ActiveDot);
        }

        if (hoveredService is { } selected)
        {
            WheelSelectionText.Text = ServiceDisplayName(selected);
            FitLabelFontSize(WheelSelectionText, 26, WheelSelectionText.MaxWidth);
        }
        else
        {
            WheelSelectionText.Text = string.Empty;
        }
        UpdateCenterRing();
        UpdateWheelBeam();
    }

    // A thin cyan-to-brand line from the hub to the pointed tile. Hidden at rest.
    private void UpdateWheelBeam()
    {
        if (hoveredService is not { } service || Array.IndexOf(WheelServices, service) < 0)
        {
            WheelBeam.Opacity = 0;
            WheelBeamDot.Opacity = 0;
            return;
        }

        var angle = ServiceCenterAngle(service);
        var start = PointOnCircle(70, angle);
        var end = PointOnCircle(WheelOrbitRadius - 46, angle);
        WheelBeam.X1 = start.X;
        WheelBeam.Y1 = start.Y;
        WheelBeam.X2 = end.X;
        WheelBeam.Y2 = end.Y;
        WheelBeam.Stroke = new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(System.Windows.Media.Color.FromArgb(0xE6, 0x42, 0xD9, 0xF3), 0),
                new GradientStop(ServiceAccent(service), 1),
            },
            start,
            end)
        { MappingMode = BrushMappingMode.Absolute };
        Canvas.SetLeft(WheelBeamDot, start.X - 3);
        Canvas.SetTop(WheelBeamDot, start.Y - 3);
        WheelBeam.Opacity = 0.9;
        WheelBeamDot.Opacity = 1;
    }

    // At rest the hub shows only the small One App ring; while choosing it shows only the name.
    private void UpdateHubContent()
    {
        var hasText = !string.IsNullOrEmpty(WheelSelectionText.Text);
        WheelHubMark.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
    }

    // The brand arc along the orbit, shown only under the pointed service.
    private void UpdateSegment(ServiceId service, System.Windows.Shapes.Path segment)
    {
        var isSelected = hoveredService == service;
        var accent = ServiceAccent(service);
        if (isSelected && segment.Data is PathGeometry { Figures: [var figure] }
            && figure.Segments is [ArcSegment arc])
        {
            segment.Stroke = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(System.Windows.Media.Color.FromArgb(0, accent.R, accent.G, accent.B), 0),
                    new GradientStop(accent, 0.28),
                    new GradientStop(accent, 0.72),
                    new GradientStop(System.Windows.Media.Color.FromArgb(0, accent.R, accent.G, accent.B), 1),
                },
                figure.StartPoint,
                arc.Point)
            { MappingMode = BrushMappingMode.Absolute };
            segment.Effect = new DropShadowEffect
            {
                Color = accent,
                BlurRadius = 18,
                ShadowDepth = 0,
                Opacity = 0.85,
            };
        }
        else
        {
            segment.Effect = null;
        }

        var targetOpacity = isSelected ? 1 : 0;
        segment.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(105))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void UpdateIconScale(
        ServiceId service,
        ScaleTransform scale,
        FrameworkElement icon,
        bool animate)
    {
        var isSelected = hoveredService == service;
        var target = isSelected ? 1.18 : 1;
        var targetOpacity = hoveredService is null || isSelected ? 1 : 0.6;
        // A soft dark shadow at rest; the brand glow appears only on the pointed tile.
        icon.Effect = isSelected
            ? new DropShadowEffect
            {
                Color = ServiceAccent(service),
                BlurRadius = 26,
                ShadowDepth = 0,
                Opacity = 0.65,
            }
            : new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 12,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = 0.35,
            };
        if (icon is System.Windows.Controls.Panel { Children.Count: > 0 } tileHost && tileHost.Children[0] is Border tile)
        {
            tile.BorderBrush = new SolidColorBrush(isSelected
                ? ServiceAccent(service)
                : System.Windows.Media.Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF));
            tile.BorderThickness = new Thickness(isSelected ? 1.6 : 1);
        }

        if (!animate)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            icon.BeginAnimation(OpacityProperty, null);
            scale.ScaleX = target;
            scale.ScaleY = target;
            icon.Opacity = targetOpacity;
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(105)) { EasingFunction = easing });
        scale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(105)) { EasingFunction = easing });
        icon.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(105)) { EasingFunction = easing });
    }

    private void UpdateIndicatorDot(ServiceId service, System.Windows.Shapes.Ellipse dot)
    {
        var isSelected = hoveredService == service;
        var accent = ServiceAccent(service);
        dot.Opacity = hoveredService is null ? 0.58 : isSelected ? 1 : 0.34;
        dot.Fill = new SolidColorBrush(
            isSelected ? accent : System.Windows.Media.Color.FromRgb(0x6F, 0x74, 0x80));
        dot.Effect = isSelected
            ? new DropShadowEffect
            {
                Color = accent,
                BlurRadius = 9,
                ShadowDepth = 0,
                Opacity = 0.88,
            }
            : null;
    }

    private void UpdateCenterRing()
    {
        UpdateHubContent();
        if (hoveredService is null && !isSettingsHovered && !isFullscreenHovered && !isLyricsHovered)
        {
            CenterRing.BorderBrush = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
            CenterRing.Effect = null;
            return;
        }

        CenterRing.BorderBrush = new LinearGradientBrush(
            System.Windows.Media.Color.FromRgb(0x1C, 0xEB, 0xD7),
            System.Windows.Media.Color.FromRgb(0x42, 0xD9, 0xF3),
            45);
        CenterRing.Effect = new DropShadowEffect
        {
            Color = System.Windows.Media.Color.FromRgb(0x1C, 0xEB, 0xD7),
            BlurRadius = 16,
            ShadowDepth = 0,
            Opacity = 0.32,
        };
    }

    private static System.Windows.Media.Color ServiceAccent(ServiceId service) => service switch
    {
        ServiceId.Reddit => System.Windows.Media.Color.FromRgb(0xFF, 0x68, 0x24),
        ServiceId.YouTube => System.Windows.Media.Color.FromRgb(0xFF, 0x3B, 0x47),
        ServiceId.Spotify => System.Windows.Media.Color.FromRgb(0x1E, 0xD7, 0x60),
        ServiceId.X => System.Windows.Media.Color.FromRgb(0xDF, 0xEC, 0xFF),
        ServiceId.WhatsApp => System.Windows.Media.Color.FromRgb(0x25, 0xD3, 0x66),
        ServiceId.GitHub => System.Windows.Media.Color.FromRgb(0xF0, 0xF6, 0xFC),
        ServiceId.Instagram => System.Windows.Media.Color.FromRgb(0xE1, 0x30, 0x6C),
        ServiceId.HackerTube => System.Windows.Media.Color.FromRgb(0xFF, 0x66, 0x00),
        // LinkedIn's lighter blue; its logo blue is too dark to see on the wheel.
        ServiceId.LinkedIn => System.Windows.Media.Color.FromRgb(0x37, 0x8F, 0xE9),
        _ => System.Windows.Media.Colors.White,
    };

    private static LinearGradientBrush ServiceSelectionBrush(ServiceId service)
    {
        var (inner, outer) = service switch
        {
            ServiceId.Reddit => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x65, 0x2A, 0x16),
                System.Windows.Media.Color.FromArgb(0xA0, 0x31, 0x1B, 0x1B)),
            ServiceId.YouTube => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x61, 0x1F, 0x29),
                System.Windows.Media.Color.FromArgb(0xA0, 0x30, 0x17, 0x20)),
            ServiceId.Spotify => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x17, 0x5C, 0x32),
                System.Windows.Media.Color.FromArgb(0xA0, 0x10, 0x26, 0x19)),
            ServiceId.X => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x48, 0x58, 0x70),
                System.Windows.Media.Color.FromArgb(0xA0, 0x1D, 0x26, 0x34)),
            ServiceId.WhatsApp => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x1D, 0x62, 0x3A),
                System.Windows.Media.Color.FromArgb(0xA0, 0x14, 0x2B, 0x20)),
            ServiceId.GitHub => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x45, 0x4D, 0x5A),
                System.Windows.Media.Color.FromArgb(0xA0, 0x1D, 0x23, 0x2B)),
            ServiceId.Instagram => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x66, 0x20, 0x50),
                System.Windows.Media.Color.FromArgb(0xA0, 0x32, 0x18, 0x38)),
            ServiceId.HackerTube => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x6E, 0x30, 0x0C),
                System.Windows.Media.Color.FromArgb(0xA0, 0x36, 0x1C, 0x10)),
            ServiceId.LinkedIn => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x12, 0x44, 0x78),
                System.Windows.Media.Color.FromArgb(0xA0, 0x10, 0x22, 0x3A)),
            _ => (
                System.Windows.Media.Color.FromArgb(0xB8, 0x35, 0x3A, 0x45),
                System.Windows.Media.Color.FromArgb(0xA0, 0x1B, 0x20, 0x29)),
        };

        return new LinearGradientBrush(inner, outer, 90);
    }

    private void FocusActiveView()
    {
        if (!isInitializationComplete || isSettingsOpen || isHiddenToTray || activeService is not { } service
            || serviceFailures.ContainsKey(service) || !views.TryGetValue(service, out var view))
        {
            return;
        }

        if (IsPopupShownFor(service) && popupView is { } popup)
        {
            view = popup;
        }

        view.Focus();
        Keyboard.Focus(view);
    }

    private async Task SetActiveServiceAsync(ServiceId service)
    {
        if (!isInitializationComplete || requiresViewRestart || isClosed
            || !preferences.EnabledServices.Contains(service)
            || (!views.ContainsKey(service) && !pendingViews.ContainsKey(service) && webEnvironment is null))
        {
            return;
        }

        if (activeService == service)
        {
            UpdateActiveServicePresentation();
            if (!serviceFailures.ContainsKey(service))
            {
                FocusActiveView();
            }
            return;
        }

        // A popup belongs to the service that opened it; switching away closes it.
        ClosePopupPanel(restoreService: false);
        foreach (var (id, view) in views)
        {
            if (id != service)
            {
                if (!HideServiceMedia(id, view))
                {
                    return;
                }
            }

            // Visibility.Hidden (not Collapsed): WebView2 is HwndHost-backed, and Collapsed
            // does not reliably hide the native child window when views overlap in one cell.
            view.Visibility = Visibility.Hidden;
        }

        activeService = service;
        UpdateWheelVisuals(animateIcons: false);
        UpdateActiveServicePresentation();

        var activeView = views.TryGetValue(service, out var ready)
            ? ready
            : await EnsureServiceViewAsync(service);
        if (activeService != service)
        {
            return;
        }

        UpdateActiveServicePresentation();
        if (activeView is not null)
        {
            await RestoreServicePlaybackAsync(service, activeView, preserveMusic: true);
        }
    }

    /// <summary>
    /// Runs a script in the page and returns its value as JSON. ExecuteScriptAsync would count as a
    /// click by the user, and the page could then open browser tabs or start sound by itself.
    /// </summary>
    internal static async Task<string> RunPageScriptAsync(CoreWebView2 core, string script)
    {
        // Unlike ExecuteScriptAsync, this call never answers when the engine or the page ends.
        var ended = new TaskCompletionSource();
        void Failed(object? sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessExited) ended.TrySetResult();
        }

        string answer;
        core.ProcessFailed += Failed;
        try
        {
            var call = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                JsonSerializer.Serialize(new { expression = script, returnByValue = true, userGesture = false }));
            if (await Task.WhenAny(call, ended.Task) != call)
                throw new InvalidOperationException("The page ended before its script answered.");
            answer = await call;
        }
        finally
        {
            try { core.ProcessFailed -= Failed; }
            catch (Exception) { /* The view closed in the meantime. */ }
        }

        using var document = JsonDocument.Parse(answer);
        return !document.RootElement.TryGetProperty("exceptionDetails", out _)
            && document.RootElement.TryGetProperty("result", out var result)
            && result.TryGetProperty("value", out var value) ? value.GetRawText() : "null";
    }

    private static void TrackMediaFrame(HashSet<CoreWebView2Frame> frames, CoreWebView2Frame frame)
    {
        frames.Add(frame);
        frame.Destroyed += (_, _) => frames.Remove(frame);
        try
        {
            frame.FrameCreated += (_, args) => TrackMediaFrame(frames, args.Frame);
        }
        catch (Exception)
        {
            // Older WebView2 runtimes cannot report nested frames; direct child frames still pause.
        }
    }

    private static async Task<bool> PauseMediaAsync(WebView2 view)
    {
        try
        {
            var core = view.CoreWebView2;
            // Embedded players, such as YouTube's on HackerTube, play in child frames that
            // the page's own script cannot reach. Pause them first and the page last, so a
            // caller can unmute right after the final pause.
            var framesPaused = true;
            if (MediaFrames.TryGetValue(core, out var frames) && frames.Count > 0)
            {
                var results = await Task.WhenAll(frames.ToArray().Select(PauseFrameMediaAsync));
                framesPaused = !results.Contains(false);
            }
            var pagePaused = await RunPageScriptAsync(core, PauseMediaScript) == "true";
            return framesPaused && pagePaused;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // False keeps the view muted, as for a failed page pause: a frame that does not answer
    // may still be playing. A frame that is gone, or has no document yet, has nothing to play.
    private static async Task<bool> PauseFrameMediaAsync(CoreWebView2Frame frame)
    {
        try
        {
            if (frame.IsDestroyed() != 0) return true;
            return await frame.ExecuteScriptAsync(PauseMediaScript).WaitAsync(FramePauseTimeout) != "false";
        }
        catch (Exception)
        {
            try
            {
                return frame.IsDestroyed() != 0;
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    // Shrinks a label so its longest word fits on one line. Long names such as HackerTube
    // would otherwise break inside the word.
    private static void FitLabelFontSize(TextBlock label, double preferredSize, double maxWidth)
    {
        label.FontSize = preferredSize;
        var words = label.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return;
        var typeface = new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch);
        var pixelsPerDip = VisualTreeHelper.GetDpi(label).PixelsPerDip;
        var widest = words.Max(word => new FormattedText(word, System.Globalization.CultureInfo.CurrentCulture,
            System.Windows.FlowDirection.LeftToRight, typeface, preferredSize, System.Windows.Media.Brushes.White,
            pixelsPerDip).WidthIncludingTrailingWhitespace);
        if (widest > maxWidth)
            label.FontSize = Math.Floor(preferredSize * maxWidth / widest * 10) / 10;
    }
}

