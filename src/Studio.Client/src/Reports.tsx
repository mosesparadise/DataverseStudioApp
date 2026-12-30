import {useEffect, useRef, useState} from 'react';
import type {TraceRow, Investigation, TraceApi} from './contracts';
import {align, duration, groupsOf, isGuid, label, sameOperation, stats, timestamp} from './trace';
import {Btn, Empty, Heading, Notice} from './Controls';
import {Icon, type SymbolName} from './Icon';
import {reason} from './api';

export function Metrics({rows}: { rows: TraceRow[] }) {
    const s = stats(rows);
    const items: [string, string | number, string, SymbolName][] = [
        ['Correlations', s.correlations, s.uncorrelated + ' standalone rows', 'layers'],
        ['Plug-in executions', s.count, s.n + ' timed executions', 'activity'],
        ['Recorded exceptions', s.exceptions ?? 'Unknown', s.classified + ' of ' + s.count + ' classified', 'alert'],
        ['P95 duration', s.p95 === null ? '—' : duration(s.p95), s.p95 === null ? 'Requires 20 timed rows' : 'Median · ' + duration(s.median), 'clock']
    ];
    return <div className="metrics-grid">{items.map(([title, value, hint, icon]) => <div className="metric" key={title}>
        <div className="metric-top">{title}<Icon name={icon}/></div>
        <div className="metric-main"><strong>{value}</strong></div>
        <div className="metric-foot">{hint}</div>
    </div>)}</div>;
}

type ReportsProps = { analytics: boolean; rows: TraceRow[]; explore: (r?: TraceRow) => void; scope: string };

export function Reports({analytics, rows, explore, scope}: ReportsProps) {
    const [dimension, set] = useState('Plug-in');
    const by = new Map<string, TraceRow[]>();
    rows.forEach(row => {
        const key = dimension === 'Operation' ? label(row) : row.typeName || 'Unknown';
        if (!by.has(key)) by.set(key, []);
        by.get(key)!.push(row);
    });
    const ranked = Array.from(by, ([key, list]) => ({
        key,
        list,
        s: stats(list)
    })).sort((a, b) => b.list.length - a.list.length);
    const recent = groupsOf(rows).slice(0, 8);
    const slow = rows.filter(r => r.durationMs != null).sort((a, b) => b.durationMs! - a.durationMs!).slice(0, 8);
    return <>
        <Heading title={analytics ? 'Analytics' : 'Overview'} description={'Loaded matches only · ' + scope}><Btn
            kind="primary" icon="arrow" onClick={() => explore()}>Open Trace Explorer</Btn></Heading>
        <Metrics rows={rows}/>
        {!rows.length ?
            <Empty title="No loaded executions"><p>Run a search in Trace Explorer to populate this report.</p>
            </Empty> : analytics ?
                <section className="surface live-box">
                    <div className="live-row"><h2>Execution counts and durations</h2><select aria-label="Group by"
                                                                                             className="live-select"
                                                                                             value={dimension}
                                                                                             onChange={e => set(e.target.value)}>
                        <option>Plug-in</option>
                        <option>Operation</option>
                    </select></div>
                    <p>Choose a group to inspect its longest timed execution. Unclassified exceptions remain
                        unknown.</p>
                    <div className="live-scroll">
                        <table className="live-table">
                            <thead>
                            <tr>{[dimension, 'Executions', 'Median', 'P95', 'Maximum', 'Exceptions', 'Classified'].map(h =>
                                <th key={h}>{h}</th>)}</tr>
                            </thead>
                            <tbody>
                            {ranked.map(({key, list, s}) => <tr key={key}>
                                <td>
                                    <button
                                        onClick={() => explore(list.find(r => r.durationMs === s.max) || list[0])}>{key}</button>
                                </td>
                                <td>{s.count}
                                    <div className="live-meter"
                                         style={{width: (100 * s.count / ranked[0].s.count) + '%'}}/>
                                </td>
                                <td>{duration(s.median)}</td>
                                <td>{s.p95 !== null ? duration(s.p95) : '—'}</td>
                                <td>{duration(s.max)}</td>
                                <td>{s.exceptions ?? 'Unknown'}</td>
                                <td>{s.classified}</td>
                            </tr>)}</tbody>
                        </table>
                    </div>
                </section> : <div className="live-columns">
                    <section className="surface live-box"><h2>Longest timed plug-ins</h2>
                        {slow.length ? slow.map(r => <button key={r.id} className="live-report-link"
                                                             onClick={() => explore(r)}>
                            <span>{r.typeName || 'Unknown'}<small>{label(r)}</small></span><strong>{duration(r.durationMs)}</strong>
                        </button>) : <p>No durations available.</p>}</section>
                    <section className="surface live-box"><h2>Correlation groups</h2>{recent.map(g => <button
                        key={g.key} className="live-report-link" onClick={() => explore(g.entry)}>
                        <span>{label(g.first)}<small>{timestamp(g.entry.startedAt, true)}</small></span><strong>{g.matches.length} matched</strong>
                    </button>)}</section>
                </div>}
    </>;
}

