Project-X   |   1.0.3   |   Windows x64

Wave 3 update (December 13, 2026)
  Local files: open .htm, .html, .pdf and .webp files stored on this PC from
  Windows (Open with / default app), by dropping them on the tab strip,
  toolbar or new tab page, or by typing or pasting the path or file:/// address
  into the address bar. Network (UNC) paths, file://server addresses and other
  file types are refused. Web pages can never open local files. Local tabs get
  no ad scripts, vault autofill, paywall prompt, MCP access or history entries.
  Default browser registration lists Project-X for these four file types.
  Toolbar: the hooded man (new private tab) moved from beside New Tab to the
  toolbar. The Tor onion is now an on/off switch: click it to open a Tor window
  (localhost 9050) and click again to close it; it lights up while Tor is on.
  Settings > Privacy & security (and the Proxy and Tor section) has a Tor
  switch; off closes any Tor window and keeps the onion from opening one.
  Settings > Tabs & toolbar has a Show switch for every toolbar button: Media
  Downloads, Transcript, Picture-in-picture, Bookmarks, Extensions, Vault, VPN,
  Switch VPN, Ollama, OneTab, AI Sidebar, Archive.is, Private tab and Tor.
  The address bar now shrinks as buttons are added, so every enabled button
  stays visible.

Wave 1 update (December 13, 2026)
  Sidebar: every app icon in the rail and in Settings > Sidebar is a uniform
  square, including custom site logos. In Browse platforms, Add / Added sits
  on the left, beside the app it pins.
  Picture-in-picture: YouTube and other players with their own controls
  (Video.js, Plyr, Twitch, Vimeo, Netflix, Prime Video, JW Player, Shaka,
  Bitmovin and similar) pop out with the full native player, so play, timeline,
  volume, captions, settings, quality and speed all work in the window. Only a
  small Return button is added (top right); drag the window by its top strip
  or edges. Plain videos without platform controls keep the Project-X bar.
  Default browser: Settings > Set as default browser registers Project-X for
  your Windows account (no admin) and opens Windows Default Apps, where you
  select Set default. Setup.exe registers it too and Uninstall.exe removes it.
  Links clicked while Project-X is open arrive as a new tab in the open window.
  Web links open over HTTPS. Local .htm, .html, .pdf and .webp files are
  also registered (see Wave 3).
  Paywalls: when a page looks paywalled, a prompt offers Open in Archive.is.
  It opens Archive.is in a new tab and searches its saved snapshots for the
  page. Open in Archive.is is also in the page right-click menu and the
  command palette (Ctrl+K). Turn the prompt off in Settings.
  Vault: imported logins now match www and non-www, and sign-in hosts on the
  same site (for example accounts.example.com for example.com). Sign-in
  forms rendered after load and username-first sign-ins are detected. Fill
  login fills a single match in one click and works with React, Vue and
  Angular forms. Chrome, Edge, Firefox, Bitwarden, LastPass and 1Password CSV
  exports import directly; http:// rows are stored as HTTPS. Windows Hello
  and reauthentication settings still apply, and logins never fill across
  unrelated sites or shared hosting domains.

1.0.3   |   Press F11 to fill the current monitor with the page.
  Press F11 again or Escape to restore the previous window layout.
  Settings > Sidebar manages pinned sidebar apps (reorder, remove), adds a
  custom HTTPS app, browses every platform category and sets the sidebar
  position. The sidebar + button opens the same tab.
  Media and social ad layer: with AdBlock on, known ad, VAST and ad-telemetry
  endpoints of streaming, audio and social platforms are blocked (media CDNs,
  sign-in and DRM license servers are not). Supported streaming and audio
  sites hide ad banners, click Skip Ad only inside ad overlays (never Skip
  Intro, Next Episode or track controls), mute playing media during an ad
  break and restore the previous sound when it ends, and fast-forward short,
  separate, non-DRM ad clips. Live streams are never seeked. Social feeds hide
  clearly labelled sponsored or promoted posts. Ads stitched into a DRM stream
  can still play muted; sites change their pages, so some ads may still show.

