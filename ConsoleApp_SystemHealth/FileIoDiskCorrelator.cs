using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

internal sealed record FileIoDiskMatch(int DiskIndex, FileIOEventInfo FileIo, string MatchType, double TimeDeltaMs);

internal static class FileIoDiskCorrelator
{
    public static List<FileIoDiskMatch> Match(IReadOnlyList<DiskRec> disk, IReadOnlyList<FileIOEventInfo> fileIo)
    {
        var correlation = new FileIoCorrelation();
        Dictionary<ulong, List<FileIoMatchedOperation>> operationsByIrp = [];
        Dictionary<ulong, List<FileIOEventInfo>> evidenceByObject = [];
        DateTime? lastTime = null;
        bool outOfOrder = false;
        foreach (FileIOEventInfo item in fileIo)
        {
            if (lastTime is { } last && item.Timestamp < last) outOfOrder = true;
            lastTime = item.Timestamp;
            FileIoCorrelationResult result = correlation.Add(in item);
            FileIOEventInfo e = result.Event;
            if (result.Operation is { } pair && pair.Start.IrpValue is > 0 and ulong irp)
            {
                if (!operationsByIrp.TryGetValue(irp, out List<FileIoMatchedOperation>? operations))
                    operationsByIrp.Add(irp, operations = []);
                operations.Add(pair);
            }
            if (e.FileObjectValue is > 0 and ulong fileObject)
            {
                if (!evidenceByObject.TryGetValue(fileObject, out List<FileIOEventInfo>? evidence))
                    evidenceByObject.Add(fileObject, evidence = []);
                evidence.Add(e);
            }
        }

        List<FileIoDiskMatch> matches = [];
        for (int i = 0; i < disk.Count; i++)
        {
            DiskRec diskEvent = disk[i];
            if (diskEvent.Irp != 0 && operationsByIrp.TryGetValue(diskEvent.Irp, out List<FileIoMatchedOperation>? operations))
            {
                FileIoMatchedOperation[] candidates = [.. operations.Where(pair =>
                    pair.Start.Timestamp.Ticks <= diskEvent.End && pair.End.Timestamp.Ticks >= diskEvent.Start &&
                    (diskEvent.FileObject == 0 || pair.Start.FileObjectValue is null or 0 ||
                     diskEvent.FileObject == pair.Start.FileObjectValue))];
                if (candidates.Length == 1)
                {
                    FileIOEventInfo start = candidates[0].Start;
                    matches.Add(new(i, start, "IRP", DeltaMs(start.Timestamp.Ticks, diskEvent.End)));
                    continue;
                }
                if (candidates.Length > 1) continue;
            }

            if (outOfOrder || diskEvent.FileObject == 0 ||
                !evidenceByObject.TryGetValue(diskEvent.FileObject, out List<FileIOEventInfo>? events))
                continue;
            int index = LastAtOrBefore(events, diskEvent.End);
            if (index < 0) continue;
            FileIOEventInfo latest = events[index];
            string? path = EvidencePath(latest);
            if (string.IsNullOrWhiteSpace(path)) continue;
            bool ambiguous = false;
            for (int j = index - 1; j >= 0 && events[j].Timestamp == latest.Timestamp; j--)
                if (EvidencePath(events[j]) != path) { ambiguous = true; break; }
            if (ambiguous) continue;
            FileIOEventInfo candidate = latest with { ResolvedFileName = path };
            matches.Add(new(i, candidate, "FileObject", DeltaMs(candidate.Timestamp.Ticks, diskEvent.End)));
        }

        return matches;
    }

    private static int LastAtOrBefore(List<FileIOEventInfo> events, long time)
    {
        int low = 0, high = events.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (events[middle].Timestamp.Ticks <= time) low = middle + 1;
            else high = middle;
        }
        return low - 1;
    }

    private static string? EvidencePath(in FileIOEventInfo e) => e.Opcode switch
    {
        0 or 32 or 36 => e.ResolvedFileName,
        35 or 64 or 66 or 71 => null,
        _ => e.ResolvedFileName,
    };

    private static double DeltaMs(long fileIoTime, long diskIoTime) =>
        Stats.TicksToMs(Math.Abs(fileIoTime - diskIoTime));
}
