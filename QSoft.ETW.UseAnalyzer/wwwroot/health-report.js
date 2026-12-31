'use strict';

(() => {
    const el = id => document.getElementById(id);
    const controls = ['previous', 'play', 'next', 'window', 'second', 'minute', 'hour', 'rank-order'];
    let model = null, position = 0, timer = null;
    const format = (value, digits = 1) => value === null ? '未知' : value.toFixed(digits);
    const time = seconds => {
        const n = Math.floor(seconds), h = Math.floor(n / 3600), m = Math.floor(n / 60) % 60, s = n % 60;
        return [h, m, s].map(x => String(x).padStart(2, '0')).join(':');
    };

    function metric(title, lines) {
        const box = document.createElement('div'), label = document.createElement('strong');
        box.className = 'metric'; label.textContent = title; box.append(label);
        for (const line of lines) {
            const row = document.createElement('div');
            row.textContent = line;
            box.append(row);
        }
        return box;
    }

    function scoreConfiguration() {
        const config = model.data.experimentalScoringConfiguration;
        const enabled = el('score-enabled').checked && !!config;
        const cpuRule = config?.rules.find(r => r.metric === 'cpu.observedNonIdlePercent');
        const diskRule = config?.rules.find(r => r.metric === 'disk.responseP95Milliseconds');
        const memoryRule = config?.rules.find(r => r.metric === 'memory.availablePercent');
        const hardFaultRule = config?.rules.find(r => r.metric === 'memory.hardFaultsPerSecond');
        el('cpu-threshold').disabled = !enabled || !cpuRule;
        el('disk-threshold').disabled = !enabled || !diskRule;
        el('memory-threshold').disabled = !enabled || !memoryRule;
        el('hardfault-threshold').disabled = !enabled || !hardFaultRule;
        el('scan').disabled = !enabled;
        if (!enabled) return { config: null, error: null };
        const cpuThreshold = el('cpu-threshold').valueAsNumber, diskThreshold = el('disk-threshold').valueAsNumber,
            memoryThreshold = el('memory-threshold').valueAsNumber,
            hardFaultThreshold = el('hardfault-threshold').valueAsNumber;
        if ((cpuRule && (!Number.isFinite(cpuThreshold) || cpuThreshold < 0 || cpuThreshold > 100)) ||
            (diskRule && (!Number.isFinite(diskThreshold) || diskThreshold < 0)) ||
            (memoryRule && (!Number.isFinite(memoryThreshold) || memoryThreshold < 0 || memoryThreshold > 100)) ||
            (hardFaultRule && (!Number.isFinite(hardFaultThreshold) || hardFaultThreshold < 0)))
            return { config: null, error: '門檻無效：CPU 與可用記憶體比例必須在 0–100，磁碟與 Hard Fault 必須為非負數。' };
        const rules = config.rules.map(rule => ({ ...rule, threshold:
            rule.metric === 'cpu.observedNonIdlePercent' ? cpuThreshold :
                rule.metric === 'disk.responseP95Milliseconds' ? diskThreshold :
                    rule.metric === 'memory.availablePercent' ? memoryThreshold :
                        rule.metric === 'memory.hardFaultsPerSecond' ? hardFaultThreshold : rule.threshold }));
        return { config: { ...config, rules }, error: null };
    }

    function renderScore(result) {
        const { config, error } = scoreConfiguration();
        const enabled = el('score-enabled').checked && !!model.data.experimentalScoringConfiguration;
        if (!enabled) {
            el('score-value').textContent = '—';
            el('score-details').textContent = model.data.experimentalScoringConfiguration ? '尚未啟用；門檻調整只作用於目前頁面。' : '此報告沒有示意評分設定。';
            el('findings').textContent = '尚未啟用。';
            return;
        }
        if (error) {
            el('score-value').textContent = '—';
            el('score-details').textContent = error;
            el('findings').textContent = '無法評分。';
            return;
        }
        const score = ReportData.score(result, model.data.evidence, config);
        el('score-value').textContent = score.score === null ? '未知' : String(score.score);
        const resources = score.resources.map(r => `${r.resource} ${r.score ?? '未知'}（${r.evaluatedRules}/${r.totalRules}）`).join('；');
        el('score-details').textContent = `${score.isPartial ? '部分規則無法評估；' : ''}${resources}。資料完整性仍未知。`;
        const findings = score.deductions.map(d => {
            const unit = ['cpu.observedNonIdlePercent', 'memory.availablePercent'].includes(d.metric) ? '%' :
                d.metric === 'disk.responseP95Milliseconds' ? ' ms' :
                    d.metric === 'memory.hardFaultsPerSecond' ? '/s' : '';
            return `${d.resource}：觀察值 ${format(d.value, 2)}${unit}，門檻 ${format(d.threshold, 2)}${unit}，示意扣 ${d.points} 分。`;
        });
        const first = result.ranking.find(p => p.running > 0);
        if (score.deductions.some(d => d.metric === 'cpu.observedNonIdlePercent') && first) {
            findings.push(`同時段 CPU 排名第一：${first.name ?? `PID ${first.processId}`}；不代表造成問題。`);
        }
        if (score.deductions.some(d => d.metric === 'disk.responseP95Milliseconds')) {
            const diskLeader = result.ranking.slice()
                .filter(p => p.diskReadBytes !== null || p.diskWriteBytes !== null)
                .sort((a, b) => ((b.diskReadBytes ?? 0) + (b.diskWriteBytes ?? 0)) -
                    ((a.diskReadBytes ?? 0) + (a.diskWriteBytes ?? 0)))[0];
            if (diskLeader)
                findings.push(`同時段已映射發出執行緒中的磁碟位元組排名第一：${diskLeader.name ?? `PID ${diskLeader.processId}`}；僅表示關聯流量，不代表造成延遲。`);
            else findings.push('磁碟延遲觸發門檻，但沒有可歸屬至程序的發出執行緒資料。');
        }
        if (score.deductions.some(d => d.metric === 'memory.hardFaultsPerSecond')) {
            const faultLeader = result.ranking.slice().sort((a, b) => (b.hardFaults ?? -1) - (a.hardFaults ?? -1))[0];
            if (faultLeader?.hardFaults > 0)
                findings.push(`同時段 fault 執行緒映射到的 Hard Fault 事件最多：${faultLeader.name ?? `PID ${faultLeader.processId}`}；不代表該程序造成記憶體壓力。`);
            else findings.push('Hard Fault 速率觸發門檻，但沒有可歸屬至程序的 fault 執行緒資料。');
        }
        el('findings').replaceChildren(...(findings.length ? findings : ['沒有達到扣分條件；不代表沒有問題。'])
            .map(text => { const p = document.createElement('p'); p.textContent = text; return p; }));
    }

    function render() {
        if (!model) return;
        const end = position + 1, start = Math.max(0, end - Number(el('window').value));
        const result = ReportData.analyze(model, start, end);
        renderScore(result);
        const mbps = bytes => (bytes / result.duration / 1048576).toFixed(2);
        const p95 = result.diskResponseP95Overflow ? '超出範圍' :
            result.diskResponseP95Milliseconds === null ? '無樣本' : `${format(result.diskResponseP95Milliseconds, 2)} ms`;
        const gpuRows = result.gpu.slice().sort((a, b) => (b.observedBusyPercent ?? -1) - (a.observedBusyPercent ?? -1))
            .slice(0, 4).map(g => `Adapter ${g.adapterId} / Node ${g.nodeOrdinal} ${g.name}：${format(g.observedBusyPercent)}${g.observedBusyPercent === null ? '' : '%'}`);
        if (!gpuRows.length) gpuRows.push('無 Node 資料；不代表閒置。');
        const eventTotal = series => series.reduce((sum, item) => sum + item.count, 0);
        const eventDetails = (title, series) => {
            if (series === null) return `${title}：此報告未提供`;
            const active = series.filter(item => item.count > 0).map(item => `${item.kind} ${item.count}`).join('、');
            return `${title}：${active || '0 個已觀察事件'}`;
        };
        const mediaRows = result.events ? [
            `Audio Glitch 相關：${eventTotal(result.events.audioGlitchRelated)} 個已觀察事件（不是故障次數）`,
            `USBVideo 畫面：${result.events.usbVideoFrames} 個已觀察事件`,
            `USB 錯誤：${result.events.usbErrors} 個事件（所有裝置）`,
            eventDetails('MMCSS 相關', result.events.mmcssRelated)
        ] : ['此報告沒有音訊／相機事件資料。'];
        if (result.events)
            gpuRows.push(`TDR 相關：${eventTotal(result.events.gpuTdrRelated)} 個已觀察事件（不是 TDR 次數）`);
        el('metrics').replaceChildren(
            metric('CPU', [`已觀察非 Idle：${format(result.observedNonIdlePercent)}${result.observedNonIdlePercent === null ? '' : '%'}`,
                `Ready：${format(result.observedReadySeconds, 3)} 秒（已觀察）`,
                `DeliveredFrequency 加權平均：${format(result.frequencyPercent)}${result.frequencyPercent === null ? '' : '%'}（不等於節流）`]),
            metric('記憶體', [`可用快照最低：${format(result.minimumAvailableMiB)}${result.minimumAvailableMiB === null ? '' : ' MiB'}`,
                `可用記憶體比例最低：${format(result.memoryAvailablePercent)}${result.memoryAvailablePercent === null ? '' : '%'}`,
                `快照：${result.memorySamples}；HardFault：${result.hardFaults} 個已觀察事件`]),
            metric('網路', [`傳送：${mbps(result.networkSendBytes)} MiB/s`, `接收：${mbps(result.networkReceiveBytes)} MiB/s`,
                `TCP 重傳：${result.tcpRetransmitEvents} 個已觀察事件`,
                result.events ? `${eventDetails('TCPIP 診斷', result.events.networkDiagnostics)}（事件不等於封包）` : '未提供 TCPIP 診斷']),
            metric('磁碟', [`讀取：${mbps(result.diskReadBytes)} MiB/s；寫入：${mbps(result.diskWriteBytes)} MiB/s`,
                `完成事件延遲 p95：${p95}（${result.diskResponseSamples} 樣本）`,
                result.events ? `${eventDetails('儲存診斷', result.events.storageDiagnostics)}（Reset/Retry 不必然失敗）` : '未提供儲存診斷']),
            metric('GPU Node', gpuRows),
            metric('音訊／相機', mediaRows),
            metric('硬體事件', result.events ? [`WHEA：${eventTotal(result.events.whea)} 個已觀察事件`] : ['此報告沒有 WHEA 事件資料。']));
        el('metrics').append(metric('中斷（已觀察區間）', [
            `ISR 時間總和：${format(result.isrSeconds, 3)} 秒`,
            `DPC 時間總和：${format(result.dpcSeconds, 3)} 秒`,
            `超過 100 µs 的 DPC 完成事件：${result.longDpcCompletions ?? '未知'}`
        ]));
        el('metrics').append(metric('能源計量通道', result.energy?.length
            ? result.energy.map(meter => `${meter.meterId}：${format(meter.meanMilliwatts)}${meter.meanMilliwatts === null ? '' : ' mW'}`)
            : ['沒有通道資料；不代表沒有耗能。']));
        el('cores').replaceChildren(...(result.cores?.length ? result.cores.map(core =>
            `CPU ${core.processorNumber}：${format(core.observedNonIdlePercent)}${core.observedNonIdlePercent === null ? '' : '%'}`) :
            ['此報告未提供每處理器資料。']).map(text => {
                const item = document.createElement('span'); item.textContent = text; return item;
            }));

        const order = el('rank-order').value;
        const field = { cpu: 'running', ready: 'ready', waiting: 'waiting',
            send: 'networkSendBytes', receive: 'networkReceiveBytes', gpu: 'gpuEngineSeconds',
            'disk-read': 'diskReadBytes', 'disk-write': 'diskWriteBytes', 'hard-faults': 'hardFaults',
            memory: 'privateWorkingSetPeakMiB' }[order];
        const sorted = result.ranking.slice().sort((a, b) => {
            const av = a[field], bv = b[field];
            return (bv ?? -1) - (av ?? -1) || a.processId - b.processId;
        });
        const rows = sorted.slice(0, 30).map(p => {
            const tr = document.createElement('tr');
            const values = [p.name ?? (p.ambiguous ? '生命週期不唯一' : '名稱未知'), p.processId,
                `${format(p.cpuPercentOfOneCore)}%`, format(p.running, 3), format(p.ready, 3), format(p.waiting, 3),
                p.networkSendBytes === null ? '未知' : mbps(p.networkSendBytes),
                p.networkReceiveBytes === null ? '未知' : mbps(p.networkReceiveBytes),
                p.diskReadBytes === null ? '未知' : mbps(p.diskReadBytes),
                p.diskWriteBytes === null ? '未知' : mbps(p.diskWriteBytes),
                p.hardFaults === null ? '未知' : p.hardFaults,
                format(p.gpuEngineSeconds, 3), format(p.workingSetPeakMiB, 1),
                format(p.privateWorkingSetPeakMiB, 1), p.memorySnapshotCount || '未知'];
            for (const value of values) {
                const td = document.createElement('td'); td.textContent = value; tr.append(td);
            }
            return tr;
        });
        el('ranking').replaceChildren(...rows);
        el('position').textContent = `+${time(position)}`;
        el('window-label').textContent = `視窗 [${time(model.durations[start])}, ${time(model.durations[end])})；${format(result.duration, 2)} 秒`;
        const hours = Math.floor(position / 3600), minutes = Math.floor(position / 60) % 60, seconds = position % 60;
        el('hour').value = hours; el('minute').value = minutes; el('second').value = seconds;
        el('hour-label').textContent = `${hours} 時`;
        el('minute-label').textContent = `${minutes} 分`;
        el('second-label').textContent = `${seconds} 秒`;
        draw('seconds-chart', Math.floor(position / 60) * 60, 1, 60);
        draw('minutes-chart', hours * 3600, 60, 60);
        draw('hours-chart', 0, 3600, Math.ceil(model.data.buckets.length / 3600));
    }

    function draw(id, start, width, count) {
        const canvas = el(id), scale = window.devicePixelRatio || 1;
        const w = Math.max(1, canvas.clientWidth), h = canvas.clientHeight;
        canvas.width = Math.round(w * scale); canvas.height = Math.round(h * scale);
        const ctx = canvas.getContext('2d'); ctx.scale(scale, scale);
        for (let group = 0; group < count; group++) {
            let core = 0, busy = 0;
            for (let i = start + group * width; i < Math.min(start + (group + 1) * width, model.data.buckets.length); i++) {
                const o = model.data.buckets[i].observations;
                core += o.observedCoreSeconds;
                if (o.observedNonIdlePercent !== null) busy += o.observedCoreSeconds * o.observedNonIdlePercent / 100;
            }
            const x = group * w / count, barWidth = Math.max(1, w / count - 1);
            if (core > 0) {
                const height = Math.min(h, h * busy / core);
                ctx.fillStyle = '#299bd8'; ctx.fillRect(x, h - height, barWidth, height);
            }
            if (position >= start + group * width && position < start + (group + 1) * width) {
                ctx.strokeStyle = '#f2d074'; ctx.strokeRect(x, 0, barWidth, h);
            }
        }
    }

    function move(value) {
        position = Math.max(0, Math.min(model.data.buckets.length - 1, value));
        render();
    }
    function stop() {
        if (timer !== null) clearInterval(timer);
        timer = null; el('play').textContent = '▶ 播放';
    }
    function clearScan() {
        el('episodes').replaceChildren();
        el('scan-status').textContent = '設定已變更；請重新掃描。';
    }
    el('scan').addEventListener('click', () => {
        const { config, error } = scoreConfiguration();
        if (!config) {
            el('episodes').replaceChildren();
            el('scan-status').textContent = error ?? '請先啟用示意評分。';
            return;
        }
        const episodes = ReportData.scan(model, Number(el('window').value), config);
        const items = episodes.slice(0, 100).map(episode => {
            const button = document.createElement('button');
            button.type = 'button';
            const episodeEnd = Math.min(episode.lastPosition + Number(el('window').value), model.data.buckets.length);
            button.textContent = `+${time(episode.firstPosition)}–${time(episodeEnd)}：${episode.deductions.map(x => x.resource).join('、')}，最低示意分數 ${episode.score}${episode.isPartial ? '（部分規則）' : ''}`;
            button.addEventListener('click', () => { stop(); move(episode.worstPosition); });
            return button;
        });
        el('episodes').replaceChildren(...items);
        el('scan-status').textContent = episodes.length
            ? `偵測 ${episodes.length} 段連續示意觸發${episodes.length > 100 ? '，僅顯示前 100 段' : ''}；點選可跳至該段最低分視窗。`
            : '沒有可評估規則達到扣分條件；不代表沒有問題或資料完整。';
    });
    el('file').addEventListener('change', async event => {
        const file = event.target.files[0];
        if (!file) return;
        event.target.value = '';
        try {
            const candidate = ReportData.prepare(JSON.parse(await file.text()));
            stop(); model = candidate; position = 0;
            clearScan();
            const config = model.data.experimentalScoringConfiguration;
            el('score-enabled').checked = false;
            el('score-enabled').disabled = !config;
            el('cpu-threshold').value = config?.rules.find(r => r.metric === 'cpu.observedNonIdlePercent')?.threshold ?? '';
            el('disk-threshold').value = config?.rules.find(r => r.metric === 'disk.responseP95Milliseconds')?.threshold ?? '';
            el('memory-threshold').value = config?.rules.find(r => r.metric === 'memory.availablePercent')?.threshold ?? '';
            el('hardfault-threshold').value = config?.rules.find(r => r.metric === 'memory.hardFaultsPerSecond')?.threshold ?? '';
            el('hour').max = Math.floor((model.data.buckets.length - 1) / 3600);
            for (const id of controls) el(id).disabled = false;
            el('trace').textContent = `起點：${model.data.traceStart}；${model.data.buckets.length} 格`;
            el('message').textContent = '僅顯示已觀察資料；未發現缺漏不代表資料完整。';
            const evidence = model.data.evidence;
            const quality = ['cpu', 'readyThread', 'memory', 'disk', 'network', 'hardFault']
                .map(key => `${key}：${evidence[key].isKnownIncomplete ? '已知缺漏' : '完整性未知'}`);
            if (model.data.gpuProcessQuality) {
                const q = model.data.gpuProcessQuality;
                quality.push(`GPU 程序區間（整段）：無程序 ${q.missingProcessCount}、未完成 ${q.incompleteCount}、時間無效 ${q.invalidIntervalCount}、未關聯 DMA ${model.data.gpuUnresolvedDmaSubmissions}`);
            }
            if (model.data.cpuFrequency)
                quality.push(`頻率事件（整段）：${model.data.cpuFrequency.eventCount}，無效時間 ${model.data.cpuFrequency.invalidDurationCount}；來源缺欄可能為零，區間可能重疊`);
            if (model.data.processMemoryQuality) {
                const q = model.data.processMemoryQuality;
                quality.push(`程序工作集（整段）：${q.snapshotEventCount} 個快照事件（分塊事件可能屬同一快照）、${q.processSamples} 筆程序樣本、分頁 ${q.pageSizeBytes || '未知'} bytes；此數量不代表 coverage`);
            } else quality.push('此舊版報告未提供程序工作集資料。');
            if (model.data.processDiskIoQuality) {
                const q = model.data.processDiskIoQuality;
                quality.push(`程序磁碟 I/O（整段）：讀寫完成 ${q.readWriteCompletionCount}，發出執行緒已映射 ${q.resolvedIssuingThreadCount}、缺 IssuingThreadId ${q.missingIssuingThreadIdCount}、執行緒未映射 ${q.unresolvedIssuingThreadCount}、缺傳輸大小 ${q.missingTransferSizeCount}；不使用完成事件 Header PID`);
            } else quality.push('此舊版報告未提供程序磁碟 I/O 歸屬資料。');
            if (model.data.processHardFaultQuality) {
                const q = model.data.processHardFaultQuality;
                quality.push(`程序 Hard Fault（整段）：${q.eventCount} 個事件，執行緒已映射 ${q.resolvedThreadCount}、未映射 ${q.unresolvedThreadCount}；PID 依發生事件執行緒及事件時間推得`);
            } else quality.push('此舊版報告未提供程序 Hard Fault 歸屬資料。');
            if (model.data.events) {
                const q = model.data.events.quality;
                quality.push(`整段追蹤解碼不完整：Audio ${q.audioDecodeIncomplete}、TDR ${q.gpuTdrDecodeIncomplete}、WHEA ${q.wheaDecodeIncomplete}`);
                if (model.data.events.networkDiagnostics !== undefined) quality.push(`TCPIP 解碼不完整 ${q.networkDecodeIncomplete}`);
                if (model.data.events.storageDiagnostics !== undefined) quality.push(`儲存解碼不完整 ${q.storageDecodeIncomplete}`);
                if (model.data.events.mmcssRelated !== undefined) quality.push(`MMCSS 解碼不完整 ${q.mmcssDecodeIncomplete}`);
            }
            el('quality').textContent = quality.join('；');
            render();
        } catch (error) {
            el('message').textContent = `載入失敗：${error.message}`;
        }
    });
    for (const id of ['second', 'minute', 'hour'])
        el(id).addEventListener('input', () => move(Number(el('hour').value) * 3600 + Number(el('minute').value) * 60 + Number(el('second').value)));
    el('window').addEventListener('change', () => { clearScan(); render(); });
    el('rank-order').addEventListener('change', render);
    for (const id of ['score-enabled', 'cpu-threshold', 'disk-threshold', 'memory-threshold', 'hardfault-threshold'])
        el(id).addEventListener('input', () => { clearScan(); render(); });
    el('previous').addEventListener('click', () => move(position - 1));
    el('next').addEventListener('click', () => move(position + 1));
    el('play').addEventListener('click', () => {
        if (timer !== null) { stop(); return; }
        if (position === model.data.buckets.length - 1) move(0);
        el('play').textContent = '⏸ 暫停';
        timer = setInterval(() => {
            if (position >= model.data.buckets.length - 1) stop();
            else move(position + 1);
        }, 200);
    });
    window.addEventListener('resize', () => { if (model) render(); });
})();
