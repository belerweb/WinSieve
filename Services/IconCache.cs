using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinSieve.Services;

/// <summary>
/// 用 Shell32 SHGetFileInfo 拿小图标(16x16),按"目录共享一个 / 文件按扩展名"缓存。
/// 所有 ImageSource Freeze 后跨线程也安全。
/// </summary>
public static class IconCache
{
    private const uint SHGFI_ICON              = 0x000000100;
    private const uint SHGFI_SMALLICON          = 0x000000001;
    private const uint SHGFI_USEFILEATTRIBUTES  = 0x000000010;

    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
    private const uint FILE_ATTRIBUTE_NORMAL    = 0x00000080;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]  public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    private static ImageSource? _folderIcon;

    /// <summary>
    /// 拿到 path 对应的小图标(16x16)。可能返回 null(SHGetFileInfo 失败)。
    /// 使用 USEFILEATTRIBUTES 标志 — 不会真的去读磁盘上那个文件。
    /// </summary>
    public static ImageSource? Get(string path, bool isDirectory)
    {
        if (isDirectory)
        {
            return _folderIcon ??= Resolve("folder", FILE_ATTRIBUTE_DIRECTORY);
        }
        // 文件:按扩展名缓存
        var ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) ext = "<noext>";
        return _cache.GetOrAdd(ext, e => Resolve("dummy" + (e == "<noext>" ? "" : e), FILE_ATTRIBUTE_NORMAL));
    }

    private static ImageSource? Resolve(string pseudoPath, uint attr)
    {
        var info = new SHFILEINFO();
        var hr = SHGetFileInfo(
            pseudoPath,
            attr,
            ref info,
            (uint)Marshal.SizeOf<SHFILEINFO>(),
            SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES);
        if (hr == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }
}
