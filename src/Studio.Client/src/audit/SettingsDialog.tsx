import {useState} from 'react'
import {Btn, Dialog, Notice} from '../Controls'
import type {AuditState, Settings} from './contracts'

function rules(raw: string) {
    return [...new Set(raw.trim().toLowerCase().split(/[\s,]+/).filter(Boolean))]
}

export function SettingsDialog({data, close, apply, environment, trace}: {
    data: AuditState; close: () => void; apply: (s: Settings) => void; environment: string; trace: boolean
}) {
    const {settings, managed} = data
    const [hide, setHide] = useState(settings.hidden.join('\n'))
    const [show, setShow] = useState(settings.visible.join('\n'))
    const [autoTrace, setAuto] = useState(settings.autoTrace)
    const [reveal, setReveal] = useState(settings.reveal)
    const hidden = rules(hide), visible = rules(show)
    const invalid = hidden.length > 32 || visible.length > 32 || [...hidden, ...visible].some(
        rule => !/^[a-z][a-z0-9_]{0,127}\.[a-z][a-z0-9_]{0,127}$/.test(rule))
    return <Dialog title="Audit masking" close={close} footer={<>
        <Btn onClick={close}>Cancel</Btn>
        <Btn kind="primary" disabled={invalid} onClick={() => apply({visible, hidden, autoTrace, reveal})}>
            Apply settings</Btn></>}>
        <div className="ae-settings">
            <p>{environment} · {managed ? 'Managed policy' : 'Personal settings'}</p>
            <Notice>{managed ? 'You can apply stricter masking here. Your administrator manages the other settings.' :
                'Unclassified fields stay masked. Only mark a field as non-sensitive after reviewing its contents.'}</Notice>
            <label>Always mask<textarea rows={3} autoComplete="off" spellCheck={false} placeholder="table.field"
                value={hide} onChange={e => setHide(e.target.value)}/></label>
            <label>Reviewed non-sensitive fields<textarea rows={3} autoComplete="off" spellCheck={false}
                value={show} placeholder="table.field" disabled={!!managed} onChange={e => setShow(e.target.value)}/></label>
            <p>Enter one table.field per line, up to 32 rules per list. Masking takes precedence.</p>
            {invalid && <Notice danger>Check the number and format of your rules.</Notice>}
            <label>Reveal policy<select value={reveal} disabled={!!managed}
                onChange={e => setReveal(e.target.value as Settings['reveal'])}>
                <option value="never">Never reveal</option>
                <option value="field">Confirm each field</option>
                <option value="session">Allow approved session access</option>
            </select></label>
            <label><input type="checkbox" disabled={!!managed || !trace} checked={autoTrace}
                onChange={e => setAuto(e.target.checked)}/>Look for nearby traces when inspecting an event</label>
            <p>Applying settings clears the open investigation and temporary reveals. Save any work first.</p>
        </div>
    </Dialog>
}
