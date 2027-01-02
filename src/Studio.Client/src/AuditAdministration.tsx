import {useCallback, useEffect, useRef, useState} from 'react';
import {reason, request} from './api';
import {Btn, Copy, Dialog, Empty, Facts, Heading, Notice} from './Controls';
import type {Workspace} from './contracts';
import {isGuid} from './trace';
import {
    fieldRules, fieldText, policyChanges, policyLabels, type AdminState, type AuditPolicy, type Difference, type Member
} from './auditPolicy';
import './styles/audit-administration.css';

type Command = {action: string; policy?: AuditPolicy; proposalId?: string; member?: Member; reason?: string};
type Save = (command: Command) => void;
const roles = {manager: 'Policy manager', read: 'Read audit', receive: 'Receive cases', share: 'Share cases', archive: 'Use archives', delete: 'Early deletion'};
const reveal = {masked: 'Masked only', field: 'One field at a time', session: 'This session'};
const lookup = {off: 'Off', manual: 'On request', auto: 'Automatic'};
const date = (value: string) => new Date(value).toLocaleString();

function Changes({rows}: {rows: Difference[]}) {
    return <table className="audit-changes">
        <thead><tr><th>Setting</th><th>Current</th><th>Proposed</th></tr></thead>
        <tbody>{rows.map(([setting, from, to]) => <tr key={setting}>
            <td>{setting}</td><td>{from}</td><td><strong>{to}</strong></td>
        </tr>)}</tbody>
    </table>;
}

