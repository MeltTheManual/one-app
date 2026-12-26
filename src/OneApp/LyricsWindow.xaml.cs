using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;

namespace OneApp;

/// <summary>
/// The column of lyric lines. It is taller than the lyrics area and moves up as the song
/// plays. A normal panel is cut at the area's height before it moves, so later lines would
/// not draw; this one is not cut. The lyrics area still clips at its own edges.
/// </summary>
public sealed class LyricsLinesPanel : StackPanel
{
    protected override Geometry? GetLayoutClip(System.Windows.Size layoutSlotSize) => null;
}

/// <summary>
/// The small "Late Show" window that shows the lyrics of the song in Spotify.
/// It only draws; <see cref="MainWindow"/> reads the song and finds the lyrics.
/// </summary>
public partial class LyricsWindow : Window
{
    internal const double DefaultWidth = 300;
    internal const double DefaultHeight = 560;
    private const string PinnedGlyph = "";
    private const string UnpinnedGlyph = "";
    // Lines change a little early, so the words show as the singer starts them.
    private static readonly TimeSpan LineLead = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan ManualScrollHold = TimeSpan.FromSeconds(5);
    private static readonly double[] CurrentLineSizes = { 31, 27, 23, 20 };
    private static readonly double[] TwoLineSizes = { 22, 19, 17 };
    private static readonly double[] OneLineSizes = { 20, 17, 15 };
    internal const double TwoLinesHeight = 144;
    internal const double OneLineHeight = 76;
    private const double CompactMinWidth = 180;
    private const string ShrinkGlyph = "\uE73F";
    private const string ExpandGlyph = "\uE740";
    private static readonly Brush Cream = Frozen(0xFB, 0xED, 0xE2);
    private static readonly Brush ControlsBackdrop = Frozen(0xF2, 0x1E, 0x0A, 0x11);
    private static readonly Typeface LyricTypeface = new(new FontFamily("Georgia"), FontStyles.Italic, FontWeights.Bold, FontStretches.Normal);
    private static readonly FontFamily Georgia = new("Georgia");
    private static readonly Brush Gold = Frozen(0xFF, 0xD0, 0x8A);
    private static readonly Brush Blush = Frozen(0xDD, 0xB0, 0xA8);
    private static readonly Brush Dusk = Frozen(0x94, 0x60, 0x6A);
    // Urdu needs a font with its letters, and no slant: Urdu has no italic. Noto Naskh Arabic
    // comes with Windows 11; Segoe UI has Urdu letters on older Windows.
    private static readonly FontFamily UrduFont = new("Noto Naskh Arabic, Segoe UI");
    private static readonly Typeface UrduTypeface = new(UrduFont, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private const string SourceLabel = "Lyrics from LRCLIB";
    private const string RomanizedLabel = "In Roman letters \u00B7 LRCLIB";
    private const string RomanizedDetail = "LRCLIB has these lyrics only in Hindi or Gurmukhi script. One App wrote them in Roman letters, so some spellings can differ.";

    private readonly DispatcherTimer clock;
    private readonly List<TextBlock> lineBlocks = new();
    private LyricsResult? lyrics;
    private bool rightToLeft;
    private int currentLine = int.MinValue;
    private TimeSpan basePosition;
    private long baseTimestamp;
    private TimeSpan? duration;
    private bool isPlaying;
    private bool isPinned;
    private double scrollTarget;
    private long manualScrollUntil;
    private Point dragStart;
    private double dragLeft;
    private double dragTop;
    private bool isDragging;
    private LyricsSize size = LyricsSize.Full;
    private double fullWidth = DefaultWidth;
    private double fullHeight = DefaultHeight;
    private double compactWidth = DefaultWidth;

    internal event Action? CloseRequested;

    internal LyricsWindow(LyricsPlacement? placement)
    {
        InitializeComponent();
        clock = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        clock.Tick += (_, _) => Refresh();
        ApplyPlacement(placement);
        if (placement is { CompactWidth: >= CompactMinWidth and < 100000 }) compactWidth = placement.CompactWidth;
        SetPinned(placement?.Pinned ?? true);
        ShowMessage("Play a song in Spotify.", "Its lyrics show here while it plays.");
        ApplySize(placement?.Size ?? LyricsSize.Full, initial: true);
        MouseEnter += (_, _) => UpdateControls();
        MouseLeave += (_, _) => UpdateControls();
        SourceInitialized += (_, _) => ApplyWindowFrame();
        IsVisibleChanged += (_, _) => UpdateClock();
        MouseLeftButtonDown += LyricsWindow_MouseLeftButtonDown;
        MouseMove += LyricsWindow_MouseMove;
        MouseLeftButtonUp += (_, _) => EndDrag();
        LostMouseCapture += (_, _) => isDragging = false;
        // The lyrics window is never maximized, also not by Win+Up or a snap.
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        };
        LyricsArea.MouseWheel += LyricsArea_MouseWheel;
        LyricsArea.SizeChanged += (_, _) => ScrollToCurrent(animate: false);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; CloseRequested?.Invoke(); }
        };
        SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            if (size != LyricsSize.Full) UpdateCompact(animate: false);
            else if (lyrics is { IsSynced: true }) RestyleLines();
        };
    }

    internal bool IsPinned => isPinned;
    internal int CurrentLineIndex => currentLine;
    internal bool IsShowingMessage => MessagePanel.Visibility == Visibility.Visible;
    internal string MessageText => MessageTitle.Text;

    internal LyricsSize Size => size;

    internal LyricsPlacement CurrentPlacement
    {
        get
        {
            RememberSize();
            return new LyricsPlacement
            {
                Left = Left,
                Top = Top,
                Width = fullWidth,
                Height = fullHeight,
                CompactWidth = compactWidth,
                Size = size,
                Pinned = isPinned,
            };
        }
    }

    private void RememberSize()
    {
        if (ActualWidth <= 0) return;
        if (size == LyricsSize.Full)
        {
            fullWidth = ActualWidth;
            fullHeight = ActualHeight;
        }
        else compactWidth = ActualWidth;
    }

    /// <summary>Full shows the whole lyrics; Two lines and One line are small strips for games.</summary>
    internal void ApplySize(LyricsSize next, bool initial = false)
    {
        if (!Enum.IsDefined(next)) next = LyricsSize.Full;
        if (!initial) RememberSize();
        size = next;
        var full = next == LyricsSize.Full;
        var two = next == LyricsSize.TwoLines;
        LyricsArea.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        Footer.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        CompactPanel.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        Header.Visibility = full || two ? Visibility.Visible : Visibility.Collapsed;
        SongArtist.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        SongTitle.FontSize = full ? 17 : 13.5;
        Header.Margin = full ? new Thickness(20, 16, 112, 8) : new Thickness(16, 11, 112, 0);
        Controls.Margin = full ? new Thickness(0, 12, 8, 0) : new Thickness(0, 4, 4, 0);
        CompactPanel.Margin = two ? new Thickness(16, 0, 16, 0) : new Thickness(14, 0, 14, 0);
        Track.Margin = full ? new Thickness(20, 0, 20, 0) : two ? new Thickness(16, 0, 16, 8) : new Thickness(14, 0, 14, 5);

        MinHeight = 0;
        MaxHeight = double.PositiveInfinity;
        if (full)
        {
            Width = fullWidth;
            Height = fullHeight;
            MinWidth = 240;
            MinHeight = 220;
        }
        else
        {
            var height = two ? TwoLinesHeight : OneLineHeight;
            Width = compactWidth;
            Height = height;
            MinWidth = CompactMinWidth;
            MinHeight = height;
            MaxHeight = height;
        }

        var (glyph, label) = next switch
        {
            LyricsSize.Full => (ShrinkGlyph, "Smaller: two lines"),
            LyricsSize.TwoLines => (ShrinkGlyph, "Smaller: one line"),
            _ => (ExpandGlyph, "Full size"),
        };
        SizeIcon.Text = glyph;
        SizeButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(SizeButton, label);
        UpdateControls();
        if (full)
        {
            if (lyrics is { IsSynced: true }) RestyleLines();
            Dispatcher.BeginInvoke(() => ScrollToCurrent(animate: false), DispatcherPriority.Loaded);
        }
        else UpdateCompact(animate: false);
        if (initial) return;
        KeepOnScreen();
    }

    private void SizeButton_Click(object sender, RoutedEventArgs e) => ApplySize(size switch
    {
        LyricsSize.Full => LyricsSize.TwoLines,
        LyricsSize.TwoLines => LyricsSize.OneLine,
        _ => LyricsSize.Full,
    });

    // One line is a thin strip; its buttons show only while the pointer is on it.
    private void UpdateControls()
    {
        var oneLine = size == LyricsSize.OneLine;
        Controls.Visibility = !oneLine || IsMouseOver ? Visibility.Visible : Visibility.Hidden;
        Controls.Background = oneLine ? ControlsBackdrop : Brushes.Transparent;
    }

    // A bigger size must not grow past any edge of its screen.
    private void KeepOnScreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var scale = DeviceScale();
        var place = PlaceInside(ToWindowUnits(System.Windows.Forms.Screen.FromHandle(handle).WorkingArea, scale),
            Left, Top, CurrentWidth, CurrentHeight);
        Left = place.X;
        Top = place.Y;
    }

    /// <summary>
    /// The top-left corner that keeps a window of this size fully inside the area. A window
    /// larger than the area keeps its top-left corner on the area.
    /// </summary>
    internal static Point PlaceInside(Rect area, double left, double top, double width, double height) => new(
        Math.Max(area.Left, Math.Min(left, area.Right - width)),
        Math.Max(area.Top, Math.Min(top, area.Bottom - height)));

    private double DeviceScale() => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    private double CurrentWidth => ActualWidth > 0 ? ActualWidth : Width;

    private double CurrentHeight => ActualHeight > 0 ? ActualHeight : Height;

    private static Rect ToWindowUnits(System.Drawing.Rectangle area, double scale) =>
        new(area.Left / scale, area.Top / scale, area.Width / scale, area.Height / scale);

    private void UpdateCompact(bool animate)
    {
        if (size == LyricsSize.Full) return;
        var two = size == LyricsSize.TwoLines;
        string now;
        var next = "";
        var nowBrush = Gold;
        var lyricStyle = true;
        string Line(int index) => lyrics is { } result && index >= 0 && index < result.Lines.Count
            ? (result.Lines[index].Text.Length == 0 ? "\u266A" : result.Lines[index].Text) : "";
        if (lyrics is null)
        {
            now = MessageTitle.Text;
            lyricStyle = false;
        }
        else if (!lyrics.IsSynced)
        {
            now = "These lyrics have no timing.";
            next = "Use the full size to read them.";
            lyricStyle = false;
        }
        else if (currentLine < 0)
        {
            now = Line(0);
            next = Line(1);
            nowBrush = Blush;
        }
        else
        {
            now = Line(currentLine);
            next = Line(currentLine + 1);
        }

        var width = Math.Max(100, (ActualWidth > 0 ? ActualWidth : Width) - CompactPanel.Margin.Left - CompactPanel.Margin.Right);
        // Messages are English: they keep the Late Show font, from left to right.
        ApplyDirection(CompactNow, now, rightToLeft && lyricStyle);
        ApplyDirection(CompactNext, next, rightToLeft && lyricStyle);
        if (lyricStyle)
        {
            CompactNow.FontWeight = FontWeights.Bold;
            CompactNow.FontStyle = rightToLeft ? FontStyles.Normal : FontStyles.Italic;
            CompactNow.Foreground = nowBrush;
            // One line first tries a smaller size on one row, then uses two rows.
            CompactNow.FontSize = two ? FitLine(now, width, TwoLineSizes)
                : FitLine(now, width, OneLineSizes, rows: 1) is var single && single > 0 ? single : FitLine(now, width, new[] { 15d });
        }
        else
        {
            CompactNow.FontWeight = FontWeights.Normal;
            CompactNow.FontStyle = FontStyles.Italic;
            CompactNow.Foreground = Cream;
            CompactNow.FontSize = two ? 16 : 14;
        }
        CompactNow.LineHeight = Math.Round(CompactNow.FontSize * (lyricStyle ? LineHeightFactor : 1.12));
        CompactNow.MaxHeight = CompactNow.LineHeight * 2 + 2;
        var changed = CompactNow.Text != now;
        CompactNow.Text = now;
        CompactNext.Text = next;
        CompactNext.Visibility = two && next.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!animate || !changed || !SystemParameters.ClientAreaAnimation) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        CompactNow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        CompactNowOffset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    internal void SetSong(string title, string artist)
    {
        SongTitle.Text = title;
        SongArtist.Text = artist;
    }

    internal void ShowMessage(string title, string detail)
    {
        lyrics = null;
        rightToLeft = false;
        SetSource(SourceLabel, null);
        lineBlocks.Clear();
        LinesPanel.Children.Clear();
        currentLine = int.MinValue;
        MessageTitle.Text = title;
        MessageDetail.Text = detail;
        MessageDetail.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MessagePanel.Visibility = Visibility.Visible;
        LinesPanel.Visibility = Visibility.Collapsed;
        UpdateCompact(animate: false);
        UpdateClock();
    }

    internal void ShowLyrics(LyricsResult result)
    {
        lyrics = result;
        rightToLeft = result.IsRightToLeft;
        if (result.IsRomanized) SetSource(RomanizedLabel, RomanizedDetail);
        else SetSource(SourceLabel, null);
        lineBlocks.Clear();
        LinesPanel.Children.Clear();
        currentLine = int.MinValue;
        manualScrollUntil = 0;
        if (!result.IsSynced)
        {
            var note = new TextBlock
            {
                Text = "These lyrics have no timing, so they do not move with the song.",
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                Foreground = Dusk,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14),
            };
            ApplyDirection(note, note.Text, rightToLeft, lyricFont: false);
            LinesPanel.Children.Add(note);
        }
        foreach (var line in result.Lines)
        {
            var block = new TextBlock
            {
                // A pause in timed lyrics shows a note; a blank line in plain lyrics is a verse gap.
                Text = line.Text.Length == 0 && result.IsSynced ? "♪" : line.Text,
                FontSize = NormalLineSize,
                LineHeight = NormalLineHeight,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Blush,
                Margin = new Thickness(0, 0, 0, result.IsSynced ? 9 : 6),
            };
            ApplyDirection(block, block.Text, rightToLeft);
            lineBlocks.Add(block);
            LinesPanel.Children.Add(block);
        }
        MessagePanel.Visibility = Visibility.Collapsed;
        LinesPanel.Visibility = Visibility.Visible;
        LinesOffset.BeginAnimation(TranslateTransform.YProperty, null);
        scrollTarget = result.IsSynced ? 0 : 16;
        LinesOffset.Y = scrollTarget;
        Refresh(force: true);
        UpdateClock();
    }

    /// <summary>Takes a new reading from Spotify. Between readings the window counts time itself.</summary>
    internal void SetPlayback(double? positionSeconds, double? durationSeconds, bool playing)
    {
        duration = durationSeconds is > 0 ? TimeSpan.FromSeconds(durationSeconds.Value) : null;
        if (positionSeconds is { } seconds)
        {
            var reported = TimeSpan.FromSeconds(seconds);
            // Small differences come from timing between readings; keep the smooth count then.
            if (!playing || !isPlaying || (reported - Position).Duration() > TimeSpan.FromMilliseconds(350))
            {
                basePosition = reported;
                baseTimestamp = Stopwatch.GetTimestamp();
            }
        }
        if (isPlaying != playing)
        {
            basePosition = Position;
            baseTimestamp = Stopwatch.GetTimestamp();
            isPlaying = playing;
        }
        Refresh();
        UpdateClock();
    }

    internal void StopPlayback()
    {
        if (!isPlaying) return;
        basePosition = Position;
        baseTimestamp = Stopwatch.GetTimestamp();
        isPlaying = false;
        UpdateClock();
    }

    internal TimeSpan Position
    {
        get
        {
            var position = basePosition;
            if (isPlaying) position += Stopwatch.GetElapsedTime(baseTimestamp);
            return duration is { } length && position > length ? length : position;
        }
    }

    private void UpdateClock()
    {
        var needed = IsVisible && isPlaying;
        if (needed && !clock.IsEnabled) clock.Start();
        else if (!needed && clock.IsEnabled) clock.Stop();
    }

    private void Refresh(bool force = false)
    {
        var position = Position;
        UpdateProgress(position);
        if (lyrics is not { IsSynced: true } result)
        {
            if (force && size == LyricsSize.Full) ScrollToCurrent(animate: false);
            else if (force) UpdateCompact(animate: false);
            return;
        }

        var index = result.LineIndexAt(position + LineLead);
        if (index != currentLine || force)
        {
            var first = currentLine == int.MinValue;
            currentLine = index;
            if (size != LyricsSize.Full)
            {
                UpdateCompact(animate: !first && !force);
                return;
            }
            RestyleLines();
            if (Stopwatch.GetTimestamp() >= manualScrollUntil) ScrollToCurrent(animate: !first && !force);
        }
        else if (size == LyricsSize.Full && manualScrollUntil != 0 && Stopwatch.GetTimestamp() >= manualScrollUntil)
        {
            manualScrollUntil = 0;
            ScrollToCurrent(animate: true);
        }
    }

    private void RestyleLines()
    {
        var available = Math.Max(120, LinesPanel.ActualWidth > 0 ? LinesPanel.ActualWidth : Width - 40);
        for (var i = 0; i < lineBlocks.Count; i++)
        {
            var block = lineBlocks[i];
            if (i == currentLine)
            {
                block.FontSize = FitLine(block.Text, available, CurrentLineSizes);
                block.LineHeight = Math.Round(block.FontSize * LineHeightFactor);
                block.FontWeight = FontWeights.Bold;
                block.FontStyle = rightToLeft ? FontStyles.Normal : FontStyles.Italic;
                block.Foreground = Gold;
                block.Opacity = 1;
                block.Margin = new Thickness(0, 7, 0, 18);
                continue;
            }

            block.FontSize = NormalLineSize;
            block.LineHeight = NormalLineHeight;
            block.FontWeight = FontWeights.Normal;
            block.FontStyle = FontStyles.Normal;
            block.Margin = new Thickness(0, 0, 0, 9);
            var distance = Math.Abs(i - currentLine);
            if (i < currentLine)
            {
                block.Foreground = Dusk;
                block.Opacity = distance == 1 ? 1 : distance == 2 ? 0.6 : 0.36;
            }
            else
            {
                block.Foreground = Blush;
                block.Opacity = distance <= 2 ? 1 : distance == 3 ? 0.6 : 0.36;
            }
        }
    }

    // A long line gets a smaller size, so it takes at most two rows when it can.
    // The largest size whose text takes at most the given rows; 0 when none fits and rows is 1.
    private double FitLine(string text, double width, double[] sizes, int rows = 2)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var direction = rightToLeft && LyricsScripts.IsRightToLeft(LyricsScripts.Dominant(text))
            ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
        foreach (var candidate in sizes)
        {
            var lineHeight = Math.Round(candidate * LineHeightFactor);
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, direction,
                rightToLeft ? UrduTypeface : LyricTypeface, candidate, Gold, dpi)
            { MaxTextWidth = width, LineHeight = lineHeight };
            if (formatted.Height <= lineHeight * rows + 1) return candidate;
        }
        return rows == 1 ? 0 : sizes[^1];
    }

    // Urdu letters reach higher and lower than Latin ones, so their lines need more room.
    private double LineHeightFactor => rightToLeft ? 1.5 : 1.12;

    private double NormalLineSize => rightToLeft ? 16 : 15.5;

    private double NormalLineHeight => rightToLeft ? 28 : 21;

    /// <summary>
    /// Urdu lines flow from right to left. All lines of Urdu lyrics sit at the right edge, also an
    /// English line or a pause note, which keep their own reading direction.
    /// </summary>
    private static void ApplyDirection(TextBlock block, string text, bool urdu, bool lyricFont = true)
    {
        var lineRightToLeft = urdu && LyricsScripts.IsRightToLeft(LyricsScripts.Dominant(text));
        block.FlowDirection = lineRightToLeft ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
        block.TextAlignment = urdu && !lineRightToLeft ? TextAlignment.Right : TextAlignment.Left;
        if (lyricFont) block.FontFamily = urdu ? UrduFont : Georgia;
    }

    private void SetSource(string label, string? detail)
    {
        SourceText.Text = label;
        SourceText.ToolTip = detail;
        System.Windows.Automation.AutomationProperties.SetHelpText(SourceText, detail ?? "");
    }

    private void ScrollToCurrent(bool animate)
    {
        if (lyrics is null || LyricsArea.ActualHeight <= 0) return;
        double target;
        if (!lyrics.IsSynced)
        {
            target = ClampPlainOffset(scrollTarget);
        }
        else
        {
            LinesPanel.UpdateLayout();
            var index = Math.Clamp(currentLine, 0, lineBlocks.Count - 1);
            if (lineBlocks.Count == 0) return;
            var block = lineBlocks[index];
            var top = block.TranslatePoint(new Point(0, 0), LinesPanel).Y;
            var center = top + block.ActualHeight / 2;
            // Before the first line, the first line waits a little lower.
            target = Math.Round(LyricsArea.ActualHeight * (currentLine < 0 ? 0.55 : 0.45) - center);
        }

        if (Math.Abs(target - scrollTarget) < 0.5 && LinesOffset.HasAnimatedProperties) return;
        scrollTarget = target;
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            LinesOffset.BeginAnimation(TranslateTransform.YProperty, null);
            LinesOffset.Y = target;
            return;
        }
        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        animation.Freeze();
        LinesOffset.BeginAnimation(TranslateTransform.YProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private double ClampPlainOffset(double offset)
    {
        var lowest = Math.Min(16, LyricsArea.ActualHeight - LinesPanel.ActualHeight - 24);
        return Math.Clamp(offset, lowest, 16);
    }

    private void LyricsArea_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (lyrics is null || lineBlocks.Count == 0) return;
        e.Handled = true;
        var next = (LinesOffset.HasAnimatedProperties ? scrollTarget : LinesOffset.Y) + e.Delta / 120.0 * 48;
        if (lyrics.IsSynced)
        {
            LinesPanel.UpdateLayout();
            var lowest = Math.Min(0, LyricsArea.ActualHeight * 0.45 - LinesPanel.ActualHeight);
            next = Math.Clamp(next, lowest, LyricsArea.ActualHeight * 0.45);
            manualScrollUntil = Stopwatch.GetTimestamp() + (long)(ManualScrollHold.TotalSeconds * Stopwatch.Frequency);
        }
        else
        {
            next = ClampPlainOffset(next);
        }
        scrollTarget = next;
        LinesOffset.BeginAnimation(TranslateTransform.YProperty, null);
        LinesOffset.Y = next;
    }

    private void UpdateProgress(TimeSpan position)
    {
        ElapsedText.Text = FormatTime(position);
        DurationText.Text = duration is { } length ? FormatTime(length) : "";
        var ratio = duration is { TotalSeconds: > 0 } total ? Math.Clamp(position / total, 0, 1) : 0;
        var width = Track.ActualWidth;
        TrackFill.Width = Math.Round(width * ratio, 1);
        TrackDotOffset.X = Math.Round(width * ratio, 1) - 4;
        TrackDot.Visibility = duration is null ? Visibility.Hidden : Visibility.Visible;
    }

    private void Track_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateProgress(Position);

    internal static string FormatTime(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private void SetPinned(bool pinned)
    {
        isPinned = pinned;
        Topmost = pinned;
        PinIcon.Text = pinned ? PinnedGlyph : UnpinnedGlyph;
        PinButton.Foreground = pinned ? Gold : Blush;
        PinButton.Background = pinned ? Frozen(0x29, 0xFF, 0xD0, 0x8A) : Brushes.Transparent;
        var label = pinned ? "Stop keeping lyrics on top" : "Keep lyrics on top";
        PinButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(PinButton, label);
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        SetPinned(!isPinned);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void LyricsWindow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        for (var source = e.OriginalSource as DependencyObject; source is not null; source = VisualTreeHelper.GetParent(source))
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase) return;
            if (ReferenceEquals(source, this)) break;
        }
        // The window moves itself with the pointer instead of Windows' move loop, so dragging
        // it to a screen edge never makes it fill the screen or half of it.
        dragStart = PointToScreen(e.GetPosition(this));
        dragLeft = Left;
        dragTop = Top;
        isDragging = CaptureMouse();
        e.Handled = isDragging;
    }

    private void LyricsWindow_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!isDragging) return;
        var now = PointToScreen(e.GetPosition(this));
        var scale = DeviceScale();
        // The window stops at the edges of the screen under the pointer, so no part of it
        // goes off the screen. Moving the pointer onto another screen moves it there.
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)now.X, (int)now.Y));
        var place = PlaceInside(ToWindowUnits(screen.WorkingArea, scale),
            dragLeft + (now.X - dragStart.X) / scale, dragTop + (now.Y - dragStart.Y) / scale,
            CurrentWidth, CurrentHeight);
        Left = place.X;
        Top = place.Y;
    }

    private void EndDrag()
    {
        if (!isDragging) return;
        isDragging = false;
        ReleaseMouseCapture();
    }

    private void ApplyPlacement(LyricsPlacement? placement)
    {
        var area = SystemParameters.WorkArea;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (placement is { IsValid: true })
        {
            var saved = new Rect(placement.Left, placement.Top, placement.Width, placement.Height);
            var visible = Rect.Intersect(saved, screen);
            if (!visible.IsEmpty && visible.Width >= 80 && visible.Height >= 60)
            {
                Width = Math.Min(saved.Width, screen.Width);
                Height = Math.Min(saved.Height, screen.Height);
                Left = saved.Left;
                Top = saved.Top;
                fullWidth = Width;
                fullHeight = Height;
                return;
            }
        }

        // At the right side of the screen, a little above the middle.
        Width = Math.Min(DefaultWidth, area.Width);
        Height = Math.Min(DefaultHeight, area.Height - 32);
        Left = area.Right - Width - 24;
        Top = area.Top + Math.Max(16, (area.Height - Height) * 0.3);
        fullWidth = Width;
        fullHeight = Height;
    }

    // Windows 11 rounds the corners and draws a thin wine-gold edge. Older Windows gets a drawn edge.
    private void ApplyWindowFrame()
    {
        // This small window draws in software: it costs little, and on some PCs a
        // hardware-drawn borderless window could show as an empty frame on screen.
        if (PresentationSource.FromVisual(this) is HwndSource source && source.CompositionTarget is { } target)
            target.RenderMode = RenderMode.SoftwareOnly;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            // No maximize or minimize box: Windows then offers no maximize, snap layout or minimize.
            const int GwlStyle = -16, MaximizeBox = 0x10000, MinimizeBox = 0x20000;
            SetWindowLong(handle, GwlStyle, GetWindowLong(handle, GwlStyle) & ~(MaximizeBox | MinimizeBox));
            // A tool window: Alt+Tab does not list it, like the taskbar.
            const int GwlExStyle = -20, ToolWindow = 0x80, AppWindow = 0x40000;
            SetWindowLong(handle, GwlExStyle, (GetWindowLong(handle, GwlExStyle) | ToolWindow) & ~AppWindow);
        }
        var round = 2; // DWMWCP_ROUND
        if (handle == IntPtr.Zero || DwmSetWindowAttribute(handle, 33, ref round, sizeof(int)) != 0)
        {
            Frame.BorderThickness = new Thickness(1);
            return;
        }
        var edge = 0x002B364F; // #4F362B as 0x00BBGGRR
        if (DwmSetWindowAttribute(handle, 34, ref edge, sizeof(int)) != 0) Frame.BorderThickness = new Thickness(1);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static Brush Frozen(byte r, byte g, byte b) => Frozen(0xFF, r, g, b);

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
