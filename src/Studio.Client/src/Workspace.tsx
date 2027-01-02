import {useEffect, useRef, useState, type ReactNode} from 'react';
import {reason} from './api';
import {Btn, Dialog, Empty, Heading, Notice, Tool} from './Controls';
import type {Investigation, Page, SearchResult, TraceApi, TraceRow, Workspace as Active} from './contracts';
import {capture} from './Environments';
import {Icon} from './Icon';
import {InvestigationPanel, outcome} from './Investigation';
import {Compare, Metrics, Reports} from './Reports';
import {
    buildQuery,
    defaultFilters,
    duration,
    groupKey,
    groupsOf,
    label,
    localDateInput,
    lookupNames,
    numericFilters,
    timeRanges,
    timestamp,
    type Filters,
    type Group
} from './trace';
import './styles/trace.css';

type Props = {
    active: Active; page: Page; go: (p: Page) => void; api: TraceApi; autoLoad: boolean; reopen?: string;
    initialTraceId?: string; initialWindow?: string;
    share?: (traceId: string) => void;
    actions?: (rows: TraceRow[], investigate: (row: TraceRow) => void) => ReactNode
};
type Saved = { key: string; title: string; kind: string; id: string };
type View = { title: string; filters: Filters };
const describe = (f: Filters) => f.kind !== 'typeName' ? lookupNames[f.kind] + ' lookup' :
    f.window === 'custom' ? f.fromDate + ' – ' + f.toDate + ' (local)' : timeRanges[f.window];

function GroupList({groups, selected, choose}: { groups: Group[]; selected?: string; choose: (g: Group) => void }) {
    const [sort, order] = useState('Recent'), [offset, move] = useState(0);
    const sorted = groups.slice().sort((a, b) => sort === 'Deepest' ? b.depth - a.depth : sort === 'Longest' ? (b.span ?? -1) - (a.span ?? -1) : 0);
    const start = Math.min(offset, Math.max(0, Math.floor((sorted.length - 1) / 12) * 12));
    return <section className="trace-list-panel" aria-label="Correlation group results">
        <div className="panel-heading"><strong>Correlation groups <span
            className="count-pill">{groups.length}</span></strong>
            <select className="live-select" aria-label="Sort groups" value={sort} onChange={e => {
                move(0);
                order(e.target.value)
            }}>
                <option>Recent</option>
                <option>Deepest</option>
                <option>Longest</option>
            </select></div>
        <div className="trace-list">{sorted.slice(start, start + 12).map(g => {
            const row = g.first, status = outcome(g.matches), isSelected = g.key === selected;
            return <button className={'trace-card ' + (isSelected ? 'selected' : '')} key={g.key}
                           aria-pressed={isSelected} onClick={() => choose(g)}>
            <span className="trace-card-top"><span title={status}
                                                   className={'outcome-symbol ' + (status === 'Exception' ? 'exception' : '')}><Icon
                name={status === 'Exception' ? 'error' : status === 'Unknown outcome' ? 'help' : 'checkCircle'}
                size={16}/></span>
              <strong>{label(row)}</strong><time
                    title={timestamp(row.startedAt, true)}>{timestamp(row.startedAt)}</time></span>
                <span className="trace-card-id"><span
                    className="mono">{row.correlationId?.slice(0, 8) || 'Standalone'}</span><span
                    className="scenario-label">{g.matches.length} matched</span></span>
                <span className="trace-card-bottom"><span title="Observed span of matching executions"><Icon
                    name="clock" size={13}/>{duration(g.span)}</span>
              <span><Icon name="tree" size={13}/>Depth {g.depth || '?'}</span>{g.matches.some(r => r.mode === 1) &&
                        <span className="async-dot" title="Includes async activity"/>}<Icon name="chevron"
                                                                                            size={14}/></span>
            </button>;
        })}</div>
        {sorted.length > 12 && <div className="list-pagination">
            <span>{start + 1}–{Math.min(start + 12, sorted.length)} of {sorted.length}</span>
            <div><Tool icon="chevron" label="Previous page" data-direction="back" onClick={() => move(start - 12)}
                       disabled={start === 0}/>
                <Tool icon="chevron" label="Next page" onClick={() => move(start + 12)}
                      disabled={start + 12 >= sorted.length}/></div>
        </div>}
    </section>;
}

