using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

/// <summary>觀察量與已知缺漏；事件存在並不證明 provider 或資料完整，未發現缺漏也不代表完整。</summary>
internal sealed record ObservationEvidence(long Observations, bool IsKnownIncomplete, IReadOnlyList<string> Limitations)
{
    public bool HasObservations => Observations > 0;
}

internal sealed record TraceEvidence(
    ObservationEvidence Cpu, ObservationEvidence ReadyThread, ObservationEvidence Memory,
    ObservationEvidence Disk, ObservationEvidence Network, ObservationEvidence HardFault)
{
    public static TraceEvidence Create(ICpuSchedulingDataSource cpu, IDiskIoDataSource disk,
        INetworkDataSource network, IHardFaultDataSource faults, IMemoryUtilizationDataSource memory,
        uint pageSizeBytes)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(faults);
        ArgumentNullException.ThrowIfNull(memory);

        bool loss = cpu.EventsLost > 0 || cpu.BuffersLost > 0;
        var cpuLimits = new List<string> { "未修正 DPC/ISR；未區分 processor group。" };
        var readyLimits = new List<string> { "僅計 ReadyThread 事件；CSwitch 也可提供部分 Ready 區間。" };
        var memoryLimits = new List<string> { "快照之間不插值。" };
        var diskLimits = new List<string> { "配對區間不代表完整的硬體佇列或忙碌時間。" };
        var networkLimits = new List<string> { "可能包含 loopback；重傳事件數不等於封包重傳率。" };
        var faultLimits = new List<string> { "來源以 fault 執行緒識別；程序映射另有未解析品質計數。沒有事件不代表沒有 hard fault。" };
        if (loss)
        {
            const string message = "追蹤記錄有事件或緩衝區遺失。";
            cpuLimits.Add(message); readyLimits.Add(message); memoryLimits.Add(message);
            diskLimits.Add(message); networkLimits.Add(message); faultLimits.Add(message);
        }
        bool cpuMismatch = cpu.MismatchedSwitches > 0 || cpu.OutOfOrderEvents > 0;
        bool readyMissing = cpu.MissingReadyTransitions > 0 || cpu.IncompleteReadyIntervals > 0 || cpu.OutOfOrderEvents > 0;
        bool memoryMissingSize = pageSizeBytes == 0 && memory.Snapshots.Count > 0;
        bool diskMissing = disk.MissingDiskNumberCount > 0 || disk.MissingTransferSizeCount > 0 ||
            disk.InvalidDurationCount > 0 || disk.UnmatchedInitializations > 0 || disk.UnmatchedCompletions > 0;
        bool networkMissing = network.MissingSizeEvents > 0 || network.MissingProcessEvents > 0;
        bool faultMissing = faults.MissingLatencyCount > 0 || faults.InvalidLatencyCount > 0;
        if (cpuMismatch) cpuLimits.Add("排程事件倒序或切換不一致。");
        if (readyMissing) readyLimits.Add("部分 Ready 轉換缺失或區間未完成。");
        if (memoryMissingSize) memoryLimits.Add("缺少分頁大小，無法換算快照。");
        if (diskMissing) diskLimits.Add("部分磁碟欄位、延遲或 Init/Complete 配對缺失。");
        if (networkMissing) networkLimits.Add("部分網路傳輸缺少大小或程序識別碼。");
        if (faultMissing) faultLimits.Add("部分 hard fault 缺少有效延遲。");
        return new(
            new(cpu.SwitchEvents, loss || cpuMismatch, cpuLimits),
            new(cpu.ReadyEvents, loss || readyMissing, readyLimits),
            new(memory.Snapshots.Count, loss || memoryMissingSize, memoryLimits),
            new(disk.CompletionCount, loss || diskMissing, diskLimits),
            new(network.TransferEvents, loss || networkMissing, networkLimits),
            new(faults.EventCount, loss || faultMissing, faultLimits));
    }
}
