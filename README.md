# Folio — Scan Studio

Folio is a Windows desktop app for turning paper into clean, shareable documents. Scan with a WIA-compatible scanner or import images, straighten and finish each page non-destructively, add pen or highlighter marks, then export a PDF or a tidy bundle of images — or send the PDF straight to your own Nextcloud server or Google Drive.

Folio has its own quiet, editorial look: warm paper and oat surfaces, an espresso sidebar, terracotta accents and a serif wordmark beside the Folio page icon, with a compact, functional layout and no marketing copy. **Day and Night** modes switch live from the sidebar and are remembered across restarts alongside the language; Day uses parchment surfaces and Night uses warm, candlelit tones, while the sidebar and scan preview stage stay dark in both modes. Folio speaks **English, French and Arabic** (with right-to-left layout for Arabic) and switches language instantly from the sidebar. All artwork, sample documents, iconography and copy are original to this project.

---

## Download and install (Windows x64)

Every tagged release (`v1.0.1` and later) publishes downloads on the repository's [Releases](https://github.com/redeyesc2-it/folio/releases) page plus a verified Microsoft Store upload package as a workflow artifact:

| Download | What it is |
| --- | --- |
| `Folio-Setup-<version>.exe` | Inno Setup installer. Per-user (no administrator prompt), installs to `%LocalAppData%\Programs\Folio`, adds a Start Menu entry, an uninstaller and an optional desktop shortcut. The wizard is available in English, French and Arabic. |
| `Folio-<version>-win-x64.zip` | Portable folder. Extract it anywhere and run `Folio.exe`. Nothing is written outside `%LocalAppData%\Folio Studio` except your own exported files. |

Both packages are **self-contained**: the .NET 8 runtime and the Windows App SDK are bundled, so no separate runtime install is needed.

