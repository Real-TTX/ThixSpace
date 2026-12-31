# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What ThixSpace is

Disk usage analysis for **Windows, macOS and Linux** (desktop app with a window; a tray / menu bar icon with "Anwendung ins Tray minimieren"), like WinDirStat and Synology's
storage analyzer: an **interactive map** (squarified treemap) of what fills a drive, a folder or an **SMB share**; files and folders
open, show in Explorer/Finder and delete right there (local: trash; share: for good). **Sources** and **analyses** are kept; every
new analysis is compared with an earlier one (what grew, shrank, came, went). **MatCloud** (the cloud of all Thix apps, sibling
repository `../MatCloud`, app id `space`, the **general sync**, no module of its own) keeps sources and analyses the same on every
device. UI in **German and English** (MatDesign docs/LANGUAGES.md): the system decides, the setting Sprache/Language (Allgemein) overrides it at the next start; code, comments and identifiers English.
The sign-in at MatCloud starts with `https://matcloud.info` (`SyncService.DefaultServerUrl`) while no cloud was used yet; the address used before stays, also after signing out.

Stack: **.NET 10**, C#. Desktop: **Avalonia 11.3** with **MatDesktop** (the desktop toolkit of MatDesign: Fluent in the colours of
the tokens, title bar, menu, tray, setup window), SQLite (Microsoft.Data.Sqlite). The cloud speaks the copied contract of MatCloud
(`src/ThixSpace.Core/MatCloud/`). The app follows MatDesign's rules DESK, TRAY and SETUP. The scaffolding (setup, updates,
autostart, tray, self test, snapshots, CI) comes from ThixClip.

## Build / run / test

- `dotnet build ThixSpace.slnx` – expected: 0 warnings, 0 errors. On Windows the projects target `net10.0-windows10.0.19041.0`,
  elsewhere `net10.0` (`DesktopTargetFramework` in `Directory.Build.props`).
- `dotnet test tests/ThixSpace.Tests` – business layer on real folders inside the test's own data folder (`SpaceTests`: scanner,
  stored trees, comparison, treemap, sources with every check, deleting, keep rule, share addresses), the sync of two computers
  against `FakeCloud` (MatCloud's general sync in memory, `SyncTests`) and the **UI rendered headless** (`UiTests`: map/list
  selection, zoom, analyse + delete, the source form, every page light/dark, snapshot, version, tray; `THIXSPACE_SCREENSHOTS=<folder>`
  keeps screenshots). Tests never touch real sources, the Keychain, the registry or LaunchAgents, and the system never opens,
  shows or trashes a file (`FileSystemActions.ForTests`, `TestData`); a test's main window only hides where closing it would end
  ThixSpace (`TestWindows.HiddenOnExit`).
- **UI tests** (`[AvaloniaFact]`) run on the UI thread, so the app goes on only when the test lets it: through `Settle`, `WaitUntil` and `RunFor` of
  `UiLoop` (`using static ThixSpace.Tests.UiLoop;`), never through `Thread.Sleep` or a pump of their own. `Dispatcher.RunJobs` looks at the timers
  only after a job it ran: in a window at rest no `DispatcherTimer` fired. `TestData` begins and ends every test: it waits until the app of the UI
  test before is gone, and closes the windows a test left (`UiTestApp`; `UiTestAppTests` holds both). Every step that runs tests has
  `timeout-minutes` and `--blame-hang-timeout` (`WorkflowTests`): a test that hangs is named and ends the job.
