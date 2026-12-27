using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace OneApp;

// The lyrics window: reads the song from the Spotify page and finds its lyrics on LRCLIB.
// Nothing here runs while the window is closed.
public partial class MainWindow
{
    private static readonly TimeSpan LyricsPollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LyricsRetryDelay = TimeSpan.FromSeconds(30);
    private readonly LyricsClient lyricsClient = new();
    private LyricsWindow? lyricsWindow;
    private DispatcherTimer? lyricsPollTimer;
    private CancellationTokenSource? lyricsLookup;
    private string? lyricsTrackKey;
    private long lyricsRetryAt;
    // The song length of the last lookup, and a different length that the next reading must confirm.
    private double? lyricsLookupDuration;
    private double? lyricsNewDuration;
    private static readonly TimeSpan LyricsReadLimit = TimeSpan.FromSeconds(5);
    private bool isLyricsPolling;
    private bool isLyricsHovered;
    private bool lyricsHiddenWithTray;

    private bool IsLyricsWindowOpen => lyricsWindow is not null;

    private string LyricsActionLabel => IsLyricsWindowOpen ? "Close lyrics" : "Lyrics";

    private void UpdateLyricsActionPresentation()
    {
        LyricsControl.Visibility = preferences.EnabledServices.Contains(ServiceId.Spotify)
            ? Visibility.Visible : Visibility.Collapsed;
        LyricsControl.ToolTip = LyricsActionLabel;
        System.Windows.Automation.AutomationProperties.SetName(LyricsControl, LyricsActionLabel);
    }

