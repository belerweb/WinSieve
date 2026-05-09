using System.ComponentModel;
using System.Windows.Input;
using WinSieve.Helpers;
using WinSieve.Models;

namespace WinSieve.ViewModels;

/// <summary>
/// 单个文件 / 目录条目的 UI 包装。订阅底层 FileNode.PropertyChanged,
/// Size 变化时同步刷新 SizeText / SizeUnit / SortKey,驱动 UI 文字与实时排序。
/// </summary>
public sealed class FileNodeViewModel : ViewModelBase
{
    private double _relativeFraction;

    public FileNodeViewModel(FileNode node, ColumnViewModel column, bool isDriveStub = false)
    {
        Node = node;
        Column = column;
        IsDriveStub = isDriveStub;
        node.PropertyChanged += OnNodePropertyChanged;

        RefreshCommand = new RelayCommand(
            () => column.Main.RefreshNode(this),
            () => IsDirectory);
        DeleteCommand = new RelayCommand(() => column.Main.DeleteNode(this));
    }

    public FileNode Node { get; }
    public ColumnViewModel Column { get; }
    public bool IsDriveStub { get; }

    public string Name => Node.Name;
    public string FullPath => Node.FullPath;
    public bool IsDirectory => Node.IsDirectory;
    public bool HasAccessError => Node.HasAccessError;

    public string SizeText => SizeFormatter.FormatParts(Node.Size).Value;
    public string SizeUnit => SizeFormatter.FormatParts(Node.Size).Unit;

    /// <summary>
    /// 仅驱动器条目展示总容量。其他条目返回空串,绑定 TextBlock 自然为空。
    /// 形如 " / 500 GB"。
    /// </summary>
    public string CapacityText
    {
        get
        {
            if (Node.Capacity <= 0) return string.Empty;
            return $" / {SizeFormatter.Format(Node.Capacity)}";
        }
    }

    /// <summary>给 ListCollectionView 实时排序用的稳定排序键。</summary>
    public long SortKey => Node.Size;

    /// <summary>列内最大 Size 归一化的占比(0~1),用于背景占比条宽度。</summary>
    public double RelativeFraction
    {
        get => _relativeFraction;
        set => SetField(ref _relativeFraction, value);
    }

    public ICommand RefreshCommand { get; }
    public ICommand DeleteCommand { get; }

    private void OnNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileNode.Size))
        {
            OnPropertyChanged(nameof(SizeText));
            OnPropertyChanged(nameof(SizeUnit));
            OnPropertyChanged(nameof(SortKey));
        }
    }

    /// <summary>列被销毁时由 ColumnViewModel 调用,解除事件订阅以利 GC。</summary>
    public void Detach()
    {
        Node.PropertyChanged -= OnNodePropertyChanged;
    }
}