function Editor({state, save}: {state: AdminState; save: Save}) {
    const [draft, edit] = useState(state.policy), [fields, type] = useState(fieldText(state.policy.fields));
    const [changes, review] = useState<Difference[]>(), [error, warn] = useState('');
    const [reasonCode, reasonFor] = useState('data-protection');
    const numeric = (key: 'maxDays' | 'maxPages' | 'graceMinutes' | 'snapshotDays' | 'noteDays' | 'pageSize', max: number) =>
        <label className="live-input">{policyLabels[key]}<input type="number" value={draft[key]} required
            min={key === 'graceMinutes' ? 0 : 1} max={max}
            onChange={e => edit({...draft, [key]: Number(e.target.value)})}/></label>;
    const toggle = (key: 'serviceOnly' | 'archive' | 'sharing' | 'earlyDeletion') =>
        <label className="live-check"><input type="checkbox" checked={draft[key]} disabled={!draft.sharing && key === 'archive'}
            onChange={e => edit({...draft, [key]: e.target.checked,
                ...(!e.target.checked && key === 'sharing' ? {archive: false} : {})})}/>{policyLabels[key]}</label>;
    const select = (key: 'traceLookup' | 'applicationReveal' | 'microsoftReveal', options: Record<string, string>) =>
        <label className="live-input">{policyLabels[key]}<select value={draft[key]}
            onChange={e => edit({...draft, [key]: e.target.value})}>
            {Object.entries(options).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
        </select></label>;

    return <form onSubmit={e => {
        e.preventDefault();
        warn('');
        try {
            const next = {...draft, fields: fieldRules(fields)};
            const delta = policyChanges(state.policy, next);
            if (!delta.length) return warn('No settings have changed.');
            edit(next);
            review(delta);
        } catch (e) { warn(reason(e)); }
    }}>
        <div className="audit-columns">
            <section className="surface live-box">
                <h2>Processing and privacy</h2>
                {toggle('serviceOnly')}
                <p>Assigned applications always use the service. Require it here for all managed connections.</p>
                <div className="audit-fields">{numeric('graceMinutes', 5)}{select('traceLookup', lookup)}</div>
                <p>Zero pauses access immediately. Up to five minutes lets users keep existing masked results visible during an outage.</p>
                <div className="audit-fields">{select('microsoftReveal', reveal)}{select('applicationReveal', reveal)}</div>
                <p>These are maximum permissions. Server responses remain masked. Users can choose stronger privacy settings.</p>
                <h3>Search limits</h3>
                <div className="audit-fields">{numeric('maxDays', 31)}{numeric('pageSize', 250)}{numeric('maxPages', 40)}</div>
            </section>
            <section className="surface live-box">
                <h2>Field protection</h2>
                <label className="live-input">Rules by table and field
                    <textarea rows={6} spellCheck={false} value={fields} maxLength={40000}
                        placeholder={'mask contact.emailaddress1\nreview account.category'} onChange={e => type(e.target.value)}/>
                </label>
                <p>Enter one rule per line. <code>mask</code> hides a field. <code>review</code> permits eligible values after safety checks.
                    Use lowercase logical names. Removing a rule restores automatic classification.</p>
                <h3>Sharing and retention</h3>
                <div className="audit-checks">{toggle('sharing')}{toggle('archive')}{toggle('earlyDeletion')}</div>
                <div className="audit-fields">{numeric('snapshotDays', 365)}{numeric('noteDays', 365)}</div>
                <p>Live references last until deletion. Independent archives can outlive source access for approved recipients.
                    Shorter retention also applies to existing copies.</p>
            </section>
        </div>
        {error && <Notice danger>{error}</Notice>}
        <div className="audit-bar surface">
            <span>{state.administrator ? 'Changes take effect when published.' :
                'Stronger rules take effect immediately. Other changes need a System Administrator.'}</span>
            <Btn kind="primary" type="submit">Review changes</Btn>
        </div>
        {changes && <Dialog title={'Review policy · v' + state.revision} close={() => review(undefined)} footer={<>
            <Btn onClick={() => review(undefined)}>Back</Btn>
            <Btn kind="primary" onClick={() => {
                review(undefined);
                save({action: 'policy', policy: draft, reason: reasonCode});
            }}>{state.administrator ? 'Publish policy' : 'Submit changes'}</Btn></>}>
            <Changes rows={changes}/>
            <label className="live-input">Reason<select value={reasonCode} onChange={e => reasonFor(e.target.value)}>
                <option value="data-protection">Data protection</option>
                <option value="policy-review">Policy review</option>
                <option value="retention-review">Retention review</option></select></label>
            {state.pending && <Notice danger>This replaces the pending request.</Notice>}
        </Dialog>}
    </form>;
}

function Members({state, save}: {state: AdminState; save: Save}) {
    const [member, choose] = useState<Member>({objectId: '', roles: ['read']});
    const [action, confirm] = useState<Command>();
    const requiresRead = member.roles.some(role => ['receive', 'share', 'archive', 'delete'].includes(role));
    const limited = !isGuid(member.objectId) || !!member.clientId && (!isGuid(member.clientId) || member.roles.includes('manager'))
        || !member.roles.length || requiresRead && !member.roles.includes('read');
    const describe = (m: Member) => <><strong>{m.objectId}</strong>
        <small>{m.clientId ? 'Application ' + m.clientId : 'Microsoft account'} · {m.roles.join(', ')}</small></>;
    return <div className="audit-columns">
        <section className="surface live-box">
            <h2>Assign access</h2>
            <p>Use the person’s object ID in this tenant, including for guests. Leave the application ID blank for delegated access.</p>
            <label className="live-input">Person’s object ID<input autoComplete="off" value={member.objectId}
                onChange={e => choose({...member, objectId: e.target.value.trim()})}/></label>
            <label className="live-input">Assigned application ID (optional)<input autoComplete="off" value={member.clientId ?? ''}
                onChange={e => choose({...member, clientId: e.target.value.trim() || null})}/></label>
            <div className="audit-checks">{Object.entries(roles).map(([role, title]) =>
                <label className="live-check" key={role}><input type="checkbox" checked={member.roles.includes(role)}
                    onChange={e => choose({...member, roles: e.target.checked
                        ? [...member.roles, role] : member.roles.filter(r => r !== role)})}/>{title}</label>)}</div>
            <p>Policy managers use Microsoft accounts. Case permissions require Read audit. Application access also requires a separate assignment.</p>
            <div className="audit-actions">
                <Btn kind="primary" disabled={limited} onClick={() => confirm({action: 'grant', member})}>Set access</Btn>
                <Btn disabled={limited || !member.roles.includes('read')}
                     onClick={() => confirm({action: 'invite', member})}>Create invitation</Btn>
            </div>
        </section>
        <section className="surface live-box">
            <h2>Environment access · {state.members.length}</h2>
            {!state.members.length && <p>No audit grants yet. Administration alone gives no right to investigate.</p>}
            {state.members.map(m => <div className="audit-grant" key={m.objectId + m.clientId}>
                {describe(m)}
                <div className="audit-actions"><Btn onClick={() => choose(m)}>Edit</Btn>
                    <Btn onClick={() => confirm({action: 'revoke', member: m})}>Revoke</Btn></div>
            </div>)}
            <h3>Pending invitations</h3>
            {state.invitations.filter(i => !i.accepted).map(i => <div className="audit-grant" key={i.id}>
                {describe(i.member)}
                <span><code>{i.id}</code><Copy value={i.id} label="Copy invitation ID"/></span>
                <small>Expires {date(i.expires)}</small>
                <Btn onClick={() => confirm({action: 'revoke', member: i.member})}>Cancel invitation</Btn>
            </div>)}
            <p>Send the ID privately to the intended recipient. Invitations expire in 24 hours.</p>
        </section>
        {action?.member && <Dialog title="Confirm environment access" close={() => confirm(undefined)}
            footer={<><Btn onClick={() => confirm(undefined)}>Cancel</Btn>
                <Btn kind="primary" onClick={() => {confirm(undefined); save({...action, reason: 'access-review'});}}>
                    {action.action === 'revoke' ? 'Remove access' : action.action === 'invite' ? 'Create invitation' : 'Confirm access'}
                </Btn></>}>
            <div className="audit-grant">{describe(action.member)}</div>
            <p>{action.action === 'revoke' ? 'This removes the grant and cancels any pending invitation.' :
                action.action === 'invite' ? 'Only the named individual can redeem this invitation.' :
                'This replaces existing permissions for this person and sign-in method.'}</p>
            {state.pending && <Notice danger>This invalidates the pending policy proposal.</Notice>}
        </Dialog>}
    </div>;
}

export function AuditAdministration({tab, active, csrf}: {tab: string; active: Workspace; csrf: string}) {
    const [state, load] = useState<AdminState>(), [busy, working] = useState(false), [message, inform] = useState('');
    const [error, fail] = useState(''), [section, show] = useState('Policy');
    const controller = useRef<AbortController | null>(null);
    const {tenantId, organizationId, scope} = active;
    const send = useCallback(async (command: Command, revision = 0) => {
        controller.current?.abort();
        const next = new AbortController();
        controller.current = next;
        working(true);
        fail('');
        inform('');
        try {
            const data = await request<AdminState>(tab, 'audit/admin', {tenantId, organizationId,
                command: {...command, revision, operationId: crypto.randomUUID()}}, csrf, scope, next.signal);
            if (next.signal.aborted) return;
            load(data);
            if (command.action !== 'describe') inform(data.pending ? 'Submitted for administrator approval.' :
                'Saved. Version ' + data.revision + ' is active.');
        } catch (e) {
            if (next.signal.aborted) return;
            load(undefined);
            fail(reason(e) + ' Reload to check the active version before trying again.');
        } finally {
            if (!next.signal.aborted) working(false);
        }
    }, [tab, scope, tenantId, organizationId, csrf]);
    useEffect(() => {
        void send({action: 'describe'});
        return () => controller.current?.abort();
    }, [send]);
    const save: Save = command => {if (!busy && state) void send(command, state.revision);};
    const pending = state?.pending;
    return <section className="audit-admin">
        <Heading title="Audit administration" area="Workspace"
            description={active.name + ' · ' + active.url}>
            <Btn icon="refresh" disabled={busy} onClick={() => send({action: 'describe'})}>Reload policy</Btn>
        </Heading>
        {error && <Notice danger>{error}</Notice>}
        {message && <Notice>{message}</Notice>}
        {busy && <Notice>Checking environment access and policy…</Notice>}
        {state && (state.revision === 0 ?
            <section className="surface live-box">
                <Empty title="Enrol this environment" icon="shield">
                    <p>Start with service processing, masked values, immediate pause on outage and sharing off.
                        Enrolment never uploads investigations.</p>
                    <Facts items={[[ 'Tenant', tenantId ], [ 'Organization', organizationId ], ['Account', active.account]]}/>
                    <Btn kind="primary" disabled={busy} onClick={() => save({action: 'enrol'})}>Enrol environment</Btn>
                </Empty>
            </section> :
            <fieldset disabled={busy}>
                <div className="audit-bar surface">
                    <div className="audit-actions">
                        {['Policy', ...(state.administrator ? ['Access'] : []), 'Decisions'].map(s =>
                            <Btn key={s} aria-pressed={section === s} onClick={() => show(s)}>{s}</Btn>)}
                    </div>
                    <span>{state.administrator ? 'System Administrator' : 'Policy manager'} · v{state.revision}</span>
                </div>
                {pending && <section className="surface live-box">
                    <h2>Pending approval · v{pending.revision}</h2>
                    <p>Requested by {pending.author}. Approval applies only to these changes.</p>
                    <Changes rows={policyChanges(state.policy, pending.policy)}/>
                    {state.administrator && <div className="audit-actions">
                        <Btn kind="primary" onClick={() => save({action: 'approve', proposalId: pending.id})}>Approve version</Btn>
                        <Btn onClick={() => save({action: 'reject', proposalId: pending.id})}>Reject</Btn>
                    </div>}
                </section>}
                {section === 'Policy' && <Editor key={state.revision} state={state} save={save}/>}
                {section === 'Access' && state.administrator && <Members key={state.revision} state={state} save={save}/>}
                {section === 'Decisions' && <section className="surface live-box">
                    <h2>Recent decisions</h2>
                    {state.history.map(entry => <div className="audit-grant" key={entry.revision}>
                        <strong>v{entry.revision} · {entry.action} · {date(entry.time)}</strong>
                        <small>{entry.actor} · {entry.reason}</small>
                    </div>)}
                </section>}
            </fieldset>)}
    </section>;
}
