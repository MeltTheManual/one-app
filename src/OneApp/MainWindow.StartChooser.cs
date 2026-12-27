using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace OneApp;

public partial class MainWindow
{
    private sealed record WarmEngine(CoreWebView2Environment Environment, WebView2? View);

    private bool isStartChooserOpen;
    private ServiceId? startService;
    private Task<WarmEngine?>? engineWarmup;

    private IEnumerable<System.Windows.Controls.Button> VisibleStartTiles =>
        StartChooserServices.Children.OfType<System.Windows.Controls.Button>()
            .Where(tile => tile.Visibility == Visibility.Visible);

    // Services start loading only after a choice, so no service opens before the user picks one.
    private void OpenStartChooser()
    {
        if (hasInitializationStarted || isClosed || isStartChooserOpen)
            return;

        var tiles = StartChooserServices.Children.OfType<System.Windows.Controls.Button>()
            .ToDictionary(tile => Enum.Parse<ServiceId>((string)tile.Tag));
        StartChooserServices.Children.Clear();
        foreach (var service in AppPreferences.NormalizeStartOrder(preferences.StartOrder))
            StartChooserServices.Children.Add(tiles[service]);

        foreach (var tile in StartChooserServices.Children.OfType<System.Windows.Controls.Button>())
            tile.Visibility = Enum.TryParse<ServiceId>(tile.Tag as string, out var service)
                && preferences.EnabledServices.Contains(service)
                ? Visibility.Visible
                : Visibility.Collapsed;

        // Rows of four; nine tiles use five and four, so no tile is alone in a row.
        StartChooserServices.MaxWidth = VisibleStartTiles.Count() > 8 ? 770 : 616;

        var number = 1;
        foreach (var tile in VisibleStartTiles)
            AutomationProperties.SetAcceleratorKey(tile, (number++).ToString());

        isStartChooserOpen = true;
        StartChooserPanel.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => StartChooserPanel.Focus());
    }

    // Starts the empty web engine while the user chooses. No website loads before a choice.
    private void StartEngineWarmup()
    {
        if (isStartChooserOpen && engineWarmup is null)
            engineWarmup = WarmUpEngineAsync();
    }

    private async Task<WarmEngine?> WarmUpEngineAsync()
    {
        CoreWebView2Environment environment;
        try
        {
            environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: ProfileRoot);
        }
        catch (Exception)
        {
            return null;
        }

        if (isClosed)
            return null;

        var view = new WebView2 { Visibility = Visibility.Hidden };
        ViewHost.Children.Add(view);
        try
        {
            await view.EnsureCoreWebView2Async(environment);
            EngineWatch.Track(view.CoreWebView2.BrowserProcessId);
            if (!isClosed && view.CoreWebView2 is not null)
                return new WarmEngine(environment, view);
        }
        catch (Exception)
        {
            // Initialization creates the engine again and reports any real failure.
        }

        ViewHost.Children.Remove(view);
        DisposeView(view);
        return isClosed ? null : new WarmEngine(environment, null);
    }

    private void ShowServiceLoading(ServiceId service)
    {
        ServiceLoadingMark.ContentTemplate = (DataTemplate)FindResource($"ServiceMark{service}");
        ServiceLoadingMark.Content = service;
        ServiceLoadingText.Text = $"Opening {ServiceDisplayName(service)}\u2026";
        if (ServiceLoadingOverlay.Visibility == Visibility.Visible)
            return;

        ServiceLoadingOverlay.Visibility = Visibility.Visible;
        ServiceLoadingBarOffset.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(-48, 136, TimeSpan.FromMilliseconds(1100))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
    }

    private void HideServiceLoading()
    {
        ServiceLoadingOverlay.Visibility = Visibility.Collapsed;
        ServiceLoadingBarOffset.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
    }

    private async void StartChooserService_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<ServiceId>(tag, out var service))
            await ChooseStartServiceAsync(service);
    }

    // Number keys 1-9 choose the matching visible tile.
    private bool TryChooseStartServiceByKey(Key key)
    {
        var number = key is >= Key.D1 and <= Key.D9 ? key - Key.D1 + 1
            : key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad1 + 1
            : 0;
        if (!isStartChooserOpen || number == 0)
            return false;

        var tile = VisibleStartTiles.ElementAtOrDefault(number - 1);
        if (tile is null || !Enum.TryParse<ServiceId>(tile.Tag as string, out var service))
            return false;

        _ = ChooseStartServiceAsync(service);
        return true;
    }

    private async Task ChooseStartServiceAsync(ServiceId service)
    {
        if (!isStartChooserOpen)
            return;

        isStartChooserOpen = false;
        startService = service;
        StartChooserPanel.Visibility = Visibility.Collapsed;
        ShowServiceLoading(service);
        await InitializeViewsAsync();
    }
}
