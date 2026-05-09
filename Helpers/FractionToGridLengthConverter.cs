using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WinSieve.Helpers;

/// <summary>
/// 把 0~1 之间的 double 转为 GridLength 星比例。
/// 参数 "Inverse" 时返回 1-fraction,用于在两列布局中互补。
/// </summary>
[ValueConversion(typeof(double), typeof(GridLength))]
public sealed class FractionToGridLengthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var fraction = value is double d ? d : 0.0;
        var inverse = parameter is string s && s.Equals("Inverse", StringComparison.OrdinalIgnoreCase);
        if (inverse) fraction = 1 - fraction;

        if (fraction < 0) fraction = 0;
        if (fraction > 1) fraction = 1;

        // 不能用纯 0 — 否则该列会完全塌缩,Rectangle 也不会渲染
        if (fraction <= 0.0001) fraction = 0.0001;
        return new GridLength(fraction, GridUnitType.Star);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
