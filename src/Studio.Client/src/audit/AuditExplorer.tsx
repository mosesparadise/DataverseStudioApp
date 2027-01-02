import {useEffect, useLayoutEffect, useMemo, useState} from 'react'
import {Btn, Empty, Notice} from '../Controls'
import {Icon} from '../Icon'
import {stamp, type AuditApi, type AuditEvent, type AuditQuery, type AuditRequest, type AuditState} from './contracts'
import {useAudit} from './useAudit'
import {Search} from './Search'
import {Inspector, Related, Timeline, Transactions, transactions} from './Timeline'
import {ComparisonView, LifecycleView} from './Evidence'
import {emptyDraft, Summary, type Draft} from './Summary'
import {SettingsDialog} from './SettingsDialog'
import './audit.css'

const tabs = [
    ['Timeline', 'clock'], ['Transactions', 'tree'], ['Snapshot Compare', 'layers'],
    ['Field Lifecycle', 'activity'], ['Related Records', 'link'], ['Summary', 'bookmark']
] as const
type View = typeof tabs[number][0]
type Props = {api: AuditApi; environment: string; openTrace?: (id: string) => void}
type Session = ReturnType<typeof useAudit>
type ReturnPoint = {query: AuditQuery; eventId?: string; view: View; draft: Draft}

export function AuditExplorer({api, environment, openTrace, onPrivacy}: Props & {
    onPrivacy: (enabled: boolean | undefined) => void
}) {
    const session = useAudit(api)
    // Hide shell details before paint, including while either privacy transition is in flight.
    // An unavailable authority cannot release an existing privacy guard.
    const privacy = session.pending === 'privacy' ? true : session.data?.privacy
    const unavailable = !!session.error
    useLayoutEffect(() => {
        if (privacy !== undefined || unavailable) onPrivacy(privacy)
    }, [privacy, unavailable, onPrivacy])
    return <div className="ae">
        {!session.data ? <>
            <h1>Audit Explorer</h1>
            {session.error ? <Notice danger>{session.error} <Btn onClick={() => session.send({op: 'state'})}>Recheck access</Btn></Notice>
                : <Notice>Checking audit access…</Notice>}
            {session.grace && <section className="ae-card">
                <div className="ae-bar">Masked summaries available until {stamp(session.grace.until)}</div>
                {session.grace.summaries.map((text, index) => <div key={index} className="ae-pad">{text}</div>)}
            </section>}
        </> : <Investigation key={session.revision} session={session} data={session.data}
            environment={environment} openTrace={openTrace}/>}
    </div>
}

