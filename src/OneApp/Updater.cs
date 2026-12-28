using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OneApp;

internal enum UpdatePhase
{
    /// <summary>Not known yet.</summary>
    Idle,
    Checking,
    CheckFailed,
    UpToDate,
    Available,
    Downloading,
    DownloadFailed,
    /// <summary>The checked Setup file is on this PC.</summary>
    Ready,
    Starting,
    StartFailed,
}

/// <summary>A newer version and the Setup file that GitHub lists for it.</summary>
internal sealed record UpdateRelease(Version Version, Uri Setup, long Size, string Sha256, Uri Page);

/// <summary>
/// Finds a newer One App on its GitHub releases page, downloads its Setup and starts it. A Setup file
/// runs only when its address belongs to One App's own releases and its SHA-256 is the one that
/// GitHub lists. Nothing downloads or installs without a click.
/// Use it from the UI thread; <see cref="Changed"/> comes back on that thread.
/// </summary>
internal sealed partial class Updater
{
    internal const string ReleasesAddress = "https://github.com/MeltTheManual/one-app/releases/";
    private const string LatestReleaseAddress = "https://api.github.com/repos/MeltTheManual/one-app/releases/latest";
    private const string SetupName = "OneApp-Setup.exe";
    private const long LargestSetup = 500L * 1024 * 1024;
    private static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(20);
    // No limit for the whole download, only for a connection that stops.
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(30);

    private readonly Version current;
    private readonly string folder;
    private readonly HttpClient http;
    private readonly Func<ProcessStartInfo, bool> start;
    private bool isCheckRunning;
    private bool showsCheck;

    public UpdatePhase Phase { get; private set; }
    public UpdateRelease? Release { get; private set; }
    /// <summary>From 0 to 1 while a download runs.</summary>
    public double Progress { get; private set; }
    /// <summary>An update waits for the user, in any state of its download.</summary>
    public bool HasUpdate => Release is not null;

    // The user chose this version; a check must not change it any more.
    private bool IsPastChoice => Phase is UpdatePhase.Downloading or UpdatePhase.Ready or UpdatePhase.Starting or UpdatePhase.StartFailed;

    public event Action? Changed;

    public Updater() : this(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OneApp", "Updates"),
        new SocketsHttpHandler(), info =>
        {
            using var process = Process.Start(info);
            return process is not null;
        })
    { }