export function Compare({base, rows, api, back, invalidate}: {
    invalidate: () => void;
    base?: Investigation;
    rows: TraceRow[];
    api: TraceApi;
    back: () => void
}) {
    const [id, change] = useState(''), [error, fail] = useState(''), [busy, wait] = useState(false), [other, show] = useState<Investigation>();
    const current = useRef<AbortController | undefined>(undefined);
    useEffect(() => () => current.current?.abort(), []);

    async function compare() {
        if (!base || !isGuid(id.trim())) return;
        current.current?.abort();
        const req = current.current = new AbortController();
        invalidate();
        fail('');
        wait(true);
        show(undefined);
        try {
            const next = await api<Investigation>('open', {correlationId: id.trim(), classify: false}, req.signal);
            if (req.signal.aborted) return;
            if (!sameOperation(base.rows, next.rows)) throw new Error('Choose a distinct correlation with the same known depth-one operation, table and execution mode.');
            show(next);
        } catch (e) {
            if (!req.signal.aborted) fail(reason(e))
        } finally {
            if (!req.signal.aborted) wait(false)
        }
    }

    return <><Heading title="Compare"
                      description="Compare two correlations in this environment by plug-in, message, table, mode and occurrence.">
        <Btn icon="activity" onClick={back}>Trace Explorer</Btn></Heading>
        {!base?.rows[0]?.correlationId ?
            <Empty title="Open a correlation first"><Btn onClick={back}>Open Trace Explorer</Btn></Empty> : <>
                <section className="surface live-box"><h2>Baseline
                    · {label(base.rows.find(r => r.depth === 1) || base.rows[0])}</h2>
                    <p className="mono">{base.rows[0].correlationId}</p>
                    <form className="live-row" onSubmit={e => {
                        e.preventDefault();
                        void compare()
                    }}>
                        <label className="live-input">Comparison correlation ID<input value={id} list="compare-ids"
                                                                                      autoComplete="off"
                                                                                      onChange={e => {
                                                                                          change(e.target.value);
                                                                                          fail('');
                                                                                          show(undefined)
                                                                                      }} disabled={busy}
                                                                                      placeholder="Choose or paste a GUID"/></label>
                        <datalist
                            id="compare-ids">{groupsOf(rows).filter(g => g.first.correlationId && g.first.correlationId !== base.rows[0].correlationId).map(g =>
                            <option value={g.first.correlationId!} key={g.key}>{label(g.first)}</option>)}</datalist>
                        <Btn icon="sort" kind="primary" type="submit"
                             disabled={busy || !isGuid(id.trim())}>{busy ? 'Reading…' : 'Compare'}</Btn>
                    </form>
                    {error && <Notice danger>{error}</Notice>}</section>
                {other && <section className="surface live-box"><h2>Execution duration changes</h2>
                    {(base.partial || other.partial) &&
                        <Notice danger>At least one correlation is partial. Some occurrences may be missing or
                            misaligned.</Notice>}
                    <div className="live-scroll">
                        <table className="live-table">
                            <thead>
                            <tr>{['Plug-in', 'Operation', 'Baseline', 'Comparison', 'Change'].map(h => <th
                                key={h}>{h}</th>)}</tr>
                            </thead>
                            <tbody>
                            {align(base.rows, other.rows).map(({key, base: a, selected: b}) => {
                                const row = (a || b)!,
                                    delta = a?.durationMs != null && b?.durationMs != null ? b.durationMs - a.durationMs : null;
                                return <tr key={key}>
                                    <td>{row.typeName || 'Unknown'}</td>
                                    <td>{label(row)}</td>
                                    <td>{a ? duration(a.durationMs) : 'Absent'}</td>
                                    <td>{b ? duration(b.durationMs) : 'Absent'}</td>
                                    <td>{delta === null ? '—' : (delta > 0 ? '+' : '') + delta + ' ms'}</td>
                                </tr>;
                            })}</tbody>
                        </table>
                    </div>
                </section>}
            </>}
    </>;
}
