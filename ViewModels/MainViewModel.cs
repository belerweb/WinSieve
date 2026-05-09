using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using WinSieve.Helpers;
using WinSieve.Models;
using WinSieve.Services;

namespace WinSieve.ViewModels;

/// <summary>
/// 主视图模型。负责:
///   - 维护 Miller Columns 列表
///   - 处理选择 → 立即枚举 + 在被点击的目录上启动独立 walker(实现"点击优先")
///   - 多个 walker 并发,通过 ScanCoordinator.TryClaimAsync 防止重复 bubble
///   - 右键刷新(列 / 节点)、删除、键盘 Delete / F5
/// </summary>
public sealed class MainViewModel : ViewModelBase
{
    private readonly Dispatcher _dispatcher;
    private readonly ScanCoordinator _coordinator;
    private readonly DispatcherTimer _statusTimer;

    /// <summary>当前正在跑的 walker:按 root 节点索引,便于精确 cancel。</summary>
    private readonly Dictionary<FileNode, WalkerHandle> _walkers = new();

    private string _statusText = "Ready";
    private FileNodeViewModel? _activeItem;

    public MainViewModel()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _coordinator = new ScanCoordinator(_dispatcher);
        Columns = new ObservableCollection<ColumnViewModel>();

        _coordinator.ProgressChanged += OnProgressChanged;

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _statusTimer.Tick += OnStatusTick;

        DeleteSelectedCommand = new RelayCommand(
            () => { if (_activeItem != null) DeleteNode(_activeItem); },
            () => _activeItem != null);

