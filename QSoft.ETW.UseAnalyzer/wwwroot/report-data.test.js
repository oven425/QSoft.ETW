'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { prepare, analyze, score, scan, scoreSeries } = require('./report-data.js');

function bucket(duration, cpu, memory, bins) {
    return { observations: {
        durationSeconds: duration, observedCoreSeconds: duration, observedNonIdlePercent: cpu,
        observedReadyThreadSeconds: 0, minimumAvailableMiB: memory, memorySamples: memory === null ? 0 : 1,
        observedHardFaults: 0, observedNetworkSendBytes: 10, observedNetworkReceiveBytes: 20,
        observedTcpRetransmitEvents: 0, observedDiskReadBytes: 30, observedDiskWriteBytes: 40,
        observedDiskCompletions: 1, diskResponseSamples: bins.reduce((s, b) => s + b.count, 0)
    }, diskResponseBins: bins };
}
function fixture() {
    const quality = { isKnownIncomplete: false, limitations: [] };
    return { schemaVersion: 1, bucketSeconds: 1, traceStart: '2026-01-01T00:00:00Z',
        evidence: { cpu: quality, readyThread: quality, memory: quality, disk: quality, network: quality, hardFault: quality },
        buckets: [bucket(1, 100, 100, [{ upperBoundMicroseconds: 1000, count: 99 }]),
            bucket(.5, 0, null, [{ upperBoundMicroseconds: 100000, count: 1 }])],
        processes: [{ processId: 42, lifetimes: [
            { startSeconds: null, endSeconds: .5, imageName: 'first.exe' },
            { startSeconds: .5, endSeconds: null, imageName: 'second.exe' }
        ], samples: [{ bucket: 0, runningSeconds: 1, readySeconds: .2, waitingSeconds: 0 },
            { bucket: 1, runningSeconds: .25, readySeconds: 0, waitingSeconds: 0 }] }],
        gpuEngines: [{ adapterId: 1, nodeOrdinal: 0, name: '3D', busySeconds: [.5, null] }] };
}

test('aggregates weighted CPU and histograms, detects reused PID and unknown GPU', () => {
    const model = prepare(fixture());
    const result = analyze(model, 0, 2);
    assert.equal(result.duration, 1.5);
    assert.equal(result.observedNonIdlePercent, 100 / 1.5);
    assert.equal(result.minimumAvailableMiB, 100);
    assert.equal(result.diskResponseP95Milliseconds, 1);
    assert.equal(result.diskResponseSamples, 100);
    assert.equal(result.ranking[0].name, null);
    assert.equal(result.ranking[0].ambiguous, true);
    assert.equal(result.ranking[0].running, 1.25);
    assert.equal(result.gpu[0].observedBusyPercent, null);
    const last = analyze(model, 1, 2);
    assert.equal(last.ranking[0].name, 'second.exe');
    assert.equal(last.diskResponseP95Milliseconds, 100);
    assert.equal(last.minimumAvailableMiB, null);
});

test('validates and aggregates per-process disk and hard fault samples in schema version 4', () => {
    const data = fixture();
    data.schemaVersion = 4;
    data.processes[0].samples = [0, 1, .2, 0, 1, .25, 0, 0];
    data.processes[0].diskSamples = [0, 1048576, 0, 1, 0, 2097152];
    data.processes[0].hardFaultSamples = [0, 5, 20480];
    data.processDiskIoQuality = {
        readWriteCompletionCount: 2, resolvedIssuingThreadCount: 2,
        missingIssuingThreadIdCount: 0, unresolvedIssuingThreadCount: 0, missingTransferSizeCount: 0
    };
    data.processHardFaultQuality = { eventCount: 5, resolvedThreadCount: 4, unresolvedThreadCount: 1 };

    const result = analyze(prepare(data), 0, 1);
    assert.equal(result.ranking[0].diskReadBytes, 1048576);
    assert.equal(result.ranking[0].diskWriteBytes, 0);
    assert.equal(result.ranking[0].hardFaults, 5);
    assert.throws(() => prepare({ ...data, processDiskIoQuality: {
        ...data.processDiskIoQuality, unresolvedIssuingThreadCount: 1
    } }), /程序磁碟資料品質無效/);
    assert.throws(() => prepare({ ...data, processHardFaultQuality: {
        ...data.processHardFaultQuality, unresolvedThreadCount: 2
    } }), /程序 hard fault 資料品質無效/);
});

