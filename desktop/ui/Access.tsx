import {type ReactNode, useId, useLayoutEffect, useRef, useState} from 'react'
import {Btn, Dialog, Notice, Tool} from '../../src/Studio.Client/src/Controls'
import {Icon, Logo, type SymbolName} from '../../src/Studio.Client/src/Icon'
import {invoke, type Commit, type Connection, type DesktopState, type DesktopWorkspace, type SavedEnvironment, type SetupMethod} from './host'

type Props = {state: DesktopState; active?: DesktopWorkspace; commit: Commit; busy: boolean}
type IdentityMethod = Exclude<Connection, 'connectionString' | 'saved' | 'changeAccess'>
const methods: Record<IdentityMethod, [string, string]> = {
    microsoft: ['Microsoft account', 'Choose a work or school account in the Microsoft sign-in window.'],
    browser: ['Microsoft in browser', 'Finish signing in through your default browser, then return to Studio.'],
    secret: ['Client secret', 'Enter the secret for the configured application in the Windows prompt.'],
    pfx: ['PFX certificate', 'Choose a password-protected PFX file in the Windows prompt.'],
    installed: ['Installed certificate', 'Choose a signing certificate from your Windows user certificate store.'],
    reconnect: ['Remembered application', 'Confirm the saved application in Windows. Studio will verify its access again.']
}
const environment = (s: DesktopState) => s.environmentName || 'Dataverse'
export const unmasked = (w: DesktopWorkspace) => w.capabilities.detail === true && w.capabilities.unmasked === true
export const level = (w: DesktopWorkspace) =>
    unmasked(w) ? 'Unmasked details' :
    w.capabilities.detail ? 'Masked details' : w.capabilities.classify ? 'Exception status' : 'Metadata only'
export const accessNote = (w: DesktopWorkspace) =>
    unmasked(w) ? 'Unmasked details are enabled for this session only. Original text can contain credentials and personal data.' :
    w.capabilities.detail ? 'Trace messages and exceptions are masked. Review any remaining sensitive text before sharing.' :
    w.capabilities.classify ? 'Exception status is selected. Studio can check for exceptions without displaying message or exception text.' :
        'Metadata only is selected. Studio shows timing, depth and correlations without requesting trace messages or exception text.'

// Only an opaque saved ID crosses the bridge. The host owns the URL, access and sign-in material.
function reference(active?: DesktopWorkspace, target?: SavedEnvironment) {
    return {...(active ? {scope: active.scope} : {}), ...(target ? {environmentId: target.id} : {})}
}

function connect({active, commit}: Props, method: Connection, remember = false, target?: SavedEnvironment) {
    return commit('connect', {live: true, method, remember, ...reference(active, target)})
}

// The native picker confirms the level and reconnects with the saved entry, independent of the sign-in form.
export function traceAccessAction(props: Props, target?: SavedEnvironment) {
    if (!target || props.state.configLocked || props.state.automation || (target.application && !target.remembered))
        return undefined
    return () => connect(props, 'changeAccess', false, target)
}

const accessLabels = {Metadata: 'Metadata only', Classify: 'Exception status', Detail: 'Masked details'}
const shortClient = (item: SavedEnvironment) => '…' + item.clientId.slice(-8)
const signInLabel = (item: SavedEnvironment) =>
    item.application ? 'Service principal' : item.browser ? 'Microsoft in browser' : 'Microsoft account'

function ConnectionError({message}: {message: string}) {
    const alert = useRef<HTMLDivElement>(null)
    useLayoutEffect(() => {alert.current?.scrollIntoView({block: 'nearest'})}, [message])
    return <div ref={alert}><Notice danger>{message}</Notice></div>
}

function TargetDetails({item}: {item: SavedEnvironment}) {
    return <div className="d-target"><Icon name="database" size={20}/>
        <div><strong>{item.name}</strong>
            <small>{item.host} · Saved access · {accessLabels[item.accessLevel]}</small>
            <small>{signInLabel(item)} · Client ID {item.clientId}</small></div>
    </div>
}