    private void SetLyricsHovered(bool selected)
    {
        isLyricsHovered = selected;
        LyricsControl.Background = new SolidColorBrush(selected
            ? System.Windows.Media.Color.FromRgb(0x16, 0x35, 0x3A)
            : System.Windows.Media.Color.FromArgb(0xEB, 0x0E, 0x16, 0x26));
        LyricsControl.BorderBrush = new SolidColorBrush(selected
            ? System.Windows.Media.Color.FromRgb(0x5C, 0xF0, 0xE0)
            : System.Windows.Media.Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        WheelRoot.Cursor = selected || isSettingsHovered || isFullscreenHovered
            ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
    }

    private async Task SelectLyricsFromSwitcherAsync()
    {
        isSwitcherShortcutHeld = false;
        await CloseSwitcherWithAnimationAsync();
        ToggleLyricsWindow();
    }

    private void ToggleLyricsWindow()
    {
        if (IsLyricsWindowOpen) CloseLyricsWindow();
        else OpenLyricsWindow();
    }

    private void OpenLyricsWindow()
    {
        if (isClosed || lyricsWindow is not null || !preferences.EnabledServices.Contains(ServiceId.Spotify)) return;
        // By design, the window opens at its default place and size every time.
        var window = new LyricsWindow(null);
        window.CloseRequested += CloseLyricsWindow;
        // Alt+F4 closes the window without its own X button.
        window.Closed += (_, _) => { if (ReferenceEquals(window, lyricsWindow)) CloseLyricsWindow(); };
        lyricsWindow = window;
        lyricsTrackKey = null;
        lyricsRetryAt = 0;
        window.Show();
        if (lyricsPollTimer is null)
        {
            lyricsPollTimer = new DispatcherTimer { Interval = LyricsPollInterval };
            lyricsPollTimer.Tick += async (_, _) => await PollNowPlayingAsync();
        }
        lyricsPollTimer.Start();
        _ = PollNowPlayingAsync();
    }

    private void CloseLyricsWindow()
    {
        lyricsHiddenWithTray = false;
        if (lyricsWindow is not { } window) return;
        lyricsWindow = null;
        lyricsPollTimer?.Stop();
        CancelLyricsLookup();
        lyricsTrackKey = null;
        window.Close();
    }

    // Closing to the tray stops Spotify, so the lyrics leave too and come back with One App.
    private void HideLyricsWithTray()
    {
        if (!IsLyricsWindowOpen) return;
        CloseLyricsWindow();
        lyricsHiddenWithTray = true;
    }

    private void ShowLyricsAfterTray()
    {
        if (!lyricsHiddenWithTray) return;
        lyricsHiddenWithTray = false;
        OpenLyricsWindow();
    }

    private static async Task AddNowPlayingHookAsync(Microsoft.Web.WebView2.Wpf.WebView2 view)
    {
        try
        {
            await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(NowPlaying.HookScript);
        }
        catch (Exception)
        {
            // Without the hook, the lyrics window still reads the song from the page.
        }
    }

    private async Task PollNowPlayingAsync()
    {
        if (lyricsWindow is not { } window) return;
        if (!isInitializationComplete || requiresViewRestart || isClosed
            || !views.TryGetValue(ServiceId.Spotify, out var view)
            || serviceFailures.ContainsKey(ServiceId.Spotify))
        {
            ShowLyricsMessage(window, "Open Spotify in One App.",
                "Hold Ctrl+Space and choose Spotify. The lyrics show here while a song plays.");
            return;
        }

        // A hidden Spotify that may not keep playing was paused by One App. Reading its page
        // would only bring its memory back, so the window waits.
        if (!KeepsFullMemory(ServiceId.Spotify))
        {
            window.StopPlayback();
            if (lyricsTrackKey is null)
                ShowLyricsMessage(window, "Spotify is paused.", "Go back to Spotify in One App and press Play.");
            return;
        }

        NowPlaying? song;
        if (isLyricsPolling) return;
        isLyricsPolling = true;
        try
        {
            song = NowPlaying.Parse(await RunPageScriptAsync(view.CoreWebView2, NowPlaying.Script).WaitAsync(LyricsReadLimit));
        }
        catch (Exception)
        {
            // The page is changing or the engine stopped; the next reading tries again.
            song = null;
        }
        finally { isLyricsPolling = false; }

        if (song is null || !ReferenceEquals(window, lyricsWindow)) return;
        if (!song.HasSong)
        {
            ShowLyricsMessage(window, "Play a song in Spotify.", "Its lyrics show here while it plays.");
            return;
        }

        if (song.TrackKey != lyricsTrackKey)
        {
            lyricsTrackKey = song.TrackKey;
            window.SetSong(song.Title, song.Artist);
            window.SetPlayback(song.Position, song.Duration, song.IsPlaying);
            await FindLyricsAsync(window, song);
            return;
        }

        window.SetPlayback(song.Position, song.Duration, song.IsPlaying);
        if (IsNewSongLength(song.Duration))
        {
            await FindLyricsAsync(window, song);
            return;
        }
        if (lyricsRetryAt != 0 && Environment.TickCount64 >= lyricsRetryAt && lyricsLookup is null)
            await FindLyricsAsync(window, song);
    }

    // Just after a song change, Spotify can still report the old song's length. The lookup needs
    // the real one, so a length that stays different for two readings starts the lookup again.
    private bool IsNewSongLength(double? duration)
    {
        static bool Differs(double? a, double? b) => a is null || b is null || Math.Abs(a.Value - b.Value) > 3;
        if (duration is not (> 1 and < 3600) || !Differs(duration, lyricsLookupDuration))
        {
            lyricsNewDuration = null;
            return false;
        }
        var confirmed = !Differs(duration, lyricsNewDuration);
        lyricsNewDuration = confirmed ? null : duration;
        return confirmed;
    }

    private void ShowLyricsMessage(LyricsWindow window, string title, string detail)
    {
        if (window.IsShowingMessage && window.MessageText == title && lyricsTrackKey is null) return;
        CancelLyricsLookup();
        lyricsTrackKey = null;
        lyricsRetryAt = 0;
        window.SetSong("Lyrics", "Spotify in One App");
        window.SetPlayback(null, null, false);
        window.ShowMessage(title, detail);
    }

    private async Task FindLyricsAsync(LyricsWindow window, NowPlaying song)
    {
        CancelLyricsLookup();
        lyricsRetryAt = 0;
        lyricsLookupDuration = song.Duration;
        lyricsNewDuration = null;
        var cancellation = new CancellationTokenSource();
        lyricsLookup = cancellation;
        window.ShowMessage("Finding lyrics…", "");
        LyricsLookup result;
        try
        {
            result = await lyricsClient.FindAsync(song, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            // An unexpected answer must never stop One App; it counts as a failed lookup.
            result = new LyricsLookup(LyricsLookupStatus.Failed);
        }
        finally
        {
            if (ReferenceEquals(lyricsLookup, cancellation)) lyricsLookup = null;
            cancellation.Dispose();
        }

        if (!ReferenceEquals(window, lyricsWindow) || lyricsTrackKey != song.TrackKey) return;
        switch (result)
        {
            case { Status: LyricsLookupStatus.Found, Lyrics: { IsInstrumental: true } }:
                window.ShowMessage("This song has no words.", "LRCLIB lists it as an instrumental.");
                break;
            case { Status: LyricsLookupStatus.Found, Lyrics: { } lyrics }:
                window.ShowLyrics(lyrics);
                break;
            case { Status: LyricsLookupStatus.NotFound }:
                window.ShowMessage("No lyrics found for this song.",
                    "LRCLIB does not have its lyrics yet. One App looks again when the next song starts.");
                break;
            default:
                var wait = result.RetryAfter is { } delay && delay > LyricsRetryDelay ? delay : LyricsRetryDelay;
                lyricsRetryAt = Environment.TickCount64 + (long)wait.TotalMilliseconds;
                window.ShowMessage("The lyrics could not load.",
                    $"Check your internet connection. One App tries again in {Math.Ceiling(wait.TotalSeconds)} seconds.");
                break;
        }
    }

    private void CancelLyricsLookup()
    {
        var pending = lyricsLookup;
        lyricsLookup = null;
        pending?.Cancel();
    }
}
