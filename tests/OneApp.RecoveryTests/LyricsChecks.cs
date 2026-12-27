using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OneApp;

// Checks for the lyrics window. They use local pages and made-up songs only; the
// LRCLIB check needs the network and runs only with --lyrics-live.
internal static partial class Program
{
    private static LyricsResult SampleLyrics(int lines = 30, double step = 2) =>
        new(Enumerable.Range(0, lines)
            .Select(i => new LyricLine(TimeSpan.FromSeconds(i * step), i == 4
                ? "every bend and every gate and every mile we said we would not count again tonight"
                : $"Made-up line number {i + 1}"))
            .ToList(), true, false);

    private static Task LyricsParseChecks()
    {
        var synced = Lrc.Parse("[ar:Someone]\n[00:12.50] Second\n[00:01.00][00:30.00] First and again\n[00:20.00]\n", "Plain text", false)!;
        Assert(synced.IsSynced && synced.Lines.Count == 4, "Timed lyrics must win over plain lyrics and repeat tagged lines.");
        Assert(synced.Lines[0].Time == TimeSpan.FromSeconds(1) && synced.Lines[1].Text == "Second"
            && synced.Lines[2].Text.Length == 0 && synced.Lines[3].Time == TimeSpan.FromSeconds(30),
            "Timed lines must be sorted, with an empty line kept as a pause.");
        Assert(synced.LineIndexAt(TimeSpan.FromSeconds(0.5)) == -1 && synced.LineIndexAt(TimeSpan.FromSeconds(1)) == 0
            && synced.LineIndexAt(TimeSpan.FromSeconds(13)) == 1 && synced.LineIndexAt(TimeSpan.FromSeconds(99)) == 3,
            "The current line must be the last line that has started.");
        var shifted = Lrc.Parse("[offset:+500]\n[00:02.00] Early", null, false)!;
        Assert(shifted.Lines[0].Time == TimeSpan.FromSeconds(1.5), "A positive LRC offset must show lines earlier.");
        var colon = Lrc.Parse("[01:02:50] Colon hundredths", null, false)!;
        Assert(colon.Lines[0].Time == TimeSpan.FromSeconds(62.5), "The [mm:ss:xx] form must also parse.");
        var plain = Lrc.Parse(null, "\r\n\nLine one\n\n\nLine two\n\n", false)!;
        Assert(!plain.IsSynced && plain.Lines.Select(l => l.Text).SequenceEqual(new[] { "Line one", "", "Line two" })
            && plain.LineIndexAt(TimeSpan.FromSeconds(5)) == -1,
            "Plain lyrics must keep one blank line between verses and have no current line.");
        Assert(Lrc.Parse("[00:01.00]\n[00:02.00]", "Plain", false)!.IsSynced == false,
            "Timed lyrics with no words must fall back to the plain lyrics.");
        Assert(Lrc.Parse(null, null, true)!.IsInstrumental, "An instrumental must be reported as one.");
        Assert(Lrc.Parse(null, "  \n ", false) is null, "Empty lyrics must count as not found.");
        using var none = JsonDocument.Parse("{\"syncedLyrics\":null,\"plainLyrics\":null,\"instrumental\":false}");
        Assert(LyricsClient.ToLookup(none.RootElement).Status == LyricsLookupStatus.NotFound,
            "An LRCLIB record without lyrics must count as not found.");
        return Task.CompletedTask;
    }

    private static Task LyricsTitleChecks()
    {
        Assert(LyricsClient.CleanTitle("Porch Light - Remastered 2011") == "Porch Light", "A version suffix must be removed.");
        Assert(LyricsClient.CleanTitle("Porch Light (feat. Someone Else)") == "Porch Light", "Featured artists must be removed.");
        Assert(LyricsClient.CleanTitle("Porch Light [with Guest] - Live") == "Porch Light", "Both kinds must be removed together.");
        Assert(LyricsClient.CleanTitle("Rock-a-bye (Night Mix)") == "Rock-a-bye (Night Mix)", "Normal titles must not change.");
        Assert(LyricsClient.PrimaryArtist("The Long Weekends, Guest") == "The Long Weekends", "The first artist must be used.");
        Assert(LyricsClient.UserAgent.StartsWith("One App/", StringComparison.Ordinal) && !LyricsClient.UserAgent.Contains('@'),
            "LRCLIB must get the app name and version, and no personal details.");
        var song = NowPlaying.Parse("{\"title\":\"Porch Light\",\"artist\":\"The Long Weekends\",\"album\":\"\",\"position\":12.5,\"duration\":234,\"playing\":true}")!;
        Assert(song.HasSong && song.Position == 12.5 && song.Duration == 234 && song.IsPlaying, "A page reading must parse.");
        var unknown = NowPlaying.Parse("{\"title\":\"\",\"position\":-3,\"duration\":null,\"playing\":false}")!;
        Assert(!unknown.HasSong && unknown.Position is null && unknown.Duration is null, "Missing or negative values must be empty.");
        Assert(NowPlaying.Parse("null") is null && NowPlaying.Parse("not json") is null, "A failed reading must be ignored.");
        return Task.CompletedTask;
    }

    // One App prefers Urdu script and Roman letters to Hindi or Gurmukhi script.
    private static LyricsCandidate Candidate(string title, double gap, bool synced, params string[] lines) =>
        new(title, gap, new LyricsLookup(LyricsLookupStatus.Found,
            new LyricsResult(lines.Select((text, i) => new LyricLine(synced ? TimeSpan.FromSeconds(i * 3) : null, text)).ToList(), synced, false)));

