import {useCallback, useEffect, useLayoutEffect, useRef, useState} from 'react'
import {createRoot} from 'react-dom/client'
import {Btn, Copy, Dialog, Empty, Facts, Heading, Notice, Tool} from '../../src/Studio.Client/src/Controls'
import {Icon, Logo, type SymbolName} from '../../src/Studio.Client/src/Icon'
import type {Page, TraceApi} from '../../src/Studio.Client/src/contracts'
import {Workspace} from '../../src/Studio.Client/src/Workspace'
import {AuditExplorer} from '../../src/Studio.Client/src/audit/AuditExplorer'
import {UnmaskedSession, UnmaskedWarning} from '../../src/Studio.Client/src/DiagnosticReader'
import {accessNote, AddEnvironment, ConnectionDialog, EnvironmentHint, Landing, level, RemoveEnvironment, SavedEnvironments, traceAccessAction, unmasked} from './Access'
import {LoadedRows} from './LoadedRows'
import {audit, invoke, listen, type Commit, type DesktopState, type DesktopWorkspace} from './host'
import {smoke} from './smoke'
import '../../src/Studio.Client/src/styles/base.css'
import '../../src/Studio.Client/src/styles/environments.css'
import '../../src/Studio.Client/src/styles/studio.css'
import '../../src/Studio.Client/src/styles/workspace.css'
import '../../src/Studio.Client/src/styles/live.css'
import '../../src/Studio.Client/src/styles/applications.css'
import './desktop.css'

const pages: [Page, SymbolName][] = [
    ['Overview', 'grid'], ['Trace Explorer', 'activity'], ['Analytics', 'chart'], ['Compare', 'layers'],
    ['Investigations', 'bookmark'], ['Saved views', 'folder'], ['Environments', 'database'], ['Settings', 'settings']
]
type Target = {trace: string; revision: number}
type DesktopPage = Page | 'Audit Explorer'
const traceAccess = (w: DesktopWorkspace) => w.capabilities.trace !== false
const firstPage = (w: DesktopWorkspace): DesktopPage =>
    traceAccess(w) ? 'Trace Explorer' : w.capabilities.audit ? 'Audit Explorer' : 'Environments'
function allowed(w: DesktopWorkspace, p: DesktopPage) {
    if (p === 'Audit Explorer') return w.capabilities.audit === true
    return p === 'Environments' || p === 'Settings' || traceAccess(w)
}
const workspaceLevel = (w: DesktopWorkspace) => traceAccess(w) ? level(w) :
    w.capabilities.audit ? 'Audit only' : 'No tool access'
const workspaceNote = (w: DesktopWorkspace) => traceAccess(w) ? accessNote(w) :
    w.capabilities.audit ? 'Audit history is available. Trace access is unavailable.' : 'No tools are available to this identity.'
const identity = (w: DesktopWorkspace) => w.method === 'direct' ? 'Service principal' : 'Microsoft account'

function InvestigationTab({w, target, page, go, share}: {
    w: DesktopWorkspace; target?: Target; page: Page; go: (page: Page) => void; share: (id: string) => void
}) {
    const api = useCallback<TraceApi>((action, body, signal) =>
        invoke(action, {...body, scope: w.scope}, signal), [w.scope])
    return <Workspace active={w} page={page} go={go} api={api} autoLoad initialWindow="1440"
        initialTraceId={target?.trace} share={share}
        actions={(rows, investigate) => <LoadedRows rows={rows} investigate={investigate}/>}/>
}

function validate(state: DesktopState) {
    if (state.workspaces.some(w => !w.live) ||
        (state.active == null ? state.workspaces.length : !state.workspaces.some(w => w.scope === state.active)))
        throw new Error('The desktop session changed. Restart Studio to reconnect.')
    return state
}

