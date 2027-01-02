import {useEffect, useMemo, useState} from 'react'
import {Btn, Empty, Notice, Tool} from '../Controls'
import {Icon, type SymbolName} from '../Icon'
import {recordLabel, short, stamp, type AuditEvent, type AuditState, type Detail, type RecordHit} from './contracts'

export function transactions(events: AuditEvent[]) {
    const grouped = new Map<string, AuditEvent[]>()
    for (const row of events) {
        const key = row.transactionId?.trim().toLowerCase()
        if (!key || key === '00000000-0000-0000-0000-000000000000') continue
        const group = grouped.get(key)
        if (group) group.push(row)
        else grouped.set(key, [row])
    }
    return grouped
}
type Groups = ReturnType<typeof transactions>
type Selection = {
    data: AuditState; selected?: AuditEvent; choose: (row: AuditEvent) => void; busy: boolean; groups: Groups
}
function glyph(op: string): SymbolName {
    switch (op.toLowerCase()) {
        case 'create': return 'plus'
        case 'delete': return 'trash'
        case 'access': return 'eye'
        default: return 'activity'
    }
}
const dayOf = (row: AuditEvent) => stamp(row.at).slice(0, 10)
const pageSize = 10
export function Timeline({data, groups, selected, choose, busy}: Selection) {
    const [oldest, setOldest] = useState(false)
    const [day, filter] = useState('')
    const [compact, setCompact] = useState(false)
    const [page, paginate] = useState(0)
    const days = useMemo(() => {
        const index = new Map<string, number>()
        for (const row of data.events) index.set(dayOf(row), 1 + (index.get(dayOf(row)) ?? 0))
        return [...index.entries()].sort(([a], [b]) => a.localeCompare(b))
    }, [data.events])
    const ordered = useMemo(() => data.events.filter(row => !day || dayOf(row) === day)
        .sort((a, b) => (Date.parse(a.at) - Date.parse(b.at)) * (oldest ? 1 : -1)), [data.events, day, oldest])
    const start = Math.min(page, Math.max(0, Math.ceil(ordered.length / pageSize) - 1)) * pageSize
    const index = selected && ordered.findIndex(row => row.id === selected.id)
    useEffect(() => {
        if (index !== undefined && index >= 0) paginate(Math.floor(index / pageSize))
    }, [index, selected?.id])
    return <section className="ae-card" aria-label="Audit timeline">
        <div className="ae-bar"><h2>Timeline</h2>
            <div className="ae-row">
                <div className="ae-segment">
                    <Tool icon="list" label="Timeline view" aria-pressed={!compact} onClick={() => setCompact(false)}/>
                    <Tool icon="grid" label="Compact view" aria-pressed={compact} onClick={() => setCompact(true)}/>
                </div>
                <select value={oldest ? 'old' : 'new'} aria-label="Sort events" onChange={e => {
                    setOldest(e.target.value === 'old'); paginate(0)
                }}><option value="new">Newest first</option><option value="old">Oldest first</option></select>
            </div>
        </div>
        <div className="ae-pad">
            <div className="ae-bar ae-plain"><span className="ae-kicker">Days with events · UTC</span>
                <Btn kind="text-btn" disabled={!day} onClick={() => {filter(''); paginate(0)}}>All days</Btn></div>
            <div className="ae-days">{days.map(([date, count]) => <button key={date}
                title={date + ' · ' + count + ' events'} aria-label={'Filter to ' + date}
                aria-pressed={date === day} onClick={() => {filter(day === date ? '' : date); paginate(0)}}>
                <span>{'•'.repeat(Math.min(count, 3))}</span>{date.slice(5)}</button>)}</div>
        </div>
        {ordered.slice(start, start + pageSize).map((row, i, rows) => {
            const count = groups.get(row.transactionId?.toLowerCase() || '')?.length
            return <div key={row.id}>
                {(!i || dayOf(row) !== dayOf(rows[i - 1])) && <div className="ae-day">{dayOf(row)} · UTC</div>}
                <button className={'ae-event' + (compact ? ' ae-compact' : '')} aria-pressed={selected?.id === row.id}
                    disabled={busy} onClick={() => choose(row)}>
                    <time>{stamp(row.at).slice(11, 19)}</time>
                    {!compact && <span className={'ae-glyph' + (glyph(row.operation) === 'trash' ? ' ae-risk' : '')}>
                        <Icon name={glyph(row.operation)}/></span>}
                    <span className="ae-flex"><strong>{row.operation} · {recordLabel(row, data.privacy)}</strong>
                        <span className="ae-muted"> {data.privacy ? 'Actor hidden' : row.actor}</span>
                        {!compact && !!row.fields?.length && <small>{row.fields.join(' · ')}</small>}</span>
                    {count && count > 1 ? <span className="ae-tag"><Icon name="tree" size={13}/>{count} events</span> : null}
                    <Icon name="chevron" size={14}/>
                </button>
            </div>
        })}
        <div className="ae-bar"><small>{start + 1}–{Math.min(ordered.length, start + pageSize)} of {ordered.length} events</small>
            <div className="ae-row">
                <Btn disabled={!start} onClick={() => paginate(page - 1)}>Previous</Btn>
                <Btn disabled={start + pageSize >= ordered.length} onClick={() => paginate(page + 1)}>Next</Btn>
            </div>
        </div>
    </section>
}

