import {useEffect, useRef, useState} from 'react';
import type {AppOption, Card, Intent, Method, Session, Target} from './contracts';
import {Btn, Dialog, Empty, Facts, Heading, Notice, Tool} from './Controls';
import {Icon} from './Icon';
import {isGuid} from './trace';
import {access, availableOptions, connectionMethods, credentialNames, methodNames, reopenId, sameTarget} from './applications';
import {ApplicationSetup, VerifyApplication} from './ApplicationSetup';

export type Manage = (target: 'add' | Card, intent?: Intent | 'forget') => void;
export type Action = (path: string, body?: object, reopen?: string) => void;
export type ActionState = { action: Action; busy: boolean; error: string };
export type Flow = { target: 'add' | Card; intent: Intent | 'forget' };
export type AccessFlow = {intent: 'manage'; target: Target} | {intent: 'remove'; target: AppOption};
export const environmentKind = (c: Card) => c.kind === 'production' ? 'Production' : c.kind === 'sandbox' ? 'Sandbox' : 'Type unverified';
export const capture = (c: Card) => c.capture === 'all' ? 'All traces' : c.capture === 'exceptions' ? 'Exceptions only' : c.capture === 'off' ? 'Off' : 'Unknown';

export function Environments({s, busy, action, manage, explore, administer}: {
    s: Session;
    manage: Manage;
    administer: (target: Target) => void;
    explore: () => void
} & ActionState) {
    const [q, search] = useState(''), [tenant, filter] = useState('');
    const tenants = [...new Set(s.environments.map(e => e.tenantId))];
    const activeMicrosoft = s.active && (!s.active.method || s.active.method === 'microsoft') ? s.active : null;
    const enabled = s.applications?.enabled && !s.applications.unavailable;
    const managed = enabled ? s.applications!.managed.filter(t => !activeMicrosoft || !sameTarget(t, activeMicrosoft)) : [];
    const visible = s.environments.filter(c => (tenant === '' || c.tenantId === tenant) &&
        [c.name, c.tenantId, c.organizationId, c.url, c.account, c.clientId].join(' ').toLowerCase().includes(q.trim().toLowerCase()));
    return <>
        <Heading area="Workspace" title="Environments"
                 description="Choose who reads Dataverse traces. Each tab has its own identity.">
            {enabled && activeMicrosoft &&
                <Btn disabled={busy} icon="shield" onClick={() => administer(activeMicrosoft)}>Manage access</Btn>}
            {s.active &&
                <Btn kind="text-btn" disabled={busy} onClick={() => action('environments/disconnect')}>Disconnect this
                    tab</Btn>}
            <Btn kind="primary" disabled={busy} icon="plus" onClick={() => manage('add')}>Add environment</Btn>
        </Heading>
        {s.applications?.unavailable && <Notice danger>Application connections are temporarily unavailable.
            Microsoft accounts can still connect.</Notice>}
        {managed.length > 0 && <section className="surface app-managed">
            <h2>Manage assigned environments</h2>
            {managed.map(t => <Btn key={t.tenantId + t.organizationId} disabled={busy} icon="shield"
                                  onClick={() => administer(t)}>{t.name} · {t.url}</Btn>)}
        </section>}
        {s.environments.length === 0 ?
            <section className="surface"><Empty title="Add your first environment" icon="database">
                <p>{enabled ? 'Choose a sign-in method to verify access to your environment.' :
                    'Enter the customer’s tenant ID and sign in with an account that can read plug-in trace logs.'}</p>
                <Btn icon="plus" disabled={busy} onClick={() => manage('add')}>Get started</Btn></Empty>
            </section> : <>
                <div className="env-numbers">
                    <div><strong>{s.environments.length}</strong>Saved environments</div>
                    <div><strong>{tenants.length}</strong>Tenants</div>
                    <div><strong>{s.environments.filter(c => c.kind === 'production').length}</strong>Production</div>
                    <div><strong>{s.active ? 1 : 0}</strong>Open in this tab</div>
                </div>
                <div className="env-filters">
                    <div className="search-field"><Icon name="search"/><input id="env-search" type="search" value={q}
                                                                              onChange={e => search(e.target.value)}
                                                                              placeholder="Find an environment, account, tenant or URL…"
                                                                              aria-label="Search environments"/></div>
                    <select aria-label="Filter by tenant" value={tenant} onChange={e => filter(e.target.value)}>
                        <option value="">All tenants</option>
                        {tenants.map(t => <option key={t}>{t}</option>)}</select></div>
                {!visible.length && <Empty title="No matching environments"><Btn onClick={() => {
                    search('');
                    filter('')
                }}>Clear search</Btn></Empty>}
                <div className="environments-grid v4-grid">{visible.map(saved => {
                    const active = s.active?.id === saved.id, c = active ? s.active! : saved;
                    return <article key={c.id} className={'environment-card v4-card ' + (active ? 'env-on' : '')}
                                    aria-label={c.name}>
                        <div className="environment-card-top">
                            <div className="env-large-icon teal"><Icon name="database" size={21}/></div>
                            <span className={'env-kind ' + c.kind}>{environmentKind(c)}</span>
                            <div className="env-card-actions">{active &&
                                <span className="current-env"><Icon name="checkCircle" size={14}/>In this tab</span>}
                                {!active && <Tool icon="trash" label={'Forget ' + c.name} disabled={busy}
                                                  onClick={() => manage(c, 'forget')}/>}</div>
                        </div>
                        <h2>{c.name}</h2><code>{c.url}</code>
                        <div className="env-place"><Icon name="globe" size={14}/>{c.tenantId}</div>
                        <button className="env-person" disabled={busy} onClick={() => manage(c, 'switch')}>
                            <span
                                className="env-person-heading"><span>{methodNames[c.method ?? 'microsoft']}</span><span>Switch account <Icon
                                name="chevron" size={12}/></span></span>
                            <strong>{c.account || 'Select an account'}</strong>
                            <span
                                className="env-person-details"><span>{active ? access(c) + ' · ' + capture(c) :
                                    c.clientId ? 'Client ' + c.clientId : 'Verify access before opening'}</span></span>
                        </button>
                        <div className="env-open-row"><Btn kind={active ? 'primary' : 'secondary'} icon="arrow"
                                                           disabled={busy}
                                                           onClick={active ? explore : () => manage(c)}>{active ? c.traceAccess === false ? 'Audit administration' : 'Open Trace Explorer' : 'Open environment'}</Btn>
                            <Tool icon="refresh" label={'Reconnect to ' + c.name} disabled={busy}
                                  onClick={() => manage(c, 'reconnect')}/></div>
                    </article>;
                })}</div>
            </>}
    </>;
}

