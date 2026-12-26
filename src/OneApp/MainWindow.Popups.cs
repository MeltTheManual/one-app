using System.Diagnostics;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace OneApp;

// Site popups: sign-in and same-site windows open in a panel inside One App, so the
// page keeps its link to the service that opened it. Other websites open in the
// default browser.
public partial class MainWindow
{
    internal enum PopupTarget
    {
        Panel,
        Browser,
        Blocked,
    }

    private static readonly IReadOnlyDictionary<ServiceId, string[]> ServiceSiteDomains =
        new Dictionary<ServiceId, string[]>
        {
            [ServiceId.YouTube] = ["youtube.com", "youtu.be"],
            [ServiceId.Spotify] = ["spotify.com"],
            [ServiceId.X] = ["x.com", "twitter.com"],
            [ServiceId.Reddit] = ["reddit.com", "redd.it"],
            [ServiceId.WhatsApp] = ["whatsapp.com"],
            [ServiceId.GitHub] = ["github.com"],
            [ServiceId.Instagram] = ["instagram.com"],
            [ServiceId.HackerTube] = ["hackertube.org"],
            // LinkedIn also offers Microsoft sign-in, which opens in a popup.
            [ServiceId.LinkedIn] = ["linkedin.com", "login.microsoftonline.com", "login.live.com"],
        };

    // Supported sign-in providers that the services open in popups.
    private static readonly string[] SignInDomains = ["accounts.google.com", "appleid.apple.com", "facebook.com"];

    private WebView2? popupView;
    private ServiceId? popupService;
    private bool isPopupOpening;

