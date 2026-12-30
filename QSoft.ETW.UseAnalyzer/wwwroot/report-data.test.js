'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { prepare, analyze } = require('./report-data.js');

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
