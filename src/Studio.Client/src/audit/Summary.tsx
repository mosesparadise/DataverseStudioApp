import {useState} from 'react'
import {Btn, Dialog, Empty, Notice, Tool} from '../Controls'
import {ComparedFields, comparisonFields} from './Evidence'
import {recordLabel, stamp, type Annotation, type AuditEvent, type AuditState, type ReportFormat, type ReportProfile,
    type PinnedComparison, type Sender, type SharedCase} from './contracts'

export type Draft = {name: string; notes: string; pins: string[]; caseId?: string; snapshot: boolean}
export function emptyDraft(): Draft {
    return {name: '', notes: '', pins: [], snapshot: false}
}

export function Summary({data, send, busy, draft, update, open, reopen, error}: {
    data: AuditState; send: Sender; busy: boolean; draft: Draft; update: (draft: Draft) => void
    open: (event: AuditEvent) => void; reopen: (id: string, sharedVersion?: number) => void; error: string
}) {
    const [format, setFormat] = useState<ReportFormat>('PDF')
    const [profile, setProfile] = useState<ReportProfile>('standard')
    const [dialog, setDialog] = useState<'preview' | 'delete' | 'saved'>()
    const [removeId, setRemove] = useState('')
    const [hidden, setHidden] = useState<string[]>([])
    const {name, notes, pins, caseId, snapshot} = draft
    const eventIds = pins.filter(id => !hidden.includes(id))
    const searchId = data.searchId
    const enabled = !busy && eventIds.length > 0
    const close = () => { if (!busy) setDialog(undefined) }
    async function save() {
        const result = await send({op: 'save', name: name.trim(), caseId, notes, snapshot, searchId, eventIds})
        if (!result) return
        const item = result.cases?.find(c => caseId ? c.id === caseId : c.name === name.trim())
        if (item) update({...draft, caseId: item.id})
    }
    async function preview() {
        const result = await send({op: 'preview', searchId, format, profile, eventIds})
        if (result?.report) setDialog('preview')
    }
    async function remove() {
        const result = await send({op: 'delete', caseId: removeId})
        if (!result) return
        if (caseId === removeId) update(emptyDraft())
        setDialog('saved')
    }
    return <section className="ae-card">
        <div className="ae-bar"><h2>Investigation Summary</h2>
            <Btn icon="folder" disabled={busy} onClick={() => setDialog('saved')}>Saved ({data.cases?.length || 0})</Btn>
        </div>
        <div className="ae-bar ae-tint">
            <input aria-label="Investigation name" placeholder="Investigation name" value={name} maxLength={80}
                autoComplete="off" spellCheck={false} disabled={busy} onChange={e => update({...draft, name: e.target.value})}/>
            <div className="ae-row">{caseId && <Btn disabled={busy} onClick={() => update({...draft, caseId: undefined, name: ''})}>
                Save as new</Btn>}
                <Btn kind="primary" icon="bookmark" disabled={!enabled || !name.trim()} onClick={save}>
                    {caseId ? 'Update investigation' : 'Save investigation'}</Btn></div>
        </div>
        <div className="ae-summary">
            <div>
                <div className="ae-bar"><strong>Pinned evidence · {eventIds.length} of {pins.length} selected</strong>
                    <Btn kind="text-btn" disabled={busy || !pins.length} onClick={() => setHidden(eventIds.length ? pins : [])}>
                        {eventIds.length ? 'Clear selection' : 'Select all'}</Btn></div>
                {!pins.length && <Empty icon="bookmark" title="No pinned events"><p>Pin an event from the timeline to keep it here.</p></Empty>}
                {pins.map((id, i) => {
                    const row = data.events.find(e => e.id === id)
                    return <div className="ae-event" key={id}>
                        <input type="checkbox" disabled={busy} checked={!hidden.includes(id)} aria-label={'Include event ' + (i + 1)}
                            onChange={e => setHidden(e.target.checked ? hidden.filter(h => h !== id) : [...hidden, id])}/>
                        <button className="ae-flex" disabled={busy || !row} onClick={() => row && open(row)}>
                            {row ? <>{row.operation} · {recordLabel(row, false)}<small>{stamp(row.at)}</small></> : 'Evidence unavailable'}
                        </button>
                        <Tool label={'Unpin event ' + (i + 1)} disabled={busy} icon="close"
                            onClick={() => update({...draft, pins: pins.filter(p => p !== id)})}/>
                    </div>
                })}
                <div className="ae-pad">
                    <div className="ae-kicker">Masked report</div>
                    <div className="ae-grid">
                        <label>Report profile<select value={profile} onChange={e => setProfile(e.target.value as ReportProfile)}>
                            <option value="standard">Standard</option><option value="technical">Internal technical</option>
                        </select></label>
                        <label>Format<select value={format} onChange={e => setFormat(e.target.value as ReportFormat)}>
                            {['PDF', 'Excel', 'JSON', 'CSV'].map(f => <option key={f}>{f}</option>)}
                        </select></label>
                    </div>
                    <p>Private notes and temporary reveals stay out of reports. Review the selected evidence before saving.</p>
                    <div><Btn icon="download" disabled={!enabled} onClick={preview}>Preview report</Btn></div>
                </div>
            </div>
            <div className="ae-pad ae-tint">
                <label>Private notes<textarea value={notes} rows={5} disabled={busy} maxLength={1000} spellCheck={false}
                    autoComplete="off" placeholder="Add a finding. Avoid personal data."
                    onChange={e => update({...draft, notes: e.target.value})}/></label>
                <p>Live references are checked again on open.</p>
                <label><input type="checkbox" disabled={busy} checked={snapshot}
                    onChange={e => update({...draft, snapshot: e.target.checked})}/>Keep a masked snapshot</label>
                <p>A masked snapshot preserves field names only. Local copies follow the environment’s retention policy.</p>
            </div>
        </div>
        {data.sharedEvidence && <div className="ae-pad">
            <h3>{data.sharedEvidence.archive ? 'Authorized archive' : 'Saved evidence'}</h3>
            {data.sharedEvidence.annotation && <p>Annotation · {data.sharedEvidence.annotation}</p>}
            {data.sharedEvidence.snapshots.map(s => <div key={s.auditId}>
                <small>Field names only · {s.auditId}</small>
                <strong>{s.fields.join(' · ') || 'No field names retained'}</strong>
            </div>)}
        </div>}
        {!data.privacy && data.pinnedComparison && <ComparisonSummary pin={data.pinnedComparison} selected={eventIds}/>}
        {data.managed?.sharing && <Sharing data={data} send={send} busy={busy} eventIds={eventIds} reopen={reopen}/>}
        {dialog === 'saved' && <Dialog title="Saved investigations" close={close}>
            {!data.cases?.length && <Empty title="No saved investigations"/>}
            {data.cases?.map(c => <div className="ae-bar" key={c.id}>
                <button className="ae-flex" disabled={busy} onClick={() => {close(); reopen(c.id)}}>
                    <strong>{c.name}</strong><small>{!!c.eventIds.length && c.eventIds.length + ' events · '}{c.snapshotUntil ?
                        'Masked snapshot until ' + stamp(c.snapshotUntil) : 'Live references'}</small>
                </button>
                <Tool label={'Delete ' + c.name} icon="trash" disabled={busy}
                    onClick={() => {setRemove(c.id); setDialog('delete')}}/>
            </div>)}
        </Dialog>}
        {dialog === 'delete' && <Dialog title="Delete local investigation?" close={close} footer={<>
            <Btn onClick={close} disabled={busy}>Cancel</Btn><Btn icon="trash" onClick={remove} disabled={busy}>Delete</Btn></>}>
            <p>Delete the local references, private notes and any masked snapshot for {data.cases?.find(c => c.id === removeId)?.name}?</p>
            {error && <Notice danger>{error}</Notice>}
        </Dialog>}
        {dialog === 'preview' && data.report && <Dialog title="Masked report preview" close={close} footer={<>
            <Btn onClick={close} disabled={busy}>Cancel</Btn>
            <Btn kind="primary" icon="download" disabled={busy} onClick={async () => {
                if (await send({op: 'export', searchId})) setDialog(undefined)
            }}>Save {format}</Btn></>}>
            <p>{format} · {profile === 'technical' ? 'Internal technical' : 'Standard'} · {eventIds.length} selected</p>
            <pre className="ae-report">{data.report}</pre>
            {error && <Notice danger>{error}</Notice>}
        </Dialog>}
    </section>
}