export function Transactions({groups, data, selected, busy, choose, expand, pinGroup}: Selection & {
    expand: (row: AuditEvent) => void; pinGroup: (ids: string[]) => void
}) {
    return <section className="ae-card"><div className="ae-bar"><h2>Recorded transactions</h2><small>{groups.size} loaded</small></div>
        <p className="ae-pad">A shared transaction ID links these events. Order and timing alone cannot establish cause.</p>
        {!groups.size && <Empty title="No recorded transaction IDs"/>}
        {[...groups].map(([key, rows], i) => {
            const records = data.privacy ? undefined :
                new Set(rows.filter(r => r.recordId).map(r => r.table + '/' + r.recordId))
            return <details key={key} open={rows.some(r => r.id === selected?.id)} className="ae-group">
                <summary>Transaction {data.privacy ? i + 1 : short(key)} · {rows.length} {rows.length === 1 ? 'event' : 'events'} · {
                    records ? `${records.size} known ${records.size === 1 ? 'record' : 'records'}` : 'Record count hidden'
                }</summary>
                {rows.map(r => <button className="ae-event" key={r.id} aria-pressed={r.id === selected?.id} disabled={busy}
                    onClick={() => choose(r)}><Icon name="tree" size={15}/>{stamp(r.at)} · {r.operation} · {recordLabel(r, data.privacy)}</button>)}
                <div className="ae-bar">
                    <Btn icon="search" disabled={busy} onClick={() => expand(rows[0])}>Search across records</Btn>
                    {!data.privacy && <Btn icon="bookmark" disabled={busy} onClick={() => pinGroup(rows.map(r => r.id))}>Pin group</Btn>}
                </div>
            </details>
        })}
    </section>
}

export function Related({data, related, busy, open}: {
    data: AuditState; related: RecordHit[]; busy: boolean; open: (record: RecordHit) => void
}) {
    return <section className="ae-card"><div className="ae-bar"><h2>Related Records</h2></div>
        <p className="ae-pad">References in the selected event are historical evidence. A relationship may have changed since.</p>
        {!related.length && <Empty icon="link" title="No recorded references available for this event"/>}
        {related.map((r, i) => <button key={i} className="ae-event" onClick={() => open(r)} disabled={busy || !r.id}>
            <span className="ae-glyph"><Icon name="link"/></span>
            <span className="ae-flex">{r.table} · {data.privacy ? 'Related record ' + (i + 1) : r.name}
                <small>Recorded reference</small></span><Icon name="chevron"/>
        </button>)}
    </section>
}

