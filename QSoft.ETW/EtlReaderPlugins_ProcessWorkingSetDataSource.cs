namespace QSoft.ETW;

public sealed record ProcessWorkingSetSnapshot(DateTime Timestamp, IReadOnlyList<ProcessWorkingSetEntry> Processes);

public interface IProcessWorkingSetDataSource
{
    IReadOnlyList<ProcessWorkingSetSnapshot> Snapshots { get; }
}

public static class ProcessWorkingSetDataSourceExtensions
{
    /// <summary>
    /// 收集 Kernel-Memory MemInfoWS 行程工作集快照。
    /// 擷取需啟用 KernelMemoryProviderGuid 的 MEMINFO_EX 關鍵字。
    /// </summary>
    public static IPendingResult<IProcessWorkingSetDataSource> UseProcessWorkingSetData(this EtlFileReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var collector = new ProcessWorkingSetDataSourceCollector();
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class ProcessWorkingSetDataSourceCollector
    : IEtlReaderPlugin, IProcessWorkingSetDataSource, IPendingResult<IProcessWorkingSetDataSource>
{
    private readonly List<ProcessWorkingSetSnapshot> _snapshots = [];
    private bool _completed;

    public IReadOnlyList<ProcessWorkingSetSnapshot> Snapshots => _snapshots;
    public IProcessWorkingSetDataSource Result => _completed
        ? this : throw new InvalidOperationException("尚未呼叫 ProcessFile()，無法取得行程工作集資料。");

    public void Attach(EtlFileReader reader)
    {
        _snapshots.Clear();
        _completed = false;
        reader.MemoryWorkingSetSnapshot += OnSnapshot;
    }

    public void Detach(EtlFileReader reader) => reader.MemoryWorkingSetSnapshot -= OnSnapshot;

    public void Complete(EtlReadResult result) => _completed = true;

    private void OnSnapshot(in MemoryWorkingSetSnapshotEventInfo data)
    {
        ProcessWorkingSetEntry[] processes = [.. data.Processes];
        _snapshots.Add(new(data.Timestamp, processes));
    }
}
