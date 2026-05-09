using System;
using System.Runtime.InteropServices;

namespace WinSieve.Services;

/// <summary>
/// 通过 Shell32 的 SHFileOperation 把文件/目录送进回收站。
/// 单文件 / 目录,允许撤销(FOF_ALLOWUNDO),不弹原生确认框(我们自己确认)。
/// </summary>
public static class RecycleBin
{
    private const uint FO_DELETE = 0x0003;

    private const ushort FOF_ALLOWUNDO        = 0x0040;
    private const ushort FOF_NOCONFIRMATION   = 0x0010;
    private const ushort FOF_NOERRORUI        = 0x0400;
    private const ushort FOF_SILENT           = 0x0004;
    private const ushort FOF_WANTNUKEWARNING  = 0x4000; // 大文件/不能放进回收站时用 OS 默认警告

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public IntPtr lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

    /// <summary>
    /// 尝试把单条路径放进回收站。返回 true 表示成功(回收站接收或被替代删除)。
    /// </summary>
    public static bool Send(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        // SHFileOperation 要求 pFrom 是双 \0 结尾(首项结束 \0,整体再 \0)
        var doubleTerminated = path + "\0\0";
        var ptr = Marshal.StringToHGlobalUni(doubleTerminated);
        try
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = ptr,
                pTo = IntPtr.Zero,
                fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_WANTNUKEWARNING),
            };
            var rc = SHFileOperation(ref op);
            return rc == 0 && !op.fAnyOperationsAborted;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }
}