export function Inspector({data, row, count, busy, close, transaction, traces, openTrace, reveal, field, pin, support,
    pinned, compare, related, history, revealAll, mask, disclosure}: {
    data: AuditState; row: AuditEvent; count?: number; busy: boolean; close: () => void
    transaction: () => void; traces: () => void; openTrace?: (id: string) => void
    reveal: (name: string) => void; field: (name: string) => void; pin: () => void; pinned: boolean
    revealAll: () => void; mask: () => void; disclosure?: Detail
    compare: () => void; related: () => void; history: () => void; support: (row: AuditEvent) => void
}) {
    const [expanded, expand] = useState(false)
    const detail = data.detail?.eventId === row.id ? data.detail : undefined
    const original = !data.privacy && disclosure?.eventId === row.id ? disclosure : undefined
    const masked = detail?.changes.filter(c => c.masked) ?? []
    const never = !data.managed && data.settings.reveal === 'never'
    const eligible = data.privacy || never ? 0 : masked.filter(c => c.canReveal).length
    const revealed = original?.revealedCount ?? 0
    const evidence = row.evidenceId && row.evidenceId !== row.id && data.events.find(e => e.id === row.evidenceId)
    return <aside aria-label="Event details" className={'ae-card ae-inspector' + (expanded ? ' ae-wide' : '')}>
        <div className="ae-bar"><h2>Event details</h2><div className="ae-row">
            {revealed > 0 && <Btn icon="lock" onClick={mask}>Mask now</Btn>}
            <Tool icon="expand" label={expanded ? 'Restore inspector' : 'Expand inspector'} onClick={() => expand(!expanded)}/>
            <Tool icon="close" label="Close inspector" onClick={close}/></div>
            {revealed > 0 && <small role="status">{revealed} {revealed === 1 ? 'field' : 'fields'} temporarily revealed for this event.</small>}
        </div>
        <div className="ae-pad">
            <div className="ae-bar ae-plain"><span className="ae-tag">{row.operation}</span><small>{stamp(row.at)}</small></div>
            <dl>
                <dt>Record</dt><dd>{row.recordId ? <Btn kind="text-btn" icon="arrow" disabled={busy}
                    onClick={history}>{recordLabel(row, data.privacy)}</Btn> : row.table}</dd>
                <dt>Actor</dt><dd>{data.privacy ? 'Hidden' : row.actor}</dd>
                {!data.privacy && row.caller && <><dt>Caller</dt><dd>{row.caller}</dd></>}
                <dt>Action</dt><dd>{row.tableAuditChange ? `${row.operation} (${row.action})` : row.action}</dd>
                {!data.privacy && <><dt>Audit ID</dt><dd>{row.id}</dd>
                    {row.recordId && <><dt>Record ID</dt><dd>{row.recordId}</dd></>}</>}
            </dl>
        </div>
        <div className="ae-pad">
            {!row.tableAuditChange && <div className="ae-bar ae-plain"><span className="ae-kicker">Changed fields</span><small>Before → after</small></div>}
            {!row.tableAuditChange && !data.privacy && masked.length > 0 && revealed < masked.length &&
                (eligible > revealed ? <div className="ae-row">
                    <Btn icon="eye" disabled={busy} onClick={revealAll}>Reveal all</Btn>
                    <small className="ae-flex">{eligible} of {masked.length} masked fields eligible in this event.
                        {!data.managed && data.settings.reveal === 'field' ? ' Confirm each field.' : ' Approval required.'}</small>
                </div> : <small>{never ? 'Never reveal is active. Review the policy in Masking.' :
                    'Access or masking rules keep the remaining values hidden.'}</small>)}
            {row.tableAuditChange ? <p>This event changed table auditing settings. No record fields changed.</p> :
                !detail ? <p>{busy ? 'Loading details…' : 'Summary only. Details are unavailable.'}</p> :
                !detail.changes.length ? <p>{detail.kind} · No field differences returned.</p> :
                    (original ?? detail).changes.map((c, i) => <div key={i} className="ae-change">
                        <div className="ae-bar ae-plain">
                            <Btn kind="text-btn" disabled={busy || data.privacy} onClick={() => field(c.field)}>{c.field}</Btn>
                            {!data.privacy && !never && c.masked && c.canReveal &&
                                <Btn kind="text-btn" icon="eye" disabled={busy} onClick={() => reveal(c.field)}>Reveal</Btn>}
                        </div>
                        <Values before={c.before} after={c.after} privacy={data.privacy}/>
                    </div>)}
        </div>
        <div className="ae-pad">
            <div className="ae-kicker">Correlation evidence</div>
            {evidence && <button className="ae-option" disabled={busy} onClick={() => support(evidence)}>
                <Icon name="clock"/><span className="ae-flex">Inspect earlier matching change
                    <small>{evidence.operation} · {stamp(evidence.at)}</small></span><Icon name="chevron"/>
            </button>}
            {count ? <button className="ae-option" disabled={busy} onClick={transaction}>
                <Icon name="tree"/><span className="ae-flex">Recorded transaction
                    <small>{count} loaded · {data.privacy ? 'ID hidden' : row.transactionId}</small></span><Icon name="chevron"/>
            </button> : <p>No transaction ID recorded.</p>}
            {!!detail?.related.length && <Btn kind="text-btn" icon="link" disabled={busy} onClick={related}>
                {detail.related.length} recorded {detail.related.length === 1 ? 'reference' : 'references'}</Btn>}
            {openTrace && !data.privacy && !row.tableAuditChange && <>
                <Btn icon="activity" disabled={busy} kind="text-btn" onClick={traces}>Find nearby traces</Btn>
                {detail && data.traces && <><p>Suggestions only · {data.traces.length} nearby traces. Timing does not prove causation.</p>
                    {data.traces.map(t => <button key={t.id} className="ae-option" disabled={busy} onClick={() => openTrace(t.id)}>
                        <Icon name="external"/><span>{t.name}<small>{stamp(t.at)} · {t.reason}</small></span>
                    </button>)}</>}
            </>}
            {!openTrace && !row.tableAuditChange && <Notice>Trace access unavailable. Audit evidence remains available.</Notice>}
        </div>
        <div className="ae-bar">
            {!data.privacy && <Btn icon="bookmark" disabled={busy} aria-pressed={pinned} onClick={pin}>{pinned ? 'Unpin event' : 'Pin event'}</Btn>}
            <Btn icon="layers" kind="primary" disabled={busy || !row.recordId} onClick={compare}>Compare</Btn>
        </div>
    </aside>
}
export function Values({before, after, privacy}: {before: string; after: string; privacy: boolean}) {
    return <div className="ae-values"><span>{privacy ? 'Masked' : before}</span><Icon name="arrow" size={14}/>
        <strong>{privacy ? 'Masked' : after}</strong></div>
}