1.0.2   |   The private tab button now sits beside the Project-X logo.

1.0.1   |   Decoy monitoring
  Four random invalid credential sets live in decoys.json and rotate every
  24 hours while active. No credential is sent or substituted. incidents.px
  holds integrity metadata and the latest 100 alerts protected by Windows
  DPAPI. The security panel shows the latest ten. This local protection
  cannot prevent deletion, rollback or forgery by a compromised Windows user.
  An alert closes tabs across all Project-X windows, including private windows.
  This can lose unsaved work. It does not revoke remote sessions.
  Windows read alerts require existing successful ReadData auditing on the
  file and permission to subscribe to Security event 4663. The listener
  status alone does not establish coverage. Backup and scanning programs
  can trigger an alert. Project-X does not change system audit settings.
  If recovery fails, close Project-X and preserve both files for review.
  After investigation move both files aside together to start a new history.

1.0   |   Pin to dashboard
  Click the push-pin beside the address bar heart to add the current HTTPS
  page to the dashboard. A filled pin means the address is already saved.
  Right-click a tile to rename it, change the image or remove it.

0.9.5   |   Dashboard and toolbar
  Right-click the address field to edit text or the dashboard for wallpaper
  and appearance settings. Add multiple sidebar apps without reopening the
  picker. Waves and the address outline use both theme colors.

0.9.4   |   Page controls and media
  Right-click a webpage for its source, per-tab dark mode and native editing.
  AdBlock changes the current site, or the global setting from a new tab.
  Private tabs keep their own temporary switch. Media Downloads uses its
  saved format and folder. Reset uses the Windows Videos folder.

0.9.2   |   Sidebar and Tor
  The onion at the far right opens a Tor-routed private window. Start a
  local Tor SOCKS service at 127.0.0.1 port 9050 first. Open Settings from
  the sidebar or press Ctrl+, even with the sidebar hidden.
  All built-in platforms use bundled vector marks in the picker and sidebar.
  Custom shortcuts can use the site's icon. Regular windows
  can request /favicon.ico from a pinned site or its www host without
  cookies. Private windows and Require VPN skip these direct requests.
  When no logo is available, a globe remains until a tab supplies an icon.

0.9.1   |   MCP permissions and transport
  Approval requires a mouse click after a short delay. Requests expire in
  30 seconds. Client names are self-reported. Verify the full destination
  and never approve a URL containing data you do not want to transmit.
  Only public-looking HTTPS hostnames are accepted. Hostname checks cannot
  rule out private DNS answers or redirects. Pinned tabs cannot be closed
  through MCP. Screenshots are refused when the frame tree includes other
  origins. Page text is untrusted even after visibility filtering.
  The launcher supports ping and cancellation during approval. Up to 32
  local connections can be served. After five idle minutes the connection
  expires. A later request reconnects and restores the handshake without
  replaying tool calls. Download folder preferences require local paths.

0.9.0   |   On-demand MCP
  Register the launcher in your MCP client's local configuration. Example
  for the portable build (adjust the path if installed elsewhere)

  {
    "mcpServers": {
      "project-x": {
        "command": "C:\\Tools\\Project-X\\Project-X-MCP.exe",
        "args": []
      }
    }
  }

  The client starts the launcher over stdio. A closed browser opens visibly.
  Keep the launcher beside Project-X.exe. Use the same copy and Windows
  session. Private-only, Hardened and Lockdown sessions do not host MCP.
  No HTTP listener or background service is installed. Closing the client
  disconnects it and leaves the browser open.

  The native pipe host and launcher use Rust. The .NET adapter handles JSON
  and WebView2 UI calls. The built-in MCP subset supports initialization,
  ping, tools/list and tools/call. Each action requires a Windows Yes/No
  prompt. Only approve requests you expect. A local client may be untrusted.
  Close panels and select a regular main-window tab before requesting tools.
  list_tabs returns IDs, titles and origins. select_tab and close_tab take
  an integer id. new_tab accepts an optional HTTPS url. navigate requires
  one. Navigation returns before loading completes.
  screenshot captures the active page viewport, including visible sensitive
  information. read_markdown runs a fixed isolated script only on demand.
  It reads up to 64,000 characters including open shadow roots and accessible
  same-origin frames. Treat all page text as untrusted. No arbitrary script
  tool, browser chrome capture, or vault access is provided.

