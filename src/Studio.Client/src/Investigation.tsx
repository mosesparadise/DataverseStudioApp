import {useRef, useState, type CSSProperties} from 'react';
import {DiagnosticReader} from './DiagnosticReader';
import {Btn, Copy, Empty, Facts, Notice, Tool} from './Controls';
import type {CallerEvidence, Investigation, TraceApi, TraceRow} from './contracts';
import {duration, instant, label, mode, name, timeline, timestamp} from './trace';
import {Icon} from './Icon';

const relationship: Record<string, string> = {
    standalone: 'Standalone', independent: 'Independent', topLevelObserved: 'Top level observed',
    unresolved: 'Unresolved', unavailable: 'Unavailable', ambiguous: 'Ambiguous', inferred: 'Inferred caller'
};

function explanation(value: string) {
    return value === 'precisionUnverified' ? 'Timing precision has not been verified. A caller cannot be inferred.' :
        value.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/^./, s => s.toUpperCase())
}

export function outcome(rows: TraceRow[]) {
    return rows.some(r => r.hasException === true) ? 'Exception' : rows.length && rows.every(r => r.hasException === false) ? 'No recorded exception' : 'Unknown outcome';
}

type InspectProps = {
    row: TraceRow;
    link?: CallerEvidence;
    snapshot: string;
    api: TraceApi;
    allow: boolean;
    pick: (row: string) => void;
    initial: string
};

function Inspector({row: r, link, snapshot, api, allow, pick, initial}: InspectProps) {
    const [tab, choose] = useState(initial);
    const details = tab === 'Exception' || tab === 'Trace messages';
    const tabs = ['Context', 'Trace messages', 'Exception', 'Evidence'];
    return <section className="execution-inspector" tabIndex={-1} aria-label="Selected execution details">
        <div className="inspector-heading">
            <div><Icon name="code" size={16}/><strong title={r.typeName || undefined}>{name(r)}</strong><span
                className="inspector-type">Plug-in execution</span></div>
            <span className="inspector-duration">{duration(r.durationMs)}</span></div>
        <div className="inspector-tabs" role="group" aria-label="Execution details">
            {tabs.map(t => <button key={t} aria-pressed={tab === t} className={tab === t ? 'active' : ''}
                                   onClick={() => choose(t)}
                                   disabled={!allow && (t === 'Trace messages' || t === 'Exception')}>{t}{t === 'Exception' && r.hasException &&
                <span className="exception-count">1</span>}</button>)}</div>
        <div className={'inspector-content' + (details && allow ? ' has-reader' : '')} key={details && allow ? 'reader' : tab}>
            {!allow &&
                <p className="live-muted"><Icon name="lock" size={13}/> Metadata only. Trace messages and exception text
                    are disabled for this environment.</p>}
            {details && allow ?
                <DiagnosticReader section={tab === 'Exception' ? 'Exception' : 'Trace messages'} change={choose} row={r} snapshot={snapshot} api={api}/>
                : tab === 'Evidence' ? link ? <><Facts
                            items={[['Caller', relationship[link.status] || link.status], ['Reason', explanation(link.reason)], ['Coverage', link.provisional ? 'Provisional · partial evidence' : 'Observed records only']]}/>
                            {link.parentId &&
                                <Btn kind="text-btn" icon="link" onClick={() => pick(link.parentId!)}>Inferred caller
                                    · {link.parentId}</Btn>}
                            {link.strictCandidates.map(id => <Btn kind="text-btn" key={id} onClick={() => pick(id)}>Candidate
                                · {id}</Btn>)}
                            {link.uncertainCandidates.map(id => <Btn kind="text-btn" key={id} onClick={() => pick(id)}>Uncertain
                                · {id}</Btn>)}
                            <p>Correlation and request IDs group records. Execution depth and overlapping times alone cannot
                                prove which plug-in called another.</p></> :
                        <Notice>No caller evidence is available for this execution.</Notice>
                    : <Facts
                        items={[['Plug-in type', r.typeName], ['Message / table', label(r)], ['Mode / depth', mode(r) + ' · ' + (r.depth ?? 'Unknown')], ['Exception status', outcome([r])],
                            ['Execution start', timestamp(r.startedAt, true)], ['Duration', duration(r.durationMs)], ['Created', timestamp(r.createdAt, true)],
                            ['Request ID', r.requestId], ['Trace log ID', r.id], ['Step ID', r.stepId], ['Correlation ID', r.correlationId], ['Operation type', r.operationType],
                            ['Constructor start', timestamp(r.constructorStart, true)], ['Constructor duration', duration(r.constructorMs)]]}/>}
        </div>
    </section>;
}

