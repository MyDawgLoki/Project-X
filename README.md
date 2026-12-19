<h1 align="center">Project-X</h1>

<p align="center">
  A privacy-focused Windows web browser built on Microsoft Edge WebView2, with a customizable dashboard and sidebar,
  an encrypted password vault, ad and tracker blocking, private and Tor-routed windows, and local or cloud AI assistants.
</p>

<p align="center">
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%20x64-7c5cff">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-8-512bd4">
  <img alt="Rust" src="https://img.shields.io/badge/core-Rust-orange">
  <img alt="Version" src="https://img.shields.io/badge/version-1.0.3-blue">
</p>

---

## What it is

Project-X is a desktop browser for Windows x64. Pages are rendered by Microsoft Edge WebView2, while the browser's own interface (dashboard, toolbar, sidebar, settings) is HTML, CSS and JavaScript shown in a separate WebView2 environment. Browsed pages get no host objects or host messaging.

It puts the things a privacy-minded user usually installs extensions for into the browser itself: a password vault with optional two-factor codes, ad and tracker filtering, per-site controls, private tabs and windows, proxy and Tor routing, containers, and a local assistant that can use Ollama or a cloud model.

Project-X is an unsigned prototype. Use synthetic logins, test files and disposable accounts while evaluating it.

## How it works

- **Three languages, one app.** The Windows host, the speech transcript viewer and the model assistant are .NET 8. The native core (`project_x_core.dll`) and the MCP launcher (`Project-X-MCP.exe`) are Rust and handle domain matching, tracking parameters, idle tab and permission decisions, checked paste and Windows Hello interop. The Rust core uses no third-party crates. Vault encryption uses the bundled libsodium.
- **The interface is local web content.** The dashboard, sidebar and settings pages are embedded resources (`shell.html` and the `.js` files) shown in their own WebView2 environment, separate from the pages you browse.
- **Your data stays on this PC.** The profile and vault live in `%LOCALAPPDATA%\Project-X` and are tied to the Windows user. Optional folder sync is encrypted and only uses a folder you choose (local or OneDrive).

## Features

### Browsing and tabs
- Tabs with pin, mute, colour groups that collapse, detach, and private browsing from the tab right-click menu.
- Named workspaces, and an optional **Restore session** that saves periodically. Private tabs are excluded.
- Command palette (`Ctrl + K`) that searches tabs, bookmarks, history and commands.
- Fullscreen with `F11` fills the current monitor with the page; `F11` again or `Escape` restores the previous layout.
- Local files: open `.htm`, `.html`, `.pdf` and `.webp` files from Windows (Open with / default app), by dropping them on the tab strip, toolbar or new tab page, or by typing a path or `file:///` address. Network paths and other file types are refused, and web pages can never open local files.
- HTTP links try HTTPS first. On eligible connection failures a warning lets you allow HTTP in that tab until it leaves that origin. Lockdown never offers HTTP.

### Dashboard, sidebar and toolbar
- A new-tab dashboard of pinned HTTPS sites. The push-pin beside the address-bar heart pins the current page; right-click a tile to rename it, change its image or remove it. Drag tiles or sidebar apps to sort them.
- A sidebar of app shortcuts, starting with Spotify, YouTube Music and SoundCloud. **Settings > Sidebar** (or the sidebar **+**) manages pinned apps, adds a custom HTTPS app, browses the Media, Social Media, AI, Crypto & Trading and Gaming categories, and sets the sidebar position.
- Every toolbar button has a **Show** switch in **Settings > Tabs & toolbar**: Media Downloads, Transcript, Picture-in-picture, Bookmarks, Extensions, Vault, VPN, Switch VPN, Ollama, OneTab, AI Sidebar, Archive.is, Private tab and Tor. The address bar shrinks as buttons are added so every enabled button stays visible.
- The bottom sidebar tools open History, Downloads, Settings, RAM Limiter, Cleaner, Shaders (new-tab colour filters) and Mods (themes).
- A music note opens controls (previous, -5 s, play/pause, +5 s, next) for a playing media tab.