0.8.2
  Ordinary private windows can read saved bookmarks and tiles. Routed windows
  omit both. Clearing data reports failed profiles and continues with others.
  If folder sync pauses, review the incoming profile again or stop sync.
  Export local edits before accepting a conflicting profile. Closing waits
  up to three seconds for sync. A slow folder may miss the last changes.

0.8.1 privacy and recovery changes
  Clear browsing data covers regular and container profiles. Forget clears
  origin storage and preserves cookies shared with active sibling sites.
  Sync remembers accepted revisions locally for each folder. Use Review
  incoming changes to accept remote edits. Restore is a separate manual
  operation for older backups. New devices have no prior revision history.
  Filtering and tracking cleanup stay local. Sign-in prompts use navigation
  events. Some dynamically loaded or single-page forms may need manual entry.
  TOTP keys share vault protection with passwords. Use a separate authenticator
  if you need independent protection.

New in 0.8.0
  Work, Personal and Shopping windows keep separate site storage. Browser
  settings, bookmarks, history and the vault are shared across containers.
  Sign-in prompts open the vault for filling or ask you to enter credentials
  in a native dialog to save them. Optional six-digit TOTP uses a Base32
  secret. A confirmed breach lookup sends a five-character hash prefix.
  Encrypted folder sync checks every 30 seconds while active. Choose a local
  or OneDrive folder and keep the backup passphrase. Sync covers bookmarks,
  tiles, themes and selected settings. Back up the vault separately. After a
  conflict, export locally to another file before choosing which copy to use.
  Save named workspaces or enable Restore session for periodic recovery.
  Private tabs are excluded. Ctrl+K searches tabs, bookmarks, history and
  commands. Use the group controls to color and collapse grouped tabs.
  Ctrl+Shift+R opens the article reader. Read aloud uses Windows speech.

Open Setup.exe to install in your Windows account.
Uncheck Create a desktop shortcut to skip the icon. The installation goes to
%LOCALAPPDATA%\Programs\Project-X. Run Uninstall.exe from that directory
to remove the installed files and matching shortcut. Your profile is kept.
Setup creates a .project-x-install receipt in the installed folder. Keep it
there. The uninstaller refuses to remove a distribution containing Setup.exe
or a copy without a receipt matching its location.
For portable use, start Project-X.exe directly from the application folder. Keep the DLLs,
Transcript.exe and assistant subfolder together. Requires the .NET 8 Desktop
Runtime x64, .NET Framework 4.8 and Microsoft Edge WebView2 Evergreen Runtime.

The Rust core handles domain matching, tracking parameters, idle tab and
permission decisions, checked paste and Windows Hello interop. The Windows
host, Windows speech viewer and model assistant use .NET. The local interface
uses HTML, JavaScript and CSS in a separate WebView2 environment. Browsed
pages have no host objects or host messaging. This is an unsigned prototype.
Use synthetic logins, test files and disposable accounts during evaluation.

Custom themes
  Open Mods from the sidebar or Settings. Choose Create theme to start from
  your current interface, or Customize on a built-in theme. Name your design
  and expand each section to adjust colors, layout, dashboard, toolbar and
  lighting. Save theme adds it to My themes. Save and apply also activates it.
  Editing under a different name makes a copy. Use Cancel to discard a preview.
  Use Import JSON or Export JSON for sharing. Themes exclude files, private
  data and site addresses. Wallpaper settings apply to your own local images.
  If you hide the sidebar, use the toolbar Settings button to reopen Mods.

