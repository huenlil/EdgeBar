# Developer Tooling & Test Invariants

## Build, Packaging & Release Scripts

- **`scripts/Build-Portable.ps1`**
  - Builds portable packages (`-SelfContained`, `-IncludeHelpers`).
  - `SensorsSha256` is intentionally omitted so the app loads the bundled `EdgeBar.Sensors.exe` beside it instead of downloading one.
- **`scripts/PortablePackage.ps1`**
  - Packages a `dotnet publish` folder plus an `EdgeBar.portable` manifest (relative paths, one per line) into a zip archive for portable self-update.
- **`scripts/ReleaseNotes.ps1`**
  - Reads `releases/<version>.md` for `update.json`.
  - Files without markers apply to all languages; otherwise split sections with HTML comment markers (`<!-- lang: zh-CN -->`, `<!-- lang: en-US -->`). Text before the first marker is rejected.
- **`scripts/Update-ReleaseNotes.ps1`**
  - Replaces notes on a published GitHub release (`update.json` and `SHA256SUMS.txt`) via the `gh` CLI without rebuilding.
- **`scripts/Test-MigrationVersions.ps1`**
  - Verifies that settings migration step labels in `SettingsMigrations.cs` target the unreleased branch version.
- **`scripts/Test-PortableUpdate.ps1`**
  - Tests portable update rollback (locked file) and normal upgrade in an isolated `AppId`, data folder, and mutex.
  - Contains non-ASCII characters and must stay UTF-8 with BOM for Windows PowerShell 5.1.

## Asset & Dev Helper Tools

- **`scripts/emoji-png/export.mjs`**
  - Packs Segoe UI Emoji PNGs into `src/EdgeBar/Assets/EmojiPng.bin` via headless Edge.
  - Usage: `node scripts/emoji-png/export.mjs [scratch_dir]`
  - Binary format: `"BDEP"`, `int32 fontSize`, `int32 count`, repeated `[uint16 utf8Len, utf8, int32 pngLen, png]`.
- **`scripts/picker-data/generate.py`**
  - Generates `src/EdgeBar.Core/Picker/PickerData.json` from Unicode CLDR plus `symbols.txt` / `kaomoji.txt` (Unicode License v3; see `ThirdPartyNotices.txt`).
  - Usage: `python scripts/picker-data/generate.py [cache_dir]`
- **`scripts/icon/Program.cs`**
  - Renders the geometric Dynamic Island capsule + glass panel app icon (`.ico`, preview sheet, and optional 128×128 docs PNG) across Windows DPI sizes (16–256 px), simplifying details at `<=40`, `<=24`, and `<=16` px.
  - Usage: `dotnet run --project scripts/icon -c Release -- <output.ico> <preview.png> [docs_icon.png]`
- **`scripts/edgebar-router/`**
  - Development helper forwarding CLI args and stdio to `edgebar-cli.exe` beside the latest running app instance in this session.
  - Exits `3` if none runs; `--router-target` prints the resolved path.
- **`scripts/readme-media/`**
  - Renders README screenshots and clips off-screen using mocked data.
  - Usage: `ReadmeMedia <output folder> [zh-CN|en-US] [stills,themes,monitor,devices,shelf,hero,settings]`

## Standalone Visual Checks

### `EdgeBar.GlyphPreview` (not in `EdgeBar.sln`)
- `dotnet run -c Release --project tests/EdgeBar.GlyphPreview -- <output folder>`
- `dotnet run -c Release --project tests/EdgeBar.GlyphPreview -- emoji <output folder>`

### `EdgeBar.IslandChecks`
- `dotnet run -c Release --project tests/EdgeBar.IslandChecks -- agent-icons`
- `dotnet run -c Release --project tests/EdgeBar.IslandChecks -- line [folder]` — checks collapsed-row midline ink alignment within `0.52` device px across 100%–300% DPI.
- `dotnet run -c Release --project tests/EdgeBar.IslandChecks -- picker` — tests group-strip retained drawing alignment against background.
- `dotnet run -c Release --project tests/EdgeBar.IslandChecks -- rings [folder]`
- `dotnet run -c Release --project tests/EdgeBar.IslandChecks -- settings-lines` — verifies rendered gap pixels independently of font metrics.
- `dotnet run -c Release --project tests/EdgeBar.IslandChecks -- placement` — verifies `TextPlacement` fractional-phase redraws on ancestor move without relayout.

## Enforced Test Invariants

- **`CompactTextRuleTests`**: collapsed-row text must go through `CompactText`/`CompactWords` and icons through `CompactMark` for midline ink alignment.
- **`DevicePollingTests`**: timer-based device polling must use `DeviceAsk` so idle devices can sleep.
- **`OwnerModalTests`**: window dialogs must use `ShowModal` (not `ShowDialog`) to avoid blocking the entire UI thread.
- **`NoticeProtectionTests`**: `ProtectedData` must preserve DPAPI parameters (`CurrentUser`, no UI, same entropy) for saved notices.
- **`PipeOwnerChecks`**: verifies `PipeOwner` rules, including elevated Administrators default owner (`#556`).
- **`ShellLaunchChecks`**: verifies `ShellLaunch` launches helpers via the desktop shell view (non-elevated rights when the app is elevated).
