using System.Globalization;

namespace WinSieve.Helpers;

/// <summary>
/// 字节大小到人类可读单位的格式化。
/// 采用 1000 进制(SI),与 Windows 资源管理器近年版本及 OmniDiskSweeper 一致。
/// </summary>
public static class SizeFormatter
{
    private static readonly string[] Units = { "B", "kB", "MB", "GB", "TB", "PB" };

    /// <summary>
    /// 格式化为 "5.0 GB" 形式(数值 + 单位)。
    /// </summary>
    public static string Format(long bytes)
    {
        var (value, unit) = Split(bytes);
        return string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", value, unit);
    }

    /// <summary>
    /// 拆分成数值和单位字符串,便于在 UI 中分两列对齐(参考 OmniDiskSweeper)。
    /// </summary>
    public static (string Value, string Unit) FormatParts(long bytes)
    {
        var (value, unit) = Split(bytes);
        return (value.ToString("0.0", CultureInfo.InvariantCulture), unit);
    }

    private static (double Value, string Unit) Split(long bytes)
    {
        if (bytes < 0) bytes = 0;
        double v = bytes;
        var i = 0;
        while (v >= 1000 && i < Units.Length - 1)
        {
            v /= 1000.0;
            i++;
        }
        return (v, Units[i]);
    }
}
