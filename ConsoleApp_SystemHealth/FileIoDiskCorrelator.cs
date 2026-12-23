using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

internal sealed record FileIoDiskMatch(int DiskIndex, FileIOEventInfo FileIo, string MatchType, double TimeDeltaMs);

internal static class FileIoDiskCorrelator
{
    public static List<FileIoDiskMatch> Match(IReadOnlyList<DiskRec> disk, IReadOnlyList<FileIOEventInfo> fileIo)
    {
        Dictionary<ulong, FileIOEventInfo[]> eventsByIrp = fileIo
            .Where(e => e.Irp != 0)
            .GroupBy(e => e.Irp)
            .ToDictionary(group => group.Key, group => group.ToArray());
        Dictionary<ulong, FileIOEventInfo[]> eventsByFileObject = fileIo
            .Where(e => e.FileObject != 0 && !string.IsNullOrWhiteSpace(e.FileName))
            .GroupBy(e => e.FileObject)
            .ToDictionary(group => group.Key, group => group.ToArray());
        List<FileIoDiskMatch> matches = [];

        for (int i = 0; i < disk.Count; i++)
        {
            DiskRec operation = disk[i];
            if (operation.Irp != 0 && eventsByIrp.TryGetValue(operation.Irp, out FileIOEventInfo[]? irpCandidates))
            {
                FileIOEventInfo? irpMatch = Nearest(operation, irpCandidates.Where(e =>
                    operation.FileObject == 0 || e.FileObject == 0 || operation.FileObject == e.FileObject),
                    operationEndOnly: false, verifyIoFields: false);
                if (irpMatch is { } exact)
                {
                    matches.Add(new(i, exact, "IRP", DeltaMs(exact.Timestamp.Ticks, operation.End)));
                    continue;
                }
            }

            if (operation.FileObject == 0 ||
                !eventsByFileObject.TryGetValue(operation.FileObject, out FileIOEventInfo[]? fileObjectCandidates))
                continue;
            FileIOEventInfo? objectMatch = Nearest(operation, fileObjectCandidates, operationEndOnly: true,
                verifyIoFields: true);
            if (objectMatch is { } candidate)
                matches.Add(new(i, candidate, "FileObject", DeltaMs(candidate.Timestamp.Ticks, operation.End)));
        }

        return matches;
    }

    private static FileIOEventInfo? Nearest(DiskRec operation, IEnumerable<FileIOEventInfo> candidates,
        bool operationEndOnly, bool verifyIoFields)
    {
        FileIOEventInfo[] compatible = [.. candidates.Where(e =>
            (!operationEndOnly || e.Timestamp.Ticks <= operation.End) &&
            (!verifyIoFields || (operation.Size == 0 || e.ByteCount == 0 || operation.Size == e.ByteCount) &&
                (operation.ByteOffset <= 0 || e.ByteOffset == 0 || e.ByteOffset == (ulong)operation.ByteOffset)))];
        if (compatible.Length == 0) return null;

        FileIOEventInfo[] ordered = [.. compatible
            .OrderBy(e => Math.Abs(e.Timestamp.Ticks - operation.End))
            .ThenBy(e => e.Timestamp.Ticks)];
        long nearestDelta = Math.Abs(ordered[0].Timestamp.Ticks - operation.End);
        FileIOEventInfo[] nearest = [.. ordered.TakeWhile(e =>
            Math.Abs(e.Timestamp.Ticks - operation.End) == nearestDelta)];
        return nearest.Select(e => (e.FileObject, e.FileName, e.ProcessId)).Distinct().Skip(1).Any()
            ? null : nearest[0];
    }

    private static double DeltaMs(long fileIoTime, long diskIoTime) =>
        Stats.TicksToMs(Math.Abs(fileIoTime - diskIoTime));
}