function Investigation({session, data, environment, openTrace}: Omit<Props, 'api'> & {session: Session; data: AuditState}) {
    const {send, pending, running, setRunning, error, setError, disclosure, hideDisclosure} = session
    const {privacy, searchId, events} = data
    const [query, setQuery] = useState<AuditQuery>()
    const [back, setBack] = useState<ReturnPoint>()
    const [editing, edit] = useState(!data.coveredTo && !events.length)
    const [settings, showSettings] = useState(false)
    const [view, setView] = useState<View>('Timeline')
    const [selectedId, select] = useState(data.detail?.eventId)
    const [restoreId, setRestore] = useState<string>()
    const [draft, setDraft] = useState(emptyDraft)
    const [field, setField] = useState('')
    const [coverage, showCoverage] = useState(false)
    const [transaction, setTransaction] = useState(false)
    const [cancelled, setCancelled] = useState(false)
    const [tip, setTip] = useState('')
    const groups = useMemo(() => transactions(events), [events])
    const selected = events.find(r => r.id === selectedId)
    const busy = !!pending || running
    useEffect(() => {
        if (!restoreId || busy) return
        if (restoreId === selected?.id) {
            setRestore(undefined)
            void send({op: 'inspect', searchId, eventId: restoreId})
        } else if (!data.more) setRestore(undefined)
    }, [restoreId, busy, selected?.id, data.more, send, searchId])
    const summary = view === 'Summary'
    const searched = !!(data.coveredTo || events.length || query)
    const partial = data.more || data.pending > 0 || data.unavailable > 0 || cancelled || data.incomplete
    const status = cancelled ? 'Search cancelled' : running ? 'Checking history' : data.more ? 'Search paused' :
        partial ? 'Partial history' : 'Search complete'
    function tab(next: View) {
        hideDisclosure()
        setView(next)
        edit(false)
        setTip('')
    }
    function pin(ids: string[]) {
        if (privacy) return
        const pins = [...new Set([...draft.pins, ...ids])]
        if (pins.length > 20) {setError('Select up to 20 events per investigation.'); return}
        setDraft({...draft, pins})
        setTip(pins.length + ' events pinned to the investigation.')
    }
    function inspect(row: AuditEvent) {
        setRestore(undefined)
        select(row.id)
        setField('')
        setTip('')
        void send({op: 'inspect', searchId, eventId: row.id})
    }
    function timeline(row: AuditEvent) {
        tab('Timeline')
        inspect(row)
    }
    async function start(request: Extract<AuditRequest, {op: 'start'}> | {op: 'transaction'; searchId: string; eventId: string},
        previous?: ReturnPoint, restore?: ReturnPoint) {
        const result = await send(request)
        if (!result) return
        setBack(previous)
        setTransaction(request.op === 'transaction')
        if (request.op === 'start') setQuery(request.query)
        setCancelled(false)
        setDraft(restore?.draft ?? emptyDraft())
        setField('')
        select(restore?.eventId)
        setRestore(restore?.eventId)
        tab(restore?.view || 'Timeline')
        setRunning(result.more && !result.notice?.includes('Large search'))
    }
    function previous() {
        return query && {query, eventId: selectedId, view, draft}
    }
    function history(table: string, recordId?: string) {
        if (!recordId || privacy) return
        const now = Date.now()
        void start({op: 'start', query: {
            table, recordId, from: query?.from || new Date(now - 30 * 86400000).toISOString(),
            to: query?.to || new Date(now).toISOString()
        }}, previous())
    }
    async function reopen(caseId: string, version?: number) {
        const result = await send(version === undefined ? {op: 'reopen', caseId} : {op: 'openShared', caseId, version})
        if (!result) return
        const item = version === undefined && result.cases?.find(c => c.id === caseId)
        setDraft(item ? {pins: item.eventIds, notes: item.notes || '', caseId, name: item.name, snapshot: !!item.snapshotUntil} :
            {...emptyDraft(), pins: result.events.map(e => e.id)})
        setQuery(result.restoredQuery || undefined)
        setRestore(undefined)
        setBack(undefined)
        setTransaction(false)
        setCancelled(false)
        select(undefined)
        tab('Summary')
    }
    const evidence = selected && {data, row: selected, busy, send, pin}
    const selection = {data, selected, groups, busy, choose: inspect}
    return <>
        <div className="ae-bar ae-plain">
            <h1>Audit Explorer</h1>
            <div className="ae-row">
                {!privacy && <Btn icon="shield" disabled={busy} onClick={() => {hideDisclosure(); showSettings(true)}}>Masking</Btn>}
                {!privacy && (data.managed || data.settings.reveal !== 'never') &&
                    <Btn icon="lock" onClick={() => send({op: 'mask'})}>Mask now</Btn>}
                <Btn kind={privacy ? 'primary' : 'secondary'} icon="eye" aria-pressed={privacy}
                    onClick={() => send({op: 'privacy', enabled: !privacy})}>{privacy ? 'Exit Privacy mode' : 'Privacy mode'}</Btn>
                {!privacy && <Btn icon="bookmark" disabled={busy} onClick={() => tab('Summary')}>Pinned ({draft.pins.length})</Btn>}
            </div>
        </div>
        {privacy && <Notice>Privacy mode is on. Account, environment, identifiers, notes and field values are hidden.
            Table and field names, actions and times remain visible. Exit Privacy mode to switch tools or connections.</Notice>}
        {error && <Notice danger>{error}</Notice>}
        {editing && !!draft.pins.length && <Notice>Starting a new search clears unsaved pins and private notes.
            <Btn kind="text-btn" onClick={() => tab('Summary')}>Review investigation</Btn></Notice>}
        {data.notice && <Notice>{data.notice}</Notice>}
        {tip && <div role="status" className="ae-tip">{tip}</div>}
        {settings && <SettingsDialog data={data} close={() => showSettings(false)}
            apply={s => send({op: 'settings', settings: s})} environment={environment} trace={!!openTrace}/>}
        {editing ? <Search query={query} close={searched || summary ? () => edit(false) : undefined}
            submit={q => start({op: 'start', query: q})} send={send} busy={busy} privacy={privacy}/> : <>
            <section className="ae-card">
                <div className="ae-bar">
                    <div className="ae-row">
                        <span className="ae-glyph"><Icon name="database"/></span>
                        <span><strong>{draft.caseId ? 'Saved investigation' : transaction ? 'Recorded transaction' : query?.url || query?.recordId ?
                            'Record history' : query?.operation === 3 ? 'Deletion events' : query?.table ||
                                (privacy ? 'Audit history' : environment)}</strong>
                            <small>{query ? stamp(query.from) + ' → ' + stamp(query.to) : 'Read-only audit history'}</small></span>
                    </div>
                    <div className="ae-row">
                        {back && <Btn disabled={busy} onClick={() => start({op: 'start', query: back.query}, undefined, back)}>
                            Back to search</Btn>}
                        <Btn kind="primary" icon="search" disabled={busy} onClick={() => {hideDisclosure(); edit(true)}}>
                            {draft.caseId && query ? 'Review saved search' : 'Search'}</Btn>
                    </div>
                </div>
                {searched && <>
                    <div className="ae-bar ae-tint">
                        <div className="ae-row" role="status">
                            <span className={'ae-tag' + (partial ? ' ae-gap' : '')}>
                                <Icon name={partial ? 'clock' : 'check'} size={13}/>{status}</span>
                            <small>{events.length} matches{partial ? ' so far' : ''} · {data.checked} checked · {data.unavailable} unavailable · {data.pending} pending</small>
                        </div>
                        <div className="ae-row">
                            {data.more && !cancelled && <>
                                <Btn icon={running ? 'pause' : 'play'} onClick={() => setRunning(!running)}>{running ? 'Pause' : 'Resume'}</Btn>
                                <Btn onClick={() => {
                                    setRunning(false); setCancelled(true)
                                    void send({op: 'cancel', searchId})
                                }}>Cancel search</Btn>
                            </>}
                            <Btn icon="down" kind="text-btn" aria-expanded={coverage} onClick={() => showCoverage(!coverage)}>Coverage</Btn>
                        </div>
                    </div>
                    {coverage && <div className="ae-pad">
                        <strong>{groups.size} recorded transaction IDs in loaded events</strong>
                        {data.coveredFrom && data.coveredTo && <p>Loaded window · {stamp(data.coveredFrom)} to {stamp(data.coveredTo)}</p>}
                        <p>Coverage applies to the requested dates and records available to your identity.
                            Retention, auditing settings and unavailable details can leave gaps.</p>
                        {query?.field && <p>Checking changes to {query.field} and matching permitted values only.</p>}
                    </div>}
                </>}
            </section>
            <div className="ae-views" role="group" aria-label="Audit views">
                {tabs.map(([name, icon]) => <button key={name} aria-pressed={view === name}
                    onClick={() => tab(name)} disabled={privacy && !['Timeline', 'Transactions'].includes(name)}>
                    <Icon name={icon} size={15}/>{name}</button>)}
            </div>
            {summary && !privacy ? <Summary data={data} send={send} busy={busy} draft={draft} update={setDraft}
                open={timeline} reopen={reopen} error={error}/> : !events.length ?
                <section className="ae-card"><Empty icon={partial ? 'clock' : 'search'} title={partial ?
                    'History is incomplete' : searched ? 'No matching events returned' : 'Start an audit search'}>
                    <p>{partial ? 'Review coverage before drawing conclusions.' :
                        'Check the dates and filters. Retention or auditing settings may limit results.'}</p>
                </Empty></section> :
                <div className={'ae-columns' + (selected ? ' ae-split' : '')}>
                    {view === 'Timeline' ? <Timeline key={searchId} {...selection}/> :
                        view === 'Transactions' ? <Transactions {...selection} pinGroup={pin}
                            expand={row => start({op: 'transaction', searchId, eventId: row.id}, previous())}/> :
                        !selected || !evidence ? <section className="ae-card"><Empty icon="list" title="Select an event first">
                            <Btn onClick={() => tab('Timeline')}>Open timeline</Btn></Empty></section> :
                        view === 'Snapshot Compare' ? <ComparisonView key={selected.id} {...evidence}/> :
                        view === 'Field Lifecycle' ? <LifecycleView key={selected.id + field} {...evidence} initialField={field} open={timeline}/> :
                            <Related data={data} busy={busy} open={r => history(r.table, r.id)}
                                related={data.detail?.eventId === selected.id ? data.detail.related : []}/>}
                    {selected && <Inspector data={data} row={selected} count={groups.get(selected.transactionId?.toLowerCase() || '')?.length}
                        busy={busy} close={() => {hideDisclosure(); select(undefined)}} transaction={() => tab('Transactions')} support={timeline}
                        traces={() => send({op: 'traces', searchId, eventId: selected.id})} openTrace={openTrace}
                        reveal={name => send({op: 'reveal', searchId, eventId: selected.id, field: name})}
                        revealAll={() => send({op: 'revealAll', searchId, eventId: selected.id})}
                        disclosure={disclosure} mask={() => send({op: 'mask'})}
                        field={name => {setField(name); tab('Field Lifecycle')}} pinned={draft.pins.includes(selected.id)}
                        pin={() => draft.pins.includes(selected.id) ?
                            setDraft({...draft, pins: draft.pins.filter(id => id !== selected.id)}) : pin([selected.id])}
                        compare={() => tab('Snapshot Compare')} related={() => tab('Related Records')}
                        history={() => history(selected.table, selected.recordId)}/>}
                </div>}
        </>}
    </>
}
