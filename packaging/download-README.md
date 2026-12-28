# One App

YouTube, Spotify, X, Reddit, WhatsApp, GitHub, Instagram, HackerTube and LinkedIn in one Windows app, with a circular switcher.
Use your own service accounts. One App keeps sign-ins on your PC.

## Download and install

Download `OneApp-Setup.exe` from the
[latest release](https://github.com/MeltTheManual/one-app/releases/latest) and open it.
After installation, search for **One App** in Windows Search or open it from the
Start menu. Setup also offers a Desktop shortcut.

Requires Windows 10 22H2 or Windows 11 on an Intel/AMD 64-bit PC. The installer
includes .NET and installs Microsoft WebView2 if it is missing. Installing missing
WebView2 requires internet access, as do the websites themselves.

This is an unsigned early build. Windows or your browser may show a download or
publisher warning. No Windows security settings need to be disabled.

## Use

- Each time One App opens, choose the service to start with: click it or press
  its number. Other services load the first time you open them, which can take a
  few seconds; after that, switching is instant.
- On first run, a short guide shows how the wheel works. Replay it from Settings.
- Hold `Ctrl+Space` while One App is focused, hover a service and release to
  switch. Clicking a segment also works; the center cancels. The wheel also opens
  Full screen and Settings. If you do not move the mouse after the wheel opens,
  releasing the keys just closes it.
- `Ctrl+R` or `F5` refreshes the active service.
- `F11` enters or toggles fullscreen and `Esc` leaves it.
- Hidden media pauses by default. Returning waits for you to press Play.
- Turn on **Keep Spotify playing** in Settings to keep Spotify playing
  across services, Settings and Guide. The default is OFF. Turning it ON never
  starts playback. Turning it OFF or disabling Spotify stops it.
- Closing the window hides One App to its tray icon. Right-click the icon and
  choose Quit to exit fully. Closing always stops Spotify, whether Close uses
  the tray or quits. Restoring the window does not start playback.
- In Settings, Start screen order lets you choose which service is first, second
  and so on when One App opens.
- In Settings, Wheel layout lets you drag services to new places on the wheel.
- In Settings, each switch saves immediately. Home returns to the service
  and page you had open.
- Sign-in windows and pages from the same site open in a panel inside One App.
  Choose Back to return to the service. Links to other websites open in your
  normal browser.

## Accounts and local data

Sign in to each service through its normal website. Sign-in and account creation
remain subject to each service's policies. One App does not provide a separate
account, sync your sign-ins, or include anyone else's account data.

Cookies and sessions stay in `%LOCALAPPDATA%\OneApp\OneAppProfile`. Never share
that folder. The services receive their usual web traffic. After a full quit,
pages reload and unsaved drafts may be lost.

## Updates and uninstall

When there is a new version, One App shows **Update to** on the start screen and in
Settings. Choose it, then choose **Restart to update**. Nothing downloads or installs
before you choose it. Before you run a newer installer yourself, quit One App through
its tray menu. Remove One App through Windows Settings, Apps,
Installed apps. Updates and uninstall retain your local website data. Uninstall
also leaves the shared Microsoft WebView2 Runtime in place.

## Limits

- Websites can refresh their own pages, so an exact return to your place is not guaranteed.
- A second popup opened from the sign-in panel can still open its own window.
- Spotify needs the Widevine copy protection that Microsoft WebView2 includes.

Service names and marks belong to their owners. One App is not endorsed by YouTube,
Spotify, X, Reddit, WhatsApp, GitHub, Instagram, HackerTube or LinkedIn. Third-party
notices are included in the installation folder.
