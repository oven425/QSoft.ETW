using QSoft.ETW;

if (args.Length != 1)
    throw new ArgumentException("Supply a real ETL containing FileIO and DiskIO events.");

var reader = new EtlFileReader();
string last = "";
FileIOEventInfo current = default;
long fileCount = 0, expectedTypedCount = 0, typedCount = 0, fileOperations = 0;
long diskCount = 0, diskOperations = 0, diskLegacyOperations = 0;

void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
void Typed(FileIoEventHeader header)
{
    Check(last == "file" && current.Timestamp == header.Timestamp && current.Opcode == header.Opcode &&
        current.ProcessId == header.ProcessId && current.ThreadId == header.ThreadId,
        "Typed FileIO callback did not immediately follow its generic callback.");
    last = "typed";
    typedCount++;
}
reader.FileIO += (in FileIOEventInfo e) =>
{
    current = e;
    last = "file";
    fileCount++;
    if (e.Opcode is 0 or 32 or 35 or 36 or >= 64 and <= 77)
        expectedTypedCount++;
};
reader.FileIoName += e => Typed(e.Header);
reader.FileIoCreate += e => Typed(e.Header);
reader.FileIoSimpleOp += (in FileIoSimpleOpEventInfo e) => Typed(e.Header);
reader.FileIoReadWrite += (in FileIoReadWriteEventInfo e) => Typed(e.Header);
reader.FileIoInfo += (in FileIoInfoEventInfo e) => Typed(e.Header);
reader.FileIoDirectory += e => Typed(e.Header);
reader.FileIoOperationEnd += (in FileIoOperationEndEventInfo e) => Typed(e.Header);
reader.FileIoOperation += (in FileIoMatchedOperation e) =>
{
    Check(last == "typed" && current.Opcode == 76 && current.Timestamp == e.End.Timestamp && current.IrpValue == e.End.IrpValue,
        "FileIO matched-operation callback did not follow its typed end callback.");
    last = "file-operation";
    fileOperations++;
};
reader.DiskIoInit += (in DiskIoInitEventInfo e) => last = "disk-init";
reader.DiskIoComplete += (in DiskIoCompleteEventInfo e) => { last = "disk-complete"; diskCount++; };
reader.DiskIoOperation += (in DiskIoMatchedOperation e) =>
{
    Check(last == "disk-complete", "DiskIO matched callback did not follow completion.");
    last = "disk-matched";
    diskOperations++;
};
reader.DiskIoOperationCompleted += e =>
{
    Check(last == "disk-matched", "Legacy DiskIO operation callback did not follow matched callback.");
    last = "disk-legacy";
    diskLegacyOperations++;
};
reader.DiskIoDriver += (in DiskIoDriverEventInfo e) => last = "disk-driver";
reader.DiskIoRedirected += (in DiskIoRedirectedEventInfo e) => last = "disk-redirected";
reader.ProcessFile(args[0]);
Check(fileCount > 0 && typedCount > 0 && fileOperations > 0 && diskCount > 0 && diskOperations > 0,
    "Trace did not exercise all required FileIO and DiskIO callback paths.");
Check(typedCount == expectedTypedCount, "A known FileIO opcode did not produce exactly one typed callback.");
Check(diskCount == diskOperations && diskCount == diskLegacyOperations,
    "A DiskIO completion did not produce both operation callbacks.");
Console.WriteLine($"PASS FileIO={fileCount}, typed={typedCount}, matched={fileOperations}; DiskIO completions={diskCount}, matched callbacks={diskOperations}");
