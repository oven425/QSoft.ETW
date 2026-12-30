using System.Collections;
using System.Reflection;
using QSoft.ETW;

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static (ulong Keyword, ushort[] Excluded) GetConfiguration(TraceSessionBuilder builder, Guid provider)
{
    FieldInfo field = typeof(TraceSessionBuilder).GetField("m_UserProviders", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("Provider configurations not found.");
    var configurations = ((IEnumerable)field.GetValue(builder)!).Cast<object>()
        .Where(c => (Guid)c.GetType().GetProperty("ProviderId")!.GetValue(c)! == provider).ToArray();
    Assert(configurations.Length == 1, $"Expected exactly one configuration for {provider}.");
    object config = configurations[0];
    return ((ulong)config.GetType().GetProperty("MatchAnyKeyword")!.GetValue(config)!,
        (ushort[]?)config.GetType().GetProperty("ExcludedEventIds")!.GetValue(config) ?? []);
}

try
{
    var audio = new TraceSessionBuilder().WithAudioGlitchMonitoring();
    var original = GetConfiguration(audio, TraceSessionBuilder.AudioProviderGuid);
    Assert(original.Keyword == TraceSessionBuilder.AudioGlitchKeywords, "Audio default mask changed.");
    Assert(original.Excluded.SequenceEqual(TraceSessionBuilder.AudioNoisyEventIds), "Audio default exclusions changed.");
    audio.WithAudioGlitchMonitoring(true);
    var enabled = GetConfiguration(audio, TraceSessionBuilder.AudioProviderGuid);
    Assert(enabled.Keyword == (TraceSessionBuilder.AudioGlitchKeywords | 0x0800000000000000UL), "Audio opt-in mask.");
    Assert(enabled.Excluded.SequenceEqual(original.Excluded) && !enabled.Excluded.Intersect(Enumerable.Range(20, 6).Select(i => (ushort)i)).Any(), "Audio opt-in exclusions.");
    audio.WithAudioGlitchMonitoring(false);
    Assert(GetConfiguration(audio, TraceSessionBuilder.AudioProviderGuid).Keyword == original.Keyword, "Audio opt-out overwrite.");

    var storage = new TraceSessionBuilder().WithStorPortMonitoring().WithDiskMonitoring();
    Assert((GetConfiguration(storage, TraceSessionBuilder.StorPortProviderGuid).Keyword & 0x0800000000000000UL) != 0, "StorPort Operational channel.");
    Assert(GetConfiguration(storage, TraceSessionBuilder.DiskProviderGuid).Keyword == TraceSessionBuilder.DiskHealthKeywords, "Disk default mask.");
    storage.WithStorPortMonitoring(true).WithDiskMonitoring(true);
    Assert(GetConfiguration(storage, TraceSessionBuilder.StorPortProviderGuid).Keyword == 0 && GetConfiguration(storage, TraceSessionBuilder.DiskProviderGuid).Keyword == 0, "Storage detail mode.");

    var tcpip = new TraceSessionBuilder().WithTcpipDiagnosticMonitoring();
    Assert((GetConfiguration(tcpip, TraceSessionBuilder.TcpipDiagnosticProviderGuid).Keyword & 0x10000000000UL) != 0, "TCPIP Dropped keyword.");
    tcpip.WithTcpipDiagnosticMonitoring(0x20);
    Assert(GetConfiguration(tcpip, TraceSessionBuilder.TcpipDiagnosticProviderGuid).Keyword == 0x20, "TCPIP explicit mask.");
    Console.WriteLine("Capture settings self-tests passed.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
