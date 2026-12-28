One App

YouTube, Spotify, X, Reddit, WhatsApp, GitHub, Instagram, HackerTube and LinkedIn in one Windows app.

Open One App from Windows Search, the Start menu, or your Desktop shortcut.
Sign in to each website with your own account. These are the services' normal
websites. One App does not create an account or ask you to send anyone a password.

Each time One App opens, it asks where you want to start. Click a service or
press its number. Other services load the first time you open them, which can
take a few seconds while a loading screen shows; after that, switching is instant.

On first run, One App shows a short guide to the wheel. To switch services later,
hold Ctrl+Space while One App is focused, point to a service and release the
shortcut. You can also click its wheel segment. The center cancels. If you do
not move the mouse after the wheel opens, releasing the keys just closes it.

The wheel also has Lyrics, Full screen and Settings actions. Press F11 to enter or toggle
fullscreen; press Esc to leave. Press Ctrl+R or F5 to refresh the active service.
You can replay the guide from Settings.

Switching keeps each service loaded. By default, hidden media pauses and waits
for you to press Play when you return. In Settings, turn on Keep Spotify playing
to let Spotify continue across services, Settings and the guide. Closing
One App always stops Spotify, including when the window closes to the tray.
Reopening does not start playback. Websites can still refresh themselves.

Closing the window keeps One App running in the tray. Click its tray icon to
restore it. Right-click the icon and choose Quit to fully exit. Pages reload after
a full quit, and unsaved drafts can be lost. Website sign-ins usually persist.

Your cookies and sign-ins stay in your Windows user profile at:
%LOCALAPPDATA%\OneApp\OneAppProfile
Never send this folder to anyone. The services still receive their normal web
traffic. One App adds no account sync or telemetry.

When there is a new version, One App shows "Update to" on the start screen and in
Settings, and a dot on the Settings gear. Choose it, then choose Restart to update.
Finish open drafts first. One App closes, installs the update and opens again. Nothing
downloads or installs before you choose it. To look for a new version, One App asks
GitHub (https://github.com) for its latest release. To uninstall,
open Windows Settings, Apps, Installed apps, and choose One App. Updates and
uninstall leave your website data in place. Uninstall does not remove the shared
Microsoft WebView2 Runtime.

This build is for Windows 10 22H2 and Windows 11 on Intel/AMD 64-bit PCs. It includes
the .NET runtime. Setup installs Microsoft WebView2 if it is missing; that step
needs internet access. The websites need internet access too.

Website sign-in and signup remain subject to each service's policies. Sign-in
windows and pages from the same site open in a panel inside One App; choose Back
to return to the service. Links to other websites open in your normal browser.
A second popup opened from that panel can still open its own window. One App starts with Windows only if you turn that on
in Settings.


LYRICS
While Spotify plays in One App, hold Ctrl+Space, point at the music note above Full
screen and release. A small window shows the song's lyrics; the line you hear now is
gold. It stays on top of other apps; click the pin to stop that. Drag it to move it
(it stops at the edges of the screen; it is not on the taskbar or in Alt+Tab), drag its edges to resize it, and close it with its X or by choosing Lyrics on the
wheel again. The size button next to the pin makes it smaller: Two lines shows the
line you hear now and the next one; One line shows only the line you hear now (point
at it to see its buttons). Click it again to go back to Full. It opens at the default
place and size each time. It stays above games in windowed or borderless mode, not in exclusive
full screen. The lyrics come from LRCLIB (https://lrclib.net), a free public lyrics
database: One App sends it only the song title, artist, album and length. Some songs
have no lyrics there, or no timing.

SETTINGS
Hold Ctrl+Space, point at the gear outside the wheel and release. Settings opens
in the same window. Choose wheel services, Spotify playback, Windows startup and close behavior.
Under Start screen order, drag a service to its new place on the start screen.
Under Wheel layout, drag a service onto another place to swap them on the wheel.
Each switch saves immediately; at least one service must stay on. Home
returns to the service and page you had open. Services keep their place and
return with media paused, except Spotify when Keep Spotify playing is on. This
choice is off by default. Turning it off or hiding Spotify from the wheel stops
Spotify. Turning it on never starts playback. Turning off tray mode makes closing quit the app;
unsaved website drafts may be lost. Startup is off by default. One App remembers
window size, position and maximized state automatically.