function Query({filters: f, change, run, busy, canClassify}: {
    filters: Filters;
    change: (f: Filters) => void;
    run: (f: Filters) => void;
    busy: boolean;
    canClassify: boolean
}) {
    const [expanded, toggle] = useState(false);
    const exact = f.kind !== 'typeName';
    const fields = [['entity', 'Table logical name'], ['message', 'Message'], ['stepId', 'Step ID'], ['minDepth', 'Min. depth'], ['maxDepth', 'Max. depth'], ['minDurationMs', 'Min. duration (ms)']] as const;
    return <form onSubmit={e => {
        e.preventDefault();
        run(f)
    }} autoComplete="off">
        <div className="query-toolbar">
            <select className="live-select" value={f.kind} aria-label="Search by"
                    onChange={e => change({...f, kind: e.target.value, query: ''})}>
                {Object.entries(lookupNames).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
            <div className="search-field"><Icon name="search" size={18}/><input id="trace-search" spellCheck={false}
                                                                                placeholder={exact ? 'Paste a full ' + lookupNames[f.kind] + '…' : 'Exact plug-in type or leave blank for all…'}
                                                                                aria-label="Search traces"
                                                                                value={f.query}
                                                                                onChange={e => change({
                                                                                    ...f,
                                                                                    query: e.target.value
                                                                                })}/>{f.query ?
                <Tool icon="close" label="Clear search" onClick={() => change({...f, query: ''})}/> : <kbd>/</kbd>}
            </div>
            {!exact && <select className="live-select" value={f.window} aria-label="Time range"
                               onChange={e => {
                                   const window = e.target.value;
                                   if (window !== 'custom' || f.fromDate || f.toDate) return change({...f, window});
                                   const start = new Date();
                                   const toDate = localDateInput(start);
                                   start.setDate(start.getDate() - 6);
                                   change({...f, window, fromDate: localDateInput(start), toDate});
                               }}>
                {Object.entries(timeRanges).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>}
            <Btn icon="filter" className={expanded ? 'is-active' : ''} aria-expanded={expanded}
                 onClick={() => toggle(!expanded)}>Filters{!exact && (f.mode || fields.some(([k]) => f[k])) ? ' •' : ''}</Btn>
            <Btn kind="primary" type="submit" disabled={busy}>{busy ? 'Searching…' : 'Search'}</Btn>
        </div>
        {!exact && f.window === 'custom' && <section className="surface live-box trace-dates" aria-label="Custom dates">
            <label className="live-input">Start date<input type="date" required min="1753-01-01"
                max={localDateInput(new Date())} value={f.fromDate} onChange={e => change({...f, fromDate: e.target.value})}/></label>
            <label className="live-input">End date<input type="date" required min={f.fromDate || '1753-01-01'}
                max={localDateInput(new Date())} value={f.toDate} onChange={e => change({...f, toDate: e.target.value})}/></label>
            <small>Includes both dates in local time ({Intl.DateTimeFormat().resolvedOptions().timeZone}).
                Up to 366 days, subject to trace retention.</small>
        </section>}
        {expanded && <section className="surface live-box live-filters">
            {exact ? <p>Exact identifiers search all retained records. Time and metadata filters are ignored.</p> :
                <div className="live-fields">
                    {fields.map(([key, title]) => <label className="live-input" key={key}>{title}<input
                        {...(key === 'minDepth' || key === 'maxDepth' || key === 'minDurationMs'
                            ? {type: 'number', step: 1, ...numericFilters[key]} : {type: 'text'})} value={f[key]}
                        onChange={e => change({...f, [key]: e.target.value})}/></label>)}
                    <label className="live-input">Execution mode<select value={f.mode} onChange={e => change({
                        ...f,
                        mode: e.target.value
                    })}>
                        <option value="">All modes</option>
                        <option value="0">Synchronous</option>
                        <option value="1">Asynchronous</option>
                    </select></label>
                </div>}
            <label className="live-check"><input type="checkbox" disabled={!canClassify}
                                                 checked={f.classify && canClassify}
                                                 onChange={e => change({...f, classify: e.target.checked})}/>
                Classify exceptions
                · {canClassify ? 'Check exception text for up to 200 executions per read.' : 'Disabled for this environment.'}
            </label>
            <Btn icon="refresh" kind="text-btn" onClick={() => {
                change(defaultFilters);
                run(defaultFilters)
            }}>Reset and search</Btn>
        </section>}
    </form>;
}

export function Workspace({active, page, go, api, autoLoad, reopen, initialTraceId, initialWindow,
                              share, actions}: Props) {
    const needsSnapshot = useRef(false);
    const [filters, change] = useState(defaultFilters), [applied, setApplied] = useState(defaultFilters);
    const [result, load] = useState<SearchResult>(), [data, inspect] = useState<Investigation>(), [selected, select] = useState<Group>();
    const [error, fail] = useState(''), [issue, alert] = useState(''), [busy, wait] = useState(false), [loading, pending] = useState(false);
    const [saved, remember] = useState<Saved[]>([]), [views, store] = useState<View[]>([]), [saving, save] = useState(false), [title, rename] = useState('');
    const [asOf, stamp] = useState('');
    const search = useRef<AbortController | undefined>(undefined),
        open = useRef<AbortController | undefined>(undefined);
    const canClassify = active.capabilities?.classify === true, canRead = active.capabilities?.detail === true;
    const investigationPanel = useRef<HTMLElement>(null);
    const rows = result?.rows || [], groups = groupsOf(rows);
    const marked = saved.some(x => x.key === selected?.key);
    const scope = describe(applied) + (result?.limited ? ' · Partial results' : '') + ' · ' + asOf;

    async function choose(group: Group, classification = applied.classify) {
        needsSnapshot.current = false;
        open.current?.abort();
        const req = open.current = new AbortController(), row = group.entry;
        inspect(undefined);
        select(group);
        pending(true);
        alert('');
        try {
            const key = row.correlationId ? {correlationId: row.correlationId} : {traceId: row.id};
            const next = await api<Investigation>('open', {
                ...key,
                classify: canClassify && classification
            }, req.signal);
            if (req.signal.aborted) return;
            if (!next.rows.some(r => r.id === row.id)) {
                alert('The selected execution is absent from this correlation. Refresh the results and select it again.');
                return;
            }
            inspect(next);
        } catch (e) {
            if (!req.signal.aborted) alert(reason(e))
        } finally {
            if (!req.signal.aborted) pending(false)
        }
    }

    async function run(f: Filters) {
        const next = {...f, classify: canClassify && f.classify};
        let query: ReturnType<typeof buildQuery>;
        try {
            query = buildQuery(next);
        } catch (e) {
            fail(reason(e));
            return;
        }
        needsSnapshot.current = false;
        search.current?.abort();
        open.current?.abort();
        const req = search.current = new AbortController();
        pending(false);
        wait(true);
        fail('');
        alert('');
        load(undefined);
        inspect(undefined);
        select(undefined);
        setApplied(next);
        stamp('');
        try {
            if (query.path === 'open') {
                const full = await api<Investigation>(query.path, query.body, req.signal);
                if (req.signal.aborted) return;
                const hits = next.kind === 'traceId' ? full.rows.filter(r => r.id.toLowerCase() === String(query.body.traceId).toLowerCase()) : full.rows;
                load({rows: hits, limited: full.partial, warnings: []});
                inspect(full);
                select(groupsOf(hits)[0]);
            } else {
                const matches = await api<SearchResult>(query.path, query.body, req.signal);
                if (req.signal.aborted) return;
                load(matches);
                const group = groupsOf(matches.rows)[0];
                if (group) void choose(group, next.classify);
            }
            stamp(timestamp(new Date().toISOString(), true));
        } catch (e) {
            if (!req.signal.aborted) fail(reason(e))
        } finally {
            if (!req.signal.aborted) wait(false)
        }
    }

    // The verified scope is the component key. Query state and bodies do not survive a scope change.
    useEffect(() => {
        if (autoLoad) {
            const initial = initialTraceId ? {...defaultFilters, kind: 'traceId', query: initialTraceId} :
                reopen ? {...defaultFilters, kind: 'correlationId', query: reopen} :
                initialWindow ? {...defaultFilters, window: initialWindow} : defaultFilters;
            change(initial);
            void run(initial);
        }
        return () => {
            search.current?.abort();
            open.current?.abort()
        };
    }, [active.scope, canClassify, canRead]);

    // A comparison replaces the single server-side detail snapshot in this scope.
    useEffect(() => {
        if (page === 'Trace Explorer' && needsSnapshot.current && selected) void choose(selected);
    }, [page, selected]);

    function investigate(row?: TraceRow) {
        go('Trace Explorer');
        if (!row) return;
        const group = groups.find(g => g.key === groupKey(row));
        if (group) void choose({...group, entry: row});
    }

    function submit(f: Filters) {
        go('Trace Explorer');
        change(f);
        void run(f)
    }

    function bookmark() {
        if (!selected) return;
        const r = selected.first;
        remember(marked ? saved.filter(x => x.key !== selected.key) : [...saved, {
            key: selected.key, title: label(r),
            kind: r.correlationId ? 'correlationId' : 'traceId', id: r.correlationId || r.id
        }]);
    }

    if (page === 'Settings' || page === 'Environments' || page === 'Audit administration') return null;
    if (page === 'Overview' || page === 'Analytics') return <Reports analytics={page === 'Analytics'} rows={rows}
                                                                     explore={investigate} scope={scope}/>;
    if (page === 'Compare') return <Compare key={data?.snapshotId} base={data} rows={rows} api={api}
                                            invalidate={() => {
                                                needsSnapshot.current = true
                                            }}
                                            back={() => go('Trace Explorer')}/>;
    if (page === 'Investigations' || page === 'Saved views') {
        const bookmarks = page === 'Investigations';
        const entries = bookmarks ? saved.map(item => ({
                title: item.title,
                hint: item.id,
                filters: {...defaultFilters, kind: item.kind, query: item.id},
                remove: () => remember(saved.filter(x => x !== item))
            })) :
            views.map(v => ({
                title: v.title,
                hint: describe(v.filters),
                filters: v.filters,
                remove: () => store(views.filter(x => x !== v))
            }));
        return <><Heading area="Workspace" title={page}
                          description="Kept in this tab until reload or environment change. Opening an item reads Dataverse again.">
            <Btn kind="primary" icon="activity" onClick={() => go('Trace Explorer')}>Trace Explorer</Btn></Heading>
            <section className="surface live-box">{entries.length ? entries.map((item, i) => <div className="live-row"
                                                                                                  key={i}>
                    <button className="live-report-link" onClick={() => submit(item.filters)}>
                        <span>{item.title}<small>{item.hint}</small></span><Icon name="arrow"/></button>
                    <Tool icon="trash" label={'Remove ' + item.title} onClick={item.remove}/></div>)
                : <Empty icon={bookmarks ? 'bookmark' : 'folder'}
                         title={bookmarks ? 'No bookmarked investigations' : 'No saved views'}>
                    <p>{bookmarks ? 'Use the bookmark in a correlation header to save it here.' : 'Save an applied search in Trace Explorer to reuse its filters here.'}</p>
                </Empty>}</section>
        </>;
    }
    return <>
        <Heading title="Trace Explorer"
                 description="Investigate plug-in activity across requests and execution depths.">
            {actions?.(rows, investigate)}
            <Btn icon="folder" disabled={!result} onClick={() => {
                rename('');
                save(true)
            }}>Save view</Btn>
            <Btn kind="primary" icon="refresh" disabled={busy} onClick={() => void run(filters)}>Refresh</Btn>
        </Heading>
        {active.capture === 'off' &&
            <Notice danger>Trace logging is off. Ask the environment administrator about enabling capture. Older
                retained records may still be available.</Notice>}
        {active.capture === 'exceptions' &&
            <Notice>Only exceptions are captured. Successful activity and caller relationships may be missing.</Notice>}
        <Metrics rows={rows}/>
        <Query filters={filters} change={change} busy={busy} run={run} canClassify={canClassify}/>
        <div className="results-meta"><span aria-live="polite"><Icon name="info" size={13}/>
            {busy ? 'Searching Dataverse…' : error && !result ? 'Search failed' : rows.length + (rows.length === 1 ? ' match · ' : ' matches · ') + describe(applied) + (applied.classify ? ' · Exception classification requested' : ' · Exception classification off')}
            {JSON.stringify(filters) !== JSON.stringify(applied) && ' · Unapplied changes'}
            {JSON.stringify(filters) !== JSON.stringify(defaultFilters) &&
                <Btn kind="text-btn" onClick={() => submit(defaultFilters)}>Clear filters</Btn>}</span>
            <span>Tracing · {capture(active)} {asOf && ' / ' + asOf}</span></div>
        {error && <Notice danger>{error}</Notice>}
        {result?.limited &&
            <Notice danger>Partial results. Narrow the search to reduce missing records. Metrics use only the rows
                returned.</Notice>}
        {result?.warnings?.map((w, i) => <Notice key={i}>{w}</Notice>)}
        {groups.length ? <div className="explorer-workspace">
            <GroupList groups={groups} selected={selected?.key} choose={g => {
                void choose(g);
                if (document.body.clientWidth < 760) investigationPanel.current?.scrollIntoView()
            }}/>
            <section ref={investigationPanel} className="investigation-panel" aria-label="Selected correlation group">
                {loading ? <Empty title="Loading correlation…" icon="layers"/> : issue ?
                    <Notice danger>{issue} {selected && <Btn onClick={() => void choose(selected)}>Retry</Btn>}</Notice>
                    : data && selected &&
                    <InvestigationPanel key={data.snapshotId} data={data} api={api} allow={canRead} saved={marked}
                                        save={bookmark} compare={() => go('Compare')} share={share}
                                        matchCount={selected.matches.length} selectedId={selected.entry.id}/>}
            </section>
        </div> : busy ? <Empty title="Searching Dataverse…" icon="clock"/> : !error &&
            <section className="surface"><Empty title={!result ? 'Start a new investigation' :
                applied.kind === 'correlationId' ? 'Correlation unavailable' : 'No matching traces'}>
                <p>{!result ? 'Search by time range or exact identifier using the current account.' :
                    applied.kind === 'correlationId' ? 'No traces were returned for this identity and correlation.' :
                        'Check trace capture, choose a wider time range or remove a filter.'}</p><Btn
                onClick={() => submit({...defaultFilters, window: '60'})}>Search last hour</Btn>
            </Empty></section>}
        {saving && <Dialog title="Save search view" close={() => save(false)}
                           footer={<><Btn onClick={() => save(false)}>Cancel</Btn>
                               <Btn kind="primary" disabled={!title.trim()} onClick={() => {
                                   store([...views, {title: title.trim(), filters: {...applied, classify: false}}]);
                                   save(false);
                                   go('Saved views')
                               }}>Save view</Btn></>}>
            <label className="live-input">View name<input value={title} autoComplete="off" maxLength={80}
                                                          onChange={e => rename(e.target.value)}/></label>
            <p>Save the applied search in memory until reload or environment change. Exception classification is off
                when a view reopens.</p></Dialog>}
    </>;
}