The Microsoft Store package (`.msixupload`) is built from the same source with `scripts\build-store.ps1`; see [Build the Microsoft Store package (MSIX)](#build-the-microsoft-store-package-msix). Unpackaged builds keep their data in `%LocalAppData%\Folio Studio`; MSIX / Store builds keep theirs in the package's isolated `LocalState` folder. A fresh install starts with an empty Library, no saved settings (English, Night) and no cloud configuration. Demo content is never preloaded: **Try a sample folio** only runs when you click it.

Requirements:

- Windows 10 version 1809 or later, or Windows 11, on x64.
- Optional: a scanner with a Windows WIA driver (any brand — see [Scanner compatibility](#scanner-compatibility)).
- Optional: a Nextcloud account on your own server, and/or a Google account with your own Google Cloud OAuth desktop client (see [Cloud archiving](#cloud-archiving)).

Uninstalling removes the program files. Your folios, settings and cloud connections in `%LocalAppData%\Folio Studio` are deliberately left in place so an upgrade or reinstall keeps your library. The public app never reads or writes `%LocalAppData%\Folio`, so it stays isolated from any other application's data.

---

## Features

### Studio

- Discovers every WIA scanner installed on the PC, whatever the brand, and shows flatbed / document feeder capability.
- Scan a page at 150 / 300 / 600 dpi in full colour or grayscale, then jump straight into editing it.
- **Import images** (`.jpg`, `.jpeg`, `.png`, `.bmp`, `.tif`, `.tiff`, `.gif`, `.webp`) as a new folio, either from Studio or from inside the editor (appends to the current folio).
- **Try a sample folio** generates a three-page demo document — an invoice, a colour swatch/specimen sheet and a photographed receipt — rendered and rasterised locally so the whole workflow can be explored without a scanner.
- Recent folios in the sidebar and a compact "Recent" list next to the scanner card.

### Scanner compatibility

Folio scans through **Windows Image Acquisition (WIA)**, the scanning interface built into Windows. Any scanner or multifunction printer that ships a Windows WIA driver works — Epson, Canon, HP, Brother, Lexmark, Samsung, Xerox, Ricoh, Kyocera, Pantum, Dell, Kodak and others, whether connected by USB, Wi-Fi or Ethernet. There is no brand-specific code path and no bundled third-party driver.

Printers, cameras and video capture devices that WIA also exposes are filtered out, so only imaging devices appear in the scanner list. When several scanners are installed, a picker appears in the Studio card and Folio remembers the one chosen.

Scanner drivers vary a lot in which WIA properties they expose and what values they accept, so the scan pipeline is defensive:

- **Settings discovery** — flatbed and feeder options are read from several WIA property names and WIA property IDs, and the scan's width, height and resolution are computed from the values the driver actually reports.
- **Resolution negotiation** — drivers that only accept a fixed list of resolutions (for example 100/200/300/600 or 75–1200 dpi) are supported. Folio requests the chosen resolution first, then falls back to the nearest supported common resolution (75, 100, 150, 200, 240, 300, 400, 600, 1200 dpi; values are clamped to 50–2400 dpi). The value is read back from the driver to lay out the page at its true size.
- **Colour mode fallback** — if the colour or grayscale setting is refused or only a different WIA data type exists, Folio tries the equivalent alternative before reporting an error.
- **Output format cascade** — scanned data is requested as PNG first, then JPEG, then BMP. Whichever format the driver produces is stored unchanged; all three are valid page originals.
- **Transient conditions are retried** — a scanner that reports `BUSY` or `WARMING_UP` is retried up to three times before giving up.
- **Feeder and flatbed** — flatbed, document feeder or both are offered according to what the driver reports; a page that fails because the feeder is empty, jammed or multi-feeding produces a specific message.
- **Human-readable errors** — Windows and WIA error codes (paper jam, paper empty, multi-feed, offline, busy, warming up, user intervention, cover open, lamp off, device locked by another app, driver error, communication loss, invalid settings and more) are translated into a clear message in English, French or Arabic instead of raw HRESULTs. Changing the app language re-renders a visible error too.

If no scanner is listed, check that the scanner is switched on, connected, and has its Windows WIA driver installed (Windows usually does this automatically, or the manufacturer's setup does; for some network scanners a vendor utility is needed to enable WIA). Then press refresh in the Studio card.

### Editor

All edits are non-destructive: the imported or scanned original is never modified. Rotation, crop, finish and markup are stored as parameters and replayed by the SkiaSharp renderer whenever a preview, thumbnail or export is produced.

- **Rename** the folio by clicking the title field in the header.
- **Pages strip**: click to select a page, drag pages to reorder, or use the page actions in the inspector. Each thumbnail shows its effective finish and whether markup is present (`Original`, `Clean · marked`, etc.).
- **Finish** filters: `Original` (as scanned), `Clean` (studio paper tone, slightly brighter and richer), `Gray` (soft mono) and `Ink` (crisp high-contrast black & white).
- **Frame**: Rotate left / Rotate right, **Crop** with a movable crop rectangle and four corner handles plus a dedicated Crop bar (`Cancel` / `Apply crop`), and **Reset edits** to return a page to its untouched original.
- **Markup**: None / Pen / Highlighter, each with four colours, three weights (Fine / Medium / Bold), **Undo mark** and **Clear ink** (with confirmation). Strokes are stored in normalised page coordinates, so they stay accurate through rotation, cropping and export.
- **Page actions**: Move earlier, Move later, Delete page. Deleting the only page in a folio removes the folio after confirmation.
- **Autosave**: changes are saved ~650 ms after the last edit, and immediately on structural actions. The header status shows the save state.
- **Upload**: the editor header has an **Upload** button that exports the folio as an A4-fit PDF (high fidelity, markup included) and sends it to a configured cloud provider. With both providers configured, a chooser lets you pick Nextcloud, Google Drive or both, and choose the destination folder.
- New markup is disarmed whenever a folio is opened, so a stray click can never mark a scan.

### Library

- Grid of every folio with cover thumbnail, page count, title and last-edited time.
- Instant search across titles.
- Open a folio, delete a folio (confirmation required), and clear empty states when there are no folios or no search matches.

### Export

Open the export sheet from the editor header. Choose a format, fidelity, page size (PDF only) and whether markup is included.

| Format | Pages | Output |
| --- | --- | --- |
| PDF | any | `{title}.pdf` — one file, all pages in order |
| PNG | 1 | `{title}.png` |
| PNG | 2+ | `{title}-{N}-pages-png.zip` with `{title}-01.png`, `{title}-02.png`, … |
| JPG | 1 | `{title}.jpg` |
| JPG | 2+ | `{title}-{N}-pages-jpg.zip` with `{title}-01.jpg`, `{title}-02.jpg`, … |

- **PDF page size**: `A4 with margins` (fit with a small even margin), `A4 edge to edge` (full bleed, slight centre crop if the scan is a different shape) or `Match scan` (each PDF page matches the physical size of its scan at its source dpi).
- **Fidelity**: High / Balanced / Compact. For PDF and JPG this maps to JPEG quality 94 / 86 / 74; for PDF it also adjusts the compression quality. PNG remains lossless.
- **Include ink & highlighter** can be switched off to export the clean scan without pen or marker strokes.
- Image exports render at full output resolution; thumbnails/previews are only for on-screen display.

### Languages

- **English, Français, العربية** — switch with the EN / FR / AR toggle in the sidebar footer; the choice is remembered and Arabic switches the whole workspace to right-to-left.
- Everything functional is translated: navigation, scanner controls, inspector labels, page badges, tooltips, dialogs, toasts, export options, cloud messages including scanner errors, dates and page counts.

### Cloud archiving

Folio can archive exported PDFs on **Nextcloud** and/or **Google Drive**, and it can send each finished scan automatically. Open **Cloud storage** from the sidebar footer (or the Nextcloud / Google Drive buttons) to configure both providers in a tabbed card. Each tab has **Test**, **Save** and a live list of folders. The saved folder list remembers folders you have sent to before; the available list shows the folders on the server and lets you pick one with a click.

**Nextcloud**

- **Server URL** — the base address of your Nextcloud, e.g. `https://cloud.example.com` (a pasted `/login` page, `/index.php` or `/remote.php/dav/...` address is trimmed automatically).
- **Username** and an **app password** (create one in Nextcloud under *Settings → Security → App passwords*; your normal password is not stored or used).
- **Target folder** — a folder inside your Nextcloud files (default `Folio`; nested paths like `Archive/Scans` work and are created on first upload).
- **Folders on Nextcloud** — Folio lists your real folders (up to 250, five levels deep) using a single WebDAV `PROPFIND` with `Depth: infinity`, falling back to breadth-first `Depth: 1` queries on servers that refuse infinite depth. Saved folders are offered first.
- **Upload after each scan** — when on, every finished scan is exported and uploaded automatically.

**Google Drive**

- Bring your own **OAuth client ID** (and client secret if your client has one) from a Google Cloud project with the **Google Drive API** enabled and an **OAuth client of type "Desktop app"**. Google requires each user to supply their own client for a locally distributed app like Folio.
- Press **Sign in with Google**: Folio opens the system browser, waits on a loopback listener (`http://127.0.0.1:<port>/`), and receives the authorization code using PKCE (`S256`). Requested access is `drive`, `openid` and `email`.
- **Folders on Google Drive** lists folders in My Drive (up to 2,000), and the target folder is created on first upload if it is missing.
- **Upload after each scan** is available for Drive too.

**Upload behaviour**

- Uploads go over each provider's API with the exported folio as `{title}.pdf`, replacing an earlier file of the same name. Nextcloud uses WebDAV (`/remote.php/dav/files/{user-id}/`) with HTTP Basic auth and the app password; when you sign in with an email address, Folio first asks `/ocs/v2.php/cloud/user` for the account's user ID so the WebDAV path is right.
- A failed scan upload, a wrong password or a network problem is reported in plain language (wrong URL, rejected credentials, missing endpoint, network or certificate problems) and the local folio is kept.
- Passwords, the Google client secret and the Google refresh token are encrypted with Windows DPAPI for the current Windows user before being written to disk; they are never stored in plain text.
- The app sends nothing anywhere until you configure a provider and press Test, Refresh or Upload. There is no account system, analytics or telemetry.

---

## Build, run and test

Requirements: the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (x64). Run these from the repository root (the folder containing `Folio.sln`).

```powershell
# Build the app (x64 Debug)
dotnet build src\Folio.App\Folio.App.csproj -c Debug -p:Platform=x64

# Launch it
.\src\Folio.App\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\Folio.exe

# Run the core test suite
dotnet test tests\Folio.Core.Tests\Folio.Core.Tests.csproj -c Debug
```

If `dotnet` is not on your `PATH` but you have a local SDK installed, call it explicitly, for example `& "$env:USERPROFILE\.dotnet\dotnet.exe" build ...`.

NuGet packages are restored on the first build: `Microsoft.WindowsAppSDK 1.8.260921001`, `Microsoft.Windows.SDK.BuildTools 10.0.26100.9457`, `SkiaSharp 3.119.4` (rendering, filters, markup, sample generation and PDF creation), and xUnit for tests.

The default build is an unpackaged WinUI 3 desktop app (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`, `net8.0-windows10.0.19041.0`, x64), so a build folder or publish folder runs directly. The same project also builds the packaged Microsoft Store edition when `EnableMsixTooling=true` and `WindowsPackageType=MSIX` are passed.

### Publish a self-contained build

```powershell
dotnet publish src\Folio.App\Folio.App.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o artifacts\publish\win-x64
```

This produces a self-contained folder (`artifacts\publish\win-x64\Folio.exe`, about 220 MB, 500+ files) that runs on a machine with no .NET or Windows App SDK runtime installed. The project's `CopyWinUIXamlResourcesToPublish` MSBuild target copies the compiled XAML pages and `Folio.pri` next to the published exe and removes symbol files, which `dotnet publish` does not do by itself for unpackaged WinUI apps.

### Build the Windows installer

Install [Inno Setup 6](https://jrsoftware.org/isdl.php), publish as above, then compile `installer\Folio.iss`:

```powershell
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\Folio.iss
# optional: override the version shown in the file name and Apps & features
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DMyAppVersion=1.0.1 installer\Folio.iss
```

The installer is written to `artifacts\installer\Folio-Setup-<version>.exe` (about 61 MB, LZMA2-compressed). It installs per user, needs no admin rights, supports English / French / Arabic UI languages, creates Start Menu shortcuts and an optional desktop shortcut, and registers an uninstaller. The installer and app icon come from `src\Folio.App\Assets\folio.ico`.

To produce the portable ZIP locally:

```powershell
$stage = "artifacts\release\Folio-1.0.1-win-x64"
New-Item -ItemType Directory -Force (Split-Path $stage) | Out-Null
Copy-Item -Recurse artifacts\publish\win-x64 $stage
Compress-Archive -Path $stage -DestinationPath "$stage.zip" -CompressionLevel Optimal
```

### Build the Microsoft Store package (MSIX)

`src\Folio.App\Package.appxmanifest` describes the full-trust x64 WinUI 3 package; the Store tile, logo and splash images are in `src\Folio.App\Assets\Store`. The identity checked into the manifest is a local placeholder. Build the upload package with:

```powershell
# Local verification package (placeholder identity; cannot be submitted)
.\scripts\build-store.ps1

# Store-ready package for Partner Center (pass the exact identity from Partner Center)
.\scripts\build-store.ps1 `
  -IdentityName "12345Publisher.FolioScanStudio" `
  -Publisher "CN=01234567-89ab-cdef-0123-456789abcdef" `
  -PublisherDisplayName "Your Publisher Name"
```

The script performs a Release rebuild with `EnableMsixTooling=true`, `WindowsPackageType=MSIX`, `UapAppxPackageBuildMode=StoreUpload`, `AppxBundle=Never`, `AppxSymbolPackageEnabled=false` and `AppxPackageSigningEnabled=false`, substitutes the identity and version into a generated copy of the manifest, writes `artifacts\store\Folio-<version>-x64.msixupload`, and checks the manifest, required assets and payload inside the package. Store packages are left unsigned because Microsoft signs them during submission; no certificate or Visual Studio installation is needed (the build uses the .NET SDK and the MSIX build tools restored by NuGet).

The identity values can also be supplied through the `FOLIO_STORE_IDENTITY_NAME`, `FOLIO_STORE_PUBLISHER` and `FOLIO_STORE_PUBLISHER_DISPLAY_NAME` environment variables, which the release workflow reads from repository variables of the same names.

Publishing to the Microsoft Store:

1. Reserve the app name in [Partner Center](https://partner.microsoft.com/dashboard) (Apps and capabilities > New product > MSIX or PWA app) and copy `Package/Identity/Name`, `Package/Identity/Publisher` and `Package/Properties/PublisherDisplayName` from Product identity.
2. Build the package with those exact values (or set the three repository variables and run the Release workflow).
3. In Partner Center open the app's **Packages** page and upload the `.msixupload`; Windows signs it during submission.
4. Complete the Store listing (description, screenshots, age rating, pricing and availability) and submit for certification.

The project cannot reserve a Partner Center name or submit on your behalf; those steps require your Microsoft Partner Center account. The Microsoft Store requires the fourth version part to be 0 and the first part to be non-zero; the script enforces this.

### Automated builds with GitHub Actions

- `.github/workflows/ci.yml` runs on every push to `main` and on pull requests: restores both projects, runs the core test suite in Release, builds the x64 Release app and builds a verification Store package with placeholder identity.
- `.github/workflows/release.yml` runs when a tag such as `v1.0.1` is pushed (or manually via *Run workflow* with an existing tag). It runs the tests, publishes the self-contained app, packages the portable ZIP, installs Inno Setup 6, compiles the installer, builds the Microsoft Store `.msixupload` (using repository variables `FOLIO_STORE_IDENTITY_NAME`, `FOLIO_STORE_PUBLISHER` and `FOLIO_STORE_PUBLISHER_DISPLAY_NAME` when all three are set, otherwise a placeholder identity), creates or updates the GitHub Release with the ZIP and installer (and attaches the `.msixupload` when the Store identity variables are configured) and keeps the outputs as workflow artifacts.

To ship a new version:

```powershell
# bump <Version> in src\Folio.App\Folio.App.csproj, src\Folio.App\Package.appxmanifest and installer\Folio.iss
git commit -am "Release v1.0.1"
git tag v1.0.1
git push origin main --tags
```

---

## Using Folio

1. **Studio** — pick a detected scanner, resolution and colour mode, then press **Scan a page**. Or choose **Import images**, or **Try a sample folio** to explore without hardware.
2. The **Editor** opens on the scanned/imported page.
   - Finish a page with `Original` / `Clean` / `Gray` / `Ink`.
   - Straighten with `Rotate left` / `Rotate right`; crop with `Crop`, drag the rectangle or its corner handles, then `Apply crop`.
   - To mark a page, choose `Pen` or `Highlighter`, a colour and weight, then drag directly on the page. `Undo mark` removes the last stroke; `Clear ink` removes them all after confirmation.
   - Reorder pages by dragging them in the strip or with `Move earlier` / `Move later`; remove one with `Delete page`.
   - Click the title to rename the folio.
3. **Export** — choose PDF, PNG or JPG, pick options, press the export button and choose where to save.
4. **Cloud storage** — configure Nextcloud and/or Google Drive from the sidebar. Press **Upload** in the editor header to choose where to send the PDF, or leave **Upload after each scan** on to archive automatically.
5. **Library** — browse, search, reopen or delete saved folios. The sidebar lists recent folios from anywhere in the app.
6. **Language / appearance** — pick EN, FR or AR and Day or Night in the sidebar footer at any time.

`Esc` closes the cloud settings card, confirmation dialogs and alert dialogs.

---

## Where your data lives

Unpackaged builds (installer and portable ZIP) store their library and settings locally under:

```text
%LocalAppData%\Folio Studio\
  Library\
    <document-id>\
      document.json          folio metadata, page order, edits and strokes
      pages\<page-id>.<ext>  untouched original page images
  settings.json              interface language (en / fr / ar) and theme (light / dark)
  nextcloud.json             Nextcloud server URL, username, target folder,
                             saved folders, auto-upload flag and DPAPI-encrypted app password
  gdrive.json                Google OAuth client ID, client secret, refresh token, account email,
                             target folder, saved folders and auto-upload flag
                             (secret and refresh token DPAPI-encrypted)
```

Microsoft Store / MSIX builds use the application-data folder Windows assigns to the package (nothing is written to `%LocalAppData%\Folio Studio` or `%LocalAppData%\Folio`):

```text
%LocalAppData%\Packages\<PackageFamilyName>\LocalState\
  Library\
  settings.json
  nextcloud.json
  gdrive.json
```

Both locations use the same layout and rules:

- Original page images are written once and never overwritten by edits.
- `document.json` is written atomically after each save so a crash cannot leave a half-written library file.
- Deleting a folio from the Library or from the editor removes its folder and originals from disk.
- Secrets are encrypted with Windows DPAPI (`CryptProtectData`) for the current Windows user; settings files are created only when you actually change something.
- A fresh install starts with an empty `Library` folder and no settings files (English, Night, no cloud providers).
- The public app uses `%LocalAppData%\Folio Studio` (or the MSIX package's `LocalState`) and never reads or writes `%LocalAppData%\Folio`.
- Uninstalling an unpackaged build does not remove `%LocalAppData%\Folio Studio`; delete that folder yourself if you want a completely clean state. (Microsoft Store installs are managed by Windows.)

---

## Project layout

```text
Folio.sln
.github/workflows/
  ci.yml                       build + test + Store package verification on push / pull request
  release.yml                  tag-driven publish, installer, Store package and GitHub Release
installer/
  Folio.iss                    Inno Setup 6 script (per-user x64 installer, EN / FR / AR)
scripts/
  build-store.ps1              builds and validates the Microsoft Store .msixupload (identity substitution)
src/
  Folio.Core/                  Platform-neutral core library (net8.0-windows)
    AppPaths.cs                isolated data root (%LocalAppData%\Folio Studio or MSIX LocalState)
    Models/                    FolioDocument, PageDocument, CropRect, strokes, enums
    Documents/                 DocumentStore (library), PageTransforms, PageOrder
    Imaging/                   ImageLoader, PageRenderer, ColorAdjustments (SkiaSharp)
    Exporting/                 ExportService (PDF, PNG, JPG, ZIP bundles)
    Scanning/                  WiaScannerService (cross-brand WIA pipeline), ScannerErrorKind
    Samples/                   SampleDocumentFactory (original demo folios)
    Cloud/                     NextcloudSettings/Store/Client, GoogleDriveSettings/Store/Client,
                               CloudFolders (saved-folder MRU), Dpapi
  Folio.App/                   WinUI 3 desktop app (unpackaged, self-contained WinAppSDK)
    Views/                     StudioView, EditorView, LibraryView
    ViewModels/                PageItem, DocumentCardItem
    Styles/Theme.xaml          warm paper / espresso / clay palette, Day/Night dictionaries, control styles
    Helpers/                   Loc (English / French / Arabic localisation, cloud and scanner
                               error text), ThemeManager, Motion, ImageUtil
    Assets/                    Folio brand mark (folio-icon.png), app icon (folio.ico)
    Assets/Store/              Microsoft Store tile, logo and splash-screen images
    Package.appxmanifest       MSIX / Microsoft Store manifest (placeholder identity)
tests/
  Folio.Core.Tests/            xUnit tests for paths, store, renderer, export, samples, WIA
                               compatibility helpers, Nextcloud and Google Drive
```

The app layer (`Folio.App`) owns navigation, dialogs, toasts, file pickers, localisation, language/flow direction and view state; `MainWindow` hosts `DocumentStore`, `PageRenderer`, `ExportService`, `WiaScannerService` and the cloud clients/stores, and passes them to views. Core logic lives in `Folio.Core` and is covered by tests.

---

## Testing and verification notes

- **Core tests**: 158 tests total — 157 pass, 1 skipped by default. The skipped test (`Integration_scan_returns_a_decodable_jpeg`) performs a real hardware scan and runs only when a WIA scanner is physically available and configured. Everything else runs on generated images and fake HTTP handlers:
  - data-root isolation (`AppPaths` uses `%LocalAppData%\Folio Studio` by default and never `%LocalAppData%\Folio`);
  - document store, page renderer, filters/markup, PDF/PNG/JPG/ZIP exports and sample folios;
  - scanner compatibility helpers — resolution fallback order and clamping, WIA/HRESULT-to-`ScannerErrorKind` mapping, unwrapping of reflection/aggregate exceptions, exception classification;
  - Nextcloud — URL/folder cleaning, DAV URI building, OCS user-ID resolution, PROPFIND authentication, `Depth: infinity` folder listing with `Depth: 1` fallback, folder-depth/count limits, status-to-error mapping, MKCOL folder creation, PUT upload, DPAPI settings round-trip and corrupt/missing settings;
  - Google Drive — authorization URL and PKCE challenge, code exchange, refresh-token handling, connection test, folder listing/paging, upload (new and replaced files), status-to-error mapping, DPAPI settings round-trip.
- **UI flows verified manually on Windows 11 at 125% scaling**: Studio with a real WIA scanner enumerated (Canon MF440), sample generation, image import, opening/renaming/reordering/deleting pages, deleting a whole folio, every finish filter, pen and highlighter strokes, undo/clear ink, crop drag and apply, rotate, reset edits, autosave and persistence across restarts, library search/empty states/delete, confirmation dialogs, PDF / single-page PNG & JPEG / multi-page PNG & JPEG ZIP exports (output files and ZIP contents inspected), live EN / FR / AR language switching with Arabic right-to-left layout, live Day/Night switching with the chosen mode persisted in `settings.json`, the tabbed cloud card with both providers, and the Nextcloud folder listing against a live Nextcloud 31 server.
- **Release package verified locally**: the self-contained publish, the Inno Setup installer (silent install, launch, uninstall) and the installed build were run on Windows 11 and worked with the isolated `%LocalAppData%\Folio Studio` data root.
- **Store package verified locally**: `scripts\build-store.ps1` builds an x64 `.msixupload` with the Store identity substituted into a generated manifest; the script inspects the archive and validates the identity, required assets and payload. Installing a Store-identity package locally requires a trusted signing certificate or Partner Center submission; the placeholder-identity package is for build verification only.
- **Scanner hardware caveat**: the development machine's Canon MF440 was enumerated and configured through WIA, but it was offline during testing, so a physical page transfer could not be completed there. The pipeline is built for driver variability and its logic is unit-tested, yet each printer/scanner model's driver still deserves a first real scan on your side. If a scan fails, Folio now names the specific condition (paper empty, cover open, busy, offline, unsupported settings, and so on) in your language.
- **Google Drive sign-in caveat**: signing in needs a Google Cloud OAuth desktop client ID from you; the OAuth flow, token refresh, folder listing and upload logic are covered by unit tests against a fake handler, but a live sign-in with real Google credentials has not been exercised in this workspace.
- **Nextcloud live upload caveat**: the Nextcloud client is covered by unit tests against a fake handler and live-tested for connection and folder listing; a real PDF upload to your server was not part of this workspace's verification, so the first upload should be checked on your account (the **Test** button in the cloud card is the quickest check).

---

## License

Folio is open source under the [MIT License](LICENSE). You may use, modify and redistribute it, including for commercial work, as long as the copyright notice is kept. Folio is an independent project and is not affiliated with any scanner, cloud storage or operating-system vendor.
