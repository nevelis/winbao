# Disk Usage Analyzer for Windows (WinBao)

A native Windows 10/11 disk usage analyzer in the style of GNOME's Baobab: pick a drive or folder,
and see where the space went as a sortable tree, a rings chart and a treemap.

## Features

- **Devices & Locations** home page: home folder, every mounted drive with a usage bar, and recent folders.
- **Fast multi-threaded scan**: the tree and charts fill in live while it runs, and you can browse
  or cancel (Esc) at any time. Long paths (over 260 characters) are supported.
- **Folder tree** with usage bars, size, item count and age; click a column header to sort.
- **Rings chart** and **treemap chart**, kept in sync with the tree. Click a segment to descend,
  click the centre (or the Up button) to go to the parent, scroll to show more or fewer levels.
- **Item actions** (right-click in the tree or a chart): open folder, copy path, Properties,
  move to Recycle Bin, scan this folder.
- **Size on disk or apparent size** (menu → Show Apparent Sizes).
- **Locations to ignore** (menu → Preferences).
- Drag a folder onto the window, or pass one on the command line: `WinBao.exe "D:\Photos"`.
- Follows the Windows light/dark app theme.

### How things are counted

- Sizes are the space allocated on disk unless *Show Apparent Sizes* is on.
- Junctions and symbolic links are never followed.
- On NTFS, a file with several hard links is counted once.
- Folders you have no permission to read are flagged with a warning icon and are not counted.
  *Restart as Administrator* lets the scan read everything.

## Keyboard

| Action | Keys |
| --- | --- |
| Scan a folder | Ctrl+O |
| Rescan | F5 or Ctrl+R |
| Back to devices and locations | Alt+Left |
| Expand / collapse | Right / Left |
| Chart: parent folder | Alt+Up |
| Chart: fewer / more levels | Ctrl+Plus / Ctrl+Minus |
| Open the selected folder | Ctrl+Enter |
| Copy path | Ctrl+C |
| Move to Recycle Bin | Delete |
| Shortcut list | F1 |

## Build

Requires the .NET 9 SDK.

```powershell
dotnet build -c Release
```

Standalone single-file exe (no .NET install needed on the target machine):

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

`tools\make-icon.ps1` regenerates `app.ico`.

Settings are stored in `%APPDATA%\WinBao\settings.json`.
