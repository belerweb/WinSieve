using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using WinSieve.Models;

namespace WinSieve.Services;

/// <summary>
/// 两阶段扫描协调器:
///   阶段一 — <see cref="EnumerateImmediateChildren"/>:同步、UI 线程上拉取一层子节点,毫秒级。
///   阶段二 — <see cref="WalkAsync"/>:线程池上深度优先递归遍历整个子树,
///            把每一级目录的"自身文件大小合计"通过 Dispatcher 节流批量冒泡到所有祖先,
///            UI 因此能边扫边动态长大、实时重排序。
/// 同一个目录的枚举永远只发生一次:walker 与用户点击共享 ChildrenLoaded 标志,
/// 应用阶段在 Dispatcher 上原子化,避免重复添加子节点。
/// </summary>
public sealed class ScanCoordinator
{
    private static readonly EnumerationOptions DefaultOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    private static readonly HashSet<string> SkippedDirectoryNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "$Recycle.Bin",
            "$RECYCLE.BIN",
            "System Volume Information",
        };

    private readonly Dispatcher _dispatcher;

    private readonly object _bubbleLock = new();
    private readonly Dictionary<FileNode, long> _pendingDeltas = new();
    private bool _flushScheduled;

    private long _totalBytesScanned;
    private int _totalFilesSeen;

    public ScanCoordinator(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public long TotalBytesScanned => Interlocked.Read(ref _totalBytesScanned);
    public int TotalFilesSeen => Volatile.Read(ref _totalFilesSeen);

    public event Action? ProgressChanged;

    /// <summary>
    /// UI 线程同步枚举一层。返回后,<paramref name="dir"/>.Children 已填充、ChildrenLoaded=true。
    /// </summary>
    public static void EnumerateImmediateChildren(FileNode dir)
    {
        if (dir.ChildrenLoaded || !dir.IsDirectory) return;
        var entries = EnumerateInternal(dir);
        foreach (var child in entries)
        {
            dir.Children.Add(child);
        }
        dir.ChildrenLoaded = true;
    }

    /// <summary>
    /// 后台启动一次深度遍历。被 cancel 后未刷出的 batch 还在 _pendingDeltas 中,
    /// 调用 <see cref="DiscardPendingBubbles"/> 清空,以免污染后续测量。
    /// </summary>
    public Task WalkAsync(FileNode root, CancellationToken cancellationToken)
    {
        return Task.Run(() => WalkInternalAsync(root, cancellationToken), cancellationToken);
    }

    public void DiscardPendingBubbles()
    {
        lock (_bubbleLock)
        {
            _pendingDeltas.Clear();
            // 不重置 _flushScheduled — 让已 BeginInvoke 的 Flush 自然清空空字典
        }
    }

    public void ResetTotals()
    {
        Interlocked.Exchange(ref _totalBytesScanned, 0);
        Volatile.Write(ref _totalFilesSeen, 0);
        ProgressChanged?.Invoke();
    }

    /// <summary>
    /// 广度优先遍历:用一个队列层序处理。每出队一个目录就立刻处理它的文件冒泡,
    /// 再把目录类子节点 Claim + 入队,留给后续轮次。
    /// 比起 DFS,这样每个层级的所有兄弟目录都很快得到一次大小写入,
    /// 用户视觉上会看到"每一格都在涨,而不是其中一个先涨满"。
    /// </summary>
    private async Task WalkInternalAsync(FileNode root, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!root.IsDirectory) return;

        var queue = new Queue<FileNode>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = queue.Dequeue();

            List<FileNode> children;
            if (dir.ChildrenLoaded)
            {
                children = await SnapshotChildrenAsync(dir).ConfigureAwait(false);
            }
            else
            {
                var enumerated = EnumerateInternal(dir);
                children = await ApplyEnumerationAsync(dir, enumerated).ConfigureAwait(false);
            }

            long fileSizesHere = 0;
            foreach (var c in children)
            {
                if (c.IsDirectory) continue;
                fileSizesHere += c.Size;
                Interlocked.Add(ref _totalBytesScanned, c.Size);
                Interlocked.Increment(ref _totalFilesSeen);
            }
            if (fileSizesHere > 0)
            {
                BubbleUp(dir, fileSizesHere);
                ProgressChanged?.Invoke();
            }

            // 每个目录类子节点先在 UI 线程上 Claim,Claim 成功的进队等待后续广度遍历。
            // 已被其它 walker(尤其是用户点击触发的独立 walker)Claim 的子树会被跳过,
            // 既保证"点击优先",又避免重复 bubble。
            foreach (var c in children)
            {
                if (!c.IsDirectory) continue;
                ct.ThrowIfCancellationRequested();
                if (await TryClaimAsync(c).ConfigureAwait(false))
                {
                    queue.Enqueue(c);
                }
            }
        }

        root.MeasurementCompleted = true;
    }

    /// <summary>
    /// 在 UI 线程串行地原子检查 + 占领某节点的"已经在测量"状态。
    /// 返回 true 表示当前调用者拿到了所有权,可以继续往里走。
    /// </summary>
    private Task<bool> TryClaimAsync(FileNode node)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.BeginInvoke(() =>
        {
            if (node.MeasurementStarted) { tcs.SetResult(false); return; }
            node.MeasurementStarted = true;
            tcs.SetResult(true);
        });
        return tcs.Task;
    }

    private Task<List<FileNode>> SnapshotChildrenAsync(FileNode dir)
    {
        var tcs = new TaskCompletionSource<List<FileNode>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.BeginInvoke(() => tcs.SetResult(dir.Children.ToList()));
        return tcs.Task;
    }

    private Task<List<FileNode>> ApplyEnumerationAsync(FileNode dir, List<FileNode> enumerated)
    {
        var tcs = new TaskCompletionSource<List<FileNode>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.BeginInvoke(() =>
        {
            // 用户可能在我们枚举的同时也触发了同步枚举 — UI 线程串行检查一次
            if (dir.ChildrenLoaded)
            {
                tcs.SetResult(dir.Children.ToList());
                return;
            }
            foreach (var child in enumerated)
            {
                dir.Children.Add(child);
            }
            dir.ChildrenLoaded = true;
            tcs.SetResult(enumerated);
        });
        return tcs.Task;
    }

    private static List<FileNode> EnumerateInternal(FileNode dir)
    {
        var result = new List<FileNode>();
        try
        {
            var enumerable = new FileSystemEnumerable<EntryRecord>(
                dir.FullPath, Transform, DefaultOptions);
            foreach (var entry in enumerable)
            {
                if (entry.IsDirectory && SkippedDirectoryNames.Contains(entry.Name)) continue;
                var child = new FileNode(entry.FullPath, entry.Name, entry.IsDirectory, dir);
                if (!entry.IsDirectory) child.Size = entry.Length;
                result.Add(child);
            }
        }
        catch (UnauthorizedAccessException) { dir.HasAccessError = true; }
        catch (DirectoryNotFoundException) { dir.HasAccessError = true; }
        catch (IOException) { dir.HasAccessError = true; }
        return result;
    }

    private static EntryRecord Transform(ref FileSystemEntry entry)
        => new(entry.ToFullPath(), entry.FileName.ToString(), entry.IsDirectory, entry.IsDirectory ? 0L : entry.Length);

    private readonly record struct EntryRecord(string FullPath, string Name, bool IsDirectory, long Length);

    private void BubbleUp(FileNode start, long delta)
    {
        if (delta == 0) return;
        bool needSchedule;
        lock (_bubbleLock)
        {
            var n = start;
            while (n != null)
            {
                _pendingDeltas.TryGetValue(n, out var existing);
                _pendingDeltas[n] = existing + delta;
                n = n.Parent;
            }
            needSchedule = !_flushScheduled;
            if (needSchedule) _flushScheduled = true;
        }
        if (needSchedule)
        {
            // Background 优先级 — UI idle 时再批量 apply,避免淹没 Dispatcher
            _dispatcher.BeginInvoke(Flush, DispatcherPriority.Background);
        }
    }

    private void Flush()
    {
        Dictionary<FileNode, long> snapshot;
        lock (_bubbleLock)
        {
            _flushScheduled = false;
            if (_pendingDeltas.Count == 0) return;
            snapshot = new Dictionary<FileNode, long>(_pendingDeltas);
            _pendingDeltas.Clear();
        }
        foreach (var (node, delta) in snapshot)
        {
            node.Size += delta;
        }
    }

    /// <summary>
    /// 重置某节点的扫描状态,把它已经贡献给祖先的 Size 减除,清空 Children。
    /// 用于 Refresh / 删除场景。必须在 UI 线程调用。
    /// </summary>
    public static void ResetSubtreeContribution(FileNode node)
    {
        var contributed = node.Size;
        if (contributed > 0)
        {
            for (var ancestor = node.Parent; ancestor != null; ancestor = ancestor.Parent)
            {
                ancestor.Size -= contributed;
            }
        }
        node.Size = 0;
        node.Children.Clear();
        node.ChildrenLoaded = false;
        node.MeasurementStarted = false;
        node.MeasurementCompleted = false;
        node.HasAccessError = false;
    }
}
