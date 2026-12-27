using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;

namespace OneApp;

// Settings editor for the order of the start screen. It is a numbered list, so a moved
// tile takes its new place and the tiles between move along; the wheel editor swaps.
public partial class MainWindow
{
    private const double StartOrderDragThreshold = 8;
    // A drop farther than this from the tiles cancels the move.
    private const double StartOrderDropMargin = 40;
    private readonly Dictionary<ServiceId, Button> startOrderTiles = new();
    private ServiceId? startOrderSelected;
    private ServiceId? startOrderPressed;
    private Point startOrderPressPoint;
    private int startOrderTarget;
    private bool isStartOrderDragging;

    private ServiceId[] StartServices => AppPreferences.NormalizeStartOrder(preferences.StartOrder)
        .Where(preferences.EnabledServices.Contains)
        .ToArray();

    private void BuildStartOrderEditor()
    {
        EndStartOrderPress();
        StartOrderGrid.Children.Clear();
        startOrderTiles.Clear();
        var services = StartServices;
        if (startOrderSelected is { } selected && !services.Contains(selected))
            startOrderSelected = null;

        foreach (var service in services)
        {
            var content = new StackPanel();
            content.Children.Add(new Viewbox
            {
                Width = 38,
                Height = 38,
                Child = new ContentControl
                {
                    Content = service,
                    ContentTemplate = (DataTemplate)FindResource($"ServiceMark{service}"),
                    Focusable = false,
                },
            });
            content.Children.Add(new TextBlock
            {
                Text = ServiceDisplayName(service),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 9, 0, 0),
            });
            var tile = new Button
            {
                Style = (Style)FindResource("StartOrderTile"),
                Content = content,
                RenderTransform = new TranslateTransform(),
            };
            tile.Click += (_, _) => ChooseStartOrderService(service);
            StartOrderGrid.Children.Add(tile);
            startOrderTiles[service] = tile;
        }

