import {useState} from 'react'
import {Btn, Notice, Tool} from '../Controls'
import {Icon} from '../Icon'
import type {AuditQuery, RecordHit, Sender} from './contracts'

const scopes = [
    ['One record', 'URL, table and ID, or search', 'search'],
    ['All records', 'Across the environment', 'database'],
    ['Deleted records', 'Retained deletion events', 'trash']
] as const
const methods = ['Record URL', 'Table and record ID', 'Record search'] as const
const operations = ['All operations', 'Create', 'Update', 'Delete', 'Access']
// datetime-local is an editor for UTC clock components. Never parse it as workstation time.
const utcInput = (time: number | string) => new Date(time).toISOString().slice(0, -1)
const ticksPerMillisecond = 10_000n
const ticksPerDay = 86_400_000n * ticksPerMillisecond

function boundary(input: string, original?: string) {
    const time = Date.parse(input + 'Z')
    if (!Number.isFinite(time)) return undefined
    // Dataverse timestamps may include 7 fractional digits. Keep those on an untouched
    // endpoint even when the browser normalizes seconds or trims trailing zeros.
    const iso = original && Date.parse(original) === time ? original : new Date(time).toISOString()
    const fraction = iso.match(/\.(\d+)/)?.[1] ?? ''
    const ticks = BigInt(time) * ticksPerMillisecond + BigInt(fraction.padEnd(7, '0').slice(3, 7))
    return {iso, ticks}
}