function Studio({initial}: {initial: DesktopState}) {
    const [state, update] = useState(initial)
    const [visited, visit] = useState(new Set(initial.active ? [initial.active] : []))
    const [targets, setTargets] = useState<Record<string, Target>>({})
    const [pagesByTab, setPages] = useState<Record<string, DesktopPage>>({})
    const [auditScreen, setAuditScreen] = useState<{scope: string; hidden: boolean}>()
    const [mobile, menu] = useState(false)
    const [busy, wait] = useState(false)
    const [masking, setMasking] = useState(false)
    const [issue, warn] = useState(initial.sessionWarning || '')
    const [dark, setDark] = useState(() => localStorage.getItem('desktop.theme') === 'dark')
    const [zoom, resize] = useState(100)
    const [overlay, show] = useState<'connect' | 'share' | 'open' | 'switch'>()
    const [link, type] = useState('')
    const [activations, setActivations] = useState<string[]>([])
    const inFlight = useRef(false)
    const seq = useRef(0)
    const active = state.workspaces.find(w => w.scope === state.active)
    const currentPage = (w: DesktopWorkspace) => pagesByTab[w.scope] && allowed(w, pagesByTab[w.scope]) ?
        pagesByTab[w.scope] : firstPage(w)
    const page = active && currentPage(active)
    // Cover a newly opened audit workspace until the host has returned its privacy state.
    // A refresh, failure or sign-out must never expose a different connection on a shared screen.
    const shielded = auditScreen?.hidden || (page === 'Audit Explorer' && auditScreen?.scope !== state.active)
    const onPrivacy = useCallback((enabled: boolean | undefined) => {
        const scope = state.active
        if (scope) setAuditScreen(previous => ({scope, hidden: enabled ?? previous?.hidden ?? false}))
    }, [state.active])
    const go = useCallback((p: DesktopPage) => {
        menu(false)
        const scope = state.active
        if (scope) setPages(current => ({...current, [scope]: p}))
        window.scrollTo(0, 0)
    }, [state.active])
    const auditApi = useCallback<Parameters<typeof AuditExplorer>[0]['api']>((request, signal) =>
        audit(state.active!, request, signal), [state.active])
    const close = useCallback(() => {show(undefined); type('')}, [])
    const commit = useCallback<Commit>(async (action, body) => {
        // Do not let a second UI command supersede an accepted native transition.
        // A host refresh can still revoke the current workspace immediately.
        if (inFlight.current && action !== 'session') throw new Error('Wait for the current request to finish.')
        inFlight.current = true
        const request = ++seq.current
        wait(true)
        warn('')
        try {
            const next = validate(await invoke<DesktopState>(action, body))
            if (request !== seq.current) throw new Error('The active workspace changed. Try again.')
            update(next)
            if (action === 'signout') setActivations([])
            if (next.sessionWarning) warn(next.sessionWarning)
            const scopes = new Set(next.workspaces.map(w => w.scope))
            const scope = next.active
            visit(old => new Set(scope ? [...old, scope].filter(key => scopes.has(key)) : []))
            setPages(old => {
                const pages = Object.fromEntries(Object.entries(old).filter(([key]) => scopes.has(key)))
                if (scope && (action === 'confirm' || action === 'connect'))
                    pages[scope] = firstPage(next.workspaces.find(w => w.scope === scope)!)
                return pages
            })
            setTargets(old => {
                const targets = Object.fromEntries(Object.entries(old).filter(([key]) => scopes.has(key)))
                if (scope && action === 'confirm' && next.reopenTraceId)
                    targets[scope] = {trace: next.reopenTraceId, revision: request}
                return targets
            })
            if (action !== 'session') {
                close()
                menu(false)
                window.scrollTo(0, 0)
            }
            return next
        } finally {
            if (request === seq.current) {
                inFlight.current = false
                wait(false)
            }
        }
    }, [close])
    const failed = useCallback((e: Error) => warn(e.message), [])
    const openLink = useCallback((value: string) => {
        close()
        menu(false)
        void commit('resolve', {link: value.trim()}).catch(failed)
    }, [close, commit, failed])
    // Activation can arrive from another process while a native sign-in dialog
    // is open. Drain in order only after the host's latest state has rendered.
    useEffect(() => {
        if (shielded || !activations.length || busy || inFlight.current || overlay || state.pendingLink ||
            state.waitingLinkId || state.linkError) return
        setActivations(current => current.slice(1))
        openLink(activations[0])
    }, [activations, busy, overlay, state, openLink, shielded])
    const catalog = !state.automation && !state.configLocked && !!state.environments
    const selectedItem = state.environments?.find(item => item.id === state.selectedEnvironmentId)
    const changeAccess = traceAccessAction({state, active, commit, busy}, selectedItem)
    const editAccess = changeAccess && (() => void changeAccess().catch(failed))
    const sensitive = active && unmasked(active)
    const badge = 'badge ' + (sensitive ? 'status-exception' : 'status-unknown')
    function maskNow() {
        if (!active || busy || !sensitive) return
        // Unmount any original text immediately, even while the new masked scope is in flight.
        setMasking(true)
        void commit('maskDetails', {scope: active.scope}).catch(failed).finally(() => setMasking(false))
    }
    const unmaskedSession = sensitive ? {maskNow, busy} : null
    function switchEnvironment() {
        if (busy) return
        if (!catalog) return go('Environments')
        menu(false)
        show('switch')
        void commit('session', {}).catch(failed)
    }
    function select(w: DesktopWorkspace) {
        if (w.scope === state.active) go(firstPage(w))
        else void commit('select', {scope: w.scope}).catch(failed)
    }
    function share(id: string) {
        if (!active) return
        const revision = seq.current
        void invoke<string>('share', {scope: active.scope, traceId: id}).then(value => {
            if (revision !== seq.current) return
            type(value)
            show('share')
        }, failed)
    }
    useEffect(() => {
        document.documentElement.dataset.theme = dark ? 'dark' : 'light'
        localStorage.setItem('desktop.theme', dark ? 'dark' : 'light')
    }, [dark])
    useLayoutEffect(() => {
        document.body.style.zoom = String(zoom / 100)
        document.body.style.setProperty('--scale', String(zoom / 100))
    }, [zoom])
    useEffect(() => {
        document.title = 'Dataverse Studio · ' + initial.candidate
        const stop = listen(event => {
            if (event.event === 'link')
                setActivations(current => current.length < 4 ? [...current, event.link] : current)
            if (event.event === 'refresh') void commit('session', {}).then(next => {
                if (next.active) return
                if (!next.waitingLinkId) setActivations([])
                close()
                menu(false)
                window.scrollTo(0, 0)
                warn('Your session ended. Reconnect to read traces again.')
            }).catch(failed)
        })
        const frame = requestAnimationFrame(() => {
            void invoke('ready').then(() => {
                if (initial.automation) return smoke(initial)
            }).catch(failed)
        })
        return () => {stop(); cancelAnimationFrame(frame)}
    }, [initial, commit, failed, close])
    useEffect(() => {
        function keys(e: KeyboardEvent) {
            if (e.ctrlKey && ['=', '+', '-', '0'].includes(e.key)) {
                e.preventDefault()
                resize(z => e.key === '0' ? 100 : Math.min(200, Math.max(100, z + (e.key === '-' ? -25 : 25))))
                return
            }
            if (!active || document.querySelector('dialog[open]')) return
            if (e.key === 'Escape') menu(false)
            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
                e.preventDefault()
                if (shielded || busy || state.waitingLinkId || !traceAccess(active)) return
                type('')
                show('open')
            }
            if (e.key === '/' && !(e.target as HTMLElement).matches('input,select,textarea')) {
                e.preventDefault()
                document.querySelector<HTMLInputElement>('.d-active #trace-search')?.focus()
            }
        }
        window.addEventListener('keydown', keys)
        return () => window.removeEventListener('keydown', keys)
    }, [active, busy, state.waitingLinkId, shielded])
    function nav([p, icon]: [DesktopPage, SymbolName]) {
        const chosen = page === p
        return <button key={p} className={'nav-item' + (chosen ? ' active' : '')}
            title={p} aria-label={p} aria-current={chosen ? 'page' : undefined}
            disabled={shielded || !active || !allowed(active, p)}
            onClick={() => {
                go(p)
                if (p === 'Environments' && catalog && !busy) void commit('session', {}).catch(failed)
            }}><Icon name={icon} size={18}/><span>{p}</span></button>
    }
    const account = () => {menu(false); show('connect')}
    const signout = () => void commit('signout', {}).catch(failed)
    const currentLink = state.pendingLink
    const waitingId = state.waitingLinkId
    function dismissReview() {
        if (busy) return
        if (currentLink) void commit('cancel', {reviewId: currentLink.reviewId}).catch(failed)
        else update(current => ({...current, linkError: null}))
    }
    const waitingNotice = waitingId && <Notice>
        An investigation link is waiting. Connect to the matching environment to review it.
        <Btn kind="text-btn" disabled={busy} onClick={() => void commit('cancel', {reviewId: waitingId}).catch(failed)}>
            Dismiss link</Btn>
    </Notice>
    const toggle = () => setDark(!dark)
    if (auditScreen?.hidden && (auditScreen.scope !== state.active || page !== 'Audit Explorer')) {
        return <main className="live-boot"><Empty icon="shield" title="Privacy mode is on">
            <p>The audit workspace closed. Exit Privacy mode to see available connections.</p>
            <Btn onClick={() => setAuditScreen(undefined)}>Exit Privacy mode</Btn>
        </Empty></main>
    }
    return <>
        {!active ? <Landing state={state} commit={commit} busy={busy} issue={issue} failed={failed} waitingNotice={waitingNotice}
            theme={dark} toggle={toggle} account={account}/> : <>
            <aside className={'sidebar' + (mobile ? ' open' : '')} aria-label="Main navigation">
                <Logo/>
                {shielded ? <div className="workspace-switch">
                    <span className="workspace-avatar"><Icon name="lock"/></span>
                    <span>Environment hidden</span>
                </div> : <button className="workspace-switch" onClick={switchEnvironment} disabled={busy}
                    title={catalog ? 'Switch environment' : active.url} aria-haspopup={catalog ? 'dialog' : undefined}>
                    <span className="workspace-avatar">{active.name.slice(0, 1)}</span>
                    <span>{active.name}<small>{workspaceLevel(active)}</small></span><Icon name="down" size={14}/>
                </button>}
                <div className="nav-caption">OBSERVABILITY</div>
                <nav>{pages.slice(0, 2).map(nav)}
                    {active.capabilities.audit && nav(['Audit Explorer', 'clock'])}
                    {pages.slice(2, 4).map(nav)}</nav>
                <div className="nav-caption workspace-caption">WORKSPACE</div>
                <nav>{pages.slice(4, 7).map(nav)}
                    <button className="nav-item" title="Open investigation link" aria-label="Open investigation link"
                        disabled={shielded || busy || !!waitingId || !traceAccess(active)}
                        onClick={() => {menu(false); type(''); show('open')}}>
                        <Icon name="link"/><span>Open link</span>
                    </button>
                    {nav(pages[7])}
                </nav>
                <div className="sidebar-bottom">
                    {shielded ? <div className="profile">
                        <span className="avatar"><Icon name="shield"/></span><span>Account hidden</span>
                    </div> : <button className="profile" title="Connect an identity" onClick={account} disabled={busy}>
                        <span className="avatar">{(active.account || 'DS').slice(0, 2).toUpperCase()}</span>
                        <span>{active.account || 'Connect'}<small>{identity(active)}</small></span><Icon name="down" size={14}/>
                    </button>}
                </div>
            </aside>
            {mobile && <button className="side-overlay" aria-label="Close menu" onClick={() => menu(false)}/>}
            <div className="app-shell">
                <header className="topbar d-topbar">
                    <Tool icon="menu" label="Toggle navigation" onClick={() => menu(!mobile)}/>
                    <div className="d-tabs" role="group" aria-label="Open workspaces">
                        {shielded ? <span><Icon name="lock" size={15}/> Private workspace</span> :
                        state.workspaces.map(w => <button key={w.id} aria-pressed={w.scope === state.active} disabled={busy}
                            title={catalog ? 'Switch environment · ' + w.url : w.url + ' · ' + w.account}
                            aria-label={catalog ? 'Switch environment' : undefined} aria-haspopup={catalog ? 'dialog' : undefined}
                            onClick={() => catalog ? switchEnvironment() : select(w)}>
                            <Icon name="database" size={15}/>
                            <span>{w.name}<small>{w.account}</small></span>{catalog && <Icon name="down" size={14}/>}
                        </button>)}
                    </div>
                    <div className="d-tools">
                        <span className="badge status-completed"><span className="dot"/>Live · Read-only</span>
                        {page === 'Audit Explorer' || !traceAccess(active) ? null : editAccess ? <button className={badge} disabled={busy} aria-haspopup="dialog"
                            aria-label={'Change trace access · ' + level(active)} title={accessNote(active) + ' Click to change trace access.'}
                            onClick={editAccess}><Icon name="shield" size={13}/>{level(active)}<Icon name="down" size={12}/></button> :
                            <span className={badge} title={accessNote(active)}>
                                <Icon name="shield" size={13}/>{level(active)}</span>}
                        <Tool icon="link" label="Open link (Ctrl K)" disabled={shielded || busy || !!waitingId || !traceAccess(active)}
                            onClick={() => {type(''); show('open')}}/>
                        <Tool icon={dark ? 'sun' : 'moon'} label="Toggle colour theme" onClick={toggle}/>
                        <Btn icon="shield" className="d-account" aria-label="Connect an identity" onClick={account} disabled={shielded || busy}>
                            <span>Switch identity</span><Icon name="down" size={13}/>
                        </Btn>
                        <Btn className="d-signout" disabled={busy} onClick={signout}>Sign out</Btn>
                    </div>
                </header>
                <UnmaskedSession value={shielded ? null : unmaskedSession}><UnmaskedWarning/></UnmaskedSession>
                <main className="main-content">
                    {!shielded && waitingNotice}
                    {issue && <Notice danger>{shielded ? 'Studio could not complete the request.' : issue}
                        <Btn kind="text-btn" onClick={() => warn('')}>Dismiss</Btn></Notice>}
                    {state.workspaces.filter(w => shielded ? w.scope === state.active : visited.has(w.scope)).map(w => {
                        const current = w.scope === state.active
                        const tabPage = currentPage(w)
                        return <div key={w.id} className={current ? 'd-active' : 'd-background'} hidden={!current}>
                            {current && tabPage === 'Audit Explorer' && !masking &&
                                <AuditExplorer key={w.scope} api={auditApi} environment={w.name} onPrivacy={onPrivacy}
                                    openTrace={traceAccess(w) ? trace => {
                                        setTargets(old => ({...old, [w.scope]: {trace, revision: (old[w.scope]?.revision ?? 0) + 1}}))
                                        go('Trace Explorer')
                                    } : undefined}/>}
                            <UnmaskedSession value={current ? unmaskedSession : null}>
                                {!masking && traceAccess(w) && tabPage !== 'Audit Explorer' && <InvestigationTab key={w.scope + (targets[w.scope]?.revision || '')}
                                    w={w} page={tabPage} target={targets[w.scope]}
                                    share={share} go={go}/>}
                            </UnmaskedSession>
                        </div>
                    })}
                    {page === 'Environments' && <>
                        <Heading area="Workspace" title="Environments" description="Review your identity or connect to a different environment.">
                            <Btn icon="shield" onClick={account} disabled={busy}>Connect an identity</Btn>
                            <AddEnvironment state={state} active={active} commit={commit} busy={busy} primary/>
                        </Heading>
                        <div className="live-columns">{state.workspaces.map(w => <section className="surface live-box" key={w.id}>
                            <div className="eyebrow">DATAVERSE · READ-ONLY</div>
                            <h2>{w.name}</h2>
                            <Facts items={[['URL', w.url], ['Account', w.account], ['Sign-in', identity(w)],
                                ['Tenant ID', w.tenantId], ['Organization ID', w.organizationId], ['Access', workspaceLevel(w)]]}/>
                            <Notice>{workspaceNote(w)}</Notice>
                            <Btn icon="activity" disabled={busy || firstPage(w) === 'Environments'} onClick={() => select(w)}>Open workspace</Btn>
                        </section>)}
                            {catalog && <div className="surface live-box d-environment-panel">
                                <SavedEnvironments state={state} active={active} commit={commit} busy={busy}/>
                            </div>}
                        </div>
                        <div className="d-controls d-environment-storage">
                            <EnvironmentHint state={state}/>
                            <RemoveEnvironment state={state} active={active} commit={commit} busy={busy}/>
                        </div>
                    </>}
                    {page === 'Settings' && <>
                        <Heading area="Workspace" title="Settings" description={'Dataverse Studio · ' + state.candidate}/>
                        <div className="live-columns">
                            <section className="surface live-box d-form">
                                <h2>Display</h2>
                                <label className="live-check"><input type="checkbox" checked={dark}
                                    onChange={toggle}/>Dark theme</label>
                                <label className="live-input">Display zoom
                                    <select value={zoom} onChange={e => resize(Number(e.target.value))}>
                                        {[100, 125, 150, 175, 200].map(n => <option key={n} value={n}>{n}%</option>)}
                                    </select>
                                </label>
                                <p>Press Ctrl + or Ctrl − to zoom. Ctrl 0 restores 100%.</p>
                            </section>
                            <section className="surface live-box">
                                <h2>Connection</h2>
                                <Facts items={[['Environment', active.name], ['Account', active.account],
                                    ['Access', workspaceLevel(active)], ['Saved sign-in', selectedItem?.remembered || state.remembered ?
                                        'Saved on this device' : 'Not saved']]}/>
                                <Notice>{workspaceNote(active)}</Notice>
                                <div className="d-controls"><Btn icon="shield" disabled={busy} onClick={account}>Connect an identity</Btn>
                                    <Btn disabled={busy} onClick={signout}>Sign out</Btn></div>
                                <p>Signing out closes the workspace and clears its Microsoft sign-in. Saved application credentials stay on this device until you forget them.</p>
                            </section>
                        </div>
                    </>}
                </main>
                <footer className="d-status"><span>Dataverse Studio · {state.candidate}</span>
                    <span><Icon name="shield" size={13}/>{page === 'Audit Explorer' ?
                        'Audit and trace access are managed separately.' : workspaceNote(active)}
                        {page !== 'Audit Explorer' && traceAccess(active) && editAccess && !active.capabilities.detail && <Btn kind="text-btn" disabled={busy}
                            aria-haspopup="dialog" onClick={editAccess}>Change trace access</Btn>}
                    </span>
                </footer>
            </div>
        </>}
        {!shielded && overlay === 'switch' && catalog && active && <Dialog title="Switch environment" close={() => {if (!busy) close()}}>
            <p>Switching closes the current investigation after Studio verifies access to the next environment.</p>
            {issue && <Notice danger>{issue}</Notice>}
            <SavedEnvironments state={state} active={active} commit={commit} busy={busy}/>
            <AddEnvironment state={state} active={active} commit={commit} busy={busy}/>
        </Dialog>}
        {!shielded && overlay === 'connect' && <ConnectionDialog state={state} active={active} commit={commit} busy={busy} close={close}/>}
        {!shielded && (overlay === 'share' || overlay === 'open') && <Dialog title={overlay === 'share' ?
            'Share selected execution' : 'Open investigation link'} close={close}
            footer={<><Btn onClick={close}>{overlay === 'share' ? 'Done' : 'Cancel'}</Btn>
                {overlay === 'open' && <Btn kind="primary" disabled={!link.trim() || busy} onClick={() => openLink(link)}>Review link</Btn>}</>}>
            <p>{overlay === 'share' ? 'The link contains identifiers only. Share it with someone authorized to read the same environment.' :
                'Paste a Studio link. Review the environment and identity before opening the trace.'}</p>
            <div className="d-link"><input aria-label="Investigation link" readOnly={overlay === 'share'}
                spellCheck={false} autoComplete="off" value={link} maxLength={4096}
                onKeyDown={e => {if (e.key === 'Enter' && overlay === 'open' && link.trim() && !busy) openLink(link)}}
                onChange={e => type(e.target.value)} onFocus={e => e.target.select()}/>
                {overlay === 'share' && <Copy label="Copy investigation link" value={link}/>}</div>
        </Dialog>}
        {!shielded && (currentLink || state.linkError) && <Dialog title={currentLink ? 'Review investigation' : 'Link unavailable'}
            close={dismissReview}
            footer={<><Btn disabled={busy} onClick={dismissReview}>
                {currentLink ? 'Cancel' : 'Close'}</Btn>
                {currentLink && <Btn kind="primary" disabled={busy}
                    onClick={() => void commit('confirm', {reviewId: currentLink.reviewId}).catch(failed)}>
                    Open investigation</Btn>}</>}>
            {currentLink ? <><p>Check the environment and account. Studio will read the execution again using your access.</p>
                <Facts items={[['Environment', currentLink.name], ['Identity', currentLink.account],
                    ['Trace ID', currentLink.traceId]]}/></> :
                <p>{state.linkError}</p>}
            {issue && <Notice danger>{issue}</Notice>}
        </Dialog>}
    </>
}

const root = createRoot(document.getElementById('root')!)
function boot() {
    void invoke<DesktopState>('session').then(validate).then(initial => root.render(<Studio initial={initial}/>),
        (e: Error) => root.render(<main className="live-boot">
            <Empty icon="alert" title="Desktop session unavailable">
                <p>{e.message}</p><Btn onClick={boot} icon="refresh">Retry</Btn>
            </Empty>
        </main>))
}
boot()
