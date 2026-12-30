using System.Globalization;
using System.Numerics;

namespace QSoft.ETW;

/// <summary>
/// 以 Microsoft-Windows-DxgKrnl 事件重建的 GPU 資料（<see cref="EtlFileReaderGpuExtensions.UseGpuData"/>）。
/// 其中 <see cref="DmaPackets"/> 的語意對應 TraceProcessor 的 <c>UseDirectXData().DmaPackets</c>；
/// 其餘清單（Adapter / Node / Segment / 記憶體用量 / 效能資料 / 硬體執行區間）是 TraceProcessor 沒有提供的資料。
/// </summary>
public interface IGpuDataSource
{
    IReadOnlyList<GpuAdapterRecord> Adapters { get; }
    IReadOnlyList<GpuNodeRecord> Nodes { get; }
    IReadOnlyList<GpuSegmentRecord> Segments { get; }

    /// <summary>依 <see cref="GpuDmaPacket.SoftwareSubmitTime"/> 排序；時間相同者再依 HardwareSubmitTime、SubmissionId。</summary>
    IReadOnlyList<GpuDmaPacket> DmaPackets { get; }

    /// <summary>所有 DMA buffer 的硬體執行區間（含 preemption、沒有 Queue packet 的 Render buffer、追蹤結束時尚未完成者），依送出時間排序。</summary>
    IReadOnlyList<GpuEngineExecution> EngineExecutions { get; }

    IReadOnlyList<GpuSegmentResidencySample> SegmentResidencySamples { get; }
    IReadOnlyList<GpuProcessMemoryUsageChange> ProcessMemoryUsageChanges { get; }
    IReadOnlyList<GpuPerformanceSample> PerformanceSamples { get; }

    /// <summary>無法對應到 Context 或其 Device（因此也沒有 Adapter / Node）而被略過的 DMA submit 數量；正常情況應為 0。</summary>
    int UnresolvedDmaSubmitCount { get; }

    DateTime? TraceStartTime { get; }
    DateTime? TraceEndTime { get; }

    /// <summary>
    /// 計算每個 Node(Engine) 在 [<paramref name="windowStart"/>, <paramref name="windowEnd"/>) 的使用率：
    /// 以 <see cref="EngineExecutions"/> 的 [送出, 完成中斷] 區間，同一 Node 重疊者只算一次。
    /// </summary>
    IReadOnlyList<GpuEngineUtilization> GetEngineUtilization(DateTime windowStart, DateTime windowEnd);
}

