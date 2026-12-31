namespace QSoft.ETW;

internal sealed class ThreadProcessTimeline
{
    private readonly Dictionary<uint, List<ThreadProcessLifetime>> _lifetimes = [];

    public void Clear() => _lifetimes.Clear();

    public void Start(uint threadId, uint processId, DateTime? timestamp)
    {
        if (!_lifetimes.TryGetValue(threadId, out List<ThreadProcessLifetime>? lifetimes))
            _lifetimes.Add(threadId, lifetimes = []);
        lifetimes.Add(new(processId, timestamp));
    }

    public void Stop(uint threadId, DateTime timestamp)
    {
        if (!_lifetimes.TryGetValue(threadId, out List<ThreadProcessLifetime>? lifetimes))
            return;
        for (int i = lifetimes.Count - 1; i >= 0; i--)
        {
            if (lifetimes[i].EndTime is null &&
                (lifetimes[i].StartTime is null || lifetimes[i].StartTime <= timestamp))
            {
                lifetimes[i].EndTime = timestamp;
                return;
            }
        }
    }

    public uint? FindProcessAt(uint threadId, DateTime timestamp)
    {
        if (!_lifetimes.TryGetValue(threadId, out List<ThreadProcessLifetime>? lifetimes))
            return null;
        for (int i = lifetimes.Count - 1; i >= 0; i--)
        {
            ThreadProcessLifetime lifetime = lifetimes[i];
            if ((lifetime.StartTime is null || lifetime.StartTime <= timestamp) &&
                (lifetime.EndTime is null || timestamp < lifetime.EndTime))
                return lifetime.ProcessId;
        }
        return null;
    }

    private sealed class ThreadProcessLifetime(uint processId, DateTime? startTime)
    {
        public uint ProcessId { get; } = processId;
        public DateTime? StartTime { get; } = startTime;
        public DateTime? EndTime { get; set; }
    }
}
