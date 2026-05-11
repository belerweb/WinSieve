using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WinSieve.ViewModels;

namespace WinSieve.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm != null)
        {
            _vm.Columns.CollectionChanged -= OnColumnsCollectionChanged;
        }
        _vm = DataContext as MainViewModel;
        if (_vm != null)
        {
            _vm.Columns.CollectionChanged += OnColumnsCollectionChanged;
        }
    }

    /// <summary>
    /// 用户下钻新增一列时,如果横向已超出可视区域,自动滚到最右使新列完整可见。
    /// 在 Loaded 优先级下 invoke,等 ItemsControl 完成测量/布局再滚动。
    /// </summary>
    private void OnColumnsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add) return;

        Dispatcher.BeginInvoke(new System.Action(() =>
        {
            ColumnsScroller.UpdateLayout();

            var target = ColumnsScroller.ExtentWidth - ColumnsScroller.ViewportWidth;
            if (target < 0) target = 0;
            ColumnsScroller.ScrollToHorizontalOffset(target);

            if (e.NewItems is { Count: > 0 } newItems
                && newItems[0] is object newColumn
                && ColumnsItemsControl.ItemContainerGenerator.ContainerFromItem(newColumn) is FrameworkElement container)
            {
                container.BringIntoView();
            }
        }), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 列右边缘的 Thumb 拖动:实时把 HorizontalChange 累加到 ColumnViewModel.Width。
    /// Width 自带 clamp(180~800),不用在这里再保护。
    /// </summary>
    private void OnColumnResizeDrag(object sender, DragDeltaEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ColumnViewModel col)
        {
            col.Width = col.Width + e.HorizontalChange;
        }
    }
}