test('preserves histogram overflow and rejects inconsistent data', () => {
    const data = fixture();
    data.buckets[1].diskResponseBins[0].upperBoundMicroseconds = null;
    const result = analyze(prepare(data), 1, 2);
    assert.equal(result.diskResponseP95Milliseconds, null);
    assert.equal(result.diskResponseP95Overflow, true);
    data.buckets[1].observations.diskResponseSamples = 2;
    assert.throws(() => prepare(data), /不一致/);
    assert.throws(() => analyze(prepare(fixture()), 0, 3), /範圍無效/);
});

test('matches capped score rules and skips known incomplete observations', () => {
    const config = { worstWeight: .7, rules: [
        { id: 'cpu.observed', resource: 'cpu', metric: 'cpu.observedNonIdlePercent', direction: 0,
            threshold: 90, pointsPerUnit: 1.5, maximumPoints: 15 },
        { id: 'disk.response', resource: 'disk', metric: 'disk.responseP95Milliseconds', direction: 0,
            threshold: 20, pointsPerUnit: 1 / 3, maximumPoints: 25 }
    ] };
    const data = fixture();
    data.experimentalScoringConfiguration = config;
    const model = prepare(data), result = analyze(model, 0, 2);
    result.observedNonIdlePercent = 95;
    result.diskResponseP95Milliseconds = 50;
    data.evidence.disk = { isKnownIncomplete: true, limitations: [] };
    const partial = score(result, data.evidence, config);
    assert.equal(partial.score, 92);
    assert.equal(partial.isPartial, true);
    assert.equal(partial.deductions[0].points, 8);
    data.evidence.disk = { isKnownIncomplete: false, limitations: [] };
    const full = score(result, data.evidence, config);
    assert.equal(full.score, 90);
    assert.equal(full.isPartial, false);
    assert.deepEqual(full.deductions.map(x => x.points), [10, 8]);
});

test('scores observed hard fault rate but does not score a window with no fault events', () => {
    const data = fixture();
    const config = { worstWeight: .7, rules: [
        { id: 'memory.hardFaults', resource: 'memory', metric: 'memory.hardFaultsPerSecond',
            direction: 0, threshold: 100, pointsPerUnit: 1 / 30, maximumPoints: 35 }
    ] };
    data.experimentalScoringConfiguration = config;
    data.buckets[0].observations.observedHardFaults = 1300;
    const result = analyze(prepare(data), 0, 1);
    const evaluated = score(result, data.evidence, config);
    assert.equal(evaluated.resources[0].score, 65);
    assert.equal(evaluated.deductions[0].points, 35);
    assert.deepEqual(scan(prepare(data), 1, config).map(e => [e.firstPosition, e.worstPosition]), [[0, 0]]);

    data.buckets[0].observations.observedHardFaults = 0;
    const quiet = score(analyze(prepare(data), 0, 1), data.evidence, config);
    assert.equal(quiet.resources[0].score, null);
    assert.deepEqual(scan(prepare(data), 1, config), []);
});

