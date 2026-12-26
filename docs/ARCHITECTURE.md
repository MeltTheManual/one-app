# How One App works

One App is a C# / .NET 8 WPF app. Each service runs in its own Microsoft Edge WebView2
control. There is no server.

## Main files

| File | Contents |
|---|---|
| `src/OneApp/MainWindow.xaml(.cs)` | Window, service views, wheel, tray, media pause, memory, recovery |
| `MainWindow.StartChooser.cs` | Start screen |
| `MainWindow.Settings.cs`, `MainWindow.StartOrder.cs`, `MainWindow.WheelLayout.cs` | Settings page and its two order editors |
| `MainWindow.Popups.cs` | Where popups and outside links open |
| `MainWindow.QuickGuide.cs` | First-run guide |
| `MainWindow.Lyrics.cs`, `Lyrics.cs`, `LyricsScript.cs`, `LyricsWindow.xaml(.cs)` | Lyrics window and LRCLIB client |
| `AppPreferences.cs` | Settings file |
| `SingleInstance.cs` | One running copy for each Windows user |

## Service views

- A view is created the first time its service opens. It then stays loaded until the app
  quits. A switch changes only which view is visible.
- All views share one WebView2 profile in `%LOCALAPPDATA%\OneApp\OneAppProfile`. The browser
  engine keeps each site's cookies apart.
- A switch pauses media in the page and in its embedded frames, and mutes the hidden view.
  If the pause fails, the view stays muted. Spotify can continue when the user allows it.
- A view that is hidden for 5 seconds changes to WebView2's low memory level. This is
  repeated every 2 minutes, because a page can take its memory back.
- After a renderer failure the service reloads. After a full browser-process exit the views
  are built again with the same profile.

WebView2 controls are separate native windows, so normal WPF content cannot cover them.
For this reason the wheel is a WPF popup, and Settings, the guide and the popup panel hide
the service view while they are open.

## Popups and links

`ClassifyPopup` decides where a new window opens:

- Blank popups, the service's own domains and known sign-in hosts open in a panel inside
  One App.
- Other `http` and `https` addresses open in the default browser.
- Other address types are blocked.

Compare host names exactly or by a real subdomain. `x.com.evil.example` is not `x.com`; a
test covers this.

## Settings

`%LOCALAPPDATA%\OneApp\settings.json` holds the enabled services, both orders, close
behavior, the Spotify choice and the window place. A save writes a temporary file and then
replaces the old one. Missing or invalid values get safe defaults. `SchemaVersion` adds a
new service once for existing users and keeps their other choices.

## Lyrics

While the lyrics window is open, One App reads the song from the Spotify page's media
session once a second and asks LRCLIB for timed lyrics. Answers stay in memory only. For
Hindi, Urdu and Punjabi songs, One App prefers Urdu script or Roman letters.

## Tests

- `tests/OneApp.RecoveryTests` runs the real window off-screen with temporary settings. It
  does not read or change the settings or profile of an installed One App. `--browser` adds
  checks with a real web engine and a temporary profile.
- `tests/OneApp.LaunchTests` checks the single-instance rules.
- `tests/Install-OneApp.Tests.ps1` checks that the development installer does not replace an
  installation made by Setup.

## Add a service

1. Add a value to `ServiceId` (`MainWindow.xaml.cs`) and its place in the default orders (`AppPreferences.cs`).
   Raise `SchemaVersion`.
2. Add the home address, wheel and tile elements, and popup domains.
3. Add the logo to `Assets/ServiceLogos`, its source to `packaging/THIRD-PARTY-NOTICES.txt`
   and the file to `packaging/release-inputs.json`.
4. Update the tests and the lists of services in the documents.
