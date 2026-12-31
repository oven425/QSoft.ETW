'use strict';

const ReportData = (() => {
    function number(value, name, nullable = false) {
        if (nullable && value === null) return;
        if (typeof value !== 'number' || !Number.isFinite(value) || value < 0)
            throw new Error(`${name} 必須是非負有限數值${nullable ? '或 null' : ''}`);
    }

    function prepare(data) {
        if (!data || ![1, 2, 3, 4].includes(data.schemaVersion) || data.bucketSeconds !== 1 ||
            !Array.isArray(data.buckets) || data.buckets.length === 0 ||
            !Array.isArray(data.processes) || !Array.isArray(data.gpuEngines) || !data.evidence ||
            typeof data.traceStart !== 'string')
            throw new Error('不是支援的時間軸報告格式。');
        if (data.usableMemoryMiB !== undefined && data.usableMemoryMiB !== null) {
            number(data.usableMemoryMiB, 'usableMemoryMiB');
            if (data.usableMemoryMiB === 0) throw new Error('usableMemoryMiB 必須大於零。');
        }
        for (const key of ['cpu', 'readyThread', 'memory', 'disk', 'network', 'hardFault']) {
            const evidence = data.evidence[key];
            if (!evidence || typeof evidence.isKnownIncomplete !== 'boolean' || !Array.isArray(evidence.limitations))
                throw new Error(`資料品質 ${key} 不完整。`);
        }
        if (data.experimentalScoringConfiguration !== undefined) {
            const config = data.experimentalScoringConfiguration;
            if (!config || !Number.isFinite(config.worstWeight) || config.worstWeight < 0 ||
                config.worstWeight > 1 || !Array.isArray(config.rules) || config.rules.length === 0)
                throw new Error('示意評分設定無效。');
            const ids = new Set();
            for (const rule of config.rules) {
                if (!rule || typeof rule.id !== 'string' || !rule.id.trim() || ids.has(rule.id) ||
                    !['cpu', 'disk', 'memory'].includes(rule.resource) ||
                    !['cpu.observedNonIdlePercent', 'disk.responseP95Milliseconds',
                        'memory.availablePercent', 'memory.hardFaultsPerSecond'].includes(rule.metric) ||
                    !rule.metric.startsWith(`${rule.resource}.`) ||
                    ![0, 1].includes(rule.direction) || !Number.isFinite(rule.threshold) ||
                    !Number.isFinite(rule.pointsPerUnit) || rule.pointsPerUnit < 0 ||
                    !Number.isFinite(rule.maximumPoints) || rule.maximumPoints < 0 || rule.maximumPoints > 100)
                    throw new Error('示意評分規則無效。');
                ids.add(rule.id);
            }
        }

        const durations = [0];
        for (const bucket of data.buckets) {
            const o = bucket.observations;
            if (!o || !Array.isArray(bucket.diskResponseBins)) throw new Error('時間格線資料不完整。');
            for (const key of ['durationSeconds', 'observedCoreSeconds', 'observedReadyThreadSeconds',
                'memorySamples', 'observedHardFaults', 'observedNetworkSendBytes',
                'observedNetworkReceiveBytes', 'observedTcpRetransmitEvents', 'observedDiskReadBytes',
                'observedDiskWriteBytes', 'observedDiskCompletions', 'diskResponseSamples'])
                number(o[key], key);
            for (const key of ['observedNonIdlePercent', 'minimumAvailableMiB'])
                number(o[key], key, true);
            if ((o.observedCoreSeconds === 0) !== (o.observedNonIdlePercent === null))
                throw new Error('CPU 已觀察時間與比例不一致。');
            if (o.durationSeconds <= 0 || o.durationSeconds > data.bucketSeconds)
                throw new Error('時間格線長度不正確。');
            durations.push(durations.at(-1) + o.durationSeconds);
            for (const bin of bucket.diskResponseBins) {
                number(bin.upperBoundMicroseconds, '直方圖上界', true);
                if (!Number.isSafeInteger(bin.count) || bin.count <= 0)
                    throw new Error('直方圖計數無效。');
            }
            if (bucket.diskResponseBins.reduce((sum, bin) => sum + bin.count, 0) !== o.diskResponseSamples)
                throw new Error('磁碟延遲樣本數與直方圖不一致。');
        }

        const processes = data.processes.map(p => {
            if (!Number.isSafeInteger(p.processId) || p.processId < 0 ||
                !Array.isArray(p.samples) || !Array.isArray(p.lifetimes))
                throw new Error('程序資料不完整。');
            for (const life of p.lifetimes) {
                for (const offset of [life.startSeconds, life.endSeconds])
                    if (offset !== null && (typeof offset !== 'number' || !Number.isFinite(offset)))
                        throw new Error('程序生命週期時間無效。');
                if (life.startSeconds !== null && life.endSeconds !== null && life.endSeconds < life.startSeconds)
                    throw new Error('程序生命週期時間倒序。');
                if (life.imageName !== null && typeof life.imageName !== 'string')
                    throw new Error('程序名稱無效。');
            }
            const indexes = [], running = [0], ready = [0], waiting = [0];
            function addSample(bucket, runningSeconds, readySeconds, waitingSeconds) {
                if (!Number.isInteger(bucket) || bucket < 0 ||
                    bucket >= data.buckets.length || bucket <= (indexes.at(-1) ?? -1))
                    throw new Error('程序樣本的格線索引無效。');
                number(runningSeconds, 'runningSeconds'); number(readySeconds, 'readySeconds');
                number(waitingSeconds, 'waitingSeconds');
                indexes.push(bucket);
                running.push(running.at(-1) + runningSeconds);
                ready.push(ready.at(-1) + readySeconds);
                waiting.push(waiting.at(-1) + waitingSeconds);
            }
            if (data.schemaVersion === 1) {
                for (const sample of p.samples)
                    addSample(sample.bucket, sample.runningSeconds, sample.readySeconds, sample.waitingSeconds);
            } else {
                if (p.samples.length % 4 !== 0) throw new Error('程序樣本資料不完整。');
                for (let i = 0; i < p.samples.length; i += 4)
                    addSample(p.samples[i], p.samples[i + 1], p.samples[i + 2], p.samples[i + 3]);
            }
            let network = null;
            if (p.networkSamples !== undefined) {
                if (!Array.isArray(p.networkSamples) || p.networkSamples.length % 3 !== 0)
                    throw new Error('程序網路樣本資料不完整。');
                const indexes = [], send = [0], receive = [0];
                for (let i = 0; i < p.networkSamples.length; i += 3) {
                    const bucket = p.networkSamples[i], sent = p.networkSamples[i + 1], received = p.networkSamples[i + 2];
                    if (!Number.isInteger(bucket) || bucket < 0 ||
                        bucket >= data.buckets.length || bucket <= (indexes.at(-1) ?? -1))
                        throw new Error('程序網路樣本的格線索引無效。');
                    number(sent, 'networkSendBytes'); number(received, 'networkReceiveBytes');
                    indexes.push(bucket); send.push(send.at(-1) + sent); receive.push(receive.at(-1) + received);
                }
                network = { indexes, send, receive };
            }
            let gpu = null;
            if (p.gpuSamples !== undefined) {
                if (!Array.isArray(p.gpuSamples) || p.gpuSamples.length % 2 !== 0)
                    throw new Error('程序 GPU 樣本資料不完整。');
                const indexes = [], seconds = [0];
                for (let i = 0; i < p.gpuSamples.length; i += 2) {
                    const bucket = p.gpuSamples[i], value = p.gpuSamples[i + 1];
                    if (!Number.isInteger(bucket) || bucket < 0 ||
                        bucket >= data.buckets.length || bucket <= (indexes.at(-1) ?? -1))
                        throw new Error('程序 GPU 樣本的格線索引無效。');
                    number(value, 'gpuEngineSeconds');
                    indexes.push(bucket); seconds.push(seconds.at(-1) + value);
                }
                gpu = { indexes, seconds };
            }
            let memory = null;
            if (p.memorySamples !== undefined) {
                if (!Array.isArray(p.memorySamples) || p.memorySamples.length % 4 !== 0)
                    throw new Error('程序記憶體樣本資料不完整。');
                const indexes = [], working = [], privateWorking = [], counts = [];
                for (let i = 0; i < p.memorySamples.length; i += 4) {
                    const bucket = p.memorySamples[i], ws = p.memorySamples[i + 1],
                        privateWs = p.memorySamples[i + 2], count = p.memorySamples[i + 3];
                    if (!Number.isInteger(bucket) || bucket < 0 ||
                        bucket >= data.buckets.length || bucket <= (indexes.at(-1) ?? -1))
                        throw new Error('程序記憶體樣本的格線索引無效。');
                    number(ws, 'workingSetMiB'); number(privateWs, 'privateWorkingSetMiB');
                    if (!Number.isSafeInteger(count) || count <= 0)
                        throw new Error('程序記憶體快照數量無效。');
                    indexes.push(bucket); working.push(ws); privateWorking.push(privateWs); counts.push(count);
                }
                memory = { indexes, working, privateWorking, counts };
            }
            let disk = null;
            if (p.diskSamples !== undefined) {
                if (!Array.isArray(p.diskSamples) || p.diskSamples.length % 3 !== 0)
                    throw new Error('程序磁碟樣本資料不完整。');
                const indexes = [], read = [0], write = [0];
                for (let i = 0; i < p.diskSamples.length; i += 3) {
                    const bucket = p.diskSamples[i], readBytes = p.diskSamples[i + 1], writeBytes = p.diskSamples[i + 2];
                    if (!Number.isInteger(bucket) || bucket < 0 ||
                        bucket >= data.buckets.length || bucket <= (indexes.at(-1) ?? -1))
                        throw new Error('程序磁碟樣本的格線索引無效。');
                    number(readBytes, 'processDiskReadBytes'); number(writeBytes, 'processDiskWriteBytes');
                    indexes.push(bucket); read.push(read.at(-1) + readBytes); write.push(write.at(-1) + writeBytes);
                }
                disk = { indexes, read, write };
            }
            let hardFault = null;
            if (p.hardFaultSamples !== undefined) {
                if (!Array.isArray(p.hardFaultSamples) || p.hardFaultSamples.length % 3 !== 0)
                    throw new Error('程序 hard fault 樣本資料不完整。');
                const indexes = [], counts = [0], bytes = [0];
                for (let i = 0; i < p.hardFaultSamples.length; i += 3) {
                    const bucket = p.hardFaultSamples[i], count = p.hardFaultSamples[i + 1], size = p.hardFaultSamples[i + 2];
                    if (!Number.isInteger(bucket) || bucket < 0 ||
                        bucket >= data.buckets.length || bucket <= (indexes.at(-1) ?? -1))
                        throw new Error('程序 hard fault 樣本的格線索引無效。');
                    if (!Number.isSafeInteger(count) || count <= 0)
                        throw new Error('程序 hard fault 計數無效。');
                    number(size, 'processHardFaultBytes');
                    indexes.push(bucket); counts.push(counts.at(-1) + count); bytes.push(bytes.at(-1) + size);
                }
                hardFault = { indexes, counts, bytes };
            }
            return { processId: p.processId, lifetimes: p.lifetimes, indexes, running, ready, waiting,
                network, gpu, memory, disk, hardFault };
        });

        if (data.processHardFaultQuality !== undefined) {
            const quality = data.processHardFaultQuality;
            if (!quality || ['eventCount', 'resolvedThreadCount', 'unresolvedThreadCount']
                .some(key => !Number.isSafeInteger(quality[key]) || quality[key] < 0) ||
                quality.resolvedThreadCount + quality.unresolvedThreadCount !== quality.eventCount)
                throw new Error('程序 hard fault 資料品質無效。');
        }
        if (data.processDiskIoQuality !== undefined) {
            const quality = data.processDiskIoQuality;
            if (!quality || ['readWriteCompletionCount', 'resolvedIssuingThreadCount',
                'missingIssuingThreadIdCount', 'unresolvedIssuingThreadCount', 'missingTransferSizeCount']
                .some(key => !Number.isSafeInteger(quality[key]) || quality[key] < 0) ||
                quality.resolvedIssuingThreadCount + quality.missingIssuingThreadIdCount +
                    quality.unresolvedIssuingThreadCount !== quality.readWriteCompletionCount ||
                quality.missingTransferSizeCount > quality.resolvedIssuingThreadCount)
                throw new Error('程序磁碟資料品質無效。');
        }
        if (data.processMemoryQuality !== undefined) {
            const quality = data.processMemoryQuality;
            if (!quality || !Number.isSafeInteger(quality.snapshotEventCount) || quality.snapshotEventCount < 0 ||
                !Number.isSafeInteger(quality.processSamples) || quality.processSamples < 0 ||
                !Number.isSafeInteger(quality.pageSizeBytes) || quality.pageSizeBytes < 0)
                throw new Error('程序記憶體資料品質無效。');
        }
        if (data.gpuProcessQuality !== undefined) {
            if (!data.gpuProcessQuality || ['missingProcessCount', 'incompleteCount', 'invalidIntervalCount']
                .some(key => !Number.isSafeInteger(data.gpuProcessQuality[key]) || data.gpuProcessQuality[key] < 0))
                throw new Error('GPU 程序區間資料品質無效。');
        }
        for (const engine of data.gpuEngines) {
            if (!Array.isArray(engine.busySeconds) || engine.busySeconds.length !== data.buckets.length ||
                typeof engine.name !== 'string' || !Number.isSafeInteger(engine.adapterId) ||
                !Number.isSafeInteger(engine.nodeOrdinal))
                throw new Error('GPU Node 資料不完整。');
            for (const value of engine.busySeconds) number(value, 'GPU 忙碌時間', true);
        }
        if (data.cpuProcessors !== undefined) {
            if (!Array.isArray(data.cpuProcessors)) throw new Error('處理器資料不完整。');
            for (const cpu of data.cpuProcessors) {
                if (!Number.isInteger(cpu.processorNumber) || cpu.processorNumber < 0 ||
                    !Array.isArray(cpu.observedSeconds) || !Array.isArray(cpu.busySeconds) ||
                    cpu.observedSeconds.length !== data.buckets.length || cpu.busySeconds.length !== data.buckets.length)
                    throw new Error('處理器格線無效。');
                for (const value of cpu.observedSeconds) number(value, '處理器觀察時間');
                for (const value of cpu.busySeconds) number(value, '處理器忙碌時間');
            }
        }
        if (data.cpuFrequency !== undefined) {
            const frequency = data.cpuFrequency;
            if (!frequency || !Number.isSafeInteger(frequency.eventCount) || frequency.eventCount < 0 ||
                !Number.isSafeInteger(frequency.invalidDurationCount) || frequency.invalidDurationCount < 0 ||
                !Array.isArray(frequency.processors))
                throw new Error('處理器頻率資料不完整。');
            for (const cpu of frequency.processors) {
                if (!Number.isSafeInteger(cpu.group) || cpu.group < 0 ||
                    !Number.isSafeInteger(cpu.number) || cpu.number < 0 ||
                    !Array.isArray(cpu.observedSeconds) || !Array.isArray(cpu.frequencyPercentSeconds) ||
                    cpu.observedSeconds.length !== data.buckets.length ||
                    cpu.frequencyPercentSeconds.length !== data.buckets.length)
                    throw new Error('處理器頻率格線無效。');
                for (const value of cpu.observedSeconds) number(value, '頻率觀察時間');
                for (const value of cpu.frequencyPercentSeconds) number(value, '頻率加權值');
            }
        }
        if (data.interruptProcessors !== undefined) {
            if (!Array.isArray(data.interruptProcessors)) throw new Error('中斷資料不完整。');
            for (const cpu of data.interruptProcessors) {
                if (!Number.isInteger(cpu.processor) || cpu.processor < 0 ||
                    !Array.isArray(cpu.isrSeconds) || !Array.isArray(cpu.dpcSeconds) ||
                    !Array.isArray(cpu.longDpcCompletions) ||
                    [cpu.isrSeconds, cpu.dpcSeconds, cpu.longDpcCompletions].some(x => x.length !== data.buckets.length))
                    throw new Error('中斷格線無效。');
                for (const value of cpu.isrSeconds) number(value, 'ISR 時間', true);
                for (const value of cpu.dpcSeconds) number(value, 'DPC 時間', true);
                if (cpu.longDpcCompletions.some(x => !Number.isSafeInteger(x) || x < 0))
                    throw new Error('長 DPC 計數無效。');
            }
        }
        if (data.energyMeters !== undefined) {
            if (!Array.isArray(data.energyMeters)) throw new Error('能源計量資料不完整。');
            for (const meter of data.energyMeters) {
                if (typeof meter.meterId !== 'string' || !/^\d+$/.test(meter.meterId) ||
                    !Array.isArray(meter.energyMillijoules) || !Array.isArray(meter.observedSeconds) ||
                    meter.energyMillijoules.length !== data.buckets.length ||
                    meter.observedSeconds.length !== data.buckets.length)
                    throw new Error('能源計量格線無效。');
                for (const value of meter.energyMillijoules) number(value, '計量耗能');
                for (const value of meter.observedSeconds) number(value, '計量觀察時間');
            }
        }
        if (data.events !== undefined) {
            const events = data.events;
            if (!events || !events.quality) throw new Error('事件資料不完整。');
            for (const key of ['audioGlitchRelated', 'gpuTdrRelated', 'whea', 'networkDiagnostics', 'storageDiagnostics', 'mmcssRelated']) {
                if (events[key] === undefined && ['networkDiagnostics', 'storageDiagnostics', 'mmcssRelated'].includes(key)) continue;
                if (!Array.isArray(events[key])) throw new Error(`事件類別 ${key} 無效。`);
                for (const item of events[key]) {
                    if (typeof item.kind !== 'string' || !Array.isArray(item.counts) ||
                        item.counts.length !== data.buckets.length ||
                        item.counts.some(n => !Number.isSafeInteger(n) || n < 0))
                        throw new Error(`事件類別 ${key} 的格線無效。`);
                }
            }
            for (const key of ['usbVideoFrames', 'usbErrors']) {
                if (!Array.isArray(events[key]) || events[key].length !== data.buckets.length ||
                    events[key].some(n => !Number.isSafeInteger(n) || n < 0))
                    throw new Error(`事件類別 ${key} 的格線無效。`);
            }
            for (const key of ['audioEvents', 'audioDecodeIncomplete', 'gpuTdrEvents',
                'gpuTdrDecodeIncomplete', 'wheaEvents', 'wheaDecodeIncomplete'])
                if (!Number.isSafeInteger(events.quality[key]) || events.quality[key] < 0)
                    throw new Error(`事件資料品質 ${key} 無效。`);
            for (const [series, count, incomplete] of [
                ['networkDiagnostics', 'networkEvents', 'networkDecodeIncomplete'],
                ['storageDiagnostics', 'storageEvents', 'storageDecodeIncomplete'],
                ['mmcssRelated', 'mmcssEvents', 'mmcssDecodeIncomplete']
            ]) if (events[series] !== undefined)
                for (const key of [count, incomplete])
                    if (!Number.isSafeInteger(events.quality[key]) || events.quality[key] < 0)
                        throw new Error(`事件資料品質 ${key} 無效。`);
        }
        const { processes: _, ...report } = data;
        return { data: report, durations, processes };
    }

    function lowerBound(values, target) {
        let lo = 0, hi = values.length;
        while (lo < hi) {
            const mid = Math.floor((lo + hi) / 2);
            if (values[mid] < target) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    function analyze(model, start, end) {
        const { data, durations, processes } = model;
        if (!Number.isInteger(start) || !Number.isInteger(end) || start < 0 ||
            start >= end || end > data.buckets.length)
            throw new Error('視窗格線範圍無效。');
        let observed = 0, busy = 0, ready = 0, memory = null, memorySamples = 0;
        let send = 0, receive = 0, retransmits = 0, read = 0, write = 0, completions = 0, faults = 0;
        const bins = new Map();
        for (let i = start; i < end; i++) {
            const bucket = data.buckets[i], o = bucket.observations;
            observed += o.observedCoreSeconds;
            if (o.observedNonIdlePercent !== null) busy += o.observedCoreSeconds * o.observedNonIdlePercent / 100;
            ready += o.observedReadyThreadSeconds;
            if (o.minimumAvailableMiB !== null) memory = memory === null ? o.minimumAvailableMiB : Math.min(memory, o.minimumAvailableMiB);
            memorySamples += o.memorySamples;
            send += o.observedNetworkSendBytes; receive += o.observedNetworkReceiveBytes;
            retransmits += o.observedTcpRetransmitEvents; read += o.observedDiskReadBytes;
            write += o.observedDiskWriteBytes; completions += o.observedDiskCompletions; faults += o.observedHardFaults;
            for (const bin of bucket.diskResponseBins)
                bins.set(bin.upperBoundMicroseconds, (bins.get(bin.upperBoundMicroseconds) ?? 0) + bin.count);
        }
        const sortedBins = [...bins].sort((a, b) => a[0] === null ? 1 : b[0] === null ? -1 : a[0] - b[0]);
        const samples = sortedBins.reduce((sum, item) => sum + item[1], 0);
        let cumulative = 0, p95 = null, overflow = false;
        for (const [upper, count] of sortedBins) {
            cumulative += count;
            if (cumulative >= Math.ceil(samples * .95)) {
                overflow = upper === null;
                p95 = upper === null ? null : upper / 1000;
                break;
            }
        }

        const duration = durations[end] - durations[start];
        const ranking = [];
        for (const p of processes) {
            const first = lowerBound(p.indexes, start), last = lowerBound(p.indexes, end);
            const running = p.running[last] - p.running[first];
            const processReady = p.ready[last] - p.ready[first];
            const waiting = p.waiting[last] - p.waiting[first];
            const netFirst = p.network ? lowerBound(p.network.indexes, start) : 0;
            const netLast = p.network ? lowerBound(p.network.indexes, end) : 0;
            const send = p.network ? p.network.send[netLast] - p.network.send[netFirst] : null;
            const receive = p.network ? p.network.receive[netLast] - p.network.receive[netFirst] : null;
            const gpuFirst = p.gpu ? lowerBound(p.gpu.indexes, start) : 0;
            const gpuLast = p.gpu ? lowerBound(p.gpu.indexes, end) : 0;
            const gpuSeconds = p.gpu ? p.gpu.seconds[gpuLast] - p.gpu.seconds[gpuFirst] : null;
            const memoryFirst = p.memory ? lowerBound(p.memory.indexes, start) : 0;
            const memoryLast = p.memory ? lowerBound(p.memory.indexes, end) : 0;
            let workingSetPeak = null, privateWorkingSetPeak = null, memorySnapshotCount = 0;
            if (p.memory) for (let i = memoryFirst; i < memoryLast; i++) {
                workingSetPeak = Math.max(workingSetPeak ?? 0, p.memory.working[i]);
                privateWorkingSetPeak = Math.max(privateWorkingSetPeak ?? 0, p.memory.privateWorking[i]);
                memorySnapshotCount += p.memory.counts[i];
            }
            const diskFirst = p.disk ? lowerBound(p.disk.indexes, start) : 0;
            const diskLast = p.disk ? lowerBound(p.disk.indexes, end) : 0;
            const diskReadBytes = p.disk ? p.disk.read[diskLast] - p.disk.read[diskFirst] : null;
            const diskWriteBytes = p.disk ? p.disk.write[diskLast] - p.disk.write[diskFirst] : null;
            const faultFirst = p.hardFault ? lowerBound(p.hardFault.indexes, start) : 0;
            const faultLast = p.hardFault ? lowerBound(p.hardFault.indexes, end) : 0;
            const processHardFaults = p.hardFault ? p.hardFault.counts[faultLast] - p.hardFault.counts[faultFirst] : null;
            if (running === 0 && processReady === 0 && waiting === 0 && (send ?? 0) === 0 &&
                (receive ?? 0) === 0 && (gpuSeconds ?? 0) === 0 &&
                workingSetPeak === null && (diskReadBytes ?? 0) === 0 && (diskWriteBytes ?? 0) === 0 &&
                (processHardFaults ?? 0) === 0) continue;
            const candidates = p.lifetimes.filter(l =>
                (l.startSeconds === null || l.startSeconds < durations[end]) &&
                (l.endSeconds === null || l.endSeconds > durations[start]));
            ranking.push({ processId: p.processId, name: candidates.length === 1 ? candidates[0].imageName : null,
                ambiguous: candidates.length > 1, running, ready: processReady, waiting,
                cpuPercentOfOneCore: 100 * running / duration, networkSendBytes: send, networkReceiveBytes: receive,
                gpuEngineSeconds: gpuSeconds, workingSetPeakMiB: workingSetPeak,
                privateWorkingSetPeakMiB: privateWorkingSetPeak, memorySnapshotCount,
                diskReadBytes, diskWriteBytes, hardFaults: processHardFaults });
        }
        ranking.sort((a, b) => b.running - a.running || a.processId - b.processId);
        const gpu = data.gpuEngines.map(engine => {
            let sum = 0, missing = false;
            for (let i = start; i < end; i++) {
                if (engine.busySeconds[i] === null) missing = true;
                else sum += engine.busySeconds[i];
            }
            return { adapterId: engine.adapterId, nodeOrdinal: engine.nodeOrdinal, name: engine.name,
                observedBusyPercent: missing ? null : 100 * sum / duration };
        });
        const cores = data.cpuProcessors?.map(cpu => {
            let observed = 0, busy = 0;
            for (let i = start; i < end; i++) {
                observed += cpu.observedSeconds[i]; busy += cpu.busySeconds[i];
            }
            return { processorNumber: cpu.processorNumber, observedSeconds: observed,
                observedNonIdlePercent: observed > 0 ? 100 * busy / observed : null };
        }) ?? null;
        let frequencySeconds = 0, frequencyWeighted = 0;
        for (const cpu of data.cpuFrequency?.processors ?? []) {
            for (let i = start; i < end; i++) {
                frequencySeconds += cpu.observedSeconds[i];
                frequencyWeighted += cpu.frequencyPercentSeconds[i];
            }
        }
        const frequencyPercent = frequencySeconds > 0 ? frequencyWeighted / frequencySeconds : null;
        let isrSeconds = null, dpcSeconds = null, longDpcCompletions = null;
        for (const cpu of data.interruptProcessors ?? []) {
            longDpcCompletions ??= 0;
            for (let i = start; i < end; i++) {
                if (cpu.isrSeconds[i] !== null) isrSeconds = (isrSeconds ?? 0) + cpu.isrSeconds[i];
                if (cpu.dpcSeconds[i] !== null) dpcSeconds = (dpcSeconds ?? 0) + cpu.dpcSeconds[i];
                longDpcCompletions += cpu.longDpcCompletions[i];
            }
        }
        const energy = data.energyMeters?.map(meter => {
            let millijoules = 0, observed = 0;
            for (let i = start; i < end; i++) {
                millijoules += meter.energyMillijoules[i]; observed += meter.observedSeconds[i];
            }
            return { meterId: meter.meterId, meanMilliwatts: observed > 0 ? millijoules / observed : null };
        }) ?? null;
        const sum = values => {
            let total = 0;
            for (let i = start; i < end; i++) total += values[i];
            return total;
        };
        const eventCounts = data.events ? {
            audioGlitchRelated: data.events.audioGlitchRelated.map(item => ({ kind: item.kind, count: sum(item.counts) })),
            gpuTdrRelated: data.events.gpuTdrRelated.map(item => ({ kind: item.kind, count: sum(item.counts) })),
            whea: data.events.whea.map(item => ({ kind: item.kind, count: sum(item.counts) })),
            networkDiagnostics: data.events.networkDiagnostics?.map(item => ({ kind: item.kind, count: sum(item.counts) })) ?? null,
            storageDiagnostics: data.events.storageDiagnostics?.map(item => ({ kind: item.kind, count: sum(item.counts) })) ?? null,
            mmcssRelated: data.events.mmcssRelated?.map(item => ({ kind: item.kind, count: sum(item.counts) })) ?? null,
            usbVideoFrames: sum(data.events.usbVideoFrames), usbErrors: sum(data.events.usbErrors)
        } : null;
        return { start, end, duration, observedCoreSeconds: observed,
            observedNonIdlePercent: observed > 0 ? 100 * busy / observed : null,
            observedReadySeconds: ready, minimumAvailableMiB: memory,
            memoryAvailablePercent: memory !== null && data.usableMemoryMiB > 0
                ? 100 * memory / data.usableMemoryMiB : null,
            memorySamples, hardFaults: faults,
            networkSendBytes: send, networkReceiveBytes: receive, tcpRetransmitEvents: retransmits,
            diskReadBytes: read, diskWriteBytes: write, diskCompletions: completions,
            diskResponseSamples: samples, diskResponseP95Milliseconds: p95, diskResponseP95Overflow: overflow,
            ranking, gpu, cores, frequencyPercent, isrSeconds, dpcSeconds, longDpcCompletions, energy, events: eventCounts };
    }

    function roundEven(value) {
        const floor = Math.floor(value);
        return value - floor === .5 ? (floor % 2 === 0 ? floor : floor + 1) : Math.round(value);
    }

    function score(result, evidence, config) {
        const metrics = {
            'cpu.observedNonIdlePercent': { value: result.observedNonIdlePercent, incomplete: evidence.cpu.isKnownIncomplete },
            'disk.responseP95Milliseconds': { value: result.diskResponseP95Milliseconds, incomplete: evidence.disk.isKnownIncomplete },
            'memory.availablePercent': { value: result.memoryAvailablePercent, incomplete: evidence.memory.isKnownIncomplete },
            'memory.hardFaultsPerSecond': {
                value: result.hardFaults > 0 ? result.hardFaults / result.duration : null,
                incomplete: evidence.hardFault.isKnownIncomplete
            }
        };
        const resources = new Map(), deductions = [];
        for (const rule of config.rules) {
            const resource = resources.get(rule.resource) ?? { resource: rule.resource, totalRules: 0, evaluatedRules: 0, penalty: 0 };
            resources.set(rule.resource, resource);
            resource.totalRules++;
            const metric = metrics[rule.metric];
            if (metric.incomplete || metric.value === null) continue;
            resource.evaluatedRules++;
            const excess = Math.max(0, rule.direction === 0 ? metric.value - rule.threshold : rule.threshold - metric.value);
            const raw = rule.pointsPerUnit === 0 ? 0 : Math.min(rule.maximumPoints, excess * rule.pointsPerUnit);
            if (raw < 1) continue;
            const points = roundEven(raw);
            resource.penalty = Math.min(100, resource.penalty + points);
            deductions.push({ ruleId: rule.id, resource: rule.resource, metric: rule.metric,
                value: metric.value, points, threshold: rule.threshold });
        }
        const rows = [...resources.values()].map(r => ({
            resource: r.resource, score: r.evaluatedRules ? 100 - r.penalty : null,
            evaluatedRules: r.evaluatedRules, totalRules: r.totalRules
        }));
        const values = rows.filter(r => r.score !== null).map(r => r.score);
        const total = values.length ? roundEven(config.worstWeight * Math.min(...values) +
            (1 - config.worstWeight) * values.reduce((a, b) => a + b, 0) / values.length) : null;
        return { score: total, isPartial: rows.some(r => r.evaluatedRules < r.totalRules),
            resources: rows, deductions: deductions.sort((a, b) => b.points - a.points) };
    }

    function forEachWindowScore(model, width, config, visit) {
        if (!Number.isInteger(width) || width <= 0) throw new Error('掃描視窗長度無效。');
        const buckets = model.data.buckets, bins = new Map();
        const bounds = [...new Set(buckets.flatMap(b => b.diskResponseBins.map(bin => bin.upperBoundMicroseconds)))]
            .sort((a, b) => a === null ? 1 : b === null ? -1 : a - b);
        let observed = 0, busy = 0, cpuBuckets = 0, samples = 0, duration = 0, hardFaults = 0, minimumHead = 0;
        const minimumIndexes = [];
        function adjust(bucket, direction, index) {
            const o = bucket.observations;
            duration += direction * o.durationSeconds;
            hardFaults += direction * o.observedHardFaults;
            if (direction > 0 && o.minimumAvailableMiB !== null) {
                while (minimumIndexes.length > minimumHead &&
                    buckets[minimumIndexes.at(-1)].observations.minimumAvailableMiB >= o.minimumAvailableMiB)
                    minimumIndexes.pop();
                minimumIndexes.push(index);
            } else if (direction < 0 && minimumIndexes[minimumHead] === index) {
                minimumHead++;
            }
            observed += direction * o.observedCoreSeconds;
            if (o.observedNonIdlePercent !== null) {
                busy += direction * o.observedCoreSeconds * o.observedNonIdlePercent / 100;
                cpuBuckets += direction;
            }
            for (const bin of bucket.diskResponseBins) {
                bins.set(bin.upperBoundMicroseconds, (bins.get(bin.upperBoundMicroseconds) ?? 0) + direction * bin.count);
                samples += direction * bin.count;
            }
        }
        for (let position = 0; position < buckets.length; position++) {
            adjust(buckets[position], 1, position);
            if (position >= width) adjust(buckets[position - width], -1, position - width);
            let cumulative = 0, p95 = null;
            if (samples > 0) for (const upper of bounds) {
                cumulative += bins.get(upper) ?? 0;
                if (cumulative >= Math.ceil(samples * .95)) {
                    p95 = upper === null ? null : upper / 1000;
                    break;
                }
            }
            const minimumAvailableMiB = minimumHead < minimumIndexes.length
                ? buckets[minimumIndexes[minimumHead]].observations.minimumAvailableMiB : null;
            const memoryAvailablePercent = minimumAvailableMiB !== null && model.data.usableMemoryMiB > 0
                ? 100 * minimumAvailableMiB / model.data.usableMemoryMiB : null;
            const result = score({ duration, hardFaults, memoryAvailablePercent,
                observedNonIdlePercent: cpuBuckets > 0 ? 100 * busy / observed : null,
                diskResponseP95Milliseconds: p95 }, model.data.evidence, config);
            visit(result, position);
        }
    }

    function scoreSeries(model, width, config) {
        const series = [];
        forEachWindowScore(model, width, config, result => series.push(result.score));
        return series;
    }

    function scan(model, width, config) {
        const episodes = [];
        forEachWindowScore(model, width, config, (result, position) => {
            if (!result.deductions.length) return;
            const signature = result.deductions.map(item => item.ruleId).sort().join('\0');
            let episode = episodes.at(-1);
            if (!episode || episode.lastPosition !== position - 1 || episode.signature !== signature) {
                episode = { firstPosition: position, lastPosition: position, worstPosition: position,
                    score: result.score, isPartial: result.isPartial, deductions: result.deductions, signature };
                episodes.push(episode);
            } else {
                episode.lastPosition = position;
                if (result.score < episode.score) {
                    episode.worstPosition = position; episode.score = result.score;
                    episode.isPartial = result.isPartial; episode.deductions = result.deductions;
                }
            }
        });
        return episodes;
    }

    return { prepare, analyze, score, scan, scoreSeries };
})();

if (typeof module !== 'undefined') module.exports = ReportData;
