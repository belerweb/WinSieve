using System.Collections.ObjectModel;
using System.ComponentModel;

namespace WinSieve.Models;

/// <summary>
/// 文件系统树节点(可观察)。
/// - Size 通过 INotifyPropertyChanged 通知,UI 实时跟随后台测量进度更新。
/// - Children 是 ObservableCollection,后台扫描器在 UI 线程上 Add 子节点,ColumnViewModel 镜像到 Items 实现"边扫边显示"。
/// </summary>
public sealed class FileNode : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs SizeChangedArgs = new(nameof(Size));

    private long _size;

    public FileNode(string fullPath, string name, bool isDirectory, FileNode? parent)
    {
        FullPath = fullPath;
        Name = name;
        IsDirectory = isDirectory;
        Parent = parent;
        Children = new ObservableCollection<FileNode>();
    }

    public string FullPath { get; }

    public string Name { get; }

    public bool IsDirectory { get; }

    public FileNode? Parent { get; }

    public ObservableCollection<FileNode> Children { get; }

    /// <summary>当前最佳大小估算(字节)。后台测量过程中持续上涨。</summary>
    public long Size
    {
        get => _size;
        set
        {
            if (_size == value) return;
            _size = value;
            PropertyChanged?.Invoke(this, SizeChangedArgs);
        }
    }

    /// <summary>
    /// 仅驱动器节点会设置:磁盘总容量(字节)。
    /// 用于在驱动器列里同时展示"已用 / 总容量"。
    /// </summary>
    public long Capacity { get; set; }

    /// <summary>已经做过一次 immediate 枚举(Children 列表已填充)。</summary>
    public bool ChildrenLoaded { get; set; }

    /// <summary>已经针对该节点启动过一次后台深度测量任务。</summary>
    public bool MeasurementStarted { get; set; }

    /// <summary>后台深度测量已成功完成(未取消、未失败)。</summary>
    public bool MeasurementCompleted { get; set; }

    /// <summary>扫描时遇到访问受限/IO 错误。</summary>
    public bool HasAccessError { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => $"{Name} ({_size} B, {Children.Count} children)";
}
