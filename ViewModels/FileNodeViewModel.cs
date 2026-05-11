using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WinSieve.Helpers;
using WinSieve.Models;
using WinSieve.Services;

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
        OpenInExplorerCommand = new RelayCommand(OpenInExplorer);
        CopyPathCommand = new RelayCommand(CopyPath);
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

    /// <summary>从系统拿到的小图标(16x16),按扩展名缓存。可能为 null。</summary>
    public ImageSource? Icon => IconCache.Get(FullPath, IsDirectory);

    public ICommand RefreshCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenInExplorerCommand { get; }
    public ICommand CopyPathCommand { get; }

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

    private void OpenInExplorer()
    {
        try
        {
            // 文件 → /select 让 Explorer 高亮选中;目录 → 直接打开它
            string args = IsDirectory
                ? $"\"{FullPath}\""
                : $"/select,\"{FullPath}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Open in Explorer failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyPath()
    {
        try
        {
            Clipboard.SetText(FullPath);
        }
        catch (Exception)
        {
            // Clipboard 偶发 OpenClipboard failed,简单忽略
        }
    }
}