### Look and themes
- Custom themes in **Mods**: start from the current interface or customize a built-in theme, adjust colours, layout, dashboard, toolbar and lighting, and import or export themes as JSON. Themes never include files, private data or site addresses.
- Wallpapers, animation, RGB ColorFlow on the outer frame and address bar, and adjustable window corner radius.
- Per-tab dark mode from the page right-click menu.

### Privacy and security
- **AdBlock** with bundled domain rules, your own blocked domains, and HTTPS host lists, EasyList or EasyPrivacy subscriptions (domain rules only, refreshed daily). The address-bar shield shows protection status, permissions and a per-tab log of blocked hosts.
- A media and social ad layer that blocks known ad, VAST and ad-telemetry endpoints, hides ad banners, clicks Skip Ad only inside ad overlays, mutes media during ad breaks and hides labelled sponsored posts. Ads stitched into a DRM stream can still play muted.
- YouTube filtering that removes common ad metadata, hides sponsored cards and skips detected ad clips.
- Cleaner for browsing data over a chosen time range, and **Forget** for one origin's storage.
- **Private tabs** (`Ctrl + Shift + P`) and **private windows** (`Ctrl + Shift + N`), each in a separate temporary InPrivate environment, kept out of history and session restore.
- **Containers:** Work, Personal and Shopping windows keep separate site storage. Settings, bookmarks, history and the vault are shared.
- **Proxy and Tor:** proxy windows route web traffic through an HTTP or SOCKS5 endpoint. The Tor onion button is an on/off switch for a Tor window through a local Tor SOCKS service on port 9050. This is not Tor Browser.
- VPN buttons work with preconfigured Windows VPN connections that have saved credentials. Project-X does not provide a VPN account or a system kill switch.
- **Decoy monitoring:** decoy credential files are watched for changes, and an alert closes tabs across all Project-X windows. Alerts are stored locally and protected with Windows DPAPI.
- Paywall prompt that offers **Open in Archive.is** when a page looks paywalled (also in the right-click menu and command palette).

### Password vault
- A vault locked with its own password, with Windows Hello and reauthentication settings.
- Fill login fills a single match in one click, including React, Vue and Angular forms, and matches www/non-www and sign-in hosts on the same site. Logins never fill across unrelated sites.
- Optional six-digit TOTP codes from a Base32 secret, stored with the same protection as passwords.
- Import from Apple CSV, Chrome, Edge, Firefox, Bitwarden, LastPass and 1Password CSV exports, or UTF-8 TXT/TSV files. Notes and verification codes are not imported.
- A confirmed breach lookup sends only a five-character hash prefix.