    internal Updater(Version current, string folder, HttpMessageHandler handler, Func<ProcessStartInfo, bool> start)
    {
        this.current = ThreeParts(current);
        this.folder = folder;
        this.start = start;
        http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        // GitHub refuses requests without a name. This names the app and its version only.
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"OneApp/{this.current}");
    }

    /// <summary>
    /// Only a copy that Setup installed can be replaced by Setup. A development build does not
    /// look for updates.
    /// </summary>
    internal static bool IsInstalledCopy(string appFolder) => IsInstalledCopy(appFolder,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "One App"));

    internal static bool IsInstalledCopy(string appFolder, string setupFolder) =>
        string.Equals(Path.TrimEndingDirectorySeparator(appFolder), setupFolder, StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(appFolder, "unins000.exe"));

    /// <summary>Returns false when the check failed.</summary>
    /// <param name="quiet">A check that the user did not ask for shows only an update, never a failure.</param>
    public async Task<bool> CheckAsync(bool quiet)
    {
        if (IsPastChoice) return true;
        if (!quiet)
        {
            showsCheck = true;
            Set(UpdatePhase.Checking);
        }
        // The check that already runs shows its result to the user too.
        if (isCheckRunning) return true;
        isCheckRunning = true;
        try
        {
            var latest = await Task.Run(FindLatestAsync);
            // The user can have started a download of the version that was already known.
            if (IsPastChoice) return true;
            if (latest.Version <= current)
            {
                Release = null;
                _ = Task.Run(() => DeleteOldFiles(null));
                Set(UpdatePhase.UpToDate);
                return true;
            }
            var isDownloaded = await Task.Run(() =>
            {
                DeleteOldFiles(SetupPath(latest));
                return IsExpectedFile(SetupPath(latest), latest);
            });
            if (IsPastChoice) return true;
            var keepsFailure = Phase == UpdatePhase.DownloadFailed && Release == latest;
            Release = latest;
            Set(isDownloaded ? UpdatePhase.Ready : keepsFailure ? UpdatePhase.DownloadFailed : UpdatePhase.Available);
            return true;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            if (showsCheck && Phase == UpdatePhase.Checking) Set(UpdatePhase.CheckFailed);
            return false;
        }
        finally
        {
            isCheckRunning = false;
            showsCheck = false;
        }
    }

    public async Task DownloadAsync()
    {
        if (Release is not { } release || Phase is not (UpdatePhase.Available or UpdatePhase.DownloadFailed)) return;
        Progress = 0;
        Set(UpdatePhase.Downloading);
        var progress = new Progress<double>(value =>
        {
            // The last reports can arrive after the download ended.
            if (Phase != UpdatePhase.Downloading) return;
            Progress = value;
            Changed?.Invoke();
        });
        try
        {
            await Task.Run(() => DownloadAsync(release, progress));
            Set(UpdatePhase.Ready);
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            Set(UpdatePhase.DownloadFailed);
        }
    }

    /// <summary>
    /// Starts Setup, which waits until this copy of One App has ended, installs the update and opens
    /// One App again. Returns true when the caller must quit now.
    /// </summary>
    public async Task<bool> StartSetupAsync()
    {
        if (Release is not { } release || Phase is not (UpdatePhase.Ready or UpdatePhase.StartFailed)) return false;
        Set(UpdatePhase.Starting);
        var path = SetupPath(release);
        try
        {
            var (isExpected, isStarted) = await Task.Run(() =>
            {
                // The open file cannot be changed between this check and the start.
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (!IsExpectedFile(file, release)) return (false, false);
                return (true, start(new ProcessStartInfo(path, SetupArguments(Environment.ProcessId))
                {
                    UseShellExecute = false,
                    WorkingDirectory = folder,
                }));
            });
            // A changed file is not used; the user can download it again.
            if (!isExpected) Set(UpdatePhase.DownloadFailed);
            else if (!isStarted) Set(UpdatePhase.StartFailed);
            return isStarted;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Set(UpdatePhase.DownloadFailed);
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception || IsExpectedFailure(ex))
        {
            // Windows or a security program did not let Setup run.
            Set(UpdatePhase.StartFailed);
            return false;
        }
    }

    /// <summary>
    /// /SILENT shows only the progress window. It has no Cancel, because Setup does not put back the
    /// files that it already replaced. An update never adds a Desktop shortcut.
    /// </summary>
    internal static string SetupArguments(int processId) =>
        $"/SILENT /NOCANCEL /NORESTART /MERGETASKS=\"!desktopicon\" /WAITPID={processId}";

    private async Task<UpdateRelease> FindLatestAsync()
    {
        using var limit = new CancellationTokenSource(CheckLimit);
        using var response = await http.GetAsync(LatestReleaseAddress, limit.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        // Bytes, because a network filter can answer with a text encoding that .NET does not know.
        return ReadRelease(await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false));
    }

    /// <summary>Reads GitHub's answer. Throws <see cref="InvalidDataException"/> when it is not usable.</summary>
    internal static UpdateRelease ReadRelease(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (Text(root, "tag_name") is not { } tag || !TagPattern().IsMatch(tag) || !Version.TryParse(tag[1..], out var version))
            throw new InvalidDataException("The release has no usable version.");
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (Text(asset, "name") != SetupName) continue;
                var address = $"{ReleasesAddress}download/{tag}/{SetupName}";
                if (Text(asset, "browser_download_url") == address
                    && Text(asset, "digest") is { } digest && DigestPattern().IsMatch(digest)
                    && asset.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var bytes)
                    && bytes is > 0 and <= LargestSetup)
                    return new UpdateRelease(version, new Uri(address), bytes, digest["sha256:".Length..].ToLowerInvariant(),
                        new Uri($"{ReleasesAddress}tag/{tag}"));
            }
        }
        throw new InvalidDataException("The release has no usable Setup file.");
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task DownloadAsync(UpdateRelease release, IProgress<double> progress)
    {
        Directory.CreateDirectory(folder);
        var path = SetupPath(release);
        var partial = path + ".download";
        try
        {
            using var silence = new CancellationTokenSource(SilenceLimit);
            using var response = await http.GetAsync(release.Setup, HttpCompletionOption.ResponseHeadersRead, silence.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using (var source = await response.Content.ReadAsStreamAsync(silence.Token).ConfigureAwait(false))
            using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[128 * 1024];
                long done = 0;
                var shown = 0;
                while (true)
                {
                    silence.CancelAfter(SilenceLimit);
                    var count = await source.ReadAsync(buffer, silence.Token).ConfigureAwait(false);
                    if (count == 0) break;
                    done += count;
                    if (done > release.Size) throw new InvalidDataException("The download is longer than expected.");
                    hash.AppendData(buffer, 0, count);
                    await target.WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
                    var percent = (int)(done * 100 / release.Size);
                    if (percent == shown) continue;
                    shown = percent;
                    progress.Report(percent / 100d);
                }
                if (done != release.Size || Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant() != release.Sha256)
                    throw new InvalidDataException("The download is not the expected file.");
            }
            File.Move(partial, path, overwrite: true);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    private string SetupPath(UpdateRelease release) => Path.Combine(folder, $"OneApp-Setup-{release.Version}.exe");

    private static bool IsExpectedFile(string path, UpdateRelease release)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return IsExpectedFile(file, release);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsExpectedFile(FileStream file, UpdateRelease release) =>
        file.Length == release.Size && Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant() == release.Sha256;

    // Setup files of versions that are already installed or replaced by a newer one.
    private void DeleteOldFiles(string? keep)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.EnumerateFiles(folder, "OneApp-Setup-*"))
                if (!string.Equals(path, keep, StringComparison.OrdinalIgnoreCase)) TryDelete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next check tries again.
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Setup can still use its file for a moment; the next check tries again.
        }
    }

    private void Set(UpdatePhase phase)
    {
        Phase = phase;
        Changed?.Invoke();
    }

    private static Version ThreeParts(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));

    private static bool IsExpectedFailure(Exception ex) => ex is HttpRequestException or OperationCanceledException
        or IOException or InvalidDataException or InvalidOperationException or JsonException or UnauthorizedAccessException;

    [GeneratedRegex(@"\Av\d{1,5}\.\d{1,5}\.\d{1,5}\z")]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"\Asha256:[0-9a-fA-F]{64}\z")]
    private static partial Regex DigestPattern();
}
