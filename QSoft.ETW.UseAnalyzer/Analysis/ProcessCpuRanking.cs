using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

/// <summary>依 PID 分組的已觀察排程時間；名稱僅在視窗有唯一已知程序生命週期時提供。</summary>
internal sealed record ProcessCpuObservation(
    uint ProcessId, string? ImageName, bool AmbiguousLifetime,
    double RunningSeconds, double ReadySeconds, double WaitingSeconds);

internal sealed class ProcessCpuRanking
{
    private readonly ICpuSchedulingDataSource _cpu;
    private readonly Dictionary<uint, ProcessRecord[]> _processes;

    public ProcessCpuRanking(ICpuSchedulingDataSource cpu, IProcessDataSource processes)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(processes);
        _cpu = cpu;
        _processes = processes.Processes.GroupBy(p => p.ProcessId).ToDictionary(g => g.Key, g => g.ToArray());
    }

    /// <summary>依已觀察執行時間排序；未包含 Idle，且不代表系統或其他資源的完整使用量。</summary>
    public IReadOnlyList<ProcessCpuObservation> Rank(int startInclusive, int endExclusive)
    {
        TimeGrid grid = _cpu.Grid;
        ArgumentOutOfRangeException.ThrowIfNegative(startInclusive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(startInclusive, grid.Count);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(endExclusive, startInclusive);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(endExclusive, grid.Count);
        DateTime start = grid.BucketStart(startInclusive);
        DateTime end = endExclusive == grid.Count ? grid.End : grid.BucketStart(endExclusive);
        long startTicks = Ticks(start);
        long endTicks = Ticks(end);
        var result = new List<ProcessCpuObservation>();
        foreach (var (pid, series) in _cpu.Processes)
        {
            if (pid == 0) continue;
            double running = 0, ready = 0, waiting = 0;
            for (int i = startInclusive; i < endExclusive; i++)
            {
                running += series.RunningSeconds[i];
                ready += series.ReadySeconds[i];
                waiting += series.WaitingSeconds[i];
            }
            if (running == 0 && ready == 0 && waiting == 0) continue;

            ProcessRecord[] candidates = _processes.TryGetValue(pid, out ProcessRecord[]? records)
                ? records.Where(p => (p.StartTime is null || ValidateTicks(p.StartTime.Value, grid) < endTicks) &&
                    (p.EndTime is null || ValidateTicks(p.EndTime.Value, grid) > startTicks)).ToArray()
                : [];
            string? name = candidates.Length == 1 && !string.IsNullOrWhiteSpace(candidates[0].ImageFileName)
                ? candidates[0].ImageFileName : null;
            result.Add(new(pid, name, candidates.Length > 1, running, ready, waiting));
        }
        result.Sort((a, b) =>
        {
            int order = b.RunningSeconds.CompareTo(a.RunningSeconds);
            return order != 0 ? order : a.ProcessId.CompareTo(b.ProcessId);
        });
        return result;
    }

    private static long ValidateTicks(DateTime time, TimeGrid grid)
    {
        if (time.Kind != grid.Start.Kind)
            throw new InvalidDataException("程序生命週期與時間格線的時間種類不同。");
        return Ticks(time);
    }

    private static long Ticks(DateTime time) =>
        time.Kind == DateTimeKind.Local ? time.ToUniversalTime().Ticks : time.Ticks;
}
