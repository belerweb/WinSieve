# WinSieve

[![CI](https://github.com/<your-org>/WinSieve/actions/workflows/ci.yml/badge.svg)](https://github.com/<your-org>/WinSieve/actions/workflows/ci.yml)
[![Release](https://github.com/<your-org>/WinSieve/actions/workflows/release.yml/badge.svg)](https://github.com/<your-org>/WinSieve/actions/workflows/release.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

> A lightweight, high-performance disk space analyzer for Windows — inspired by [OmniDiskSweeper](https://www.grandperspectiv.org/) and built around **Miller Columns** for fast drill-down.

WinSieve scans your drives in the background, lists every file and folder by size, and lets you cascade through directories one column at a time. Sizes update **live** as the scan progresses — no more waiting for a full scan to finish before you can start exploring.

<p align="center">
  <img src="assets/logo.svg" alt="WinSieve logo" width="128" height="128">
</p>

---

## Features

- **Miller Columns** navigation — click a folder to open its contents in the next column to the right; click anywhere in an earlier column to jump back without losing your trail.
- **Live, non-blocking scan** — opens a folder instantly with its immediate children, then deep-measures the subtree on a background thread; sizes grow and the list re-sorts itself in real time.
- **Right-click refresh** — refresh a single folder, or right-click on column whitespace to refresh the entire column. `F5` shortcut on the selected item.
- **Quick delete** — `Del` on the selected item (or right-click → *Delete to Recycle Bin*) sends to the Windows Recycle Bin so you can always undo.
- **Auto-scroll on drill-down** — when the new column would be off-screen, the horizontal scrollbar slides over so the just-opened column is fully visible.
- **Drive list** sorted by drive letter; per-folder columns sorted by size (descending) with `IsLiveSorting` so rows reorder themselves as the background scan completes.
- **Safe by default** — skips `$Recycle.Bin`, `System Volume Information` and reparse points (junctions / symlinks) to avoid double-counting and infinite loops.
- **Modern Fluent look** — Windows 11 colors, per-monitor DPI v2, long-path aware (`MAX_PATH > 260`).

---

## Tech stack

| Layer        | Choice                                                       |
| ------------ | ------------------------------------------------------------ |
| Language     | C# 12                                                        |
| Framework    | .NET 8 / WPF (`net8.0-windows`)                              |
| UI pattern   | MVVM with `ICollectionView` live sorting                     |
| Enumeration  | `System.IO.Enumeration.FileSystemEnumerable<T>`              |
| Recycle bin  | Shell32 `SHFileOperation` (FOF_ALLOWUNDO)                    |

---

## Download

Pre-built Windows binaries are published on the [Releases](https://github.com/<your-org>/WinSieve/releases) page on every `v*` tag. Two flavors per architecture:

- **`*-self-contained.zip`** — single-file `.exe`, ships its own .NET 8 runtime. Just unzip and double-click. ~80 MB.
- **`*-framework-dependent.zip`** — small (~5 MB) but you need [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) installed.

Both `win-x64` and `win-arm64` are built.

## Building from source

You need [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10 / 11.

```powershell
git clone https://github.com/<your-org>/WinSieve.git
cd WinSieve
dotnet build -c Release
dotnet run  -c Release
```

Or just double-click `build.bat` from the project root — it runs `dotnet restore` + `dotnet build` and writes the full output to `build.log`.

To produce the same self-contained single-exe the release workflow ships:

```powershell
dotnet publish -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true
```

## Cutting a release

Release publishing is wired up via [`/.github/workflows/release.yml`](.github/workflows/release.yml). Push a tag and the workflow takes care of the rest:

```bash
git tag v0.1.0
git push origin v0.1.0
```

The workflow builds `win-x64` + `win-arm64`, both self-contained and framework-dependent, zips each, and attaches them to a freshly-created GitHub Release with auto-generated notes. Tags containing `-` (e.g. `v0.2.0-rc1`) are marked as pre-release.

---

## Architecture overview

```
WinSieve/
├── App.xaml(.cs)           Entry point + global exception handler
├── app.manifest            DPI awareness, long-path support
│
├── Models/
│   └── FileNode.cs         Observable tree node (INotifyPropertyChanged)
│                           Children: ObservableCollection<FileNode>
│                           Size:     observable, bubbles up from descendants
│
├── Services/
│   ├── ScanCoordinator.cs  Two-phase scanner:
│   │                         · sync immediate enumeration  (UI thread, ms)
│   │                         · async deep walk             (thread pool, DFS)
│   │                       Bubble-up of file sizes via a Dispatcher-batched
│   │                       Dictionary<FileNode, long> — UI updates throttled
│   │                       to avoid PropertyChanged storms.
│   └── RecycleBin.cs       SHFileOperation P/Invoke
│
├── ViewModels/
│   ├── ViewModelBase.cs    INPC base + SetField helper
│   ├── RelayCommand.cs     ICommand (with generic<T> overload)
│   ├── FileNodeViewModel.cs   one row; subscribes to FileNode.PropertyChanged
│   ├── ColumnViewModel.cs     one Miller column; mirrors FileNode.Children
│   │                          via CollectionChanged; configures
│   │                          ListCollectionView.IsLiveSorting
│   └── MainViewModel.cs    columns collection, walker lifecycle,
│                           refresh/delete commands
│
├── Helpers/
│   ├── SizeFormatter.cs    bytes → "5.0 GB" (1000-base, like Win11/Finder)
│   ├── FractionToGridLengthConverter.cs   for the % bar background
│   └── BoolToVisibilityConverter.cs
│
├── Themes/
│   └── Fluent.xaml         brushes, ListBoxItem template (selection highlight)
│
└── Views/
    ├── MainWindow.xaml     ScrollViewer→ItemsControl→Border→ListBox
    └── MainWindow.xaml.cs  Columns CollectionChanged → auto-scroll right
```

### Why two-phase scanning?

A naive single-pass scan blocks the UI on the slowest folder. WinSieve splits work:

1. **Phase 1 — immediate enumeration** runs on the UI thread when you click into a folder. It reads only one level of children using `FileSystemEnumerable<T>` (zero-allocation), so the next column appears in milliseconds even on 30k-file directories.

2. **Phase 2 — background deep walk** is a depth-first task on the thread pool. Per-directory file-size totals bubble up to all ancestors through a `Dictionary` guarded by a single lock; a `Dispatcher.BeginInvoke` flush at `DispatcherPriority.Background` applies them in batches when the UI is idle.

Both phases share the `ChildrenLoaded` flag, so if the walker reaches a folder the user already opened (or vice-versa), it reuses the existing list — no duplicates, no races. Cancellation is cooperative (`ct.ThrowIfCancellationRequested()` per-iteration).

### Live sorting

Each non-drive column wraps its `ObservableCollection<FileNodeViewModel>` in a `ListCollectionView` with:

```csharp
view.SortDescriptions.Add(new SortDescription(nameof(FileNodeViewModel.SortKey), ListSortDirection.Descending));
view.IsLiveSorting = true;
view.LiveSortingProperties.Add(nameof(FileNodeViewModel.SortKey));
```

`SortKey` is just `Node.Size`. Whenever the walker's flush updates a `Size`, the row's `PropertyChanged(nameof(SortKey))` fires and WPF re-sorts in place.

The drives column sorts by drive letter ascending (which never changes).

---

## Contributing

PRs welcome — please make sure:

- `dotnet build -c Release` is clean (0 warnings, 0 errors).
- New code has comments in either English or Mandarin (the existing codebase mixes both).
- Anything that mutates `FileNode.Children` or `FileNode.Size` happens on the UI thread (the walker only touches them via `Dispatcher.BeginInvoke`).

Roadmap items that would be welcome contributions:

- [ ] Multi-threaded scan (per top-level subdir worker) gated behind a setting
- [ ] File-type icons (`SHGetFileInfo`)
- [ ] Resizable columns + remember-last-width
- [ ] Right-click → "Open in Explorer", "Copy path"
- [ ] Treemap view as an alternative to columns
- [ ] Filter/search box per column
- [ ] Persist scan results between sessions

---

## License

MIT — see [`LICENSE`](LICENSE).

## Credits

Inspired by [OmniDiskSweeper](https://www.omnigroup.com/more) by The Omni Group.