type SetupChoice = SetupMethod | 'connectionString'
const setupOptions: Record<SetupChoice, [SymbolName, string, string]> = {
    discover: ['grid', 'Microsoft account', 'Sign in through Windows and choose an environment from the list.'],
    discoverBrowser: ['globe', 'Microsoft in browser', 'Sign in through your browser and choose an environment in Studio.'],
    microsoft: ['grid', 'Microsoft account with URL', 'Enter the environment URL and sign in through Windows.'],
    browser: ['globe', 'Microsoft in browser with URL', 'Enter the environment URL and sign in through your browser.'],
    secret: ['lock', 'Client secret', 'Use an application ID and a client secret.'],
    installed: ['shield', 'Installed certificate', 'Choose a certificate from your Windows Personal store.'],
    pfx: ['folder', 'PFX file', 'Choose a password-protected PFX or P12 certificate.'],
    connectionString: ['link', 'Paste a connection string', 'Use an existing Dataverse connection string.']
}

// Send just the selected method. All connection fields stay in the native Windows dialog.
export function AddEnvironment({state, active, commit, busy, primary}: Props & {primary?: boolean}) {
    const [open, show] = useState(false)
    const [pending, wait] = useState<SetupChoice>()
    const [cancelling, setCancelling] = useState(false)
    const attempt = useRef(0)
    const [error, warn] = useState('')
    const prefix = useId()
    if (state.configLocked) return null
    async function cancelConnection() {
        if (!pending || cancelling) return
        const current = attempt.current
        setCancelling(true)
        // Cancellation does not replace the workspace. The original connect reply ends the wait.
        try {await invoke('cancelConnect')}
        catch (e) {
            if (current === attempt.current) {
                warn((e as Error).message)
                setCancelling(false)
            }
        }
    }
    const close = () => {
        if (pending) void cancelConnection()
        else if (!busy) show(false)
    }
    async function start(choice: SetupChoice) {
        warn('')
        wait(choice)
        try {
            await commit('connect', {live: true, method: 'connectionString', remember: false, ...reference(active),
                ...(choice === 'connectionString' ? {} : {setupMethod: choice})})
            show(false)
        } catch (e) {warn((e as Error).message)}
        finally {attempt.current++; wait(undefined); setCancelling(false)}
    }
    function group(title: string, choices: SetupChoice[]) {
        return <section className="d-method-group">
            <h3>{title}</h3>
            <div>{choices.map(choice => {
                const [icon, name, description] = setupOptions[choice]
                const id = prefix + choice
                return <button key={choice} type="button" className="d-method" aria-label={name}
                    aria-describedby={id} aria-haspopup="dialog" disabled={busy || !!pending}
                    onClick={() => void start(choice)}>
                    <span className="d-method-icon"><Icon name={icon} size={19}/></span>
                    <span><strong>{name}</strong>
                        <span id={id}>{pending !== choice ? description :
                            choice === 'discover' || choice === 'discoverBrowser' ? 'Complete Microsoft sign-in, then choose an environment…' :
                            'Continue in the Windows dialog…'}</span></span>
                    <Icon name="chevron" size={15}/>
                </button>
            })}</div>
        </section>
    }
    return <>
        <Btn kind={primary ? 'primary' : 'secondary'} icon="plus" className="d-add-environment"
            aria-haspopup="dialog" data-test="add-environment" disabled={busy || state.automation}
            onClick={() => {warn(''); show(true)}}>Add environment</Btn>
        {open && <Dialog title="Add environment" close={close} footer={pending &&
            <Btn disabled={cancelling} onClick={close}>{cancelling ? 'Cancelling…' : 'Cancel connection'}</Btn>}>
            <div className="d-methods">
                <p>Sign in with Microsoft to find your environments without entering a URL.</p>
                {error && <ConnectionError message={error}/>}
                {group('Work or school account', ['discover', 'discoverBrowser'])}
                <div className="d-setup">
                    <details>
                        <summary>Environment missing? Enter its URL</summary>
                        {group('Connect directly', ['microsoft', 'browser'])}
                    </details>
                </div>
                {group('Service principal', ['secret', 'installed', 'pfx'])}
                {group('Existing configuration', ['connectionString'])}
                <Examples/>
            </div>
        </Dialog>}
    </>
}

