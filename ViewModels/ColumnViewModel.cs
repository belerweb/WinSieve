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
/// </summary>
public sealed class ColumnViewModel : ViewModelBase
{
    private readonly Dictionary<FileNode, FileNodeViewModel> _vmByNode = new();
    private FileNodeViewModel? _selectedItem;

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

        var view = (ListCollectionView)CollectionViewSource.GetDefaultView(Items);
        ConfigureSort(view, sortMode);
        View = view;

        RefreshCommand = new RelayCommand(() => Main.RefreshColumn(this));

        RecomputeRelativeFractions();
    }

    public MainViewModel Main { get; }
    public string Title { get; }
    public FileNode? ParentNode { get; }
    public ColumnSortMode SortMode { get; }

    public ObservableCollection<FileNodeViewModel> Items { get; }
    public ICollectionView View { get; }

    public RelayCommand RefreshCommand { get; }

    public FileNodeViewModel? SelectedItem
    {
        get => _selectedItem;
        set => SetField(ref _selectedItem, value);
    }

    private static void ConfigureSort(ListCollectionView view, ColumnSortMode mode)
    {
        view.SortDescriptions.Clear();
        view.IsLiveSorting = false;
        view.LiveSortingProperties.Clear();

        if (mode == ColumnSortMode.NameAscending)
        {
            // 驱动器列按盘符 — Name 永远不变,无须实时排序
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

    /// <summary>
    /// 根据列内最大 Size 归一化每条目的相对占比,用于背景条宽度。
    /// 后台扫描动态更新 Size 时,MainViewModel 会按节流频率调一次本方法。
    /// </summary>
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
