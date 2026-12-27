using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using System.Windows.Media.Animation;

namespace OneApp;

public partial class MainWindow
{
    private const int QuickGuideStepCount = 3;
    private int quickGuideStep;
    private bool isQuickGuideOpen;
    private bool quickGuideReturnsToSettings;

    private void OpenQuickGuide(bool returnToSettings)
    {
        if (!isInitializationComplete || isClosed || isHiddenToTray || isQuickGuideOpen)
            return;

        quickGuideReturnsToSettings = returnToSettings;
        isQuickGuideOpen = true;
        isSettingsOpen = true;
        CloseSwitcher();
        SettingsPanel.Visibility = Visibility.Collapsed;
        ServiceFailureOverlay.Visibility = Visibility.Collapsed;
        foreach (var (service, view) in views)
        {
            view.Visibility = Visibility.Hidden;
            HideServiceMedia(service, view);
            if (requiresViewRestart)
            {
                isQuickGuideOpen = false;
                isSettingsOpen = false;
                UpdateActiveServicePresentation();
                return;
            }
        }
        HidePopupMedia();
        UpdatePopupPresentation(show: false);

        quickGuideStep = 0;
        QuickGuideExitButton.Content = returnToSettings ? "Back to Settings" : "Skip guide";
        QuickGuidePanel.Visibility = Visibility.Visible;
        UpdateQuickGuideStep();
        QuickGuideNextButton.Focus();
    }

    private void ShowQuickGuide_Click(object sender, RoutedEventArgs e) =>
        OpenQuickGuide(returnToSettings: true);

    private async void QuickGuideExit_Click(object sender, RoutedEventArgs e) =>
        await CloseQuickGuideAsync();

    private void QuickGuidePrevious_Click(object sender, RoutedEventArgs e)
    {
        if (quickGuideStep <= 0)
            return;

        quickGuideStep--;
        UpdateQuickGuideStep();
    }

    private async void QuickGuideNext_Click(object sender, RoutedEventArgs e)
    {
        if (quickGuideStep + 1 >= QuickGuideStepCount)
        {
            await CloseQuickGuideAsync();
            return;
        }

        quickGuideStep++;
        UpdateQuickGuideStep();
    }

    // Left and Right arrows move between steps while the guide is open.
    private void MoveQuickGuideStep(int direction)
    {
        var step = quickGuideStep + direction;
        if (step < 0 || step >= QuickGuideStepCount)
            return;

        quickGuideStep = step;
        UpdateQuickGuideStep();
    }

    private void UpdateQuickGuideStep()
    {
        QuickGuideProgress.Text = $"STEP {quickGuideStep + 1} OF {QuickGuideStepCount}";
        QuickGuidePreviousButton.IsEnabled = quickGuideStep > 0;
        QuickGuideNextButton.Content = quickGuideStep + 1 == QuickGuideStepCount ? "Done" : "Next";
        UpdateQuickGuideDots();

        var showsWheel = quickGuideStep is 0 or 1;
        GuideWheelDemo.Visibility = showsWheel ? Visibility.Visible : Visibility.Collapsed;
        GuideSwitchDemo.Visibility = quickGuideStep == 0 ? Visibility.Visible : Visibility.Collapsed;
        GuideActionsDemo.Visibility = quickGuideStep == 1 ? Visibility.Visible : Visibility.Collapsed;
        GuideShortcutsDemo.Visibility = quickGuideStep == 2 ? Visibility.Visible : Visibility.Collapsed;
        QuickGuidePointer.Visibility = showsWheel ? Visibility.Visible : Visibility.Collapsed;

        var (title, description) = quickGuideStep switch
        {
            0 => ("Switch services",
                "Hold Ctrl+Space to open the wheel and point at a service. Release the keys or click, and that service opens at once, where you left it."),
            1 => ("Settings, full screen and lyrics",
                "Open the wheel and point at the gear outside it, at the lower right. Release, and Settings opens in the same window. The button above the gear turns full screen on or off. The music note above that opens the lyrics of the song that plays in Spotify."),
            _ => ("Keyboard shortcuts",
                "Close this guide to try them. You can open it again at any time from Settings."),
        };

        QuickGuideStepTitle.Text = title;
        QuickGuideStepDescription.Text = description;

        foreach (var element in new UIElement[]
            { GuideWheelHighlight, GuideWheelLabel, GuideSwitchResult, GuideActionsResult })
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = 0;
        }

