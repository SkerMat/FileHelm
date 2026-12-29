# FileHelm

A two-pane file manager for Windows 10 and 11. Keep a folder tree on the left, open your source and destination side by side, and use **F5** to copy or **F6** to move the selection.

**[Download FileHelm for Windows](https://github.com/SkerMat/FileHelm/releases/latest/download/FileHelm-Windows.zip)** · [All releases](https://github.com/SkerMat/FileHelm/releases) · [Slovenský návod](README.sk.md)

## Get started

1. Download `FileHelm-Windows.zip` from the release assets.
2. Extract the ZIP to a folder you want to keep, then run `FileHelm.exe`. No installer is needed. The app requires .NET Framework 4.8.
3. Choose **Settings → Language** to switch between English, Slovak, German, French, Spanish, Ukrainian and Russian.

The executable is unsigned. Each release includes a SHA-256 checksum for the ZIP. To compare it with your download, run `Get-FileHash .\FileHelm-Windows.zip -Algorithm SHA256` in PowerShell.

## Customize the window in 1.3.1

Choose **View → Layout → Minimal** for the toolbar, two drive rows, file lists and summaries. **Full** restores the sidebar and all bars. Both presets use two panes with the preview off. Use the switches to build your own layout. Hiding all sidebar sections frees the full width. FileHelm remembers your choices when the window closes. Open **View → File view** to change file layout, icon sizes and spacing.

With the bars hidden, **Ctrl+L** temporarily opens the address field and **Ctrl+F** or **Ctrl+Shift+F** opens search. Press **Esc** in the field to dismiss it. Hiding search clears active filters so files are never silently excluded. Transfer controls remain available during copies and moves even with the bottom bar hidden.

## New in 1.3.0

- **History** in the sidebar lists recent files and folders, frequent folders and undoable operations. Turn off recording to stop adding visits. Clearing history also clears undo and redo in the current window.
- Combine search terms such as `*.mp4 size:>500MB`, `ext:jpg,png date:today`, `date:>=2025-01-01` and `content:"invoice number"`. Use quotes for phrases. Text search reads UTF-8 or BOM-marked text. **Ctrl+Shift+F** includes subfolders and returns up to 2,000 matches.
- **Ctrl+mouse wheel** switches between details, tiles and three icon sizes. FileHelm remembers the layout per folder. Image and video thumbnails depend on Windows support.
- **Alt+P** toggles the resizable preview pane. Copy the full path, inspect metadata or preview the first PDF page. Press Space for the larger viewer.
- **Compare panes** compares two separate folder trees. Green marks one-sided entries, yellow shows different sizes or dates and red highlights content or type conflicts. Select rows or leave the selection empty for all eligible differences. Pick a direction and check the plan before confirming. Synchronization keeps destination-only files and skips file/folder conflicts.
- **Duplicates** scans multiple folders across drives. Name and size matches are informational. Content mode verifies SHA-256 before recycling selected copies and requires at least one survivor per group. Savings are estimated from logical file sizes.
- **Disk usage** shows a clickable map. At the drive root, the header shows used space and total capacity just like the pane footer. Hover for free space. **Analyzed** counts only files included in the scan. Open a subfolder, jump to the drive root, inspect the complete list, view the top 100 files or group totals by extension. Hidden items are optional. Links and inaccessible items may be skipped.
  The map enlarges small items for readability, including empty folders and zero-byte files. Use **‹** and **›** to page through all entries. Percentages refer to the entire analyzed folder, across all pages.
  The map and item list share size calculations with the panes. A ≥ sign indicates a partial total. Largest files and types are computed together on demand. FileHelm saves completed folder totals and directory paths locally in `%LOCALAPPDATA%\FileHelm\Cache` on normal exit. On NTFS, it checks the change journal before reusing totals across restarts. If the journal history is incomplete, it recalculates. On FAT32 and exFAT, ≈ marks a previous estimate while a background scan verifies the size. Detailed file and type reports stay in memory only. Cached entries expire after a minute on unmonitored volumes. Click the circular arrow to force a fresh scan.
- **Ctrl+Z / Ctrl+Y** undo or redo copies, moves, renames, batch renames and recycling. **History → Operations** lists up to 50 undoable batches in the current window. Undoing a copy moves it to the Recycle Bin. Restoring requires the original path to be free and the item to remain in the bin. Overwrites, merges, synchronization and permanent deletions clear the undo history and cannot be undone.

## Working with files

- **Tabs** belong to each pane. Click **+** to duplicate the current location, or right-click a folder to open it in a new tab. Scroll the tab strip with the mouse wheel. FileHelm restores the tabs on startup.
- **Single pane** under View → Layout hides the other pane without closing its tabs. Press **F11** again to return to both panes.
- **Drag and drop** files between panes, onto a folder, or between FileHelm and the Windows desktop. When dropping into FileHelm, hold Ctrl to copy or Shift to move. The default is move on the same drive and copy across drives.
- **Transfers** show progress, transfer speed and an estimated time remaining for copies. Pause, resume or cancel from the bottom bar. Cancelling leaves completed files in place. Moves within a drive can finish immediately.
- **Quick preview** opens text, images, PDF files, video and audio with Space. Media support depends on Windows codecs. Text previews show up to 128 Ki characters.
- **Batch rename** several selected items with F2. Use `{name}`, `{n}` and `{date}` for the base name, number and modification date. Extensions are kept. Review the proposed names before applying changes.
- **Browse archives** by opening a ZIP, RAR or 7z file. Enter opens a folder, Backspace goes up and Space previews a file up to 128 MiB using a temporary copy. Select entries and click Extract to unpack only those paths under a new folder. Solid archives can require decoding preceding entries.
- **Switch drives** by clicking a drive icon above the address bar. Each pane highlights its own current drive. Press **Alt+Left** to return to the previous folder.
- **Navigate** with clickable paths and subfolder menus. Pin files or folders to Favorites and reopen both panes where you left off.
- **Find and compare** files by name, type, size or modification date. Folder sizes are calculated in the background. Drive roots show space used and total capacity.
- **Handle conflicts** by overwriting, skipping, renaming or saving a copy. Apply the choice to the remaining conflicts in the current operation. Overwriting a folder merges its contents and keeps files unique to the destination.
- **Work with archives** by creating ZIP files or extracting single-volume ZIP, RAR and 7z archives without passwords.
- **Adjust the view** with light, dark and glass themes, accent colors, resizable columns, icon sizes and row spacing.

### Shortcuts

| Keys | Action |
| --- | --- |
| Ctrl+Tab | Switch panes |
| Ctrl+T / Ctrl+W | New tab / close tab |
| Ctrl+Page Up / Ctrl+Page Down | Previous / next tab |
| F11 | Switch between one and two panes |
| Space | Open or close a preview |
| Ctrl+L | Edit the path |
| Ctrl+F / Ctrl+Shift+F | Filter this folder / search subfolders |
| F2 | Rename |
| F5 / F6 | Copy / move to the other pane |
| F7 | Create a folder |
| Alt+Enter | Show properties and copy the path |
| Delete | Move to the Recycle Bin |
| Shift+Delete | Delete permanently after confirmation |

## Settings and removal

FileHelm checks the public GitHub release feed at startup. Disable the check or run it manually in **Settings**. Only after confirmation does FileHelm download an update, verify its SHA-256 against the GitHub release metadata, replace the executable and restart. The application folder must be writable. The old executable is retained as a `.bak` file. Other files in the portable distribution are not replaced.

FileHelm saves your session in `%LOCALAPPDATA%\FileHelm\session.xml`. Opening folders in FileHelm by default is optional and applies to the current Windows user. If you enabled it, **restore the previous folder handler in Settings before moving or deleting the executable**. Then close FileHelm and remove its folder.

## Build and test

On Windows with .NET Framework 4.8 and the Windows 10 or 11 SDK (for the PDF APIs), open PowerShell in the project directory and run

```powershell
.\Zostav.ps1
.\tests\RunFeatures.ps1
```

Run `.\Package.ps1` after the build to create the portable ZIP and its checksum in `dist`. The build produces `FileHelm.exe`. The app embeds the translations from `Languages.tsv` and the runtime libraries in `lib`. Keep the tabs and trailing spaces in the translation file intact.

- The tests exercise the Windows Recycle Bin with disposable files on a local drive. Add `-InterfaceTest` to run the window tests in a disposable session. Add `-RegistryTest` to test folder registration in an isolated temporary key.
- Run `python tests/ZipTests.py` with Python 3.10 or later for ZIP interoperability tests.
- Run `python tests/ArchiveTests.py` for RAR and 7z tests. The test tools are `Rar.exe`, `7z.exe` and a Windows `tar.exe` with 7z support. Use `--rar` and `--sevenzip` to specify tool paths.

## License

FileHelm is available under the [MIT License](LICENSE). Bundled dependencies have their own [licenses and notices](lib/ThirdPartyNotices.txt).
