import {useEffect, useRef, useState} from 'react';
import type {AppOption, Change, Grant, Level, Management, Owner, Session, Target} from './contracts';
import {allowedLevels, canManageRecipient, credentialKinds, credentialNames, sameTarget} from './applications';
import type {AccessFlow, ActionState} from './Environments';
import {ApplicationSetup, VerifyApplication} from './ApplicationSetup';
import {Btn, Dialog, Facts, Notice} from './Controls';
import {reason} from './api';
import {isGuid} from './trace';

export type AdminApi = (target: Target, signal: AbortSignal, change?: Change) => Promise<Management>;
type Props = ActionState & {s: Session; flow: AccessFlow; close: () => void; admin: AdminApi};
const labels: Record<Change['action'], string> = {
    policy: 'Change environment policy', grant: 'Save assignment', revoke: 'Revoke assignment',
    manager: 'Save manager access', unmanage: 'Remove manager access', disable: 'Disable application'
};

export function AccessDialog({flow, s, close, admin, action, busy, error}: Props) {
    const [data, update] = useState<Management>(), [issue, fail] = useState(''), [status, notify] = useState('');
    const [editing, edit] = useState<{replace?: AppOption}>(), [submitting, wait] = useState(false);
    const [proposed, review] = useState<Change>(), [retry, refresh] = useState(0);
    const request = useRef<AbortController | undefined>(undefined);
    const {target} = flow, apps = s.applications;
    const active = s.active && sameTarget(s.active, target) && (s.active.method ?? 'microsoft') === 'microsoft' ? s.active : null;

    useEffect(() => {
        if (flow.intent !== 'manage') return;
        fail('');
        const req = request.current = new AbortController();
        admin(target, req.signal).then(next => {
            if (!req.signal.aborted) update(next);
        }).catch(e => {
            if (!req.signal.aborted) fail(reason(e));
        });
        return () => request.current?.abort();
    }, [flow, target, admin, retry]);

    async function apply(change: Change) {
        if (submitting || busy) return;
        const req = request.current = new AbortController();
        wait(true);
        try {
            const next = await admin(target, req.signal, change);
            if (!req.signal.aborted) {
                update(next);
                notify('Access settings updated.');
            }
        } catch (e) {
            if (!req.signal.aborted) {
                update(undefined);
                notify('');
                fail(reason(e));
            }
        } finally {
            if (!req.signal.aborted) {
                review(undefined);
                wait(false);
            }
        }
    }

    if (flow.intent === 'remove') return <Dialog title="Forget saved credential?" close={close} footer={<>
        <Btn disabled={busy} onClick={close}>Cancel</Btn>
        <Btn kind="danger" disabled={busy} onClick={() => action('applications/forget', {id: flow.target.id})}>Forget credential</Btn>
    </>}>
        {error && <Notice danger>{error}</Notice>}
        <Facts items={[['Application', flow.target.label], ['Environment', target.url], ['Client ID', flow.target.clientId]]}/>
        <p>Remove your saved credential from Studio. The environment card and other people’s assignments stay in place.
            Tabs using this credential may need to reconnect.</p>
    </Dialog>;

    const back = () => {
        if (busy || submitting) return;
        if (editing) edit(undefined);
        else if (proposed) review(undefined);
        else close();
    };
    const sharing = apps?.enabled && apps.remember && !apps.unavailable && apps.assigned !== false && credentialKinds(apps).length > 0;
    const setup = editing && data?.administrator && active && sharing;
    return <Dialog title={setup ? editing.replace ? 'Rotate credential' : 'Add shared application' :
        proposed ? labels[proposed.action] : 'Manage access'} close={back} footer={<>
        <Btn disabled={busy || submitting} onClick={back}>{setup || proposed ? 'Back' : 'Close'}</Btn>
        {setup && <VerifyApplication busy={busy}/>}
        {proposed && <Btn disabled={submitting} kind="primary" icon="shield"
            onClick={() => void apply(proposed)}>{submitting ? 'Saving…' : 'Confirm change'}</Btn>}
    </>}>
        <div className="app-fields">
            <div className="app-target"><strong>{target.name}</strong><small>{target.url}</small></div>
            {error && <Notice danger>{error}</Notice>}
            {issue ? <>
                <Notice danger>{issue}</Notice>
                <p>Open this environment with a Microsoft account that has the Dataverse System Administrator role,
                    or ask an administrator for Studio Access Manager rights.</p>
                <Btn icon="refresh" onClick={() => refresh(retry + 1)}>Check access again</Btn>
            </> : !data ? <p role="status">Checking your access…</p> :
                setup ? <ApplicationSetup apps={apps} method="direct" intent="open" target={active}
                    share={{revision: data.revision, ...editing}} action={action} busy={busy}/> :
                proposed ? <ChangeReview change={proposed}/> : <>
                    {status && <Notice>{status}</Notice>}
                    <AccessEditor key={data.revision} data={data} owner={s.owner!}
                        add={active && sharing ? edit : undefined}
                        review={change => {
                            notify('');
                            review(change);
                        }}/>
                </>}
        </div>
    </Dialog>;
}

function ChangeReview({change}: {change: Change}) {
    if (change.action === 'policy') return <Notice danger>{change.assignedOnly ?
        'Require assignments for application access here. Direct access, including saved credentials, will be blocked.' :
        'Allow direct application connections here, subject to the current access limits.'}
        {' '}Microsoft account sign-in stays available.</Notice>;
    return <>
        <Facts items={[
            ['Client ID', change.clientId],
            ...(change.objectId ? [['Studio tenant ID', change.tenantId], ['Studio object ID', change.objectId]] as [string, string][] : []),
            ...(change.level ? [['Maximum access', change.level]] as [string, string][] : [])
        ]}/>
        <Notice danger>{change.action === 'disable' ? 'Users of this shared application may lose access immediately.' :
            change.action === 'manager' ? 'The manager can assign other people up to this level. This role alone gives no trace access.' :
                'This change affects the selected person’s access to this application in Studio.'}</Notice>
    </>;
}

