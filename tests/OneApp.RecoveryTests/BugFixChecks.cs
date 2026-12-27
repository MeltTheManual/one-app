using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OneApp;

// Regression checks for the faults that 0.3.44 repaired.
internal static partial class Program
{
    private static object? InvokeStatic(string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, args);

    private static async Task DeleteTestFolderAsync(string folder)
    {
        // The engine keeps its files open for a moment after it ends.
        for (var attempt = 0; attempt < 20 && Directory.Exists(folder); attempt++)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(250); }
        }
    }

    private static async Task BugFixChecks()
    {
        await Check("A frozen engine start shows loading and then Try again", FrozenEngineStartChecks);
        await Check("Settings survive a locked or damaged file", UnreadableSettingsChecks);
        await Check("The window returns to the screen that showed it", WorkAreaChecks);
        await Check("Start with Windows shows what Windows really does", StartupStateChecks);
        await Check("Held keys act once", HeldKeyChecks);
        await Check("Screen readers get the names of the wheel buttons and editors", AutomationNameChecks);
        await Check("Lyrics: another song's title does not match", LyricsSameTitleChecks);
        await Check("Lyrics: a corrected song length starts a new lookup once", LyricsLengthChecks);
        await Check("Lyrics: a window closed by Windows counts as closed", LyricsClosedChecks);
    }

    private static async Task FrozenEngineStartChecks()
    {
        using var fixture = new Fixture();
        var limit = typeof(MainWindow).GetField("EngineStartLimit", BindingFlags.Static | BindingFlags.NonPublic)!;
        var before = limit.GetValue(null);
        limit.SetValue(null, TimeSpan.FromMilliseconds(300));
        try
        {
            // A warm-up that never ends, so no real engine or profile is used.
            var engine = typeof(MainWindow).GetNestedType("WarmEngine", BindingFlags.NonPublic)!;
            var source = Activator.CreateInstance(typeof(TaskCompletionSource<>).MakeGenericType(engine))!;
            Set(fixture.Window, "engineWarmup", source.GetType().GetProperty("Task")!.GetValue(source)!);
            Set(fixture.Window, "hasInitializationStarted", false);
            Set(fixture.Window, "isStartChooserOpen", true);
            var choosing = (Task)Invoke(fixture.Window, "ChooseStartServiceAsync", ServiceId.GitHub)!;
            Assert(Get<FrameworkElement>(fixture.Window, "ServiceLoadingOverlay").Visibility == Visibility.Visible,
                "The loading screen must show while the engine starts.");
            await choosing.WaitAsync(TimeSpan.FromSeconds(10));
            Assert(Get<bool>(fixture.Window, "isStartupFailure")
                && Get<FrameworkElement>(fixture.Window, "ServiceFailureOverlay").Visibility == Visibility.Visible
                && Get<Button>(fixture.Window, "RetryServiceButton").IsEnabled,
                "An engine that does not start must offer Try again.");
        }
        finally { limit.SetValue(null, before); }
    }

    private static Task UnreadableSettingsChecks()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"OneApp-settings-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "settings.json");
        var backup = Path.Combine(folder, "settings.backup.json");
        MainWindow Open() => (MainWindow)typeof(MainWindow).GetConstructor(PrivateInstance, null, new[] { typeof(string) }, null)!
            .Invoke(new object[] { path });
        void Save(MainWindow window, bool automatic) =>
            Invoke(window, "SavePreferences", Get<AppPreferences>(window, "preferences"), automatic);
        void Close(MainWindow window)
        {
            Set(window, "isQuitRequested", true);
            window.Close();
        }
        try
        {
            const string Chosen = """{"SchemaVersion":6,"CloseToTray":false,"KeepSpotifyPlaying":true,"HasSeenQuickGuide":true}""";
            File.WriteAllText(path, Chosen);
            MainWindow window;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) window = Open();
            Assert(Get<AppPreferences>(window, "preferences").CloseToTray, "A locked file can only give defaults.");
            Save(window, automatic: true);
            Assert(File.ReadAllText(path) == Chosen, "An automatic save must not replace choices that could not be read.");
            Save(window, automatic: false);
            Assert(File.ReadAllText(backup) == Chosen && File.ReadAllText(path) != Chosen,
                "A choice in Settings must save and keep the old file as a backup.");
            Close(window);

            File.Delete(backup);
            File.WriteAllText(path, "{ damaged");
            window = Open();
            Save(window, automatic: true);
            Assert(File.ReadAllText(backup) == "{ damaged", "A damaged file must be kept as a backup.");
            Assert(LoadPreferences(path).CloseToTray, "New settings must replace a damaged file.");
            Close(window);
        }
        finally { Directory.Delete(folder, recursive: true); }
        return Task.CompletedTask;
    }

    private static Task WorkAreaChecks()
    {
        var primary = new Rect(0, 0, 1920, 1040);
        var left = new Rect(-1280, 0, 1280, 984);
        Rect Choose(Rect window, params Rect[] areas) => (Rect)InvokeStatic("ChooseWorkArea", window, areas)!;
        Assert(Choose(new Rect(-1200, 100, 900, 700), primary, left) == left, "A window on the second screen must stay there.");
        Assert(Choose(new Rect(-300, 100, 900, 700), primary, left) == primary, "The screen that shows most of the window wins.");
        Assert(Choose(new Rect(-1200, 100, 900, 700), primary) == primary, "When the screen is gone, the primary one must be used.");
        return Task.CompletedTask;
    }

    private static Task StartupStateChecks()
    {
        const string App = @"C:\Apps\One App\One App.exe";
        (bool On, bool Blocked) State(string? command, byte[]? approval)
        {
            var args = new object?[] { command, approval, App, false };
            var on = (bool)InvokeStatic("IsStartupEnabled", args)!;
            return (on, (bool)args[3]!);
        }
        Assert(State($"\"{App}\"", null) == (true, false), "Our own entry means On.");
        Assert(State($"\"{App}\"", new byte[] { 2, 0, 0 }) == (true, false), "An entry that Windows allows means On.");
        Assert(State($"\"{App}\"", new byte[] { 3, 0, 0 }) == (false, true), "An entry that Task Manager turned off means Off.");
        Assert(State("\"C:\\Old\\One App.exe\"", null) == (false, false), "An entry for another copy does not start this one.");
        Assert(State(null, null) == (false, false), "No entry means Off.");
        return Task.CompletedTask;
    }

    private static Task HeldKeyChecks()
    {
        using var fixture = new Fixture();
        bool Repeats(Key key) => (bool)Invoke(fixture.Window, "IsKeyRepeat", key)!;
        Assert(!Repeats(Key.F11) && Repeats(Key.F11) && Repeats(Key.F11), "Only the first event of a held key may act.");
        var held = Get<Dictionary<Key, long>>(fixture.Window, "heldKeys");
        held[Key.F11] -= 5000;
        Assert(!Repeats(Key.F11), "A missed key release must not block the next press.");

        // A click on the wheel used the shortcut while the keys stay down.
        Set(fixture.Window, "isSwitcherShortcutUsed", true);
        held[Key.Space] = Environment.TickCount64;
        Invoke(fixture.Window, "HandleSwitcherShortcut");
        Assert(Get<bool>(fixture.Window, "isSwitcherShortcutUsed"), "Repeats of the held keys must not open the wheel again.");
        held.Remove(Key.Space);
        Invoke(fixture.Window, "HandleSwitcherShortcut");
        Assert(!Get<bool>(fixture.Window, "isSwitcherShortcutUsed"), "A new press must open the wheel.");
        return Task.CompletedTask;
    }

    private static Task AutomationNameChecks()
    {
        using var fixture = new Fixture();
        foreach (var (element, name) in new[]
        {
            ("SettingsGear", "Settings"), ("FullscreenControl", "Full screen"), ("LyricsControl", "Lyrics"),
            ("StartOrderGrid", "Start screen order editor"), ("WheelLayoutCanvas", "Wheel layout editor"),
        })
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(Get<UIElement>(fixture.Window, element));
            Assert(peer?.GetName() == name, $"{element} must give its name to a screen reader.");
        }
        return Task.CompletedTask;
    }

    private static Task LyricsSameTitleChecks()
    {
        foreach (var (candidate, title, same) in new[]
        {
            ("Binte Dil", "Dil", false), ("Dil", "Dil", true), ("DIL (From \"Film\")", "Dil", true),
            ("Angel (Angel Dust)", "Angel", true), ("Hello - Live", "Hello", true), ("Déjà Vu", "Deja Vu", true),
            ("You and Me", "You & Me", true), ("Hello Goodbye", "Hello", false),
            ("Fire Ft. Swizzz", "Fire", true), ("Fire ft. Swizzz", "Fire (feat. Swizzz)", true), ("Left Alone", "Left", false), ("Anything", "?", true),
        })
            Assert(LyricsClient.IsSameTitle(candidate, title) == same, $"'{candidate}' for '{title}' must be {(same ? "accepted" : "refused")}.");
        Assert(!LyricsScripts.HasIndic("আমি।") && LyricsScripts.HasIndic("दिल।"), "The shared full stop alone is not Hindi.");
        return Task.CompletedTask;
    }

    private static Task LyricsLengthChecks()
    {
        using var fixture = new Fixture();
        bool IsNew(double? length) => (bool)Invoke(fixture.Window, "IsNewSongLength", new object[] { length! })!;
        Set(fixture.Window, "lyricsLookupDuration", 10d);
        Assert(!IsNew(11) && !IsNew(null), "A small difference or no length must not start a lookup.");
        Assert(!IsNew(60) && IsNew(60), "A new length must start a lookup when a second reading confirms it.");
        Set(fixture.Window, "lyricsLookupDuration", 60d);
        Assert(!IsNew(60) && !IsNew(200) && !IsNew(60) && !IsNew(200), "One odd reading must not start a lookup.");
        return Task.CompletedTask;
    }

    private static Task LyricsClosedChecks()
    {
        using var fixture = new Fixture();
        Invoke(fixture.Window, "OpenLyricsWindow");
        Get<LyricsWindow>(fixture.Window, "lyricsWindow").Close();
        Assert(Get<LyricsWindow?>(fixture.Window, "lyricsWindow") is null
            && !Get<System.Windows.Threading.DispatcherTimer>(fixture.Window, "lyricsPollTimer").IsEnabled,
            "Alt+F4 must stop the readings, like the window's own X.");
        return Task.CompletedTask;
    }

    private static async Task BugFixBrowserChecks(Window host, CoreWebView2Environment environment)
    {
        await Check("Popup panel media pauses in the tray and Settings, and F5 refreshes the panel",
            () => PopupMediaChecks(environment));
        await Check("A popup panel over Spotify never leaves it silent", () => PopupOverMusicChecks(environment));
        await Check("Media outside the page's document pauses too", () => HiddenPlayerChecks(host, environment));
        await Check("Only a click opens browser tabs, also after One App ran its own scripts", () => BrowserTabChecks(environment));
        await Check("Try again replaces a frozen page, and Settings does not wait for one", () => FrozenPageChecks(environment));
        await Check("A dead link and a short freeze do not lock a service", () => ServiceRecoveryChecks(environment));
    }

    // Gives services local pages; the checks never contact the real services.
    private static async Task WithLocalPages(CoreWebView2Environment environment, Func<Fixture, Task> check)
    {
        using var fixture = new Fixture();
        fixture.Window.Show();
        var homeUrls = (Dictionary<ServiceId, string>)typeof(MainWindow).GetField("HomeUrls", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var original = new Dictionary<ServiceId, string>(homeUrls);
        foreach (var service in original.Keys) homeUrls[service] = $"data:text/html,<p>Local {service} test</p>";
        try
        {
            Set(fixture.Window, "webEnvironment", environment);
            Set(fixture.Window, "isInitializationComplete", true);
            await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.GitHub)!;
            await WaitUntil(() => Get<HashSet<ServiceId>>(fixture.Window, "revealedServices").Contains(ServiceId.GitHub)
                && !fixture.Views[ServiceId.GitHub].CoreWebView2.IsMuted);
            await check(fixture);
        }
        finally
        {
            foreach (var (service, url) in original) homeUrls[service] = url;
        }
    }

    private static async Task<bool> IsPaused(WebView2 view) =>
        await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').paused") == "true";

    private static Task PopupMediaChecks(CoreWebView2Environment environment) => WithLocalPages(environment, async fixture =>
    {
        var service = fixture.Views[ServiceId.GitHub];
        await PreparePlayingMedia(service);
        await service.CoreWebView2.ExecuteScriptAsync("window.open('', '_blank');");
        await WaitUntil(() => Get<WebView2?>(fixture.Window, "popupView") is not null);
        var popup = Get<WebView2>(fixture.Window, "popupView");
        Assert(await IsPaused(service) && service.CoreWebView2.IsMuted, "The panel hides its service, so the service must pause.");

        async Task Play()
        {
            await popup.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('audio').forEach(a => a.remove());");
            await PreparePlayingMedia(popup);
        }
        async Task Hidden(string place) => Assert(await IsPaused(popup) && popup.CoreWebView2.IsMuted, $"Popup media must stop in {place}.");
        await Play();
        Invoke(fixture.Window, "OpenSettings");
        await Hidden("Settings");
        await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
        await WaitUntil(() => !popup.CoreWebView2.IsMuted);
        Assert(await IsPaused(popup), "The panel must wait for Play when it returns.");

        await Play();
        // Two restores at once: the older one must not mute the panel again.
        await popup.CoreWebView2.ExecuteScriptAsync("document.querySelector('audio').pause = () => { throw new Error('pause failed'); };");
        Set(fixture.Window, "isPopupMediaHidden", true);
        var older = (Task)Invoke(fixture.Window, "RestorePopupMediaAsync")!;
        await Task.Delay(300);
        await popup.CoreWebView2.ExecuteScriptAsync("delete document.querySelector('audio').pause;");
        await (Task)Invoke(fixture.Window, "RestorePopupMediaAsync")!;
        await older;
        Assert(!popup.CoreWebView2.IsMuted, "An older restore must not leave the panel silent.");

        await Play();
        Invoke(fixture.Window, "HideToTray");
        await Hidden("the tray");
        Invoke(fixture.Window, "RestoreFromTray");
        await WaitUntil(() => !popup.CoreWebView2.IsMuted);
        Assert(await IsPaused(popup) && service.CoreWebView2.IsMuted, "After the tray, only the panel may be audible again.");

        await service.CoreWebView2.ExecuteScriptAsync("window.marker = 1;");
        await popup.CoreWebView2.ExecuteScriptAsync("window.marker = 1;");
        Refresh(fixture.Window);
        var timer = Stopwatch.StartNew();
        while (await popup.CoreWebView2.ExecuteScriptAsync("window.marker || 0") != "0" && timer.Elapsed < TimeSpan.FromSeconds(10))
            await Task.Delay(50);
        Assert(await popup.CoreWebView2.ExecuteScriptAsync("window.marker || 0") == "0"
            && await service.CoreWebView2.ExecuteScriptAsync("window.marker || 0") == "1",
            "F5 must refresh the panel, not the page behind it.");

        // A panel that is still opening when the user leaves must be silent too.
        Invoke(fixture.Window, "ClosePopupPanel", true);
        var wasOpening = false;
        // One App's own handler runs first and is now waiting for the panel's view.
        void Leave(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            wasOpening = Get<bool>(fixture.Window, "isPopupOpening") && Get<WebView2?>(fixture.Window, "popupView") is null;
            Invoke(fixture.Window, "OpenSettings");
        }
        service.CoreWebView2.NewWindowRequested += Leave;
        await service.CoreWebView2.ExecuteScriptAsync("window.open('', '_blank');");
        service.CoreWebView2.NewWindowRequested -= Leave;
        Assert(wasOpening, "The check must leave while the panel opens.");
        await WaitUntil(() => Get<WebView2?>(fixture.Window, "popupView") is not null);
        popup = Get<WebView2>(fixture.Window, "popupView");
        Assert(popup.CoreWebView2.IsMuted && popup.Visibility == Visibility.Hidden, "A panel that opens behind Settings must be silent.");
        await (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
        await WaitUntil(() => !popup.CoreWebView2.IsMuted && popup.Visibility == Visibility.Visible);

        // The page behind the panel fails: the panel hides silently, and F5 is for the failed page.
        await Play();
        await popup.CoreWebView2.ExecuteScriptAsync("window.marker = 1;");
        var failures = Get<Dictionary<ServiceId, string>>(fixture.Window, "serviceFailures");
        failures[ServiceId.GitHub] = "Failed";
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        await Hidden("a failure of its service");
        Refresh(fixture.Window);
        await WaitUntil(() => !failures.ContainsKey(ServiceId.GitHub));
        Assert(popup.Visibility == Visibility.Visible && await popup.CoreWebView2.ExecuteScriptAsync("window.marker || 0") == "1",
            "F5 on a failed service must load the service and keep its panel.");

        Invoke(fixture.Window, "ClosePopupPanel", true);
        await WaitUntil(() => !service.CoreWebView2.IsMuted);
        Assert(service.Visibility == Visibility.Visible, "Back must show the service, ready for Play.");
    });

    private static Task PopupOverMusicChecks(CoreWebView2Environment environment) => WithLocalPages(environment, async fixture =>
    {
        typeof(AppPreferences).GetProperty("KeepSpotifyPlaying")!.SetValue(Get<AppPreferences>(fixture.Window, "preferences"), true);
        await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.Spotify)!;
        await WaitUntil(() => Get<HashSet<ServiceId>>(fixture.Window, "revealedServices").Contains(ServiceId.Spotify)
            && Get<bool>(fixture.Window, "musicCanContinue"));
        // The first load also ends with a pause; let it finish before the music starts.
        await Task.Delay(500);
        var music = fixture.Views[ServiceId.Spotify];
        await PreparePlayingMedia(music);
        await music.CoreWebView2.ExecuteScriptAsync("window.open('', '_blank');");
        await WaitUntil(() => Get<WebView2?>(fixture.Window, "popupView") is not null);
        Assert(!await IsPaused(music) && !music.CoreWebView2.IsMuted, "Music that may continue must play under the panel.");
        // A sign-in can load the page under the panel again.
        await NavigateLocal(music, "<html><body>Loaded again</body></html>");
        await Task.Delay(500);
        Assert(!music.CoreWebView2.IsMuted, "Music must stay audible after its page loads under the panel.");
        Invoke(fixture.Window, "ClosePopupPanel", true);
        await Task.Delay(300);
        Assert(!music.CoreWebView2.IsMuted && music.Visibility == Visibility.Visible, "Back must show Spotify, ready for Play.");
    });

    private static async Task HiddenPlayerChecks(Window host, CoreWebView2Environment environment)
    {
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        try
        {
            await view.EnsureCoreWebView2Async(environment);
            await (Task)InvokeStatic("AddNowPlayingHookAsync", view)!;
            await NavigateLocal(view, "<html><body><div id='player'></div></body></html>");
            // One player that is never added to the page, as on Spotify, and one in a web component.
            await view.CoreWebView2.ExecuteScriptAsync($$"""
                (() => {
                    const source = '{{SilentAudioSource()}}';
                    window.first = new Audio(source); window.first.loop = true;
                    window.second = new Audio(source); window.second.loop = true;
                    document.getElementById('player').attachShadow({ mode: 'open' }).appendChild(window.second);
                    window.first.play(); window.second.play();
                })();
                """);
            async Task<string> States() => await view.CoreWebView2.ExecuteScriptAsync("[window.first.paused, window.second.paused].join()");
            await AllowLateTimer(async () => await States() == "\"false,false\"");
            Assert(await States() == "\"false,false\"", "The check needs two players that play.");
            Assert(await (Task<bool>)InvokeStatic("PauseMediaAsync", view)!, "The pause must report success.");
            Assert(await States() == "\"true,true\"", "Both players must pause.");
            // Spotify can show a silent moving picture while the song is paused.
            await view.CoreWebView2.ExecuteScriptAsync($$"""
                (() => {
                    window.clip = document.createElement('video');
                    window.clip.src = '{{SilentAudioSource()}}'; window.clip.loop = true; window.clip.muted = true;
                    document.body.appendChild(window.clip); window.clip.play();
                    navigator.mediaSession.metadata = new MediaMetadata({ title: 'Song', artist: 'Artist' });
                })();
                """);
            await AllowLateTimer(async () => await view.CoreWebView2.ExecuteScriptAsync("window.clip.paused") == "false");
            Assert(NowPlaying.Parse(await view.CoreWebView2.ExecuteScriptAsync(NowPlaying.Script)) is { Title: "Song", IsPlaying: false },
                "A silent moving picture must not count as the paused song.");
        }
        finally
        {
            ((Grid)host.Content).Children.Remove(view);
            view.Dispose();
        }
    }

    private static Task BrowserTabChecks(CoreWebView2Environment environment) => WithLocalPages(environment, async fixture =>
    {
        var opened = new List<string>();
        var before = MainWindow.BrowserLauncher;
        MainWindow.BrowserLauncher = opened.Add;
        try
        {
            var view = fixture.Views[ServiceId.GitHub];
            // The page has a same-origin frame, because One App pauses media in frames too.
            await NavigateLocal(view, """
                <html><body><iframe srcdoc="<p>frame</p>"></iframe><script>
                window.asked = 0;
                setInterval(() => { window.open('https://nothing.invalid/', '_blank'); window.asked++; }, 300);
                </script></body></html>
                """);
            await (Task)Invoke(fixture.Window, "RestoreActiveViewAfterNavigationAsync", ServiceId.GitHub, view)!;
            await Task.Delay(1500);
            Assert(await MainWindow.RunPageScriptAsync(view.CoreWebView2, "window.asked > 2") == "true", "The page must have asked for tabs.");
            Assert(opened.Count == 0, $"A page opened {opened.Count} browser tabs without a click.");
            // This call does count as a click, so it stands in for one.
            await view.CoreWebView2.ExecuteScriptAsync("window.open('https://clicked.invalid/', '_blank');");
            await WaitUntil(() => opened.Contains("https://clicked.invalid/"));
        }
        finally { MainWindow.BrowserLauncher = before; }
    });

    private static Task FrozenPageChecks(CoreWebView2Environment environment) => WithLocalPages(environment, async fixture =>
    {
        const string Freeze = "setTimeout(() => { const end = Date.now() + 20000; while (Date.now() < end); }, 0);";
        var failures = Get<Dictionary<ServiceId, string>>(fixture.Window, "serviceFailures");
        var frozen = fixture.Views[ServiceId.GitHub];
        await frozen.CoreWebView2.ExecuteScriptAsync(Freeze);
        await Task.Delay(200);
        failures[ServiceId.GitHub] = "Frozen";
        Get<HashSet<ServiceId>>(fixture.Window, "unresponsiveServices").Add(ServiceId.GitHub);
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        var timer = Stopwatch.StartNew();
        Invoke(fixture.Window, "RetryServiceButton_Click", fixture.Window, new RoutedEventArgs());
        await WaitUntil(() => fixture.Views.TryGetValue(ServiceId.GitHub, out var view) && view != frozen
            && view.Visibility == Visibility.Visible && !view.CoreWebView2.IsMuted);
        Assert(timer.Elapsed < TimeSpan.FromSeconds(12) && !failures.ContainsKey(ServiceId.GitHub),
            "Try again must open the service again while its old page is still frozen.");

        await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.YouTube)!;
        await WaitUntil(() => !fixture.Views[ServiceId.YouTube].CoreWebView2.IsMuted);
        await fixture.Views[ServiceId.YouTube].CoreWebView2.ExecuteScriptAsync(Freeze);
        await (Task)Invoke(fixture.Window, "SetActiveServiceAsync", ServiceId.GitHub)!;
        Invoke(fixture.Window, "OpenSettings");
        Set(fixture.Window, "isLoadingSettings", true);
        Get<CheckBox>(fixture.Window, "GitHubSetting").IsChecked = false;
        Set(fixture.Window, "isLoadingSettings", false);
        Get<CheckBox>(fixture.Window, "StartupSetting").IsEnabled = false;
        timer.Restart();
        await (Task)Invoke(fixture.Window, "SaveSettingsAsync", Get<CheckBox>(fixture.Window, "GitHubSetting"))!;
        _ = (Task)Invoke(fixture.Window, "CloseSettingsAsync")!;
        Assert(timer.Elapsed < TimeSpan.FromSeconds(5) && !Get<bool>(fixture.Window, "isSettingsOpen"),
            "Home must work while the next service is frozen.");
    });

    private static Task ServiceRecoveryChecks(CoreWebView2Environment environment) => WithLocalPages(environment, async fixture =>
    {
        var view = fixture.Views[ServiceId.GitHub];
        var failures = Get<Dictionary<ServiceId, string>>(fixture.Window, "serviceFailures");
        foreach (var (service, uri, own) in new[]
        {
            (ServiceId.GitHub, "https://gist.github.com/x", true), (ServiceId.LinkedIn, "https://www.linkedin.com/feed/", true),
            (ServiceId.LinkedIn, "https://login.live.com/x", false), (ServiceId.Instagram, "https://www.facebook.com/dialog/oauth", false),
            (ServiceId.Instagram, "https://l.instagram.com/?u=x", false), (ServiceId.Reddit, "https://out.reddit.com/x", false),
            (ServiceId.X, "https://accounts.google.com/x", false), (ServiceId.GitHub, "https://example.com/", false),
        })
            Assert(MainWindow.IsServicePage(service, uri) == own, $"Try again on {uri} must {(own ? "reload it" : "go back")}.");
        view.CoreWebView2.Navigate("https://nothing.invalid/");
        await WaitUntil(() => failures.ContainsKey(ServiceId.GitHub));
        Invoke(fixture.Window, "RetryServiceButton_Click", fixture.Window, new RoutedEventArgs());
        await WaitUntil(() => !failures.ContainsKey(ServiceId.GitHub));
        Assert(view.Visibility == Visibility.Visible && (await view.CoreWebView2.ExecuteScriptAsync("document.body.innerText")).Contains("Local GitHub"),
            "Try again after a dead link must return to the service.");

        // The same for a dead address on the service's own domain, after one more try.
        var domains = ((IReadOnlyDictionary<ServiceId, string[]>)typeof(MainWindow)
            .GetField("ServiceSiteDomains", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!)[ServiceId.GitHub];
        var domain = domains[0];
        domains[0] = "nothing.invalid";
        try
        {
            var ended = 0;
            view.CoreWebView2.NavigationCompleted += (_, _) => ended++;
            view.CoreWebView2.Navigate("https://nothing.invalid/");
            await WaitUntil(() => ended == 1);
            Invoke(fixture.Window, "RetryServiceButton_Click", fixture.Window, new RoutedEventArgs());
            // Impatient key presses during the try are not more failures.
            Refresh(fixture.Window);
            Refresh(fixture.Window);
            await WaitUntil(() => ended == 2);
            await Task.Delay(500);
            Assert(failures.ContainsKey(ServiceId.GitHub) && view.CoreWebView2.Source == "https://nothing.invalid/",
                "The first Try again must load the service's own address again.");
            Invoke(fixture.Window, "RetryServiceButton_Click", fixture.Window, new RoutedEventArgs());
            await WaitUntil(() => !failures.ContainsKey(ServiceId.GitHub));
        }
        finally { domains[0] = domain; }

        // A page that crashes during a try must leave Try again usable at once.
        Get<Dictionary<ServiceId, long>>(fixture.Window, "runningReloads")[ServiceId.GitHub] = Environment.TickCount64;
        _ = view.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.crash", "{}");
        await WaitUntil(() => failures.ContainsKey(ServiceId.GitHub));
        var afterCrash = Stopwatch.StartNew();
        Invoke(fixture.Window, "RetryServiceButton_Click", fixture.Window, new RoutedEventArgs());
        await WaitUntil(() => !failures.ContainsKey(ServiceId.GitHub));
        Assert(afterCrash.Elapsed < TimeSpan.FromSeconds(8), "Try again after a crash must load the page at once.");

        // The engine reports a frozen page only after user input, so this starts from its report.
        await WaitUntil(() => !view.CoreWebView2.IsMuted);
        await view.CoreWebView2.ExecuteScriptAsync("setTimeout(() => { const end = Date.now() + 1500; while (Date.now() < end); }, 0);");
        await Task.Delay(200);
        failures[ServiceId.GitHub] = "Frozen";
        Get<HashSet<ServiceId>>(fixture.Window, "unresponsiveServices").Add(ServiceId.GitHub);
        Invoke(fixture.Window, "UpdateActiveServicePresentation");
        Assert(view.Visibility == Visibility.Hidden, "A frozen page shows the failure screen.");
        await (Task)Invoke(fixture.Window, "ShowServiceWhenItAnswersAsync", ServiceId.GitHub, view)!;
        Assert(!failures.ContainsKey(ServiceId.GitHub) && view.Visibility == Visibility.Visible && !view.CoreWebView2.IsMuted,
            "A page that answers again must return by itself, with sound.");
    });
}