export function RemoveEnvironment({state, active, commit, busy, target}: Props & {target?: SavedEnvironment}) {
    const [confirming, confirm] = useState(false)
    const [error, warn] = useState('')
    if (state.configLocked || state.automation || (!target && (!state.savedEnvironment || state.environments?.length))) return null
    const closesWorkspace = active && (!target || target.id === state.selectedEnvironmentId)
    const close = () => {if (!busy) {confirm(false); warn('')}}
    async function remove() {
        warn('')
        try {
            await commit('removeEnvironment', reference(active, target))
            confirm(false)
        } catch (e) {warn((e as Error).message)}
    }
    return <>
        {target ? <Tool icon="trash" label={'Remove ' + target.name} disabled={busy} aria-haspopup="dialog" onClick={() => confirm(true)}/> :
            <Btn icon="trash" kind="text-btn" disabled={busy} aria-haspopup="dialog" onClick={() => confirm(true)}>
                Remove saved environment</Btn>}
        {confirming && <Dialog title="Remove saved environment?" close={close} footer={<>
            <Btn disabled={busy} onClick={close}>Cancel</Btn>
            <Btn kind="danger" disabled={busy} onClick={() => void remove()}>{busy ? 'Removing…' : 'Remove from this device'}</Btn>
        </>}>
            <div className="d-form">
                {target && <TargetDetails item={target}/>}
                <p>Studio will remove {target ? 'this environment' : <strong>{state.savedEnvironmentName || 'your saved environment'}</strong>} and
                    its saved sign-in from all three desktop apps for this Windows user.</p>
                {closesWorkspace && <p>This also closes your current workspace in <strong>{active.name}</strong>.</p>}
                <p>Your Dataverse environment and Microsoft Entra registration stay unchanged.</p>
                {error && <Notice danger>{error}</Notice>}
            </div>
        </Dialog>}
    </>
}

export function ConnectionDialog(props: Props & {close: () => void; target?: SavedEnvironment}) {
    const {state, active, commit, busy, close} = props
    const target = props.target ?? state.environments?.find(item => item.id === state.selectedEnvironmentId)
    const changeAccess = traceAccessAction(props, target)
    const personal = target ? !target.application : state.canSignIn
    const application = target ? target.application : state.canUseApplication
    const remembered = target?.remembered ?? state.remembered
    const temporary = !target && state.temporaryEnvironment
    const [remember, save] = useState(false)
    const [method, choose] = useState<IdentityMethod>(personal ? target?.browser ? 'browser' : 'microsoft' :
        remembered ? 'reconnect' : 'secret')
    const [error, warn] = useState('')
    const [confirmForget, ask] = useState(false)
    const [forgetting, setForgetting] = useState(false)
    const direct = method === 'secret' || method === 'pfx' || method === 'installed'
    const available = (m: IdentityMethod) => m === 'microsoft' || m === 'browser' ?
        personal : application && (m !== 'reconnect' || remembered)
    const closesWorkspace = active && (!target || target.id === state.selectedEnvironmentId)
    const mayRemember = !temporary && (direct || (!!target && personal))
    async function submit() {
        warn('')
        try {
            if (confirmForget) {
                setForgetting(true)
                await commit('forget', {live: true, ...(target ? reference(active, target) : {})})
            } else await connect(props, target && method === 'reconnect' ? 'saved' : method, mayRemember && remember, target)
            close()
        } catch (e) {warn((e as Error).message)}
        finally {setForgetting(false)}
    }
    const cancel = () => {
        if (busy) return
        if (confirmForget) {ask(false); warn('')}
        else close()
    }
    return <Dialog title={confirmForget ? 'Forget saved credential?' : 'Connect an identity'} close={cancel}
        footer={<><Btn disabled={busy} onClick={cancel}>Cancel</Btn>
            <Btn kind={confirmForget ? 'danger' : 'primary'} disabled={busy || (confirmForget ?
                !remembered : (!target && !state.liveConfigured) || !available(method))} onClick={submit}>
                {busy ? forgetting ? 'Removing…' : 'Waiting for access…' :
                    confirmForget ? 'Forget credential' : method === 'reconnect' ? 'Reconnect' : 'Connect'}</Btn></>}>
        <div className="d-form">
            {target ? <TargetDetails item={target}/> : <div className="d-target"><Icon name="database" size={20}/>
                <div><strong>{active?.name || environment(state)}</strong>
                    <small>{active?.url || 'Dataverse'} · Read-only</small></div></div>}
            {confirmForget ? <p>Forget this sign-in {target ? 'in all three desktop apps' : 'in this desktop app'} for your Windows account.
                {closesWorkspace && ' This closes your current workspace.'} The saved environment stays available.</p> : <>
                {active && <p>Connected as <strong>{active.account}</strong>. Connecting again closes the current investigation.</p>}
                {changeAccess && <div className="d-access">
                    <Btn icon="shield" disabled={busy} aria-haspopup="dialog" onClick={() => {
                        warn('')
                        void changeAccess().then(close, (e: Error) => warn(e.message))
                    }}>Change trace access</Btn>
                    <small>View recorded messages and exceptions with masking, or confirm unmasked access for this session only.</small>
                </div>}
                <label className="live-input">Sign-in method
                    <select disabled={busy} value={method} onChange={e => {
                        choose(e.target.value as IdentityMethod)
                        save(false)
                        warn('')
                    }}>
                        {(Object.keys(methods) as IdentityMethod[]).filter(available).map(key =>
                            <option key={key} value={key}>{methods[key][0]}</option>)}
                    </select>
                </label>
                <p>{methods[method][1]}</p>
                {direct && temporary && <Notice>This environment is open for this session only. Save the environment first to remember application credentials.</Notice>}
                {mayRemember && <><label className="live-check"><input type="checkbox" checked={remember} disabled={busy}
                    onChange={e => save(e.target.checked)}/>{direct ? 'Remember credentials on this device' : 'Remember Microsoft sign-in on this device'}</label>
                    {remembered && !remember && <Notice>Studio will keep the previous sign-in for future connections. Select Remember to replace it.</Notice>}
                    {remember && (direct ? <Notice>Windows protects {method === 'pfx' ? 'the PFX and private key' :
                        method === 'installed' ? 'a reference to the certificate' : 'the application secret'} for your user account.
                        {remembered && ' This replaces the saved credential.'} Signing out keeps it for reconnecting.</Notice> :
                        <Notice>Studio can reuse this Microsoft sign-in across the desktop apps. Microsoft may still require verification.
                            Signing out clears this saved Microsoft sign-in.</Notice>)}</>}
                {remembered && <Btn icon="trash" disabled={busy} onClick={() => {ask(true); warn('')}}>
                    Forget remembered credential</Btn>}
                {!state.configLocked && !props.target && <div className="d-change">
                    <strong>Use another environment</strong>
                    <AddEnvironment {...props}/>
                    <EnvironmentHint state={state}/>
                </div>}
            </>}
            {error && <ConnectionError message={error}/>}
        </div>
    </Dialog>
}

