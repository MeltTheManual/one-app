# One App

One App puts YouTube, Spotify, X, Reddit, WhatsApp, GitHub, Instagram, HackerTube and
LinkedIn in one Windows window. Hold `Ctrl+Space`, point at a service on the wheel and
release. The service is still signed in and still at the place where you left it.

![The One App start screen with nine numbered services](docs/images/start-screen.png)

## What it does

- **Start screen.** Choose the first service with a click or a number key. No website
  loads before you choose.
- **Wheel.** `Ctrl+Space` opens it over the current page. Services stay loaded, so a
  switch does not reload them.
- **Your order.** In Settings, choose which services are on, their order on the start
  screen and their places on the wheel.
- **Quiet by default.** Video and music pause when you switch away. You can let Spotify
  continue.
- **Lyrics.** A small window shows the lyrics of the song that plays in Spotify.
- **Less memory.** Hidden services give memory back to Windows and keep running.

| Wheel | Lyrics window (sample text) |
|---|---|
| ![The wheel, pointing at LinkedIn](docs/images/wheel.png) | ![The lyrics window with one highlighted line](docs/images/lyrics.png) |

![The Settings page with service switches and start screen order](docs/images/settings.png)

## Download

1. Open the [latest release](https://github.com/MeltTheManual/one-app/releases/latest) and
   download `OneApp-Setup.exe`.
2. Run it, then open **One App** from the Start menu.

You need Windows 10 22H2 or Windows 11 (x64). Setup includes .NET and installs WebView2 if it
is missing. Setup is not signed, so Windows can show an unknown publisher warning. To check
your download, compare its SHA-256 with the value on the release page:

```powershell
Get-FileHash OneApp-Setup.exe
```

## Update

One App looks for a new version when it opens and every six hours. When there is one, the start
screen and Settings show **Update to** with the version, and the Settings gear on the wheel has a
dot. Choose it to download the update, then choose **Restart to update**. One App closes,
installs the update and opens again. Your sign-ins and settings stay. Nothing downloads or
installs before you choose it.

Version 0.3.44 and older do not have this. Quit One App from its tray icon and run the new
Setup once.

## Privacy

- You sign in on each service's own website. One App does not see or ask for your password.
- Cookies and sign-ins stay on your PC, in `%LOCALAPPDATA%\OneApp\OneAppProfile`. **Never
  share that folder**: it holds your signed-in sessions.
- One App has no server, no account and no telemetry. The websites receive their normal
  web traffic.
- While the lyrics window is open, One App sends the song title, artist, album and length
  to [LRCLIB](https://lrclib.net) to find the lyrics. It sends no account data.
- To look for a new version, One App asks GitHub for its latest release. GitHub sees your IP
  address and your One App version, as with any download.

## Build and run

You need Windows 10 22H2 or Windows 11 (x64), the
[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (a newer SDK also needs the
.NET 8 Desktop Runtime), and the
[WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), which most
updated Windows PCs already have.

```powershell
git clone https://github.com/MeltTheManual/one-app.git
cd one-app
dotnet run --project src/OneApp
```

To build an installer, install [Inno Setup 6](https://jrsoftware.org/isdl.php) and run:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/Build-Setup.ps1 -CompilerPath "<path to ISCC.exe>"
```

The result is in `artifacts\setup-<id>\release`. The installer is not signed, so Windows
can show a publisher warning.

## Keys

| Key | Action |
|---|---|
| `Ctrl+Space` (hold) | Open the wheel; release to choose |
| `1` to `9` | Choose a service on the start screen |
| `Ctrl+R` or `F5` | Refresh the current service |
| `F11` / `Esc` | Enter / leave full screen |

## Contribute

Changes are welcome through pull requests. Read [CONTRIBUTING.md](CONTRIBUTING.md) first.
Report security problems privately, as [SECURITY.md](SECURITY.md) explains.
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains how the app works.

## License

The code has the [MIT License](LICENSE). Service names and logos belong to their owners
and are not covered by that license; see
[THIRD-PARTY-NOTICES.txt](packaging/THIRD-PARTY-NOTICES.txt). One App is independent and is
not endorsed by any of these services.