### Media, downloads and reading
- Downloads page with the download folder, and **Media Downloads** with a media folder, maximum video height and default format.
- Direct HTTPS MP4, MOV, M4V and WebM links save in their original format. Platform links use `yt-dlp.exe`, `ffmpeg.exe` and `ffprobe.exe` in `tools\` beside `Project-X.exe`. Audio choices: MP3, WAV, M4A, AAC, FLAC, Opus, OGG Vorbis and best available. No DRM bypass.
- Picture-in-picture (`Alt + P`): a frameless player you can drag and resize. Players with their own controls (YouTube, Video.js, Plyr, Twitch, Vimeo, Netflix, Prime Video and similar) pop out with their full native controls.
- Article reader (`Ctrl + Shift + R`) with read aloud using Windows speech, and a Transcript viewer that uses HTML captions first, with optional local whisper.cpp transcription and Windows dictation.

### RAM and performance
- An optional RAM target that estimates the working set including WebView2 and tries to put one eligible background tab to sleep every 15 seconds once the target is exceeded. The regular idle timeout stays separate.

### Assistants and automation
- **Ollama** button opens the assistant, which can use local Ollama models or OpenAI, xAI / Grok, Anthropic / Claude and Cursor with your own API key. It can browse a separate hidden view and save new text files. See `Assistant/USAGE.txt`.
- **MCP (on demand):** register `Project-X-MCP.exe` in an MCP client's local configuration. The client starts it over stdio; there is no HTTP listener or background service. Tools: `list_tabs`, `select_tab`, `close_tab`, `new_tab`, `navigate`, `screenshot` and `read_markdown`. Every action needs a Windows Yes/No approval click. Private-only, Hardened and Lockdown sessions do not host MCP.

### Sync, install and defaults
- Encrypted folder sync checks every 30 seconds while active and covers bookmarks, tiles, themes and selected settings. Back up the vault separately.
- **Set as default browser** registers Project-X for your Windows account (no admin) and opens Windows Default Apps. Setup registers it too, and the uninstaller removes it.
- `Setup.exe` installs to `%LOCALAPPDATA%\Programs\Project-X` for your Windows account. `Uninstall.exe` removes the installed files and keeps your profile.

## Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl + L` | Focus the address bar |
| `Ctrl + T` | New tab |
| `Ctrl + K` | Command palette |
| `Ctrl + D` | Save a bookmark |
| `Ctrl + ,` | Open Settings |
| `Ctrl + Shift + P` | New private tab |
| `Ctrl + Shift + N` | New private window |
| `Ctrl + Shift + R` | Article reader |
| `Ctrl + Shift + Delete` | Clear browsing data |
| `Alt + P` | Picture-in-picture |
| `F11` | Fullscreen (again or `Escape` to leave) |

## Requirements

- Windows x64.
- To run: the .NET 8 Desktop Runtime x64, .NET Framework 4.8 and the Microsoft Edge WebView2 Evergreen Runtime.
- To build: Rust stable MSVC x64, Visual Studio C++ build tools, the Windows SDK and the .NET 8 SDK.

## Build from source

```powershell
git clone https://github.com/MyDawgLoki/Project-X.git
cd Project-X
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

`Build.ps1` runs the Rust tests and release build, compiles `Transcript.exe`, builds the browser and the assistant, and runs the assistant and transcript tests. It restores WebView2 through NuGet unless you pass `-WebSDK` pointing at a folder with the WebView2 DLLs. The output is `bin\Release\net8.0-windows`.

For diagnostics, run `dotnet .\Project-X.dll --test` from the output folder in a writable directory. The test uses synthetic data in a unique folder and a local page.

## How to use

1. **Portable:** start `Project-X.exe` from the application folder. Keep the DLLs, `Transcript.exe` and the `assistant` folder together.
2. **Installed:** run `Setup.exe`, optionally unchecking the desktop shortcut.
3. Press `Ctrl + L` to type an address or search (DuckDuckGo by default). Add custom search engines in Settings with an HTTPS URL containing `%s`.
4. Open **Settings** from the sidebar or with `Ctrl + ,` to set up the vault, AdBlock, privacy, sidebar and themes.

## Project layout

| Path | Contents |
| --- | --- |
| `Project-X.csproj`, `*.cs` | The .NET 8 browser host: tabs, privacy, vault, sidebar, downloads, media, MCP adapter and setup |
| `src/`, `Cargo.toml` | The Rust core library and the `Project-X-MCP` launcher |
| `*.html`, `*.js` | The embedded browser interface and page scripts |
| `Assistant/` | The .NET assistant (Ollama and cloud providers) and `USAGE.txt` |
| `speech/Transcript.cs` | The Windows speech transcript viewer (.NET Framework) |
| `Setup/` | Install, uninstall and default-browser registration |
| `libsodium.dll` | Native libsodium used by the vault |
| `Build.ps1` | Builds everything from source |
| `README.txt` | The detailed release notes for each version |

## Third-party components

- [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) SDK support assemblies and loader
- [libsodium](https://github.com/jedisct1/libsodium) 1.0.18 (ISC License)

See [NOTICE.txt](NOTICE.txt) for the notices.

## Contributing

Project-X is open source, and you are welcome to fork it and create your own branches. Only the maintainer can commit to this repository directly. If you want a change included, open a pull request from your fork; nothing is merged without the maintainer's approval.
