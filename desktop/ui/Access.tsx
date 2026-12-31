import {useState} from 'react'
import {Btn, Dialog, Notice, Tool} from '../../src/Studio.Client/src/Controls'
import {Icon, Logo} from '../../src/Studio.Client/src/Icon'
import type {Commit, Connection, DesktopState, DesktopWorkspace} from './host'

type Props = {state: DesktopState; active?: DesktopWorkspace; commit: Commit; busy: boolean}
type IdentityMethod = Exclude<Connection, 'connectionString'>
const methods: Record<IdentityMethod, [string, string]> = {
    microsoft: ['Microsoft account', 'Choose a work or school account in the Microsoft sign-in window.'],
    browser: ['Microsoft in browser', 'Finish signing in through your default browser, then return to Studio.'],
    secret: ['Client secret', 'Enter the secret for the configured application in the Windows prompt.'],
    pfx: ['PFX certificate', 'Choose a password-protected PFX file in the Windows prompt.'],
    installed: ['Installed certificate', 'Choose a signing certificate from your Windows user certificate store.'],
    reconnect: ['Remembered application', 'Confirm the saved application in Windows. Studio will verify its access again.']
}
const environment = (s: DesktopState) => s.environmentName || 'Dataverse'
export const level = (w: DesktopWorkspace) =>
    w.capabilities.detail ? 'Masked details' : w.capabilities.classify ? 'Exception status' : 'Metadata only'
export const accessNote = (w: DesktopWorkspace) =>
    w.capabilities.detail ? 'Trace messages and exceptions are masked. Review any remaining sensitive text before sharing.' :
    w.capabilities.classify ? 'You can check exception status. Message and exception text are unavailable.' :
        'This connection can read trace metadata. Message and exception text are unavailable.'

// This is the complete argument list sent to the host. It decides the target, access and credential prompt.
function connect({active, commit}: Props, method: Connection, remember = false) {
    return commit('connect', {live: true, method, remember, ...(active ? {scope: active.scope} : {})})
}

// The renderer receives no connection string. Only the native Windows dialog can enter or parse one.
export function ConnectionStringAction(props: Props & {primary?: boolean; failed: (error: Error) => void}) {
    const [opening, setOpening] = useState(false)
    if (props.state.configLocked) return null
    async function start() {
        setOpening(true)
        try {await connect(props, 'connectionString')}
        catch (e) {props.failed(e as Error)}
        finally {setOpening(false)}
    }
    return <Btn kind={props.primary ? 'primary' : 'secondary'} icon="link" className="d-connection-string"
        aria-haspopup="dialog" data-test="connection-string" disabled={props.busy || props.state.automation}
        onClick={() => void start()}>{opening ? 'Continue in the Windows dialog…' : 'Connect with a connection string'}</Btn>
}

export function RemoveEnvironment({state, active, commit, busy}: Props) {
    const [confirming, confirm] = useState(false)
    const [error, warn] = useState('')
    if (!state.savedEnvironment || state.configLocked || state.automation) return null
    const close = () => {if (!busy) {confirm(false); warn('')}}
    async function remove() {
        warn('')
        try {
            await commit('removeEnvironment', active ? {scope: active.scope} : {})
            confirm(false)
        } catch (e) {warn((e as Error).message)}
    }
    return <>
        <Btn icon="trash" kind="text-btn" disabled={busy} aria-haspopup="dialog" onClick={() => confirm(true)}>
            Remove saved environment</Btn>
        {confirming && <Dialog title="Remove saved environment?" close={close} footer={<>
            <Btn disabled={busy} onClick={close}>Cancel</Btn>
            <Btn kind="danger" disabled={busy} onClick={() => void remove()}>{busy ? 'Removing…' : 'Remove from this device'}</Btn>
        </>}>
            <div className="d-form">
                <p>Studio will remove the local settings for <strong>{state.savedEnvironmentName || 'your saved environment'}</strong> and
                    any associated saved application credential for this Windows user.</p>
                {active && <p>This also closes your current workspace in <strong>{active.name}</strong>.</p>}
                <p>Your Dataverse environment and Microsoft Entra registration stay unchanged.</p>
                {error && <Notice danger>{error}</Notice>}
            </div>
        </Dialog>}
    </>
}