- **Snapshots:** `dotnet run --project src/ThixSpace -- --snapshot docs/images [--language en]` draws every window headless (light, dark, 1x, natural
  size) from `SampleSpace` (Anna's C: three times, a NAS share, a MacBook of another device) with pinned clock 12.11.2026 14:32,
  version 1.0.0, computer ANNA-PC: `setup-*`, `main-{map,map-changes,sources,source,analyses,settings,cloud,cloud-code,about,folded}`,
  `toast`, `tray-icon-{windows,macos}[-scanning]`. MatLauncher's store shows `main-map`, `main-sources`, `main-analyses` from here.
  A new page: add it to `Snapshot.cs` (and `FileNames`).
- `ThixSpace.exe --self-test <report>` checks the published (trimmed) program: JSON, SQLite, a real scan of a temporary folder,
  comparison, treemap, token store, COM shortcut, every window. CI runs it after every Windows publish.
- **The MatCloud contract** (`src/ThixSpace.Core/MatCloud/`) is a COPY: never edit it here. Change it in MatCloud and copy it again
  with `node ../MatCloud/tools/contract-copy.js src/ThixSpace.Core`; `UiTests.The_copy_of_the_MatCloud_contract_is_unchanged` holds it.
- **MatDesktop** (`src/ThixSpace/MatDesktop/`) is a COPY from MatDesign (0.6.8): never edit it here; `UiTests.The_copy_of_MatDesktop_is_unchanged`.
- **Texts: German and English.** Every text a person reads is a pair, German first: `T("Speichern", "Save")` / `F("{0} Quellen", "{0} sources", n)` in `src/ThixSpace` (global static using of `MatDesktop.MatLanguage`; `MatLanguage.T` in a generic class with a type parameter `T`), the same in `src/ThixSpace.Core` (`CoreLanguage`), `{mat:T Speichern, Save}` in AXAML. `App.ApplyLanguage` (in `App.Initialize`, from `AppSettings.Language`; `App.LanguageForTests` first) sets the cultures of the process; `Program.Main` starts with `MatRestart.WaitForPrevious`. Sizes, counts, dates and times follow the culture (`Ui.FormatSize/FormatCount/FormatTime/FormatDateTime`). Data stays as it is: the names of analysed files and folders, the summary node's name in a stored/synced tree (`3 kleinere Elemente`, shown through `ScanNode.DisplayName`), the default source names made once at the first start, the sample data (`SampleSpace`), problem reports and log lines. Never change the German text of a pair without the tests (they read German: `GermanTexts` pins German words and de-DE formats; `THIXSPACE_TEST_SYSTEM_CULTURE=en-US` plays an English CI runner – run the tests once with it before a push); `LanguageTests` opens the map (every tab and colouring), the sources, the source forms, the analyses, every settings tab and About in English and fails for a German word (the sample's names are data). Snapshots: `--language en` draws them in English (German without it); the self test runs in German.
- **The menu of the program on macOS** (MatDesktop's `MatAppMenu`: `UseMatAppMenu()` in `Program.BuildAvaloniaApp`, `MatAppMenu.Install` in
  `App.Initialize`): "Über ThixSpace" opens the About page, "Einstellungen …" (⌘,) the settings, both in the main window; "ThixSpace beenden"
  (⌘Q) ends as "Beenden" of the menu bar does (`ShutdownRequested` → `ExitApplication`). No `.With(new MacOSPlatformOptions …)` after `UseMatAppMenu()`.
- Icons: `cd tools && npm install && node render-icons.js` renders `branding/*.svg` into `branding/png` and `src/ThixSpace/Assets`.
- `THIXSPACE_DATA_DIR=<folder>` runs an own instance with its own data. Windows screenshots of the real window need a real screen
  (a disconnected RDP session has 640x480; the map keeps a minimum height of 280 px).
