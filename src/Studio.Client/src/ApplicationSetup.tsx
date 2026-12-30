import {useRef, useState, type FormEvent} from 'react';
import type {Applications, AppOption, Card, CredentialKind, Intent, Method} from './contracts';
import {appOrigin, availableOptions, credential, credentialKinds, credentialNames} from './applications';
import {Btn, Facts, Notice} from './Controls';
import {isGuid} from './trace';
import type {Action} from './Environments';

type Props = {
    apps: Applications; target: Card | null; intent: Intent; action: Action; busy: boolean;
    method: Exclude<Method, 'microsoft'>; share?: {revision: number; replace?: AppOption}
};

export function VerifyApplication({busy, unavailable}: {busy: boolean; unavailable?: boolean}) {
    return <Btn form="application-verify" kind="primary" icon="shield" disabled={busy || unavailable} type="submit">
        {busy ? 'Verifying…' : 'Verify application'}
    </Btn>;
}

// Secrets are read once on submit. Never put them in React state, URLs or browser storage.
export function ApplicationSetup({apps, target, intent, action, busy, method, share}: Props) {
    const options = share ? [] : availableOptions(apps, target, intent, method);
    const locked = Boolean(target && intent !== 'switch' && !share);
    const allowNew = method === 'direct' && (!locked || !target?.credentialId);
    const [optionId, choose] = useState(allowNew ? '' : options[0]?.id);
    const option = options.find(o => o.id === optionId);
    const [kind, pick] = useState<CredentialKind>(() => credentialKinds(apps)[0]);
    const [remember, save] = useState(false), [reading, read] = useState(false), [error, fail] = useState('');
    const secret = useRef<HTMLInputElement>(null), password = useRef<HTMLInputElement>(null);
    const file = useRef<HTMLInputElement>(null), reference = useRef<HTMLInputElement>(null);
    const [client, setClient] = useState((locked ? target?.clientId : share?.replace?.clientId) || '');
    const [label, rename] = useState(share?.replace?.label || (locked ? target?.account : '') || '');
    const [url, setUrl] = useState(target?.url || ''), [tenant, setTenant] = useState(target?.tenantId || '');
    const disabled = busy || reading;

    async function verify(e: FormEvent<HTMLFormElement>) {
        e.preventDefault();
        if (disabled) return;
        const form = e.currentTarget;
        fail('');
        const identity = target ? {id: target.id, intent} : {};
        if (option) return action('applications/verify', {...identity, optionId: option.id});
        if (!allowNew || optionId || !credentialKinds(apps).includes(kind)) return;
        if (!isGuid(tenant.trim()) || !isGuid(client.trim())) return fail('Enter nonzero GUIDs for the tenant and application IDs.');
        if (!appOrigin(url.trim())) return fail('Enter a Dataverse HTTPS origin without a path, port or query.');
        if (!label.trim()) return fail('Enter an application label.');
        read(true);
        try {
            const result = credential(kind, {
                secret: secret.current?.value || '', password: password.current?.value || '',
                file: file.current?.files?.[0], reference: reference.current?.value || ''
            });
            for (const field of [secret, password, file, reference]) if (field.current) field.current.value = '';
            const value = await result;
            // A file read can finish after Cancel, a method change, notification or logout.
            if (!form.isConnected) return;
            action('applications/verify', {
                ...identity, tenantId: tenant.trim(), url: url.trim(), clientId: client.trim(), label: label.trim(),
                credential: value, ...(share ? {shared: true, revision: share.revision} : {remember: apps.remember && remember})
            });
        } catch (error) {
            fail(error instanceof Error && !(error instanceof DOMException) ? error.message : 'Could not read the certificate.');
        } finally {
            read(false);
        }
    }

    if (!credentialKinds(apps).includes(kind)) return <Notice danger>Credential options changed. Close and try again.</Notice>;
    return <form id="application-verify" onSubmit={verify} autoComplete="off">
        <fieldset className="app-fields" disabled={disabled}>
            {options.length > 0 && <label className="live-input">{method === 'assigned' ? 'Assigned application' : 'Personal credential'}
                <select value={optionId} onChange={e => {
                    choose(e.target.value);
                    save(false);
                    fail('');
                }}>
                    {allowNew && <option value="">Enter a new credential</option>}
                    {options.map(o => <option key={o.id} value={o.id}>{o.label} · {o.name} · {credentialNames[o.kind]}</option>)}
                </select></label>}
            {option ? <>
                <Facts items={[
                    ['Application', option.label], ['Client ID', option.clientId], ['Credential', credentialNames[option.kind]],
                    ...(!target ? [['Environment URL', option.url], ['Tenant ID', option.tenantId]] as [string, string][] : [])
                ]}/>
                <Notice>{option.shared ? 'Your administrator controls your access to this application.' :
                    'Studio will use your saved credential for this environment.'} Review the verified identity and access before opening.</Notice>
            </> : !allowNew || optionId ? <Notice>No matching {method === 'assigned' ? 'assignment' : 'saved credential'} is available.
                {locked ? ' Close this dialog and use Switch account to choose another identity.' :
                    ' Ask an administrator for access using your Studio tenant and object IDs from Settings.'}</Notice> : <>
                {!share && !locked && <small>Connect with a service principal, even if this environment is missing from your Microsoft account.</small>}
                {!target && <>
                    <label className="live-input">Customer tenant ID<input required value={tenant} spellCheck={false}
                        placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx" onChange={e => setTenant(e.target.value)}/></label>
                    <label className="live-input">Environment URL<input required type="url" value={url} spellCheck={false}
                        placeholder="https://contoso.crm.dynamics.com" onChange={e => setUrl(e.target.value)}/></label>
                </>}
                <label className="live-input">Application (client) ID<input required value={client} spellCheck={false}
                    readOnly={locked || Boolean(share?.replace)} onChange={e => setClient(e.target.value)}
                    placeholder="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"/></label>
                <label className="live-input">Application label<input required maxLength={100} value={label} autoComplete="off"
                    placeholder="e.g. Support diagnostics" onChange={e => rename(e.target.value)}/></label>
                <label className="live-input">Credential type<select value={kind} onChange={e => {
                    pick(e.target.value as CredentialKind);
                    save(false);
                    fail('');
                }}>
                    {credentialKinds(apps).map(k => <option key={k} value={k}>{credentialNames[k]}</option>)}
                </select></label>
                {kind === 'secret' ? <label className="live-input">Client secret
                    <input type="password" ref={secret} maxLength={4096} required autoComplete="new-password" spellCheck={false}/></label>
                    : kind === 'pfx' ? <>
                        <Notice danger>Uploading sends the certificate, private key and PFX password to this Studio server.
                            Only continue if you trust this host and have permission to use the key.</Notice>
                        <label className="live-input">PFX file (up to 256 KiB)<input type="file" ref={file}
                            required accept=".pfx,.p12,application/x-pkcs12"/></label>
                        <label className="live-input">PFX password<input type="password" ref={password}
                            maxLength={1024} autoComplete="new-password" required/></label>
                    </> : <>
                        <label key={kind} className="live-input">Approved signer alias<input ref={reference}
                            required maxLength={64} pattern="[A-Za-z0-9_\-]+" autoComplete="off" spellCheck={false}/></label>
                        <small>{kind === 'vault' ? 'Azure Key Vault signs remotely.' : 'The local Studio host uses an installed certificate.'}
                            {' '}Enter the alias configured by your administrator.</small>
                    </>}
                {share ? <Notice>After confirmation, Studio stores this credential for shared use.
                    {share.replace ? ' Current assignments may be affected by rotation.' : ' Assign access separately.'}</Notice> : <>
                    {apps.remember && <label className="live-check">
                        <input type="checkbox" checked={remember} onChange={e => save(e.target.checked)}/>
                        Remember this credential securely for my Studio account</label>}
                    <small>{remember ? 'Studio stores it on this server after confirmation. A saved credential for the same application may be replaced.' :
                        'Session only. You may need to enter the credential again when reconnecting.'}</small>
                </>}
                <details><summary>Application setup requirements</summary>
                    <p>Use an Entra application with a Dataverse application user in this environment and a security role
                        that permits reading plug-in trace logs. The tenant ID must match the environment. A Studio policy
                        can restrict direct connections to assigned applications.</p>
                </details>
            </>}
            {error && <Notice danger>{error}</Notice>}
        </fieldset>
    </form>;
}
