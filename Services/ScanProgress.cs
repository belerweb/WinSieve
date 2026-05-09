namespace WinSieve.Services;

/// <summary>
/// 扫描进度快照。由 DiskScanner 通过 IProgress&lt;ScanProgress&gt; 主线程上抛。
/// </summary>
public readonly record struct ScanProgress(string CurrentPath, long BytesScanned, int FilesSeen);