export function Search({query, close, submit, send, busy, privacy}: {
    query?: AuditQuery; close?: () => void; submit: (query: AuditQuery) => void
    send: Sender; busy: boolean; privacy: boolean
}) {
    const [scope, setScope] = useState(!privacy && (query?.url || query?.recordId || !query) ? 0 : query?.operation === 3 ? 2 : 1)
    const [method, setMethod] = useState(query?.recordId ? 1 : 0)
    const [table, setTable] = useState(query?.table || '')
    const [url, setUrl] = useState(query?.url || '')
    const [record, setRecord] = useState(query?.recordId || '')
    const [term, setTerm] = useState('')
    const [hits, setHits] = useState<RecordHit[]>()
    const [range, setRange] = useState(query ? 'custom' : '7')
    const [from, setFrom] = useState(() => utcInput(query?.from ?? Date.now() - 7 * 86400000))
    const [to, setTo] = useState(() => utcInput(query?.to ?? Date.now()))
    const [operation, setOperation] = useState(query?.operation || 0)
    const [actor, setActor] = useState(query?.actorId || '')
    const [field, setField] = useState(query?.field || '')
    const [value, setValue] = useState(query?.value || '')
    const byUrl = scope === 0 && method === 0
    const days = !scope ? 30 : table.trim() || actor.trim() ? 7 : 1
    const custom = range === 'custom'
    const start = custom && boundary(from, query?.from)
    const end = custom && boundary(to, query?.to)
    const timeError = custom && (!start || !end || start.ticks >= end.ticks ||
        end.ticks - start.ticks > BigInt(days) * ticksPerDay)
    const effectiveRange = custom ? range : String(Math.min(Number(range), days))
    const lookup = scope === 0 && method === 2
    function reset() {
        setRange('7')
        setOperation(0)
        setActor('')
        setField('')
        setValue('')
    }
    async function find() {
        setRecord('')
        const result = await send({op: 'find', table: table.trim(), text: term.trim()})
        setHits(result?.records)
    }
    return <form autoComplete="off" spellCheck={false} className="ae-card ae-search" onSubmit={e => {
        e.preventDefault()
        if (busy || timeError) return
        const now = Date.now()
        submit({
            from: start ? start.iso : new Date(now - Number(effectiveRange) * 86400000).toISOString(),
            to: end ? end.iso : new Date(now).toISOString(),
            table: !byUrl && table.trim() || undefined,
            recordId: scope === 0 && !byUrl && record.trim() || undefined,
            url: byUrl && url.trim() || undefined,
            actorId: actor.trim() || undefined,
            operation: scope === 2 ? 3 : operation || undefined,
            field: field.trim() || undefined,
            value: field.trim() && value.trim() || undefined
        })
    }}>
        <div className="ae-bar"><h2>Find audit events</h2>
            {close && <Tool label="Close search" icon="close" onClick={close}/>}</div>
        <fieldset disabled={busy}>
            <legend>Search scope</legend>
            <div className="ae-grid ae-three">
                {scopes.map(([title, help, icon], i) => <button type="button" key={title} aria-pressed={i === scope} disabled={privacy && !i}
                    className="ae-option" aria-label={title} onClick={() => {setScope(i); setOperation(0)}}>
                    <span className="ae-glyph"><Icon name={icon}/></span><span>{title}<small>{help}</small></span>
                </button>)}
            </div>
            <div className="ae-grid">
                {scope === 0 && <label>Find by<select value={method} onChange={e => {
                    setMethod(Number(e.target.value)); setRecord(''); setHits(undefined)
                }}>{methods.map((m, i) => <option key={m} value={i}>{m}</option>)}</select></label>}
                {byUrl ? <label>Record URL<input type="url" placeholder="Paste a record link from this environment"
                    value={url} maxLength={2048} required onChange={e => setUrl(e.target.value)}/></label> :
                    <label>Table logical name<input placeholder={scope ? 'All tables' : 'Logical name'} maxLength={128}
                        value={table} required={!scope || !!field.trim()} onChange={e => {
                            setTable(e.target.value); setHits(undefined); if (lookup) setRecord('')
                        }}/></label>}
                {scope === 0 && method === 1 && <label>Record ID<input value={record} placeholder="Record GUID"
                    required maxLength={38} onChange={e => setRecord(e.target.value)}/></label>}
                {lookup && <div className="ae-inline"><label>Record name<input required value={term}
                    maxLength={100} onChange={e => {setTerm(e.target.value); setHits(undefined); setRecord('')}}
                    onKeyDown={e => {if (e.key === 'Enter' && table.trim() && term.trim()) {e.preventDefault(); void find()}}}/>
                    </label><Btn onClick={find} disabled={!term.trim() || !table.trim()} icon="search">Find</Btn></div>}
            </div>
            {lookup && hits && (hits.length ? <label>Record<select required value={record} onChange={e => setRecord(e.target.value)}>
                <option value="">Select a result</option>
                {hits.map((h, i) => <option key={h.id} value={h.id}>{privacy ? 'Record ' + (i + 1) : h.name + ' · ' + h.id}</option>)}
            </select></label> : <Notice>No matching records were returned.</Notice>)}
            {scope === 2 && <Notice>Start with retained delete events. Open a record’s history to review earlier values.
                Missing current records alone do not prove deletion.</Notice>}
        </fieldset>
        <fieldset disabled={busy}>
            <legend>Event filters</legend>
            <div className="ae-grid ae-three">
                <label>Date range<select value={effectiveRange} onChange={e => setRange(e.target.value)}>
                    <option value="1">Last 24 hours</option><option value="3" disabled={days < 3}>Last 3 days</option>
                    <option value="7" disabled={days < 7}>Last 7 days</option><option value="30" disabled={days < 30}>Last 30 days</option>
                    <option value="custom">Custom range · UTC</option>
                </select></label>
                <label>Operation<select value={scope === 2 ? 3 : operation} disabled={scope === 2}
                    onChange={e => setOperation(Number(e.target.value))}>
                    {operations.map((o, i) => <option key={o} value={i}>{o}</option>)}
                </select></label>
                <label>Actor ID<input placeholder="All actors" value={actor} maxLength={38} disabled={privacy}
                    onChange={e => setActor(e.target.value)}/></label>
            </div>
            {custom && <div className="ae-grid">
                <label>From · UTC<input type="datetime-local" step="0.001" required value={from} onChange={e => setFrom(e.target.value)}/></label>
                <label>Until · UTC (exclusive)<input type="datetime-local" step="0.001" required value={to} onChange={e => setTo(e.target.value)}/></label>
            </div>}
            {timeError && <Notice danger>Choose a positive range up to {days === 1 ? '24 hours' : days + ' days'}.</Notice>}
            {scope !== 0 && <p>Search up to 24 hours across the environment, or 7 days with a table or actor.</p>}
            <div className="ae-grid">
                <label>Changed field<input placeholder="Any field" value={field} maxLength={128}
                    onChange={e => {setField(e.target.value); setValue('')}}/></label>
                <label>Old or new value<input disabled={!field.trim() || privacy} value={value} maxLength={200}
                    placeholder={field.trim() ? 'Any permitted value' : 'Choose a field first'} onChange={e => setValue(e.target.value)}/></label>
            </div>
            <p>Field searches check permitted details in batches. Use a table and field logical name to narrow the search.</p>
            {(scope === 2 || operation === 3) && field.trim() && <Notice>For deletions, Studio checks earlier changes
                to this field on the same table within the selected dates. The actor filter applies to the deletion.</Notice>}
        </fieldset>
        <div className="ae-bar ae-tint"><Btn kind="text-btn" onClick={reset} disabled={busy}>Reset filters</Btn>
            <div className="ae-row">{close && <Btn onClick={close}>Cancel</Btn>}
                <Btn type="submit" aria-label="Search audit history" kind="primary" icon="search"
                    disabled={busy || !!timeError || (lookup && !record)}>Search</Btn></div>
        </div>
    </form>
}
