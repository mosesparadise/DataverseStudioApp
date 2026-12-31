import {useState} from 'react'
import {Btn, Dialog, Notice, Tool} from '../../src/Studio.Client/src/Controls'
import {Icon, Logo} from '../../src/Studio.Client/src/Icon'
import type {Commit, Connection, DesktopState, DesktopWorkspace} from './host'

type Props = {state: DesktopState; active?: DesktopWorkspace; commit: Commit; busy: boolean}
const methods: Record<Connection, [string, string]> = {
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

export function ConnectionDialog(props: Props & {close: () => void}) {
    const {state, active, commit, busy, close} = props
    const [remember, save] = useState(false)
    const [method, choose] = useState<Connection>(state.canSignIn ? 'microsoft' :
        state.remembered ? 'reconnect' : 'secret')
    const [error, warn] = useState('')
    const [confirmForget, ask] = useState(false)
    const [forgetting, setForgetting] = useState(false)
    const direct = method === 'secret' || method === 'pfx' || method === 'installed'
    const available = (m: Connection) => m === 'microsoft' || m === 'browser' ?
        state.canSignIn : state.canUseApplication && (m !== 'reconnect' || state.remembered)
    async function submit() {
        warn('')
        try {
            if (confirmForget) {
                setForgetting(true)
                await commit('forget', {live: true})
            } else await connect(props, method, direct && remember)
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
                        choose(e.target.value as Connection)
                        save(false)
                        warn('')
                    }}>
                        {(Object.keys(methods) as Connection[]).filter(available).map(key =>
                            <option key={key} value={key}>{methods[key][0]}</option>)}
                    </select>
                </label>
                <p>{methods[method][1]}</p>
                {direct && <><label className="live-check"><input type="checkbox" checked={remember} disabled={busy}
                    onChange={e => save(e.target.checked)}/>Remember credentials on this device</label>
                    {remember && <Notice>Windows protects {method === 'pfx' ? 'the PFX and private key' :
                        method === 'installed' ? 'a reference to the certificate' : 'the application secret'} for your user account.
                        {state.remembered && ' This replaces the saved credential.'} Signing out keeps it for reconnecting.</Notice>}</>}
                {state.remembered && <Btn icon="trash" disabled={busy} onClick={() => {ask(true); warn('')}}>
                    Forget remembered credential</Btn>}
            </>}
            {error && <Notice danger>{error}</Notice>}
        </div>
    </Dialog>
}

function Setup({candidate}: Pick<DesktopState, 'candidate'>) {
    return <div data-test="setup" className="d-setup">
        <p>Choose a Dataverse environment and a sign-in method for this Windows user.</p>
        <ol className="setup-guide">
            <li>Use the environment settings from your administrator.
                <span>You'll need the organization URL, tenant ID and organization ID.</span></li>
            <li>Configure {candidate} for your account.
                <span>Use an approved desktop client ID for Microsoft sign-in or an application ID for a service principal.</span>
            </li>
            <li>Restart Studio to load the settings.</li>
        </ol>
        <details>
            <summary>Show setup instructions</summary>
            <p>For Microsoft sign-in, run the setup script from the project folder in PowerShell. Replace each placeholder.</p>
            <code>./desktop/Set-WpfMicrosoft.ps1 -HostName {candidate} -Origin &lt;url&gt; -TenantId &lt;tenant-id&gt; -OrganizationId &lt;organization-id&gt; -PublicClientId &lt;desktop-client-id&gt;</code>
            <p>Alternatively, set these environment variables together before launch.</p>
            <code>STUDIO_DATAVERSE_ORIGIN<br/>STUDIO_DATAVERSE_TENANT_ID<br/>STUDIO_DATAVERSE_ORGANIZATION_ID</code>
            <p>Add <strong>STUDIO_DESKTOP_CLIENT_ID</strong> for Microsoft sign-in or <strong>STUDIO_DATAVERSE_APPLICATION_ID</strong> for an application.
                You can configure both. Keep credentials out of these settings.</p>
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
                <h1>{ready ? 'Connect to ' + environment(state) : 'Set up Dataverse Studio'}</h1>
                {ready ? <p>Verify your identity to open Trace Explorer. Studio starts with trace metadata from the last 24 hours.</p>
                    : <Setup candidate={state.candidate}/>}
                {issue && <Notice danger>{issue}</Notice>}
                <div className="d-options">
                    {(!ready || state.canSignIn) && <Btn data-test="sign-in" kind="primary" disabled={!ready || busy}
                        onClick={() => void start('microsoft')}>
                        <Icon name="shield"/>{waiting === 'microsoft' ? 'Signing in…' :
                            ready ? 'Sign in to ' + environment(state) : 'Sign in with Microsoft'}
                    </Btn>}
                    {ready && state.remembered && state.canUseApplication &&
                        <Btn disabled={busy} icon="refresh" onClick={() => void start('reconnect')}>
                            {waiting === 'reconnect' ? 'Reconnecting…' : 'Reconnect saved application'}</Btn>}
                    {ready && <Btn disabled={busy} kind={state.canSignIn ? 'secondary' : 'primary'} onClick={account}
                        icon={state.canSignIn ? 'settings' : 'lock'}>
                        {state.canSignIn ? 'Other sign-in options' : 'Connect with an application'}</Btn>}
                </div>
                {ready && <small><Icon name="lock" size={14}/> {state.remembered ?
                    'You can remove saved credentials in the connection options.' :
                    'Studio checks your environment and access before reading any traces.'}</small>}
            </div>
        </section>
    </main>
}
