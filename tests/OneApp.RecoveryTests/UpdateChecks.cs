using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using OneApp;

// The updater against a pretended GitHub. No check uses the network or starts a real Setup.
internal static partial class Program
{
    private static async Task UpdateChecks()
    {
        await Check("Update: only One App's own complete releases count", UpdateReleaseChecks);
        await Check("Update: a newer version downloads, survives a restart and starts Setup", UpdateFlowChecks);
        await Check("Update: a wrong, short, long or broken download never runs", UpdateBadDownloadChecks);
        await Check("Update: a changed Setup file is not started", UpdateChangedFileChecks);
        await Check("Update: checks stay quiet unless the user asked", UpdateCheckFailureChecks);
        await Check("Update: the buttons, the card and the wheel show each state", UpdatePresentationChecks);
        await Check("Update: only the copy that Setup installed updates itself", () =>
        {
            Assert(!Updater.IsInstalledCopy(AppContext.BaseDirectory), "A development build must not look for updates.");
            using var fixture = new UpdateFixture();
            Directory.CreateDirectory(fixture.Folder);
            Assert(!Updater.IsInstalledCopy(fixture.Folder, fixture.Folder), "A folder without Setup's uninstaller is not installed.");
            File.WriteAllText(Path.Combine(fixture.Folder, "unins000.exe"), "");
            Assert(Updater.IsInstalledCopy(fixture.Folder + Path.DirectorySeparatorChar, fixture.Folder), "The installed copy must update itself.");
            Assert(!Updater.IsInstalledCopy(fixture.Folder, fixture.Folder + " 2"), "A copy in another place must not update itself.");
            return Task.CompletedTask;
        });
    }

    /// <summary>Answers as GitHub does, for one release and its Setup file.</summary>
    private sealed class PretendGitHub : HttpMessageHandler
    {
        public string Tag = "v9.9.9";
        public byte[] Setup = RandomNumberGenerator.GetBytes(700_000);
        /// <summary>What the download really gives; the listed file when null.</summary>
        public byte[]? Sent;
        public bool IsOffline;
        /// <summary>An error that nobody planned for.</summary>
        public Exception? Surprise;
        public bool BreaksDownload;
        public TaskCompletionSource? Gate;
        /// <summary>An answer from something between One App and GitHub.</summary>
        public HttpContent? Answer;
        public int Requests;
        public string? UserAgent;