test('scores low available memory only when the report has physical memory capacity', () => {
    const data = fixture();
    data.usableMemoryMiB = 1000;
    data.buckets[0].observations.minimumAvailableMiB = 40;
    const config = { worstWeight: .7, rules: [
        { id: 'memory.available', resource: 'memory', metric: 'memory.availablePercent',
            direction: 1, threshold: 5, pointsPerUnit: 7, maximumPoints: 35 }
    ] };
    const model = prepare(data), result = analyze(model, 0, 1);
    assert.equal(result.memoryAvailablePercent, 4);
    const evaluated = score(result, data.evidence, config);
    assert.equal(evaluated.resources[0].score, 93);
    assert.equal(evaluated.deductions[0].points, 7);
    const episodes = scan(model, 1, config);
    assert.deepEqual(episodes.map(e => e.firstPosition), [0]);
    assert.equal(episodes[0].score, 93);

    delete data.usableMemoryMiB;
    const oldModel = prepare(data), unknown = analyze(oldModel, 0, 1);
    assert.equal(unknown.memoryAvailablePercent, null);
    assert.equal(score(unknown, data.evidence, config).score, null);
    assert.throws(() => prepare({ ...data, usableMemoryMiB: 0 }), /大於零/);
});

test('aggregates event categories without interpreting them as incident counts', () => {
    const data = fixture();
    data.events = {
        audioGlitchRelated: [{ kind: 'EngineGlitch', counts: [1, 2] }],
        gpuTdrRelated: [{ kind: '540', counts: [0, 1] }, { kind: '548', counts: [0, 1] }],
        whea: [{ kind: 'Corrected', counts: [1, 0] }], usbVideoFrames: [20, 10], usbErrors: [0, 1],
        networkDiagnostics: [{ kind: 'Drop', counts: [2, 1] }],
        storageDiagnostics: [{ kind: 'Reset', counts: [0, 1] }],
        mmcssRelated: [{ kind: 'DeadlineExpired', counts: [1, 0] }],
        quality: { audioEvents: 3, audioDecodeIncomplete: 0, gpuTdrEvents: 2,
            gpuTdrDecodeIncomplete: 1, wheaEvents: 1, wheaDecodeIncomplete: 0,
            networkEvents: 3, networkDecodeIncomplete: 1, storageEvents: 1, storageDecodeIncomplete: 0,
            mmcssEvents: 1, mmcssDecodeIncomplete: 0 }
    };
    const result = analyze(prepare(data), 1, 2);
    assert.deepEqual(result.events.gpuTdrRelated.map(x => x.count), [1, 1]);
    assert.equal(result.events.audioGlitchRelated[0].count, 2);
    assert.equal(result.events.usbVideoFrames, 10);
    assert.equal(result.events.usbErrors, 1);
    assert.equal(result.events.networkDiagnostics[0].count, 1);
    assert.equal(result.events.storageDiagnostics[0].kind, 'Reset');
    assert.equal(result.events.mmcssRelated[0].count, 0);
    data.events.usbErrors = [0];
    assert.throws(() => prepare(data), /格線無效/);
});

test('version 2 compact samples match version 1 and reject truncated data', () => {
    const old = fixture(), compact = fixture();
    compact.schemaVersion = 2;
    compact.processes[0].samples = [0, 1, .2, 0, 1, .25, 0, 0];
    assert.deepEqual(analyze(prepare(compact), 0, 2), analyze(prepare(old), 0, 2));
    compact.processes[0].samples.pop();
    assert.throws(() => prepare(compact), /不完整/);
});

test('aggregates network-only processes without assigning a reused PID name', () => {
    const data = fixture();
    data.schemaVersion = 2;
    data.processes[0].samples = [0, 1, .2, 0, 1, .25, 0, 0];
    data.processes[0].networkSamples = [0, 100, 0, 1, 0, 50];
    data.processes.push({ processId: 99, lifetimes: [], samples: [], networkSamples: [1, 0, 200] });
    const rows = analyze(prepare(data), 0, 2).ranking;
    assert.equal(rows[0].networkSendBytes, 100);
    assert.equal(rows[0].networkReceiveBytes, 50);
    assert.equal(rows[0].name, null);
    assert.equal(rows[1].processId, 99);
    assert.equal(rows[1].networkReceiveBytes, 200);
    assert.equal(rows[1].name, null);
    data.processes[1].networkSamples.push(1);
    assert.throws(() => prepare(data), /不完整/);
});