type Editor = {
    data: Management; owner: Owner; add?: (setup: {replace?: AppOption}) => void; review: (change: Change) => void
};

function AccessEditor({data, owner, add, review}: Editor) {
    const {revision, administrator, assignedOnly, applications} = data;
    const [selected, select] = useState(applications[0]?.clientId);
    const current = applications.find(app => app.clientId === selected);
    return <>
        <div className="app-block">
            <h3>{administrator ? 'System Administrator' : 'Studio Access Manager'}</h3>
            <p>{assignedOnly ? 'Only assigned applications are allowed.' : 'Direct application connections are allowed.'}
                {' '}Microsoft account sign-in is unaffected.</p>
            {administrator && <div className="app-actions">
                <Btn onClick={() => review({action: 'policy', assignedOnly: !assignedOnly, revision})}>
                    {assignedOnly ? 'Allow direct connections' : 'Require assignments'}</Btn>
                {add && <Btn kind="primary" icon="plus" onClick={() => add({})}>Add shared application</Btn>}
            </div>}
        </div>
        {!current ? <Notice>No shared applications are available to manage.</Notice> : <>
            <label className="live-input">Shared application<select value={selected} onChange={e => select(e.target.value)}>
                {applications.map(app => <option value={app.clientId} key={app.clientId}>{app.label} · {credentialNames[app.kind]}</option>)}
            </select></label>
            <small>Client ID · {selected}</small>
            {administrator && <div className="app-actions">
                {add && <Btn icon="refresh" onClick={() => add({replace: current})}>Rotate credential</Btn>}
                <Btn onClick={() => review({action: 'disable', revision, clientId: selected})}>Disable application</Btn>
            </div>}
            <Recipients key={selected} data={data} owner={owner} clientId={selected} review={review}/>
        </>}
    </>;
}

function Recipients({data, owner, clientId, review}: Editor & {clientId: string}) {
    const [tenant, setTenant] = useState(''), [person, setPerson] = useState('');
    const [level, limit] = useState<Level>('Metadata'), [manager, delegate] = useState(false);
    const grant: Grant = {tenantId: tenant.trim().toLowerCase(), objectId: person.trim().toLowerCase(), manager, clientId, level};
    const levels = allowedLevels(data, owner, clientId);
    const visible = data.grants.filter(g => g.clientId === clientId);
    const {revision} = data;
    const idsValid = isGuid(grant.tenantId) && isGuid(grant.objectId);
    const allowed = canManageRecipient(data, owner, grant) && !visible.some(g => g.tenantId === grant.tenantId &&
        g.objectId === grant.objectId && !canManageRecipient(data, owner, g));
    return <>
        <div className="app-block app-fields">
            <h3>People and access</h3>
            {!visible.length && <small>No assignments yet</small>}
            {visible.map(g => <div className="app-grant" key={g.tenantId + g.objectId + g.manager}>
                <strong>{g.manager ? 'Access Manager' : 'Investigator'} · {g.level}</strong>
                <small>Tenant · {g.tenantId}</small><small>Object · {g.objectId}</small>
                {canManageRecipient(data, owner, g) && <div className="app-actions">
                    <Btn onClick={() => {
                        setTenant(g.tenantId);
                        setPerson(g.objectId);
                        delegate(g.manager);
                        limit(g.level);
                        document.getElementById('recipient-level')?.focus();
                    }}>Edit</Btn>
                    <Btn onClick={() => review({action: g.manager ? 'unmanage' : 'revoke', revision,
                        tenantId: g.tenantId, objectId: g.objectId, clientId})}>Revoke</Btn>
                </div>}
            </div>)}
        </div>
        {levels.length > 0 && <>
            <h3>Assign or update access</h3>
            <small>Use the recipient’s Studio IDs from Settings. A manager role alone gives no trace access.</small>
            {data.administrator && <label className="live-input">Role<select value={manager ? 'manager' : 'investigator'}
                onChange={e => {
                    delegate(e.target.value === 'manager');
                    limit('Metadata');
                }}>
                <option value="investigator">Investigator</option><option value="manager">Studio Access Manager</option>
            </select></label>}
            <label className="live-input">Recipient Studio tenant ID<input value={tenant} spellCheck={false} autoComplete="off"
                onChange={e => setTenant(e.target.value)}/></label>
            <label className="live-input">Recipient Studio object ID<input value={person} spellCheck={false} autoComplete="off"
                onChange={e => setPerson(e.target.value)}/></label>
            <label className="live-input">Maximum access<select value={level} id="recipient-level"
                onChange={e => limit(e.target.value as Level)}>
                {levels.map(l => <option key={l}>{l}</option>)}
            </select></label>
            <small>{level === 'Metadata' ? 'Execution metadata only.' : level === 'Classify' ?
                'Metadata and exception status on request.' : 'Classification and masked diagnostic text on request.'}
                {' '}Environment restrictions still apply.</small>
            {idsValid && !allowed && <Notice danger>You cannot manage this recipient at this level.</Notice>}
            <Btn disabled={!idsValid || !allowed} kind="primary" onClick={() => review({revision, clientId,
                tenantId: grant.tenantId, objectId: grant.objectId, level, action: manager ? 'manager' : 'grant'})}>Review access</Btn>
        </>}
    </>;
}
