using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;
using Path = System.Windows.Shapes.Path;
using Brushes = System.Windows.Media.Brushes;
using Point = System.Windows.Point;

namespace OneApp;

// Settings editor that lets the user swap service positions on the wheel.
public partial class MainWindow
{
    private const double WheelLayoutDragThreshold = 8;
    private sealed record WheelLayoutTile(FrameworkElement Host, Border Outline, FrameworkElement Grip,
        ScaleTransform Scale, TranslateTransform Lift);
    private readonly Dictionary<ServiceId, WheelLayoutTile> wheelLayoutElements = new();
    private ServiceId? wheelLayoutSelected;
    private ServiceId? wheelLayoutPressed;
    private ServiceId? wheelLayoutTarget;
    private ServiceId? wheelLayoutHover;
    private Point wheelLayoutPressPoint;
    private bool isWheelLayoutDragging;
    private FrameworkElement? wheelLayoutGhost;
    private TextBlock? wheelLayoutLabel;
    private TextBlock? wheelLayoutHint;
    private TextBlock? wheelLayoutGlyph;
    private Ellipse? wheelLayoutHub;

    private static readonly Color WheelLayoutCyan = Color.FromRgb(0x42, 0xD9, 0xF3);

    // Draws the same orbital wheel as the switcher; sectors stay the invisible drag targets.
    private void BuildWheelLayoutEditor()
    {
        // A save can rebuild the editor during a press; the mouse must not stay captured.
        EndWheelLayoutPress();
        WheelLayoutCanvas.Children.Clear();
        wheelLayoutElements.Clear();
        wheelLayoutPressed = null;
        wheelLayoutTarget = null;
        wheelLayoutHover = null;
        isWheelLayoutDragging = false;
        wheelLayoutGhost = null;

        var enabled = WheelServices;
        if (wheelLayoutSelected is { } selected && !enabled.Contains(selected))
            wheelLayoutSelected = null;

        var disc = new Ellipse
        {
            Width = 492,
            Height = 492,
            StrokeThickness = 1,
            Stroke = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Fill = new RadialGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0xC0, 0x14, 0x1D, 0x2E), 0),
                    new GradientStop(Color.FromArgb(0xD0, 0x0A, 0x11, 0x20), 0.78),
                    new GradientStop(Color.FromArgb(0xE6, 0x05, 0x08, 0x0F), 1),
                }),
        };
        Canvas.SetLeft(disc, 4);
        Canvas.SetTop(disc, 4);
        WheelLayoutCanvas.Children.Add(disc);

        var orbit = new Ellipse
        {
            Width = WheelOrbitRadius * 2,
            Height = WheelOrbitRadius * 2,
            Stroke = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 1.5,
        };
        Canvas.SetLeft(orbit, WheelCenter - WheelOrbitRadius);
        Canvas.SetTop(orbit, WheelCenter - WheelOrbitRadius);
        WheelLayoutCanvas.Children.Add(orbit);

        var sweep = 360.0 / enabled.Length;
        for (var index = 0; index < enabled.Length; index++)
        {
            var service = enabled[index];
            var center = PointOnCircle(WheelOrbitRadius, -90 + index * sweep);
            var tile = CreateServiceTile(service);
            var grip = CreateGrip();
            var outline = new Border
            {
                Width = 82,
                Height = 82,
                CornerRadius = new CornerRadius(24),
                BorderThickness = new Thickness(0),
                IsHitTestVisible = false,
            };
            var scale = new ScaleTransform(1, 1);
            var lift = new TranslateTransform();
            var host = new Grid
            {
                Width = 84,
                Height = 84,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { scale, lift } },
            };
            host.Children.Add(tile);
            host.Children.Add(grip);
            host.Children.Add(outline);
            tile.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            tile.VerticalAlignment = System.Windows.VerticalAlignment.Center;
            Canvas.SetLeft(host, center.X - host.Width / 2);
            Canvas.SetTop(host, center.Y - host.Height / 2);
            WheelLayoutCanvas.Children.Add(host);
            wheelLayoutElements[service] = new WheelLayoutTile(host, outline, grip, scale, lift);
        }

        wheelLayoutHub = new Ellipse
        {
            Width = 136,
            Height = 136,
            Fill = new RadialGradientBrush(Color.FromRgb(0x1A, 0x27, 0x40), Color.FromRgb(0x0A, 0x12, 0x20)),
            StrokeThickness = 2,
        };
        Canvas.SetLeft(wheelLayoutHub, WheelCenter - 68);
        Canvas.SetTop(wheelLayoutHub, WheelCenter - 68);
        WheelLayoutCanvas.Children.Add(wheelLayoutHub);

        wheelLayoutGlyph = new TextBlock
        {
            Text = "\uE8AB",
            FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
            FontSize = 40,
            Foreground = new SolidColorBrush(WheelLayoutCyan),
            Width = 136,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(wheelLayoutGlyph, WheelCenter - 68);
        Canvas.SetTop(wheelLayoutGlyph, WheelCenter - 24);
        WheelLayoutCanvas.Children.Add(wheelLayoutGlyph);

        var text = new StackPanel { Width = 130, IsHitTestVisible = false };
        wheelLayoutLabel = new TextBlock
        {
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF7, 0xFB)),
            FontSize = 27,
            FontWeight = FontWeights.SemiBold,
        };
        wheelLayoutHint = new TextBlock
        {
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(WheelLayoutCyan),
            FontSize = 20,
            Margin = new Thickness(0, 2, 0, 0),
        };
        text.Children.Add(wheelLayoutLabel);
        text.Children.Add(wheelLayoutHint);
        Canvas.SetLeft(text, WheelCenter - 65);
        WheelLayoutCanvas.Children.Add(text);

        UpdateWheelLayoutVisuals();
    }

    private FrameworkElement CreateServiceTile(ServiceId service) => new ContentControl
    {
        Content = service,
        ContentTemplate = (DataTemplate)FindResource($"ServiceTile{service}"),
        Width = 80,
        Height = 80,
        IsHitTestVisible = false,
    };

    // Six small dots in the lower-right corner show that a tile can be moved.
    private static FrameworkElement CreateGrip()
    {
        var grip = new System.Windows.Controls.Primitives.UniformGrid
        {
            Columns = 2,
            Rows = 3,
            Width = 9,
            Height = 13,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = System.Windows.VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 9, 9),
            IsHitTestVisible = false,
        };
        for (var dot = 0; dot < 6; dot++)
            grip.Children.Add(new Ellipse { Width = 2.6, Height = 2.6, Fill = Brushes.White });
        return grip;
    }

    private void UpdateWheelLayoutVisuals()
    {
        var source = isWheelLayoutDragging ? wheelLayoutPressed : wheelLayoutSelected;
        var target = isWheelLayoutDragging && wheelLayoutTarget != wheelLayoutPressed ? wheelLayoutTarget : null;
        var hover = source is null ? wheelLayoutHover : null;
        var cyan = new LinearGradientBrush(Color.FromRgb(0x1C, 0xEB, 0xD7), WheelLayoutCyan, 45);
        foreach (var (service, item) in wheelLayoutElements)
        {
            var isSource = service == source;
            var isTarget = service == target;
            var isHover = service == hover;
            var isPlace = source is not null && !isSource && !isTarget && !isWheelLayoutDragging;
            var size = isSource ? 1.06 : isHover || isTarget ? 1.08 : 1;
            item.Scale.ScaleX = item.Scale.ScaleY = size;
            item.Lift.Y = isHover ? -6 : 0;
            item.Grip.Opacity = isSource ? 0 : isHover ? 0.6 : 0.22;
            item.Host.Opacity = isWheelLayoutDragging && isSource ? 0.3 : 1;
            item.Outline.BorderBrush = isSource || isTarget ? cyan
                : isHover ? new SolidColorBrush(Color.FromArgb(0xBF, 0x42, 0xD9, 0xF3))
                : isPlace ? new SolidColorBrush(Color.FromArgb(0x66, 0x42, 0xD9, 0xF3))
                : null;
            item.Outline.BorderThickness = new Thickness(isSource || isTarget ? 3 : isHover || isPlace ? 2 : 0);
            item.Outline.Effect = isSource || isTarget
                ? new System.Windows.Media.Effects.DropShadowEffect { Color = WheelLayoutCyan, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.6 }
                : null;
            // Dashed outlines mark the places a selected tile can go.
            item.Outline.Opacity = isPlace ? 0.9 : 1;
            item.Outline.Tag = isPlace ? "place" : null;
        }

        if (wheelLayoutLabel is null || wheelLayoutHint is null || wheelLayoutGlyph is null || wheelLayoutHub is null)
            return;

        (wheelLayoutLabel.Text, wheelLayoutHint.Text) =
            target is { } swapWith ? ($"Swap with {ServiceDisplayName(swapWith)}", string.Empty)
            : isWheelLayoutDragging && source is { } dragged ? (ServiceDisplayName(dragged), "Drop on a tile")
            : source is { } chosen ? (ServiceDisplayName(chosen), "Click another")
            : hover is { } pointed ? (ServiceDisplayName(pointed), "Drag or click")
            : (string.Empty, string.Empty);
        FitLabelFontSize(wheelLayoutLabel, 27, 130);
        var hasText = wheelLayoutLabel.Text.Length > 0;
        wheelLayoutGlyph.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        wheelLayoutHint.Visibility = wheelLayoutHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        wheelLayoutHub.Stroke = new SolidColorBrush(Color.FromArgb(source is null ? (byte)0xB3 : (byte)0xFF, 0x42, 0xD9, 0xF3));
        var text = (FrameworkElement)wheelLayoutLabel.Parent;
        text.Measure(new System.Windows.Size(130, double.PositiveInfinity));
        Canvas.SetTop(text, WheelCenter - text.DesiredSize.Height / 2);
    }

    private void WheelLayout_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (wheelLayoutHover is null || wheelLayoutPressed is not null)
            return;

        wheelLayoutHover = null;
        UpdateWheelLayoutVisuals();
    }

    private void WheelLayout_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(WheelLayoutCanvas);
        if (WheelSectorAt(point) is not { } service)
        {
            wheelLayoutSelected = null;
            UpdateWheelLayoutVisuals();
            return;
        }

        wheelLayoutPressed = service;
        wheelLayoutPressPoint = point;
        WheelLayoutCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void WheelLayout_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (wheelLayoutPressed is null)
        {
            var hover = WheelSectorAt(e.GetPosition(WheelLayoutCanvas));
            if (hover != wheelLayoutHover)
            {
                wheelLayoutHover = hover;
                UpdateWheelLayoutVisuals();
            }
            return;
        }

        if (wheelLayoutPressed is not { } pressed || e.LeftButton != MouseButtonState.Pressed)
            return;

        var point = e.GetPosition(WheelLayoutCanvas);
        if (!isWheelLayoutDragging && (point - wheelLayoutPressPoint).Length < WheelLayoutDragThreshold)
            return;

        if (!isWheelLayoutDragging)
        {
            isWheelLayoutDragging = true;
            wheelLayoutSelected = null;
            wheelLayoutGhost = CreateServiceTile(pressed);
            wheelLayoutGhost.Opacity = 0.92;
            WheelLayoutCanvas.Children.Add(wheelLayoutGhost);
        }

        Canvas.SetLeft(wheelLayoutGhost!, point.X - wheelLayoutGhost!.Width / 2);
        Canvas.SetTop(wheelLayoutGhost!, point.Y - wheelLayoutGhost!.Height / 2);
        wheelLayoutTarget = WheelSectorAt(point);
        UpdateWheelLayoutVisuals();
    }

    private void WheelLayout_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (wheelLayoutPressed is not { } pressed)
            return;

        var wasDragging = isWheelLayoutDragging;
        var target = WheelSectorAt(e.GetPosition(WheelLayoutCanvas));
        EndWheelLayoutPress();
        e.Handled = true;
        if (!wasDragging)
            ChooseWheelLayoutService(pressed);
        else if (target is { } other && other != pressed)
            SwapWheelServices(pressed, other);
        else
            UpdateWheelLayoutVisuals();
    }

    private void WheelLayout_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (wheelLayoutPressed is null)
            return;

        EndWheelLayoutPress();
        UpdateWheelLayoutVisuals();
    }

    private void EndWheelLayoutPress()
    {
        wheelLayoutPressed = null;
        wheelLayoutTarget = null;
        isWheelLayoutDragging = false;
        if (wheelLayoutGhost is not null)
        {
            WheelLayoutCanvas.Children.Remove(wheelLayoutGhost);
            wheelLayoutGhost = null;
        }

        if (WheelLayoutCanvas.IsMouseCaptured)
            WheelLayoutCanvas.ReleaseMouseCapture();
    }

    // A click selects a service; a click on a second service swaps the two.
    private void ChooseWheelLayoutService(ServiceId service)
    {
        if (wheelLayoutSelected is { } selected && selected != service)
        {
            wheelLayoutSelected = null;
            SwapWheelServices(selected, service);
            return;
        }

        wheelLayoutSelected = wheelLayoutSelected == service ? null : service;
        UpdateWheelLayoutVisuals();
    }

    private void SwapWheelServices(ServiceId first, ServiceId second)
    {
        var order = AppPreferences.NormalizeWheelOrder(preferences.WheelOrder);
        var firstIndex = Array.IndexOf(order, first);
        var secondIndex = Array.IndexOf(order, second);
        (order[firstIndex], order[secondIndex]) = (order[secondIndex], order[firstIndex]);
        SaveWheelOrder(order);
    }

    private void ResetWheelLayout_Click(object sender, RoutedEventArgs e)
    {
        wheelLayoutSelected = null;
        SaveWheelOrder(AppPreferences.DefaultWheelOrder.ToArray());
    }

    private void SaveWheelOrder(ServiceId[] order)
    {
        var previous = preferences.WheelOrder;
        preferences.WheelOrder = order;
        try
        {
            SavePreferences(preferences);
            ClearSettingsNotice();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            preferences.WheelOrder = previous;
            SettingsStatus.Text = "The wheel layout could not be saved. Check access to your local app-data folder.";
        }

        hoveredService = null;
        BuildWheelGeometry();
        BuildWheelLayoutEditor();
    }
}