test('weights per-processor observations and preserves missing processors', () => {
    const data = fixture();
    data.cpuProcessors = [
        { processorNumber: 0, observedSeconds: [1, .5], busySeconds: [1, 0] },
        { processorNumber: 1, observedSeconds: [0, 0], busySeconds: [0, 0] }
    ];
    const result = analyze(prepare(data), 0, 2);
    assert.equal(result.cores[0].observedNonIdlePercent, 100 / 1.5);
    assert.equal(result.cores[1].observedNonIdlePercent, null);
    data.cpuProcessors[1].busySeconds.pop();
    assert.throws(() => prepare(data), /格線無效/);
});

test('aggregates GPU-only process intervals and keeps older reports unknown', () => {
    const data = fixture();
    assert.equal(analyze(prepare(data), 0, 2).ranking[0].gpuEngineSeconds, null);
    data.schemaVersion = 2;
    data.processes[0].samples = [0, 1, .2, 0, 1, .25, 0, 0];
    data.processes[0].gpuSamples = [0, .2, 1, .3];
    data.processes.push({ processId: 55, lifetimes: [], samples: [], gpuSamples: [1, .4] });
    const all = analyze(prepare(data), 0, 2).ranking;
    assert.equal(all[0].gpuEngineSeconds, .5);
    assert.equal(all[1].processId, 55);
    assert.equal(analyze(prepare(data), 1, 2).ranking[1].gpuEngineSeconds, .4);
    data.processes[1].gpuSamples.push(1);
    assert.throws(() => prepare(data), /不完整/);
});

test('weights delivered frequency by observed time and rejects inconsistent grids', () => {
    const data = fixture();
    assert.equal(analyze(prepare(data), 0, 2).frequencyPercent, null);
    data.cpuFrequency = { eventCount: 2, invalidDurationCount: 0, processors: [
        { group: 0, number: 0, observedSeconds: [1, .5], frequencyPercentSeconds: [50, 50] },
        { group: 1, number: 0, observedSeconds: [0, .5], frequencyPercentSeconds: [0, 25] }
    ] };
    assert.equal(analyze(prepare(data), 0, 2).frequencyPercent, 62.5);
    data.cpuFrequency.processors[0].observedSeconds.pop();
    assert.throws(() => prepare(data), /頻率格線無效/);
});

test('aggregates interrupt observations without inventing missing intervals', () => {
    const data = fixture();
    assert.equal(analyze(prepare(data), 0, 2).isrSeconds, null);
    data.interruptProcessors = [
        { processor: 0, isrSeconds: [.1, null], dpcSeconds: [null, .2], longDpcCompletions: [0, 1] },
        { processor: 1, isrSeconds: [null, .3], dpcSeconds: [null, null], longDpcCompletions: [0, 0] }
    ];
    const all = analyze(prepare(data), 0, 2);
    assert.equal(all.isrSeconds, .4);
    assert.equal(all.dpcSeconds, .2);
    assert.equal(all.longDpcCompletions, 1);
    assert.equal(analyze(prepare(data), 0, 1).dpcSeconds, null);
    data.interruptProcessors[0].longDpcCompletions.pop();
    assert.throws(() => prepare(data), /中斷格線無效/);
});

test('weights each energy meter separately and retains 64-bit identifiers', () => {
    const data = fixture();
    assert.equal(analyze(prepare(data), 0, 2).energy, null);
    data.energyMeters = [
        { meterId: '18446744073709551615', energyMillijoules: [100, 100], observedSeconds: [1, .5] },
        { meterId: '2', energyMillijoules: [0, 0], observedSeconds: [0, 0] }
    ];
    const meters = analyze(prepare(data), 0, 2).energy;
    assert.equal(meters[0].meanMilliwatts, 200 / 1.5);
    assert.equal(meters[1].meanMilliwatts, null);
    data.energyMeters[0].meterId = 2;
    assert.throws(() => prepare(data), /能源計量格線無效/);
});

