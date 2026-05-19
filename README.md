# PigeonPost

<p align="center">
  <img src="Assets/new_banner.png" alt="PigeonPost" width="220"/>
</p>

<p align="center">
  <a href="https://holgerimbery.github.io/PigeonPost/">🌐 Website</a> ·
  <a href="https://holgerimbery.github.io/PigeonPost/privacy.html">🔒 Privacy Policy</a> ·
  <a href="https://apps.microsoft.com/detail/9N8PQB3FXMZH?hl=en-us&gl=DE&ocid=pdpshare">⬇️ Microsoft Store</a> ·
  <a href="https://github.com/holgerimbery/PigeonPost/releases/latest">⬇️ GitHub Releases</a> ·
  <a href="https://github.com/holgerimbery/PigeonPost/issues">🐛 Support</a>
</p>

PigeonPost is a lightweight Windows 11 tray application that exposes a simple
local HTTP API for transferring files and clipboard content from any network-connected
device to your Windows PC.

Any HTTP-capable client can use it — automation tools like Android Tasker,
command-line utilities like `curl`, scripts, or custom apps.
No cloud service, no account, no setup beyond the app itself.

The [HTTP API is fully documented in the wiki](https://github.com/holgerimbery/PigeonPost/wiki/HTTP-API-Reference) —
making it straightforward to build a native companion app for Android, Linux, macOS,
or any other platform.

**iPhone and iPad users** can get the [PigeonPostCompanion app on the App Store](https://apps.apple.com/us/app/pigeonpost-companion/id6765725869).

<p align="center">
  <img src="Assets/PigeonPostGUI.jpg" alt="PigeonPostGui" width="600"/>
</p>

---

## What you get

- **Local HTTP API** on port 2560 — receive files, read and write the clipboard
- **Pigeon + envelope app icon** shown in the title bar, taskbar, and Alt+Tab
- **Mica window** with automatic dark / light theming (Windows 11 Fluent colour palette)
- **Live status indicator** mirrored on the tray icon (green = running, amber = paused)
- **Stat cards**: Files received · Clipboard sends · Clipboard reads · Uptime
- **Collapsible activity log** with colour-coded entries that adapt to the current theme
- **Pause / Resume** — keeps the port open but returns `503` to all incoming requests
- **Open Downloads** button
- **Settings dialog** (⚙️ gear button) — configure the downloads folder, choose Light / Dark / System theme, toggle Start with Windows, enable bearer-token authentication, configure Network (virtual adapter filtering), Keep-awake whitelist, and beta update channel
- **Bearer token authentication** — optional; generate a random token once, copy it to any client, toggle enforcement on/off without restarting the server
- **Help button** (❓) — opens the GitHub repository documentation in your default browser
- **Minimize to tray** — the close button hides the window; left-click the icon to restore
- **Tray context menu**: Show window · Pause / Resume · Quit
- **Start with Windows** — optional autostart toggle; app launches hidden to tray
- **Smart network monitoring** — detects WiFi ↔ LAN switches, IP changes, and offline events; restarts the listener automatically on relevant changes; shows interface type `(Wi-Fi)` / `(Ethernet)` / `(Offline)` next to the listen address
- **Virtual adapter filtering** — automatically excludes Hyper-V, VMware, and VirtualBox virtual adapters from IP selection; configurable in **Settings → Network**
- **mDNS / Bonjour auto-discovery** — advertises the server as `_pigeonpost._tcp` on the local network so the iOS companion app can find your PC automatically without typing an IP address
- **PC-to-PC Peers** — push clipboard text or files directly to other PigeonPost instances on the same network; peers are auto-discovered via mDNS, optionally secured with a bearer token, and saved for quick reuse
- **Keep Awake** — allow trusted peer PCs to prevent sleep / screensaver via `keepawake: ping`; configurable whitelist in **Settings → Keep-awake**
- **Auto-update** — checks GitHub Releases on startup and every 24 hours; shows an in-app banner when a new version is available; one click installs and restarts

---

## PC-to-PC Peer Sharing

PigeonPost can push clipboard content and files **directly to other PigeonPost instances** running on the same network — no cloud relay, no account.

Open the **Peers** window (🖥️ button in the main window) to:

1. **Discover** — nearby PigeonPost PCs appear automatically via mDNS/Bonjour while the window is open
2. **Save** — click **Add to Peers** on a discovered machine (or fill in the form manually) and optionally add a bearer token for authenticated endpoints
3. **Edit** — update the name, host, port, or token of any saved peer at any time with the ✏️ button
4. **Send** — click **Send Clipboard** or **Send File** on any saved peer to push content instantly

Full setup and usage details are in the [PC-to-PC Peers wiki page](https://github.com/holgerimbery/PigeonPost/wiki/PC-to-PC-Peers).

---

## Authentication

PigeonPost includes optional **bearer token authentication** — disabled by default.
Full details (setup, client usage, curl examples, status codes) are in the
[HTTP API Reference → Authentication](https://github.com/holgerimbery/PigeonPost/wiki/HTTP-API-Reference#authentication) wiki page.

---

## Install

### Option 1 — Microsoft Store (recommended)

The preferred installation method. Get PigeonPost from the Microsoft Store for automatic system-managed updates and a fully verified installation:

[![Get it from Microsoft](https://get.microsoft.com/images/en-us%20dark.svg)](https://apps.microsoft.com/detail/9N8PQB3FXMZH?hl=en-us&gl=DE&ocid=pdpshare)

[https://apps.microsoft.com/detail/9N8PQB3FXMZH?hl=en-us&gl=DE&ocid=pdpshare](https://apps.microsoft.com/detail/9N8PQB3FXMZH?hl=en-us&gl=DE&ocid=pdpshare)

### Option 2 — winget

Install via **Windows Package Manager** from the command line:

```
winget install HolgerImbery.PigeonPost
```

To upgrade later:

```
winget upgrade HolgerImbery.PigeonPost
```

### Option 3 — GitHub Releases (direct installer)

Download the installer for your architecture from the [latest GitHub Release](https://github.com/holgerimbery/PigeonPost/releases/latest) and run it.

| Architecture | Installer |
|---|---|
| **Intel / AMD 64-bit** (most PCs) | `PigeonPost-win-x64-Setup.exe` |
| **ARM 64-bit** (Snapdragon X, Surface Pro X, …) | `PigeonPost-win-arm64-Setup.exe` |

> ⚠️ **Note:** The installer downloaded from GitHub is not code-signed. Your browser may show a security warning when downloading, and Windows SmartScreen may prompt you before running it. This is expected behaviour for unsigned executables — the file is safe. To avoid these warnings, prefer the Microsoft Store or winget options above.

The installer is built by Velopack and handles installation, Start Menu shortcuts, and future auto-updates.
Each architecture has its own update feed (`releases.win-x64.json` / `releases.win-arm64.json`).
Velopack stamps the channel into the installation so the in-app updater always fetches the correct feed automatically — no configuration required.



---

## Documentation

Full documentation is in the [project wiki](https://github.com/holgerimbery/PigeonPost/wiki):

| Page | Description |
|---|---|
| [HTTP API Reference](https://github.com/holgerimbery/PigeonPost/wiki/HTTP-API-Reference) | Clipboard operations, file transfer, bearer authentication, status codes, and curl examples |
| [iOS Shortcuts](https://github.com/holgerimbery/PigeonPost/wiki/iOS-Shortcuts) | Step-by-step Shortcuts setup for iPhone / iPad (English + German) |
| [Remote Access](https://github.com/holgerimbery/PigeonPost/wiki/Remote-Access) | Tailscale setup (Windows 11 + iOS), creating a tailnet, enabling HTTPS |
| [Build from Source](https://github.com/holgerimbery/PigeonPost/wiki/Build-from-Source) | Prerequisites, build & run, Velopack publish, project layout |
| [How It Works](https://github.com/holgerimbery/PigeonPost/wiki/How-It-Works) | HTTP listener binding, bearer auth, mDNS, network change handling, dark / light mode |
| [PC-to-PC Peers](https://github.com/holgerimbery/PigeonPost/wiki/PC-to-PC-Peers) | Discover, save, and push clipboard / files to other PigeonPost PCs on the same network |
| [Troubleshooting](https://github.com/holgerimbery/PigeonPost/wiki/Troubleshooting) | Common issues, fixes, security notes, and 401 errors |

---

## License

Copyright (c) 2026 Holger Imbery

Licensed under the **MIT License** — see the [LICENSE](LICENSE) file for the full text.