export function EnvironmentHint({state}: {state: DesktopState}) {
    if (state.configLocked) return <small>Your launch settings control the environment.</small>
    return <small className="d-environment-hint">{state.temporaryEnvironment && <strong>Session only. </strong>}
        WPF, Avalonia and Electron share saved environments for your Windows account.
        {state.temporaryEnvironment ? ' Signing out leaves the saved list unchanged.' :
            ' Choose whether to remember your sign-in in the Windows dialog.'}
    </small>
}

export function SavedEnvironments(props: Props) {
    const {state, active, commit, busy} = props
    const [query, search] = useState('')
    const [options, configure] = useState<SavedEnvironment>()
    const [opening, mark] = useState('')
    const [error, warn] = useState('')
    if (state.configLocked || state.automation || !state.environments) return null
    const entries = state.environments
    const filter = query.toLowerCase().trim()
    const results = entries.filter(item => !filter ||
        [item.name, item.host, item.clientId, signInLabel(item)].some(value => value.toLowerCase().includes(filter)))
    async function start(item: SavedEnvironment) {
        warn('')
        if (item.application && !item.remembered) {
            configure(item)
            return
        }
        mark(item.id)
        try {await connect(props, 'saved', false, item)}
        catch (e) {warn((e as Error).message)}
        finally {mark('')}
    }
    async function refresh() {
        warn('')
        try {await commit('session', {})}
        catch (e) {warn((e as Error).message)}
    }
    if (!entries.length && !active) return <>
        <Btn kind="text-btn" icon="refresh" disabled={busy} onClick={() => void refresh()}>Refresh saved environments</Btn>
        {error && <Notice danger>{error}</Notice>}
    </>
    return <section className="d-catalog" aria-label="Saved environments">
        <div className="d-catalog-head">
            <h2>Saved environments <span aria-live="polite">{filter ? results.length + ' of ' : ''}{entries.length}</span></h2>
            <Tool icon="refresh" label="Refresh saved environments" disabled={busy} onClick={() => void refresh()}/>
        </div>
        {(entries.length > 3 || query) && <label className="d-catalog-search">
            <Icon name="search" size={16}/>
            <input type="search" aria-label="Search saved environments" autoComplete="off" spellCheck={false}
                placeholder="Search by name, host or client ID" value={query} onChange={e => search(e.target.value)}/>
        </label>}
        {error && <Notice danger>{error}</Notice>}
        {!results.length ? <p className="d-catalog-empty">{filter ? 'No saved environments match your search.' :
            'Save an environment in the connection dialog or refresh to see changes from another desktop app.'}</p> :
            <ul className="d-catalog-list">
                {results.map(item => {
                    const selected = item.id === state.selectedEnvironmentId
                    const connected = !!active && selected
                    const needsCredential = item.application && !item.remembered
                    const action = active ? 'Switch' : item.remembered ? 'Reconnect' : 'Connect'
                    const ambiguous = entries.some(other => other.id !== item.id && other.host === item.host &&
                        other.clientId !== item.clientId && shortClient(other) === shortClient(item))
                    return <li key={item.id} aria-current={connected || undefined}
                        aria-label={item.name + ' · ' + item.host + ' · ' + item.clientId}>
                        <div className="d-catalog-entry">
                            <strong>{item.name}</strong>
                            {!active && selected && <span className="d-catalog-tag">Last used</span>}
                            <span className="d-catalog-credential">{item.remembered ? 'Sign-in saved' :
                                needsCredential ? 'Credential required' : ''}</span>
                            <div>{item.host} · <span title={'Client ID ' + item.clientId}>
                                Client {ambiguous ? item.clientId : shortClient(item)}</span></div>
                            <div>{signInLabel(item)} · {connected && unmasked(active) ? 'Saved access · ' : ''}{accessLabels[item.accessLevel]}</div>
                        </div>
                        <div className="d-catalog-actions">
                            {connected ? <strong><Icon name="checkCircle" size={15}/>Active</strong> :
                                <Btn kind={!active && selected ? 'primary' : 'secondary'} disabled={busy}
                                    aria-haspopup={needsCredential ? 'dialog' : undefined}
                                    aria-label={action + (active ? ' to ' : ' ') + item.name}
                                    onClick={() => void start(item)}>{opening === item.id ? 'Connecting…' : action}</Btn>}
                            <Tool icon="settings" label={'Sign-in options for ' + item.name} disabled={busy}
                                aria-haspopup="dialog" onClick={() => {warn(''); configure(item)}}/>
                            <RemoveEnvironment {...props} target={item}/>
                        </div>
                    </li>
                })}
            </ul>}
        {options && <ConnectionDialog {...props} target={options} close={() => configure(undefined)}/>}
    </section>
}

