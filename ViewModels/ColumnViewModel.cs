using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;
using WinSieve.Models;

namespace WinSieve.ViewModels;

/// <summary>
/// Miller Columns 中的一列。
/// - 镜像底层 <see cref="FileNode.Children"/> 的 CollectionChanged,后台扫描器在 UI 线程往
///   FileNode.Children 加节点时,本列的 Items 会自动产生对应的 FileNodeViewModel。
/// - 通过 <see cref="ListCollectionView"/> 启用 IsLiveSorting,SortKey(=Node.Size) 变化即重排。
/// - 驱动器列(<see cref="ParentNode"/> == null)按 Name 升序;其他列按 Size 降序。
/// - FilterText 改动时刷新 View 的 Filter 谓词,做名字子串过滤。
/// - Width 双向绑定到 XAML 的 Border.Width,右侧 Thumb 拖动改变它。
/// </summary>
public sealed class ColumnViewModel : ViewModelBase
{
    private readonly Dictionary<FileNode, FileNodeViewModel> _vmByNode = new();
    private readonly ListCollectionView _view;
    private FileNodeViewModel? _selectedItem;
    private string _filterText = string.Empty;
    private double _width = 300;

    public ColumnViewModel(MainViewModel main, string title, FileNode? parentNode, IEnumerable<FileNode> initialNodes, ColumnSortMode sortMode)
    {
        Main = main;
        Title = title;
        ParentNode = parentNode;
        SortMode = sortMode;
        Items = new ObservableCollection<FileNodeViewModel>();

        foreach (var node in initialNodes)
        {
            AddVmFor(node);
        }

        if (parentNode != null)
        {
            parentNode.Children.CollectionChanged += OnParentChildrenChanged;
        }

        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(Items);
        ConfigureSort(_view, sortMode);
        _view.Filter = FilterPredicate;

        RefreshCommand = new RelayCommand(() => Main.RefreshColumn(this));

        RecomputeRelativeFractions();
    }

    public MainViewModel Main { get; }
    public string Title { get; }
    public FileNode? ParentNode { get; }
    public ColumnSortMode SortMode { get; }

    public ObservableCollection<FileNodeViewModel> Items { get; }
    public ICollectionView View => _view;

    public RelayCommand RefreshCommand { get; }

    public FileNodeViewModel? SelectedItem
    {
        get => _selectedItem;
        set => SetField(ref _selectedItem, value);
    }

    /// <summary>
    /// 列内过滤文本,大小写不敏感的子串匹配。空串关闭过滤。
    /// </summary>
    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetField(ref _filterText, value ?? string.Empty))
            {
                _view.Refresh();
                OnPropertyChanged(nameof(IsFilterActive));
            }
        }
    }

    public bool IsFilterActive => !string.IsNullOrEmpty(_filterText);

    /// <summary>列宽,可由 UI 上的右侧 Thumb 拖动调整。</summary>
    public double Width
    {
        get => _width;
        set
        {
            // 限制最小/最大,避免拖出窗口
            var clamped = value;
            if (clamped < 180) clamped = 180;
            if (clamped > 800) clamped = 800;
            SetField(ref _width, clamped);
        }
    }

    private bool FilterPredicate(object item)
    {
        if (string.IsNullOrEmpty(_filterText)) return true;
        if (item is FileNodeViewModel vm)
        {
            return vm.Name?.IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        return true;
    }

    private static void ConfigureSort(ListCollectionView view, ColumnSortMode mode)
    {
        view.SortDescriptions.Clear();
        view.IsLiveSorting = false;
        view.LiveSortingProperties.Clear();

        if (mode == ColumnSortMode.NameAscending)
        {
            view.SortDescriptions.Add(new SortDescription(nameof(FileNodeViewModel.Name), ListSortDirection.Ascending));
        }
        else
        {
            view.SortDescriptions.Add(new SortDescription(nameof(FileNodeViewModel.SortKey), ListSortDirection.Descending));
            view.IsLiveSorting = true;
            view.LiveSortingProperties.Add(nameof(FileNodeViewModel.SortKey));
        }
    }

    private void OnParentChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                if (e.NewItems != null)
                {
                    foreach (FileNode added in e.NewItems)
                    {
                        AddVmFor(added);
                    }
                    RecomputeRelativeFractions();
                }
                break;

            case NotifyCollectionChangedAction.Remove:
                if (e.OldItems != null)
                {
                    foreach (FileNode removed in e.OldItems)
                    {
                        RemoveVmFor(removed);
                    }
                    RecomputeRelativeFractions();
                }
                break;

            case NotifyCollectionChangedAction.Reset:
                foreach (var vm in Items)
                {
                    vm.Detach();
                }
                Items.Clear();
                _vmByNode.Clear();
                break;
        }
    }

    private void AddVmFor(FileNode node)
    {
        if (_vmByNode.ContainsKey(node)) return;
        var vm = new FileNodeViewModel(node, this, isDriveStub: ParentNode == null);
        _vmByNode[node] = vm;
        Items.Add(vm);
    }

    private void RemoveVmFor(FileNode node)
    {
        if (_vmByNode.TryGetValue(node, out var vm))
        {
            vm.Detach();
            Items.Remove(vm);
            _vmByNode.Remove(node);
        }
    }

    public void RecomputeRelativeFractions()
    {
        long max = 0;
        foreach (var vm in Items)
        {
            if (vm.Node.Size > max) max = vm.Node.Size;
        }
        if (max <= 0)
        {
            foreach (var vm in Items) vm.RelativeFraction = 0;
            return;
        }
        foreach (var vm in Items)
        {
            vm.RelativeFraction = (double)vm.Node.Size / max;
        }
    }

    public void Detach()
    {
        if (ParentNode != null)
        {
            ParentNode.Children.CollectionChanged -= OnParentChildrenChanged;
        }
        foreach (var vm in Items)
        {
            vm.Detach();
        }
    }
}

public enum ColumnSortMode
{
    SizeDescending,
    NameAscending,
}