    internal static PopupTarget ClassifyPopup(ServiceId service, string? uri)
    {
        // Sign-in scripts often open a blank window first and fill it in later.
        if (string.IsNullOrEmpty(uri) || uri == "about:blank")
        {
            return PopupTarget.Panel;
        }

        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp))
        {
            return PopupTarget.Blocked;
        }

        // LinkedIn sends links to other websites through its own redirect pages.
        if (service == ServiceId.LinkedIn
            && (parsed.AbsolutePath.StartsWith("/safety/go", StringComparison.OrdinalIgnoreCase)
                || parsed.AbsolutePath.StartsWith("/redir/", StringComparison.OrdinalIgnoreCase)))
        {
            return PopupTarget.Browser;
        }

        var host = parsed.IdnHost.ToLowerInvariant();
        return ServiceSiteDomains[service].Concat(SignInDomains)
            .Any(domain => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal))
            ? PopupTarget.Panel
            : PopupTarget.Browser;
    }

    private async void ServiceView_NewWindowRequested(ServiceId service, CoreWebView2NewWindowRequestedEventArgs args)
    {
        if (HandleOutsidePanel(service, args))
        {
            return;
        }

        // Only the service on screen may open a panel; a hidden service's popup is dropped.
        if (webEnvironment is not { } environment || isClosed || requiresViewRestart || isPopupOpening
            || activeService != service)
        {
            args.Handled = true;
            return;
        }

        var generation = viewGeneration;
        var deferral = args.GetDeferral();
        isPopupOpening = true;
        WebView2? view = null;
        try
        {
            ClosePopupPanel(restoreService: false);
            view = new WebView2 { Visibility = Visibility.Hidden };
            PopupViewHost.Children.Add(view);
            await view.EnsureCoreWebView2Async(environment);
            if (isClosed || requiresViewRestart || generation != viewGeneration || activeService != service)
            {
                RemovePopupView(view);
                args.Handled = true;
                return;
            }

            ConfigurePopupView(service, view);
            args.NewWindow = view.CoreWebView2;
            args.Handled = true;
            popupView = view;
            popupService = service;
            PopupBackText.Text = $"←  Back to {ServiceDisplayName(service)}";
            PopupTitle.Text = "";
            UpdateActiveServicePresentation();
            FocusActiveView();
        }
        catch (Exception)
        {
            if (view is not null)
            {
                RemovePopupView(view);
            }

            // Without a panel, the request falls back to the default site window.
            args.Handled = false;
        }
        finally
        {
            isPopupOpening = false;
            deferral.Complete();
        }
    }

    // Returns true when the request goes to the default browser or is blocked.
    private static bool HandleOutsidePanel(ServiceId service, CoreWebView2NewWindowRequestedEventArgs args)
    {
        switch (ClassifyPopup(service, args.Uri))
        {
            case PopupTarget.Browser:
                args.Handled = true;
                OpenInDefaultBrowser(args.Uri);
                return true;
            case PopupTarget.Blocked:
                args.Handled = true;
                return true;
            default:
                return false;
        }
    }

    private static void OpenInDefaultBrowser(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // No default browser or a blocked launch: the link simply does not open.
        }
    }

    // The WPF WebView2 control closes its whole parent window when a page calls
    // window.close(). Sign-in popups do this when they finish, which would hide One App
    // to the tray. Remove that built-in handler; One App handles the request itself.
    // The handler belongs to the control or to a helper object that one of its fields holds.
    internal static bool DetachParentWindowClose(WebView2 view)
    {
        const System.Reflection.BindingFlags Members =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly;
        try
        {
            var owners = new List<object> { view };
            for (var type = view.GetType(); type is not null && type != typeof(System.Windows.Interop.HwndHost); type = type.BaseType)
                owners.AddRange(type.GetFields(Members)
                    .Where(field => !field.FieldType.IsValueType && field.FieldType != typeof(string))
                    .Select(field => field.GetValue(view)).OfType<object>());
            foreach (var owner in owners)
            {
                for (var type = owner.GetType(); type is not null; type = type.BaseType)
                {
                    var method = type.GetMethod("CoreWebView2_WindowCloseRequested", Members);
                    if (method is null) continue;
                    view.CoreWebView2.WindowCloseRequested -=
                        (EventHandler<object>)Delegate.CreateDelegate(typeof(EventHandler<object>), owner, method);
                    return true;
                }
            }
        }
        catch (Exception)
        {
            // Without the built-in handler's details, the request keeps the default behavior.
        }
        return false;
    }

    private void ConfigurePopupView(ServiceId service, WebView2 view)
    {
        var core = view.CoreWebView2;
        DetachParentWindowClose(view);
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x20, 0x21, 0x24);
        core.DocumentTitleChanged += (_, _) =>
        {
            if (ReferenceEquals(popupView, view))
            {
                PopupTitle.Text = core.DocumentTitle;
            }
        };
        // The page closes itself when sign-in finishes. Close after the event returns.
        core.WindowCloseRequested += (_, _) =>
            Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(popupView, view))
                {
                    ClosePopupPanel(restoreService: true);
                }
            });
        // A popup from the panel keeps the site's own window, so its opener link stays intact.
        core.NewWindowRequested += (_, args) => HandleOutsidePanel(service, args);
    }

    private void PopupCloseButton_Click(object sender, RoutedEventArgs e) =>
        ClosePopupPanel(restoreService: true);

    private bool IsPopupShownFor(ServiceId service) =>
        popupView is not null && popupService == service && !isSettingsOpen;

    private void UpdatePopupPresentation(bool show)
    {
        PopupPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (popupView is not null)
        {
            popupView.Visibility = show ? Visibility.Visible : Visibility.Hidden;
        }
    }

    private void ClosePopupPanel(bool restoreService)
    {
        if (popupView is not { } view)
        {
            return;
        }

        popupView = null;
        popupService = null;
        UpdatePopupPresentation(show: false);
        RemovePopupView(view);
        if (restoreService)
        {
            UpdateActiveServicePresentation();
            FocusActiveView();
        }
    }

    private void RemovePopupView(WebView2 view)
    {
        PopupViewHost.Children.Remove(view);
        view.Dispose();
    }
}
