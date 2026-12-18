namespace QSoft.ETW;

/// <summary>
/// 以 <see cref="EtlFileReader.SubscribeManifestEvents"/> 訂閱的 manifest-based provider 單筆事件，由 <see cref="EtlFileReader.ManifestEvent"/> 提供。
/// <see cref="Fields"/> 的命名規則與 <see cref="UsbEventFields"/> 相同；<see cref="Fields"/> 與 <see cref="Payload"/> 只在回呼期間有效。
/// </summary>
public readonly ref struct ManifestEventInfo
{
    public required DateTime Timestamp { get; init; }

    /// <summary>ETL 原始時間戳，可用於同一份 ETL 內的精確排序。</summary>
    public required long RawTimestamp { get; init; }

    public required Guid ProviderId { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required byte Level { get; init; }
    public required ushort Task { get; init; }
    public required ulong Keyword { get; init; }

    /// <summary>manifest 的 task 顯示名稱（會依系統語系在地化），只適合顯示；判斷事件種類請用 <see cref="EventId"/>。</summary>
    public required string TaskName { get; init; }

    public required string OpcodeName { get; init; }

    /// <summary>為 <see langword="false"/> 代表 manifest 無法解析，或 payload 與 manifest 不符而只解出部分欄位。</summary>
    public required bool IsFullyDecoded { get; init; }

    public required UsbEventFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}