function Waterfall({rows, selected, pick}: { rows: TraceRow[]; selected: string; pick: (id: string) => void }) {
    const timing = timeline(rows), window = timing.duration || 1;
    return <>
        <div className="graph-table-header">
            <div><span>{mode(rows[0])} · {rows.length} executions</span></div>
            <div className="timeline-axis">{timing.count > 0 && [0, .25, .5, .75, 1].map(n => <span
                style={{left: n * 100 + '%'}} key={n}>{duration(Math.round(n * timing.duration!))}</span>)}</div>
        </div>
        {rows.map(r => {
            const start = instant(r.startedAt), width = (r.durationMs ?? 0) * 100 / window;
            const offset = start != null && timing.start != null ? (start - timing.start) * 100 / window : 0;
            return <div key={r.id} className={'graph-row ' + (r.id === selected ? 'is-selected' : '')}>
                <div className="graph-label"
                     style={{'--level': Math.min(5, Math.max(0, (r.depth ?? 1) - 1))} as CSSProperties}>
                    <button className="node-label" aria-pressed={r.id === selected}
                            title={r.typeName + ' · ' + label(r)} onClick={() => pick(r.id)}>
                        <Icon name={r.hasException ? 'error' : 'code'} size={14}/><span>{name(r)}</span></button>
                    <span className="node-depth" title="Observed depth">{r.depth ?? '?'}</span></div>
                <button className="timeline-track" aria-label={'Inspect ' + name(r) + ' · ' + duration(r.durationMs)}
                        title={label(r) + ' · ' + timestamp(r.startedAt, true) + ' · ' + duration(r.durationMs)}
                        onClick={() => pick(r.id)}>
                    <span className="grid-lines"/>
                    {start !== null && r.durationMs != null && r.durationMs >= 0 ? <><span
                            className={'timeline-bar ' + (r.hasException ? 'exception' : r.mode === 1 ? 'async-bar' : '')}
                            style={{left: offset + '%', width: `max(3px, ${width}%)`}}/>
                            <span className={'bar-duration ' + (offset + width > 80 ? 'inside-end' : '')}
                                  style={{left: Math.min(98, offset + width) + '%'}}>{duration(r.durationMs)}</span></> :
                        <span className="timing-unavailable">Timing unavailable</span>}</button>
            </div>;
        })}
    </>;
}

type Props = {
    data: Investigation;
    matchCount: number;
    api: TraceApi;
    allow: boolean;
    saved: boolean;
    save: () => void;
    compare: () => void;
    share?: (traceId: string) => void;
    selectedId?: string
};