function ComparisonSummary({pin, selected}: {pin: PinnedComparison; selected: string[]}) {
    if (!pin.eventIds.every(id => selected.includes(id)))
        return <Notice>Select all comparison events to include the comparison when saving.</Notice>
    const {visible, count} = comparisonFields(pin.fields, pin.changedOnly)
    const mode = {dates: 'Two times', now: 'Compared with current', events: 'Two events'}[pin.mode]
    return <details className="ae-group">
        <summary>Snapshot comparison · {count} · {pin.rechecked ? 'Rechecked pins' : 'Loaded history'}</summary>
        <div className="ae-pad">
            <strong>{mode}{pin.recordedOnly && ' · Recorded only'}{pin.changedOnly && ' · Changed only'}</strong>
            <p>{pin.rechecked
                ? 'Recomputed from accessible pinned events. Review the saved search to check surrounding history.'
                : 'Reopening rechecks only the saved events. Fields or inferred values from surrounding history may be missing.'}</p>
            {!visible.length && <p>{pin.changedOnly ? 'No confirmed changes to show' : 'No comparable fields returned'}</p>}
        </div>
        <ComparedFields fields={visible} privacy={false}/>
    </details>
}

function Sharing({data, send, busy, eventIds, reopen}: {
    data: AuditState; send: Sender; busy: boolean; eventIds: string[]; reopen: (id: string, version: number) => void
}) {
    const [recipient, setRecipient] = useState('')
    const [annotation, setAnnotation] = useState<Annotation>('review')
    const [snapshot, setSnapshot] = useState(false)
    const [archive, setArchive] = useState(false)
    const [confirm, setConfirm] = useState<SharedCase | 'send'>()
    async function share() {
        if (!confirm) return
        const result = await send(confirm === 'send' ? {
            op: 'share', searchId: data.searchId, eventIds, recipientId: recipient.trim(), annotation, snapshot,
            ...(data.managed?.archives && snapshot && archive ? {archive: true} : {})
        } : {op: 'unshare', caseId: confirm.caseId, version: confirm.version})
        if (result) {setRecipient(''); setSnapshot(false); setArchive(false); setConfirm(undefined)}
    }
    return <div className="ae-pad">
        <div className="ae-bar ae-plain"><h3>Enterprise collaboration</h3>
            <Btn icon="refresh" disabled={busy} onClick={() => send({op: 'shared'})}>Shared investigations</Btn></div>
        {data.shared?.map(item => <div key={item.caseId} className="ae-row">
            <button disabled={busy} className="ae-flex" onClick={() => reopen(item.caseId, item.version)}>
                {item.owner ? 'Shared by you' : 'Shared with you'}
                <small>{stamp(item.created)} · {item.archive ? 'Archive' : 'Live references'}</small>
            </button>
            {item.owner && data.managed?.canDelete !== false &&
                <Btn disabled={busy} onClick={() => setConfirm(item)}>Delete shared copy</Btn>}
        </div>)}
        {data.managed?.canShare !== false && <>
        <div className="ae-grid">
            <label>Recipient object ID<input value={recipient} maxLength={36} placeholder="Directory object GUID" autoComplete="off" onChange={e => setRecipient(e.target.value)}/></label>
            <label>Annotation<select value={annotation} onChange={e => setAnnotation(e.target.value as Annotation)}>
                <option value="review">Review</option><option value="verified">Verified</option><option value="follow-up">Follow up</option>
            </select></label>
        </div>
        <div className="ae-bar ae-plain">
            <label><input type="checkbox" checked={snapshot} onChange={e => {
                setSnapshot(e.target.checked); setArchive(false)
            }}/>Include masked snapshot</label>
            {snapshot && data.managed?.archives && <label><input type="checkbox" checked={archive}
                onChange={e => setArchive(e.target.checked)}/>Archive if the source later becomes unavailable</label>}
            <Btn icon="link" disabled={busy || !eventIds.length || eventIds.length > 10 ||
                !/^[a-f\d]{8}(-[a-f\d]{4}){3}-[a-f\d]{12}$/i.test(recipient)}
                onClick={() => setConfirm('send')}>Review sharing</Btn>
        </div>
        <p>Select up to 10 events and a recipient GUID. A masked snapshot preserves field names only.</p>
        </>}
        {confirm && <Dialog title={confirm === 'send' ? 'Review sharing' : 'Delete shared copy'} close={() => setConfirm(undefined)}
            footer={<><Btn disabled={busy} onClick={() => setConfirm(undefined)}>Cancel</Btn>
                <Btn kind="primary" disabled={busy} onClick={share}>{confirm === 'send' ? 'Share' : 'Delete for everyone'}</Btn></>}>
            {confirm === 'send' ? <p>Share {eventIds.length} selected references and the “{annotation}” tag with {recipient}
                {snapshot ? archive ? ', including an archive that can outlive the source' : ', including a masked snapshot' : ''}?
                Private notes stay on this device.</p> :
                <p>Delete this shared copy for everyone, including the owner?</p>}
        </Dialog>}
    </div>
}