function Examples() {
    return <div className="d-setup">
        <details>
            <summary>Connection string examples</summary>
            <p>Replace the placeholders with your organization URL and client ID. You can include <strong>TenantId</strong> and <strong>OrganizationId</strong> to verify a specific target.</p>
            <p>Microsoft account</p>
            <code>AuthType=OAuth;<wbr/>Url=https://&lt;org&gt;.crm.dynamics.com;<wbr/>ClientId=&lt;desktop-client-id&gt;</code>
            <p>Service principal with a secret</p>
            <code>AuthType=ClientSecret;<wbr/>Url=https://&lt;org&gt;.crm.dynamics.com;<wbr/>ClientId=&lt;application-id&gt;</code>
            <p>Service principal with a certificate</p>
            <code>AuthType=Certificate;<wbr/>Url=https://&lt;org&gt;.crm.dynamics.com;<wbr/>ClientId=&lt;application-id&gt;</code>
            <p>For these examples, provide the secret or choose a certificate when Windows prompts you.</p>
        </details>
    </div>
}

function TraceMark() {
    return <svg viewBox="0 0 440 150" className="d-trace-mark" aria-hidden="true" fill="none">
        <defs>
            <pattern id="dots" width="14" height="14" patternUnits="userSpaceOnUse">
                <circle cx="2" cy="2" r="1" fill="#81b8ba" opacity=".26"/>
            </pattern>
            <linearGradient id="flow">
                <stop stopColor="#51cbae"/><stop offset="1" stopColor="#a1f5d4"/>
            </linearGradient>
        </defs>
        <rect width="440" height="150" fill="url(#dots)"/>
        <g stroke="#88cfbc" strokeWidth="1.6" strokeOpacity=".55">
            <path d="M30 29v56q0 14 14 14h24M30 43q0 14 14 14h24M86 99v14q0 14 14 14h28M86 57v2q0 12 12 12h30"/>
        </g>
        <g fill="url(#flow)">
            <rect x="16" y="22" width="392" height="14" rx="7" opacity=".94"/>
            <rect x="58" y="52" width="200" height="10" rx="5" opacity=".72"/>
            <rect x="58" y="94" width="294" height="10" rx="5" opacity=".8"/>
        </g>
        <rect x="114" y="66" width="80" height="10" rx="5" fill="#9bb2ea"/>
        <rect x="114" y="122" width="143" height="10" rx="5" fill="#9bb2ea"/>
        <circle cx="30" cy="29" r="3.5" fill="#164238"/>
        <circle cx="352" cy="99" r="11" fill="#204848" stroke="#a4f6da" strokeWidth="2"/>
        <path d="m347 99 3.5 3.5 6.5-7" stroke="#a4f6da" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"/>
    </svg>
}