        GuideSettingsDemo.Background = new SolidColorBrush(Color.FromArgb(0xEB, 0x0E, 0x16, 0x26));
        GuideSettingsDemo.BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        GuideActiveContent().BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

        // Each picture shows the action first, then what happens after it.
        switch (quickGuideStep)
        {
            case 0:
                GuideWheelLabel.Text = "X";
                AnimateQuickGuidePointer(165, 191);
                RevealGuideElement(GuideWheelHighlight, 480);
                RevealGuideElement(GuideWheelLabel, 480);
                RevealGuideElement(GuideSwitchResult, 1100);
                break;
            case 1:
                GuideWheelLabel.Text = "Settings";
                AnimateQuickGuidePointer(284, 220);
                GuideSettingsDemo.Background = new SolidColorBrush(Color.FromRgb(0x16, 0x35, 0x3A));
                GuideSettingsDemo.BorderBrush = new SolidColorBrush(Color.FromRgb(0x5C, 0xF0, 0xE0));
                RevealGuideElement(GuideWheelLabel, 480);
                RevealGuideElement(GuideActionsResult, 1100);
                break;
        }
    }

    private UIElement GuideActiveContent() => quickGuideStep switch
    {
        1 => GuideActionsDemo,
        2 => GuideShortcutsDemo,
        _ => GuideSwitchDemo,
    };

    private static void RevealGuideElement(UIElement element, int delayMilliseconds) =>
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMilliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

    private void UpdateQuickGuideDots()
    {
        while (QuickGuideDots.Children.Count < QuickGuideStepCount)
            QuickGuideDots.Children.Add(new Border { Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 7, 0) });

        for (var index = 0; index < QuickGuideStepCount; index++)
        {
            var dot = (Border)QuickGuideDots.Children[index];
            var isCurrent = index == quickGuideStep;
            dot.Width = isCurrent ? 24 : 8;
            dot.Background = new SolidColorBrush(isCurrent
                ? Color.FromRgb(0x5C, 0xF0, 0xE0)
                : Color.FromRgb(0x4A, 0x55, 0x66));
        }
    }

    private void AnimateQuickGuidePointer(double left, double top)
    {
        var fromLeft = Canvas.GetLeft(QuickGuidePointer);
        var fromTop = Canvas.GetTop(QuickGuidePointer);
        if (!double.IsFinite(fromLeft)) fromLeft = left;
        if (!double.IsFinite(fromTop)) fromTop = top;

        QuickGuidePointer.BeginAnimation(Canvas.LeftProperty, null);
        QuickGuidePointer.BeginAnimation(Canvas.TopProperty, null);
        Canvas.SetLeft(QuickGuidePointer, left);
        Canvas.SetTop(QuickGuidePointer, top);

        var duration = new Duration(TimeSpan.FromMilliseconds(580));
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        QuickGuidePointer.BeginAnimation(Canvas.LeftProperty,
            new DoubleAnimation(fromLeft, left, duration) { EasingFunction = easing });
        QuickGuidePointer.BeginAnimation(Canvas.TopProperty,
            new DoubleAnimation(fromTop, top, duration) { EasingFunction = easing });
    }

    private async Task CloseQuickGuideAsync()
    {
        if (!isQuickGuideOpen)
            return;

        isQuickGuideOpen = false;
        QuickGuidePanel.Visibility = Visibility.Collapsed;
        var returnToSettings = quickGuideReturnsToSettings;
        quickGuideReturnsToSettings = false;

        if (!preferences.HasSeenQuickGuide)
        {
            preferences.HasSeenQuickGuide = true;
            try
            {
                SavePreferences(preferences, automatic: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                preferences.HasSeenQuickGuide = false;
                preferencesNotice = "One App could not save that you viewed the guide. It may appear again next time.";
            }
        }

        if (returnToSettings)
        {
            SettingsPanel.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(preferencesNotice))
                SettingsStatus.Text = preferencesNotice;
            SettingsBackButton.Focus();
            return;
        }

        isSettingsOpen = false;
        UpdateActiveServicePresentation();
        if (activeService is { } service && views.TryGetValue(service, out var view))
            await RestoreServicePlaybackAsync(service, view, preserveMusic: true);
    }
}