    private static readonly string[] UrduAlfaaz = { "پتا نہیں چلا، ہم بدل گئے", "کریں اب کیا ہم عشق میں پھسل گئے" };
    private static readonly string[] HindiAlfaaz = { "पता नहीं चला, हम बदल गए", "करें अब क्या हम, इश्क़ में फिसल गए" };
    private static readonly string[] RomanAlfaaz = { "Pata nahi chala hum badal gaye", "Karein ab kya hum ishq mein phisal gaye", "Tera dil mera hai" };

    private static async Task LyricsScriptChecks()
    {
        Assert(LyricsScripts.Dominant(UrduAlfaaz) == LyricsScript.Arabic && LyricsScripts.Dominant(HindiAlfaaz) == LyricsScript.Devanagari
            && LyricsScripts.Dominant("ਬ੍ਰਾਊਨ ਮੁੰਡੇ") == LyricsScript.Gurmukhi && LyricsScripts.Dominant("Porch light") == LyricsScript.Latin
            && LyricsScripts.Dominant("♪ 12") == LyricsScript.None && LyricsScripts.Dominant("آہ ... !") == LyricsScript.Arabic,
            "Each script must be told apart, and spaces or marks must not outvote a short line.");
        Assert(LyricsScripts.LooksLikeRomanHindustani(RomanAlfaaz)
            && !LyricsScripts.LooksLikeRomanHindustani(new[] { "Is this the real life? Is this just fantasy?", "Caught in a landslide, no escape from reality",
                "Mama, just killed a man, put a gun against his head", "Hum along to the song, ki and ka are names" })
            && !LyricsScripts.LooksLikeRomanHindustani(new[] { "Dime que me quieres, de la noche a la mañana", "Tu boca, mi vida, se va" }),
            "Roman Hindi or Urdu must be found, and English or Spanish lyrics must not count.");

        foreach (var (source, roman) in new[]
        {
            ("उनसे ज़्यादा कसम से हमको", "Unse zyaada kasam se hamko"),
            ("कोई ख़ास ही नहीं है", "Koi khaas hi nahin hai"),
            ("ख़याल है बड़ा उनका", "Khayaal hai bara unka"),
            ("उनकी तारीफ़ में कहें क्या", "Unki taareef mein kahein kya"),
            ("पता नहीं चला, हम बदल गए", "Pata nahin chala, ham badal gaye"),
            ("समझना प्यार दिल", "Samajhna pyaar dil"),
            ("Mixed English और हिंदी", "Mixed English aur hindi"),
            ("ਦਿਲ ਤੇਰਾ ਸੱਜਣਾ", "Dil tera sajjna"),
            ("ਮੁੰਡੇ", "Munde"),
            ("ज़िंदगी बंदगी इंतज़ार", "Zindagi bandagi intazaar"),
            ("iPhone और", "iPhone aur"),
            ("साल २०२४ 👨‍👩‍👧", "Saal 2024 👨‍👩‍👧"),
        })
        {
            var made = LyricsScripts.Romanize(source);
            Assert(made == roman, $"\"{source}\" must read \"{roman}\" in Roman letters, not \"{made}\".");
        }

        // The Alfaaz case: LRCLIB's closest match is Hindi script, and Urdu copies exist.
        var candidates = new[]
        {
            Candidate("Alfaaz", 1, true, HindiAlfaaz),
            Candidate("Alfaaz - Acoustic", 0, true, UrduAlfaaz),
            Candidate("Alfaaz", 2, false, UrduAlfaaz),
            Candidate("Alfaaz", 1, true, RomanAlfaaz),
            Candidate("Alfaaz", 0.5, true, UrduAlfaaz),
        };
        var hindiLyrics = candidates[0].Lookup.Lyrics!;
        var chosen = LyricsClient.ChooseReadable(candidates, hindiLyrics, "Alfaaz", "Alfaaz");
        Assert(chosen?.Lyrics is { Script: LyricsScript.Arabic, IsSynced: true } && ReferenceEquals(chosen, candidates[4].Lookup),
            "Hindi script must give way to timed Urdu lyrics of the same song, never to another song.");
        Assert(ReferenceEquals(LyricsClient.ChooseReadable(candidates[..4], hindiLyrics, "Alfaaz", "Alfaaz"), candidates[3].Lookup),
            "Timed lyrics must not give way to untimed Urdu lyrics; timed Roman letters come next.");
        var untimedHindi = Candidate("Alfaaz", 1, false, HindiAlfaaz).Lookup.Lyrics!;
        Assert(ReferenceEquals(LyricsClient.ChooseReadable(candidates[..4], untimedHindi, "Alfaaz", "Alfaaz"), candidates[2].Lookup),
            "Untimed Hindi script must give way to untimed Urdu lyrics before Roman letters.");
        Assert(ReferenceEquals(LyricsClient.ChooseReadable(new[] { candidates[0], candidates[3] }, hindiLyrics, "Alfaaz", "Alfaaz"), candidates[3].Lookup),
            "Without Urdu, Hindi script must give way to Roman letters.");
        Assert(LyricsClient.ChooseReadable(new[] { candidates[0], candidates[3] }, candidates[3].Lookup.Lyrics!, "Alfaaz", "Alfaaz") is null,
            "Roman letters must change only to Urdu script.");
        Assert(ReferenceEquals(LyricsClient.ChooseReadable(new[] { candidates[4] }, hindiLyrics, "Alfaaz - Remastered 2020", "Alfaaz"), candidates[4].Lookup),
            "A Spotify title with a version suffix must still match its plain copy.");
        Assert(LyricsClient.ChooseReadable(new[] { Candidate("Alfaaz", 0, true, "This is an English translation of it", "every line in English") },
            hindiLyrics, "Alfaaz", "Alfaaz") is null, "An English translation must not replace the song.");

        // The whole choice, with search results already known, so no network is used.
        var prefer = typeof(LyricsClient).GetMethod("PreferReadableAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        async Task<LyricsLookup> Prefer(LyricsLookup lookup, IReadOnlyList<LyricsCandidate> found, int? length = 184) =>
            (await (Task<(LyricsLookup Lookup, bool Complete)>)prefer.Invoke(null,
                new object?[] { lookup, found, "Alfaaz", "Alfaaz", "Hamza Malik", length, CancellationToken.None })!).Lookup;
        var hindi = candidates[0].Lookup;
        Assert((await Prefer(hindi, candidates)).Lyrics?.Script == LyricsScript.Arabic, "A Hindi-script match must become Urdu.");
        var romanized = await Prefer(hindi, new[] { candidates[0] });
        Assert(romanized.Lyrics is { IsRomanized: true, Script: LyricsScript.Latin, IsSynced: true }
            && romanized.Lyrics.Lines[0].Text == "Pata nahin chala, ham badal gaye"
            && romanized.Lyrics.Lines[0].Time == hindi.Lyrics!.Lines[0].Time,
            "With nothing better, Hindi script must show in Roman letters with the same timing.");
        Assert((await Prefer(candidates[3].Lookup, candidates)).Lyrics?.Script == LyricsScript.Arabic,
            "Roman Hindi or Urdu must become Urdu script when LRCLIB has it.");
        var english = Candidate("Porch Light", 0, true, "We left the porch light burning", "for the ones who drive home late").Lookup;
        Assert(ReferenceEquals(await Prefer(english, candidates), english), "English lyrics must never change.");
        var urdu = candidates[4].Lookup;
        Assert(ReferenceEquals(await Prefer(urdu, candidates), urdu), "Urdu lyrics must stay as they are.");
        Assert((await Prefer(hindi, candidates, length: null)).Lyrics is { IsRomanized: true },
            "Without the song length, no other recording may be chosen; Hindi script still shows in Roman letters.");
        var timedRoman = candidates[3].Lookup;
        Assert(ReferenceEquals(await Prefer(timedRoman, new[] { candidates[2] }), timedRoman),
            "Timed Roman lyrics must not become untimed Urdu lyrics.");
        var mixed = Candidate("Porch Light", 0, true, "We left the porch light burning", "for the ones who drive home late",
            "every mile marker counting the hours", "दिल तेरा").Lookup;
        var mixedResult = (await Prefer(mixed, Array.Empty<LyricsCandidate>())).Lyrics!;
        Assert(mixedResult.IsRomanized && mixedResult.Lines[3].Text == "Dil tera" && mixedResult.Lines[0].Text == "We left the porch light burning",
            "A Hindi line inside mostly English lyrics must get Roman letters; English lines stay.");
    }

    // Urdu lines flow right to left, sit at the right edge, use an Urdu font and never slant.
    private static Task LyricsUrduWindowChecks()
    {
        var window = OffscreenLyricsWindow();
        try
        {
            var lines = UrduAlfaaz.Append("").Append("An English line").Select((text, i) => new LyricLine(TimeSpan.FromSeconds(i * 4), text)).ToList();
            window.ShowLyrics(new LyricsResult(lines, true, false));
            window.SetPlayback(1, 184, playing: false);
            window.UpdateLayout();
            var blocks = Field<List<TextBlock>>(window, "lineBlocks");
            Assert(blocks[0].FlowDirection == FlowDirection.RightToLeft && blocks[0].TextAlignment == TextAlignment.Left
                && blocks[0].FontStyle == FontStyles.Normal && blocks[0].FontFamily.Source.Contains("Naskh", StringComparison.Ordinal),
                "The current Urdu line must flow right to left in an Urdu font, without a slant.");
            Assert(blocks[2].FlowDirection == FlowDirection.LeftToRight && blocks[2].TextAlignment == TextAlignment.Right
                && blocks[3].FlowDirection == FlowDirection.LeftToRight && blocks[3].TextAlignment == TextAlignment.Right,
                "A pause note and an English line in Urdu lyrics must also sit at the right edge.");
            window.ApplySize(LyricsSize.TwoLines);
            window.UpdateLayout();
            var now = Field<TextBlock>(window, "CompactNow");
            Assert(now.FlowDirection == FlowDirection.RightToLeft && now.FontStyle == FontStyles.Normal
                && Field<TextBlock>(window, "CompactNext").FlowDirection == FlowDirection.RightToLeft,
                "The small sizes must show Urdu right to left too.");
            window.ShowMessage("No lyrics found for this song.", "");
            Assert(now.FlowDirection == FlowDirection.LeftToRight && now.FontFamily.Source == "Georgia" && now.FontStyle == FontStyles.Italic,
                "A message after Urdu lyrics must be English again.");
            window.ApplySize(LyricsSize.Full);
            window.ShowLyrics(Lrc.Parse("[00:01.00] Pata nahin chala", null, false)! with { IsRomanized = true });
            Assert(Field<TextBlock>(window, "SourceText").Text.StartsWith("In Roman letters", StringComparison.Ordinal)
                && Field<List<TextBlock>>(window, "lineBlocks")[0].FlowDirection == FlowDirection.LeftToRight,
                "Lyrics One App wrote in Roman letters must say so.");
            window.ShowLyrics(SampleLyrics());
            Assert(Field<TextBlock>(window, "SourceText").Text == "Lyrics from LRCLIB"
                && Field<List<TextBlock>>(window, "lineBlocks")[0].FontFamily.Source == "Georgia",
                "English lyrics must keep the Late Show look.");
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    }

    // By design, each open starts at the default place and size, so nothing is saved.
    private static Task LyricsDefaultPlaceChecks()
    {
        Assert(typeof(AppPreferences).GetProperty("Lyrics") is null, "One App must not save a lyrics place or size.");
        var area = SystemParameters.WorkArea;
        var window = new LyricsWindow(null);
        try
        {
            Assert(window.Size == LyricsSize.Full && window.Topmost && window.Width == LyricsWindow.DefaultWidth
                && window.Height == Math.Min(LyricsWindow.DefaultHeight, area.Height - 32)
                && Math.Abs(window.Left - (area.Right - window.Width - 24)) < 1 && window.Top >= area.Top
                && window.Top + window.Height <= area.Bottom,
                "A new lyrics window must open at the right side of the screen, at Full size and on top.");
        }
        finally { window.Close(); }

        // Dragging stops at every edge of the screen; no part of the window goes off it.
        var screen = new Rect(0, 0, 1920, 1040);
        Point Place(double left, double top, double width = 300, double height = 560) =>
            LyricsWindow.PlaceInside(screen, left, top, width, height);
        Assert(Place(-150, 200) == new Point(0, 200), "Dragging past the left edge must stop at the left edge.");
        Assert(Place(1800, 200) == new Point(1620, 200), "Dragging past the right edge must stop at the right edge.");
        Assert(Place(400, 700) == new Point(400, 480), "Dragging past the bottom edge must stop above the taskbar.");
        Assert(Place(400, -90) == new Point(400, 0), "Dragging past the top edge must stop at the top edge.");
        Assert(Place(-50, 2000, 300, 76) == new Point(0, 964), "One line must stop in the bottom-left corner.");
        Assert(Place(500, 300) == new Point(500, 300), "A place inside the screen must not change.");
        Assert(Place(10, 10, 2500, 1200) == new Point(0, 0), "A window larger than the screen must keep its top-left corner on it.");
        return Task.CompletedTask;
    }

    private static Task LyricsWheelActionChecks()
    {
        using var fixture = new Fixture();
        var preferences = Get<AppPreferences>(fixture.Window, "preferences");
        var action = Get<FrameworkElement>(fixture.Window, "LyricsControl");
        preferences.EnabledServices = Enum.GetValues<ServiceId>().Where(id => id != ServiceId.Spotify).ToArray();
        Invoke(fixture.Window, "UpdateLyricsActionPresentation");
        Assert(action.Visibility == Visibility.Collapsed, "With Spotify off, the wheel must not offer Lyrics.");
        Invoke(fixture.Window, "OpenLyricsWindow");
        Assert(Get<LyricsWindow?>(fixture.Window, "lyricsWindow") is null, "With Spotify off, the lyrics window must not open.");
        preferences.EnabledServices = Enum.GetValues<ServiceId>();
        Invoke(fixture.Window, "UpdateLyricsActionPresentation");
        Assert(action.Visibility == Visibility.Visible && (string)((FrameworkElement)action).ToolTip == "Lyrics",
            "With Spotify on, the wheel must offer Lyrics above Full screen.");
        Invoke(fixture.Window, "SetLyricsHovered", true);
        Assert(Get<bool>(fixture.Window, "isLyricsHovered") && Get<FrameworkElement>(fixture.Window, "WheelRoot").Cursor == System.Windows.Input.Cursors.Hand,
            "Pointing at Lyrics must select it.");
        Invoke(fixture.Window, "SetLyricsHovered", false);
        return Task.CompletedTask;
    }

    // Lyrics, Full screen and Settings must not touch the wheel's outer ring, from the
    // smallest wheel (small laptop window) to the largest one.
    private static Task WheelActionSpacingChecks()
    {
        using var fixture = new Fixture();
        var root = Get<FrameworkElement>(fixture.Window, "WheelRoot");
        var names = new[] { "LyricsControl", "FullscreenControl", "SettingsGear" };
        foreach (var wheelSize in new[] { 320.0, 380.0, 440.0 })
        {
            Invoke(fixture.Window, "SizeSwitcher", wheelSize);
            root.Measure(new Size(root.Width, root.Height));
            root.Arrange(new Rect(0, 0, root.Width, root.Height));
            root.UpdateLayout();
            var scale = wheelSize / 500;
            var center = new Point(24 + 250 * scale, (root.Height - wheelSize) / 2 + 250 * scale);
            var ringRadius = 246.75 * scale;
            Assert(Math.Abs(center.X - root.Width * root.RenderTransformOrigin.X) < 0.5,
                $"At wheel size {wheelSize}, the wheel must open around its own centre.");
            foreach (var name in names)
            {
                var action = Get<FrameworkElement>(fixture.Window, name);
                var box = action.TransformToAncestor(root).TransformBounds(new Rect(0, 0, action.ActualWidth, action.ActualHeight));
                var dx = Math.Max(0, Math.Max(box.Left - center.X, center.X - box.Right));
                var dy = Math.Max(0, Math.Max(box.Top - center.Y, center.Y - box.Bottom));
                var gap = Math.Sqrt(dx * dx + dy * dy) - ringRadius;
                Assert(gap >= 12 && box.Right <= root.Width,
                    $"At wheel size {wheelSize}, {name} is {gap:0.0} px from the wheel ring; it needs 12 px or more.");
            }
        }
        return Task.CompletedTask;
    }

    // Full size was once empty late in a song: the lines were cut at the area's height
    // before they moved up. A long song late in its run must show its current line.
    private static Task LyricsLongSongChecks()
    {
        var window = OffscreenLyricsWindow();
        try
        {
            var lines = Enumerable.Range(0, 60)
                .Select(i => new LyricLine(TimeSpan.FromSeconds(i * 2), $"Line {i} of a long made-up song")).ToList();
            window.ShowLyrics(new LyricsResult(lines, true, false));
            window.SetPlayback(90, 200, false);
            window.UpdateLayout();
            var panel = window.LinesPanel;
            var area = window.LyricsArea;
            var block = (FrameworkElement)panel.Children[window.CurrentLineIndex];
            var top = block.TranslatePoint(new Point(0, 0), area).Y;
            Assert(window.CurrentLineIndex == 45 && panel.ActualHeight > area.ActualHeight * 2 && top > 0 && top < area.ActualHeight,
                $"Late in a long song the current line must be inside the lyrics area (line {window.CurrentLineIndex}, top {top:0}).");
            Assert(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(panel) is null,
                "The lyric lines must not be cut at the lyrics area's height.");
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    }

    // Like the taskbar, Alt+Tab must not list the lyrics window.
    private static Task LyricsAltTabChecks()
    {
        var window = OffscreenLyricsWindow();
        try
        {
            var exStyle = GetWindowLongW(new System.Windows.Interop.WindowInteropHelper(window).Handle, -20);
            Assert(!window.ShowInTaskbar && (exStyle & 0x80) != 0 && (exStyle & 0x40000) == 0,
                "The lyrics window must be a tool window, so Alt+Tab and the taskbar do not list it.");
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLongW(IntPtr hwnd, int index);

    // The window stays far off-screen, never takes focus and never stays on top.
    private static LyricsWindow OffscreenLyricsWindow()
    {
        var window = new LyricsWindow(new LyricsPlacement { Pinned = false });
        window.Left = -20000;
        window.Top = -20000;
        window.ShowActivated = false;
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static T Field<T>(LyricsWindow window, string name) =>
        (T)typeof(LyricsWindow).GetField(name, PrivateInstance)!.GetValue(window)!;

    private static async Task LyricsWindowChecks()
    {
        var window = OffscreenLyricsWindow();
        try
        {
            Assert(window.IsShowingMessage && window.MessageText == "Play a song in Spotify." && !window.Topmost,
                "A new window must ask for a song; a saved unpinned window must not stay on top.");
            window.SetSong("Porch Light", "The Long Weekends");
            window.ShowLyrics(SampleLyrics());
            window.SetPlayback(8.9, 234, playing: false);
            window.UpdateLayout();
            // 8.9 s plus the short lead is past the line at 8 s: line 5, which is the long line.
            Assert(!window.IsShowingMessage && window.CurrentLineIndex == 4, "The window must show the line sung now.");
            var blocks = Field<List<TextBlock>>(window, "lineBlocks");
            Assert(blocks[4].FontSize < 31 && blocks[4].FontSize >= 20 && blocks[3].FontSize == 15.5,
                "A long current line must get a smaller size; other lines keep the normal size.");
            Assert(Field<TextBlock>(window, "ElapsedText").Text == "0:08" && Field<TextBlock>(window, "DurationText").Text == "3:54",
                "The footer must show the time and the song length.");
            window.SetPlayback(9.0, 234, playing: true);
            await Task.Delay(400);
            Assert(window.Position > TimeSpan.FromSeconds(9.25), "Between readings, the window must count time itself.");
            var before = window.Position;
            window.SetPlayback(before.TotalSeconds - 0.1, 234, playing: true);
            Assert(window.Position >= before - TimeSpan.FromMilliseconds(20), "A reading that is only a little early must not make the lyrics jump back.");
            // Line 20 starts at 40 s and lasts 2 s, so a late timer still finds it.
            window.SetPlayback(40, 234, playing: true);
            await Task.Delay(250);
            Assert(window.CurrentLineIndex == 20, "A jump in the song must move the lyrics to the new line.");
            window.StopPlayback();
            var stopped = window.Position;
            await Task.Delay(250);
            Assert(window.Position == stopped, "A stopped song must stop the lyrics.");
            // The small sizes: Two lines shows the line now and the next; One line only the line now.
            var lines = SampleLyrics().Lines;
            window.ApplySize(LyricsSize.TwoLines);
            window.UpdateLayout();
            Assert(window.Height == LyricsWindow.TwoLinesHeight && window.MaxHeight == LyricsWindow.TwoLinesHeight
                && Field<FrameworkElement>(window, "LyricsArea").Visibility == Visibility.Collapsed
                && Field<TextBlock>(window, "CompactNow").Text == lines[20].Text
                && Field<TextBlock>(window, "CompactNext").Text == lines[21].Text,
                "Two lines must show only the line sung now and the next line.");
            window.ApplySize(LyricsSize.OneLine);
            window.UpdateLayout();
            Assert(window.Height == LyricsWindow.OneLineHeight && Field<TextBlock>(window, "CompactNow").Text == lines[20].Text
                && Field<TextBlock>(window, "CompactNext").Visibility == Visibility.Collapsed
                && Field<FrameworkElement>(window, "Header").Visibility == Visibility.Collapsed
                && Field<FrameworkElement>(window, "Controls").Visibility == Visibility.Hidden,
                "One line must show only the line sung now, with the buttons hidden until the pointer comes.");
            window.Width = 260;
            var compact = window.CurrentPlacement;
            Assert(compact is { Size: LyricsSize.OneLine, Width: 300, Height: 560 } && Math.Abs(compact.CompactWidth - 260) < 1,
                "A small size must keep the full size and remember its own width.");
            window.SetPlayback(47.5, 234, playing: false);
            Assert(Field<TextBlock>(window, "CompactNow").Text == lines[23].Text, "The small sizes must follow the song too.");
            window.ApplySize(LyricsSize.Full);
            window.UpdateLayout();
            Assert(window.Height == 560 && window.Width == 300 && window.CurrentLineIndex == 23
                && Field<FrameworkElement>(window, "LyricsArea").Visibility == Visibility.Visible,
                "Full must come back at its own size, at the current line.");
            window.ApplySize((LyricsSize)9);
            Assert(window.Size == LyricsSize.Full, "An unknown saved size must open as Full.");
            window.ShowLyrics(Lrc.Parse(null, "First verse\n\nSecond verse", false)!);
            Assert(!window.IsShowingMessage && window.CurrentLineIndex == int.MinValue, "Plain lyrics must show without a current line.");
            window.ShowMessage("No lyrics found for this song.", "Detail");
            Assert(window.IsShowingMessage && Field<StackPanel>(window, "LinesPanel").Children.Count == 0, "A message must replace the lyrics.");
            Assert(LyricsWindow.FormatTime(TimeSpan.FromSeconds(65)) == "1:05" && LyricsWindow.FormatTime(TimeSpan.FromSeconds(3661)) == "1:01:01",
                "Times must read like a music player.");
        }
        finally { window.Close(); }
    }

    private static string NowPlayingPage(string body = "") =>
        $"<html><body>{body}</body></html>";

    private static async Task<WebView2> LyricsTestView(Window host, CoreWebView2Environment environment, bool hook)
    {
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        view.CoreWebView2.IsMuted = true;
        if (hook) await view.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(NowPlaying.HookScript);
        return view;
    }

    private static async Task NavigateLocal(WebView2 view, string html)
    {
        var done = new TaskCompletionSource();
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult();
        view.CoreWebView2.NavigationCompleted += Completed;
        try
        {
            view.CoreWebView2.NavigateToString(html);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally { view.CoreWebView2.NavigationCompleted -= Completed; }
    }

    private static async Task<NowPlaying> ReadNowPlaying(WebView2 view, Func<NowPlaying, bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            var song = NowPlaying.Parse(await view.CoreWebView2.ExecuteScriptAsync(NowPlaying.Script));
            if (song is not null && ready(song)) return song;
            if (timer.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException($"The page reading never became ready: {song}");
            await Task.Delay(50);
        }
    }

    private static async Task StartDetachedPlayer(WebView2 view, string title, string artist)
    {
        await view.CoreWebView2.ExecuteScriptAsync(
            $"navigator.mediaSession.metadata = new MediaMetadata({{ title: {JsonSerializer.Serialize(title)}, artist: {JsonSerializer.Serialize(artist)}, album: 'Night Roads' }});"
            + $"window.player = new Audio('{SilentAudioSource()}'); player.loop = true; player.play();");
    }

    private static async Task LyricsPageChecks(Window host, CoreWebView2Environment environment)
    {
        var hooked = await LyricsTestView(host, environment, hook: true);
        var plain = await LyricsTestView(host, environment, hook: false);
        try
        {
            await NavigateLocal(hooked, NowPlayingPage());
            await StartDetachedPlayer(hooked, "Porch Light", "The Long Weekends, Guest");
            var song = await ReadNowPlaying(hooked, s => s.IsPlaying && s.Position > 0.2);
            Assert(song.Title == "Porch Light" && song.Artist == "The Long Weekends, Guest" && song.Album == "Night Roads"
                && song.Duration is > 59 and < 61, "A player that is not in the page must still give the song and its time.");
            await hooked.CoreWebView2.ExecuteScriptAsync("player.pause();");
            Assert(!(await ReadNowPlaying(hooked, s => !s.IsPlaying)).IsPlaying, "A paused player must read as paused.");

            await NavigateLocal(hooked, NowPlayingPage("<script>navigator.mediaSession.metadata = new MediaMetadata({ title: 'Session Song', artist: 'Someone' });"
                + "navigator.mediaSession.playbackState = 'playing';"
                + "navigator.mediaSession.setPositionState({ duration: 200, position: 50, playbackRate: 1 });</script>"));
            song = await ReadNowPlaying(hooked, s => s.Duration is not null);
            Assert(song.Title == "Session Song" && song.IsPlaying && song.Duration == 200 && song.Position is >= 50 and < 55,
                "Without a player, the position the page reports to Windows must be used.");

            await NavigateLocal(plain, NowPlayingPage(
                "<div data-testid='context-item-info-title'>Bar Song</div><div data-testid='context-item-info-subtitles'>Bar Artist</div>"
                + "<span data-testid='playback-position'>1:05</span><span data-testid='playback-duration'>3:54</span>"
                + "<button data-testid='control-button-playpause' aria-label='Pause'></button>"));
            song = await ReadNowPlaying(plain, s => s.HasSong);
            Assert(song is { Title: "Bar Song", Artist: "Bar Artist", Position: 65, Duration: 234, IsPlaying: true },
                "Without a player or a session, the player bar must be read.");
            await PreparePlayingMedia(plain);
            song = await ReadNowPlaying(plain, s => s.Duration is > 59);
            Assert(song.IsPlaying && song.Title == "Bar Song", "A player in the page must be found without the early script.");
        }
        finally
        {
            ((Grid)host.Content).Children.Remove(hooked);
            ((Grid)host.Content).Children.Remove(plain);
            hooked.Dispose();
            plain.Dispose();
        }
    }

    private static async Task LyricsEndToEndChecks(Window host, CoreWebView2Environment environment)
    {
        using var fixture = new Fixture();
        var view = new WebView2();
        ((Grid)host.Content).Children.Add(view);
        await view.EnsureCoreWebView2Async(environment);
        Invoke(fixture.Window, "ConfigureView", ServiceId.Spotify, view);
        await (Task)typeof(MainWindow).GetMethod("AddNowPlayingHookAsync", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { view })!;
        fixture.Views[ServiceId.Spotify] = view;
        Set(fixture.Window, "activeService", ServiceId.Spotify);
        Set(fixture.Window, "isInitializationComplete", true);
        var client = Get<LyricsClient>(fixture.Window, "lyricsClient");
        var remember = typeof(LyricsClient).GetMethod("Remember", PrivateInstance)!;
        // Known answers, so this check never needs the network.
        remember.Invoke(client, new object[] { "Porch Light\nThe Long Weekends\n60", new LyricsLookup(LyricsLookupStatus.Found, SampleLyrics(30, 1)) });
        remember.Invoke(client, new object[] { "Unknown Song\nNobody\n60", new LyricsLookup(LyricsLookupStatus.NotFound) });
        var window = OffscreenLyricsWindow();
        Set(fixture.Window, "lyricsWindow", window);
        async Task Poll() => await (Task)Invoke(fixture.Window, "PollNowPlayingAsync")!;
        try
        {
            await NavigateLocal(view, NowPlayingPage());
            await Poll();
            Assert(window.MessageText == "Play a song in Spotify.", "With nothing playing, the window must ask for a song.");
            await StartDetachedPlayer(view, "Porch Light", "The Long Weekends");
            await ReadNowPlaying(view, s => s.IsPlaying && s.Duration is > 59);
            await Poll();
            Assert(!window.IsShowingMessage && window.CurrentLineIndex >= 0 && Field<TextBlock>(window, "SongTitle").Text == "Porch Light",
                "A playing song must show its lyrics at the current line.");
            Assert(Field<bool>(window, "isPlaying"), "The lyrics must move while Spotify plays.");

            Set(fixture.Window, "activeService", ServiceId.X);
            await Poll();
            Assert(!Field<bool>(window, "isPlaying") && !window.IsShowingMessage,
                "When One App pauses a hidden Spotify, the lyrics must stop and stay.");

            Set(fixture.Window, "activeService", ServiceId.Spotify);
            await view.CoreWebView2.ExecuteScriptAsync("navigator.mediaSession.metadata = new MediaMetadata({ title: 'Unknown Song', artist: 'Nobody' });");
            await Poll();
            Assert(window.MessageText == "No lyrics found for this song." && Field<TextBlock>(window, "SongTitle").Text == "Unknown Song",
                "A song without lyrics must say so and still name the song.");

            fixture.Views.Remove(ServiceId.Spotify);
            await Poll();
            Assert(window.MessageText == "Open Spotify in One App.", "Without Spotify, the window must say how to open it.");

            Invoke(fixture.Window, "CloseLyricsWindow");
            Assert(Get<LyricsWindow?>(fixture.Window, "lyricsWindow") is null && !window.IsVisible && !File.Exists(fixture.SettingsPath),
                "Close must close the window and save nothing.");
        }
        finally
        {
            if (window.IsVisible) window.Close();
            ((Grid)host.Content).Children.Remove(view);
            view.Dispose();
        }
    }

    private static async Task LyricsLiveChecks()
    {
        var client = new LyricsClient();
        var found = await client.FindAsync(new NowPlaying("Bohemian Rhapsody", "Queen", "A Night At The Opera", 10, 355, true), CancellationToken.None);
        Assert(found is { Status: LyricsLookupStatus.Found, Lyrics.IsSynced: true } && found.Lyrics!.Lines.Count > 20,
            $"A well-known song must have timed lyrics: {found.Status}.");
        var cleaned = await client.FindAsync(new NowPlaying("Bohemian Rhapsody - Remastered 2011", "Queen, Someone Else", "Unknown Album Name", 10, 355, true), CancellationToken.None);
        Assert(cleaned.Status == LyricsLookupStatus.Found, "A Spotify-style title must be found after cleaning.");
        var missing = await client.FindAsync(new NowPlaying("Zq Unlikely Made Up Song Title 7731", "Nobody Real Qx", "", 10, 123, true), CancellationToken.None);
        Assert(missing.Status == LyricsLookupStatus.NotFound, $"A made-up song must be not found: {missing.Status}.");
        // LRCLIB's closest match for Alfaaz is Hindi script, and Urdu copies exist.
        var alfaaz = await client.FindAsync(new NowPlaying("Alfaaz", "Hamza Malik, Zain Zohaib", "Alfaaz", 146, 184, true), CancellationToken.None);
        Assert(alfaaz.Lyrics is { Script: LyricsScript.Arabic, IsSynced: true, IsRomanized: false },
            $"Alfaaz must show timed Urdu lyrics: {alfaaz.Status}, {alfaaz.Lyrics?.Script}, timed {alfaaz.Lyrics?.IsSynced}.");
    }

    // Real songs, as Spotify names them: title, artists, album, length in seconds, and a time in the song.
    private static readonly (string Title, string Artist, string Album, double Duration, double At)[] LiveSongs =
    {
        ("Alfaaz", "Hamza Malik, Zain Zohaib", "Alfaaz", 184, 146),
        ("Kahani Suno 2.0", "Kaifi Khalil", "Kahani Suno 2.0", 174, 60),
        ("Khasara", "Abdul Hannan, Samar Jafri", "Khasara", 160, 60),
        ("Jhol", "Maanu, Annural Khalid", "Jhol", 266, 60),
        ("Aadat", "Atif Aslam", "Kalyug", 334, 90),
        ("Barsaat", "Banjaare, Roni", "Barsaat", 185, 60),
        ("Tum Hi Ho", "Arijit Singh, Mithoon", "Aashiqui 2", 262, 60),
        ("Chaand Baaliyan", "Aditya A", "Chaand Baaliyan", 103, 40),
        ("Bohemian Rhapsody", "Queen", "A Night At The Opera", 355, 60),
    };

    // Finds real songs on LRCLIB with One App's own client and draws each in the lyrics window.
    private static async Task LyricsLivePreview()
    {
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", $"lyrics-live-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(output);
        var client = new LyricsClient();
        var window = OffscreenLyricsWindow();
        var report = new System.Text.StringBuilder();
        try
        {
            foreach (var (title, artist, album, length, at) in LiveSongs)
            {
                var found = await client.FindAsync(new NowPlaying(title, artist, album, at, length, false), CancellationToken.None);
                window.SetSong(title, artist);
                if (found is { Status: LyricsLookupStatus.Found, Lyrics: { } lyrics }) window.ShowLyrics(lyrics);
                else window.ShowMessage($"Lookup: {found.Status}", "");
                window.SetPlayback(at, length, playing: false);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(500);
                window.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
                    System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                var name = string.Concat(title.Where(char.IsLetterOrDigit)).ToLowerInvariant() + ".png";
                using (var stream = File.Create(Path.Combine(output, name))) encoder.Save(stream);
                var lines = found.Lyrics?.Lines.Where(line => line.Text.Length > 0).Take(2).Select(line => line.Text) ?? Array.Empty<string>();
                report.AppendLine($"{title} | {artist}: {found.Status}, synced {found.Lyrics?.IsSynced}, first lines: {string.Join(" / ", lines)}");
            }
            // The first song in the small sizes too.
            var (firstTitle, firstArtist, firstAlbum, firstLength, firstAt) = LiveSongs[0];
            var first = await client.FindAsync(new NowPlaying(firstTitle, firstArtist, firstAlbum, firstAt, firstLength, false), CancellationToken.None);
            if (first.Lyrics is { } firstLyrics)
            {
                window.SetSong(firstTitle, firstArtist);
                window.ShowLyrics(firstLyrics);
                window.SetPlayback(firstAt, firstLength, playing: false);
                foreach (var (size, file) in new[] { (LyricsSize.TwoLines, "two-lines.png"), (LyricsSize.OneLine, "one-line.png") })
                {
                    window.ApplySize(size);
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    var small = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
                        System.Windows.Media.PixelFormats.Pbgra32);
                    small.Render(window);
                    var smallEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    smallEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(small));
                    using var smallStream = File.Create(Path.Combine(output, file));
                    smallEncoder.Save(smallStream);
                }
                window.ApplySize(LyricsSize.Full);
            }
            var reportPath = Path.Combine(output, "report.txt");
            File.WriteAllText(reportPath, report.ToString(), System.Text.Encoding.UTF8);
            Console.WriteLine($"Live lyrics preview: {output}");
        }
        finally { window.Close(); }
    }

    private static async Task LyricsPreview()
    {
        var output = Path.Combine(Environment.CurrentDirectory, "artifacts", $"lyrics-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(output);
        var window = OffscreenLyricsWindow();
        try
        {
            void Save(string name)
            {
                window.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
                    System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(output, name));
                encoder.Save(stream);
            }
            window.SetSong("Porch Light", "The Long Weekends");
            window.ShowLyrics(new LyricsResult(new[]
            {
                "We left the porch light burning", "for the ones who drive home late", "Every mile marker counting",
                "the hours we can't take back", "So turn the radio louder", "let the static fill the space",
                "I know this road by heart now", "every bend and every gate", "", "And if the morning finds us",
            }.Select((text, i) => new LyricLine(TimeSpan.FromSeconds(i * 4), text)).ToList(), true, false));
            window.SetPlayback(13, 234, playing: false);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Save("lyrics-synced.png");
            window.SetPlayback(16.5, 234, playing: false);
            await Task.Delay(600);
            Save("lyrics-next-line.png");
            window.ShowMessage("No lyrics found for this song.", "LRCLIB does not have its lyrics yet. One App looks again when the next song starts.");
            Save("lyrics-message.png");
            window.ShowLyrics(Lrc.Parse(null, "We left the porch light burning\nfor the ones who drive home late\n\nEvery mile marker counting", false)!);
            Save("lyrics-plain.png");
            window.ShowLyrics(new LyricsResult(new[] { "the hours we can't take back", "So turn the radio louder" }
                .Select((text, i) => new LyricLine(TimeSpan.FromSeconds(i * 4), text)).ToList(), true, false));
            window.SetPlayback(1, 234, playing: false);
            window.ApplySize(LyricsSize.TwoLines);
            Save("lyrics-two-lines.png");
            window.ApplySize(LyricsSize.OneLine);
            Save("lyrics-one-line.png");
            Console.WriteLine($"Lyrics preview: {output}");
        }
        finally { window.Close(); }
    }
}
