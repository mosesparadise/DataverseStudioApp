// Both reports and the summary strip work from the same matched execution rows.
// Keep references private to that result revision. Map contributor IDs back into
// the explorer only after resolving them in the current revision.
const studioReports = (() => {
    const snapshots = new WeakMap();
    const formatter = new Intl.NumberFormat('en-US');
    const number = value => formatter.format(value);
    const hasTime = e => Number.isFinite(e.durationMs) && e.durationMs >= 0;
    const recordedAt = e => e.createdAt && Number.isFinite(Date.parse(e.createdAt)) ? Date.parse(e.createdAt) : e.startMs;
    const clock = t => new Date(t).toISOString().slice(11, 16);
    const stamp = t => new Date(t).toISOString().slice(0, 16).replace('T', ' ');
    const textMode = mode => mode === 'async' ? 'Async' : mode === 'sync' ? 'Sync' : 'Unknown mode';
    const share = (a, b) => b ? Math.min(100, 100 * a / b) : 0;
    const duration = t => Number.isFinite(t) ? formatDuration(t) : '—';
    const detailKey = e => JSON.stringify([e.typeName, e.message, e.entity, e.stepId]);
    const groupCount = rows => new Set(rows.map(e => e.correlationId).filter(Boolean)).size;
    const rangeOptions = [['0.25', 'Last 15 minutes'], ['1', 'Last hour'], ['6', 'Last 6 hours'], ['24', 'Last 24 hours'], ['168', 'Last 7 days'], ['336', 'Last 14 days'], ['all', 'All available']];
    const size = 8;

    function exactLookup(f) {
        const query = (f.query || '').trim().replace(/^\{(.+)\}$/, '$1');
        return Boolean(query && (f.lookup && f.lookup !== 'all' || guidPattern.test(query)));
    }

    function range(s, timestamps) {
        let end = s.anchorMs, start, count = 15;
        if (exactLookup(s.filters) && timestamps.length) {
            start = Math.min(...timestamps);
            end = Math.max(...timestamps);
        } else if (s.filters.window === 'custom') {
            start = Date.parse(s.filters.from + 'Z');
            end = Date.parse(s.filters.to + 'Z') + 59999;
        } else if (s.filters.window !== 'all') {
            start = end - Number(s.filters.window) * 3600000;
        }
        if (!Number.isFinite(start) && timestamps.length) start = Math.min(...timestamps);
        if (!Number.isFinite(end) && timestamps.length) end = Math.max(...timestamps);
        if (!Number.isFinite(end)) end = 0;
        if (!Number.isFinite(start) || start >= end) start = end - 900000;
        if (end - start < 60000) start = end - 60000;
        if (end - start >= 43200000) count = 24;
        else if (end - start >= 3600000) count = 12;
        return {start, end, count, width: (end - start) / count};
    }

    function build(s, groups = s.filtered) {
        const key = JSON.stringify([s.envId, s.settings.access, s.filters.window, s.filters.from, s.filters.to, s.anchorMs]);
        let report = snapshots.get(groups);
        if (report?.key === key) return report;

        const canCheck = s.settings.access !== 'metadata';
        const checked = e => canCheck && e.payloadState !== 'restricted' && e.checked !== false;
        const failed = e => checked(e) && e.status === 'exception';
        const related = [], affected = [], rows = [], owner = new Map(), lastLog = new Map();
        for (const group of groups) {
            if (group.envId !== s.envId || !group.executions.length) continue;
            let t = -Infinity;
            for (const e of group.executions) {
                owner.set(e, group);
                rows.push(e);
                const instant = recordedAt(e);
                if (Number.isFinite(instant)) t = Math.max(t, instant);
            }
            if (Number.isFinite(t)) lastLog.set(group, t);
            if (group.correlationId) {
                related.push(group);
                if (group.executions.some(failed)) affected.push(group);
            }
        }
        const times = rows.map(recordedAt).filter(Number.isFinite);
        const window = range(s, times);
        const buckets = Array.from({length: window.count}, (_, index) => ({
            start: window.start + index * window.width,
            end: window.start + (index + 1) * window.width,
            groups: [], errors: [], rows: [], failures: []
        }));

        function bucket(t) {
            if (!Number.isFinite(t) || t < window.start || t > window.end) return null;
            return buckets[Math.min(buckets.length - 1, Math.floor((t - window.start) / window.width))];
        }

        for (const g of related) bucket(lastLog.get(g))?.groups.push(g);
        for (const g of affected) bucket(lastLog.get(g))?.errors.push(g);
        for (const e of rows) {
            const bin = bucket(recordedAt(e));
            if (bin) {
                bin.rows.push(e);
                if (failed(e)) bin.failures.push(e);
            }
        }
        const timed = rows.filter(hasTime).sort((a, b) => b.durationMs - a.durationMs);
        const p95 = timed.length >= 20 ? timed[Math.floor(timed.length / 20)] : null;
        const unchecked = rows.filter(e => !checked(e));
        const classified = canCheck && (!rows.length || unchecked.length < rows.length);
        report = {
            key,
            rows,
            owner,
            related,
            affected,
            buckets,
            timed,
            p95,
            window,
            unchecked,
            classified,
            checked,
            failed,
            failures: rows.filter(failed),
            view: {by: 'plugin', sort: 'total', descending: true, page: 0, chart: 'groups'}
        };
        snapshots.set(groups, report);
        return report;
    }

    function sparkline(values, color) {
        if (values.length < 2 || !values.some(Boolean)) return '';
        const top = Math.max(...values);
        const coords = values.map((n, i) => `${(i * 78 / (values.length - 1)).toFixed(1)},${(26 - 21 * n / top).toFixed(1)}`);
        return `<svg class="sparkline ${color}" viewBox="0 0 80 30" aria-hidden="true">
            <polygon points="0,29 ${coords.join(' ')} 78,29" fill="currentColor" fill-opacity=".09"/>
            <polyline points="${coords.join(' ')}" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/>
        </svg>`;
    }

    function drill(key, title, count, index = 0) {
        const tooltip = count ? 'Open ' + title + ' in Trace Explorer' : title;
        return `data-action="report-drill" data-key="${key}" data-index="${index}" title="${h(tooltip)}" ${count ? '' : 'disabled'}`;
    }

    function strip(s, groups) {
        const r = build(s, groups);
        const ungrouped = r.rows.filter(e => !e.correlationId).length;
        const modes = new Set(r.timed.map(e => e.mode));
        const mode = modes.size === 1 ? textMode(r.timed[0].mode) : 'Mixed modes';
        const distribution = r.p95 ? Array.from({length: 15}, (_, i) => r.timed[Math.floor(r.timed.length * (1 - (.05 + i * .9 / 14)))].durationMs) : [];
        const cards = [
            ['groups', 'Correlation groups', number(r.related.length), 'layers', r.related.length,
                ungrouped ? number(ungrouped) + ' uncorrelated rows' : 'Distinct correlation IDs', sparkline(r.buckets.map(b => b.groups.length), 'teal')],
            ['executions', 'Observed executions', number(r.rows.length), 'bolt', r.rows.length, 'Matching trace records', sparkline(r.buckets.map(b => b.rows.length), 'teal')],
            ['errors', 'Groups with exceptions', r.classified ? number(r.affected.length) : '—', r.classified ? 'error' : 'lock', r.affected.length,
                !r.classified ? 'Classification unavailable' : r.unchecked.length ? number(r.unchecked.length) + ' executions unchecked' : 'Distinct affected groups',
                r.classified ? sparkline(r.buckets.map(b => b.errors.length), 'red') : ''],
            ['timed', 'P95 execution duration', duration(r.p95?.durationMs), 'clock', r.timed.length,
                !r.p95 ? number(r.timed.length) + ' valid · 20 required' : mode + ' · ' + number(r.timed.length) + ' timed', sparkline(distribution, 'violet')]
        ];
        return `<div class="metrics-grid report-metrics">${cards.map(([key, label, value, ico, n, caption, line]) => `
            <button class="metric ${key === 'errors' && n ? 'metric-error' : ''}" ${drill(key, label, n)}>
                <span class="metric-top"><span>${label}</span>${icon(ico, 16)}</span>
                <span class="metric-main"><strong>${value}</strong>${line}</span>
                <span class="metric-foot">${caption}</span>
            </button>`).join('')}</div>`;
    }

    function heading(s, overview) {
        const f = s.filters;
        const filters = [];
        if (s.subset?.title) filters.push(s.subset.title);
        if (f.query) filters.push('Search applied');
        if (f.lookup && f.lookup !== 'all') filters.push(f.lookup + ' ID');
        for (const key of ['status', 'mode', 'message', 'entity', 'source', 'version', 'coverage', 'step']) {
            if (f[key] && f[key] !== 'all') filters.push(key === 'step' ? 'Specific step' : f[key]);
        }
        if (f.minDepth || f.maxDepth) filters.push('Depth ' + (f.minDepth || 1) + '–' + (f.maxDepth || 'max'));
        if (f.minDuration) filters.push('At least ' + f.minDuration + ' ms');
        const exact = exactLookup(f);
        const custom = !exact && f.window === 'custom';
        const options = custom ? [...rangeOptions, ['custom', 'Custom dates']] : rangeOptions;
        const env = s.environments.find(item => item.id === s.envId);
        const scope = exact ? 'Exact lookup · all times' : custom ? f.from?.replace('T', ' ') + ' – ' + f.to?.replace('T', ' ') + ' UTC' :
            'Through ' + stamp(s.anchorMs || 0) + ' UTC';
        const access = env?.logging === 'Exceptions' ? 'Only exceptions captured' :
            env?.logging === 'Off' ? 'Logging is off' : env?.logging === 'All' ? 'Trace logging · All' : 'Capture unknown';
        const buttons = (exact ? '' : selectControl('time-filter', f.window, options, 'Time range')) +
            button('Trace Explorer', 'nav', 'arrow', 'primary', 'data-route="explorer"');
        return `<div class="report-heading">${pageHeading('OBSERVABILITY', overview ? 'Overview' : 'Analytics',
            h([env?.name, env?.subtitle, scope].filter(Boolean).join(' · ')), buttons)}</div>
            <div class="report-scope">
            <span class="rp-capture ${env?.logging === 'All' ? '' : 'limited'}">${icon('database', 14)}${h(access)}</span>
            <span>${filters.length ? 'Filtered sample' : 'Current sample'}</span>
            ${filters.map(x => `<span class="rp-filter">${h(x)}</span>`).join('')}
            ${filters.length || custom ? '<button class="rp-text" data-action="clear-filters">Clear filters</button>' : ''}
            </div>`;
    }

    function chartPanel(r) {
        const rowsMode = r.view.chart === 'rows';
        const countKey = rowsMode ? 'rows' : 'groups';
        const errorKey = rowsMode ? 'failures' : 'errors';
        const noun = rowsMode ? 'executions' : 'groups';
        const max = Math.max(...r.buckets.map(b => b[countKey].length), 1);
        const step = Math.max(1, Math.ceil(max / 4));
        const tickTime = t => r.window.end - r.window.start > 86400000 ? new Date(t).toISOString().slice(5, 10) : r.window.width < 60000 ? new Date(t).toISOString().slice(11, 19) : clock(t);
        const unit = r.window.width >= 60000 ? number(Math.round(r.window.width / 6000) / 10) + ' min' : Math.round(r.window.width / 1000) + ' sec';
        const excluded = (rowsMode ? r.rows.length : r.related.length) - r.buckets.reduce((n, b) => n + b[countKey].length, 0);
        const segments = [['groups', 'Groups'], ['rows', 'Executions']];
        const chart = r.buckets.map((b, i) => {
            const count = b[countKey].length, errors = b[errorKey].length;
            const label = tickTime(b.start) + '–' + tickTime(b.end) + ' UTC · ' + number(count) + ' ' + noun;
            const note = r.classified ? ' · ' + number(errors) + ' with exceptions' : '';
            return `<button class="rp-bin" aria-label="${label + note}" data-action="report-drill" data-key="bucket" data-index="${i}" ${count ? '' : 'disabled'}>
                <span class="rp-tooltip"><b>${tickTime(b.start)}–${tickTime(b.end)} UTC</b>${number(count)} ${noun}${note}</span>
                <span class="rp-column" style="height:${share(count, step * 4)}%">${errors ? `<i style="height:${share(errors, count)}%"></i>` : ''}</span>
            </button>`;
        }).join('');
        const axis = [0, .25, .5, .75, 1].map(x => `<span>${tickTime(r.window.start + x * (r.window.end - r.window.start))}</span>`).join('');
        return `<section class="surface rp-panel">
            <header class="rp-header"><div><h2>Observed activity</h2><p>${rowsMode ? 'Log creation' : 'Latest log per correlation'} · ${unit} intervals · UTC</p></div>
                ${segmentsFor('chart', segments, r.view.chart)}</header>
            <div class="rp-activity">
                <div class="rp-y-axis">${[4, 3, 2, 1, 0].map(n => `<span>${number(n * step)}</span>`).join('')}</div>
                <div class="rp-bars">${chart}</div><div class="rp-x-axis">${axis}</div>
            </div>
            <div class="rp-legend"><span><i></i>Observed ${noun}</span>
                ${r.classified ? '<span><i class="rp-red"></i>With exceptions</span>' : ''}
                ${excluded ? number(excluded) + ' outside plotted times' : ''}</div>
        </section>`;
    }

    function signals(r) {
        const recent = list => list.reduce((a, e) => !a || (recordedAt(e) ?? 0) > (recordedAt(a) ?? 0) ? e : a, null);
        const latest = recent(r.failures);
        const deepest = r.rows.reduce((best, e) => e.depth > (best?.depth ?? 0) ? e : best, null);
        const candidates = [
            latest ? ['Latest exception', latest, 'error', 'error'] : ['Latest execution', recent(r.rows), 'clock', ''],
            ['Longest execution', r.timed[0], 'activity', 'performance'],
            ['Deepest execution', deepest, 'layers', '']
        ];
        return `<section class="surface rp-panel">
            <header class="rp-header"><div><h2>Investigation starters</h2><p>Open a matching execution in context</p></div>${icon('spark', 18)}</header>
            <div class="rp-signals">${candidates.filter(x => x[1]).map(([label, e, ico, tone]) => {
            const sub = label === 'Longest execution' ? duration(e.durationMs) : label === 'Deepest execution' ? 'Depth ' + e.depth :
                Number.isFinite(recordedAt(e)) ? clock(recordedAt(e)) + ' UTC' : 'Unknown time';
            return `<button class="rp-signal ${tone}" ${drill('signal', label, true, r.rows.indexOf(e))}>
                    <span class="rp-mark">${icon(ico, 17)}</span>
                    <span class="rp-truncate"><small>${label}</small><strong>${h(e.name)}</strong>
                    <span>${h(e.message)} · ${h(e.entity)}</span></span><b>${sub}</b>${icon('chevron', 13)}
                </button>`;
        }).join('')}</div>
        </section>`;
    }

    function segmentsFor(key, options, selected) {
        return `<div class="rp-segments">${options.map(([id, label]) => `<button id="rp-${key}-${id}" data-action="report-toggle"
            data-key="${key}" data-choice="${id}" aria-pressed="${selected === id}">${label}</button>`).join('')}</div>`;
    }

    function summarize(r, by) {
        const groups = new Map();
        for (const e of r.rows) {
            const key = by === 'operation' ? JSON.stringify([e.typeName, e.message, e.entity, e.mode]) : e.typeName;
            if (!groups.has(key)) groups.set(key, []);
            groups.get(key).push(e);
        }
        return Array.from(groups.values(), (rows, index) => {
            const first = rows[0], timed = rows.filter(hasTime).sort((a, b) => a.durationMs - b.durationMs);
            const n = timed.length, middle = Math.floor(n / 2);
            const median = n ? (timed[middle].durationMs + timed[Math.floor((n - 1) / 2)].durationMs) / 2 : null;
            const exceptions = rows.filter(r.failed), observed = rows.filter(r.checked).length;
            const name = by === 'plugin' ? first.name : first.message + ' ' + first.entity;
            const sub = by === 'plugin' ? first.typeName : textMode(first.mode) + ' · ' + first.name;
            const modes = [...new Set(rows.map(e => e.mode))];
            return {
                index,
                name,
                sub,
                rows,
                timed,
                exceptions,
                observed,
                count: rows.length,
                errors: observed ? exceptions.length : null,
                mode: modes.length > 1 ? 'Mixed' : textMode(modes[0]),
                total: n ? timed.reduce((sum, e) => sum + e.durationMs, 0) : null,
                median,
                p95: n >= 20 ? timed[Math.ceil(.95 * n) - 1].durationMs : null,
                max: n ? timed[n - 1].durationMs : null
            };
        });
    }

    function ordered(stats, key, descending) {
        return stats.slice().sort((a, b) => {
            if (a[key] == null && b[key] != null) return 1;
            if (b[key] == null && a[key] != null) return -1;
            const delta = (typeof a[key] === 'string' ? a[key].localeCompare(b[key]) : a[key] - b[key]);
            return (descending ? -delta : delta) || a.name.localeCompare(b.name) || a.sub.localeCompare(b.sub);
        });
    }

    function performance(r, overview = false) {
        const view = r.view;
        const by = overview ? 'plugin' : view.by;
        const stats = summarize(r, by);
        const sort = overview ? 'total' : view.sort, descending = overview || view.descending;
        const max = Math.max(1, ...stats.map(p => p.total || 0));
        const pages = Math.ceil(stats.length / size);
        const page = overview ? 0 : Math.min(view.page, Math.max(pages - 1, 0));
        const start = page * size;
        const end = Math.min(start + (overview ? 5 : size), stats.length);
        const columns = [['name', by === 'plugin' ? 'Plug-in' : 'Operation'], ['count', 'Executions'], ...(r.classified ? [['errors', 'Exceptions']] : []), ['median', 'Median'], ['p95', 'P95'], ['max', 'Max'], ['total', 'Total duration']];
        const heading = columns.map(([key, label]) => {
            const chosen = key === sort;
            return `<th scope="col" ${chosen ? 'aria-sort="' + (descending ? 'descending' : 'ascending') + '"' : ''}>${overview ? label :
                `<button id="rp-sort-${key}" data-action="report-sort" data-key="${key}" class="${chosen ? 'is-sorted' : ''}">
                    ${label}${chosen ? icon('down', 13, descending ? '' : 'rp-up') : icon('sort', 12)}</button>`}</th>`;
        }).join('');
        const body = ordered(stats, sort, descending).slice(start, end).map(p => {
            const target = `data-kind="${by}"`;
            const metric = (key, label, field, value) => {
                const action = 'performance-' + key;
                const amount = value == null ? '—' : field === 'duration' ? duration(value) : number(value);
                if (value == null || key === 'errors' && !value) {
                    const msg = key === 'p95' ? number(p.timed.length) + ' timed rows · 20 required' : key === 'errors' ? 'Checked ' + number(p.observed) + ' of ' + number(p.count) : 'No valid durations';
                    return `<td data-label="${label}"><span title="${msg}">${amount}</span></td>`;
                }
                return `<td data-label="${label}"><button ${target} ${drill(action, label + ' for ' + p.name, true, p.index)}
                    aria-label="${h(p.name)} · ${label} · ${amount}" class="rp-measure ${key === 'errors' ? 'is-error' : ''}">
                    ${key === 'total' ? `<span class="rp-time-bar"><i style="width:${share(value, max)}%"></i></span>` : ''}${amount}
                    ${key === 'errors' && p.observed < p.count ? '*' : ''}</button></td>`;
            };
            return `<tr><td><button class="rp-performance-link" ${target} ${drill('performance-count', p.name, p.count, p.index)}>
                <span class="rp-mark">${icon(by === 'plugin' ? 'code' : 'layers', 16)}</span><span class="rp-truncate">
                <strong>${h(p.name)}</strong><small>${h(p.sub)}${by === 'plugin' ? ' · ' + p.mode : ''}</small></span></button></td>
                ${metric('count', 'Executions', 'number', p.count)}
                ${r.classified ? metric('errors', 'Exceptions', 'number', p.errors) : ''}
                ${metric('median', 'Median', 'duration', p.median)}
                ${metric('p95', 'P95', 'duration', p.p95)}
                ${metric('max', 'Max', 'duration', p.max)}
                ${metric('total', 'Total duration', 'duration', p.total)}
            </tr>`;
        }).join('');
        const pager = !overview && pages > 1 ? `<div class="rp-pagination"><span>${number(start + 1)}–${number(end)} of ${number(stats.length)}</span>
            <button class="icon-btn" id="rp-back" data-action="report-page" data-page="${page - 1}" aria-label="Previous performance rows" ${page ? '' : 'disabled'}>${icon('chevron', 15, 'rp-left')}</button>
            <button class="icon-btn" id="rp-more" data-action="report-page" data-page="${page + 1}" aria-label="More performance rows" ${page + 1 >= pages ? 'disabled' : ''}>${icon('chevron', 15)}</button></div>` : '';
        return `<section class="surface rp-panel rp-performance">
            <header class="rp-header"><div><h2>${overview ? 'Plug-ins in focus' : 'Execution performance'}</h2>
                <p>${overview ? 'Highest total duration · nested execution times may overlap' : 'Select a value to see its contributors. P95 requires 20 timed executions.'}</p></div>
                ${overview ? button('View analytics', 'nav', 'arrow', 'text-btn', 'data-route="analytics"') :
            segmentsFor('by', [['plugin', 'Plug-in'], ['operation', 'Operation & mode']], by)}
            </header>
            <div class="rp-scroll"><table class="rp-table" aria-label="Execution durations by ${by}"><thead><tr>${heading}</tr></thead>
                <tbody>${body}</tbody></table></div>
            <div class="rp-foot"><span>${r.classified && r.unchecked.length ? '* Partial exception checks. ' : ''}${number(r.timed.length)} of ${number(r.rows.length)} executions timed.
                ${overview ? '' : 'Nested durations can overlap.'}</span>${pager}</div>
        </section>`;
    }

    function patterns(r) {
        const hot = new Map(), seen = new Map(), depth = new Map(), modes = new Map();
        for (const e of r.rows) {
            const group = r.owner.get(e);
            const step = detailKey(e);
            const label = !e.depth ? 'Unknown' : e.depth >= 5 ? 'Depth 5+' : 'Depth ' + e.depth;
            for (const [map, key] of [[depth, label], [modes, textMode(e.mode)]]) {
                if (!map.has(key)) map.set(key, []);
                map.get(key).push(e);
            }
            if (r.failed(e)) {
                if (!hot.has(step)) hot.set(step, []);
                hot.get(step).push(e);
            }
            if (!group.correlationId || !e.stepId || !e.typeName) continue;
            const tuple = group.id + '|' + step;
            if (!seen.has(tuple)) seen.set(tuple, []);
            seen.get(tuple).push(e);
        }
        const repeat = [...seen.values()].filter(list => list.length > 1).flat();
        const deepening = [...seen.values()].filter(list => new Set(list.map(e => e.depth).filter(Boolean)).size > 1).flat();
        const levels = [...depth].sort(([a], [b]) => a.localeCompare(b));
        const hotList = [...hot.values()].map(rows => ({rows, n: groupCount(rows)}))
            .sort((a, b) => b.n - a.n || b.rows.length - a.rows.length);
        const coverage = [
            ['Uncorrelated', r.rows.filter(e => !e.correlationId)],
            ['No request ID', r.rows.filter(e => !e.requestId)],
            ['No start time', r.rows.filter(e => !Number.isFinite(e.startMs))],
            ['No duration', r.rows.filter(e => !hasTime(e))],
            ['Unknown mode', r.rows.filter(e => !['sync', 'async'].includes(e.mode))],
            ['Unchecked', r.unchecked]
        ];
        return {repeat, deepening, levels, hotList, coverage, modes: [...modes]};
    }

    function patternPanels(r) {
        const p = patterns(r);
        const byStep = p.hotList.slice(0, 5).map(({rows, n}, i) => {
            const e = rows[0];
            const details = [e.message, e.entity, e.stepId ? 'Step ' + shortId(e.stepId) : 'Unknown step'].join(' · ');
            const lone = rows.filter(x => !x.correlationId).length;
            return `<button class="rp-hotspot" ${drill('hotspot', e.name + ' exceptions', true, i)}>
                <span class="rp-truncate"><strong>${h(e.name)}</strong><small>${h(details)}</small></span>
                <span class="rp-meter"><i style="width:${share(n, p.hotList[0].n)}%"></i></span>
                <span class="rp-hot-count"><b>${number(n)} ${n === 1 ? 'group' : 'groups'}</b>
                <small>${number(rows.length)} ${rows.length === 1 ? 'row' : 'rows'}${lone ? ' · ' + number(lone) + ' unlinked' : ''}</small></span>${icon('chevron', 14)}
            </button>`;
        }).join('');
        const depth = p.levels.map(([key, list], i) => `<button class="rp-level" ${drill('depth', key, true, i)}>
            <span>${key}</span><span class="rp-meter"><i style="width:${share(list.length, r.rows.length)}%"></i></span>
            <strong>${number(list.length)}</strong><span>${Math.round(share(list.length, r.rows.length))}%</span></button>`).join('');
        const details = p.coverage.map(([label, rows], i) => `<button ${drill('coverage', label, rows.length, i)}><span>${label}</span>
            <strong>${number(rows.length)}</strong></button>`).join('');
        const allErrors = r.classified && r.failures.length ? `<button class="rp-text" ${drill('all-errors', 'all exception records', true)}>All ${number(r.failures.length)} rows ${icon('arrow', 14)}</button>` : '';
        const suggestions = r.classified ? 'No exceptions were observed in the checked records.' : 'Exception classification is unavailable for this view.';
        const repetitions = [['repeat', p.repeat, 'Repeated step'], ['deepening', p.deepening, 'Across depths']].map(([id, list, text]) =>
            `<button ${drill(id, text, list.length)}><b>${number(groupCount(list))}</b>${text}</button>`).join('');
        return `<div class="rp-panels equal"><section class="surface rp-panel">
                <header class="rp-header"><div><h2>Exception hotspots</h2><p>Top steps by affected correlation count</p></div>${allErrors}</header>
                ${byStep || `<p class="rp-quiet">${suggestions}</p>`}
                <div class="rp-explain">${number(r.rows.length - r.unchecked.length)} of ${number(r.rows.length)} rows checked. A correlation can appear under multiple steps.</div>
            </section>
            <section class="surface rp-panel"><header class="rp-header"><div><h2>Depth &amp; repetition</h2><p>Executions by recorded depth</p></div>${icon('layers', 18)}</header>
                <div class="rp-levels">${depth}</div><div class="rp-repeats">${repetitions}</div>
                <div class="rp-explain">Counts show groups that repeat a known plug-in step for the same message and table. Repetition alone cannot establish recursion.</div>
            </section></div>
            <section class="surface rp-panel"><header class="rp-header"><div><h2>Coverage gaps</h2>
                <p>Missing evidence across ${number(r.rows.length)} matching executions. Categories can overlap.</p></div>${icon('shield', 18)}</header>
                <div class="rp-coverage">${details}</div>
            </section>`;
    }

    function renderReport(s, overview) {
        const r = build(s);
        const head = heading(s, overview) + strip(s);
        if (!r.rows.length) return head + emptyState('No matching records', s.filterProblem || 'Try another time range or clear the current filters.');
        if (overview) return head + `<div class="rp-panels">${chartPanel(r)}${signals(r)}</div>` + performance(r, true);
        return head + performance(r) + patternPanels(r);
    }

    function drillInto(r, target) {
        const key = target.dataset.key;
        const index = Number(target.dataset.index);

        function openRows(rows, title, selected) {
            if (!rows?.length) return;
            const groupIds = [...new Set(rows.map(e => r.owner.get(e).id))];
            exploreSubset(groupIds, title, selected?.id || rows[0].id, rows.map(e => e.id));
        }

        function openGroups(groups, title) {
            if (groups?.length) exploreSubset(groups.map(g => g.id), title);
        }

        if (key === 'groups') return openGroups(r.related, 'Known correlations');
        if (key === 'executions') return openRows(r.rows, 'Observed executions');
        if (key === 'errors') return openGroups(r.affected, 'Groups with exceptions');
        if (key === 'timed') return openRows(r.timed, 'Execution durations', r.p95);
        if (key === 'signal') {
            const e = r.rows[index];
            if (e) openRows([e], e.name + ' · ' + e.message + ' ' + e.entity, e);
            return;
        }
        if (key === 'bucket') {
            const bin = r.buckets[index];
            if (!bin) return;
            const label = stamp(bin.start) + '–' + clock(bin.end) + ' UTC';
            if (r.view.chart === 'groups') return openGroups(bin.groups, label);
            return openRows(bin.rows, label);
        }
        if (key.startsWith('performance-')) {
            const row = summarize(r, target.dataset.kind)[index];
            if (!row) return;
            const name = row.name + ' · ' + row.mode;
            if (key === 'performance-count') return openRows(row.rows, name);
            if (key === 'performance-errors') return openRows(row.exceptions, name + ' · Exceptions');
            if (key === 'performance-max') return openRows(row.timed.filter(e => e.durationMs === row.max), name + ' · Longest');
            const nearest = key === 'performance-p95' ? row.p95 : key === 'performance-median' ? row.median : row.max;
            return openRows(row.timed, name + ' · Timed executions', row.timed.find(e => e.durationMs >= nearest));
        }
        if (key === 'all-errors') return openRows(r.failures, 'Recorded exceptions');
        const p = patterns(r);
        if (key === 'depth' || key === 'coverage') {
            const pair = (key === 'depth' ? p.levels : p.coverage)[index];
            if (pair) openRows(pair[1], pair[0]);
        }
        if (key === 'repeat') openRows(p.repeat, 'Repeated step');
        if (key === 'deepening') openRows(p.deepening, 'Repeated step at different depths');
        if (key === 'hotspot') {
            const rows = p.hotList[index]?.rows;
            if (rows?.length) openRows(rows, rows[0].name + ' · ' + rows[0].message + ' ' + rows[0].entity + ' · Exceptions');
        }
    }

    function action(name, target) {
        if (!name.startsWith('report-')) return false;
        const r = build(state);
        const v = r.view;
        const {key, choice, page} = target.dataset;
        if (name === 'report-drill') drillInto(r, target);
        else {
            if (name === 'report-toggle') {
                if (key === 'by') {
                    v.by = choice;
                    v.page = 0;
                }
                if (key === 'chart') v.chart = choice;
            }
            if (name === 'report-sort') {
                v.descending = v.sort === key ? !v.descending : key !== 'name';
                v.sort = key;
                v.page = 0;
            }
            if (name === 'report-page') v.page = Math.max(0, Number(page));
            render({focusId: target.id});
        }
        return true;
    }

    return {strip, renderReport, action};
})();

function metrics(s, groups = s.filtered) {
    return studioReports.strip(s, groups);
}

function renderOverview(s) {
    return studioReports.renderReport(s, true);
}

function renderAnalytics(s) {
    return studioReports.renderReport(s, false);
}

function analyticsAction(action, target) {
    return studioReports.action(action, target);
}