public static class EtlFileReaderGpuExtensions
{
    /// <summary>
    /// 解析 Microsoft-Windows-DxgKrnl 事件，重建 GPU 的 Adapter / Node(Engine) / 記憶體區段、DMA packet、Engine 使用率、
    /// GPU 記憶體用量與效能資料。需要用 <c>TraceSessionBuilder.WithGpuMonitoring()</c>（或同等的 Keyword 與 rundown）擷取。
    /// </summary>
    public static IPendingResult<IGpuDataSource> UseGpuData(this EtlFileReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var collector = new GpuDataSourceCollector();
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class GpuDataSourceCollector : IEtlReaderPlugin, IGpuDataSource, IPendingResult<IGpuDataSource>
{
    private const ushort EventCreateAdapter = 24;
    private const ushort EventDestroyAdapter = 25;
    private const ushort EventReportAdapter = 26;
    private const ushort EventDestroyDevice = 28;
    private const ushort EventReportDevice = 29;
    private const ushort EventDestroyContext = 31;

    private const uint DmaPacketClientRender = 0;
    private const uint DmaPacketClientPaging = 1;
    private const uint DmaPacketSystemPaging = 2;
    private const uint DmaPacketSystemPreemption = 3;
    private const uint QueuePacketMmioFlip = 3;

    private readonly record struct DmaSubmit(
        long Raw, int Seq, DateTime Time, ulong HContext, uint PacketType, ulong SubmissionId, uint QueueSubmitSequence);

    private readonly record struct DmaIsr(
        long Raw, int Seq, DateTime Time, ulong HContext, ulong CompletionId, uint InterruptType);

    private readonly record struct QueueSubmit(
        long Raw, int Seq, DateTime Time, ulong HContext, uint PacketType, uint SubmitSequence, bool Present,
        uint ProcessId, uint ThreadId);

    // 同一時間戳記時的套用順序即宣告順序：行程 → 裝置建立 → 裝置刪除 → Context 建立 → Context 刪除 → 關聯，之後才處理 DMA submit。
    private enum LifetimeKind : byte
    {
        DxgProcess,
        DeviceCreate,
        DeviceDestroy,
        ContextCreate,
        ContextDestroy,
        Associate,
    }

    private readonly record struct Lifetime(
        long Raw, int Seq, LifetimeKind Kind, ulong A, ulong B, ulong C, ulong D, uint NodeOrdinal, uint EngineAffinity,
        int AdapterId = 0, long AdapterSequence = 0);

    // Adapter 物件：同一個指標被 DestroyAdapter 刪除後再次註冊，會成為新的物件（新的 AdapterId）。Sequence 用來判斷它之後是否還有 Create / Report / Destroy 事件。
    private sealed record AdapterObject(int Id, long Sequence);

    private static readonly AdapterObject NoAdapter = new(0, 0);

    private readonly record struct AdapterRaw(
        ulong Address, long Luid, uint VendorId, uint DeviceId, uint SubVendorId, uint SubSystemId, uint RevisionId,
        uint BusType);

    private readonly record struct NodeRaw(uint EngineType, string FriendlyName);

    private readonly record struct SegmentRaw(
        ulong BaseAddress, ulong CpuTranslatedAddress, ulong Size, uint NumberOfBanks, uint Flags, ulong CommitLimit,
        ulong SystemMemoryEndAddress, byte Group);

    private readonly record struct ResidencyRaw(long Raw, int Seq, DateTime Time, ulong Adapter, uint SegmentId, ulong Bytes);

    private readonly record struct UsageRaw(
        long Raw, int Seq, DateTime Time, ulong Adapter, uint ProcessId, ushort PhysicalAdapterIndex, byte Group,
        ulong NewUsage, ulong OldUsage);

    private readonly record struct PerfRaw(
        long Raw, int Seq, DateTime Time, long Luid, uint PhysicalAdapterIndex, ulong MemoryFrequency, ulong Power,
        ulong Temperature, ulong FanRpm, uint EngineOrdinal, ulong EngineFrequency, uint EngineVoltage,
        ulong EngineMaxTransitionLatency, ulong DdiQueryElapsedTimeMs);

    private readonly record struct ContextInfo(
        ulong AdapterAddress, int AdapterId, long AdapterSequence, uint NodeOrdinal, uint EngineAffinity, uint ProcessId, bool HasProcess);

    private readonly record struct DeviceInfo(ulong AdapterAddress, int AdapterId, long AdapterSequence, uint ProcessId, bool HasProcess);

    private readonly List<DmaSubmit> _submits = [];
    private readonly List<DmaIsr> _isrs = [];
    private readonly List<QueueSubmit> _queues = [];
    private readonly List<Lifetime> _lifetimes = [];
    private readonly Dictionary<ulong, AdapterRaw> _adapterRaws = [];
    // AdapterId 只分配給「會註冊 Adapter 的事件」中出現的 Adapter（與 TraceProcessor 相同），依事件的時間順序；
    // 只出現在其他事件（Node / Segment）的 Adapter 於 BuildAdapters 時另外接在後面編號。
    // _adapterIds 記錄每個指標「最新一個」Adapter 物件的編號，供 Node / Segment / 記憶體 / 效能資料使用；DMA packet 則使用 Device 建立當下所取得的物件。
    private readonly Dictionary<ulong, int> _adapterIds = [];
    private readonly Dictionary<ulong, AdapterObject> _liveAdapters = [];
    private readonly Dictionary<ulong, AdapterObject> _deviceAdapters = [];
    private readonly Dictionary<ulong, long> _lastAdapterReport = [];
    private readonly List<ulong> _unregisteredAdapters = [];
    private readonly Dictionary<ulong, uint> _adapterLinks = [];
    private int _adapterCounter;
    private long _adapterSequence;
    private readonly Dictionary<(ulong Adapter, uint Node), NodeRaw> _nodeRaws = [];
    private readonly List<(ulong Adapter, uint Node)> _nodeOrder = [];
    private readonly Dictionary<(ulong Adapter, uint Segment), SegmentRaw> _segmentRaws = [];
    private readonly List<(ulong Adapter, uint Segment)> _segmentOrder = [];
    private readonly List<ResidencyRaw> _residencies = [];
    private readonly List<UsageRaw> _usages = [];
    private readonly List<PerfRaw> _perfs = [];
    private readonly List<SystemConfigPnPEventInfo> _pnpDevices = [];

    private readonly List<GpuAdapterRecord> _adapters = [];
    private readonly List<GpuNodeRecord> _nodes = [];
    private readonly List<GpuSegmentRecord> _segments = [];
    private readonly List<GpuDmaPacket> _dmaPackets = [];
    private readonly List<GpuEngineExecution> _executions = [];
    private readonly List<GpuSegmentResidencySample> _residencySamples = [];
    private readonly List<GpuProcessMemoryUsageChange> _usageChanges = [];
    private readonly List<GpuPerformanceSample> _perfSamples = [];

    private Dictionary<(int Adapter, uint Node), (DateTime Start, DateTime End)[]>? _busyIntervals;
    private DateTime _lastTime;
    private int _sequence;
    private bool _completed;

    public IReadOnlyList<GpuAdapterRecord> Adapters => _adapters;
    public IReadOnlyList<GpuNodeRecord> Nodes => _nodes;
    public IReadOnlyList<GpuSegmentRecord> Segments => _segments;
    public IReadOnlyList<GpuDmaPacket> DmaPackets => _dmaPackets;
    public IReadOnlyList<GpuEngineExecution> EngineExecutions => _executions;
    public IReadOnlyList<GpuSegmentResidencySample> SegmentResidencySamples => _residencySamples;
    public IReadOnlyList<GpuProcessMemoryUsageChange> ProcessMemoryUsageChanges => _usageChanges;
    public IReadOnlyList<GpuPerformanceSample> PerformanceSamples => _perfSamples;
    public int UnresolvedDmaSubmitCount { get; private set; }
    public DateTime? TraceStartTime { get; private set; }
    public DateTime? TraceEndTime { get; private set; }

    public IGpuDataSource Result =>
        _completed ? this : throw new InvalidOperationException("尚未呼叫 ProcessFile()，無法取得 UseGpuData() 的解析結果。");

    public void Attach(EtlFileReader reader)
    {
        Reset();
        reader.GpuEvent += OnGpuEvent;
        reader.SystemConfigPnP += OnSystemConfigPnP;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.GpuEvent -= OnGpuEvent;
        reader.SystemConfigPnP -= OnSystemConfigPnP;
    }

    private void Reset()
    {
        _submits.Clear();
        _isrs.Clear();
        _queues.Clear();
        _lifetimes.Clear();
        _adapterRaws.Clear();
        _adapterIds.Clear();
        _liveAdapters.Clear();
        _deviceAdapters.Clear();
        _lastAdapterReport.Clear();
        _unregisteredAdapters.Clear();
        _adapterLinks.Clear();
        _adapterCounter = 0;
        _adapterSequence = 0;
        _nodeRaws.Clear();
        _nodeOrder.Clear();
        _segmentRaws.Clear();
        _segmentOrder.Clear();
        _residencies.Clear();
        _usages.Clear();
        _perfs.Clear();
        _pnpDevices.Clear();
        _adapters.Clear();
        _nodes.Clear();
        _segments.Clear();
        _dmaPackets.Clear();
        _executions.Clear();
        _residencySamples.Clear();
        _usageChanges.Clear();
        _perfSamples.Clear();
        _busyIntervals = null;
        _lastTime = default;
        _sequence = 0;
        UnresolvedDmaSubmitCount = 0;
        TraceStartTime = null;
        TraceEndTime = null;
        _completed = false;
    }

    private void OnSystemConfigPnP(in SystemConfigPnPEventInfo data)
    {
        if (data.DeviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) ||
            data.DeviceId.StartsWith("ROOT\\BASICRENDER", StringComparison.OrdinalIgnoreCase))
        {
            _pnpDevices.Add(data);
        }
    }

    private void OnGpuEvent(IGpuEvent e)
    {
        GpuEventHeader h = e.Header;
        if (h.Timestamp > _lastTime)
        {
            _lastTime = h.Timestamp;
        }

        switch (e)
        {
            case GpuAdapterPointerEvent x when x.Adapter != 0:
                RegisterAdapter(x.Adapter);
                if (h.EventId is EventCreateAdapter or EventReportAdapter or EventDestroyAdapter)
                    _lastAdapterReport[x.Adapter] = _adapterSequence;
                if (h.EventId == EventDestroyAdapter) _liveAdapters.Remove(x.Adapter);
                break;
            case GpuDmaSubmitEvent x:
                _submits.Add(new DmaSubmit(h.RawTimestamp, _sequence++, h.Timestamp, x.Context, x.PacketType, x.SubmissionId, x.QueueSequence));
                break;
            case GpuDmaIsrEvent x:
                _isrs.Add(new DmaIsr(h.RawTimestamp, _sequence++, h.Timestamp, x.Context, x.CompletionId, x.InterruptType));
                break;
            case GpuQueueSubmitEvent x:
                _queues.Add(new QueueSubmit(h.RawTimestamp, _sequence++, h.Timestamp, x.Context, x.PacketType, x.SubmitSequence, x.Present, h.ProcessId, h.ThreadId));
                break;
            case GpuDeviceEvent x:
                CollectDevice(x);
                break;
            case GpuContextEvent x:
                _lifetimes.Add(new Lifetime(h.RawTimestamp, _sequence++, h.EventId == EventDestroyContext ? LifetimeKind.ContextDestroy : LifetimeKind.ContextCreate,
                    x.Device, x.Context, x.ContextHandle, 0, x.NodeOrdinal, x.EngineAffinity));
                break;
            case GpuAssociateEvent x:
                _lifetimes.Add(new Lifetime(h.RawTimestamp, _sequence++, LifetimeKind.Associate, x.DxgObject, x.SchedulerObject, x.KmdHandle, x.OsHandle, 0, 0));
                break;
            case GpuProcessEvent x:
                _lifetimes.Add(new Lifetime(h.RawTimestamp, _sequence++, LifetimeKind.DxgProcess, x.DxgProcess, x.ProcessId, 0, 0, 0, 0));
                break;
            case GpuAdapterEvent x when x.Adapter != 0:
                RegisterAdapter(x.Adapter);
                _adapterLinks.TryAdd(x.Adapter, x.NumberOfLinksInChain);
                _adapterRaws.TryAdd(x.Adapter, new AdapterRaw(x.Adapter, x.Luid, x.VendorId, x.DeviceId, x.SubVendorId, x.SubSystemId, x.RevisionId, x.BusType));
                break;
            case GpuNodeEvent x when x.Adapter != 0:
                NoteUnregisteredAdapter(x.Adapter);
                if (_nodeRaws.TryAdd((x.Adapter, x.NodeOrdinal), new NodeRaw(x.EngineType, x.FriendlyName)))
                    _nodeOrder.Add((x.Adapter, x.NodeOrdinal));
                break;
            case GpuSegmentEvent x when x.Adapter != 0:
                NoteUnregisteredAdapter(x.Adapter);
                if (_segmentRaws.TryAdd((x.Adapter, x.SegmentId), new SegmentRaw(x.BaseAddress, x.CpuTranslatedAddress, x.Size, x.NumberOfBanks, x.Flags, x.CommitLimit, x.SystemMemoryEndAddress, x.Group)))
                    _segmentOrder.Add((x.Adapter, x.SegmentId));
                break;
            case GpuResidencyEvent x:
                _residencies.Add(new ResidencyRaw(h.RawTimestamp, _sequence++, h.Timestamp, x.Adapter, x.SegmentId, x.Bytes));
                break;
            case GpuUsageEvent x:
                _usages.Add(new UsageRaw(h.RawTimestamp, _sequence++, h.Timestamp, x.Adapter, x.ProcessId, x.PhysicalAdapterIndex, x.Group, x.NewUsage, x.OldUsage));
                break;
            case GpuPerformanceEvent x:
                _perfs.Add(new PerfRaw(h.RawTimestamp, _sequence++, h.Timestamp, x.Luid, x.PhysicalAdapterIndex, x.MemoryFrequency, x.Power,
                    x.Temperature, x.FanRpm, x.EngineOrdinal, x.EngineFrequency, x.EngineVoltage, x.EngineLatency, x.DdiElapsed));
                break;
        }
    }

    private AdapterObject RegisterAdapter(ulong address)
    {
        long sequence = ++_adapterSequence;
        if (!_liveAdapters.TryGetValue(address, out AdapterObject? adapter))
        {
            adapter = new AdapterObject(++_adapterCounter, sequence);
            _liveAdapters.Add(address, adapter);
            _adapterIds[address] = adapter.Id;
        }

        return adapter;
    }

    private void NoteUnregisteredAdapter(ulong address)
    {
        if (address != 0 && !_adapterIds.ContainsKey(address) && !_unregisteredAdapters.Contains(address))
        {
            _unregisteredAdapters.Add(address);
        }
    }

    private void CollectDevice(GpuDeviceEvent e)
    {
        GpuEventHeader h = e.Header;
        LifetimeKind kind = h.EventId == EventDestroyDevice ? LifetimeKind.DeviceDestroy : LifetimeKind.DeviceCreate;
        // ReportDevice only registers an adapter the first time this device is seen.
        AdapterObject adapterObject;
        if (h.EventId == EventReportDevice && _deviceAdapters.TryGetValue(e.Device, out AdapterObject? known))
        {
            adapterObject = _liveAdapters.GetValueOrDefault(e.Adapter) ?? known;
            _deviceAdapters[e.Device] = adapterObject;
        }
        else
        {
            adapterObject = e.Adapter != 0 ? RegisterAdapter(e.Adapter) : NoAdapter;
            if (kind == LifetimeKind.DeviceCreate) _deviceAdapters[e.Device] = adapterObject;
            else _deviceAdapters.Remove(e.Device);
        }
        _lifetimes.Add(new Lifetime(h.RawTimestamp, _sequence++, kind, e.Device, e.Adapter, e.Process, e.DxgProcess,
            0, 0, adapterObject.Id, adapterObject.Sequence));
    }

    public void Complete(EtlReadResult result)
    {
        TraceStartTime = result.TraceStartTime;
        TraceEndTime = result.TraceEndTime;

        Dictionary<ulong, int> adapterIds = BuildAdapters();
        BuildNodes(adapterIds);
        BuildSegments(adapterIds);
        BuildDmaPackets(adapterIds);
        BuildMemoryAndPerformance(adapterIds);

        _completed = true;
    }

    private Dictionary<ulong, int> BuildAdapters()
    {
        foreach (ulong address in _unregisteredAdapters)
        {
            if (!_adapterIds.ContainsKey(address))
            {
                _adapterIds.Add(address, ++_adapterCounter);
            }
        }

        List<ulong> addresses = [.. _adapterIds.OrderBy(pair => pair.Value).Select(pair => pair.Key)];
        HashSet<string> usedInstanceIds = new(StringComparer.OrdinalIgnoreCase);

        foreach (ulong address in addresses)
        {
            int adapterId = _adapterIds[address];
            AdapterRaw raw = _adapterRaws.TryGetValue(address, out AdapterRaw found)
                ? found
                : new AdapterRaw(address, 0, 0, 0, 0, 0, 0, 0);
            SystemConfigPnPEventInfo? pnp = FindPnPDevice(in raw, usedInstanceIds);
            string? name = null;
            if (pnp is { } device)
            {
                usedInstanceIds.Add(device.DeviceId);
                name = !string.IsNullOrWhiteSpace(device.FriendlyName) ? device.FriendlyName : device.DeviceDescription;
            }

            _adapters.Add(new GpuAdapterRecord
            {
                AdapterId = adapterId,
                AdapterAddress = address,
                Luid = raw.Luid,
                VendorId = raw.VendorId,
                DeviceId = raw.DeviceId,
                SubVendorId = raw.SubVendorId,
                SubSystemId = raw.SubSystemId,
                RevisionId = raw.RevisionId,
                BusType = raw.BusType,
                Name = string.IsNullOrEmpty(name) ? null : name,
                DeviceInstanceId = pnp?.DeviceId,
            });
        }

        return _adapterIds;
    }

    private SystemConfigPnPEventInfo? FindPnPDevice(in AdapterRaw adapter, HashSet<string> usedInstanceIds)
    {
        if (adapter.BusType == 3)
        {
            foreach (SystemConfigPnPEventInfo device in _pnpDevices)
            {
                if (adapter.VendorId == 0x1414 &&
                    device.DeviceId.StartsWith("ROOT\\BASICRENDER", StringComparison.OrdinalIgnoreCase) &&
                    !usedInstanceIds.Contains(device.DeviceId))
                {
                    return device;
                }
            }

            return null;
        }

        if (adapter.BusType != 1 || adapter.VendorId == 0)
        {
            return null;
        }

        SystemConfigPnPEventInfo? firstMatch = null;
        foreach (SystemConfigPnPEventInfo device in _pnpDevices)
        {
            if (!TryGetHex(device.DeviceId, "VEN_", 4, out uint vendor) ||
                !TryGetHex(device.DeviceId, "DEV_", 4, out uint deviceId) ||
                vendor != adapter.VendorId ||
                deviceId != adapter.DeviceId)
            {
                continue;
            }

            if (TryGetHex(device.DeviceId, "SUBSYS_", 8, out uint subsystem) &&
                subsystem != ((adapter.SubSystemId << 16) | adapter.SubVendorId))
            {
                continue;
            }

            if (TryGetHex(device.DeviceId, "REV_", 2, out uint revision) && revision != adapter.RevisionId)
            {
                continue;
            }

            if (!usedInstanceIds.Contains(device.DeviceId))
            {
                return device;
            }

            firstMatch ??= device;
        }

        return firstMatch;
    }

    private static bool TryGetHex(string text, string tag, int digits, out uint value)
    {
        value = 0;
        int index = text.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return false;
        }

        index += tag.Length;
        return index + digits <= text.Length &&
               uint.TryParse(text.AsSpan(index, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private void BuildNodes(Dictionary<ulong, int> adapterIds)
    {
        Dictionary<(int Adapter, uint Type), int> typeCounters = [];
        foreach ((ulong adapter, uint nodeOrdinal) in _nodeOrder
                     .OrderBy(key => adapterIds[key.Adapter])
                     .ThenBy(key => key.Node))
        {
            NodeRaw raw = _nodeRaws[(adapter, nodeOrdinal)];
            int adapterId = adapterIds[adapter];
            typeCounters.TryGetValue((adapterId, raw.EngineType), out int index);
            typeCounters[(adapterId, raw.EngineType)] = index + 1;

            _nodes.Add(new GpuNodeRecord
            {
                AdapterId = adapterId,
                NodeOrdinal = nodeOrdinal,
                EngineType = (GpuEngineType)raw.EngineType,
                FriendlyName = raw.FriendlyName,
                DisplayName = $"{GetEngineTypeLabel(raw.EngineType)} {index}",
            });
        }
    }

    private static string GetEngineTypeLabel(uint engineType) => engineType switch
    {
        0 => "Other",
        1 => "3D",
        2 => "Video Decode",
        3 => "Video Encode",
        4 => "Video Processing",
        5 => "Scene Assembly",
        6 => "Copy",
        7 => "Overlay",
        8 => "Crypto",
        _ => $"Engine({engineType})",
    };

    private void BuildSegments(Dictionary<ulong, int> adapterIds)
    {
        foreach ((ulong adapter, uint segmentId) in _segmentOrder
                     .OrderBy(key => adapterIds[key.Adapter])
                     .ThenBy(key => key.Segment))
        {
            SegmentRaw raw = _segmentRaws[(adapter, segmentId)];
            _segments.Add(new GpuSegmentRecord
            {
                AdapterId = adapterIds[adapter],
                SegmentId = segmentId,
                Size = raw.Size,
                CommitLimit = raw.CommitLimit,
                RawFlags = raw.Flags,
                Group = (GpuMemorySegmentGroup)raw.Group,
                BaseAddress = raw.BaseAddress,
                CpuTranslatedAddress = raw.CpuTranslatedAddress,
                NumberOfBanks = raw.NumberOfBanks,
                SystemMemoryEndAddress = raw.SystemMemoryEndAddress,
            });
        }
    }

    private static int CompareByTime(long leftRaw, int leftSeq, long rightRaw, int rightSeq) =>
        leftRaw != rightRaw ? leftRaw.CompareTo(rightRaw) : leftSeq.CompareTo(rightSeq);

    private int GetAdapterId(Dictionary<ulong, int> adapterIds, ulong address) =>
        adapterIds.TryGetValue(address, out int id) ? id : 0;

    private void BuildDmaPackets(Dictionary<ulong, int> adapterIds)
    {
        _submits.Sort((a, b) => CompareByTime(a.Raw, a.Seq, b.Raw, b.Seq));
        _isrs.Sort((a, b) => CompareByTime(a.Raw, a.Seq, b.Raw, b.Seq));
        _queues.Sort((a, b) => CompareByTime(a.Raw, a.Seq, b.Raw, b.Seq));
        _lifetimes.Sort((a, b) =>
        {
            if (a.Raw != b.Raw)
            {
                return a.Raw.CompareTo(b.Raw);
            }

            return a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Seq.CompareTo(b.Seq);
        });

        ContextInfo?[] contexts = ResolveContexts();

        // 一個 (Context, SubmissionId) 可能有多筆完成中斷（重新送出、被搜佔後再完成）：每筆 DMA submit 取「它之後的第一筆」。
        Dictionary<(ulong HContext, ulong Id), List<int>> isrByKey = [];
        for (int i = 0; i < _isrs.Count; i++)
        {
            var key = (_isrs[i].HContext, _isrs[i].CompletionId);
            if (!isrByKey.TryGetValue(key, out List<int>? isrIndexes))
            {
                isrByKey.Add(key, isrIndexes = []);
            }

            isrIndexes.Add(i);
        }

        Dictionary<(ulong HContext, uint Sequence), int> latestQueue = [];
        int queueCursor = 0;
        List<PacketCandidate> candidates = [];

        for (int i = 0; i < _submits.Count; i++)
        {
            DmaSubmit submit = _submits[i];
            while (queueCursor < _queues.Count && _queues[queueCursor].Raw <= submit.Raw)
            {
                QueueSubmit queued = _queues[queueCursor];
                latestQueue[(queued.HContext, queued.SubmitSequence)] = queueCursor;
                queueCursor++;
            }

            // Context 所屬的 Device 也要找得到（AdapterAddress 不為 0），否則 TraceProcessor 不會產生 packet。
            if (contexts[i] is not { AdapterAddress: not 0 } context)
            {
                UnresolvedDmaSubmitCount++;
                continue;
            }

            int isrIndex = -1;
            if (isrByKey.TryGetValue((submit.HContext, submit.SubmissionId), out List<int>? sameKeyIsrs))
            {
                foreach (int candidateIsr in sameKeyIsrs)
                {
                    if (_isrs[candidateIsr].Raw >= submit.Raw)
                    {
                        isrIndex = candidateIsr;
                        break;
                    }
                }
            }

            int adapterId = context.AdapterId;
            _executions.Add(new GpuEngineExecution
            {
                AdapterId = adapterId,
                NodeOrdinal = context.NodeOrdinal,
                EngineAffinity = context.EngineAffinity,
                ContextHandle = submit.HContext,
                ProcessId = context.HasProcess ? context.ProcessId : null,
                PacketType = (GpuHardwarePacketType)submit.PacketType,
                SubmissionId = submit.SubmissionId,
                SubmitTime = submit.Time,
                CompleteTime = isrIndex >= 0 ? _isrs[isrIndex].Time : null,
                InterruptType = isrIndex >= 0 ? (GpuDmaInterruptType)_isrs[isrIndex].InterruptType : null,
            });

            // 以下是 TraceProcessor 產生 DmaPacket 的條件（以合成 DxgKrnl 事件逐項驗證過）：
            // 已收到完成中斷；Adapter 在 Device 建立之後必須還有 CreateAdapter / DestroyAdapter / ReportAdapter 事件；Engine 編號不能超過 Adapter 的連結數；
            // Render DMA buffer 必須有先前的 Queue packet（同 Context、同 SubmitSequence，取最後一筆），其他種類則不需要。
            if (isrIndex < 0 ||
                !_lastAdapterReport.TryGetValue(context.AdapterAddress, out long lastReport) ||
                lastReport < context.AdapterSequence)
            {
                continue;
            }

            uint engineId = GetEngineId(context.EngineAffinity);
            if (engineId > Math.Max(1u, _adapterLinks.GetValueOrDefault(context.AdapterAddress)))
            {
                continue;
            }

            int queueIndex = -1;
            if (submit.PacketType == DmaPacketClientRender &&
                !latestQueue.TryGetValue((submit.HContext, submit.QueueSubmitSequence), out queueIndex))
            {
                continue;
            }

            candidates.Add(new PacketCandidate(adapterId, context, engineId, submit, queueIndex, _isrs[isrIndex]));
        }

        // candidates 已依 DmaSubmit(HardwareSubmit) 時間排序；同一 Node/Engine 上，前一個 DMA buffer 完成之前不會開始執行下一個。
        Dictionary<(int Adapter, uint Node, uint Engine), (long Raw, DateTime Time)> previousComplete = [];
        List<(long SoftwareRaw, long HardwareRaw, ulong SubmissionId, GpuDmaPacket Packet)> built = new(candidates.Count);
        foreach (PacketCandidate candidate in candidates)
        {
            DmaSubmit submit = candidate.Submit;
            var chain = (candidate.AdapterId, candidate.Context.NodeOrdinal, candidate.EngineId);
            DateTime executionStart = submit.Time;
            if (previousComplete.TryGetValue(chain, out (long Raw, DateTime Time) previous) && previous.Raw > submit.Raw)
            {
                executionStart = previous.Time;
            }

            previousComplete[chain] = (candidate.Isr.Raw, candidate.Isr.Time);

            // 系統 preemption 的 DMA buffer 仍然佔用 Engine（會延後其後 packet 的 ExecutionStart），但不列為 packet。
            if (submit.PacketType == DmaPacketSystemPreemption)
            {
                continue;
            }

            QueueSubmit? queue = candidate.QueueIndex >= 0 ? _queues[candidate.QueueIndex] : null;
            built.Add((queue?.Raw ?? submit.Raw, submit.Raw, submit.SubmissionId, new GpuDmaPacket
            {
                AdapterId = candidate.AdapterId,
                NodeId = checked((int)candidate.Context.NodeOrdinal + 1),
                NodeEngineId = (int)candidate.EngineId,
                Type = GetPacketType(submit.PacketType, queue),
                HardwarePacketType = (GpuHardwarePacketType)submit.PacketType,
                SoftwareSubmitTime = queue?.Time ?? submit.Time,
                HardwareSubmitTime = submit.Time,
                ExecutionStartTime = executionStart,
                ExecutionCompleteTime = candidate.Isr.Time,
                SubmittingProcessId = queue?.ProcessId,
                SubmittingThreadId = queue?.ThreadId,
                NodeOrdinal = candidate.Context.NodeOrdinal,
                EngineAffinity = candidate.Context.EngineAffinity,
                ContextHandle = submit.HContext,
                SubmissionId = submit.SubmissionId,
                SubmitSequence = submit.QueueSubmitSequence,
                QueuePacketType = queue is { } queued ? (GpuQueuePacketType)queued.PacketType : null,
                IsPresent = queue?.Present ?? false,
                InterruptType = (GpuDmaInterruptType)candidate.Isr.InterruptType,
            }));
        }

        // 排序鍵：SoftwareSubmit、HardwareSubmit（原始時間戳）、SubmissionId；一個 Queue packet 可能拆成多個 DMA buffer，後兩個鍵讓順序穩定。
        built.Sort(static (a, b) =>
        {
            int result = a.SoftwareRaw.CompareTo(b.SoftwareRaw);
            if (result != 0)
            {
                return result;
            }

            result = a.HardwareRaw.CompareTo(b.HardwareRaw);
            return result != 0 ? result : a.SubmissionId.CompareTo(b.SubmissionId);
        });

        foreach (var item in built)
        {
            _dmaPackets.Add(item.Packet);
        }
    }

    /// <summary>
    /// Render DMA buffer：是 Present 才算 BitBlit，但 MMIO flip 的 Queue packet 是 Flip；Paging 為 MemoryTransfer；
    /// 其他 DMA buffer 種類 TraceProcessor 讀取 Type 時會丟出例外，這裡以 <see cref="GpuDmaPacketType.Unknown"/> 表示。
    /// </summary>
    private static GpuDmaPacketType GetPacketType(uint dmaPacketType, QueueSubmit? queue) => dmaPacketType switch
    {
        DmaPacketClientRender => queue is { Present: true } present
            ? (present.PacketType == QueuePacketMmioFlip ? GpuDmaPacketType.Flip : GpuDmaPacketType.BitBlit)
            : GpuDmaPacketType.Render,
        DmaPacketClientPaging or DmaPacketSystemPaging => GpuDmaPacketType.MemoryTransfer,
        _ => GpuDmaPacketType.Unknown,
    };

    /// <summary>Engine 編號：EngineAffinity（連結位元遮罩）最高的位元位置加 1；0 視為 1。</summary>
    private static uint GetEngineId(uint engineAffinity) =>
        engineAffinity == 0 ? 1u : (uint)(32 - BitOperations.LeadingZeroCount(engineAffinity));

    private readonly record struct PacketCandidate(
        int AdapterId, ContextInfo Context, uint EngineId, DmaSubmit Submit, int QueueIndex, DmaIsr Isr);

    /// <summary>
    /// 依時間順序重播 Process / Device / Context 的建立與刪除，回傳每一筆 DMA submit 送出當下的 Context 資訊。
    /// 送出當下找不到的 Context（例如 rundown 比事件晚到）改用該 Context 曾經出現過的資訊。
    /// </summary>
    private ContextInfo?[] ResolveContexts()
    {
        Dictionary<ulong, uint> dxgProcesses = [];
        Dictionary<ulong, DeviceInfo> devices = [];
        Dictionary<ulong, ContextInfo> live = [];
        Dictionary<ulong, ContextInfo> everSeen = [];
        ContextInfo?[] resolved = new ContextInfo?[_submits.Count];
        int cursor = 0;

        for (int i = 0; i < _submits.Count; i++)
        {
            long time = _submits[i].Raw;
            while (cursor < _lifetimes.Count && _lifetimes[cursor].Raw <= time)
            {
                ApplyLifetime(_lifetimes[cursor], dxgProcesses, devices, live, everSeen);
                cursor++;
            }

            ulong handle = _submits[i].HContext;
            if (live.TryGetValue(handle, out ContextInfo info))
            {
                resolved[i] = info;
            }
            else
            {
                resolved[i] = null;
            }
        }

        // 其餘的 lifetime 事件（晚於最後一筆 submit）也要套用，才能提供 everSeen 的後備資訊。
        while (cursor < _lifetimes.Count)
        {
            ApplyLifetime(_lifetimes[cursor], dxgProcesses, devices, live, everSeen);
            cursor++;
        }

        for (int i = 0; i < resolved.Length; i++)
        {
            if (resolved[i] is null && everSeen.TryGetValue(_submits[i].HContext, out ContextInfo fallback))
            {
                resolved[i] = fallback;
            }
        }

        return resolved;
    }

    private static void ApplyLifetime(
        in Lifetime item,
        Dictionary<ulong, uint> dxgProcesses,
        Dictionary<ulong, DeviceInfo> devices,
        Dictionary<ulong, ContextInfo> live,
        Dictionary<ulong, ContextInfo> everSeen)
    {
        switch (item.Kind)
        {
            case LifetimeKind.DxgProcess:
                dxgProcesses[item.A] = (uint)item.B;
                break;

            case LifetimeKind.DeviceCreate:
                devices[item.A] = dxgProcesses.TryGetValue(item.D, out uint dxgProcessId)
                    ? new DeviceInfo(item.B, item.AdapterId, item.AdapterSequence, dxgProcessId, true)
                    : new DeviceInfo(item.B, item.AdapterId, item.AdapterSequence, (uint)item.C, item.C != 0);
                break;

            case LifetimeKind.DeviceDestroy:
                devices.Remove(item.A);
                break;

            case LifetimeKind.ContextCreate:
            {
                devices.TryGetValue(item.A, out DeviceInfo device);
                var info = new ContextInfo(
                    device.AdapterAddress, device.AdapterId, device.AdapterSequence, item.NodeOrdinal, item.EngineAffinity,
                    device.ProcessId, device.HasProcess);
                BindHandle(live, everSeen, item.B, info);
                BindHandle(live, everSeen, item.C, info);
                break;
            }

            case LifetimeKind.ContextDestroy:
                live.Remove(item.B);
                live.Remove(item.C);
                break;

            case LifetimeKind.Associate:
                if (live.TryGetValue(item.A, out ContextInfo associated))
                {
                    BindHandle(live, everSeen, item.B, associated);
                    BindHandle(live, everSeen, item.C, associated);
                    BindHandle(live, everSeen, item.D, associated);
                }

                break;
        }
    }

    private static void BindHandle(Dictionary<ulong, ContextInfo> live, Dictionary<ulong, ContextInfo> everSeen, ulong handle, ContextInfo info)
    {
        if (handle == 0)
        {
            return;
        }

        live[handle] = info;
        everSeen.TryAdd(handle, info);
    }

    private void BuildMemoryAndPerformance(Dictionary<ulong, int> adapterIds)
    {
        _residencies.Sort((a, b) => CompareByTime(a.Raw, a.Seq, b.Raw, b.Seq));
        foreach (ResidencyRaw item in _residencies)
        {
            _residencySamples.Add(new GpuSegmentResidencySample
            {
                Timestamp = item.Time,
                AdapterId = GetAdapterId(adapterIds, item.Adapter),
                SegmentId = item.SegmentId,
                BytesResident = item.Bytes,
            });
        }

        _usages.Sort((a, b) => CompareByTime(a.Raw, a.Seq, b.Raw, b.Seq));
        foreach (UsageRaw item in _usages)
        {
            _usageChanges.Add(new GpuProcessMemoryUsageChange
            {
                Timestamp = item.Time,
                AdapterId = GetAdapterId(adapterIds, item.Adapter),
                ProcessId = item.ProcessId,
                PhysicalAdapterIndex = item.PhysicalAdapterIndex,
                SegmentGroup = (GpuMemorySegmentGroup)item.Group,
                NewUsageBytes = item.NewUsage,
                OldUsageBytes = item.OldUsage,
            });
        }

        Dictionary<long, int> adapterIdByLuid = [];
        foreach (GpuAdapterRecord adapter in _adapters)
        {
            adapterIdByLuid.TryAdd(adapter.Luid, adapter.AdapterId);
        }

        _perfs.Sort((a, b) => CompareByTime(a.Raw, a.Seq, b.Raw, b.Seq));
        foreach (PerfRaw item in _perfs)
        {
            _perfSamples.Add(new GpuPerformanceSample
            {
                Timestamp = item.Time,
                AdapterId = adapterIdByLuid.TryGetValue(item.Luid, out int adapterId) ? adapterId : 0,
                AdapterLuid = item.Luid,
                PhysicalAdapterIndex = item.PhysicalAdapterIndex,
                GpuMemoryFrequency = item.MemoryFrequency,
                GpuPower = item.Power,
                GpuTemperature = item.Temperature,
                GpuFanRpm = item.FanRpm,
                EngineOrdinal = item.EngineOrdinal,
                EngineFrequency = item.EngineFrequency,
                EngineVoltage = item.EngineVoltage,
                EngineMaxTransitionLatency = item.EngineMaxTransitionLatency,
                DdiQueryElapsedTimeMs = item.DdiQueryElapsedTimeMs,
            });
        }
    }

    public IReadOnlyList<GpuEngineUtilization> GetEngineUtilization(DateTime windowStart, DateTime windowEnd)
    {
        if (!_completed)
        {
            throw new InvalidOperationException("尚未呼叫 ProcessFile()，無法計算 GPU Engine 使用率。");
        }

        if (windowEnd <= windowStart)
        {
            throw new ArgumentException("windowEnd 必須晚於 windowStart。", nameof(windowEnd));
        }

        _busyIntervals ??= BuildBusyIntervals();
        TimeSpan window = windowEnd - windowStart;
        List<GpuEngineUtilization> result = new(_nodes.Count);
        foreach (GpuNodeRecord node in _nodes)
        {
            TimeSpan busy = _busyIntervals.TryGetValue((node.AdapterId, node.NodeOrdinal), out (DateTime Start, DateTime End)[]? intervals)
                ? SumOverlap(intervals, windowStart, windowEnd)
                : TimeSpan.Zero;
            result.Add(new GpuEngineUtilization
            {
                AdapterId = node.AdapterId,
                NodeOrdinal = node.NodeOrdinal,
                EngineType = node.EngineType,
                DisplayName = node.DisplayName,
                BusyTime = busy,
                WindowDuration = window,
            });
        }

        return result;
    }

    private Dictionary<(int Adapter, uint Node), (DateTime Start, DateTime End)[]> BuildBusyIntervals()
    {
        DateTime fallbackEnd = TraceEndTime ?? _lastTime;
        Dictionary<(int Adapter, uint Node), List<(DateTime Start, DateTime End)>> merged = [];
        foreach (GpuEngineExecution execution in _executions)
        {
            DateTime end = execution.CompleteTime ?? fallbackEnd;
            if (end < execution.SubmitTime)
            {
                end = execution.SubmitTime;
            }

            var key = (execution.AdapterId, execution.NodeOrdinal);
            if (!merged.TryGetValue(key, out List<(DateTime Start, DateTime End)>? list))
            {
                list = [];
                merged.Add(key, list);
            }

            if (list.Count > 0 && execution.SubmitTime <= list[^1].End)
            {
                if (end > list[^1].End)
                {
                    list[^1] = (list[^1].Start, end);
                }
            }
            else
            {
                list.Add((execution.SubmitTime, end));
            }
        }

        return merged.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    private static TimeSpan SumOverlap((DateTime Start, DateTime End)[] intervals, DateTime windowStart, DateTime windowEnd)
    {
        int low = 0;
        int high = intervals.Length;
        while (low < high)
        {
            int mid = low + ((high - low) / 2);
            if (intervals[mid].End > windowStart)
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }

        long ticks = 0;
        for (int i = low; i < intervals.Length && intervals[i].Start < windowEnd; i++)
        {
            DateTime start = intervals[i].Start > windowStart ? intervals[i].Start : windowStart;
            DateTime end = intervals[i].End < windowEnd ? intervals[i].End : windowEnd;
            if (end > start)
            {
                ticks += (end - start).Ticks;
            }
        }

        return TimeSpan.FromTicks(ticks);
    }

}