export function InvestigationPanel({data, matchCount, api, allow, saved, save, compare, selectedId, share}: Props) {
    const {rows, metrics: m, links} = data;
    const errors = rows.filter(r => r.hasException), root = rows.find(r => r.depth === 1) || rows[0];
    const [id, select] = useState(selectedId || errors[0]?.id || root?.id), [view, setView] = useState('Waterfall'), [zoom, scale] = useState(1);
    const [initial, setInitial] = useState('Context'), [sort, order] = useState('Start time'), [revision, bump] = useState(0);
    const panel = useRef<HTMLDivElement>(null);
    const map = new Map(rows.map(r => [r.id, r])), row = map.get(id) || root;
    const evidence = new Map(links.map(link => [link.rowId, link]));
    const issues = links.filter(l => ['unavailable', 'ambiguous', 'unresolved'].includes(l.status));
    const selectedError = errors.findIndex(r => r.id === id);
    const views = [['Waterfall', 'waterfall'], ['Operation tree', 'tree'], ['Executions', 'list']] as const;

    function pick(target: string, tab = 'Context', focus = false) {
        select(target);
        setInitial(tab);
        bump(revision + 1);
        if (focus || document.body.clientWidth < 760) requestAnimationFrame(() => panel.current?.querySelector<HTMLElement>('.execution-inspector')?.focus());
    }

    if (!rows.length) return <Empty title="No accessible trace rows"><p>Access or trace retention may have changed.
        Refresh the search.</p></Empty>;
    const ordered = rows.slice().sort((a, b) => sort === 'Depth' ? (a.depth ?? Infinity) - (b.depth ?? Infinity) : sort === 'Duration' ? (b.durationMs ?? -1) - (a.durationMs ?? -1) : 0);
    return <div ref={panel}>
        <div className="investigation-header">
            <div className="investigation-title">
                <button className="mobile-back"
                        onClick={() => panel.current?.closest('.explorer-workspace')?.querySelector('.trace-list-panel')?.scrollIntoView()}>← Correlation
                    groups
                </button>
                <div className="title-with-badge"><h2>{label(root)}</h2><span
                    className={'status-badge ' + (errors.length ? 'status-exception' : '')}>{outcome(rows)}</span></div>
                <div className="correlation-id">
                    <span>Correlation</span><code>{root.correlationId || 'Not captured'}</code>{root.correlationId &&
                    <Copy label="Copy correlation ID" value={root.correlationId}/>}</div>
            </div>
            <div className="investigation-actions"><Tool icon="sort" label="Compare this investigation"
                                                         disabled={!root.correlationId} onClick={compare}/>
                {share && <Tool icon="link" label="Share selected execution" onClick={() => share(row.id)}/>}
                <Tool icon="bookmark" label={saved ? 'Remove bookmark' : 'Save investigation'} aria-pressed={saved}
                      onClick={save}/></div>
        </div>
        <div className="trace-summary"><span><Icon name="clock" size={14}/><strong>{duration(m.syncWindowMs)}</strong> sync window</span>
            <span><Icon name="code" size={14}/><strong>{m.executionCount}</strong> {m.executionCount === 1 ? 'execution' : 'executions'}</span><span><Icon
                name="tree" size={14}/><strong>{m.requestCount}</strong> {m.requestCount === 1 ? 'request' : 'requests'}</span>
            <span>Max. depth <strong>{m.maxDepth ?? '?'}</strong></span><span className="source-chip"><Icon
                name="database" size={12}/>Native</span></div>
        <div className="expansion-note">{matchCount} matched · {rows.length} with context
            · {m.classifiedCount} classified · {duration(m.syncCoveredMs)} sync coverage
        </div>
        {data.partial && <Notice danger>Partial correlation. Records or evidence may be missing.</Notice>}
        {data.warnings?.map((w, i) => <Notice key={i}>{w}</Notice>)}
        {errors.length > 0 ? <div className="finding-banner error-finding"><Icon name="error" size={16}/>
                <div><strong>{errors.length} recorded
                    exception{errors.length === 1 ? '' : 's'}</strong><span>{name(errors[selectedError < 0 ? 0 : selectedError])}</span>
                </div>
                <Btn kind="text-btn"
                     onClick={() => pick(errors[Math.max(selectedError, 0)].id, allow ? 'Exception' : 'Context', true)}>Inspect</Btn>
                {errors.length > 1 && <Tool icon="chevron" label="Next exception"
                                            onClick={() => pick(errors[(selectedError + 1) % errors.length].id, allow ? 'Exception' : 'Context', true)}/>}
            </div>
            : issues.length > 0 && <div className="finding-banner warning-finding"><Icon name="help"/>
            <div><strong>{issues.length} unresolved caller relationship{issues.length === 1 ? '' : 's'}</strong><span>Review the evidence for each execution.</span>
            </div>
            <Btn kind="text-btn" onClick={() => pick(issues[0].rowId, 'Evidence', true)}>Evidence</Btn></div>}
        <div className="graph-toolbar">
            <div className="segmented" role="group" aria-label="Trace visualisation">{views.map(([v, icon]) => <button
                key={v} aria-label={v} aria-pressed={v === view} className={v === view ? 'active' : ''}
                onClick={() => setView(v)}>
                <Icon name={icon} size={14}/><span>{v}</span></button>)}</div>
            <div className="graph-tools">{view === 'Waterfall' ? <><Tool icon="minus" label="Zoom out"
                                                                         disabled={zoom === 1}
                                                                         onClick={() => scale(zoom - 1)}/><span>{zoom}×</span>
                <Tool icon="plus" label="Zoom in" disabled={zoom === 4}
                      onClick={() => scale(zoom + 1)}/></> : view === 'Executions' &&
                <select className="live-select" aria-label="Sort executions" value={sort}
                        onChange={e => order(e.target.value)}>
                    <option>Start time</option>
                    <option>Duration</option>
                    <option>Depth</option>
                </select>}</div>
        </div>
        <div className="waterfall-viewport" key={view}>
            <div className="waterfall-inner" style={{'--zoom': view === 'Waterfall' ? zoom : 1} as CSSProperties}>
                {view === 'Waterfall' ? ['Sync', 'Async', 'Unknown'].map(value => {
                    const lane = rows.filter(r => mode(r) === value);
                    return lane.length ? <Waterfall key={value} rows={lane} selected={row.id} pick={pick}/> : null;
                }) : view === 'Operation tree' ? data.operations.map((op, i) => <details className="live-operation" open
                                                                                         key={i}>
                        <summary><Icon name="layers"
                                       size={14}/> {[op.message, op.entity].filter(Boolean).join(' ') || 'Operation'} · {op.rowIds.length}<small>{op.requestId || 'No request ID'}</small>
                        </summary>
                        {op.rowIds.map(key => {
                            const r = map.get(key), link = evidence.get(key);
                            return r ? <button key={key} className="live-member" aria-pressed={key === row.id}
                                               onClick={() => pick(key, 'Evidence')}>
                                <span>↳ {name(r)}</span><span>Depth {r.depth ?? '?'}</span><span>{link ? relationship[link.status] : 'Unknown'}</span><strong>{duration(r.durationMs)}</strong>
                            </button> : null;
                        })}</details>)
                    : <table className="live-table">
                        <thead>
                        <tr>{['Plug-in', 'Operation', 'UTC', 'Depth', 'Mode', 'Duration', 'Outcome'].map(h => <th
                            key={h}>{h}</th>)}</tr>
                        </thead>
                        <tbody>
                        {ordered.map(r => <tr key={r.id} className={r.id === row.id ? 'chosen' : ''}>
                            <td>
                                <button onClick={() => pick(r.id)} title={r.typeName || undefined}>{name(r)}</button>
                            </td>
                            <td>{label(r)}</td>
                            <td>{timestamp(r.startedAt)}</td>
                            <td>{r.depth ?? '?'}</td>
                            <td>{mode(r)}</td>
                            <td>{duration(r.durationMs)}</td>
                            <td>{outcome([r])}</td>
                        </tr>)}</tbody>
                    </table>}
            </div>
        </div>
        <div className="graph-footer"><span className="legend-item"><i className="legend-swatch"/>Plug-in</span><span
            className="legend-item"><i className="legend-swatch error"/>Exception</span>
            <span className="coverage-note"><Icon name="shield"
                                                  size={12}/>{view === 'Waterfall' ? 'Separate scales by mode · Depth is observed' : 'Request membership does not prove a caller'}</span>
        </div>
        <Inspector key={revision} initial={initial} row={row} link={evidence.get(row.id)} snapshot={data.snapshotId}
                   api={api} allow={allow} pick={pick}/>
    </div>;
}
