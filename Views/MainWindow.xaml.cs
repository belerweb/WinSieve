using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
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

            // ExtentWidth 是所有列加起来的总宽,ViewportWidth 是当前可见宽度。
            // 滚到 ExtentWidth - ViewportWidth 即把最右列对齐到右边缘。
            var target = ColumnsScroller.ExtentWidth - ColumnsScroller.ViewportWidth;
            if (target < 0) target = 0;
            ColumnsScroller.ScrollToHorizontalOffset(target);

            // 顺手把新加入的列容器内可视位置也校正一下
            if (e.NewItems is { Count: > 0 } newItems
                && newItems[0] is object newColumn
                && ColumnsItemsControl.ItemContainerGenerator.ContainerFromItem(newColumn) is FrameworkElement container)
            {
                container.BringIntoView();
            }
        }), DispatcherPriority.Loaded);
    }
}