export function Landing(props: Props & {
    waitingNotice?: ReactNode
    account: () => void; theme: boolean; toggle: () => void; issue: string; failed: (e: Error) => void
}) {
    const {state, busy, account, theme, toggle, issue, failed} = props
    const hasSaved = !state.configLocked && !state.automation && !!state.environments?.length
    const ready = !hasSaved && state.liveConfigured && (state.canSignIn || state.canUseApplication)
    const [waiting, setWaiting] = useState<Connection>()
    async function start(method: Connection) {
        setWaiting(method)
        try {await connect(props, method)}
        catch (e) {failed(e as Error)}
        finally {setWaiting(undefined)}
    }
    return <main className="welcome d-landing" data-test="landing">
        <section className="welcome-brand">
            <Logo/>
            <div>
                <TraceMark/>
                <h2>Follow a request across plug-ins.</h2>
                <p>Explore execution order, compare durations and inspect exceptions in a single correlated trace.</p>
            </div>
            <span className="welcome-trust"><Icon name="shield" size={18}/>Read-only access to Dataverse</span>
        </section>
        <section className="welcome-panel">
            <Tool icon={theme ? 'sun' : 'moon'} label="Toggle colour theme" onClick={toggle}/>
            <div>
                <div className="eyebrow">DESKTOP · <span data-test="candidate">{state.candidate}</span></div>
                <h1>{hasSaved ? 'Choose an environment' : ready ? 'Connect to ' + environment(state) : 'Connect to Dataverse'}</h1>
                {props.waitingNotice}
                {hasSaved ? <p>Select a saved connection or add a new environment.</p> : ready ? <p>Verify your identity to open Trace Explorer. Studio starts with trace metadata from the last 24 hours.</p>
                    : state.configLocked ? <Notice danger>Review your Dataverse launch settings. The environment configuration is incomplete or invalid.</Notice>
                    : <p data-test="setup">Sign in with Microsoft to choose an environment. You can also use a service principal
                        with a client secret or certificate, or paste a connection string.</p>}
                {issue && <Notice danger>{issue}</Notice>}
                {hasSaved && <SavedEnvironments {...props}/>}
                <div className="d-options">
                    {ready && state.canSignIn && <Btn data-test="sign-in" kind="primary" disabled={busy}
                        onClick={() => void start('microsoft')}>
                        <Icon name="shield"/>{waiting === 'microsoft' ? 'Signing in…' :
                            'Sign in to ' + environment(state)}
                    </Btn>}
                    {ready && state.remembered && state.canUseApplication &&
                        <Btn disabled={busy} icon="refresh" onClick={() => void start('reconnect')}>
                            {waiting === 'reconnect' ? 'Reconnecting…' : 'Reconnect saved application'}</Btn>}
                    {ready && <Btn disabled={busy} kind={state.canSignIn ? 'secondary' : 'primary'} onClick={account}
                        icon={state.canSignIn ? 'settings' : 'lock'}>
                        {state.canSignIn ? 'Other sign-in options' : 'Connect with an application'}</Btn>}
                    <AddEnvironment {...props} primary={!ready && !hasSaved}/>
                </div>
                <EnvironmentHint state={state}/>
                <RemoveEnvironment {...props}/>
                {!hasSaved && <SavedEnvironments {...props}/>}
            </div>
        </section>
    </main>
}
