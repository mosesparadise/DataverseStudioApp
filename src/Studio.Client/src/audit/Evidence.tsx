import {useState} from 'react'
import {Btn, Empty, Notice} from '../Controls'
import {recordLabel, stamp, type AuditEvent, type AuditState, type CompareRequest, type Comparison, type Mode, type Sender} from './contracts'
import {Values} from './Timeline'

type EvidenceProps = {
    row: AuditEvent; data: AuditState; busy: boolean; send: Sender; pin: (ids: string[]) => void
}
function timestamp(input: string) {
    return new Date(input + 'Z').toISOString()
}
function sameRecord(a: AuditEvent, b: AuditEvent) {
    return a.table === b.table && a.recordId && a.recordId === b.recordId
}
export function comparisonFields(fields: Comparison[], changedOnly: boolean) {
    const visible = changedOnly ? fields.filter(field => field.outcome === 'Changed') : fields
    const count = visible.length + ' of ' + fields.length + (fields.length === 1 ? ' field' : ' fields') + ' shown'
    return {visible, count}
}
export function ComparisonView({row, data, busy, send, pin}: EvidenceProps) {
    const [mode, setMode] = useState<Mode>('events')
    const [from, setFrom] = useState(new Date(row.at).toISOString().slice(0, 23))
    const [to, setTo] = useState(new Date().toISOString().slice(0, 23))
    const [leftId, setLeft] = useState(row.id)
    const [rightId, setRight] = useState(row.id)
    const [beforeLeft, setBeforeLeft] = useState(true)
    const [beforeRight, setBeforeRight] = useState(false)
    const [recordedOnly, setRecorded] = useState(false)
    const [changedOnly, setChanged] = useState(false)
    const [last, setLast] = useState<CompareRequest>()
    const options = data.events.filter(event => sameRecord(row, event)).map((event, i) =>
        <option key={event.id} value={event.id}>{stamp(event.at)} · {event.operation} · #{i + 1}</option>)
    const valid = row.recordId && (mode === 'events' || (from && (mode === 'now' || to)))
    const request: CompareRequest | undefined = !valid ? undefined : {
        op: 'compare', searchId: data.searchId, eventId: row.id, mode, recordedOnly,
        ...(mode === 'events' ? {leftId, rightId, beforeLeft, beforeRight} :
            {from: timestamp(from), to: mode === 'dates' ? timestamp(to) : undefined})
    }
    const result = request && JSON.stringify(request) === JSON.stringify(last) ? data.comparison : undefined
    const {visible, count} = comparisonFields(result ?? [], changedOnly)
    async function compare() {
        if (request) {
            setLast(undefined)
            if (await send(request)) setLast(request)
        }
    }
    return <section className="ae-card"><div className="ae-bar"><h2>Snapshot Compare</h2>
        <select aria-label="Comparison mode" value={mode} onChange={e => setMode(e.target.value as Mode)}>
            <option value="events">Two events</option><option value="dates">Two times</option>
            <option value="now">Compare with current</option>
        </select></div>
        <div className="ae-pad ae-tint">
            <div className="ae-bar ae-plain"><strong>{recordLabel(row, data.privacy)}</strong><small>All times UTC</small></div>
            {mode === 'events' ? <div className="ae-grid">
                <label>A · Event<select value={leftId} onChange={e => setLeft(e.target.value)}>{options}</select>
                    <select value={beforeLeft ? 'before' : 'after'} aria-label="Side A" onChange={e => setBeforeLeft(e.target.value === 'before')}>
                        <option value="before">Before</option><option value="after">After</option>
                    </select></label>
                <label>B · Event<select value={rightId} onChange={e => setRight(e.target.value)}>{options}</select>
                    <select value={beforeRight ? 'before' : 'after'} aria-label="Side B" onChange={e => setBeforeRight(e.target.value === 'before')}>
                        <option value="before">Before</option><option value="after">After</option>
                    </select></label>
            </div> : <div className="ae-grid">
                <label>A · Snapshot at<input type="datetime-local" step="0.001" value={from} onChange={e => setFrom(e.target.value)}/></label>
                {mode === 'dates' ? <label>B · Compare with<input type="datetime-local" step="0.001" value={to}
                    onChange={e => setTo(e.target.value)}/></label> : <p>B · Read the current record on demand, subject to access.</p>}
            </div>}
            <div className="ae-bar ae-plain"><div className="ae-row">
                <label><input type="checkbox" checked={recordedOnly} onChange={e => setRecorded(e.target.checked)}/>Recorded only</label>
                <label><input type="checkbox" checked={changedOnly} onChange={e => setChanged(e.target.checked)}/>Changed only</label>
            </div>
                <Btn kind="primary" icon="layers" disabled={busy || !valid} onClick={compare}>Run comparison</Btn>
            </div>
        </div>
        {!result ? <p className="ae-pad">Compare recorded differences and supported historical values for this record.
            Gaps can leave parts of either snapshot unknown.</p> : !visible.length ?
            <Empty title={changedOnly ? 'No confirmed changes to show' : 'No comparable fields returned'}/> :
            <ComparedFields fields={visible} privacy={data.privacy}/>}
        {result && <div className="ae-bar ae-tint">
            <p>{count} · {data.restoredQuery || data.sharedEvidence ? 'Rechecked pins' : 'Loaded history'}</p>
            <Btn icon="bookmark" disabled={busy} onClick={async () => {
                if (await send({op: 'pinComparison', searchId: data.searchId, changedOnly}))
                    pin(mode === 'events' ? [row.id, leftId, rightId] : [row.id])
            }}>
                Pin comparison</Btn></div>}
    </section>
}

export function ComparedFields({fields, privacy}: {fields: Comparison[]; privacy: boolean}) {
    return fields.map((c, i) => <div className="ae-pad" key={i}>
                <div className="ae-bar ae-plain"><h3>{c.field}</h3><small>{privacy ? 'Masked' : c.outcome}</small></div>
                <div className="ae-grid ae-compare">
                    {[[c.left, c.leftState, c.leftSource], [c.right, c.rightState, c.rightSource]].map(([value, state, source], index) =>
                        <div key={index}><strong>{privacy ? 'Masked' : value}</strong>
                            <span className={'ae-tag' + (state === 'Recorded' ? '' : ' ae-gap')}>{privacy ? 'Protected' : state}</span>
                            {source && !privacy && <small>Source · {source}</small>}
                        </div>)}
                </div>
            </div>)
}

export function LifecycleView({row, data, busy, send, pin, initialField, open}: EvidenceProps & {
    initialField: string; open: (row: AuditEvent) => void
}) {
    const fields = [...new Set([...data.events.filter(event => sameRecord(row, event)).flatMap(event => event.fields || []),
        ...(data.detail?.eventId === row.id ? data.detail.changes.map(c => c.field) : [])])]
    const [field, setField] = useState(initialField || fields[0] || '')
    const [loaded, setLoaded] = useState('')
    async function load() {
        setLoaded('')
        if (await send({op: 'lifecycle', searchId: data.searchId, eventId: row.id, field: field.trim()})) setLoaded(field)
    }
    return <section className="ae-card"><div className="ae-bar"><h2>Field Lifecycle</h2><small>{recordLabel(row, data.privacy)}</small></div>
        <div className="ae-pad ae-tint"><div className="ae-inline">
            <label>Field logical name<input maxLength={128} list="ae-fields" autoComplete="off" value={field}
                onChange={e => setField(e.target.value)}/></label>
            <datalist id="ae-fields">{fields.map(f => <option key={f} value={f}/>)}</datalist>
            <Btn icon="activity" kind="primary" onClick={load} disabled={busy || !field.trim() || !row.recordId}>Follow field</Btn>
        </div></div>
        {loaded === field && loaded && data.lifecycle && !data.lifecycle.length && <Empty title="No field history returned"/>}
        {loaded === field && !!loaded && data.lifecycle?.map((life, i) => {
            const event = data.events.find(e => e.id === life.eventId)
            return <div className="ae-pad" key={i}>
                <div className="ae-bar ae-plain"><strong>{stamp(life.at)}</strong><small>{data.privacy ? 'Actor hidden' : life.actor}</small></div>
                <Values before={life.before} after={life.after} privacy={data.privacy}/>
                <div className="ae-bar ae-plain">
                    <p>{data.privacy ? 'Values protected' : life.note}</p>
                    {event && <div className="ae-row">
                        <Btn disabled={busy} onClick={() => open(event)}>View event</Btn>
                        <Btn disabled={busy} icon="bookmark" onClick={() => pin([life.eventId])}>Pin change</Btn>
                    </div>}
                </div>
            </div>
        })}
        <Notice>Only recorded changes and supported intervals are shown. A gap in the audit history can hide further changes.</Notice>
    </section>
}