type FlowProps = { s: Session; flow?: Flow; close: () => void } & ActionState;

export function EnvironmentDialog({s, flow, close, action, busy, error}: FlowProps) {
    const [tenant, setTenant] = useState(''), [choice, select] = useState('');
    const problem = useRef<HTMLDivElement>(null);
    useEffect(() => {
        if (error) problem.current?.scrollIntoView({block: 'nearest'});
    }, [error]);
    const pending = s.pending, card = pending?.verified;
    const target = flow && flow.target !== 'add' ? flow.target : null;
const forget = flow?.intent === 'forget', intent = flow?.intent && flow.intent !== 'forget' ? flow.intent : 'open';
    const methods = connectionMethods(target, intent, s.applications);
    const [selected, setMethod] = useState<Method>(target?.method ?? 'microsoft');
    const method = methods.includes(selected) ? selected : methods[0];
    const application = !pending && !forget && method !== 'microsoft';
    const requiredOption = method === 'assigned' || (target?.credentialId && intent !== 'switch');
    const switching = card && s.active && sameTarget(card, s.active) && !pending.shared;
    const correlation = card && switching ? reopenId(s.active, card) : undefined;
    const title = card ? pending.shared ? 'Review shared application' : 'Review environment' :
        pending ? 'Choose environment' : forget ? 'Forget environment?' : !target ? 'Add environment' :
        intent === 'switch' ? 'Switch account' : intent === 'reconnect' ? 'Reconnect' : 'Open environment';

    function confirm() {
        if (busy) return;
        if (card) return action(pending?.shared ? 'applications/share' : 'environments/open', {id: card.id});
        if (pending) return action('environments/verify', {id: choice});
        if (forget && target) return action('environments/forget', {id: target.id});
        if (method === 'microsoft') action('environments/begin', target ? {id: target.id, intent} : {tenantId: tenant.trim()});
    }

    return <Dialog title={title} close={close} footer={<>
        <Btn onClick={close} disabled={busy}>Cancel</Btn>
        {application && method && s.applications?.enabled && <VerifyApplication busy={busy}
            unavailable={Boolean(requiredOption && !availableOptions(s.applications, target, intent, method).length)}/>}
        {!application && <Btn kind={correlation ? 'secondary' : 'primary'}
            disabled={busy || (!pending && !target && !isGuid(tenant.trim())) || Boolean(pending && !card && !choice)}
            icon={forget ? 'trash' : card ? 'arrow' : 'shield'} onClick={confirm}>
            {busy ? 'Please wait…' : card ? pending.shared ? 'Save shared application' : switching ? 'Switch only' : 'Open now' :
                pending ? 'Verify access' : forget ? 'Forget environment' : 'Continue with Microsoft'}
        </Btn>}
        {card && correlation && <Btn kind="primary" icon="refresh" disabled={busy}
            onClick={() => action('environments/open', {id: card.id}, correlation)}>Switch and reopen</Btn>}
    </>}>
        {error && <div ref={problem}><Notice danger>{error}</Notice></div>}
        {card ? <>
            <h3>{card.name}</h3><Facts items={[
                ['Environment URL', card.url], ['Identity type', methodNames[card.method ?? 'microsoft']],
                ['Account', card.account || pending.account],
                ...(card.clientId ? [['Client ID', card.clientId]] as [string, string][] : []),
                ...(pending.credentialKind ? [
                    ['Credential', credentialNames[pending.credentialKind]],
                    ['Storage', pending.shared ? 'Shared with assigned users' : card.method === 'assigned' ?
                        'Managed by administrator' : card.credentialId ? 'Previously saved' :
                            pending.remember ? 'Remember after opening' : 'This session only']
                ] as [string, string][] : []),
                ['Tenant ID', card.tenantId], ['Organization ID', card.organizationId],
                ['Environment type', environmentKind(card)], ['Trace access', pending.shared ? 'Assigned separately' : access(card)],
                ['Trace capture', capture(card)]
            ]}/>
            {pending.replacing && <Notice danger>Confirming will replace the existing {pending.shared ? 'shared' : 'personal'} credential.
                People using the previous credential will need to reconnect.</Notice>}
            {card.kind !== 'sandbox' && <Notice danger>
                {card.kind === 'production' ? 'Production environment.' : 'Environment type unverified. Treat this as production.'}
                {' '}Check the identity and organization before continuing.</Notice>}
            {pending.shared ? <p>Save the verified credential for shared use. Your current workspace will stay open.
                Return to Manage access to review assignments.</p> :
                card.traceAccess === false ? <p>This account can manage audit policy. Trace Explorer is unavailable.</p> :
                switching ? <p>Switch only starts with an empty investigation. {correlation &&
                    <>Switch and reopen requests correlation <code>{correlation}</code> again.
                        Studio discards the previous results, filters and diagnostic text.</>}</p> :
                    <p>Open now loads trace metadata from the last 15 minutes. Trace messages and exception text can contain sensitive data.</p>}
        </> : pending ? <>
            <Facts items={[['Tenant ID', pending.tenantId], ['Account', pending.account]]}/>
            {pending.choices.length ? <div className="live-choices">{pending.choices.map(c => <label key={c.id}>
                <input type="radio" name="environment" checked={choice === c.id} onChange={() => select(c.id)}/>
                <span><strong>{c.name}</strong><small>{c.url}</small><small>{c.organizationId}</small></span></label>)}</div>
                : <Notice>No accessible Dataverse organizations were found. Cancel and try another account or ask the
                    customer administrator to check access.</Notice>}
        </> : forget && target ?
            <p>Remove <strong>{target.name}</strong> and its saved personal credentials from Studio? This does not delete anything in Dataverse.</p> :
            <>
                {target && <Facts items={[['Environment', target.name], ['URL', target.url],
                    ['Tenant ID', target.tenantId], ['Last account', target.account]]}/>}
                {methods.length > 1 && <div role="group" aria-label="Connect using" className="app-methods">
                    {methods.map(m => <button key={m} type="button" aria-pressed={method === m} disabled={busy}
                        onClick={() => setMethod(m)}>{methodNames[m]}</button>)}
                </div>}
                {method === 'microsoft' ? <>
                    {!target && <>
                        <p>Enter the customer’s Microsoft Entra tenant ID. You can use a work or school account with guest access in that directory.</p>
                        <label className="live-input">Customer tenant ID<input autoComplete="off" spellCheck={false}
                            placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" value={tenant}
                            onChange={e => setTenant(e.target.value)}/></label>
                        <Btn kind="text-btn" onClick={() => setTenant(s.owner!.tenantId)}>Use my Studio tenant</Btn>
                    </>}
                    <Notice>Microsoft will ask you to select an account. Your customer may need to approve access.
                        Studio verifies trace access before you open the environment.</Notice>
                    {s.active && <p>Continuing leaves this page. Unsaved filters and views will be cleared.</p>}
                </> : method && s.applications?.enabled ?
                    <ApplicationSetup key={method} apps={s.applications} method={method} action={action}
                        target={target} intent={intent} busy={busy}/> :
                    <Notice>Application access is unavailable. Close this dialog and use Switch account to choose another identity.</Notice>}
            </>}
    </Dialog>;
}
