using System.Net.NetworkInformation;

namespace ConsoleApp_SystemHealth;

internal sealed record NetworkInterfaceSnapshot(
    string Id,
    string Name,
    string Description,
    int InterfaceIndex,
    string InterfaceType,
    string OperationalStatus,
    bool IsLoopback,
    ulong? LinkSpeedBitsPerSecond,
    ulong? ReceiveOctets,
    ulong? TransmitOctets);

internal sealed record NetworkInterfaceSample(
    double TSec,
    List<NetworkInterfaceSnapshot> Interfaces);

internal sealed record NetworkTopologyResult(
    List<NetworkInterfaceSnapshot> Interfaces,
    string? Error);

internal static class NetworkTopologyReader
{
    public static NetworkTopologyResult Read()
    {
        List<NetworkInterfaceSnapshot> interfaces = [];
        List<string> errors = [];
        try
        {
            foreach (NetworkInterface networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    IPInterfaceProperties properties = networkInterface.GetIPProperties();
                    IPInterfaceStatistics statistics = networkInterface.GetIPStatistics();
                    int index = properties.GetIPv4Properties()?.Index
                        ?? properties.GetIPv6Properties()?.Index
                        ?? 0;
                    long speed = networkInterface.Speed;
                    interfaces.Add(new(
                        networkInterface.Id,
                        networkInterface.Name,
                        networkInterface.Description,
                        index,
                        networkInterface.NetworkInterfaceType.ToString(),
                        networkInterface.OperationalStatus.ToString(),
                        networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback,
                        speed > 0 ? (ulong)speed : null,
                        statistics.BytesReceived >= 0 ? (ulong)statistics.BytesReceived : null,
                        statistics.BytesSent >= 0 ? (ulong)statistics.BytesSent : null));
                }
                catch (NetworkInformationException ex)
                {
                    errors.Add($"{networkInterface.Name}: {ex.Message}");
                }
                catch (PlatformNotSupportedException ex)
                {
                    errors.Add($"{networkInterface.Name}: {ex.Message}");
                }
            }
        }
        catch (NetworkInformationException ex)
        {
            errors.Add(ex.Message);
        }

        return new(interfaces, errors.Count == 0 ? null : string.Join("; ", errors.Distinct(StringComparer.Ordinal)));
    }
}

