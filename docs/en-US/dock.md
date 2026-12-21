# App Dock

The Dock page pins your frequently used apps, shortcuts, files, and folders for quick launching from either the expanded panel or the curved fan quick-launch menu.

The Dock page is on by default. Toggle or resize it under **Settings › Expanded view**, toggle the collapsed Dock badge under **Settings › Collapsed view › Show** (Notch and Capsule styles), and assign a global fan menu shortcut under **Settings › Hotkeys**.

## Adding and organizing items

- **Drag and drop**: Drag apps, shortcuts (`.lnk`), files, or folders onto the panel to pin them. External drops automatically switch to the Dock page.
  - `.lnk` shortcuts are resolved to their target path, arguments, working directory, and icon.
  - `.exe` files use their embedded file description (when short and readable) as the default label.
- **File picker**: Click the **Add** button in the Dock header, or right-click blank space and choose **Add app**.
- **Deduplication and limit**: Up to **48** items are supported. Duplicate entries with the same path and arguments are ignored.
- **Reordering**: Drag an item onto another to reorder, or use **Move earlier** / **Move later** in its context menu.

## Launching and item menu

- **Click** an item to launch it and automatically collapse the panel.
- **Shift+Click** to run the item once as administrator (files and executables only).
- **Right-click** an item for actions:
  - **Launch** / **Run as administrator**
  - **Default run as administrator** (marks the item with a shield badge; skipped for folders)
  - **Set shortcut key**
  - **Open file location** (selects files in Explorer, or opens folders directly)
  - **Rename**
  - **Change icon** / **Reset icon** (supports custom image and icon files such as `.png`, `.jpg`, `.jpeg`, `.ico`, `.bmp`, `.gif`, `.webp`, `.tif`, `.tiff`)
  - **Move earlier** / **Move later**
  - **Remove from Dock**

## View modes and magnification

Three view modes are available:

| Mode | Layout |
| --- | --- |
| **Grid** (default) | 86 × 74 tiles with 28 px icons |
| **List** | Compact 34 px rows with 20 px icons |
| **Big Icon** | 112 × 98 tiles with 48 px icons |

Click the view mode button in the header to cycle through modes, or right-click the button / blank area to pick a mode directly. Hovering applies smooth wave magnification across nearby items (follows the global **Animations** setting).

## Shortcut keys

- Items 1–9 automatically receive quick-launch keys **`1`–`9`** unless overridden or disabled.
- Each item can be assigned a custom single key (**`0`–`9`** or **`A`–`Z`**), or explicitly disabled (**Auto** / **Clear** / **Cancel** in the shortcut overlay).
- Conflicting keys are automatically cleared from automatic assignment or kept unique across items.
- Hold **Shift** while pressing a shortcut key to launch as administrator.

## Fan quick-launch menu

Open the curved fan menu from:
- the **Dock icon** next to Settings in the top-right header when expanded,
- the **Dock badge** on the collapsed Notch or Capsule,
- blank-area right-click › **Open fan quick menu**, or
- the configured global hotkey (**Settings › Hotkeys**).

Behavior:
- Shows up to **12** direct items along an arc that automatically curves away from the screen edge and opens upward or downward based on available work-area space.
- Includes a final entry to open/manage the Dock page (even when no items are pinned yet).
- Icon sizes match the active Dock view mode (`28` / `36` / `46` px).
- Supports keyboard navigation: **`Up` / `Down`** to select, **`Enter` / `Space`** to launch (`Shift` for administrator), item shortcut keys (**`0`–`9`**, **`A`–`Z`**), and **`Esc`** to close and restore previous window focus.
- Right-clicking an item in the fan menu opens its context menu on the Dock page.

## Data storage

Dock items and view mode are stored locally in `%LOCALAPPDATA%\EdgeBar\settings.json` and are included in settings backups.