- `scripts/package-macos.sh` builds `ThixSpace.app` (Dock icon, folder usage descriptions, ad-hoc signature), the update zip and the dmg.
- **Linux** (x86-64): `scripts/package-linux.sh` builds `ThixSpace-linux-x64.tar.gz` with its `install.sh` (no root,
  `~/.local/opt/ThixSpace`; the app's own values in `scripts/linux-app.conf`), `scripts/smoke-linux.sh` installs and starts it on an
  empty desktop in the CI job `linux`. A share of the network is one the file manager has mounted (`LinuxShares`). The three scripts and
  `LinuxApp.cs`, `LinuxShares.cs` are COPIES from MatLauncher (`tools/linux`; package, places and limits: its docs/LINUX.md): never edit
  them here, change them there and run `node tools/linux/copy.mjs ../ThixSpace`.

## Map

```
src/ThixSpace.Core     (no UI) models, business layer (static classes), infrastructure, native code
  MatCloud/            COPY of MatCloud's contract 1.6.0 (CloudApps.Space, the general sync SyncContract, MatCloudClient, sign-in DTOs, CloudHandoff)
  Models/              ScanSource (Local | Smb, DeviceName of a local source, HasPassword), Analysis (numbers of one scan), ScanNode (the tree:
                       Folder | File | Rest = sum of small things; Size, FileCount, FolderCount, children largest first, FullPath, RelativeKey),
                       FileCategories (kinds by extension + the DATA palette of the map, light/dark, and the diverging change colours),
                       AppSettings (+ CloudSettings; MinimizeToTray = "Anwendung ins Tray minimieren", off by default; the main window WindowX /
                       WindowY / WindowWidth / WindowHeight / WindowMode – MatDesktop's MatWindowPlacement, only SettingsService.Remember writes it),
                       InstallerConfig (SETUP-08: InstallerSwitch, InstallChoices, SetupRequest), BusinessException
  Business/            SourceService (CRUD + every check: name, path exists here, share address, duplicates, policy DisableShares; a local
                       source scans only on its computer; share passwords protected via TokenStore, never synced; OfferDrivesOnce at first start),
                       ScanService (one scan at a time: connect share -> DiskScanner -> AnalysisService.Add; progress, cancel; volume size/free),
                       AnalysisService (list, LoadTree: whole tree in memory for the newest scan of this computer, stored trees pruned to
                       300 000 nodes, cloud trees to 20 000; Previous, Compare, Delete, keep rule), TreeComparison (change per node by
                       path key; Unknown where the earlier tree kept only a sum; TopChanges incl. removed), TreeTools (Prune, Search,
                       LargestFiles, Totals), TreemapLayout (squarified, folders keep a margin, MinimumTileSize 3 px, MaximumTiles, HitTest),
                       FileActionService (Open, Reveal, Delete: real thing, inside the root, not the root, policy DisableDelete; trash locally,
                       for good on a share; takes the node out of the tree), AutoScanService (hourly: sources due by AutoScan), SyncService
                       (sign-in in the browser / password / MatLauncher handoff; loop push -> pull -> long poll), SpaceSyncItems (collections
                       "sources" and "analyses" as JSON; analysis tree Brotli+Base64 pruned until it fits SyncContract.MaxDataLength),
                       SampleSpace (sample data, temp folders only), SettingsService, AccessPolicy, AutostartService, InstallService,
                       InstallerOptions (installer.json – embedded, and as "installer" in the update manifest –: desktop shortcut, autostart (off),
                       automatic updates, minimizeToTray (off); --quiet / --update / --configure with --desktop-shortcut / --autostart /
                       --automatic-updates / --minimize-to-tray =yes|no, a wrong value = exit code 2), UpdateService (the restart after an update says "--tray"; asked for in the window or with the
                       window open, a marker "show-window-after-update" in the update folder brings the window back once), MacAppBundle
  Infrastructure/      DiskScanner (FileSystemEnumerable, parallel first levels, no links/junctions, online-only files count 0, skipped folders),
                       TreeCodec (binary + Brotli), SpaceStore (SQLite space.db: Source, Analysis, AnalysisTree; tombstones for the cloud),
                       SettingsStore, TokenStore (DPAPI / Keychain), CloudClient, AppPaths, AppInfo, AppClock, Log, ProblemReports
  Platform/            NetworkShares (parse \\server\share / smb://; Windows WNetAddConnection2; macOS mount_smbfs or Finder), FileSystemActions
                       (open, reveal, SHFileOperation recycle bin / NSFileManager trash), WindowActivation, Windows/ShellLink, Mac/ObjC, Mac/MacTrash
src/ThixSpace          (Avalonia app)
  App / Program        start-up, setup mode, single instance, tray, sync, automatic analyses, notifications (TRAY-04); MainWindow.ExitRequested
                       ends it like the tray's "Beenden"; a start in the background (--autostart, --tray) stays hidden only with MinimizeToTray on
  TrayBehavior         "Anwendung ins Tray minimieren" (AppSettings.MinimizeToTray, off by default; Title / Description = the words of the setup and
                       Einstellungen): on, the tray icon is shown and closing the window only hides it; off, no tray icon (ApplyTrayIcon at start and on
                       SettingsService.Changed – the TrayIcon object stays, notifications are MatNotification windows) and closing ends ThixSpace.
                       macOS: ShowInDock = !MinimizeToTray at start, ApplyDock(windowShown) switches the activation policy – in the Dock only while
                       the window is shown when on, always when off
  MainWindow           starts where it was (MatWindow.RestorePlacement: off the screens connected now centred in its default size, maximised
                       or full screen again on the screen where it was – else the primary one – with normal bounds that fit; PlacementChanged →
                       SettingsService.Remember); MatTitleBar (a running analysis in the middle), MatNav: Karte, Quellen, Analysen, Einstellungen; foot: cloud state, version = About;
                       the X, Alt+F4 and the title bar's close go through CloseToTrayOrExit (on: hide, out of the Dock; off: ExitRequested)
  Pages/               MapPage (toolbar: source, analysis, comparison, search, kind, colouring; numbers as tiles; tabs Ordner | Größte Dateien |
                       Veränderungen | Dateitypen; the map with path and legend; actions Öffnen, Im Explorer zeigen, Pfad kopieren, Hineinzoomen …
                       Löschen; progress card while scanning), SourcesPage + SourceForm (list with toolbar and actions; form with tabs Allgemein |
                       Analysen, share fields only for a share; Speichern, Zurück … Löschen), AnalysesPage, SettingsPage (Allgemein | Analyse |
                       Cloud | Updates | Erweitert), AboutPage
  Controls/            TreemapView (draws the tiles once into a bitmap, overlay for hover/selection, events NodeSelected / NodeActivated /
                       MenuRequested / HoverChanged), NodeList (virtualised list of nodes in columns, tree mode), DataColors (brushes of the
                       data palette), ActionBar, IconLabel, InfoBar, FormErrors
  Tray/ Setup/ Dialogs/  TrayIcon (analyse a source, cancel, sync), ThixSpaceSetup, ConfirmDialog, ProblemReportDialog
tests/ThixSpace.Tests  SpaceTests, SyncTests, UiTests, PlatformTests, LanguageTests (+ GermanTexts); FakeCloud = MatCloud's general sync in memory
```

## Conventions

- **Microsoft C# coding conventions**, file-scoped namespaces, `_camelCase` fields, human-readable names, early returns.
- **Business layer = static classes.** UI never touches SpaceStore, files, registry or HTTP; validation **and permission checks**
  (AccessPolicy, "is this inside the analysed root", "can this computer scan that source") live in the business layer. Errors are
  `BusinessException(message, field)`; forms show them at the `MatFormField` whose `FormErrors.Field` is that field.
- **Relational rules** (SQLite): PascalCase tables/columns, key `Id` (64 bit), `CreateDate`, `CreateUserId`, `UpdateDate`, `UpdateUserId`,
  `UpdateState` (0 deleted, 1 created, 2 updated); `SyncId` is the GUID in the cloud; tombstones until the cloud has them.
- **Sync rules:** general sync of MatCloud, app `space`; last writer wins by UpdatedAt; an analysis never changes; deleting a source
  deletes its analyses everywhere; passwords never leave the computer; never log paths of files, passwords or tokens.
- **UI rules:** toolbar above lists (search, filter, sort), actions below, left-aligned, positive to negative, delete with a gap; tabs
  for areas of one item; hide what does not apply (share fields); cards keep their distance; About from the version bottom left.
  **Chrome colours only from MatDesktop's theme** (`Mat.*` resources, `Themed(...)`); the one value ThixSpace gives is its accent
  `#DB2777` (the colour of its icon, Matthix.Apps docs/ICONS.md). The **data colours of the map** are the validated categorical palette in `FileCategories` (Core) – eight hues in a
  fixed order + neutral "Sonstige", a diverging blue ↔ grey ↔ red for changes; identity never by colour alone (legend, tooltip,
  list). `UiTests.No_window_writes_a_colour_of_its_own` holds the UI project to it.
- **Platforms:** one code base; differences behind `OperatingSystem.IsWindows()/IsMacOS()`. macOS cannot be checked from Windows:
  CI builds and tests it, the owner tries it on a Mac (SMB mounting, trash, folder permissions).
- Edit text files with the editor tools (UTF-8): Windows PowerShell 5.1 `Get-Content`/`Set-Content` double-encode umlauts.

## Versioning, branches, CI

- `Directory.Build.props` holds major/minor. CI sets `Channel`, `BuildNumber` (GitHub run number), `BuildDate`: release
  `0.1.42-20261123` (main), nightly `nightly-43-20261123` (dev), local `local-20261123` (everything else).
- Branches: `main` = release, `dev` = nightly. **Commits are authored by Matthias Schmoldt only – no co-author trailers, no other
  names, no "generated with" lines.**
- `.github/workflows/desktop.yml`: Windows (test, publish win-x64 single file = `ThixSpaceSetup.exe`, self test), macOS (test, publish
  osx-arm64 + osx-x64, `package-macos.sh` → dmg/zip), Linux (test, publish linux-x64, `package-linux.sh` → tar.gz, `smoke-linux.sh`), publish (manifest `thixspace-update.json` with `installer`, rolling releases
  `release-channel` / `nightly-channel`, versioned release `v<version>` on main).
- MatCloud knows the app id `space` since contract 1.6.0; MatLauncher lists ThixSpace in its catalog (`thixspace`, CloudApp Space).