internal static class NetworkUsageAnalyzer
{
    public static List<NetworkInterfaceUsageRow> Analyze(IReadOnlyList<NetworkInterfaceSample>? samples)
    {
        if (samples is not { Count: > 0 }) return [];

        Dictionary<string, Accumulator> accumulators = new(StringComparer.OrdinalIgnoreCase);
        foreach (NetworkInterfaceSnapshot item in samples.SelectMany(sample => sample.Interfaces))
        {
            string key = Identity(item);
            if (!accumulators.TryGetValue(key, out Accumulator? accumulator))
                accumulators.Add(key, accumulator = new(item));
            accumulator.Latest = item;
        }

        for (int i = 1; i < samples.Count; i++)
        {
            NetworkInterfaceSample beforeSample = samples[i - 1];
            NetworkInterfaceSample afterSample = samples[i];
            double elapsed = afterSample.TSec - beforeSample.TSec;
            if (!double.IsFinite(elapsed) || elapsed <= 0) continue;

            Dictionary<string, NetworkInterfaceSnapshot> beforeInterfaces = Map(beforeSample.Interfaces);
            foreach (NetworkInterfaceSnapshot current in afterSample.Interfaces)
            {
                string key = Identity(current);
                if (!beforeInterfaces.TryGetValue(key, out NetworkInterfaceSnapshot? previous) ||
                    !accumulators.TryGetValue(key, out Accumulator? accumulator))
                    continue;

                if (previous.InterfaceIndex != current.InterfaceIndex)
                {
                    accumulator.SkippedIntervals++;
                    continue;
                }

                bool receiveValid = TryDelta(previous.ReceiveOctets, current.ReceiveOctets, out ulong received);
                bool transmitValid = TryDelta(previous.TransmitOctets, current.TransmitOctets, out ulong sent);
                bool reset = CounterReset(previous.ReceiveOctets, current.ReceiveOctets) ||
                    CounterReset(previous.TransmitOctets, current.TransmitOctets);
                if (reset) accumulator.SkippedIntervals++;
                if (!receiveValid && !transmitValid)
                {
                    continue;
                }

                accumulator.AddValidInterval();
                if (receiveValid)
                    accumulator.AddTraffic(received, elapsed, receive: true);
                if (transmitValid)
                    accumulator.AddTraffic(sent, elapsed, receive: false);

                if (current.IsLoopback ||
                    !string.Equals(previous.OperationalStatus, "Up", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(current.OperationalStatus, "Up", StringComparison.OrdinalIgnoreCase))
                    continue;

                ulong? speed = IntervalSpeed(previous.LinkSpeedBitsPerSecond, current.LinkSpeedBitsPerSecond);
                if (speed is not > 0) continue;

                if (receiveValid)
                    accumulator.AddUtilization(received, elapsed, speed.Value, receive: true);
                if (transmitValid)
                    accumulator.AddUtilization(sent, elapsed, speed.Value, receive: false);
            }
        }

        return [.. accumulators.Values
            .Select(accumulator => accumulator.ToRow())
            .OrderBy(row => row.IsLoopback)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static Dictionary<string, NetworkInterfaceSnapshot> Map(
        IEnumerable<NetworkInterfaceSnapshot> interfaces) =>
        interfaces.GroupBy(Identity, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);

    private static string Identity(NetworkInterfaceSnapshot item) =>
        !string.IsNullOrWhiteSpace(item.Id) ? item.Id : $"{item.InterfaceIndex}:{item.Name}";

    private static bool TryDelta(ulong? before, ulong? after, out ulong delta)
    {
        delta = 0;
        if (before is not { } previous || after is not { } current || current < previous)
            return false;
        delta = current - previous;
        return true;
    }

    private static bool CounterReset(ulong? before, ulong? after) =>
        before is { } previous && after is { } current && current < previous;

    private static ulong? IntervalSpeed(ulong? before, ulong? after)
    {
        if (before is > 0 && after is > 0) return Math.Min(before.Value, after.Value);
        if (before is > 0) return before;
        return after is > 0 ? after : null;
    }

    private sealed class Accumulator(NetworkInterfaceSnapshot latest)
    {
        public NetworkInterfaceSnapshot Latest { get; set; } = latest;
        public int ValidIntervals { get; private set; }
        public int SkippedIntervals { get; set; }
        private double ReceiveBytes { get; set; }
        private double TransmitBytes { get; set; }
        private double ReceiveSeconds { get; set; }
        private double TransmitSeconds { get; set; }
        private double ReceiveUtilizationSeconds { get; set; }
        private double TransmitUtilizationSeconds { get; set; }
        private double ReceiveUtilizationDuration { get; set; }
        private double TransmitUtilizationDuration { get; set; }
        private double? PeakReceiveUtilization { get; set; }
        private double? PeakTransmitUtilization { get; set; }

        public void AddValidInterval() => ValidIntervals++;

        public void AddUtilization(ulong bytes, double elapsed, ulong speedBitsPerSecond, bool receive)
        {
            double percent = bytes * 8.0 / elapsed / speedBitsPerSecond * 100;
            if (!double.IsFinite(percent)) return;
            if (receive)
            {
                ReceiveUtilizationSeconds += percent * elapsed;
                ReceiveUtilizationDuration += elapsed;
                PeakReceiveUtilization = Math.Max(PeakReceiveUtilization ?? 0, percent);
            }
            else
            {
                TransmitUtilizationSeconds += percent * elapsed;
                TransmitUtilizationDuration += elapsed;
                PeakTransmitUtilization = Math.Max(PeakTransmitUtilization ?? 0, percent);
            }
        }

        public NetworkInterfaceUsageRow ToRow() => new(
            Latest.Id,
            Latest.Name,
            Latest.Description,
            Latest.InterfaceIndex,
            Latest.InterfaceType,
            Latest.OperationalStatus,
            Latest.IsLoopback,
            ValidIntervals,
            SkippedIntervals,
            Math.Max(ReceiveSeconds, TransmitSeconds),
            ReceiveSeconds > 0 ? ReceiveBytes / ReceiveSeconds : null,
            TransmitSeconds > 0 ? TransmitBytes / TransmitSeconds : null,
            ReceiveUtilizationDuration > 0 ? ReceiveUtilizationSeconds / ReceiveUtilizationDuration : null,
            PeakReceiveUtilization,
            TransmitUtilizationDuration > 0 ? TransmitUtilizationSeconds / TransmitUtilizationDuration : null,
            PeakTransmitUtilization,
            Latest.LinkSpeedBitsPerSecond,
            ValidIntervals == 0 ? "沒有可用的連續 counter interval" :
                SkippedIntervals > 0 ? $"略過 {SkippedIntervals} 個 counter reset/index 變動區間" : "");

        public void AddTraffic(ulong bytes, double elapsed, bool receive)
        {
            if (receive)
            {
                ReceiveBytes += bytes;
                ReceiveSeconds += elapsed;
            }
            else
            {
                TransmitBytes += bytes;
                TransmitSeconds += elapsed;
            }
        }
    }
}