export function ConnectionDialog(props: Props & {close: () => void}) {
    const {state, active, commit, busy, close} = props
    const [remember, save] = useState(false)
    const [method, choose] = useState<IdentityMethod>(state.canSignIn ? 'microsoft' :
        state.remembered ? 'reconnect' : 'secret')
    const [error, warn] = useState('')
    const [confirmForget, ask] = useState(false)
    const [forgetting, setForgetting] = useState(false)
    const direct = method === 'secret' || method === 'pfx' || method === 'installed'
    const available = (m: IdentityMethod) => m === 'microsoft' || m === 'browser' ?
        state.canSignIn : state.canUseApplication && (m !== 'reconnect' || state.remembered)
    async function submit() {
        warn('')
        try {
            if (confirmForget) {
                setForgetting(true)
                await commit('forget', {live: true})
            } else await connect(props, method, direct && !state.temporaryEnvironment && remember)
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
                !state.remembered : !state.liveConfigured || !available(method))} onClick={submit}>
                {busy ? forgetting ? 'Removing…' : 'Waiting for access…' :
                    confirmForget ? 'Forget credential' : method === 'reconnect' ? 'Reconnect' : 'Connect'}</Btn></>}>
        <div className="d-form">
            <div className="d-target"><Icon name="database" size={20}/>
                <div><strong>{active?.name || environment(state)}</strong>
                    <small>{active?.url || 'Dataverse'} · Read-only</small></div></div>
            {confirmForget ? <p>Remove the saved application credential for this Windows user and close its workspace.
                The application credential in Microsoft Entra stays valid.</p> : <>
                {active && <p>Connected as <strong>{active.account}</strong>. Connecting again closes the current investigation.</p>}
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
                {direct && state.temporaryEnvironment && <Notice>This environment is open for this session only. Save the environment first to remember application credentials.</Notice>}
                {direct && !state.temporaryEnvironment && <><label className="live-check"><input type="checkbox" checked={remember} disabled={busy}
                    onChange={e => save(e.target.checked)}/>Remember credentials on this device</label>
                    {remember && <Notice>Windows protects {method === 'pfx' ? 'the PFX and private key' :
                        method === 'installed' ? 'a reference to the certificate' : 'the application secret'} for your user account.
                        {state.remembered && ' This replaces the saved credential.'} Signing out keeps it for reconnecting.</Notice>}</>}
                {state.remembered && <Btn icon="trash" disabled={busy} onClick={() => {ask(true); warn('')}}>
                    Forget remembered credential</Btn>}
                {!state.configLocked && <div className="d-change">
                    <strong>Use another environment</strong>
                    <ConnectionStringAction {...props} failed={e => warn(e.message)}/>
                    <EnvironmentHint state={state}/>
                </div>}
            </>}
            {error && <Notice danger>{error}</Notice>}
        </div>
    </Dialog>
}

export function EnvironmentHint({state}: {state: DesktopState}) {
    if (state.configLocked) return <small>Your launch settings control the environment.</small>
    return <small className="d-environment-hint">{state.temporaryEnvironment && <strong>Session only. </strong>}{state.savedEnvironment ?
        <>After sign-out, Studio returns to <strong>{state.savedEnvironmentName || 'your saved environment'}</strong>.
            Saving another environment replaces these settings and any saved credential after verification.</> :
        <>Studio can remember one environment for this Windows user. Clear <strong>Remember this environment on this PC</strong> to connect for this session only.</>}
    </small>
}

function Examples() {
    return <div data-test="setup" className="d-setup">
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
    account: () => void; theme: boolean; toggle: () => void; issue: string; failed: (e: Error) => void
}) {
    const {state, busy, account, theme, toggle, issue, failed} = props
    const ready = state.liveConfigured && (state.canSignIn || state.canUseApplication)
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
                <h1>{ready ? 'Connect to ' + environment(state) : 'Connect to Dataverse'}</h1>
                {ready ? <p>Verify your identity to open Trace Explorer. Studio starts with trace metadata from the last 24 hours.</p>
                    : state.configLocked ? <Notice danger>Review your Dataverse launch settings. The environment configuration is incomplete or invalid.</Notice>
                    : <p>Use a connection string or enter your environment URL and client ID in the Windows dialog.
                        Sign in with Microsoft or use a service principal.</p>}
                {issue && <Notice danger>{issue}</Notice>}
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
                    <ConnectionStringAction {...props} primary={!ready}/>
                </div>
                {!state.configLocked && <Examples/>}
                <EnvironmentHint state={state}/>
                <RemoveEnvironment {...props}/>
            </div>
        </section>
    </main>
}