Dashboard and privacy
  Click the upper-left X to return to the dashboard in the same tab.
  Use + to pin an HTTPS site. Icons come from the site or its tab favicon.
  A letter appears if no image is available. Right-click to rename, replace the image,
  restore the site logo or remove the tile. Drag tiles or sidebar apps to sort.
  Appearance > RGB ColorFlow synchronizes the outer frame and address bar.
  The logo and controls keep the selected accent. Launch fills the work area.
  In Settings, expand Manage custom search engines to add an HTTPS search
  URL with %s for the query. Choose Add, then Apply to save the selection.
  Maximized corners are square. Restored corners default to 8 px on Windows 11
  and 0 on older systems. Manual control is available under Appearance.
  Cleaner selects the browser disk cache by default for the chosen time range.
  YouTube filtering removes common ad metadata, hides sponsored cards and
  skips detected ad clips. Ads delivered with content can still appear.

  Ctrl+Shift+P or the hood opens a private tab. Ctrl+Shift+N opens a private
  window. Each private tab uses a separate temporary InPrivate environment.
  Project-X excludes private URLs from history, reopen and session restore.
  Downloads, saving, extensions and persistent permissions are disabled.
  Cookie headers are stripped on intercepted requests. Script storage is
  restricted and response cookies are cleared. Sites may lose login or break.
  Temporary cookies, WebView2 files and OS traces can exist. Folder cleanup
  runs on close and retries at startup. This does not guarantee anonymity,
  secure erasure or zero writes. Sites and network operators can see traffic.

Sidebar and downloads
  Right-click the left strip to add an HTTPS app or right-click an app to
  remove it. Spotify, YouTube Music and SoundCloud are initial shortcuts.
  Settings > Sidebar (or the + button) includes Media, Social Media, AI, Crypto & Trading and
  Gaming. Search by name or domain across all categories, or add your own
  HTTPS address. Trading shortcuts open websites in a browser tab.
  The music note opens controls for an existing tab. Choose a tab, then use
  previous, -5 seconds, play/pause, +5 seconds or next. Start playback on the
  site first. Track controls require compatible site buttons.
  The bottom tools open History, Downloads, Settings, RAM Limiter, Cleaner,
  Shaders (new tab color filters) and Mods (theme packs).
  The optional RAM target estimates working set including WebView2. Once
  above target it tries one eligible background tab every 15 seconds.
  The regular idle timeout stays separate. Selecting a tab wakes it.
  AdBlock toggles a host exemption and reloads the page. The Settings switch
  is global. Clicking AdBlock while globally disabled enables global filtering.
  Downloads includes the regular download folder. Clear keeps files and
  active jobs. Media Downloads includes the media folder, maximum video
  height and default format. Changes save automatically. Reset returns
  that folder to the system default. Download as overrides a single job.
  Audio choices include MP3, WAV, M4A, AAC (in M4A), FLAC, Opus, OGG Vorbis
  and best available audio. Conversion requires the three tools listed below.