        UpdateStartOrderColumns();
        UpdateStartOrderVisuals();
    }

    // Uses the start screen's own rows when there is room.
    private void UpdateStartOrderColumns() =>
        StartOrderGrid.Columns = StartOrderGrid.Children.Count > 8 && SettingsContent.Width >= 620 ? 5 : 4;

    private void UpdateStartOrderVisuals()
    {
        var chosen = isStartOrderDragging ? startOrderPressed : startOrderSelected;
        var services = StartServices;
        var shown = isStartOrderDragging && startOrderPressed is { } moving
            ? MoveService(services, moving, startOrderTarget)
            : services;
        for (var index = 0; index < shown.Length; index++)
        {
            var tile = startOrderTiles[shown[index]];
            tile.Tag = shown[index] == chosen ? "chosen" : null;
            AutomationProperties.SetAcceleratorKey(tile, (index + 1).ToString());
            AutomationProperties.SetName(tile, $"{ServiceDisplayName(shown[index])}, place {index + 1}");
        }

        StartOrderHint.Text = startOrderSelected is { } selected
            ? $"Click the new place for {ServiceDisplayName(selected)}."
            : "Drag a tile to its new place, or click the tile and then the place.";
    }

    private static ServiceId[] MoveService(ServiceId[] services, ServiceId service, int index)
    {
        var result = services.Where(id => id != service).ToList();
        result.Insert(Math.Clamp(index, 0, result.Count), service);
        return result.ToArray();
    }

    // The place under a point, or the tile's own place when the point is away from the tiles.
    private int StartOrderPlaceAt(Point point, int ownPlace)
    {
        var area = new Rect(0, 0, StartOrderGrid.ActualWidth, StartOrderGrid.ActualHeight);
        area.Inflate(StartOrderDropMargin, StartOrderDropMargin);
        if (!area.Contains(point))
            return ownPlace;

        var cell = StartOrderCell;
        var columns = StartOrderGrid.Columns;
        var rows = (startOrderTiles.Count + columns - 1) / columns;
        var column = Math.Clamp((int)Math.Floor(point.X / cell.Width), 0, columns - 1);
        var row = Math.Clamp((int)Math.Floor(point.Y / cell.Height), 0, rows - 1);
        return Math.Min(row * columns + column, startOrderTiles.Count - 1);
    }

    private System.Windows.Size StartOrderCell
    {
        get
        {
            var columns = StartOrderGrid.Columns;
            var rows = Math.Max(1, (startOrderTiles.Count + columns - 1) / columns);
            return new(StartOrderGrid.ActualWidth / columns, StartOrderGrid.ActualHeight / rows);
        }
    }

    private void StartOrder_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        startOrderPressed = null;
        foreach (var (service, tile) in startOrderTiles)
            if (tile.IsMouseOver)
                startOrderPressed = service;
        startOrderPressPoint = e.GetPosition(StartOrderGrid);
    }

    private void StartOrder_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (startOrderPressed is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        var point = e.GetPosition(StartOrderGrid);
        if (!isStartOrderDragging && (point - startOrderPressPoint).Length < StartOrderDragThreshold)
            return;

        // Taking the capture from the tile also stops its click.
        if (!isStartOrderDragging && !StartOrderGrid.CaptureMouse())
            return;

        DragStartOrderTo(point);
        e.Handled = true;
    }

    // The dragged tile follows the pointer; the others show where they will be.
    private void DragStartOrderTo(Point point)
    {
        if (startOrderPressed is not { } pressed)
            return;

        var services = StartServices;
        var ownPlace = Array.IndexOf(services, pressed);
        var target = StartOrderPlaceAt(point, ownPlace);
        var isNew = !isStartOrderDragging || target != startOrderTarget;
        isStartOrderDragging = true;
        startOrderSelected = null;
        startOrderTarget = target;

        var dragged = startOrderTiles[pressed];
        System.Windows.Controls.Panel.SetZIndex(dragged, 1);
        var follow = (TranslateTransform)dragged.RenderTransform;
        follow.X = point.X - startOrderPressPoint.X;
        follow.Y = point.Y - startOrderPressPoint.Y;
        if (!isNew)
            return;

        var cell = StartOrderCell;
        var columns = StartOrderGrid.Columns;
        var shown = MoveService(services, pressed, target);
        for (var place = 0; place < services.Length; place++)
        {
            if (services[place] == pressed)
                continue;
            var next = Array.IndexOf(shown, services[place]);
            var offset = (TranslateTransform)startOrderTiles[services[place]].RenderTransform;
            Slide(offset, TranslateTransform.XProperty, (next % columns - place % columns) * cell.Width);
            Slide(offset, TranslateTransform.YProperty, (next / columns - place / columns) * cell.Height);
        }

        UpdateStartOrderVisuals();
    }

    private static void Slide(TranslateTransform transform, DependencyProperty property, double value)
    {
        var duration = SystemParameters.ClientAreaAnimation ? 130 : 0;
        transform.BeginAnimation(property, new DoubleAnimation(value, TimeSpan.FromMilliseconds(duration))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void StartOrder_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!isStartOrderDragging)
        {
            // The tile's own click follows.
            startOrderPressed = null;
            return;
        }

        e.Handled = true;
        DropStartOrder();
    }

    private void DropStartOrder()
    {
        if (startOrderPressed is not { } pressed)
            return;

        var target = startOrderTarget;
        EndStartOrderPress();
        MoveStartService(pressed, target);
    }

    private void StartOrder_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        // A tile losing its own capture at the start of a drag also arrives here.
        if (isStartOrderDragging && ReferenceEquals(e.OriginalSource, StartOrderGrid))
            BuildStartOrderEditor();
    }

    private void EndStartOrderPress()
    {
        startOrderPressed = null;
        isStartOrderDragging = false;
        if (StartOrderGrid.IsMouseCaptured)
            StartOrderGrid.ReleaseMouseCapture();
    }

    // A click selects a tile; a click on another tile moves the first one to that place.
    private void ChooseStartOrderService(ServiceId service)
    {
        if (startOrderSelected is { } selected && selected != service)
        {
            startOrderSelected = null;
            MoveStartService(selected, Array.IndexOf(StartServices, service));
            startOrderTiles[selected].Focus();
            return;
        }

        startOrderSelected = startOrderSelected == service ? null : service;
        UpdateStartOrderVisuals();
    }

    private void MoveStartService(ServiceId service, int index)
    {
        var visible = new Queue<ServiceId>(MoveService(StartServices, service, index));
        // Hidden services keep their places.
        SaveStartOrder(AppPreferences.NormalizeStartOrder(preferences.StartOrder)
            .Select(id => preferences.EnabledServices.Contains(id) ? visible.Dequeue() : id)
            .ToArray());
    }

    private void ResetStartOrder_Click(object sender, RoutedEventArgs e)
    {
        startOrderSelected = null;
        SaveStartOrder(AppPreferences.DefaultStartOrder.ToArray());
    }

    private void SaveStartOrder(ServiceId[] order)
    {
        var previous = preferences.StartOrder;
        preferences.StartOrder = order;
        try
        {
            SavePreferences(preferences);
            ClearSettingsNotice();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            preferences.StartOrder = previous;
            SettingsStatus.Text = "The start screen order could not be saved. Check access to your local app-data folder.";
        }

        BuildStartOrderEditor();
    }
}
