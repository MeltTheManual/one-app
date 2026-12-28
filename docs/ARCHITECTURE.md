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
| `EngineWatch.cs` | Time limit for closing when the web engine is frozen |
| `Updater.cs`, `MainWindow.Updates.cs` | Finds, downloads and starts an update; its buttons |

## Service views

- A view is created the first time its service opens. It then stays loaded until the app
  quits. A switch changes only which view is visible.
- All views share one WebView2 profile in `%LOCALAPPDATA%\OneApp\OneAppProfile`. The browser
  engine keeps each site's cookies apart.
- A switch pauses media in the page and in its embedded frames, and mutes the hidden view.
  If the pause fails, the view stays muted. Spotify can continue when the user allows it.
- A view that is hidden for 5 seconds changes to WebView2's low memory level. This is
  repeated every 2 minutes, because a page can take its memory back.
- After a renderer failure the service shows Try again, which loads it again. A page that only
  froze comes back by itself. After a full browser-process exit, Try again builds the views
  again with the same profile.

WebView2 controls are separate native windows, so normal WPF content cannot cover them.
For this reason the wheel is a WPF popup, and Settings, the guide and the popup panel hide
the service view while they are open.

## A frozen web engine

Closing, showing or hiding a view waits for the browser process, with no time limit of its own. `EngineWatch`
therefore starts a 5-second limit on its own thread when a real close begins. If the engine is
frozen, it ends the browser process that One App started, then One App. Only `App` starts this
limit, so tests that close a `MainWindow` do not end the test process. A healthy engine can need
several seconds to end after its views closed; One App does not wait for that or end it. One App
holds its instance mutex until it exits; a launch in that time waits and then opens normally.

While One App is open, `EngineWatch` also sends the UI thread a signal every 2 seconds. When 10
signals in a row get no answer, it ends only the engine. The UI thread then continues and One App
shows Try again.

## Popups and links

`ClassifyPopup` decides where a new window opens:

- Blank popups, the service's own domains and known sign-in hosts open in a panel inside
  One App.
- Other `http` and `https` addresses open in the default browser, but only after a click or
  key press in the page. A page's own forwarding address, such as `youtube.com/redirect`,
  counts as another website.
- Other address types are blocked.

Compare host names exactly or by a real subdomain. `x.com.evil.example` is not `x.com`; a
test covers this.

## Settings

`%LOCALAPPDATA%\OneApp\settings.json` holds the enabled services, both orders, close
behavior, the Spotify choice and the window place. A save writes a temporary file and then
replaces the old one. Missing or invalid values get safe defaults. If the file cannot be read,
it is kept as `settings.backup.json` before a new one replaces it. `SchemaVersion` adds a
new service once for existing users and keeps their other choices.

## Lyrics

While the lyrics window is open, One App reads the song from the Spotify page's media
session once a second and asks LRCLIB for timed lyrics. Answers stay in memory only. For
Hindi, Urdu and Punjabi songs, One App prefers Urdu script or Roman letters.

## Updates

Only the copy that Setup installed looks for updates, so tests and development builds stay
offline. `Updater` reads the latest release from GitHub's public API. It accepts only a tag such
as `v1.2.3` with an `OneApp-Setup.exe` at One App's own release address and a SHA-256 in the
answer. A release without these is ignored, so publish a release only with its files.

The download goes to `%LOCALAPPDATA%\OneApp\Updates`. It must have the listed size and
SHA-256. One App checks the file again while it holds it open, right before it starts Setup.
This protects against a broken or changed download. It does not protect against a person who
controls the GitHub account, because Setup is not signed.

One App starts Setup with `/WAITPID=` and its own process ID, then quits. Setup waits for that
process, installs with only a progress window and opens One App again. It also opens One App when
the installation stops with an error, but not when Windows ends Setup before it can work.

## Tests

- `tests/OneApp.RecoveryTests` runs the real window off-screen with temporary settings. It
  does not read or change the settings or profile of an installed One App. `--browser` adds
  checks with a real web engine and a temporary profile. `--update-live` downloads the latest
  public Setup through the updater, but does not start it.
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