Getting started
  Ctrl+L focuses the address bar. Ctrl+T opens a tab. Right-click a tab for
  pin, mute, groups, detach or private browsing. Ctrl+D saves a favorite.
  Ctrl+Shift+Delete opens clearing controls. Alt+P moves a playing video
  into a frameless player with your theme colors. Hover over the video to
  show playback controls. Drag the video to move it or drag any edge or
  corner to resize. The bottom timeline uses the YouTube player when
  available or the browser's video controls. Previous and next depend on
  the site. Return or Alt+P sends the player back to its tab. F11 switches
  browser fullscreen. F11 again returns.
  Use the sliders icon for settings, wallpapers, animation and shortcuts.
  HTTP links try HTTPS first. On eligible connection failures, an explicit
  warning allows HTTP in that tab until it leaves that origin. Lockdown never
  offers HTTP. The vault remains HTTPS-only.
  The address-bar shield opens site controls and a bounded per-tab log of
  blocked hosts without paths or query strings. Subscribe to HTTPS hosts
  lists, EasyList or EasyPrivacy. Only domain rules are applied. Refresh
  runs daily while online, retaining last good rules on errors.
  Proxy windows isolate web traffic with an HTTP or SOCKS5 endpoint.
  Tor requires a separate service on localhost port 9050. This is not
  Tor Browser. Use an independent route check before relying on a proxy.
  The default search is DuckDuckGo.
  Unlock Password vault and choose Import passwords. Select an Apple CSV
  with URL, Username and Password columns, or a UTF-8 TXT or TSV file.
  For plain text, enter one login per line, separated by tabs or |.
  Example: https://example.org|alex@example.org|sample-password
  For Title|URL|Username|Password files, keep the header on the first line.
  The importer skips Title and reads the other three columns by name.
  Use quoted CSV for fields containing delimiters. Check the counts before
  confirming. The first login for each HTTPS origin and username is kept.
  Notes and verification codes are excluded. After verifying the imported
  logins, remove the readable export from your devices.

  The shield opens protection status, permissions and the decoy test.
  Lock uses the vault password. If a decoy event occurs before a vault exists,
  restart after reviewing the decoy. Deleting the local vault is irreversible
  without a previously exported backup. Vault backup requires its password.
  Data location is %LOCALAPPDATA%\Project-X. The protected profile and vault
  are tied to the Windows user. External JSON bookmark exports are plain text.
  File monitoring alone cannot detect silent reads. See the audit requirements above.
  If a decoy was changed, close Project-X and inspect decoys.json before moving
  it aside to regenerate the synthetic file. Normal Ctrl+V is the OS clipboard.
  For a comparison use Watch clipboard, then Checked paste on the same site.

Connections
  See assistant\USAGE.txt for local models and API providers. Use the Ollama
  button after starting the local service. The picker refreshes every 10 s
  while idle. The assistant can browse a separate hidden view and save new
  text files. Live provider requests and speech were not verified.
  VPN support uses preconfigured Windows connections with saved credentials.
  Switching affects the device. An adapter name is not proof of routing.
  Project-X does not supply a free VPN account or a system kill switch.
  The domain filter starts with a small bundled list. Add one blocked domain
  per line in Settings. Full tracking prevention and anonymity are not assured.

Media
  Direct HTTPS MP4, MOV, M4V and WebM URLs can save in their original format.
  For supported platform links place trusted yt-dlp.exe, ffmpeg.exe and
  ffprobe.exe in tools\ beside Project-X.exe. The Windows build includes them. The external
  downloader runs with your user privileges and is disabled in Lockdown or
  when a VPN is required. Confirm rights to save the media. No DRM bypass.
  Transcript uses HTML captions first. Enter seeks to the first keyword match.
  Windows dictation requires an available local language engine. Optional
  whisper.cpp files go in whisper\ as whisper-cli.exe, its DLLs and
  ggml-base.en.bin. Cross-origin frames and protected players can block access.

Building from source
  From the source folder run .\Build.ps1 in PowerShell with Rust
  stable MSVC x64, Visual Studio C++ build tools, Windows SDK and .NET 8 SDK.
  The script restores WebView2 via NuGet unless -WebSDK points to a local
  directory with Microsoft.Web.WebView2.Core.dll, Microsoft.Web.WebView2.WinForms.dll
  and runtimes\win-x64\native\WebView2Loader.dll. The script runs release builds
  and diagnostics. The Rust core needs no third-party crates. Native libsodium
  x64 is included. Build output is bin\Release\net8.0-windows.
  For diagnostics run dotnet .\Project-X.dll --test in a writable directory.
  The test uses synthetic data in a unique folder and exercises a local page.
  Keep the current application under Project-X and matching source under
  Project-X Source. Verify updates before retiring old builds and test folders.
