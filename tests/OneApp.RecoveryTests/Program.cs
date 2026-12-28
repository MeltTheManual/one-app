using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using VisualTreeHelper = System.Windows.Media.VisualTreeHelper;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OneApp;

internal static partial class Program
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int failures;

    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var glassIndex = Array.IndexOf(args, "--glass-timing");
                if (glassIndex >= 0)
                {
                    await Check("Wheel glass capture timing", () => GlassTiming(args[glassIndex + 1], args[glassIndex + 2]));
                    Console.WriteLine($"Failures: {failures}");
                    return;
                }
                var perfIndex = Array.IndexOf(args, "--perf");
                if (perfIndex >= 0)
                {
                    await Check("Performance baseline", () => PerformanceBaseline(args[perfIndex + 1], args[perfIndex + 2], args[perfIndex + 3]));
                    Console.WriteLine($"Failures: {failures}");
                    return;
                }
                await Check("Refresh during startup", () => RefreshUnavailableView(initialized: false, disposed: false));
                await Check("Refresh with unavailable Core", () => RefreshUnavailableView(initialized: true, disposed: false));
                await Check("Refresh with a disposed view", () => RefreshUnavailableView(initialized: true, disposed: true));
                await Check("A settings switch turns off and on with each click", SettingsSwitchChecks);
                await Check("Settings shows the Home destination, service count and version", SettingsHeaderChecks);
                await Check("Shortcut restores minimized fullscreen", () => RestoreMinimizedFullscreen("ActivateExistingWindow"));
                await Check("Tray Open restores minimized fullscreen", () => RestoreMinimizedFullscreen("RestoreFromTray"));
                await Check("Minimized normal window still restores normally", RestoreMinimizedNormal);
                await Check("Music preference defaults OFF and round-trips locally", MusicPreferenceChecks);
                await Check("Instagram, HackerTube and LinkedIn preference migrations preserve saved choices", InstagramPreferenceChecks);
                await Check("Every enabled service set has correct wheel selection", WheelServiceChecks);
                await Check("Start chooser waits for a choice before loading services", StartChooserChecks);
                await Check("Start chooser number keys choose the matching tile", StartChooserKeyChecks);
                await Check("A wheel release selects only after the pointer moves", SwitcherPointerChecks);
                await Check("A service shows a loading screen until its first page starts", ServiceLoadingChecks);
                await Check("Mouse Back leaves the guide, then Settings", MouseBackChecks);
                await Check("Window title stays One App", WindowTitleChecks);
                await Check("Wheel glass decodes a JPEG page capture off the UI thread", WheelGlassCropChecks);
                await Check("Guide has three steps with arrow-key navigation", GuideStepChecks);
                await Check("Wheel order loads, normalizes and survives other saves", WheelOrderPreferenceChecks);
                await Check("A custom wheel order moves services and keeps selection correct", CustomWheelOrderChecks);
                await Check("Wheel layout editor swaps by clicks and resets", WheelLayoutEditorChecks);
                await Check("Start screen order loads, moves tiles, saves and shows on the start screen", StartOrderChecks);
                await Check("Music setting has no hover popup", () => NoGeneralHoverPopup("KeepMusicPlayingSetting"));
                await Check("Windows startup setting has no hover popup", () => NoGeneralHoverPopup("StartupSetting"));
                await BugFixChecks();
                await UpdateChecks();
                await Check("Close to tray setting has no hover popup", () => NoGeneralHoverPopup("CloseToTraySetting"));
                await Check("Sign-in and same-site popups stay in One App; other sites go to the browser", PopupTargetChecks);
                await Check("Lyrics: timed, plain and instrumental lyrics parse correctly", LyricsParseChecks);
                await Check("Lyrics: song titles and artists are cleaned for the second search", LyricsTitleChecks);
                await Check("Lyrics: the window opens at the default place every time and stays on the screen", LyricsDefaultPlaceChecks);
                await Check("Lyrics: the wheel shows Lyrics only while Spotify is on", LyricsWheelActionChecks);
                await Check("Wheel: the action buttons keep clear of the wheel at every size", WheelActionSpacingChecks);
                await Check("Lyrics: Full size shows the current line late in a long song", LyricsLongSongChecks);
                await Check("Lyrics: Alt+Tab does not list the lyrics window", LyricsAltTabChecks);
                await Check("Lyrics: the window follows the song, fits long lines and shows each state", LyricsWindowChecks);
                await Check("Lyrics: Urdu script wins over Hindi script; Hindi script falls back to Roman letters", LyricsScriptChecks);
                await Check("Lyrics: Urdu lyrics flow right to left in an Urdu font", LyricsUrduWindowChecks);
                if (args.Contains("--update-live"))
                    await Check("Update: the latest public release downloads and matches (needs the network)", UpdateLiveChecks);
                if (args.Contains("--lyrics-live"))
                    await Check("Lyrics: LRCLIB finds timed lyrics, cleans titles and reports a missing song", LyricsLiveChecks);
                if (args.Contains("--lyrics-preview"))
                    await Check("Lyrics window preview", LyricsPreview);
                if (args.Contains("--lyrics-live-preview"))
                    await Check("Live lyrics window preview of real songs (needs the network)", LyricsLivePreview);
                var memoryIndex = Array.IndexOf(args, "--memory-host");
                if (memoryIndex >= 0)
                {
                    await MemoryHost(args[memoryIndex + 1], int.Parse(args[memoryIndex + 2]));
                    return;
                }
                var timingIndex = Array.IndexOf(args, "--engine-timing");
                if (timingIndex >= 0)
                {
                    await EngineTiming(args[timingIndex + 1]);
                    return;
                }
                if (args.Contains("--hackertube-e2e"))
                    await Check("HackerTube end to end through the app's real paths", HackerTubeEndToEnd);
                if (args.Contains("--browser"))
                    await BrowserChecks(args.Contains("--settings-crash"), args.Contains("--instagram-live"), args.Contains("--hackertube-live"), args.Contains("--spotify-live"), args.Contains("--linkedin-live"));
                if (args.Contains("--settings-preview"))
                {
                    await Check("Settings layout at normal and minimum size", SettingsPreview);
                    await Check("Update button and card in every state", UpdatePreview);
                    await Check("Start screen order editor at normal and minimum size", StartOrderPreview);
                    await Check("Start chooser layout at normal and minimum size", StartChooserPreview);
                    await Check("Guide layout at normal and minimum size", GuidePreview);
                    await Check("Loading screen layout", LoadingPreview);
                    await Check("Popup panel header at normal and minimum size", PopupPreview);
                    await Check("Wheel at rest and while pointing", WheelPreview);
                }
                Console.WriteLine($"Failures: {failures}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HARNESS ERROR: {ex.GetType().Name}: {ex.Message}");
                failures++;
            }
            finally { app.Shutdown(); }
        });
        app.Run();
        return failures == 0 ? 0 : 1;
    }

    private static async Task Check(string name, Func<Task> check)
    {
        try
        {
            await check();
            Console.WriteLine($"PASS: {name}");
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine($"FAIL: {name}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Task RefreshUnavailableView(bool initialized, bool disposed)
    {
        using var fixture = new Fixture();
        var view = new WebView2();
        fixture.Views[ServiceId.YouTube] = view;
        Set(fixture.Window, "activeService", ServiceId.YouTube);
        Set(fixture.Window, "isInitializationComplete", initialized);
        if (disposed) view.Dispose();
        Refresh(fixture.Window);
        Assert(Get<ServiceId?>(fixture.Window, "activeService") == ServiceId.YouTube,
            "Unavailable refresh should preserve the selected service.");
        return Task.CompletedTask;
    }

    private static async Task BrowserChecks(bool crashWhileSettingsOpen, bool instagramLive, bool hackerTubeLive, bool spotifyLive, bool linkedInLive)
    {
        using var fixture = new Fixture();
        // This host has no visible content and never loads the production MainWindow.
        var host = new Window
        {
            Width = 1, Height = 1, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false, Opacity = 0,
            Content = new System.Windows.Controls.Grid(),
        };
        host.Show();
        var profile = Path.Combine(Path.GetTempPath(), $"OneApp-recovery-tests-{Guid.NewGuid():N}");
        Console.WriteLine($"Isolated test profile: {profile}");
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile,
                options: new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            foreach (var service in new[] { ServiceId.YouTube, ServiceId.X })
            {
                var view = new WebView2();
                ((System.Windows.Controls.Grid)host.Content).Children.Add(view);
                await view.EnsureCoreWebView2Async(environment);
                fixture.Views[service] = view;
                Invoke(fixture.Window, "ConfigureView", service, view);
            }
            Set(fixture.Window, "activeService", ServiceId.YouTube);
            Set(fixture.Window, "isInitializationComplete", true);
            var active = fixture.Views[ServiceId.YouTube];
            var initialNavigation = new TaskCompletionSource();
            active.CoreWebView2.NavigationCompleted += (_, _) => initialNavigation.TrySetResult();
            active.CoreWebView2.NavigateToString("<html><body>Local recovery regression page</body></html>");
            await initialNavigation.Task.WaitAsync(TimeSpan.FromSeconds(15));

            await Check("Failed media pause keeps the active view muted", async () =>
            {
                await PreparePlayingMedia(active);
                await active.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').pause = () => { throw new Error('pause failed'); };");
                active.CoreWebView2.IsMuted = true;
                await (Task)Invoke(fixture.Window, "RestoreActiveViewAfterNavigationAsync", ServiceId.YouTube, active)!;
                Assert(await active.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") == "false",
                    "The failure check needs a player that actually remains playing.");
                Assert(active.CoreWebView2.IsMuted, "A failed pause must never make the still-playing service audible.");
            });
            await Check("Successful media pause permits manual playback", async () =>
            {
                await active.CoreWebView2.ExecuteScriptAsync("delete document.querySelector('audio').pause;");
                await (Task)Invoke(fixture.Window, "RestoreActiveViewAfterNavigationAsync", ServiceId.YouTube, active)!;
                Assert(await active.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") == "true",
                    "The local player should be paused on return.");
                Assert(!active.CoreWebView2.IsMuted, "A safely paused visible service should permit manual playback.");
            });
            await Check("Failed media pause on service switch stays muted", async () =>
            {
                var other = fixture.Views[ServiceId.X];
                await PreparePlayingMedia(other);
                await other.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').pause = () => { throw new Error('pause failed'); };");
                await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
                Assert(other.CoreWebView2.IsMuted, "A service switch must retain mute when the target player cannot pause.");
                await other.CoreWebView2.ExecuteScriptAsync("delete document.querySelector('audio').pause;");
                await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.YouTube)!;
            });

            await Check("Ready service can refresh", async () =>
            {
                var navigation = new TaskCompletionSource();
                void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => navigation.TrySetResult();
                active.CoreWebView2.NavigationCompleted += Completed;
                try
                {
                    Refresh(fixture.Window);
                    await navigation.Task.WaitAsync(TimeSpan.FromSeconds(15));
                }
                finally { active.CoreWebView2.NavigationCompleted -= Completed; }
            });
            await Check("Ready services can switch", async () =>
            {
                await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
                Assert(Get<ServiceId?>(fixture.Window, "activeService") == ServiceId.X, "Switch should select X.");
                await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.YouTube)!;
            });
            await Check("Ready Settings can open and return Home", async () =>
            {
                Invoke(fixture.Window, "OpenSettings");
                Assert(Get<bool>(fixture.Window, "isSettingsOpen"), "Settings should open with a ready engine.");
                await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
                Assert(!Get<bool>(fixture.Window, "isSettingsOpen"), "Home should leave Settings.");
            });

            await Check("Services load on first open and stay loaded", () => OnDemandLoadingChecks(environment));
            await Check("Hidden services give memory back; the shown service and music keep it", () => MemoryLevelChecks(environment));
            await Check("A hidden service that takes its memory back is trimmed again", () => MemoryRetrimChecks(environment));
            await Check("A site popup opens in the panel, keeps its opener and closes back to the service",
                () => PopupPanelChecks(environment));
            await MusicChecks(fixture, host, environment);
            await InstagramChecks(fixture, host, environment, instagramLive);
            await HackerTubeChecks(fixture, host, environment, hackerTubeLive);
            await LinkedInChecks(fixture, host, environment, linkedInLive);
            await Check("Lyrics read the song and time from a page, also from a detached player", () => LyricsPageChecks(host, environment));
            await Check("Lyrics follow Spotify in One App and stop when One App pauses it", () => LyricsEndToEndChecks(host, environment));
            if (spotifyLive)
                await Check("Spotify web player loads with the lyrics script and gets its Widevine module", () => SpotifyLiveCheck(host, environment));

            await BugFixBrowserChecks(host, environment);

            if (crashWhileSettingsOpen) Invoke(fixture.Window, "OpenSettings");
            // The PID comes from this private environment, never from a process-name search.
            using var browser = Process.GetProcessById((int)active.CoreWebView2.BrowserProcessId);
            browser.Kill();
            Assert(browser.WaitForExit(5000), "The isolated browser should exit.");
            if (!crashWhileSettingsOpen)
            {
                await Check("Switch during browser exit before callback is safe", async () =>
                    await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!);
            }
            await WaitUntil(() => Get<bool>(fixture.Window, "requiresViewRestart"));
            await Check("A view of a stopped engine counts as dead", () =>
            {
                Assert(!(bool)InvokeStatic("IsEngineAlive", active)!, "A stopped engine must not be used again.");
                return Task.CompletedTask;
            });
            if (crashWhileSettingsOpen)
            {
                await Check("Home after browser exits in Settings is safe", async () =>
                {
                    await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
                    Assert(!Get<bool>(fixture.Window, "isSettingsOpen"), "Home should show recovery after a crash in Settings.");
                });
            }
            var selectedBeforeRecoveryActions = Get<ServiceId?>(fixture.Window, "activeService");
            await Check("Browser exit disables service actions", () =>
            {
                Assert(!Get<bool>(fixture.Window, "isInitializationComplete"),
                    "A stopped shared browser must make every service unavailable until retry.");
                return Task.CompletedTask;
            });
            await Check("Browser exit shows recovery for every service", () =>
            {
                var messages = Get<Dictionary<ServiceId, string>>(fixture.Window, "serviceFailures");
                Assert(fixture.Views.Keys.All(messages.ContainsKey), "Every shared view needs the engine recovery message.");
                Assert(Get<FrameworkElement>(fixture.Window, "ServiceFailureOverlay").Visibility == Visibility.Visible,
                    "The active service must show the recovery screen.");
                Assert(Get<System.Windows.Controls.Button>(fixture.Window, "RetryServiceButton").IsEnabled,
                    "Retry must remain available after the browser exits.");
                return Task.CompletedTask;
            });
            await Check("Switch after browser exit is safe", async () =>
            {
                await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
                Assert(Get<ServiceId?>(fixture.Window, "activeService") == selectedBeforeRecoveryActions,
                    "Recovery should preserve the selected service.");
            });
            await Check("Settings after browser exit is safe", () =>
            {
                try
                {
                    Invoke(fixture.Window, "OpenSettings");
                    Assert(!Get<bool>(fixture.Window, "isSettingsOpen"), "Settings must not cover engine recovery.");
                }
                finally { Set(fixture.Window, "isSettingsOpen", false); }
                return Task.CompletedTask;
            });
            await Check("Refresh after browser exit is safe", () =>
            {
                Refresh(fixture.Window);
                return Task.CompletedTask;
            });
        }
        finally
        {
            host.Close();
            await DeleteTestFolderAsync(profile);
        }
    }

    // Exercise the shared F5/Ctrl+R operation without depending on physical keyboard state.
    private static void Refresh(MainWindow window) => Invoke(window, "RefreshActiveService");

    private static Task MusicPreferenceChecks()
    {
        var property = typeof(AppPreferences).GetProperty("KeepSpotifyPlaying");
        Assert(property is not null, "The Music continuation preference must exist.");
        var old = System.Text.Json.JsonSerializer.Deserialize<AppPreferences>("{\"SchemaVersion\":2,\"EnabledServices\":[0],\"CloseToTray\":false}")!;
        Assert(!(bool)property!.GetValue(old)!, "Existing preferences must keep the old OFF behavior.");
        Assert(!(bool)property.GetValue(new AppPreferences())!, "New preferences must default OFF.");
        property.SetValue(old, true);
        var copy = System.Text.Json.JsonSerializer.Deserialize<AppPreferences>(System.Text.Json.JsonSerializer.Serialize(old))!;
        Assert((bool)property.GetValue(copy)! && !copy.CloseToTray && copy.EnabledServices.SequenceEqual(old.EnabledServices),
            "The new preference must persist without changing unrelated choices.");
        var path = Path.Combine(Path.GetTempPath(), $"OneApp-preferences-tests-{Guid.NewGuid():N}", "settings.json");
        typeof(AppPreferences).GetMethod("SaveTo", PrivateInstance)!.Invoke(old, new object[] { path });
        var arguments = new object[] { path, false };
        var loaded = (AppPreferences)typeof(AppPreferences).GetMethod("LoadFrom", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments)!;
        Assert((bool)property.GetValue(loaded)! && !loaded.CloseToTray && !(bool)arguments[1], "Saved ON must survive a real local file reload.");
        var legacy = Path.Combine(Path.GetDirectoryName(path)!, "legacy.json");
        File.WriteAllText(legacy, "{\"SchemaVersion\":4,\"EnabledServices\":[0],\"CloseToTray\":false,\"KeepYouTubeMusicPlaying\":true}");
        arguments = new object[] { legacy, false };
        loaded = (AppPreferences)typeof(AppPreferences).GetMethod("LoadFrom", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, arguments)!;
        Assert(!(bool)property.GetValue(loaded)! && !loaded.CloseToTray && !(bool)arguments[1]
            && loaded.EnabledServices.SequenceEqual(new[] { ServiceId.YouTube, ServiceId.Spotify, ServiceId.LinkedIn }),
            "Existing saved settings must load Spotify playback OFF without losing service choices.");
        return Task.CompletedTask;
    }

    private static Task InstagramPreferenceChecks()
    {
        using var fixture = new Fixture();
        var path = fixture.SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AppPreferences Load()
        {
            var args = new object[] { path, false };
            var result = (AppPreferences)typeof(AppPreferences).GetMethod("LoadFrom", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args)!;
            Assert(!(bool)args[1], "Valid settings must not be marked as recovered.");
            return result;
        }
        File.WriteAllText(path, """{"SchemaVersion":2,"EnabledServices":[1,4],"CloseToTray":false,"KeepSpotifyPlaying":true,"HasSeenQuickGuide":true}""");
        var migrated = Load();
        Assert(migrated.SchemaVersion == 6 && migrated.EnabledServices.SequenceEqual(new[] { ServiceId.X, ServiceId.GitHub, ServiceId.Instagram, ServiceId.HackerTube, ServiceId.Spotify, ServiceId.LinkedIn })
            && !migrated.CloseToTray && migrated.KeepSpotifyPlaying && migrated.HasSeenQuickGuide,
            "Migration must add Instagram, HackerTube, Spotify and LinkedIn once and keep previous choices.");
        typeof(AppPreferences).GetMethod("SaveTo", PrivateInstance)!.Invoke(migrated, new object[] { path });
        Assert(Load().EnabledServices.SequenceEqual(migrated.EnabledServices), "Migration must not add duplicates on reload.");
        migrated.EnabledServices = new[] { ServiceId.X };
        typeof(AppPreferences).GetMethod("SaveTo", PrivateInstance)!.Invoke(migrated, new object[] { path });
        Assert(Load().EnabledServices.SequenceEqual(new[] { ServiceId.X }), "Instagram, HackerTube, Spotify and LinkedIn OFF must stay OFF after reload.");
        File.WriteAllText(path, """{"SchemaVersion":3,"EnabledServices":[1],"HasSeenQuickGuide":true}""");
        Assert(Load().EnabledServices.SequenceEqual(new[] { ServiceId.X, ServiceId.HackerTube, ServiceId.Spotify, ServiceId.LinkedIn }),
            "Version 3 settings must gain HackerTube, Spotify and LinkedIn once and keep Instagram OFF.");
        // Version 4 saved the replaced music service as 5; hiding it must not hide Spotify.
        File.WriteAllText(path, """{"SchemaVersion":4,"EnabledServices":[1],"WheelOrder":[1,5,0,2,3,4,6,7],"HasSeenQuickGuide":true}""");
        var replaced = Load();
        Assert(replaced.EnabledServices.SequenceEqual(new[] { ServiceId.X, ServiceId.Spotify, ServiceId.LinkedIn })
            && replaced.WheelOrder[1] == ServiceId.Spotify,
            "Version 4 settings must turn Spotify on once in the replaced service's wheel place.");
        File.WriteAllText(path, """{"SchemaVersion":4,"EnabledServices":[5,1],"HasSeenQuickGuide":true}""");
        Assert(Load().EnabledServices.SequenceEqual(new[] { ServiceId.Spotify, ServiceId.X, ServiceId.LinkedIn }),
            "Version 4 settings must not add Spotify twice.");
        // Version 5 settings, as saved by v0.3.41: a hidden service and a custom order stay.
        File.WriteAllText(path, """{"SchemaVersion":5,"EnabledServices":[0,5,1,2,3,6,7],"WheelOrder":[7,4,0,2,1,6,3,5],"HasSeenQuickGuide":true}""");
        var version5 = Load();
        Assert(version5.EnabledServices.Select(id => (int)id).SequenceEqual(new[] { 0, 5, 1, 2, 3, 6, 7, 8 })
            && version5.WheelOrder.Select(id => (int)id).SequenceEqual(new[] { 7, 4, 0, 2, 1, 6, 3, 5, 8 }),
            "Version 5 settings must gain LinkedIn last on the wheel and keep the saved order and hidden GitHub.");
        File.WriteAllText(path, """{"EnabledServices":[1]}""");
        Assert(Load().EnabledServices.SequenceEqual(new[] { ServiceId.X, ServiceId.WhatsApp, ServiceId.GitHub, ServiceId.Instagram, ServiceId.HackerTube, ServiceId.Spotify, ServiceId.LinkedIn }),
            "Older settings must pass through all service migrations.");
        var freshArgs = new object[] { Path.Combine(Path.GetDirectoryName(path)!, "missing.json"), false };
        var fresh = (AppPreferences)typeof(AppPreferences).GetMethod("LoadFrom", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, freshArgs)!;
        Assert(fresh.EnabledServices.Length == 9 && fresh.EnabledServices.Contains(ServiceId.LinkedIn) && !fresh.HasSeenQuickGuide,
            "Fresh settings must enable all nine services and show the guide.");
        return Task.CompletedTask;
    }

    private static Task WheelServiceChecks()
    {
        using var fixture = new Fixture();
        var ids = Enum.GetValues<ServiceId>();
        var preferences = Get<AppPreferences>(fixture.Window, "preferences");
        var mappings = 0;
        for (var mask = 1; mask < 1 << ids.Length; mask++)
        {
            preferences.EnabledServices = ids.Where((_, index) => (mask & (1 << index)) != 0).ToArray();
            Invoke(fixture.Window, "BuildWheelGeometry");
            foreach (var service in ids)
            {
                var icon = Get<FrameworkElement>(fixture.Window, $"{service}Icon");
                Assert((icon.Visibility == Visibility.Visible) == preferences.EnabledServices.Contains(service), "Hidden services must have hidden icons.");
                if (!preferences.EnabledServices.Contains(service)) continue;
                var angle = (double)Invoke(fixture.Window, "ServiceCenterAngle", service)! * Math.PI / 180;
                var point = new Point(250 + 155 * Math.Cos(angle), 250 + 155 * Math.Sin(angle));
                Assert((ServiceId?)Invoke(fixture.Window, "ServiceFromWheelPoint", point) == service, "Each sector center must select its service.");
                Assert(icon.ReadLocalValue(Canvas.LeftProperty) != DependencyProperty.UnsetValue, "Every enabled icon needs a position.");
                mappings++;
            }
        }
        Assert(mappings == 2304, "All 511 enabled sets must be covered.");
        return Task.CompletedTask;
    }

    private static Task StartChooserChecks()
    {
        using var fixture = new Fixture();
        Get<AppPreferences>(fixture.Window, "preferences").EnabledServices = new[] { ServiceId.X, ServiceId.WhatsApp, ServiceId.Spotify };
        Set(fixture.Window, "hasInitializationStarted", false);
        Invoke(fixture.Window, "OpenStartChooser");
        var panel = Get<FrameworkElement>(fixture.Window, "StartChooserPanel");
        var tiles = Get<Panel>(fixture.Window, "StartChooserServices").Children.OfType<Button>().ToList();
        Assert(panel.Visibility == Visibility.Visible && fixture.Views.Count == 0
            && Get<ServiceId?>(fixture.Window, "activeService") is null,
            "Launch must show the chooser without opening any service.");
        Assert(tiles.Count == 9 && tiles.All(tile => (tile.Visibility == Visibility.Visible)
            == new[] { "X", "WhatsApp", "Spotify" }.Contains((string)tile.Tag)),
            "The chooser must show only enabled services.");
        // Block real view creation so the check never touches the production profile.
        Set(fixture.Window, "hasInitializationStarted", true);
        var whatsApp = tiles.Single(tile => (string)tile.Tag == "WhatsApp");
        whatsApp.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, whatsApp));
        Assert(panel.Visibility == Visibility.Collapsed && Get<ServiceId?>(fixture.Window, "startService") == ServiceId.WhatsApp,
            "A choice must close the chooser and become the first service.");
        var x = tiles.Single(tile => (string)tile.Tag == "X");
        x.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, x));
        Assert(Get<ServiceId?>(fixture.Window, "startService") == ServiceId.WhatsApp, "A later click must not change the first choice.");
        return Task.CompletedTask;
    }

    private static Task StartChooserKeyChecks()
    {
        using var fixture = new Fixture();
        Get<AppPreferences>(fixture.Window, "preferences").EnabledServices = new[] { ServiceId.X, ServiceId.WhatsApp, ServiceId.Spotify };
        Set(fixture.Window, "hasInitializationStarted", false);
        Invoke(fixture.Window, "OpenStartChooser");
        var visible = Get<Panel>(fixture.Window, "StartChooserServices").Children.OfType<Button>()
            .Where(tile => tile.Visibility == Visibility.Visible).ToList();
        Assert(visible.Select(tile => (string)tile.Tag).SequenceEqual(new[] { "Spotify", "X", "WhatsApp" })
            && visible.Select(System.Windows.Automation.AutomationProperties.GetAcceleratorKey).SequenceEqual(new[] { "1", "2", "3" }),
            "Visible tiles must be numbered 1 to 3 in Settings order.");
        Set(fixture.Window, "hasInitializationStarted", true);
        Assert(!(bool)Invoke(fixture.Window, "TryChooseStartServiceByKey", Key.D4)! && Get<ServiceId?>(fixture.Window, "startService") is null,
            "A number without a tile must do nothing.");
        Assert((bool)Invoke(fixture.Window, "TryChooseStartServiceByKey", Key.NumPad2)!
            && Get<ServiceId?>(fixture.Window, "startService") == ServiceId.X,
            "Number 2 must choose the second visible tile.");
        Assert(!(bool)Invoke(fixture.Window, "TryChooseStartServiceByKey", Key.D1)! && Get<ServiceId?>(fixture.Window, "startService") == ServiceId.X,
            "Number keys must do nothing after the chooser closes.");
        return Task.CompletedTask;
    }

    private static async Task GuideStepChecks()
    {
        using var fixture = new Fixture();
        Set(fixture.Window, "isInitializationComplete", true);
        Invoke(fixture.Window, "OpenQuickGuide", true);
        var previous = Get<Button>(fixture.Window, "QuickGuidePreviousButton");
        var next = Get<Button>(fixture.Window, "QuickGuideNextButton");
        Assert(Get<int>(fixture.Window, "quickGuideStep") == 0 && !previous.IsEnabled && (string)next.Content == "Next"
            && Get<Panel>(fixture.Window, "QuickGuideDots").Children.Count == 3,
            "The guide must open on step 1 of 3 with Back unavailable.");
        for (var step = 0; step < 5; step++) Invoke(fixture.Window, "MoveQuickGuideStep", 1);
        Assert(Get<int>(fixture.Window, "quickGuideStep") == 2 && previous.IsEnabled && (string)next.Content == "Done",
            "Right arrow must stop on the last step, which offers Done.");
        Invoke(fixture.Window, "MoveQuickGuideStep", -1);
        Assert(Get<int>(fixture.Window, "quickGuideStep") == 1
            && Get<FrameworkElement>(fixture.Window, "GuideActionsDemo").Visibility == Visibility.Visible,
            "Left arrow must return to the Settings, full screen and lyrics step.");
        Assert(Get<TextBlock>(fixture.Window, "QuickGuideStepDescription").Text.Contains("lyrics", StringComparison.Ordinal)
            && Get<FrameworkElement>(fixture.Window, "GuideLyricsDemo").IsVisible == Get<FrameworkElement>(fixture.Window, "GuideFullscreenDemo").IsVisible,
            "Step 2 must name and show the Lyrics button above Full screen.");
        await (Task)Invoke(fixture.Window, "CloseQuickGuideAsync")!;
        Assert(Get<FrameworkElement>(fixture.Window, "QuickGuidePanel").Visibility == Visibility.Collapsed
            && Get<FrameworkElement>(fixture.Window, "SettingsPanel").Visibility == Visibility.Visible,
            "Closing a replay must return to Settings.");
    }

    private static AppPreferences LoadPreferences(string path)
    {
        var args = new object[] { path, false };
        return (AppPreferences)typeof(AppPreferences).GetMethod("LoadFrom", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args)!;
    }

    private static Task WheelOrderPreferenceChecks()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"OneApp-wheel-order-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        File.WriteAllText(path, """{"SchemaVersion":3,"EnabledServices":[1,3]}""");
        Assert(LoadPreferences(path).WheelOrder.SequenceEqual(AppPreferences.DefaultWheelOrder),
            "Settings without a wheel order must keep the default order.");
        File.WriteAllText(path, """{"SchemaVersion":3,"EnabledServices":[1,3],"WheelOrder":[1,1,3,99]}""");
        Assert(LoadPreferences(path).WheelOrder.SequenceEqual(new[] { ServiceId.X, ServiceId.WhatsApp, ServiceId.Reddit,
                ServiceId.GitHub, ServiceId.YouTube, ServiceId.Spotify, ServiceId.Instagram, ServiceId.HackerTube, ServiceId.LinkedIn }),
            "A partial or invalid order must keep saved places and add missing services once.");
        var custom = new[] { ServiceId.HackerTube, ServiceId.Instagram, ServiceId.X, ServiceId.Reddit, ServiceId.GitHub, ServiceId.YouTube, ServiceId.Spotify, ServiceId.WhatsApp, ServiceId.LinkedIn };
        var saved = LoadPreferences(path);
        saved.WheelOrder = custom;
        typeof(AppPreferences).GetMethod("SaveTo", PrivateInstance)!.Invoke(saved, new object[] { path });
        Assert(LoadPreferences(path).WheelOrder.SequenceEqual(custom), "A saved custom order must survive a reload.");
        return Task.CompletedTask;
    }

    private static Task CustomWheelOrderChecks()
    {
        using var fixture = new Fixture();
        var preferences = Get<AppPreferences>(fixture.Window, "preferences");
        preferences.WheelOrder = new[] { ServiceId.X, ServiceId.WhatsApp, ServiceId.Reddit, ServiceId.GitHub, ServiceId.YouTube, ServiceId.Spotify, ServiceId.Instagram, ServiceId.HackerTube, ServiceId.LinkedIn };
        foreach (var enabled in new[]
        {
            Enum.GetValues<ServiceId>(),
            new[] { ServiceId.X, ServiceId.YouTube, ServiceId.Reddit },
            new[] { ServiceId.WhatsApp, ServiceId.Instagram },
            new[] { ServiceId.HackerTube, ServiceId.X },
        })
        {
            preferences.EnabledServices = enabled;
            Invoke(fixture.Window, "BuildWheelGeometry");
            var wheel = (ServiceId[])typeof(MainWindow).GetProperty("WheelServices", PrivateInstance)!.GetValue(fixture.Window)!;
            Assert(wheel.SequenceEqual(preferences.WheelOrder.Where(enabled.Contains)), "The wheel must follow the custom order.");
            Assert((double)Invoke(fixture.Window, "ServiceCenterAngle", wheel[0])! == -90, "The first service in the order must sit at the top.");
            foreach (var service in wheel)
            {
                var angle = (double)Invoke(fixture.Window, "ServiceCenterAngle", service)! * Math.PI / 180;
                var point = new Point(250 + 155 * Math.Cos(angle), 250 + 155 * Math.Sin(angle));
                Assert((ServiceId?)Invoke(fixture.Window, "ServiceFromWheelPoint", point) == service, "Each sector center must select its service.");
                var icon = Get<FrameworkElement>(fixture.Window, $"{service}Icon");
                Assert(Math.Abs(Canvas.GetLeft(icon) + icon.Width / 2 - point.X) < 0.5, "Each icon must sit in its own sector.");
            }
        }
        return Task.CompletedTask;
    }

    private static async Task WheelLayoutEditorChecks()
    {
        using var fixture = new Fixture();
        var preferences = Get<AppPreferences>(fixture.Window, "preferences");
        preferences.EnabledServices = Enum.GetValues<ServiceId>().Where(id => id != ServiceId.GitHub).ToArray();
        Set(fixture.Window, "isInitializationComplete", true);
        Invoke(fixture.Window, "OpenSettings");
        var reset = Get<Button>(fixture.Window, "ResetWheelLayoutButton");
        Assert(reset.IsEnabled && Get<Canvas>(fixture.Window, "WheelLayoutCanvas").Children.Count > 6,
            "The editor must show the wheel with a usable Reset button.");
        Invoke(fixture.Window, "ChooseWheelLayoutService", ServiceId.X);
        Assert(Get<ServiceId?>(fixture.Window, "wheelLayoutSelected") == ServiceId.X, "A first click must select a service.");
        Invoke(fixture.Window, "ChooseWheelLayoutService", ServiceId.Reddit);
        var swapped = new[] { ServiceId.X, ServiceId.GitHub, ServiceId.YouTube, ServiceId.Spotify, ServiceId.Reddit, ServiceId.WhatsApp, ServiceId.Instagram, ServiceId.HackerTube, ServiceId.LinkedIn };
        Assert(LoadPreferences(fixture.SettingsPath).WheelOrder.SequenceEqual(swapped)
            && Get<ServiceId?>(fixture.Window, "wheelLayoutSelected") is null
            && (double)Invoke(fixture.Window, "ServiceCenterAngle", ServiceId.X)! == -90,
            "A second click must swap, save, move X to the top of the wheel and keep hidden GitHub's place.");
        Invoke(fixture.Window, "SwapWheelServices", ServiceId.WhatsApp, ServiceId.YouTube);
        swapped = new[] { ServiceId.X, ServiceId.GitHub, ServiceId.WhatsApp, ServiceId.Spotify, ServiceId.Reddit, ServiceId.YouTube, ServiceId.Instagram, ServiceId.HackerTube, ServiceId.LinkedIn };
        Assert(LoadPreferences(fixture.SettingsPath).WheelOrder.SequenceEqual(swapped), "A drag swap must save the new order.");
        var option = Get<CheckBox>(fixture.Window, "InstagramSetting");
        Set(fixture.Window, "isLoadingSettings", true);
        option.IsChecked = false;
        Set(fixture.Window, "isLoadingSettings", false);
        Assert(await (Task<bool>)Invoke(fixture.Window, "SaveCurrentSettingsAsync", option)!
            && LoadPreferences(fixture.SettingsPath).WheelOrder.SequenceEqual(swapped),
            "Changing a service setting must keep the custom wheel order.");
        Invoke(fixture.Window, "ResetWheelLayout_Click", null!, null!);
        Assert(LoadPreferences(fixture.SettingsPath).WheelOrder.SequenceEqual(AppPreferences.DefaultWheelOrder),
            "Reset must restore and save the default order.");
    }

    // A set with one service off: GitHub hidden, all others on.
    private static readonly ServiceId[] WithoutGitHub = Enum.GetValues<ServiceId>().Where(id => id != ServiceId.GitHub).ToArray();

    private static async Task StartOrderChecks()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var path = fixture.SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Settings saved by v0.3.42 have no start order.
        File.WriteAllText(path, """{"SchemaVersion":6,"EnabledServices":[0,5,1,2,3,6,7,8],"WheelOrder":[7,4,0,2,1,6,3,5,8]}""");
        var loaded = LoadPreferences(path);
        Assert(loaded.StartOrder.SequenceEqual(AppPreferences.DefaultStartOrder) && loaded.EnabledServices.Length == 8
            && loaded.WheelOrder[0] == ServiceId.HackerTube, "Older settings must keep the known start order and every other choice.");
        File.WriteAllText(path, """{"SchemaVersion":6,"EnabledServices":[0,1],"StartOrder":[8,8,99,6]}""");
        Assert(LoadPreferences(path).StartOrder.SequenceEqual(new[] { ServiceId.LinkedIn, ServiceId.Instagram, ServiceId.YouTube, ServiceId.Spotify,
                ServiceId.X, ServiceId.Reddit, ServiceId.WhatsApp, ServiceId.GitHub, ServiceId.HackerTube }),
            "A partial or invalid order must keep saved places and add missing services once.");

        Set(window, "preferences", loaded);
        Set(window, "isInitializationComplete", true);
        window.Width = 1280;
        window.Height = 800;
        window.Show();
        Invoke(window, "OpenSettings");
        window.UpdateLayout();
        var grid = Get<Panel>(window, "StartOrderGrid");
        string[] Names() => grid.Children.OfType<Button>().Select(System.Windows.Automation.AutomationProperties.GetName).ToArray();
        Assert(Names().Length == 8 && Names()[0] == "YouTube, place 1" && Names()[7] == "LinkedIn, place 8",
            "The editor must show the enabled services with their start screen numbers.");

        // LinkedIn first, Instagram second; the others keep their order.
        Invoke(window, "ChooseStartOrderService", ServiceId.LinkedIn);
        Assert(Get<TextBlock>(window, "StartOrderHint").Text.Contains("LinkedIn"), "A chosen tile must be named in the hint.");
        Invoke(window, "ChooseStartOrderService", ServiceId.YouTube);
        window.UpdateLayout();
        // Drags Instagram (now the seventh tile) to the second place through the drag code.
        void Drag(ServiceId service, Point to)
        {
            Set(window, "startOrderPressed", (ServiceId?)service);
            Set(window, "startOrderPressPoint", new Point(5, 5));
            Invoke(window, "DragStartOrderTo", to);
        }
        var second = new Point(grid.ActualWidth * 3 / 8, 20);
        Drag(ServiceId.Instagram, second);
        Assert(LoadPreferences(path).StartOrder[1] == ServiceId.YouTube
            && Names().Contains("Instagram, place 2") && Names().Contains("YouTube, place 3"),
            "During a drag the numbers must show the result, and nothing may be saved yet.");
        Invoke(window, "DropStartOrder");
        var expected = new[] { ServiceId.LinkedIn, ServiceId.Instagram, ServiceId.YouTube, ServiceId.Spotify, ServiceId.X, ServiceId.Reddit,
            ServiceId.GitHub, ServiceId.WhatsApp, ServiceId.HackerTube };
        var saved = LoadPreferences(path);
        Assert(saved.StartOrder.SequenceEqual(expected) && saved.WheelOrder.SequenceEqual(loaded.WheelOrder),
            "The new order must be saved, keep hidden GitHub's place and leave the wheel order alone: " + string.Join(",", saved.StartOrder));
        window.UpdateLayout();
        Drag(ServiceId.LinkedIn, new Point(20, grid.ActualHeight + 200));
        Invoke(window, "DropStartOrder");
        Assert(LoadPreferences(path).StartOrder.SequenceEqual(expected), "A drop away from the tiles must change nothing.");

        var option = Get<CheckBox>(window, "RedditSetting");
        Set(window, "isLoadingSettings", true);
        option.IsChecked = false;
        Set(window, "isLoadingSettings", false);
        Assert(await (Task<bool>)Invoke(window, "SaveCurrentSettingsAsync", option)!
            && LoadPreferences(path).StartOrder.SequenceEqual(expected) && grid.Children.Count == 7,
            "Turning a service off must keep the order and remove its tile.");

        // The next launch reads the saved settings and shows this order on the start screen.
        using var next = new Fixture();
        Set(next.Window, "preferences", LoadPreferences(path));
        Set(next.Window, "hasInitializationStarted", false);
        Invoke(next.Window, "OpenStartChooser");
        var tiles = Get<Panel>(next.Window, "StartChooserServices").Children.OfType<Button>().Where(tile => tile.Visibility == Visibility.Visible).ToList();
        Assert(tiles.Select(tile => (string)tile.Tag).SequenceEqual(new[] { "LinkedIn", "Instagram", "YouTube", "Spotify", "X", "WhatsApp", "HackerTube" })
            && tiles.Select(System.Windows.Automation.AutomationProperties.GetAcceleratorKey).SequenceEqual(new[] { "1", "2", "3", "4", "5", "6", "7" }),
            "The start screen must use the saved order and number it.");
        Set(next.Window, "hasInitializationStarted", true);
        Assert((bool)Invoke(next.Window, "TryChooseStartServiceByKey", Key.D1)!
            && Get<ServiceId?>(next.Window, "startService") == ServiceId.LinkedIn, "Key 1 must open the first service in the new order.");

        Invoke(window, "ResetStartOrder_Click", null!, null!);
        Assert(LoadPreferences(path).StartOrder.SequenceEqual(AppPreferences.DefaultStartOrder), "Reset must restore and save the default order.");
    }

    private static async Task StartOrderPreview()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        window.Opacity = 1;
        window.Show();
        Set(window, "isInitializationComplete", true);
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", $"start-order-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(output);
        var card = Get<FrameworkElement>(window, "SettingsStartOrderCard");
        async Task Capture(string name)
        {
            window.UpdateLayout();
            card.BringIntoView();
            await Task.Delay(300);
            window.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(output, name));
            encoder.Save(stream);
        }
        foreach (var (width, height) in new[] { (1280, 800), (540, 460) })
            foreach (var services in new[] { WithoutGitHub, Enum.GetValues<ServiceId>() })
            {
                Get<AppPreferences>(window, "preferences").EnabledServices = services;
                window.Width = width;
                window.Height = height;
                Invoke(window, "OpenSettings");
                await Capture($"rest-{services.Length}-{width}.png");
                Assert(Get<Panel>(window, "StartOrderGrid").Children.OfType<Button>().All(tile =>
                    ((FrameworkElement)tile.Content).ActualWidth <= tile.ActualWidth - 6), "Every name must fit in its tile.");
            }
        window.Width = 1280;
        window.Height = 800;
        Get<AppPreferences>(window, "preferences").EnabledServices = WithoutGitHub;
        Invoke(window, "OpenSettings");
        Invoke(window, "ChooseStartOrderService", ServiceId.LinkedIn);
        await Capture("chosen.png");
        var grid = Get<Panel>(window, "StartOrderGrid");
        var from = new Point(grid.ActualWidth * 7 / 8, grid.ActualHeight * 3 / 4);
        Set(window, "startOrderPressed", (ServiceId?)ServiceId.LinkedIn);
        Set(window, "startOrderPressPoint", from);
        Invoke(window, "DragStartOrderTo", new Point(grid.ActualWidth / 8 + 24, grid.ActualHeight / 4 + 14));
        await Capture("dragging.png");
        Invoke(window, "DropStartOrder");
        await Capture("dropped.png");
        Console.WriteLine($"Start order preview: {output}");
    }

    private static Task WindowTitleChecks()
    {
        using var fixture = new Fixture();
        Assert(fixture.Window.Title == "One App", "Before a choice the title must be One App.");
        Set(fixture.Window, "activeService", ServiceId.Spotify);
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        Assert(fixture.Window.Title == "One App", "With a service open the title must stay One App.");
        return Task.CompletedTask;
    }

    private static async Task MouseBackChecks()
    {
        using var fixture = new Fixture();
        Set(fixture.Window, "isInitializationComplete", true);
        async Task Press(MouseButton button)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = Mouse.PreviewMouseUpEvent };
            Invoke(fixture.Window, "MainWindow_PreviewMouseUp", fixture.Window, args);
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
        Invoke(fixture.Window, "OpenSettings");
        Invoke(fixture.Window, "OpenQuickGuide", true);
        await Press(MouseButton.XButton2);
        Assert(Get<bool>(fixture.Window, "isQuickGuideOpen"), "Forward must not close the guide.");
        await Press(MouseButton.XButton1);
        Assert(!Get<bool>(fixture.Window, "isQuickGuideOpen") && Get<bool>(fixture.Window, "isSettingsOpen"),
            "Back in a replayed guide must return to Settings.");
        await Press(MouseButton.XButton1);
        Assert(!Get<bool>(fixture.Window, "isSettingsOpen")
            && Get<FrameworkElement>(fixture.Window, "SettingsPanel").Visibility == Visibility.Collapsed,
            "Back in Settings must return Home.");
    }

    private static Task ServiceLoadingChecks()
    {
        using var fixture = new Fixture();
        var overlay = Get<FrameworkElement>(fixture.Window, "ServiceLoadingOverlay");
        var text = Get<TextBlock>(fixture.Window, "ServiceLoadingText");
        Set(fixture.Window, "activeService", ServiceId.GitHub);
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        Assert(overlay.Visibility == Visibility.Visible && text.Text == "Opening GitHub\u2026",
            "A service that is still being created must show its loading screen.");
        var view = new WebView2();
        fixture.Views[ServiceId.GitHub] = view;
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        Assert(overlay.Visibility == Visibility.Visible && view.Visibility == Visibility.Hidden,
            "A created view stays hidden until its first page starts.");
        Get<HashSet<ServiceId>>(fixture.Window, "revealedServices").Add(ServiceId.GitHub);
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        Assert(overlay.Visibility == Visibility.Collapsed && view.Visibility == Visibility.Visible,
            "Once the page starts, the service replaces the loading screen.");
        Get<Dictionary<ServiceId, string>>(fixture.Window, "serviceFailures")[ServiceId.GitHub] = "failed";
        Get<HashSet<ServiceId>>(fixture.Window, "revealedServices").Clear();
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        Assert(overlay.Visibility == Visibility.Collapsed
            && Get<FrameworkElement>(fixture.Window, "ServiceFailureOverlay").Visibility == Visibility.Visible,
            "A failure must show Try again instead of the loading screen.");
        return Task.CompletedTask;
    }

    // Opens every service's public page, muted and signed out, in an off-screen window that
    // never activates. An outside script samples memory; nothing appears on the user's screen.
    private static async Task MemoryHost(string profile, int seconds)
    {
        var grid = new Grid();
        var host = new Window
        {
            Width = 1280, Height = 800, Left = -20000, Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false, Content = grid,
        };
        host.Show();
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
        var homeUrls = (Dictionary<ServiceId, string>)typeof(MainWindow).GetField("HomeUrls", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        foreach (var (service, url) in homeUrls)
        {
            var view = new WebView2();
            grid.Children.Add(view);
            await view.EnsureCoreWebView2Async(environment);
            view.CoreWebView2.IsMuted = true;
            view.CoreWebView2.Navigate(url);
            Console.WriteLine($"MEMORY opened {service}");
        }
        Console.WriteLine($"MEMORY ready pid={Environment.ProcessId}");
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        host.Close();
    }

    // Speed and memory through the app's real paths: off-screen, never active, all sound off
    // (--mute-audio), signed out, in a private profile. Run twice on one profile for a cold
    // and a warm cache. The JSON report is the baseline for later before/after comparisons.
    private static async Task PerformanceBaseline(string profile, string outputFile, string label)
    {
        var report = new Dictionary<string, object?>
        {
            ["label"] = label,
            ["date"] = DateTime.Now.ToString("s"),
            ["machine"] = $"{Environment.ProcessorCount} logical processors, "
                + $"{GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:F1} GiB RAM, {Environment.OSVersion.VersionString}",
            ["build"] = typeof(MainWindow).Assembly.GetName().Version?.ToString(),
        };
        var phase = "start";
        var lags = new List<(string Phase, double Ms)>();
        var sampling = true;
        async Task LagLoop()
        {
            // Time the UI thread could not run a 50 ms timer on time: a frozen app shows here.
            var clock = Stopwatch.StartNew();
            while (sampling)
            {
                var before = clock.Elapsed.TotalMilliseconds;
                await Task.Delay(50);
                lags.Add((phase, clock.Elapsed.TotalMilliseconds - before - 50));
            }
        }
        var lagTask = LagLoop();
        Task Rendered(Window w) => w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle).Task;

        var timer = Stopwatch.StartNew();
        using var fixture = new Fixture();
        var window = fixture.Window;
        report["window construct ms"] = timer.ElapsedMilliseconds;
        window.Width = 1280;
        window.Height = 800;
        var firstFrame = new TaskCompletionSource();
        window.ContentRendered += (_, _) => firstFrame.TrySetResult();
        timer.Restart();
        window.Show();
        await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(20));
        report["window first frame ms"] = timer.ElapsedMilliseconds;

        // The app's start path: start screen, then the engine warms while the user chooses.
        Set(window, "preferences", new AppPreferences { HasSeenQuickGuide = true });
        Set(window, "hasInitializationStarted", false);
        Invoke(window, "OpenStartChooser");
        phase = "engine start";
        timer.Restart();
        var environment = await CoreWebView2Environment.CreateAsync(null, profile, new CoreWebView2EnvironmentOptions("--mute-audio"));
        report["engine environment ms"] = timer.ElapsedMilliseconds;
        var warmView = new WebView2 { Visibility = Visibility.Hidden };
        Get<Panel>(window, "ViewHost").Children.Add(warmView);
        await warmView.EnsureCoreWebView2Async(environment);
        report["engine ready ms"] = timer.ElapsedMilliseconds;
        report["webview2 runtime"] = environment.BrowserVersionString;
        var warmType = typeof(MainWindow).GetNestedType("WarmEngine", BindingFlags.NonPublic)!;
        var warm = Activator.CreateInstance(warmType, environment, warmView)!;
        Set(window, "engineWarmup", typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(warmType).Invoke(null, new[] { warm })!);
        phase = "start screen";
        await Task.Delay(3000);
        report["memory at start screen"] = MemorySummary(await SampleProcesses(environment));
        Console.WriteLine($"PERF start: window {report["window construct ms"]} + {report["window first frame ms"]} ms, engine {report["engine ready ms"]} ms");

        const string pageTiming = """
            (() => { const n = performance.getEntriesByType('navigation')[0];
              const fcp = performance.getEntriesByType('paint').find(e => e.name === 'first-contentful-paint');
              return { state: document.readyState, firstByte: n ? Math.round(n.responseStart) : null,
                domReady: n ? Math.round(n.domContentLoadedEventEnd) : null, loaded: n ? Math.round(n.loadEventEnd) : null,
                firstPaint: fcp ? Math.round(fcp.startTime) : null, resources: performance.getEntriesByType('resource').length,
                elements: document.getElementsByTagName('*').length,
                jsHeapMb: performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1048576) : null }; })()
            """;
        var services = Enum.GetValues<ServiceId>();
        var revealed = Get<HashSet<ServiceId>>(window, "revealedServices");
        var opens = new List<Dictionary<string, object?>>();
        foreach (var service in services)
        {
            phase = "open " + service;
            timer.Restart();
            var opening = service == services[0]
                ? (Task)Invoke(window, "ChooseStartServiceAsync", service)!
                : (Task)Invoke(window, "SetActiveServiceAsync", service)!;
            while (!revealed.Contains(service))
            {
                if (timer.Elapsed > TimeSpan.FromSeconds(60)) throw new TimeoutException(service + " did not show.");
                await Task.Delay(10);
            }
            var shownMs = timer.ElapsedMilliseconds;
            await opening;
            var view = fixture.Views[service];
            var timing = "null";
            while (timer.Elapsed < TimeSpan.FromSeconds(45))
            {
                timing = await view.CoreWebView2.ExecuteScriptAsync(pageTiming);
                if (timing.Contains("\"state\":\"complete\"") && !timing.Contains("\"loaded\":0")) break;
                await Task.Delay(200);
            }
            var completeMs = timer.ElapsedMilliseconds;
            await Task.Delay(4000);
            var memory = MemorySummary(await SampleProcesses(environment));
            opens.Add(new Dictionary<string, object?>
            {
                ["service"] = service.ToString(),
                ["choice to page shown ms"] = shownMs,
                ["choice to load complete ms"] = completeMs,
                ["page"] = System.Text.Json.JsonDocument.Parse(timing).RootElement.Clone(),
                ["address host"] = view.Source?.Host,
                ["memory after"] = memory,
            });
            Console.WriteLine($"PERF open {service}: shown {shownMs} ms, complete {completeMs} ms, page {timing}, "
                + $"total private {memory["private working set MB"]} MB in {memory["processes"]} processes");
        }
        report["opening services"] = opens;

        phase = "settle";
        await Task.Delay(20000);
        report["memory all 8 open"] = MemorySummary(await SampleProcesses(environment));

        // Switching between services that are already open, as the wheel does. Each target
        // was hidden for longer than the trim delay, so this also times a return from Low.
        phase = "switch";
        var switches = new List<double>();
        var switchByService = services.ToDictionary(s => s.ToString(), _ => new List<double>());
        for (var round = 0; round < 3; round++)
            foreach (var service in services)
            {
                if (Get<ServiceId?>(window, "activeService") == service) continue;
                var watch = Stopwatch.StartNew();
                await (Task)Invoke(window, "SetActiveServiceAsync", service)!;
                await Rendered(window);
                switches.Add(watch.Elapsed.TotalMilliseconds);
                switchByService[service.ToString()].Add(watch.Elapsed.TotalMilliseconds);
                await Task.Delay(1000);
            }
        report["switch ms"] = Stats(switches);
        report["switch ms median by service"] = switchByService.ToDictionary(p => p.Key, p => Stats(p.Value)["median"]);
        var pauses = new List<double>();
        var pause = typeof(MainWindow).GetMethod("PauseMediaAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var view in fixture.Views.Values)
        {
            var watch = Stopwatch.StartNew();
            await (Task<bool>)pause.Invoke(null, new object[] { view })!;
            pauses.Add(watch.Elapsed.TotalMilliseconds);
        }
        report["pause one service ms"] = Stats(pauses);
        Console.WriteLine($"PERF switch {Json(report["switch ms"])}; pause {Json(report["pause one service ms"])}");

        phase = "settings";
        var settingsOpen = new List<double>();
        var settingsClose = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            Invoke(window, "OpenSettings");
            await Rendered(window);
            settingsOpen.Add(watch.Elapsed.TotalMilliseconds);
            await Task.Delay(1000);
            watch.Restart();
            await (Task)Invoke(window, "CloseSettingsAsync")!;
            await Rendered(window);
            settingsClose.Add(watch.Elapsed.TotalMilliseconds);
            await Task.Delay(1000);
        }
        report["settings open ms"] = Stats(settingsOpen);
        report["settings close ms"] = Stats(settingsClose);

        // Idle: all services open, one shown, nobody touching it.
        phase = "idle";
        var idleSamples = new List<Dictionary<string, object?>>();
        var before = await SampleProcesses(environment);
        var idleClock = Stopwatch.StartNew();
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(5000);
            idleSamples.Add(MemorySummary(await SampleProcesses(environment)));
        }
        var after = await SampleProcesses(environment);
        report["idle 60 s"] = new Dictionary<string, object?>
        {
            ["shown service"] = Get<ServiceId?>(window, "activeService")?.ToString(),
            ["cpu percent of whole PC"] = Math.Round(CpuSeconds(before, after) / idleClock.Elapsed.TotalSeconds / Environment.ProcessorCount * 100, 2),
            ["host cpu percent of whole PC"] = Math.Round(CpuSeconds(before.Where(p => p.Kind == "Host").ToList(), after.Where(p => p.Kind == "Host").ToList())
                / idleClock.Elapsed.TotalSeconds / Environment.ProcessorCount * 100, 2),
            ["private working set MB min"] = idleSamples.Min(m => (double)m["private working set MB"]!),
            ["private working set MB max"] = idleSamples.Max(m => (double)m["private working set MB"]!),
            ["end"] = idleSamples[^1],
        };
        Console.WriteLine($"PERF idle {Json(report["idle 60 s"])}");

        report["memory levels at idle end"] = fixture.Views.ToDictionary(p => p.Key.ToString(), p => p.Value.CoreWebView2.MemoryUsageTargetLevel.ToString());

        sampling = false;
        await lagTask;
        report["ui thread delay ms by phase"] = lags.GroupBy(l => l.Phase)
            .ToDictionary(g => g.Key, g => Stats(g.Select(l => Math.Max(0, l.Ms)).ToList()));
        report["ui thread delays over 100 ms"] = lags.Count(l => l.Ms > 100);
        report["ui thread longest delay ms"] = Math.Round(lags.Max(l => l.Ms));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputFile))!);
        File.WriteAllText(outputFile, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PERF report: {outputFile}");
    }

    private static async Task WheelGlassCropChecks()
    {
        // A 400 x 200 JPEG standing in for a page capture of a 400 x 200 DIP window.
        var pixels = new byte[400 * 200 * 4];
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 40; pixels[i + 1] = 120; pixels[i + 2] = 200; pixels[i + 3] = 255; }
        var page = System.Windows.Media.Imaging.BitmapSource.Create(400, 200, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 400 * 4);
        var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(page));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        var crop = typeof(MainWindow).GetMethod("CropWheelGlass", BindingFlags.Static | BindingFlags.NonPublic)!;
        var uiThread = Environment.CurrentManagedThreadId;
        var workerThread = 0;
        var glass = await Task.Run(() =>
        {
            workerThread = Environment.CurrentManagedThreadId;
            return (System.Windows.Media.Imaging.BitmapSource)crop.Invoke(null, new object[] { stream, 120.0, 400.0, 200.0 })!;
        });
        Assert(workerThread != uiThread && glass.IsFrozen && glass.PixelWidth == 120 && glass.PixelHeight == 120,
            $"The centred crop must be made off the UI thread and be usable on it; got {glass.PixelWidth}x{glass.PixelHeight}.");
        var tooLarge = await Task.Run(() => (System.Windows.Media.Imaging.BitmapSource)crop.Invoke(null, new object[] { stream, 900.0, 400.0, 200.0 })!);
        Assert(tooLarge.PixelWidth == 400 && tooLarge.PixelHeight == 200, "A crop larger than the page must stay inside it.");
        new Image { Source = glass }.Measure(new Size(120, 120));
    }

    // Times the wheel's page capture and decode in PNG and JPEG on a real page, off-screen
    // and muted, and saves blurred crops of both so their look can be compared.
    private static async Task GlassTiming(string profile, string outputFolder)
    {
        Directory.CreateDirectory(outputFolder);
        var grid = new Grid();
        var host = new Window
        {
            Width = 1920, Height = 1080, Left = -20000, Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false, Content = grid,
        };
        host.Show();
        var environment = await CoreWebView2Environment.CreateAsync(null, profile, new CoreWebView2EnvironmentOptions("--mute-audio"));
        var view = new WebView2();
        grid.Children.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        view.CoreWebView2.IsMuted = true;
        foreach (var url in new[] { "https://www.youtube.com/", "https://github.com/" })
        {
            var loaded = new TaskCompletionSource();
            void Done(object? _, CoreWebView2NavigationCompletedEventArgs __) => loaded.TrySetResult();
            view.CoreWebView2.NavigationCompleted += Done;
            view.CoreWebView2.Navigate(url);
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(45));
            view.CoreWebView2.NavigationCompleted -= Done;
            await Task.Delay(4000);
            foreach (var format in new[] { CoreWebView2CapturePreviewImageFormat.Png, CoreWebView2CapturePreviewImageFormat.Jpeg })
            {
                var capture = new List<double>(); var decode = new List<double>(); var bytes = 0L;
                System.Windows.Media.Imaging.BitmapSource? last = null;
                for (var i = 0; i < 10; i++)
                {
                    var watch = Stopwatch.StartNew();
                    using var stream = new MemoryStream();
                    await view.CoreWebView2.CapturePreviewAsync(format, stream);
                    capture.Add(watch.Elapsed.TotalMilliseconds);
                    bytes = stream.Length;
                    stream.Position = 0;
                    watch.Restart();
                    var image = new System.Windows.Media.Imaging.BitmapImage();
                    image.BeginInit();
                    image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    decode.Add(watch.Elapsed.TotalMilliseconds);
                    last = image;
                    await Task.Delay(200);
                }
                Console.WriteLine($"GLASS {new Uri(url).Host} {format}: {last!.PixelWidth}x{last.PixelHeight}, {bytes / 1024} KB, capture {Json(Stats(capture))}, UI-thread decode {Json(Stats(decode))}");
                // The wheel's look: a centred 496-unit crop, blurred 22, at 0.9 opacity on dark.
                var crop = new System.Windows.Media.Imaging.CroppedBitmap(last, new Int32Rect((last.PixelWidth - 496) / 2, (last.PixelHeight - 496) / 2, 496, 496));
                var sample = new Grid { Width = 496, Height = 496, Background = System.Windows.Media.Brushes.Black };
                sample.Children.Add(new Image { Source = crop, Opacity = 0.9, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 22 } });
                sample.Measure(new Size(496, 496)); sample.Arrange(new Rect(0, 0, 496, 496)); sample.UpdateLayout();
                var render = new System.Windows.Media.Imaging.RenderTargetBitmap(496, 496, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                render.Render(sample);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(render));
                using var file = File.Create(Path.Combine(outputFolder, $"glass-{new Uri(url).Host}-{format}.png"));
                encoder.Save(file);
            }
        }
        view.Dispose();
        host.Close();
    }

    private static string Json(object? value) => System.Text.Json.JsonSerializer.Serialize(value);

    private static Dictionary<string, double> Stats(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        double At(double q) => sorted.Count == 0 ? 0 : Math.Round(sorted[(int)Math.Min(sorted.Count - 1, Math.Ceiling(q * sorted.Count) - 1 < 0 ? 0 : Math.Ceiling(q * sorted.Count) - 1)], 1);
        return new Dictionary<string, double>
        {
            ["count"] = sorted.Count, ["median"] = At(0.5), ["p95"] = At(0.95),
            ["max"] = sorted.Count == 0 ? 0 : Math.Round(sorted[^1], 1),
        };
    }

    private sealed record ProcessSample(int Pid, string Kind, string Label, double PrivateWorkingSetMb, double CommitMb, double WorkingSetMb, double CpuSeconds);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx2
    {
        public uint cb, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage,
            PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCountersEx2 counters, uint size);

    // Private working set is what Task Manager shows as Memory; it does not count shared pages twice.
    private static async Task<List<ProcessSample>> SampleProcesses(CoreWebView2Environment environment)
    {
        var labels = new Dictionary<int, string>();
        try
        {
            foreach (var info in await environment.GetProcessExtendedInfosAsync())
                labels[info.ProcessInfo.ProcessId] = string.Join(" ", info.AssociatedFrameInfos
                    .Select(f => Uri.TryCreate(f.Source, UriKind.Absolute, out var uri) ? uri.Host : "")
                    .Where(h => h.Length > 0).Distinct().Take(4));
        }
        catch (Exception) { }
        var entries = new List<(int Pid, string Kind)> { (Environment.ProcessId, "Host") };
        entries.AddRange(environment.GetProcessInfos().Select(p => (p.ProcessId, p.Kind.ToString())));
        var samples = new List<ProcessSample>();
        foreach (var (pid, kind) in entries)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                var counters = new ProcessMemoryCountersEx2 { cb = (uint)Marshal.SizeOf<ProcessMemoryCountersEx2>() };
                if (!GetProcessMemoryInfo(process.Handle, ref counters, counters.cb)) continue;
                static double Mb(nuint bytes) => Math.Round(bytes / 1048576.0, 1);
                samples.Add(new ProcessSample(pid, kind, labels.GetValueOrDefault(pid, ""), Mb(counters.PrivateWorkingSetSize),
                    Mb(counters.PrivateUsage), Mb(counters.WorkingSetSize), process.TotalProcessorTime.TotalSeconds));
            }
            catch (Exception) { }
        }
        return samples;
    }

    private static double CpuSeconds(List<ProcessSample> before, List<ProcessSample> after) =>
        after.Sum(a => a.CpuSeconds - (before.FirstOrDefault(b => b.Pid == a.Pid)?.CpuSeconds ?? 0));

    private static Dictionary<string, object?> MemorySummary(List<ProcessSample> samples) => new()
    {
        ["processes"] = samples.Count,
        ["private working set MB"] = Math.Round(samples.Sum(p => p.PrivateWorkingSetMb), 1),
        ["private commit MB"] = Math.Round(samples.Sum(p => p.CommitMb), 1),
        ["working set MB (shared pages counted again)"] = Math.Round(samples.Sum(p => p.WorkingSetMb), 1),
        ["host private working set MB"] = samples.Where(p => p.Kind == "Host").Sum(p => p.PrivateWorkingSetMb),
        ["host managed heap MB"] = Math.Round(GC.GetTotalMemory(false) / 1048576.0, 1),
        ["by kind private working set MB"] = samples.GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => Math.Round(g.Sum(p => p.PrivateWorkingSetMb), 1)),
        ["page processes"] = samples.Where(p => p.Kind == "Renderer")
            .OrderByDescending(p => p.PrivateWorkingSetMb).Select(p => $"{p.PrivateWorkingSetMb} MB {p.Label}").ToList(),
    };

    // Times engine start in a private profile: the delay the start-screen warmup hides.
    private static async Task EngineTiming(string profile)
    {
        var host = new Window
        {
            Width = 400, Height = 300, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false, Content = new Grid(),
        };
        host.Show();
        var timer = Stopwatch.StartNew();
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
        var environmentMs = timer.ElapsedMilliseconds;
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        var engineMs = timer.ElapsedMilliseconds;
        var loaded = new TaskCompletionSource();
        view.CoreWebView2.DOMContentLoaded += (_, _) => loaded.TrySetResult();
        view.CoreWebView2.NavigateToString("<p>Local timing page</p>");
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Console.WriteLine($"ENGINE environment={environmentMs} ms, engine ready={engineMs} ms, local page={timer.ElapsedMilliseconds} ms");
        view.Dispose();
        host.Close();
    }

    private static Task SwitcherPointerChecks()
    {
        using var fixture = new Fixture();
        Set(fixture.Window, "switcherPointerStart", new Point(400, 300));
        Set(fixture.Window, "hasSwitcherPointerMoved", false);
        bool Move(double x, double y) => (bool)Invoke(fixture.Window, "RegisterSwitcherPointerMove", new Point(x, y))!;
        Assert(!Move(400, 300) && !Move(401.5, 301), "A pointer resting where the wheel opened must not select.");
        Assert(Move(404, 300) && Move(400, 300), "Once the pointer moves, selection follows it for the rest of that wheel.");
        Assert(typeof(MainWindow).GetMethod("QuickSwitchTarget", PrivateInstance) is null
            && typeof(MainWindow).GetField("previousService", PrivateInstance) is null,
            "The quick tap return was removed on purpose.");
        return Task.CompletedTask;
    }

    private static async Task OnDemandLoadingChecks(CoreWebView2Environment environment)
    {
        using var fixture = new Fixture();
        fixture.Window.Left = -10000;
        fixture.Window.Top = -10000;
        fixture.Window.ShowActivated = false;
        fixture.Window.ShowInTaskbar = false;
        fixture.Window.Show();
        var homeUrls = (Dictionary<ServiceId, string>)typeof(MainWindow).GetField("HomeUrls", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var original = new Dictionary<ServiceId, string>(homeUrls);
        // Local pages only; the check never contacts the real services.
        foreach (var service in original.Keys) homeUrls[service] = $"data:text/html,<p>Local {service} test</p>";
        try
        {
            Set(fixture.Window, "webEnvironment", environment);
            Set(fixture.Window, "isInitializationComplete", true);
            async Task Switch(ServiceId service) => await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", service)!;
            await Switch(ServiceId.GitHub);
            var revealed = Get<HashSet<ServiceId>>(fixture.Window, "revealedServices");
            await WaitUntil(() => revealed.Contains(ServiceId.GitHub));
            Assert(fixture.Views.Keys.SequenceEqual(new[] { ServiceId.GitHub }) && fixture.Views[ServiceId.GitHub].Visibility == Visibility.Visible
                && Get<FrameworkElement>(fixture.Window, "ServiceLoadingOverlay").Visibility == Visibility.Collapsed,
                "Only the opened service may load, and it must show once its page starts.");
            await Switch(ServiceId.X);
            var gitHub = fixture.Views[ServiceId.GitHub];
            Assert(fixture.Views.Count == 2 && gitHub.Visibility == Visibility.Hidden && gitHub.CoreWebView2.IsMuted,
                "The first visit must load X and hide and mute GitHub.");
            await Switch(ServiceId.GitHub);
            Assert(ReferenceEquals(fixture.Views[ServiceId.GitHub], gitHub), "A return must reuse the loaded view.");
            var reddit = (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.Reddit)!;
            var youTube = (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.YouTube)!;
            await Task.WhenAll(reddit, youTube);
            await WaitUntil(() => revealed.Contains(ServiceId.YouTube));
            Assert(Get<ServiceId?>(fixture.Window, "activeService") == ServiceId.YouTube
                && fixture.Views[ServiceId.Reddit].Visibility == Visibility.Hidden
                && fixture.Views[ServiceId.YouTube].Visibility == Visibility.Visible
                && Get<Dictionary<ServiceId, Task<WebView2?>>>(fixture.Window, "pendingViews").Count == 0,
                "A switch during loading must show only the latest choice.");
        }
        finally
        {
            foreach (var (service, url) in original) homeUrls[service] = url;
        }
    }

    private static async Task MemoryRetrimChecks(CoreWebView2Environment environment)
    {
        var intervalField = typeof(MainWindow).GetField("MemoryRetrimInterval", BindingFlags.Static | BindingFlags.NonPublic)!;
        var interval = (TimeSpan)intervalField.GetValue(null)!;
        Assert(interval >= TimeSpan.FromMinutes(1) && interval <= TimeSpan.FromMinutes(10), "Trimming again must not run too often or too rarely.");
        var homeUrls = (Dictionary<ServiceId, string>)typeof(MainWindow).GetField("HomeUrls", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var original = new Dictionary<ServiceId, string>(homeUrls);
        var shortInterval = TimeSpan.FromSeconds(3);
        intervalField.SetValue(null, shortInterval);
        // Local pages only. The GitHub stand-in holds 300 MB that a script can touch again while hidden.
        foreach (var service in original.Keys) homeUrls[service] = $"data:text/html,<p>Local {service} test</p>";
        homeUrls[ServiceId.GitHub] = "data:text/html,<p>retrim-test</p><script>window.blocks=[];for(let i=0;i<300;i++){const b=new Uint8Array(1<<20);b.fill(1);blocks.push(b)}</script>";
        try
        {
            using var fixture = new Fixture();
            fixture.Window.Show();
            Set(fixture.Window, "webEnvironment", environment);
            Set(fixture.Window, "isInitializationComplete", true);
            var revealed = Get<HashSet<ServiceId>>(fixture.Window, "revealedServices");
            async Task Open(ServiceId service)
            {
                await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", service)!;
                await WaitUntil(() => revealed.Contains(service));
            }
            async Task<double> PageMemory()
            {
                foreach (var info in await environment.GetProcessExtendedInfosAsync())
                    if (info.AssociatedFrameInfos.Any(f => f.Source.Contains("retrim-test")))
                        return (await SampleProcesses(environment)).First(p => p.Pid == info.ProcessInfo.ProcessId).PrivateWorkingSetMb;
                return -1;
            }
            var delay = (TimeSpan)typeof(MainWindow).GetField("MemoryTrimDelay", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

            await Open(ServiceId.GitHub);
            for (var i = 0; i < 100 && await PageMemory() <= 250; i++) await Task.Delay(100);
            await Open(ServiceId.X);
            await Task.Delay(delay + TimeSpan.FromSeconds(1));
            await AllowLateTimer(async () => await PageMemory() is >= 0 and < 60);
            var trimmed = await PageMemory();
            Assert(trimmed is >= 0 and < 60, $"The hidden page must be trimmed first ({trimmed} MB).");
            // As a hidden page's garbage collection does: the page touches its memory again.
            await fixture.Views[ServiceId.GitHub].CoreWebView2.ExecuteScriptAsync("for (const b of blocks) b.fill(2); 1");
            var back = await PageMemory();
            Assert(back > 250, $"The test page must take its memory back ({back} MB).");
            await Task.Delay(shortInterval + TimeSpan.FromSeconds(2));
            await AllowLateTimer(async () => await PageMemory() is >= 0 and < 60);
            var again = await PageMemory();
            Assert(again is >= 0 and < 60, $"The hidden page must be trimmed again ({again} MB).");
            Assert(fixture.Views[ServiceId.GitHub].CoreWebView2.MemoryUsageTargetLevel == CoreWebView2MemoryUsageTargetLevel.Low,
                "The hidden page must stay Low after it is trimmed again.");
            await Open(ServiceId.GitHub);
            await Task.Delay(shortInterval + TimeSpan.FromSeconds(1));
            Assert(fixture.Views[ServiceId.GitHub].CoreWebView2.MemoryUsageTargetLevel == CoreWebView2MemoryUsageTargetLevel.Normal,
                "The shown service must never be trimmed again.");
        }
        finally
        {
            intervalField.SetValue(null, interval);
            foreach (var (service, url) in original) homeUrls[service] = url;
        }
    }

    private static async Task MemoryLevelChecks(CoreWebView2Environment environment)
    {
        using var fixture = new Fixture();
        fixture.Window.Show();
        var homeUrls = (Dictionary<ServiceId, string>)typeof(MainWindow).GetField("HomeUrls", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var original = new Dictionary<ServiceId, string>(homeUrls);
        // Local pages only; the check never contacts the real services.
        foreach (var service in original.Keys) homeUrls[service] = $"data:text/html,<p>Local {service} test</p>";
        try
        {
            Set(fixture.Window, "webEnvironment", environment);
            Set(fixture.Window, "isInitializationComplete", true);
            Set(fixture.Window, "preferences", new AppPreferences { HasSeenQuickGuide = true, KeepSpotifyPlaying = true });
            var revealed = Get<HashSet<ServiceId>>(fixture.Window, "revealedServices");
            async Task Open(ServiceId service)
            {
                await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", service)!;
                await WaitUntil(() => revealed.Contains(service));
            }
            CoreWebView2MemoryUsageTargetLevel Level(ServiceId service) => fixture.Views[service].CoreWebView2.MemoryUsageTargetLevel;
            var delay = (TimeSpan)typeof(MainWindow).GetField("MemoryTrimDelay", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            Assert(delay >= TimeSpan.FromSeconds(2) && delay <= TimeSpan.FromSeconds(30), "The trim delay must be short but not instant.");

            await Open(ServiceId.GitHub);
            await Open(ServiceId.X);
            Assert(Level(ServiceId.GitHub) == CoreWebView2MemoryUsageTargetLevel.Normal,
                "A service just passed must not be trimmed before the delay.");
            await Task.Delay(delay + TimeSpan.FromSeconds(1));
            await AllowLateTimer(() => Task.FromResult(Level(ServiceId.GitHub) == CoreWebView2MemoryUsageTargetLevel.Low));
            Assert(Level(ServiceId.GitHub) == CoreWebView2MemoryUsageTargetLevel.Low && Level(ServiceId.X) == CoreWebView2MemoryUsageTargetLevel.Normal,
                "After the delay the hidden service must be Low and the shown one Normal.");
            await Open(ServiceId.GitHub);
            Assert(Level(ServiceId.GitHub) == CoreWebView2MemoryUsageTargetLevel.Normal,
                "A service must get full memory back as soon as it is shown.");

            // A first visit left before it finishes loading is trimmed once it exists.
            var leftEarly = (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.Reddit)!;
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.GitHub)!;
            await leftEarly;
            await WaitUntil(() => fixture.Views.ContainsKey(ServiceId.Reddit));
            await Task.Delay(delay + TimeSpan.FromSeconds(1));
            await AllowLateTimer(() => Task.FromResult(Level(ServiceId.Reddit) == CoreWebView2MemoryUsageTargetLevel.Low));
            Assert(Level(ServiceId.Reddit) == CoreWebView2MemoryUsageTargetLevel.Low && Level(ServiceId.GitHub) == CoreWebView2MemoryUsageTargetLevel.Normal,
                "A service left while it was still loading must be trimmed too.");

            // Spotify that may keep playing behind another service keeps its memory.
            await Open(ServiceId.Spotify);
            Set(fixture.Window, "musicCanContinue", true);
            await Open(ServiceId.GitHub);
            await Task.Delay(delay + TimeSpan.FromSeconds(1));
            await AllowLateTimer(() => Task.FromResult(Level(ServiceId.X) == CoreWebView2MemoryUsageTargetLevel.Low));
            Assert(Level(ServiceId.Spotify) == CoreWebView2MemoryUsageTargetLevel.Normal && Level(ServiceId.X) == CoreWebView2MemoryUsageTargetLevel.Low,
                "Spotify that may keep playing must keep its memory.");
            Invoke(fixture.Window, "StopMusicContinuation");
            await Task.Delay(delay + TimeSpan.FromSeconds(1));
            await AllowLateTimer(() => Task.FromResult(Level(ServiceId.Spotify) == CoreWebView2MemoryUsageTargetLevel.Low));
            Assert(Level(ServiceId.Spotify) == CoreWebView2MemoryUsageTargetLevel.Low, "Stopped music must give its memory back.");

            // Settings keeps the service the user returns to; the tray gives back everything.
            Invoke(fixture.Window, "OpenSettings");
            await Task.Delay(delay + TimeSpan.FromSeconds(1));
            Assert(Level(ServiceId.GitHub) == CoreWebView2MemoryUsageTargetLevel.Normal, "Settings must keep the service it returns to.");
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
            Invoke(fixture.Window, "HideToTray");
            await Task.Delay(delay + TimeSpan.FromSeconds(1));
            await AllowLateTimer(() => Task.FromResult(fixture.Views.Values.All(v => v.CoreWebView2.MemoryUsageTargetLevel == CoreWebView2MemoryUsageTargetLevel.Low)));
            Assert(fixture.Views.Values.All(v => v.CoreWebView2.MemoryUsageTargetLevel == CoreWebView2MemoryUsageTargetLevel.Low),
                "In the tray every service must give its memory back.");
            // RestoreFromTray would activate the test window; set its state change directly.
            Set(fixture.Window, "isHiddenToTray", false);
            Invoke(fixture.Window, "UpdateMemoryLevels");
            Assert(Level(ServiceId.GitHub) == CoreWebView2MemoryUsageTargetLevel.Normal, "Back from the tray the shown service must get full memory at once.");
            Assert(new[] { "RestoreFromTray", "UpdateActiveServicePresentation", "StopMusicContinuation", "CreateServiceViewAsync" }
                .All(name => CallsMethod(name, "UpdateMemoryLevels")), "Tray, presentation and music changes must update memory levels.");
        }
        finally
        {
            foreach (var (service, url) in original) homeUrls[service] = url;
        }
    }

    // True when the named MainWindow method calls the other private method, read from its IL.
    private static bool CallsMethod(string caller, string callee)
    {
        var target = typeof(MainWindow).GetMethod(callee, PrivateInstance)!.MetadataToken;
        var method = typeof(MainWindow).GetMethod(caller, PrivateInstance)!;
        var body = method.GetMethodBody()!.GetILAsByteArray()!;
        // Async void methods keep their body in a state machine.
        var stateMachine = method.GetCustomAttribute<System.Runtime.CompilerServices.AsyncStateMachineAttribute>()?.StateMachineType;
        if (stateMachine is not null)
            body = stateMachine.GetMethod("MoveNext", PrivateInstance)!.GetMethodBody()!.GetILAsByteArray()!;
        for (var i = 0; i + 4 < body.Length; i++)
            if (body[i] is 0x28 or 0x6F && BitConverter.ToInt32(body, i + 1) == target) return true;
        return false;
    }

    private static Task PopupTargetChecks()
    {
        var classify = typeof(MainWindow).GetMethod("ClassifyPopup", BindingFlags.Static | BindingFlags.NonPublic)!;
        string Target(ServiceId service, string? uri) => classify.Invoke(null, new object?[] { service, uri })!.ToString()!;
        var expected = new (ServiceId Service, string? Uri, string Target)[]
        {
            (ServiceId.X, null, "Panel"),
            (ServiceId.X, "about:blank", "Panel"),
            (ServiceId.X, "https://accounts.google.com/o/oauth2/auth?x=1", "Panel"),
            (ServiceId.X, "https://appleid.apple.com/auth/authorize", "Panel"),
            (ServiceId.X, "https://twitter.com/i/flow/login", "Panel"),
            (ServiceId.Reddit, "https://www.reddit.com/r/test/comments/1/", "Panel"),
            (ServiceId.Instagram, "https://www.facebook.com/login", "Panel"),
            (ServiceId.GitHub, "https://gist.github.com/x", "Panel"),
            (ServiceId.HackerTube, "https://hackertube.org/watch/x", "Panel"),
            (ServiceId.HackerTube, "https://www.youtube.com/watch?v=1", "Browser"),
            (ServiceId.HackerTube, "https://news.ycombinator.com/item?id=1", "Browser"),
            (ServiceId.LinkedIn, "https://www.linkedin.com/in/someone/", "Panel"),
            (ServiceId.LinkedIn, "https://accounts.google.com/o/oauth2/auth?x=1", "Panel"),
            (ServiceId.LinkedIn, "https://login.microsoftonline.com/common/oauth2/v2.0/authorize?x=1", "Panel"),
            (ServiceId.LinkedIn, "https://login.live.com/oauth20_authorize.srf", "Panel"),
            (ServiceId.LinkedIn, "https://www.linkedin.com/safety/go?url=https%3A%2F%2Fexample.com", "Browser"),
            (ServiceId.LinkedIn, "https://www.linkedin.com/redir/redirect?url=https%3A%2F%2Fexample.com", "Browser"),
            (ServiceId.LinkedIn, "https://lnkd.in/abc", "Browser"),
            (ServiceId.LinkedIn, "https://notlinkedin.com/", "Browser"),
            (ServiceId.GitHub, "https://login.microsoftonline.com/common/oauth2/v2.0/authorize?x=1", "Browser"),
            (ServiceId.Spotify, "https://accounts.spotify.com/en/login", "Panel"),
            (ServiceId.Spotify, "https://accounts.google.com/o/oauth2/auth?x=1", "Panel"),
            (ServiceId.Spotify, "https://music.youtube.com/", "Browser"),
            (ServiceId.GitHub, "https://example.com/", "Browser"),
            (ServiceId.Reddit, "https://www.youtube.com/watch?v=1", "Browser"),
            (ServiceId.X, "https://notx.com/", "Browser"),
            (ServiceId.X, "https://x.com.evil.example/", "Browser"),
            (ServiceId.YouTube, "https://www.youtube.com/redirect?event=video_description&q=https%3A%2F%2Fexample.com", "Browser"),
            (ServiceId.YouTube, "https://www.youtube.com/watch?v=1", "Panel"),
            (ServiceId.Instagram, "https://l.instagram.com/?u=https%3A%2F%2Fexample.com", "Browser"),
            (ServiceId.Instagram, "https://l.facebook.com/l.php?u=https%3A%2F%2Fexample.com", "Browser"),
            (ServiceId.Reddit, "https://out.reddit.com/t3_1?url=https%3A%2F%2Fexample.com", "Browser"),
            (ServiceId.YouTube, "javascript:alert(1)", "Blocked"),
            (ServiceId.YouTube, "file:///C:/Windows/win.ini", "Blocked"),
            (ServiceId.YouTube, "not a url", "Blocked"),
        };
        foreach (var (service, uri, target) in expected)
        {
            var actual = Target(service, uri);
            Assert(actual == target, $"{service} popup to '{uri}' should go to {target}, not {actual}.");
        }
        return Task.CompletedTask;
    }

    private static async Task PopupPanelChecks(CoreWebView2Environment environment)
    {
        using var fixture = new Fixture();
        fixture.Window.Show();
        var homeUrls = (Dictionary<ServiceId, string>)typeof(MainWindow).GetField("HomeUrls", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var original = new Dictionary<ServiceId, string>(homeUrls);
        // Local pages only; the check never contacts the real services or opens a browser.
        foreach (var service in original.Keys) homeUrls[service] = $"data:text/html,<p>Local {service} test</p>";
        try
        {
            Set(fixture.Window, "webEnvironment", environment);
            Set(fixture.Window, "isInitializationComplete", true);
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.GitHub)!;
            var revealed = Get<HashSet<ServiceId>>(fixture.Window, "revealedServices");
            await WaitUntil(() => revealed.Contains(ServiceId.GitHub));
            var service = fixture.Views[ServiceId.GitHub];
            var panel = Get<FrameworkElement>(fixture.Window, "PopupPanel");
            WebView2? Popup() => Get<WebView2?>(fixture.Window, "popupView");

            await service.CoreWebView2.ExecuteScriptAsync("window.open('', '_blank');");
            await WaitUntil(() => Popup() is not null);
            var popup = Popup()!;
            Assert(panel.Visibility == Visibility.Visible && popup.Visibility == Visibility.Visible
                && service.Visibility == Visibility.Hidden,
                "The popup panel must replace its service on screen.");
            Assert(await popup.CoreWebView2.ExecuteScriptAsync("window.opener !== null") == "true",
                "The popup must keep its link to the page that opened it, as sign-in needs.");

            await popup.CoreWebView2.ExecuteScriptAsync("window.close();");
            await WaitUntil(() => Popup() is null);
            await Task.Delay(500);
            Console.WriteLine($"After the popup closed itself: window visible={fixture.Window.IsVisible}, hidden to tray={Get<bool>(fixture.Window, "isHiddenToTray")}");
            Assert(panel.Visibility == Visibility.Collapsed && service.Visibility == Visibility.Visible,
                "When the page closes itself, the service must show again.");
            Assert(fixture.Window.IsVisible && !Get<bool>(fixture.Window, "isHiddenToTray"),
                "When the page closes itself, One App must stay open on screen.");
            Assert((bool)typeof(MainWindow).GetMethod("DetachParentWindowClose", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { service })!, "The WebView2 control's own window-close handler must be found and removed.");
            await service.CoreWebView2.ExecuteScriptAsync("window.close();");
            await Task.Delay(500);
            Assert(fixture.Window.IsVisible && !Get<bool>(fixture.Window, "isHiddenToTray") && service.Visibility == Visibility.Visible,
                "A service page that calls window.close() must not close One App.");

            await service.CoreWebView2.ExecuteScriptAsync("window.open('', '_blank');");
            await WaitUntil(() => Popup() is not null);
            Invoke(fixture.Window, "OpenSettings");
            Assert(panel.Visibility == Visibility.Collapsed && Popup()!.Visibility == Visibility.Hidden,
                "Settings must hide the popup panel.");
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
            Assert(panel.Visibility == Visibility.Visible && service.Visibility == Visibility.Hidden,
                "Home must return to the open popup.");

            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
            Assert(Popup() is null && panel.Visibility == Visibility.Collapsed,
                "Switching to another service must close the popup.");
        }
        finally
        {
            foreach (var (service, url) in original) homeUrls[service] = url;
        }
    }

    private static async Task InstagramChecks(Fixture fixture, Window host, CoreWebView2Environment environment, bool live)
    {
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        fixture.Views[ServiceId.Instagram] = view;
        Invoke(fixture.Window, "ConfigureView", ServiceId.Instagram, view);
        await Check("Instagram retains page state and pauses media across switches", async () =>
        {
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.Instagram)!;
            await PreparePlayingMedia(view);
            await view.CoreWebView2.ExecuteScriptAsync("document.body.insertAdjacentHTML('beforeend', '<input id=retained value=draft>'); window.retained = 42;");
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
            Assert(view.CoreWebView2.IsMuted && await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") == "true", "Hidden Instagram media must stop.");
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.Instagram)!;
            Assert(await view.CoreWebView2.ExecuteScriptAsync("window.retained === 42 && document.querySelector('#retained').value === 'draft' && document.querySelector('audio').paused") == "true", "Return must retain state without automatic playback.");
        });
        await Check("Instagram Settings OFF and ON persist and update the wheel", async () =>
        {
            Invoke(fixture.Window, "OpenSettings");
            var option = Get<CheckBox>(fixture.Window, "InstagramSetting");
            Set(fixture.Window, "isLoadingSettings", true);
            option.IsChecked = false;
            Set(fixture.Window, "isLoadingSettings", false);
            Assert((bool)(await (Task<bool>)Invoke(fixture.Window, "SaveCurrentSettingsAsync", option)!), "OFF must save.");
            Assert(!Get<AppPreferences>(fixture.Window, "preferences").EnabledServices.Contains(ServiceId.Instagram)
                && Get<FrameworkElement>(fixture.Window, "InstagramIcon").Visibility == Visibility.Collapsed
                && Get<ServiceId?>(fixture.Window, "activeService") != ServiceId.Instagram && fixture.Views[ServiceId.Instagram] == view,
                "OFF must hide Instagram and keep its retained view.");
            Set(fixture.Window, "isLoadingSettings", true);
            option.IsChecked = true;
            Set(fixture.Window, "isLoadingSettings", false);
            Assert(await (Task<bool>)Invoke(fixture.Window, "SaveCurrentSettingsAsync", option)!, "ON must save.");
            var args = new object[] { fixture.SettingsPath, false };
            var loaded = (AppPreferences)typeof(AppPreferences).GetMethod("LoadFrom", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args)!;
            Assert(loaded.EnabledServices.Contains(ServiceId.Instagram) && Get<FrameworkElement>(fixture.Window, "InstagramIcon").Visibility == Visibility.Visible, "ON must restore the wheel and survive reload.");
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
        });
        if (live)
            await Check("Instagram public site loads inside an isolated WebView2", async () =>
            {
                var navigation = new TaskCompletionSource<bool>();
                void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => navigation.TrySetResult(e.IsSuccess);
                view.CoreWebView2.NavigationCompleted += Completed;
                try
                {
                    view.CoreWebView2.Navigate("https://www.instagram.com/");
                    Assert(await navigation.Task.WaitAsync(TimeSpan.FromSeconds(45)), "Instagram top-level navigation must succeed.");
                    var timer = Stopwatch.StartNew();
                    while (await view.CoreWebView2.ExecuteScriptAsync("document.body.innerText.includes('Instagram')") != "true")
                    {
                        if (timer.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("Instagram page content did not appear.");
                        await Task.Delay(100);
                    }
                    Console.WriteLine("Instagram signed-out page: " + await view.CoreWebView2.ExecuteScriptAsync("document.body.innerText.slice(0, 700)"));
                    Console.WriteLine("Instagram public page loaded in a fresh test profile. Account sign-in is untested.");
                }
                finally { view.CoreWebView2.NavigationCompleted -= Completed; }
            });
        await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.YouTube)!;
    }

    private static async Task LinkedInChecks(Fixture fixture, Window host, CoreWebView2Environment environment, bool live)
    {
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        fixture.Views[ServiceId.LinkedIn] = view;
        Invoke(fixture.Window, "ConfigureView", ServiceId.LinkedIn, view);
        await Check("LinkedIn retains page state and pauses media across switches", async () =>
        {
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.LinkedIn)!;
            await PreparePlayingMedia(view);
            await view.CoreWebView2.ExecuteScriptAsync("document.body.insertAdjacentHTML('beforeend', '<input id=retained value=draft>'); window.retained = 42;");
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
            Assert(view.CoreWebView2.IsMuted && await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") == "true", "Hidden LinkedIn media must stop.");
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.LinkedIn)!;
            Assert(await view.CoreWebView2.ExecuteScriptAsync("window.retained === 42 && document.querySelector('#retained').value === 'draft' && document.querySelector('audio').paused") == "true", "Return must retain state without automatic playback.");
        });
        if (live)
            await Check("LinkedIn public pages load and offer sign-in inside an isolated WebView2", async () =>
            {
                view.CoreWebView2.NewWindowRequested += (_, args) => Console.WriteLine("LinkedIn popup requested: " + args.Uri.Split('?')[0]);
                foreach (var (url, ready) in new[]
                {
                    ("https://www.linkedin.com/", "document.body.innerText.includes('LinkedIn')"),
                    ("https://www.linkedin.com/login", "document.querySelector('input[type=password]') !== null"),
                })
                {
                    var navigation = new TaskCompletionSource<bool>();
                    void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => navigation.TrySetResult(e.IsSuccess);
                    view.CoreWebView2.NavigationCompleted += Completed;
                    try
                    {
                        view.CoreWebView2.Navigate(url);
                        Assert(await navigation.Task.WaitAsync(TimeSpan.FromSeconds(45)), $"{url} must load.");
                    }
                    finally { view.CoreWebView2.NavigationCompleted -= Completed; }
                    var timer = Stopwatch.StartNew();
                    while (await view.CoreWebView2.ExecuteScriptAsync(ready) != "true")
                    {
                        if (timer.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException($"{url} did not show its content.");
                        await Task.Delay(100);
                    }
                    Console.WriteLine($"{view.CoreWebView2.Source}: " + await view.CoreWebView2.ExecuteScriptAsync("document.body.innerText.slice(0, 400)"));
                }
                Console.WriteLine("LinkedIn public pages loaded in a fresh test profile. Account sign-in is untested.");
            });
        await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.YouTube)!;
    }

    private static async Task HackerTubeChecks(Fixture fixture, Window host, CoreWebView2Environment environment, bool live)
    {
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        fixture.Views[ServiceId.HackerTube] = view;
        Invoke(fixture.Window, "ConfigureView", ServiceId.HackerTube, view);
        await Check("HackerTube pauses media inside an embedded player frame and never resumes it", async () =>
        {
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.HackerTube)!;
            // HackerTube plays videos in YouTube's embedded player, a child frame that the
            // page's own script cannot pause. A local child frame stands in for it.
            await view.CoreWebView2.ExecuteScriptAsync(
                "var frame = document.createElement('iframe'); frame.srcdoc = '<body></body>'; document.body.appendChild(frame);");
            const string framePaused = "document.querySelector('iframe').contentDocument.querySelector('audio')?.paused";
            var timer = Stopwatch.StartNew();
            while (await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('iframe').contentDocument.readyState") != "\"complete\"")
            {
                if (timer.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("The child frame did not load.");
                await Task.Delay(25);
            }
            await view.CoreWebView2.ExecuteScriptAsync(
                $"(() => {{ const d = document.querySelector('iframe').contentDocument; const p = d.createElement('audio'); p.src = '{SilentAudioSource()}'; p.loop = true; d.body.appendChild(p); p.play(); }})();");
            timer.Restart();
            while (await view.CoreWebView2.ExecuteScriptAsync(framePaused) != "false")
            {
                if (timer.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("The frame audio player did not start.");
                await Task.Delay(25);
            }
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
            Assert(view.CoreWebView2.IsMuted && await view.CoreWebView2.ExecuteScriptAsync(framePaused) == "true",
                "Hidden HackerTube media inside a child frame must stop.");
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.HackerTube)!;
            Assert(await view.CoreWebView2.ExecuteScriptAsync(framePaused) == "true" && !view.CoreWebView2.IsMuted,
                "Return must not start the paused frame media and must allow manual playback.");
        });
        if (live)
            await Check("HackerTube public watch page pauses its real YouTube player", () => HackerTubeLiveCheck(fixture, view));
        await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.YouTube)!;
    }

    // Spotify's web player refuses to play without Widevine copy protection. This opens the
    // public player in the isolated test profile (no sign-in) and asks the engine for it.
    private static async Task SpotifyLiveCheck(Window host, CoreWebView2Environment environment)
    {
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        try
        {
            await view.EnsureCoreWebView2Async(environment);
            view.CoreWebView2.IsMuted = true;
            // The lyrics window's early script runs here as it does in One App.
            await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(NowPlaying.HookScript);
            var navigation = new TaskCompletionSource<bool>();
            view.CoreWebView2.NavigationCompleted += (_, e) => navigation.TrySetResult(e.IsSuccess);
            view.CoreWebView2.Navigate("https://open.spotify.com/");
            Assert(await navigation.Task.WaitAsync(TimeSpan.FromSeconds(45)), "The Spotify web player must load.");
            await view.CoreWebView2.ExecuteScriptAsync("""
                window.__drm = 'pending';
                navigator.requestMediaKeySystemAccess('com.widevine.alpha', [{
                    initDataTypes: ['cenc'],
                    audioCapabilities: [{ contentType: 'audio/mp4; codecs="mp4a.40.2"' }],
                }]).then(a => a.createMediaKeys()).then(() => window.__drm = 'ok', e => window.__drm = 'failed: ' + e.name);
                """);
            var timer = Stopwatch.StartNew();
            string result;
            while ((result = await view.CoreWebView2.ExecuteScriptAsync("window.__drm")) == "\"pending\"")
            {
                if (timer.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("Widevine did not answer.");
                await Task.Delay(100);
            }
            Assert(result == "\"ok\"", $"Widevine must be available for Spotify, not {result}.");
            var title = await view.CoreWebView2.ExecuteScriptAsync("document.title");
            Assert(title.Contains("Spotify", StringComparison.Ordinal), $"The page must be Spotify, not {title}.");
            Assert(await view.CoreWebView2.ExecuteScriptAsync("typeof window.__oneAppLyricsHook") == "\"object\""
                && NowPlaying.Parse(await view.CoreWebView2.ExecuteScriptAsync(NowPlaying.Script)) is not null,
                "The lyrics script must load with Spotify and read its page.");
        }
        finally
        {
            ((Grid)host.Content).Children.Remove(view);
            view.Dispose();
        }
    }

    // Uses the public site in the isolated test profile. The view stays muted, so no sound plays.
    private static async Task HackerTubeLiveCheck(Fixture fixture, WebView2 view)
    {
        async Task Navigate(string url)
        {
            var navigation = new TaskCompletionSource<bool>();
            void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => navigation.TrySetResult(e.IsSuccess);
            view.CoreWebView2.NavigationCompleted += Completed;
            try
            {
                view.CoreWebView2.Navigate(url);
                Assert(await navigation.Task.WaitAsync(TimeSpan.FromSeconds(45)), $"Navigation to {url} must succeed.");
            }
            finally { view.CoreWebView2.NavigationCompleted -= Completed; }
        }
        async Task<string> WaitForScript(string script, Func<string, bool> done, string what, int seconds = 30)
        {
            var timer = Stopwatch.StartNew();
            while (true)
            {
                var result = await view.CoreWebView2.ExecuteScriptAsync(script);
                if (done(result)) return result;
                if (timer.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException(what);
                await Task.Delay(200);
            }
        }
        var table = typeof(MainWindow).GetField("MediaFrames", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var tryGet = table.GetType().GetMethod("TryGetValue")!;
        async Task<List<string>> FrameVideoStates()
        {
            var args = new object?[] { view.CoreWebView2, null };
            var states = new List<string>();
            if (!(bool)tryGet.Invoke(table, args)! || args[1] is not HashSet<CoreWebView2Frame> frames) return states;
            foreach (var frame in frames.ToArray())
            {
                try
                {
                    var state = await frame.ExecuteScriptAsync(
                        "(() => { const v = document.querySelector('video'); return v ? (v.paused ? 'paused ' : 'playing ') + v.currentTime.toFixed(1) + (v.muted ? ' muted' : ' audible') : ''; })()");
                    if (state.Trim('"').Length > 0) states.Add(state.Trim('"'));
                }
                catch (Exception) { }
            }
            return states;
        }

        await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.HackerTube)!;
        view.CoreWebView2.IsMuted = true;
        // Each document, including the YouTube frame, mutes its own media as well.
        var muteScript = await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
            "for (const type of ['play', 'playing', 'volumechange']) document.addEventListener(type, e => { if (e.target instanceof HTMLMediaElement && !e.target.muted) e.target.muted = true; }, true);");
        try
        {
            await Navigate("https://hackertube.org/");
            var href = await WaitForScript("document.querySelector('a[href^=\"/watch/\"]')?.getAttribute('href') ?? ''",
                result => result.Trim('"').StartsWith("/watch/"), "The HackerTube home page showed no video link.");
            await Navigate("https://hackertube.org" + href.Trim('"'));
            // The app makes the visible service audible after a page load; let that finish first.
            await Task.Delay(2000);
            view.CoreWebView2.IsMuted = true;
            await WaitForScript("!!(document.querySelector('#poster') || document.querySelector('#player iframe'))", result => result == "true",
                "The watch page showed no player.");
            await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('#poster')?.click();");
            var timer = Stopwatch.StartNew();
            List<string> states;
            while (!(states = await FrameVideoStates()).Any(state => state.StartsWith("playing ") && !state.StartsWith("playing 0.0 ")))
            {
                if (timer.Elapsed > TimeSpan.FromSeconds(45)) throw new TimeoutException("The embedded YouTube video did not start: " + string.Join("; ", states));
                await Task.Delay(250);
            }
            Console.WriteLine($"HackerTube {href.Trim('"')} playing in its YouTube frame: {string.Join("; ", states)}");
            Assert(view.CoreWebView2.IsMuted, "The live check must stay muted.");
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.X)!;
            states = await FrameVideoStates();
            Console.WriteLine($"After switching away: {string.Join("; ", states)}");
            Assert(view.CoreWebView2.IsMuted && states.Count > 0 && states.All(state => state.StartsWith("paused ")),
                "Switching away must pause the real embedded YouTube video.");
            await Task.Delay(2000);
            view.CoreWebView2.IsMuted = true;
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.HackerTube)!;
            await Task.Delay(1500);
            states = await FrameVideoStates();
            Console.WriteLine($"After returning: {string.Join("; ", states)}");
            Assert(states.Count > 0 && states.All(state => state.StartsWith("paused ")),
                "Returning must not start the real embedded YouTube video.");
        }
        finally
        {
            view.CoreWebView2.IsMuted = true;
            view.CoreWebView2.RemoveScriptToExecuteOnDocumentCreated(muteScript);
        }
    }

    // Follows a real visit through the app's own start, loading, wheel, Settings, popup and
    // refresh code on the public HackerTube site. A separate test profile and settings file
    // are used; the window stays off-screen, never activates, and all media stays muted.
    private static async Task HackerTubeEndToEnd()
    {
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", $"hackertube-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(output);
        var profile = Path.Combine(Path.GetTempPath(), $"OneApp-hackertube-e2e-{Guid.NewGuid():N}");
        Console.WriteLine($"Isolated test profile: {profile}");
        Console.WriteLine($"Screenshots: {output}");
        using var fixture = new Fixture();
        var window = fixture.Window;
        window.Width = 1280;
        window.Height = 800;
        window.Show();
        var environment = await CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: profile);

        // The app's own start path, with the test profile in place of the production one.
        Set(window, "preferences", new AppPreferences { HasSeenQuickGuide = true });
        Set(window, "hasInitializationStarted", false);
        var warmType = typeof(MainWindow).GetNestedType("WarmEngine", BindingFlags.NonPublic)!;
        var warm = Activator.CreateInstance(warmType, environment, null)!;
        Set(window, "engineWarmup", typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(warmType).Invoke(null, new[] { warm })!);
        Invoke(window, "OpenStartChooser");
        var tiles = Get<Panel>(window, "StartChooserServices").Children.OfType<Button>().Where(t => t.Visibility == Visibility.Visible).ToList();
        Assert(tiles.Count == 9 && (string)tiles[7].Tag == "HackerTube"
            && System.Windows.Automation.AutomationProperties.GetAcceleratorKey(tiles[7]) == "8",
            "The start screen must show nine tiles with HackerTube as number 8.");
        Assert((bool)Invoke(window, "TryChooseStartServiceByKey", Key.D8)!, "Key 8 must choose HackerTube.");
        var revealed = Get<HashSet<ServiceId>>(window, "revealedServices");
        var timer = Stopwatch.StartNew();
        while (!(Get<bool>(window, "isInitializationComplete") && revealed.Contains(ServiceId.HackerTube)))
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(45)) throw new TimeoutException("HackerTube did not open from the start screen.");
            await Task.Delay(100);
        }
        var view = fixture.Views[ServiceId.HackerTube];
        Assert(Get<ServiceId?>(window, "activeService") == ServiceId.HackerTube && view.Visibility == Visibility.Visible
            && fixture.Views.Count == 1
            && Get<FrameworkElement>(window, "ServiceLoadingOverlay").Visibility == Visibility.Collapsed,
            "Only HackerTube may load, and it must show once its page starts.");
        Console.WriteLine("Opened from the start screen with key 8: " + view.Source);

        async Task<string> Script(string script) => await view.CoreWebView2.ExecuteScriptAsync(script);
        async Task<string> WaitFor(string script, Func<string, bool> done, string what, int seconds = 30)
        {
            var wait = Stopwatch.StartNew();
            while (true)
            {
                var result = await Script(script);
                if (done(result)) return result;
                if (wait.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException(what + " Last result: " + result);
                await Task.Delay(200);
            }
        }
        var clock = Stopwatch.StartNew();
        async Task Capture(string name)
        {
            Console.WriteLine($"[{clock.Elapsed.TotalSeconds:F1}s] {name}: view visible={view.IsVisible}, size={view.ActualWidth}x{view.ActualHeight}, window visible={window.IsVisible}");
            for (DependencyObject? node = view; node is not null; node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node))
                if (node is UIElement element && (!element.IsVisible || element.Visibility != Visibility.Visible))
                    Console.WriteLine($"  hidden: {node.GetType().Name} {(node as FrameworkElement)?.Name} Visibility={element.Visibility} IsVisible={element.IsVisible}");
            try
            {
                using var stream = new MemoryStream();
                await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream).WaitAsync(TimeSpan.FromSeconds(10));
                File.WriteAllBytes(Path.Combine(output, name), stream.ToArray());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  capture failed: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}");
            }
        }
        await WaitFor("document.querySelectorAll('a[href^=\"/watch/\"]').length", r => int.TryParse(r, out var n) && n > 3,
            "The home page showed no videos.");
        Console.WriteLine("Home page title: " + await Script("document.title"));
        await Task.Delay(1500);
        await Capture("1-home.png");

        // Keep every sound off: the view and, inside each document, each media element.
        view.CoreWebView2.IsMuted = true;
        await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
            "for (const type of ['play', 'playing', 'volumechange']) document.addEventListener(type, e => { if (e.target instanceof HTMLMediaElement && !e.target.muted) e.target.muted = true; }, true);");

        // Open a video inside the site, like a click on it.
        await Script("document.querySelector('a[href^=\"/watch/\"]').click();");
        var path = (await WaitFor("location.pathname", r => r.Trim('"').StartsWith("/watch/"), "The video page did not open.")).Trim('"');
        await WaitFor("!!(document.querySelector('#poster') || document.querySelector('#player iframe'))", r => r == "true", "The watch page showed no player.");
        await Script("window.oneAppMarker = 42;");
        await Script("document.querySelector('#poster')?.click();");
        timer.Restart();
        List<string> states;
        while (!(states = await FrameVideoStates(view)).Any(state => state.StartsWith("playing ") && !state.StartsWith("playing 0.0 ")))
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(45)) throw new TimeoutException("The embedded YouTube video did not start: " + string.Join("; ", states));
            await Task.Delay(250);
        }
        await Task.Delay(1500);
        states = await FrameVideoStates(view);
        Console.WriteLine($"Playing {path}: {string.Join("; ", states)}");
        await Script("window.scrollTo(0, 260);");
        await Task.Delay(300);
        var scroll = await Script("Math.round(window.scrollY)");
        await Capture("2-watch-playing.png");

        // Use the real wheel geometry to find GitHub, then switch as the wheel does.
        Invoke(window, "BuildWheelGeometry");
        Point WheelPoint(ServiceId service)
        {
            var angle = (double)Invoke(window, "ServiceCenterAngle", service)! * Math.PI / 180;
            return new Point(250 + 155 * Math.Cos(angle), 250 + 155 * Math.Sin(angle));
        }
        Assert((double)Invoke(window, "ServiceCenterAngle", ServiceId.HackerTube)! == 190,
            "In the default order HackerTube sits at the left, after Instagram.");
        Assert((ServiceId?)Invoke(window, "ServiceFromWheelPoint", WheelPoint(ServiceId.GitHub)) == ServiceId.GitHub, "The wheel must point at GitHub.");
        await (Task)Invoke(window, "SetActiveServiceAsync", ServiceId.GitHub)!;
        timer.Restart();
        while (!revealed.Contains(ServiceId.GitHub))
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(45)) throw new TimeoutException("GitHub did not open.");
            await Task.Delay(100);
        }
        states = await FrameVideoStates(view);
        Console.WriteLine($"After switching to GitHub: {string.Join("; ", states)}");
        Assert(view.Visibility == Visibility.Hidden && view.CoreWebView2.IsMuted && states.Count > 0 && states.All(s => s.StartsWith("paused ")),
            "Switching away must hide, mute and pause HackerTube's video.");
        var pausedAt = states[0];
        await Task.Delay(3000);
        states = await FrameVideoStates(view);
        Assert(states.SequenceEqual(new[] { pausedAt }), "Hidden HackerTube video must stay paused at the same time: " + string.Join("; ", states));

        Assert((ServiceId?)Invoke(window, "ServiceFromWheelPoint", WheelPoint(ServiceId.HackerTube)) == ServiceId.HackerTube, "The wheel must point at HackerTube.");
        await (Task)Invoke(window, "SetActiveServiceAsync", ServiceId.HackerTube)!;
        await Task.Delay(2000);
        states = await FrameVideoStates(view);
        Console.WriteLine($"After returning: {string.Join("; ", states)}; view muted: {view.CoreWebView2.IsMuted}");
        Assert(view.Visibility == Visibility.Visible && !view.CoreWebView2.IsMuted, "Return must show HackerTube and allow manual playback.");
        Assert(states.SequenceEqual(new[] { pausedAt }), "Return must not start the video by itself.");
        Assert(await Script("window.oneAppMarker === 42") == "true" && (await Script("location.pathname")).Trim('"') == path
            && await Script("Math.round(window.scrollY)") == scroll,
            "Return must keep the same page, scroll place and page state without a reload.");
        await Capture("3-after-return.png");

        // Settings hides and pauses; Home returns to the same place.
        Invoke(window, "OpenSettings");
        Assert(view.Visibility != Visibility.Visible && Get<CheckBox>(window, "HackerTubeSetting").IsChecked == true
            && Get<TextBlock>(window, "SettingsServicesCount").Text == "9 of 9 on", "Settings must hide HackerTube and show it ON.");
        await Task.Delay(1000);
        Assert((await FrameVideoStates(view)).SequenceEqual(new[] { pausedAt }), "Settings must keep the video paused.");
        await (Task)Invoke(window, "CloseSettingsAsync")!;
        await Task.Delay(1000);
        Assert(view.Visibility == Visibility.Visible && (await FrameVideoStates(view)).SequenceEqual(new[] { pausedAt })
            && (await Script("location.pathname")).Trim('"') == path, "Home must return to the same paused video.");
        await Capture("3c-after-settings.png");

        // Links: each link that opens a new window goes to the panel or the browser, never blocked.
        var links = System.Text.Json.JsonSerializer.Deserialize<string[]>(await Script(
            "[...document.querySelectorAll('a[target=_blank]')].map(a => a.href)"))!;
        var classify = typeof(MainWindow).GetMethod("ClassifyPopup", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var link in links.Distinct())
        {
            var target = classify.Invoke(null, new object?[] { ServiceId.HackerTube, link })!.ToString();
            var host = new Uri(link).Host;
            Console.WriteLine($"New-window link {link} -> {target}");
            Assert(target == (host == "hackertube.org" || host.EndsWith(".hackertube.org") ? "Panel" : "Browser"),
                $"{link} must open in the panel for HackerTube pages and in the browser otherwise.");
        }

        // A same-site popup opens in the in-app panel and closes back to the video.
        await Script("window.open('/about', '_blank');");
        WebView2? Popup() => Get<WebView2?>(window, "popupView");
        await WaitUntil(() => Popup() is not null);
        Assert(Get<FrameworkElement>(window, "PopupPanel").Visibility == Visibility.Visible && view.Visibility == Visibility.Hidden,
            "A HackerTube page opened in a new window must show in the panel.");
        await Popup()!.CoreWebView2.ExecuteScriptAsync("window.close();");
        await WaitUntil(() => Popup() is null);
        Assert(view.Visibility == Visibility.Visible && (await FrameVideoStates(view)).SequenceEqual(new[] { pausedAt }),
            "Closing the panel must return to the same paused video.");
        await Task.Delay(500);
        await Capture("4-after-panel.png");

        // Watch later is kept in the site's own storage, which survives a refresh.
        var vid = path.Substring("/watch/".Length);
        await Script("document.querySelector('#save-later')?.click();");
        await Task.Delay(500);
        Invoke(window, "RefreshActiveService");
        await WaitFor("window.oneAppMarker === undefined && document.readyState === 'complete'", r => r == "true", "Refresh did not reload the page.");
        await WaitFor("!!(document.querySelector('#poster') || document.querySelector('#player iframe'))", r => r == "true", "The page did not come back after refresh.");
        await Task.Delay(2000);
        var afterRefresh = await FrameVideoStates(view);
        Console.WriteLine($"After refresh: {string.Join("; ", afterRefresh)}");
        Assert(!afterRefresh.Any(s => s.StartsWith("playing ")), "Refresh must not start a video.");
        Assert((await Script("JSON.stringify(localStorage)")).Contains(vid), "Watch later must survive a refresh.");
        await Capture("5-after-refresh.png");

        // Settings OFF hides HackerTube from the wheel and keeps its view; ON brings it back.
        Invoke(window, "OpenSettings");
        var option = Get<CheckBox>(window, "HackerTubeSetting");
        Set(window, "isLoadingSettings", true);
        option.IsChecked = false;
        Set(window, "isLoadingSettings", false);
        Assert(await (Task<bool>)Invoke(window, "SaveCurrentSettingsAsync", option)!, "OFF must save.");
        Assert(!Get<AppPreferences>(window, "preferences").EnabledServices.Contains(ServiceId.HackerTube)
            && Get<FrameworkElement>(window, "HackerTubeIcon").Visibility == Visibility.Collapsed
            && ReferenceEquals(fixture.Views[ServiceId.HackerTube], view), "OFF must hide HackerTube and keep its view.");
        Set(window, "isLoadingSettings", true);
        option.IsChecked = true;
        Set(window, "isLoadingSettings", false);
        Assert(await (Task<bool>)Invoke(window, "SaveCurrentSettingsAsync", option)!
            && LoadPreferences(fixture.SettingsPath).EnabledServices.Contains(ServiceId.HackerTube)
            && Get<FrameworkElement>(window, "HackerTubeIcon").Visibility == Visibility.Visible, "ON must save and restore the wheel.");
        await (Task)Invoke(window, "CloseSettingsAsync")!;
        // Turning HackerTube OFF moved One App to another service; come back to it.
        await (Task)Invoke(window, "SetActiveServiceAsync", ServiceId.HackerTube)!;
        await Task.Delay(1000);
        Assert(view.Visibility == Visibility.Visible && !view.CoreWebView2.IsMuted, "HackerTube must show again after ON.");
        view.CoreWebView2.IsMuted = true;
        await Script("document.querySelector('#poster')?.click();");
        timer.Restart();
        while (!(states = await FrameVideoStates(view)).Any(state => state.StartsWith("playing ")))
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(45)) throw new TimeoutException("The video did not start again: " + string.Join("; ", states));
            await Task.Delay(250);
        }

        // A full page change and Back must not leave old frames that slow the pause or keep
        // the service muted (for example frames of a page kept in the back/forward cache).
        await Script("location.assign('/about');");
        await WaitFor("location.pathname === '/about' && document.readyState === 'complete'", r => r == "true", "The About page did not open.");
        await Task.Delay(1000);
        await Script("history.back();");
        await WaitFor("location.pathname", r => r.Trim('"') == path, "Back did not return to the video page.");
        await WaitFor("document.readyState", r => r == "\"complete\"", "The video page did not finish loading after Back.");
        await Task.Delay(2500);
        var table = typeof(MainWindow).GetField("MediaFrames", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var lookup = new object?[] { view.CoreWebView2, null };
        var tracked = (bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, lookup)! ? ((HashSet<CoreWebView2Frame>)lookup[1]!).Count : 0;
        var iframes = await Script("document.querySelectorAll('iframe').length");
        var pauseTimer = Stopwatch.StartNew();
        var pausedAll = await (Task<bool>)typeof(MainWindow).GetMethod("PauseMediaAsync", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { view })!;
        Console.WriteLine($"After a full page change and Back: tracked frames {tracked}, page iframes {iframes}, "
            + $"pause result {pausedAll} in {pauseTimer.ElapsedMilliseconds} ms, view muted {view.CoreWebView2.IsMuted}");
        Assert(pausedAll && pauseTimer.ElapsedMilliseconds < 1500 && !view.CoreWebView2.IsMuted,
            "After Back the pause must succeed quickly and the visible service must not stay muted.");
        Console.WriteLine("End-to-end HackerTube visit passed.");
    }

    private static async Task<List<string>> FrameVideoStates(WebView2 view)
    {
        var table = typeof(MainWindow).GetField("MediaFrames", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var args = new object?[] { view.CoreWebView2, null };
        var states = new List<string>();
        if (!(bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, args)! || args[1] is not HashSet<CoreWebView2Frame> frames) return states;
        foreach (var frame in frames.ToArray())
        {
            try
            {
                var state = await frame.ExecuteScriptAsync(
                    "(() => { const v = document.querySelector('video'); return v ? (v.paused ? 'paused ' : 'playing ') + v.currentTime.toFixed(1) + (v.muted ? ' muted' : ' audible') : ''; })()");
                if (state.Trim('"').Length > 0) states.Add(state.Trim('"'));
            }
            catch (Exception) { }
        }
        return states;
    }

    private static Task NoGeneralHoverPopup(string name)
    {
        using var fixture = new Fixture();
        var control = Get<CheckBox>(fixture.Window, name);
        Assert(!ToolTipService.GetIsEnabled(control) || ToolTipService.GetToolTip(control) is null,
            "A General setting must not show a text popup while the pointer rests on it.");
        return Task.CompletedTask;
    }

    private static async Task SettingsPreview()
    {
        using var fixture = new Fixture();
        fixture.Window.Opacity = 1;
        fixture.Window.WindowState = WindowState.Normal;
        fixture.Window.Width = 1280;
        fixture.Window.Height = 800;
        fixture.Window.Show();
        Set(fixture.Window, "isInitializationComplete", true);
        Invoke(fixture.Window, "OpenSettings");
        var outputDirectory = Path.Combine(Environment.CurrentDirectory, "artifacts", $"settings-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        foreach (var (width, height) in new[] { (1280, 800), (540, 460) })
        {
            // Something outside the app can maximize the test window; restore the size before checking.
            for (var attempt = 0; attempt < 5 && (fixture.Window.WindowState != WindowState.Normal
                || Math.Abs(fixture.Window.ActualWidth - width) >= 2 || Math.Abs(fixture.Window.ActualHeight - height) >= 2); attempt++)
            {
                fixture.Window.WindowState = WindowState.Normal;
                fixture.Window.Width = width;
                fixture.Window.Height = height;
                await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                fixture.Window.UpdateLayout();
            }
            Assert(Math.Abs(fixture.Window.ActualWidth - width) < 2 && Math.Abs(fixture.Window.ActualHeight - height) < 2,
                "The preview must use the requested window size.");
            var control = Get<CheckBox>(fixture.Window, "InstagramSetting");
            control.BringIntoView();
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            fixture.Window.UpdateLayout();
            Assert(control.ActualWidth > 250 && control.ActualHeight > 38, "The Instagram row must have room for text and controls.");
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(fixture.Window);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var output = Path.Combine(outputDirectory, $"settings-{width}x{height}.png");
            using var stream = File.Create(output);
            encoder.Save(stream);
            Console.WriteLine($"Settings preview: {output}");
            var layout = Get<FrameworkElement>(fixture.Window, "WheelLayoutCanvas");
            layout.BringIntoView();
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            fixture.Window.UpdateLayout();
            var layoutBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            layoutBitmap.Render(fixture.Window);
            var layoutEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            layoutEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(layoutBitmap));
            using var layoutStream = File.Create(Path.Combine(outputDirectory, $"settings-wheel-layout-{width}x{height}.png"));
            layoutEncoder.Save(layoutStream);
            var guideButton = Get<FrameworkElement>(fixture.Window, "ShowQuickGuideButton");
            guideButton.BringIntoView();
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            fixture.Window.UpdateLayout();
            var lowerBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            lowerBitmap.Render(fixture.Window);
            var lowerEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            lowerEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(lowerBitmap));
            using (var lowerStream = File.Create(Path.Combine(outputDirectory, $"settings-lower-{width}x{height}.png")))
                lowerEncoder.Save(lowerStream);
            Get<ScrollViewer>(fixture.Window, "SettingsScroll").ScrollToTop();
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            fixture.Window.UpdateLayout();
            var topBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            topBitmap.Render(fixture.Window);
            var topEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            topEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(topBitmap));
            using (var topStream = File.Create(Path.Combine(outputDirectory, $"settings-top-{width}x{height}.png")))
                topEncoder.Save(topStream);
            Get<FrameworkElement>(fixture.Window, "WheelLayoutCanvas").BringIntoView();
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            fixture.Window.UpdateLayout();
            if (width == 1280)
            {
                // Shows the click selection state that waits for a second service.
                Invoke(fixture.Window, "ChooseWheelLayoutService", ServiceId.X);
                fixture.Window.UpdateLayout();
                var selectedBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                    (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                selectedBitmap.Render(fixture.Window);
                var selectedEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                selectedEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(selectedBitmap));
                using (var selectedStream = File.Create(Path.Combine(outputDirectory, "settings-wheel-layout-selected.png")))
                    selectedEncoder.Save(selectedStream);
                Invoke(fixture.Window, "ChooseWheelLayoutService", ServiceId.X);
            }
            if (width == 1280)
            {
                Set(fixture.Window, "wheelLayoutHover", (ServiceId?)ServiceId.Reddit);
                Invoke(fixture.Window, "UpdateWheelLayoutVisuals");
                fixture.Window.UpdateLayout();
                var hoverBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                    (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                hoverBitmap.Render(fixture.Window);
                var hoverEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                hoverEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(hoverBitmap));
                using (var hoverStream = File.Create(Path.Combine(outputDirectory, "settings-wheel-layout-hover.png")))
                    hoverEncoder.Save(hoverStream);
                Set(fixture.Window, "wheelLayoutHover", ((ServiceId?)null)!);
                Invoke(fixture.Window, "UpdateWheelLayoutVisuals");
            }
        }
        var wheel = Get<FrameworkElement>(fixture.Window, "WheelCanvas");
        wheel.Measure(new Size(500, 500));
        wheel.Arrange(new Rect(0, 0, 500, 500));
        wheel.UpdateLayout();
        var wheelBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(500, 500, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        wheelBitmap.Render(wheel);
        var wheelEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        wheelEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(wheelBitmap));
        var wheelOutput = Path.Combine(outputDirectory, "wheel-all-services.png");
        using var wheelStream = File.Create(wheelOutput);
        wheelEncoder.Save(wheelStream);
        Console.WriteLine($"Wheel preview: {wheelOutput}");
    }

    private static async Task StartChooserPreview()
    {
        using var fixture = new Fixture();
        fixture.Window.Opacity = 1;
        fixture.Window.Show();
        Set(fixture.Window, "hasInitializationStarted", false);
        Invoke(fixture.Window, "OpenStartChooser");
        var outputDirectory = Path.Combine(Environment.CurrentDirectory, "artifacts", $"start-chooser-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        foreach (var (width, height) in new[] { (1280, 800), (540, 460) })
        {
            fixture.Window.Width = width;
            fixture.Window.Height = height;
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            fixture.Window.UpdateLayout();
            var tiles = Get<Panel>(fixture.Window, "StartChooserServices").Children.OfType<Button>().ToList();
            Assert(tiles.All(tile => tile.ActualWidth >= 120 && tile.ActualHeight >= 120), "Every service tile must keep its full size.");
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(fixture.Window);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var output = Path.Combine(outputDirectory, $"start-chooser-{width}x{height}.png");
            using var stream = File.Create(output);
            encoder.Save(stream);
            Console.WriteLine($"Start chooser preview: {output}");
        }
    }

    // Renders the real wheel over a dark page-like background in three states.
    private static async Task WheelPreview()
    {
        using var fixture = new Fixture();
        var root = Get<FrameworkElement>(fixture.Window, "WheelRoot");
        Invoke(fixture.Window, "SizeSwitcher", 440.0);
        var outputDirectory = Path.Combine(Environment.CurrentDirectory, "artifacts", $"wheel-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        void Capture(string name)
        {
            var width = root.Width;
            var height = root.Height;
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            var wheel = new System.Windows.Media.Imaging.RenderTargetBitmap((int)width + 72, (int)height + 72, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            var host = new System.Windows.Media.DrawingVisual();
            using (var context = host.RenderOpen())
            {
                context.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0E, 0x13, 0x1C)), null, new Rect(0, 0, width + 72, height + 72));
                var block = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1E, 0x27, 0x38));
                for (var row = 0; row < 9; row++)
                {
                    context.DrawRoundedRectangle(block, null, new Rect(40, 30 + row * 58, 300 - row % 3 * 60, 12), 6, 6);
                    context.DrawRoundedRectangle(block, null, new Rect(40, 50 + row * 58, 420 - row % 2 * 90, 9), 4, 4);
                }
                context.DrawRectangle(new System.Windows.Media.VisualBrush(root), null, new Rect(36, 36, width, height));
            }
            wheel.Render(host);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(wheel));
            using var stream = File.Create(Path.Combine(outputDirectory, name));
            encoder.Save(stream);
        }
        Invoke(fixture.Window, "BuildWheelGeometry");
        Capture("wheel-rest.png");
        Invoke(fixture.Window, "SetHoveredService", (ServiceId?)ServiceId.X);
        await Task.Delay(400);
        Capture("wheel-pointing-x.png");
        Invoke(fixture.Window, "SetHoveredService", (ServiceId?)ServiceId.Instagram);
        await Task.Delay(400);
        Capture("wheel-pointing-instagram.png");
        Invoke(fixture.Window, "SetHoveredService", (ServiceId?)ServiceId.HackerTube);
        await Task.Delay(400);
        Capture("wheel-pointing-hackertube.png");
        Invoke(fixture.Window, "SetHoveredService", (ServiceId?)ServiceId.LinkedIn);
        await Task.Delay(400);
        Capture("wheel-pointing-linkedin.png");
        Invoke(fixture.Window, "SetHoveredService", (ServiceId?)ServiceId.HackerTube);
        await Task.Delay(400);
        var label = Get<TextBlock>(fixture.Window, "WheelSelectionText");
        label.Measure(new Size(label.MaxWidth, double.PositiveInfinity));
        Assert(label.Text == "HackerTube" && label.DesiredSize.Height < label.FontSize * 1.6,
            "A long service name must fit on one line in the wheel centre.");
        Invoke(fixture.Window, "SetHoveredService", (ServiceId?)ServiceId.Instagram);
        await Task.Delay(400);
        Assert(Get<FrameworkElement>(fixture.Window, "WheelBeam").Opacity > 0
            && Get<FrameworkElement>(fixture.Window, "XSegment").Visibility == Visibility.Visible,
            "Pointing at a service must show its beam and orbit arc.");
        Invoke(fixture.Window, "SetHoveredService", ((ServiceId?)null)!);
        Invoke(fixture.Window, "SetSettingsHovered", true);
        Get<TextBlock>(fixture.Window, "WheelSelectionText").Text = "Settings";
        Invoke(fixture.Window, "UpdateCenterRing");
        await Task.Delay(400);
        Capture("wheel-pointing-settings.png");
        Invoke(fixture.Window, "SetSettingsHovered", false);
        Invoke(fixture.Window, "SetLyricsHovered", true);
        Get<TextBlock>(fixture.Window, "WheelSelectionText").Text = "Lyrics";
        Invoke(fixture.Window, "UpdateCenterRing");
        await Task.Delay(400);
        Capture("wheel-pointing-lyrics.png");
        Invoke(fixture.Window, "SizeSwitcher", 320.0);
        Capture("wheel-small-pointing-lyrics.png");
        Console.WriteLine($"Wheel preview: {outputDirectory}");
    }

    private static async Task LoadingPreview()
    {
        using var fixture = new Fixture();
        fixture.Window.Opacity = 1;
        fixture.Window.WindowState = WindowState.Normal;
        fixture.Window.Width = 1280;
        fixture.Window.Height = 800;
        fixture.Window.Show();
        Set(fixture.Window, "activeService", ServiceId.X);
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        await Task.Delay(500);
        fixture.Window.WindowState = WindowState.Normal;
        fixture.Window.Width = 1280;
        fixture.Window.Height = 800;
        await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        fixture.Window.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
            (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(fixture.Window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", $"loading-preview-{Guid.NewGuid():N}.png");
        using (var stream = File.Create(output))
            encoder.Save(stream);
        Console.WriteLine($"Loading preview: {output}");
    }

    private static async Task PopupPreview()
    {
        using var fixture = new Fixture();
        fixture.Window.Opacity = 1;
        fixture.Window.Show();
        Get<TextBlock>(fixture.Window, "PopupBackText").Text = "←  Back to X";
        Get<TextBlock>(fixture.Window, "PopupTitle").Text = "Sign in with Google - a long page title that must trim at small sizes";
        Get<FrameworkElement>(fixture.Window, "PopupPanel").Visibility = Visibility.Visible;
        foreach (var (width, height) in new[] { (1280, 800), (540, 460) })
        {
            fixture.Window.WindowState = WindowState.Normal;
            fixture.Window.Width = width;
            fixture.Window.Height = height;
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            fixture.Window.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(fixture.Window);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            var output = Path.Combine(Environment.CurrentDirectory, "artifacts", $"popup-preview-{width}x{height}-{Guid.NewGuid():N}.png");
            using (var stream = File.Create(output))
                encoder.Save(stream);
            Console.WriteLine($"Popup preview: {output}");
        }
    }

    private static async Task GuidePreview()
    {
        using var fixture = new Fixture();
        fixture.Window.Opacity = 1;
        fixture.Window.WindowState = WindowState.Normal;
        fixture.Window.Width = 1280;
        fixture.Window.Height = 800;
        fixture.Window.Show();
        Set(fixture.Window, "isInitializationComplete", true);
        Invoke(fixture.Window, "OpenQuickGuide", true);
        var steps = (int)typeof(MainWindow).GetField("QuickGuideStepCount", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var outputDirectory = Path.Combine(Environment.CurrentDirectory, "artifacts", $"guide-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        foreach (var (width, height) in new[] { (1280, 800), (540, 460) })
        {
            fixture.Window.Width = width;
            fixture.Window.Height = height;
            for (var step = 0; step < steps; step++)
            {
                Set(fixture.Window, "quickGuideStep", step);
                Invoke(fixture.Window, "UpdateQuickGuideStep");
                // Let the step animations settle before the capture.
                await Task.Delay(1800);
                // Something outside the app can maximize the test window during the wait.
                fixture.Window.WindowState = WindowState.Normal;
                fixture.Window.Width = width;
                fixture.Window.Height = height;
                await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                fixture.Window.UpdateLayout();
                Assert(Math.Abs(fixture.Window.ActualWidth - width) < 2 && Math.Abs(fixture.Window.ActualHeight - height) < 2,
                    $"The preview must use the requested window size, not {fixture.Window.ActualWidth}x{fixture.Window.ActualHeight} ({fixture.Window.WindowState}).");
                var next = Get<Button>(fixture.Window, "QuickGuideNextButton");
                Assert(next.IsVisible && next.ActualWidth > 0, "Next must stay reachable.");
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fixture.Window.ActualWidth,
                    (int)fixture.Window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(fixture.Window);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                var output = Path.Combine(outputDirectory, $"guide-{width}x{height}-step{step + 1}.png");
                using var stream = File.Create(output);
                encoder.Save(stream);
            }
        }
        Console.WriteLine($"Guide preview: {outputDirectory}");
        await (Task)Invoke(fixture.Window, "CloseQuickGuideAsync")!;
    }

    private static async Task MusicChecks(Fixture fixture, Window host, CoreWebView2Environment environment)
    {
        var music = new WebView2();
        ((Grid)host.Content).Children.Add(music);
        await music.EnsureCoreWebView2Async(environment);
        fixture.Views[ServiceId.Spotify] = music;
        Invoke(fixture.Window, "ConfigureView", ServiceId.Spotify, music);
        var navigation = new TaskCompletionSource();
        music.CoreWebView2.NavigationCompleted += (_, _) => navigation.TrySetResult();
        music.CoreWebView2.NavigateToString("<html><body>Local Music test</body></html>");
        await navigation.Task.WaitAsync(TimeSpan.FromSeconds(15));

        async Task Switch(ServiceId service) => await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", service)!;
        async Task Playing(bool expected) => Assert(await music.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") == (expected ? "false" : "true"),
            expected ? "Music must keep playing." : "Music must remain paused.");
        void Option(bool enabled) => typeof(AppPreferences).GetProperty("KeepSpotifyPlaying")!.SetValue(Get<AppPreferences>(fixture.Window, "preferences"), enabled);
        async Task StartMusic()
        {
            await Switch(ServiceId.Spotify);
            await music.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('audio').forEach(a => a.remove());");
            await PreparePlayingMedia(music);
            Assert(!music.CoreWebView2.IsMuted, "Visible Music must permit manual playback.");
        }
        void Select(string name, bool enabled)
        {
            Set(fixture.Window, "isLoadingSettings", true);
            Get<CheckBox>(fixture.Window, name).IsChecked = enabled;
            Set(fixture.Window, "isLoadingSettings", false);
            Get<CheckBox>(fixture.Window, "StartupSetting").IsEnabled = false;
        }
        async Task<bool> Save(string name) => await (Task<bool>)Invoke(fixture.Window, "SaveCurrentSettingsAsync", Get<CheckBox>(fixture.Window, name))!;

        await Check("Music OFF pauses on switch and waits for Play on return", async () =>
        {
            await StartMusic();
            await Switch(ServiceId.X);
            await Playing(false);
            await Switch(ServiceId.Spotify);
            await Playing(false);
        });
        await Check("Music ON continues across services and on return", async () =>
        {
            Option(true);
            await StartMusic();
            await Switch(ServiceId.X);
            await Playing(true);
            Assert(!music.CoreWebView2.IsMuted && music.Visibility == Visibility.Hidden, "Hidden Music should remain audible.");
            await Switch(ServiceId.Spotify);
            await Playing(true);
        });
        await Check("Music ON still pauses other hidden services", async () =>
        {
            await Switch(ServiceId.YouTube);
            var youtube = fixture.Views[ServiceId.YouTube];
            await youtube.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('audio').forEach(a => a.remove());");
            await PreparePlayingMedia(youtube);
            await Switch(ServiceId.X);
            Assert(await youtube.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") == "true" && youtube.CoreWebView2.IsMuted,
                "The Music exception must not apply to YouTube.");
            await Playing(true);
        });
        await Check("Music continues through Settings, Guide and Home", async () =>
        {
            await Switch(ServiceId.Spotify);
            Invoke(fixture.Window, "OpenSettings");
            await Playing(true);
            Invoke(fixture.Window, "OpenQuickGuide", true);
            await Playing(true);
            await (Task)Invoke(fixture.Window, "CloseQuickGuideAsync")!;
            await Playing(true);
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
            await Playing(true);
        });
        await Check("Saved Music OFF stops playback and ON does not start it", async () =>
        {
            await Switch(ServiceId.X);
            Invoke(fixture.Window, "OpenSettings");
            Select("KeepMusicPlayingSetting", false);
            Assert(await Save("KeepMusicPlayingSetting"), "OFF should save.");
            await Playing(false);
            Assert(music.CoreWebView2.IsMuted, "OFF must immediately mute hidden Music.");
            Select("KeepMusicPlayingSetting", true);
            Assert(await Save("KeepMusicPlayingSetting"), "ON should save.");
            await Playing(false);
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
            await Switch(ServiceId.Spotify);
            await Playing(false);
        });
        await Check("Disabling Music stops it and re-enabling does not start it", async () =>
        {
            await StartMusic();
            Invoke(fixture.Window, "OpenSettings");
            Select("SpotifySetting", false);
            Assert(await Save("SpotifySetting"), "Disabling Music should save.");
            await Playing(false);
            Assert(music.CoreWebView2.IsMuted && Get<ServiceId?>(fixture.Window, "activeService") != ServiceId.Spotify,
                "Disabled Music must stop and leave the active service.");
            Select("SpotifySetting", true);
            Assert(await Save("SpotifySetting"), "Re-enabling Music should save.");
            await Playing(false);
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
        });
        await Check("Failed Settings save preserves playing Music and saved choice", async () =>
        {
            await StartMusic();
            Invoke(fixture.Window, "OpenSettings");
            var blocker = Path.Combine(Path.GetDirectoryName(fixture.SettingsPath)!, "blocked-parent");
            File.WriteAllText(blocker, "local test blocker");
            Set(fixture.Window, "preferencesPath", Path.Combine(blocker, "settings.json"));
            Select("KeepMusicPlayingSetting", false);
            Assert(!await Save("KeepMusicPlayingSetting"), "An invalid destination must report save failure.");
            Assert(Get<CheckBox>(fixture.Window, "KeepMusicPlayingSetting").IsChecked == true, "The choice must roll back.");
            await Playing(true);
            Set(fixture.Window, "preferencesPath", fixture.SettingsPath);
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
        });
        await Check("Tray Close stops Music and restore does not resume it", async () =>
        {
            await Switch(ServiceId.X);
            Invoke(fixture.Window, "HideToTray");
            await Playing(false);
            Assert(music.CoreWebView2.IsMuted, "Tray Close must mute Music even with ON saved.");
            Invoke(fixture.Window, "RestoreFromTray");
            await Playing(false);
            await Switch(ServiceId.Spotify);
            await Playing(false);
        });
        await Check("Music can continue again after tray restore and manual Play", async () =>
        {
            await StartMusic();
            Invoke(fixture.Window, "HideToTray");
            await Playing(false);
            Invoke(fixture.Window, "RestoreFromTray");
            await WaitUntil(() => !music.CoreWebView2.IsMuted);
            await Playing(false);
            await music.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').play();");
            await Switch(ServiceId.X);
            await Playing(true);
        });
        await Check("Failed Music pause stays muted and later manual playback recovers", async () =>
        {
            await Switch(ServiceId.Spotify);
            await music.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').pause = () => { throw new Error('pause failed'); };");
            await (Task)Invoke(fixture.Window, "RestoreActiveViewAfterNavigationAsync", ServiceId.Spotify, music)!;
            Assert(music.CoreWebView2.IsMuted, "Failed pause must keep Music muted.");
            await music.CoreWebView2.ExecuteScriptAsync("delete document.querySelector('audio').pause;");
            await Switch(ServiceId.X);
            await Switch(ServiceId.Spotify);
            await Playing(false);
            Assert(!music.CoreWebView2.IsMuted, "Recovered visible Music must permit manual Play.");
        });
        await Check("Music error stops background audio", async () =>
        {
            await StartMusic();
            await Switch(ServiceId.X);
            Invoke(fixture.Window, "StopFailedMusic", ServiceId.Spotify, music);
            await Playing(false);
            Assert(music.CoreWebView2.IsMuted && !Get<bool>(fixture.Window, "musicCanContinue"), "An error must revoke background audio.");
        });
        await Check("Failed tray Open permits later Music recovery", async () =>
        {
            await StartMusic();
            Invoke(fixture.Window, "HideToTray");
            await Playing(false);
            await music.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').play();");
            try
            {
                await music.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').pause = () => { throw new Error('pause failed'); };");
                Invoke(fixture.Window, "RestoreFromTray");
                await music.CoreWebView2.ExecuteScriptAsync("delete document.querySelector('audio').pause;");
                await fixture.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Assert(music.CoreWebView2.IsMuted, "Failed tray pause must keep Music muted.");
                await Switch(ServiceId.X);
                await Switch(ServiceId.Spotify);
                await Playing(false);
                Assert(!music.CoreWebView2.IsMuted, "A successful return must permit manual Play after a failed tray Open.");
            }
            finally
            {
                await music.CoreWebView2.ExecuteScriptAsync("delete document.querySelector('audio').pause;");
                await (Task)Invoke(fixture.Window, "RestoreActiveViewAfterNavigationAsync", ServiceId.Spotify, music)!;
            }
        });
        await Check("Tray click on a visible window keeps Music playing and audible", async () =>
        {
            await StartMusic();
            Invoke(fixture.Window, "RestoreFromTray");
            await Playing(true);
            Invoke(fixture.Window, "OpenSettings");
            Invoke(fixture.Window, "RestoreFromTray");
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
            await Playing(true);
            Assert(!music.CoreWebView2.IsMuted, "A tray click must never leave Music silent.");
        });
        await Check("Settings saves and closes while Spotify's page is frozen", async () =>
        {
            await StartMusic();
            Invoke(fixture.Window, "OpenSettings");
            await music.CoreWebView2.ExecuteScriptAsync("setTimeout(() => { const end = Date.now() + 5000; while (Date.now() < end); }, 0);");
            await Task.Delay(200);
            Select("KeepMusicPlayingSetting", false);
            var timer = Stopwatch.StartNew();
            Assert(await Save("KeepMusicPlayingSetting") && timer.Elapsed < TimeSpan.FromSeconds(3), "A frozen page must not hold a settings save.");
            await Playing(false);
            Option(true);
            await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
        });
        await Check("Close during pending Music restore prevents late unmute", async () =>
        {
            await StartMusic();
            var restoring = (Task)Invoke(fixture.Window, "RestoreActiveViewAfterNavigationAsync", ServiceId.Spotify, music)!;
            Invoke(fixture.Window, "HideToTray");
            await restoring;
            await Playing(false);
            Assert(music.CoreWebView2.IsMuted && !Get<bool>(fixture.Window, "musicCanContinue"), "A pending operation must not restore sound after Close.");
            Invoke(fixture.Window, "RestoreFromTray");
            await WaitUntil(() => !music.CoreWebView2.IsMuted);
            await Playing(false);
        });
        await Check("Quit-on-close disposes playing Music", async () =>
        {
            using var closing = new Fixture();
            var closingMusic = new WebView2();
            ((Grid)host.Content).Children.Add(closingMusic);
            await closingMusic.EnsureCoreWebView2Async(environment);
            closing.Views[ServiceId.Spotify] = closingMusic;
            Set(closing.Window, "isInitializationComplete", true);
            Set(closing.Window, "activeService", ServiceId.Spotify);
            Get<AppPreferences>(closing.Window, "preferences").CloseToTray = false;
            closing.Window.Show();
            await PreparePlayingMedia(closingMusic);
            closing.Window.Close();
            Assert(Get<bool>(closing.Window, "isClosed") && closing.Views.Count == 0,
                "Quit-on-close must fully dispose the retained service, not hide it.");
        });
        await Switch(ServiceId.YouTube);
    }

    // Windows can deliver a timer more than a second late. This only waits longer; the
    // assertion after it still decides.
    private static async Task AllowLateTimer(Func<Task<bool>> isDone)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(10) && !await isDone()) await Task.Delay(100);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("Browser event did not arrive.");
            await Task.Delay(25);
        }
    }

    private static Task SettingsSwitchChecks()
    {
        using var fixture = new Fixture();
        var checkBox = Get<CheckBox>(fixture.Window, "StartupSetting");
        checkBox.ApplyTemplate();
        var knob = (FrameworkElement)checkBox.Template.FindName("Knob", checkBox);
        checkBox.IsChecked = true;
        typeof(ToggleButton).GetMethod("OnClick", PrivateInstance)!.Invoke(checkBox, null);
        Assert(checkBox.IsChecked == false, "A click on an ON switch must turn it OFF.");
        typeof(ToggleButton).GetMethod("OnClick", PrivateInstance)!.Invoke(checkBox, null);
        checkBox.UpdateLayout();
        Assert(checkBox.IsChecked == true && knob.HorizontalAlignment == HorizontalAlignment.Right,
            "A second click must turn it ON with the knob on the right.");
        return Task.CompletedTask;
    }

    private static Task SettingsHeaderChecks()
    {
        using var fixture = new Fixture();
        Set(fixture.Window, "isInitializationComplete", true);
        Set(fixture.Window, "activeService", ServiceId.X);
        Get<AppPreferences>(fixture.Window, "preferences").EnabledServices = new[] { ServiceId.X, ServiceId.Reddit, ServiceId.GitHub };
        Invoke(fixture.Window, "OpenSettings");
        Assert(Get<TextBlock>(fixture.Window, "SettingsHomeTarget").Text.Contains("X"), "Home must name the open service.");
        Assert(Get<TextBlock>(fixture.Window, "SettingsServicesCount").Text == "3 of 9 on", "The services card must count services that are on.");
        Assert(Get<TextBlock>(fixture.Window, "SettingsVersionText").Text.StartsWith("One App 0."), "Settings must show the version.");
        return Task.CompletedTask;
    }

    private static Task RestoreMinimizedFullscreen(string restore)
    {
        using var fixture = new Fixture();
        fixture.Window.WindowState = WindowState.Normal;
        Set(fixture.Window, "lastVisibleWindowState", WindowState.Normal);
        Invoke(fixture.Window, "ToggleFullScreen");
        fixture.Window.WindowState = WindowState.Minimized;
        Invoke(fixture.Window, restore);
        Assert(fixture.Window.WindowState == WindowState.Maximized,
            "An active fullscreen window must restore maximized.");
        Assert(Get<bool>(fixture.Window, "isFullScreen"), "Restoration should retain fullscreen mode.");
        Invoke(fixture.Window, "ExitFullScreen");
        Assert(fixture.Window.WindowState == WindowState.Normal, "Exiting fullscreen should restore the original normal state.");
        return Task.CompletedTask;
    }

    private static Task RestoreMinimizedNormal()
    {
        using var fixture = new Fixture();
        Set(fixture.Window, "lastVisibleWindowState", WindowState.Normal);
        fixture.Window.WindowState = WindowState.Minimized;
        Invoke(fixture.Window, "ActivateExistingWindow");
        Assert(fixture.Window.WindowState == WindowState.Normal, "Normal minimized windows should keep their existing restoration behavior.");
        return Task.CompletedTask;
    }

    private static async Task PreparePlayingMedia(WebView2 view)
    {
        var source = SilentAudioSource();
        await view.CoreWebView2.ExecuteScriptAsync(
            $"var player = document.createElement('audio'); player.src = '{source}'; player.loop = true; document.body.appendChild(player); player.play();");
        var timer = Stopwatch.StartNew();
        while (await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") != "false")
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("The local audio player did not start.");
            await Task.Delay(25);
        }
    }

    // A silent, generated WAV exercises a real HTML media element without sites,
    // account data, sound output or a downloaded fixture.
    private static string SilentAudioSource()
    {
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            const int samples = 8000 * 60;
            writer.Write("RIFF"u8); writer.Write(36 + samples * 2); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(8000);
            writer.Write(16000); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(samples * 2);
            writer.Write(new byte[samples * 2]);
        }
        return "data:audio/wav;base64," + Convert.ToBase64String(bytes.ToArray());
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static T Get<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(window)!;

    private static void Set(MainWindow window, string name, object value) =>
        typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(window, value);

    private static object? Invoke(MainWindow window, string name, params object[] args)
    {
        try { return typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(window, args); }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private sealed class Fixture : IDisposable
    {
        // Construction reads window preferences and creates the tray icon, but never starts views.
        // No Loaded event, production profile, startup registration or preference save is used.
        public MainWindow Window { get; }
        public string SettingsPath { get; } = Path.Combine(Path.GetTempPath(), $"OneApp-settings-tests-{Guid.NewGuid():N}", "settings.json");
        public Dictionary<ServiceId, WebView2> Views => Get<Dictionary<ServiceId, WebView2>>(Window, "views");

        public Fixture()
        {
            var constructor = typeof(MainWindow).GetConstructor(PrivateInstance, null, new[] { typeof(string) }, null);
            Window = constructor is null ? new MainWindow() : (MainWindow)constructor.Invoke(new object[] { SettingsPath });
            Set(Window, "preferences", new AppPreferences { HasSeenQuickGuide = true });
            Set(Window, "hasInitializationStarted", true);
            Window.WindowState = WindowState.Normal;
            // Test windows stay far off-screen, never activate and never show in the taskbar,
            // so checks cannot cover or interrupt what the user is doing.
            Window.WindowStartupLocation = WindowStartupLocation.Manual;
            Window.Left = -20000;
            Window.Top = -20000;
            Window.ShowActivated = false;
            Window.ShowInTaskbar = false;
            Window.Opacity = 0;
            // A shown test window must never fill the screen; only fullscreen checks may maximize it.
            Window.StateChanged += (_, _) =>
            {
                if (Window.WindowState == WindowState.Maximized && !Get<bool>(Window, "isFullScreen"))
                    Window.WindowState = WindowState.Normal;
            };
        }

        public void Dispose()
        {
            Set(Window, "isClosed", true);
            Invoke(Window, "DisposeViews");
            Invoke(Window, "DisposeTrayIcon");
            Set(Window, "isQuitRequested", true);
            Window.Close();
            var folder = Path.GetDirectoryName(SettingsPath)!;
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