test('scans windows using merged bins and only reports evaluated threshold deductions', () => {
    const data = fixture();
    const config = { worstWeight: .7, rules: [
        { id: 'cpu', resource: 'cpu', metric: 'cpu.observedNonIdlePercent', direction: 0,
            threshold: 90, pointsPerUnit: 1, maximumPoints: 20 },
        { id: 'disk', resource: 'disk', metric: 'disk.responseP95Milliseconds', direction: 0,
            threshold: 20, pointsPerUnit: 1, maximumPoints: 25 }
    ] };
    const model = prepare(data), episodes = scan(model, 1, config);
    assert.deepEqual(episodes.map(e => [e.firstPosition, e.worstPosition, e.deductions[0].ruleId]),
        [[0, 0, 'cpu'], [1, 1, 'disk']]);
    const full = scan(model, 2, config);
    assert.deepEqual(full.map(e => e.deductions.map(d => d.ruleId)), [['cpu']]);
    for (const episode of episodes)
        assert.equal(episode.score, score(analyze(model, episode.worstPosition, episode.worstPosition + 1), data.evidence, config).score);
    data.evidence.cpu = { isKnownIncomplete: true, limitations: [] };
    assert.deepEqual(scan(model, 1, config).map(e => e.deductions[0].ruleId), ['disk']);
    assert.throws(() => scan(model, 0, config), /長度無效/);
});

test('coalesces adjacent matching findings and retains the worst window', () => {
    const data = fixture();
    data.buckets = [95, 100, 95, 0, 100].map(value => bucket(1, value, null, []));
    data.gpuEngines = [];
    const config = { worstWeight: .7, rules: [
        { id: 'cpu', resource: 'cpu', metric: 'cpu.observedNonIdlePercent', direction: 0,
            threshold: 90, pointsPerUnit: 1, maximumPoints: 20 }
    ] };
    const episodes = scan(prepare(data), 1, config);
    assert.deepEqual(episodes.map(e => [e.firstPosition, e.lastPosition, e.worstPosition, e.score]),
        [[0, 2, 1, 90], [4, 4, 4, 90]]);
});

test('score series matches scan worst positions and preserves unknown scores', () => {
    const data = fixture();
    data.buckets = [95, 100, 95, 0, 100].map(value => bucket(1, value, null, []));
    data.gpuEngines = [];
    const config = { worstWeight: .7, rules: [
        { id: 'cpu', resource: 'cpu', metric: 'cpu.observedNonIdlePercent', direction: 0,
            threshold: 90, pointsPerUnit: 1, maximumPoints: 20 }
    ] };
    const model = prepare(data), series = scoreSeries(model, 1, config);
    for (const episode of scan(model, 1, config))
        assert.equal(series[episode.worstPosition], episode.score);
    assert.deepEqual(scoreSeries(model, 2, { ...config, rules: [] }), [null, null, null, null, null]);
    assert.throws(() => scoreSeries(model, 0, config), /長度無效/);
});

test('ranks per-process peak working set and keeps absent samples unknown', () => {
    const data = fixture();
    assert.equal(analyze(prepare(data), 0, 2).ranking[0].privateWorkingSetPeakMiB, null);
    data.processMemoryQuality = { snapshotEventCount: 2, processSamples: 4, pageSizeBytes: 4096 };
    data.processes[0].memorySamples = [0, 20, 10, 1, 1, 30, 15, 2];
    data.processes.push({ processId: 99, lifetimes: [], samples: [], memorySamples: [1, 50, 40, 1] });
    const rows = analyze(prepare(data), 0, 2).ranking;
    assert.equal(rows.find(p => p.processId === 42).workingSetPeakMiB, 30);
    assert.equal(rows.find(p => p.processId === 42).privateWorkingSetPeakMiB, 15);
    assert.equal(rows.find(p => p.processId === 42).memorySnapshotCount, 3);
    assert.equal(rows.find(p => p.processId === 99).privateWorkingSetPeakMiB, 40);
    data.processes[1].memorySamples.push(1);
    assert.throws(() => prepare(data), /不完整/);
});