        public string Json(string? address = null, string? digest = null, string name = "OneApp-Setup.exe") => $$"""
            {"tag_name":"{{Tag}}","assets":[{"name":"Other.txt"},{"name":"{{name}}","size":{{Setup.Length}},
            "digest":"{{digest ?? "sha256:" + Convert.ToHexString(SHA256.HashData(Setup)).ToLowerInvariant()}}",
            "browser_download_url":"{{address ?? $"https://github.com/MeltTheManual/one-app/releases/download/{Tag}/OneApp-Setup.exe"}}"}]}
            """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Requests++;
            UserAgent = request.Headers.UserAgent.ToString();
            if (IsOffline) throw new HttpRequestException("offline");
            if (Surprise is not null) throw Surprise;
            if (request.RequestUri!.Host == "api.github.com")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = Answer ?? new StringContent(Json()) };
            if (Gate is not null) await Gate.Task;
            var data = Sent ?? Setup;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = BreaksDownload ? new StreamContent(new BreakingStream(data)) : new ByteArrayContent(data),
            };
        }

        private sealed class BreakingStream(byte[] data) : MemoryStream(data)
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellation = default) =>
                Position > 300_000 ? throw new IOException("The connection ended.") : base.ReadAsync(buffer, cancellation);
        }
    }

    private sealed class UpdateFixture : IDisposable
    {
        public readonly PretendGitHub GitHub = new();
        public readonly string Folder = Path.Combine(Path.GetTempPath(), $"OneApp-update-tests-{Guid.NewGuid():N}");
        public readonly List<ProcessStartInfo> Started = new();
        public bool Starts = true;
        public Exception? StartError;
        public Updater New(string current = "0.3.45.0") => new(new Version(current), Folder, GitHub, info =>
        {
            Started.Add(info);
            if (StartError is not null) throw StartError;
            return Starts;
        });
        public string Setup => Path.Combine(Folder, "OneApp-Setup-9.9.9.exe");
        public void Dispose()
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
    }

    private static Task UpdateReleaseChecks()
    {
        var github = new PretendGitHub();
        UpdateRelease Read(string json) => Updater.ReadRelease(System.Text.Encoding.UTF8.GetBytes(json));
        var release = Read(github.Json());
        Assert(release.Version == new Version(9, 9, 9) && release.Size == github.Setup.Length
            && release.Page.AbsoluteUri == "https://github.com/MeltTheManual/one-app/releases/tag/v9.9.9", "A complete release must be read.");

        void Refuse(string json, string reason)
        {
            try { Read(json); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException(reason);
        }
        Refuse(github.Json(address: "https://github.com.evil.example/MeltTheManual/one-app/releases/download/v9.9.9/OneApp-Setup.exe"), "Another host must not count.");
        Refuse(github.Json(address: "https://github.com/Someone/one-app/releases/download/v9.9.9/OneApp-Setup.exe"), "Another repository must not count.");
        Refuse(github.Json(address: "http://github.com/MeltTheManual/one-app/releases/download/v9.9.9/OneApp-Setup.exe"), "An open connection must not count.");
        Refuse(github.Json(digest: ""), "A file without a SHA-256 must not count.");
        Refuse(github.Json(digest: "sha256:1234"), "A short SHA-256 must not count.");
        Refuse(github.Json(name: "Setup.exe"), "Another file must not count.");
        Refuse("""{"tag_name":"v9.9.9"}""", "A release without files must not count.");
        Refuse("""{"tag_name":"v9.9.9","assets":[1]}""", "Strange assets must not count.");
        foreach (var tag in new[] { "9.9.9", "v9.9", "v9.9.9-beta", "v9.9.9/../x", "latest", "" })
            Refuse(new PretendGitHub { Tag = tag }.Json(), $"The tag '{tag}' must not count.");
        Refuse("[]", "A list is not a release.");
        foreach (var size in new[] { "null", "\"700000\"", "0", "-1", "1.5", "99999999999" })
            Refuse(github.Json().Replace($"\"size\":{github.Setup.Length}", $"\"size\":{size}"), $"The size {size} must not count.");
        return Task.CompletedTask;
    }

    private static async Task UpdateFlowChecks()
    {
        using var fixture = new UpdateFixture();
        Directory.CreateDirectory(fixture.Folder);
        var old = Path.Combine(fixture.Folder, "OneApp-Setup-0.3.40.exe");
        File.WriteAllText(old, "old");

        var same = fixture.New("9.9.9.0");
        Assert(await same.CheckAsync(quiet: true) && same.Phase == UpdatePhase.UpToDate && !same.HasUpdate, "The same version is not an update.");
        var newer = fixture.New("9.10.0.0");
        await newer.CheckAsync(quiet: true);
        Assert(newer.Phase == UpdatePhase.UpToDate, "An older release is not an update.");

        var updater = fixture.New();
        await updater.CheckAsync(quiet: true);
        Assert(updater.Phase == UpdatePhase.Available && updater.HasUpdate, "A newer release is an update.");
        Assert(fixture.GitHub.UserAgent == "OneApp/0.3.45", "Requests name only the app and its version.");
        Assert(!File.Exists(old), "Old Setup files must go.");
        Assert(!File.Exists(fixture.Setup) && fixture.Started.Count == 0, "A check must not download or start anything.");
        Assert(!await updater.StartSetupAsync() && fixture.Started.Count == 0, "Setup cannot start before its download.");

        var seen = new List<double>();
        updater.Changed += () => { if (updater.Phase == UpdatePhase.Downloading) seen.Add(updater.Progress); };
        await updater.DownloadAsync();
        Assert(updater.Phase == UpdatePhase.Ready && File.ReadAllBytes(fixture.Setup).SequenceEqual(fixture.GitHub.Setup), "The download must be complete.");
        Assert(seen.Count > 2 && seen.SequenceEqual(seen.Order()) && seen.All(value => value is >= 0 and <= 1), "The progress must only grow.");
        Assert(Directory.GetFiles(fixture.Folder).Length == 1, "Only the finished file may stay.");

        var requests = fixture.GitHub.Requests;
        Assert(await updater.CheckAsync(quiet: true) && updater.Phase == UpdatePhase.Ready && fixture.GitHub.Requests == requests,
            "A later check must not disturb a finished download.");

        var restarted = fixture.New();
        await restarted.CheckAsync(quiet: true);
        Assert(restarted.Phase == UpdatePhase.Ready, "After a restart the finished download must still count.");
        fixture.Starts = false;
        Assert(!await restarted.StartSetupAsync() && restarted.Phase == UpdatePhase.StartFailed, "One App must stay open when Setup does not start.");
        fixture.StartError = new NotSupportedException("surprise");
        Assert(!await restarted.StartSetupAsync() && restarted.Phase == UpdatePhase.StartFailed, "An unknown error must not end One App when Setup starts.");
        fixture.StartError = null;
        fixture.Starts = true;
        Assert(await restarted.StartSetupAsync(), "The second try must start Setup.");
        var info = fixture.Started[^1];
        Assert(info.FileName == fixture.Setup && info.Arguments.Contains($"/WAITPID={Environment.ProcessId}")
            && info.Arguments.Contains("!desktopicon") && info.Arguments.Contains("/NOCANCEL") && !info.UseShellExecute,
            "Setup must wait for this copy, add no Desktop shortcut and not stop in the middle.");
    }

    private static async Task UpdateBadDownloadChecks()
    {
        using var fixture = new UpdateFixture();
        var changed = fixture.GitHub.Setup.ToArray();
        changed[^1] ^= 1;
        var updater = fixture.New();
        await updater.CheckAsync(quiet: true);
        foreach (var (data, reason) in new[]
        {
            (changed, "changed"), (fixture.GitHub.Setup[..^1], "short"), (fixture.GitHub.Setup.Append((byte)0).ToArray(), "long"), (Array.Empty<byte>(), "empty"),
        })
        {
            fixture.GitHub.Sent = data;
            await updater.DownloadAsync();
            Assert(updater.Phase == UpdatePhase.DownloadFailed && Directory.GetFiles(fixture.Folder).Length == 0, $"A {reason} download must not stay.");
            Assert(!await updater.StartSetupAsync() && fixture.Started.Count == 0, $"A {reason} download must not start.");
        }
        fixture.GitHub.Sent = null;
        fixture.GitHub.BreaksDownload = true;
        await updater.DownloadAsync();
        Assert(updater.Phase == UpdatePhase.DownloadFailed && Directory.GetFiles(fixture.Folder).Length == 0, "A broken download must not stay.");
        await updater.CheckAsync(quiet: true);
        Assert(updater.Phase == UpdatePhase.DownloadFailed, "A quiet check must not hide the failure.");
        fixture.GitHub.BreaksDownload = false;
        fixture.GitHub.Surprise = new NotSupportedException("surprise");
        await updater.DownloadAsync();
        Assert(updater.Phase == UpdatePhase.DownloadFailed, "An unknown error must not end One App during a download.");
        Assert(!await fixture.New().CheckAsync(quiet: true), "An unknown error must not end One App at start.");
        fixture.GitHub.Surprise = null;
        await updater.DownloadAsync();
        Assert(updater.Phase == UpdatePhase.Ready, "Try again must finish the download.");
    }

    private static async Task UpdateChangedFileChecks()
    {
        using var fixture = new UpdateFixture();
        var updater = fixture.New();
        await updater.CheckAsync(quiet: true);
        await updater.DownloadAsync();
        var changed = fixture.GitHub.Setup.ToArray();
        changed[0] ^= 1;
        File.WriteAllBytes(fixture.Setup, changed);
        Assert(!await updater.StartSetupAsync() && fixture.Started.Count == 0 && updater.Phase == UpdatePhase.DownloadFailed,
            "A file that changed after the download must not start.");
        await updater.DownloadAsync();
        File.Delete(fixture.Setup);
        Assert(!await updater.StartSetupAsync() && updater.Phase == UpdatePhase.DownloadFailed, "A missing file must be downloaded again.");
        await updater.DownloadAsync();
        Assert(await updater.StartSetupAsync(), "The new download must start.");
    }

    private static async Task UpdateCheckFailureChecks()
    {
        using var fixture = new UpdateFixture();
        fixture.GitHub.IsOffline = true;
        var updater = fixture.New();
        Assert(!await updater.CheckAsync(quiet: true) && updater.Phase == UpdatePhase.Idle, "A quiet check must not show a failure.");
        Assert(!await updater.CheckAsync(quiet: false) && updater.Phase == UpdatePhase.CheckFailed, "A check by the user must show its failure.");
        fixture.GitHub.IsOffline = false;
        foreach (var charset in new[] { "utf8", "windows-1256", "nonsense" })
        {
            var page = new ByteArrayContent("<html>Blocked</html>"u8.ToArray());
            page.Headers.TryAddWithoutValidation("Content-Type", $"text/html; charset={charset}");
            fixture.GitHub.Answer = page;
            Assert(!await updater.CheckAsync(quiet: true), $"A block page in {charset} must only fail the check.");
        }
        fixture.GitHub.Answer = null;
        var both = new[] { updater.CheckAsync(quiet: true), updater.CheckAsync(quiet: false) };
        Assert(updater.Phase == UpdatePhase.Checking, "The user must see that the check runs.");
        await Task.WhenAll(both);
        Assert(updater.Phase == UpdatePhase.Available, "Two checks at once must end with one result.");
        fixture.GitHub.IsOffline = true;
        await updater.CheckAsync(quiet: true);
        Assert(updater.Phase == UpdatePhase.Available, "A failed quiet check must keep the known update.");
    }

    private static async Task UpdatePresentationChecks()
    {
        using var update = new UpdateFixture();
        using var fixture = new Fixture();
        var window = fixture.Window;
        var card = Get<FrameworkElement>(window, "SettingsUpdateCard");
        var cards = Get<StackPanel>(window, "SettingsContent").Children;
        var start = Get<Button>(window, "StartUpdateButton");
        var button = Get<Button>(window, "UpdateCardButton");
        var dot = Get<FrameworkElement>(window, "SettingsGearDot");
        var gear = Get<FrameworkElement>(window, "SettingsGear");
        Assert(card.Visibility == Visibility.Collapsed && start.Visibility == Visibility.Collapsed && dot.Visibility == Visibility.Collapsed,
            "A copy without an updater must not show update controls.");

        var updater = update.New();
        window.UseUpdater(updater, checkNow: false);
        Assert(card.Visibility == Visibility.Visible && (string)button.Content == "Check for updates" && start.Visibility == Visibility.Collapsed,
            "Without an update, only Settings has a button.");
        Assert(cards.IndexOf(card) > cards.IndexOf(Get<UIElement>(window, "SettingsGuideCard")), "Without an update the card comes last.");

        void Click(Button target) => target.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        async Task Until(UpdatePhase phase)
        {
            for (var i = 0; i < 200 && updater.Phase != phase; i++) await Task.Delay(20);
            Assert(updater.Phase == phase, $"Expected {phase}, but it is {updater.Phase}.");
        }
        Click(button);
        await Until(UpdatePhase.Available);
        Assert((string)start.Content == "Update to 9.9.9" && (string)button.Content == "Update to 9.9.9"
            && start.Visibility == Visibility.Visible && dot.Visibility == Visibility.Visible, "An update must show in all three places.");
        Assert(AutomationProperties.GetName(gear) == "Settings, update available", "A screen reader must get the update too.");
        Assert(cards.IndexOf(card) < cards.IndexOf(Get<UIElement>(window, "SettingsServicesCard")), "A waiting update comes first in Settings.");

        update.GitHub.Gate = new TaskCompletionSource();
        Click(start);
        var running = update.GitHub.Requests;
        Click(start);
        Click(button);
        Assert(((string)start.Content).StartsWith("Downloading") && !start.IsHitTestVisible && !button.IsHitTestVisible
            && update.GitHub.Requests <= running + 1, "A running download cannot start twice.");
        update.GitHub.Sent = new byte[5];
        update.GitHub.Gate.SetResult();
        await Until(UpdatePhase.DownloadFailed);
        Assert((string)start.Content == "Try update again" && start.IsHitTestVisible, "A failed download must offer Try again.");
        update.GitHub.Sent = null;
        Click(start);
        await Until(UpdatePhase.Ready);
        Assert((string)start.Content == "Restart to update" && (string)button.Content == "Restart to update" && start.IsHitTestVisible,
            "A finished download waits for the user.");
        Assert(update.Started.Count == 0, "Setup must not start without the last click.");
        update.Starts = false;
        Click(button);
        await Until(UpdatePhase.StartFailed);
        Assert(update.Started.Count == 1 && (string)button.Content == "Try again" && !Get<bool>(window, "isClosed"),
            "One App must stay open when Setup does not start.");
    }

    private static async Task UpdateLiveChecks()
    {
        using var fixture = new UpdateFixture();
        var updater = new Updater(new Version(0, 0, 1), fixture.Folder, new SocketsHttpHandler(), _ => false);
        Assert(await updater.CheckAsync(quiet: false) && updater.Phase == UpdatePhase.Available, "GitHub must list a usable release.");
        await updater.DownloadAsync();
        Assert(updater.Phase == UpdatePhase.Ready, "The public Setup must match its SHA-256.");
        Console.WriteLine($"Latest public release: {updater.Release!.Version}, {updater.Release.Sha256}");
    }

    private static async Task UpdatePreview()
    {
        using var update = new UpdateFixture();
        using var fixture = new Fixture();
        var window = fixture.Window;
        var updater = update.New();
        window.UseUpdater(updater, checkNow: false);
        window.Opacity = 1;
        window.Show();
        Set(window, "hasInitializationStarted", false);
        Invoke(window, "OpenStartChooser");
        var folder = Path.Combine(Environment.CurrentDirectory, "artifacts", $"update-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var chooser = Get<FrameworkElement>(window, "StartChooserPanel");
        var settings = Get<FrameworkElement>(window, "SettingsPanel");

        async Task Save(string name)
        {
            foreach (var (width, height) in new[] { (1280, 800), (540, 460) })
                foreach (var showsSettings in new[] { false, true })
                {
                    chooser.Visibility = showsSettings ? Visibility.Collapsed : Visibility.Visible;
                    settings.Visibility = showsSettings ? Visibility.Visible : Visibility.Collapsed;
                    window.WindowState = WindowState.Normal;
                    window.Width = width;
                    window.Height = height;
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    if (showsSettings && !updater.HasUpdate) Get<FrameworkElement>(window, "SettingsUpdateCard").BringIntoView();
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(window);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var stream = File.Create(Path.Combine(folder, $"{name}-{(showsSettings ? "settings" : "start")}-{width}.png"));
                    encoder.Save(stream);
                }
        }
        await updater.CheckAsync(quiet: true);
        await Save("1-available");
        updater.GetType().GetProperty("Progress")!.SetValue(updater, 0.43);
        updater.GetType().GetProperty("Phase")!.SetValue(updater, UpdatePhase.Downloading);
        Invoke(window, "UpdateUpdatePresentation");
        await Save("2-downloading");
        updater.GetType().GetProperty("Phase")!.SetValue(updater, UpdatePhase.DownloadFailed);
        await updater.DownloadAsync();
        await Save("3-ready");
        update.Starts = false;
        await updater.StartSetupAsync();
        await Save("4-failed");
        updater.GetType().GetProperty("Release")!.SetValue(updater, null);
        updater.GetType().GetProperty("Phase")!.SetValue(updater, UpdatePhase.UpToDate);
        Invoke(window, "UpdateUpdatePresentation");
        await Save("5-newest");
        Console.WriteLine($"Update preview: {folder}");
    }
}