        RefreshSelectedCommand = new RelayCommand(
            () => { if (_activeItem != null && _activeItem.IsDirectory) RefreshNode(_activeItem); },
            () => _activeItem?.IsDirectory == true);
    }

    public ObservableCollection<ColumnViewModel> Columns { get; }

    public RelayCommand DeleteSelectedCommand { get; }
    public RelayCommand RefreshSelectedCommand { get; }

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public FileNodeViewModel? ActiveItem
    {
        get => _activeItem;
        private set
        {
            if (SetField(ref _activeItem, value))
            {
                OnPropertyChanged(nameof(ActiveDetail));
                OnPropertyChanged(nameof(HasActiveItem));
                DeleteSelectedCommand.RaiseCanExecuteChanged();
                RefreshSelectedCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasActiveItem => _activeItem != null;

    public string ActiveDetail
    {
        get
        {
            if (_activeItem is null) return string.Empty;
            return $"{_activeItem.FullPath}\n{SizeFormatter.Format(_activeItem.Node.Size)}";
        }
    }

    public bool IsScanning => _walkers.Count > 0;

    /// <summary>
    /// 启动时调一次。第一列填驱动器,按盘符升序;每个驱动器节点附带 Capacity(总容量)。
    /// </summary>
    public void LoadDrives()
    {
        var driveNodes = DriveInfo.GetDrives()
            .Where(d => d.IsReady && (d.DriveType == DriveType.Fixed
                                    || d.DriveType == DriveType.Removable
                                    || d.DriveType == DriveType.Network))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .Select(d =>
            {
                var node = new FileNode(d.Name, d.Name, isDirectory: true, parent: null)
                {
                    Capacity = d.TotalSize,
                };
                return node;
            })
            .ToList();

        DetachAllColumns();
        Columns.Clear();

        var drivesColumn = new ColumnViewModel(this, "Drives", parentNode: null, driveNodes, ColumnSortMode.NameAscending);
        drivesColumn.PropertyChanged += OnColumnSelectionChanged;
        Columns.Add(drivesColumn);

        StatusText = $"{driveNodes.Count} drive(s) ready. Select one to scan.";
    }

    private void OnColumnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ColumnViewModel.SelectedItem)) return;
        if (sender is not ColumnViewModel column) return;

        var selected = column.SelectedItem;
        ActiveItem = selected;

        var idx = Columns.IndexOf(column);
        if (idx < 0) return;
        TrimColumnsAfter(idx);

        if (selected is null || !selected.IsDirectory) return;

        // 立即同步枚举一层并打开下一列 — 不等扫描
        ScanCoordinator.EnumerateImmediateChildren(selected.Node);
        AppendColumn(selected);

        // 点击优先:无论驱动器还是子目录,只要还没启动测量,就开一个独立 walker。
        // 已经被某个父级 walker"将要走到"的节点也没关系 — 这里 claim 成功后,父 walker 到了这里就会跳过。
        TryStartMeasurement(selected.Node);
    }

    private void AppendColumn(FileNodeViewModel parentVm)
    {
        var column = new ColumnViewModel(
            this,
            parentVm.Name,
            parentVm.Node,
            parentVm.Node.Children,
            ColumnSortMode.SizeDescending);
        column.PropertyChanged += OnColumnSelectionChanged;
        Columns.Add(column);
    }

    private void TrimColumnsAfter(int index)
    {
        for (int i = Columns.Count - 1; i > index; i--)
        {
            var col = Columns[i];
            col.PropertyChanged -= OnColumnSelectionChanged;
            col.Detach();
            Columns.RemoveAt(i);
        }
    }

    private void DetachAllColumns()
    {
        foreach (var col in Columns)
        {
            col.PropertyChanged -= OnColumnSelectionChanged;
            col.Detach();
        }
    }

    // ──────────────────────────────────────────────────────────────────────
    // Walker 生命周期(支持多个并发)
    // ──────────────────────────────────────────────────────────────────────

    private void TryStartMeasurement(FileNode node)
    {
        // 在 UI 线程上原子 check + claim,避免与 ScanCoordinator 的 TryClaim 竞争
        if (node.MeasurementStarted) return;
        node.MeasurementStarted = true;

        var cts = new CancellationTokenSource();
        var task = _coordinator.WalkAsync(node, cts.Token);
        _walkers[node] = new WalkerHandle(task, cts);

        if (!_statusTimer.IsEnabled) _statusTimer.Start();
        StatusText = $"Scanning {node.FullPath} ...";
        OnPropertyChanged(nameof(IsScanning));

        _ = ObserveWalkerAsync(node, task);
    }

    private async Task ObserveWalkerAsync(FileNode node, Task task)
    {
        try
        {
            await task.ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // expected on refresh / shutdown
        }
        catch (Exception ex)
        {
            StatusText = $"Scan failed: {ex.Message}";
        }
        finally
        {
            if (_walkers.TryGetValue(node, out var handle) && handle.Task == task)
            {
                _walkers.Remove(node);
                handle.Cts.Dispose();
            }
            if (_walkers.Count == 0)
            {
                _statusTimer.Stop();
                FlushUiOnce();
                if (node.MeasurementCompleted)
                {
                    StatusText = $"Done — {node.FullPath}: {SizeFormatter.Format(node.Size)}";
                }
                OnPropertyChanged(nameof(IsScanning));
            }
        }
    }

    private async Task CancelAllWalkersAsync()
    {
        if (_walkers.Count == 0) return;
        var snapshot = _walkers.Values.ToList();
        foreach (var h in snapshot) h.Cts.Cancel();
        foreach (var h in snapshot)
        {
            try { await h.Task.ConfigureAwait(true); }
            catch { /* canceled */ }
        }
        _walkers.Clear();
        _coordinator.DiscardPendingBubbles();
    }

    // ──────────────────────────────────────────────────────────────────────
    // 刷新 / 删除
    // ──────────────────────────────────────────────────────────────────────

    public async void RefreshColumn(ColumnViewModel column)
    {
        if (column.ParentNode == null)
        {
            await CancelAllWalkersAsync().ConfigureAwait(true);
            LoadDrives();
            return;
        }
        await RefreshNodeInternalAsync(column.ParentNode).ConfigureAwait(true);
    }

    public async void RefreshNode(FileNodeViewModel vm)
    {
        if (!vm.IsDirectory) return;
        await RefreshNodeInternalAsync(vm.Node).ConfigureAwait(true);
    }

    private async Task RefreshNodeInternalAsync(FileNode node)
    {
        // 刷新比较激进:取消所有 walker、清空待 flush 的 bubble、重置目标子树后重启
        await CancelAllWalkersAsync().ConfigureAwait(true);

        TrimColumnsToShow(node);
        ScanCoordinator.ResetSubtreeContribution(node);
        ScanCoordinator.EnumerateImmediateChildren(node);

        TryStartMeasurement(node);
    }

    private void TrimColumnsToShow(FileNode node)
    {
        for (int i = 0; i < Columns.Count; i++)
        {
            if (Columns[i].ParentNode == node)
            {
                TrimColumnsAfter(i);
                return;
            }
        }
    }

    public void DeleteNode(FileNodeViewModel vm)
    {
        var node = vm.Node;
        if (node.Parent == null) return;

        var prompt = $"Move \"{node.Name}\" to the Recycle Bin?\n\n{node.FullPath}";
        var answer = MessageBox.Show(prompt, "Delete", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK) return;

        bool ok;
        try
        {
            ok = RecycleBin.Send(node.FullPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Delete failed:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (!ok)
        {
            MessageBox.Show("The file or folder could not be sent to the Recycle Bin.", "Delete failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var parent = node.Parent;
        var size = node.Size;
        parent.Children.Remove(node);
        for (var ancestor = parent; ancestor != null; ancestor = ancestor.Parent)
        {
            ancestor.Size -= size;
        }

        for (int i = 0; i < Columns.Count; i++)
        {
            if (Columns[i].ParentNode == node)
            {
                TrimColumnsAfter(i - 1);
                break;
            }
        }

        ActiveItem = null;
        StatusText = $"Sent to Recycle Bin: {node.FullPath}";
    }

    // ──────────────────────────────────────────────────────────────────────
    // 状态栏 / 占比节流
    // ──────────────────────────────────────────────────────────────────────

    private void OnProgressChanged() { /* 由 timer 节流刷新 */ }

    private void OnStatusTick(object? sender, EventArgs e)
    {
        UpdateStatusText();
        FlushUiOnce();
    }

    private void FlushUiOnce()
    {
        foreach (var col in Columns)
        {
            col.RecomputeRelativeFractions();
        }
        // 当前选中项的 Size 在后台被改了之后,详情区文字也要刷新
        OnPropertyChanged(nameof(ActiveDetail));
    }

    private void UpdateStatusText()
    {
        if (_walkers.Count == 0) return;
        var bytes = _coordinator.TotalBytesScanned;
        var files = _coordinator.TotalFilesSeen;
        var label = _walkers.Count == 1
            ? _walkers.Keys.First().FullPath
            : $"{_walkers.Count} jobs";
        StatusText = $"Scanning {label} — {SizeFormatter.Format(bytes)} ({files:N0} files)";
    }

    private sealed record WalkerHandle(Task Task, CancellationTokenSource Cts);
}
