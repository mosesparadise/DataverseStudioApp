import {useEffect, useState} from 'react';
import type {ReactNode} from 'react';
import type {AppOption, Page, Session} from './contracts';
import {access, credentialNames, methodNames} from './applications';
import {Btn, Dialog, Facts, Heading, Notice, Tool} from './Controls';
import {Icon, Logo, type SymbolName} from './Icon';
import {capture, environmentKind, type Manage, type ActionState} from './Environments';

type Theme = { dark: boolean; toggle: () => void };
const pages: [Page, SymbolName][] = [
    ['Overview', 'grid'], ['Trace Explorer', 'activity'], ['Analytics', 'chart'], ['Compare', 'layers'],
    ['Investigations', 'bookmark'], ['Saved views', 'folder'], ['Environments', 'database'], ['Settings', 'settings']
];

export function Welcome({configured, busy, error, action, toggle, dark}: {
    configured: boolean
} & ActionState & Theme) {
    return <main className="welcome">
        <section className="welcome-brand"><Logo/>
            <div>
                <div className="welcome-graphic" aria-hidden="true">
                    <svg viewBox="0 0 380 144" fill="none">
                        <path d="M20 18V59Q20 64 25 64H55M55 64V104Q55 109 60 109H91" stroke="#7dd7c4" strokeWidth="2"
                              strokeDasharray="3 4"/>
                        {[0, 1, 2].map(i => <g key={i} transform={`translate(${i * 36} ${i * 45})`}>
                            <rect x="8" y="7" width="24" height="24" rx="6" fill="#245750"/>
                            <path d="m14 19 6-4 6 4-6 4Z" stroke="#96efdb" strokeWidth="1.5"/>
                            <rect x="44" y="15" width={55 - i * 8} height="8" rx="4" fill="#56737b"/>
                            <rect x={122 + i * 18} y="12" width={242 - i * 89} height="14" rx="4"
                                  fill={['#4cc5ac', '#91d6d0', '#dbad61'][i]}/>
                        </g>)}</svg>
                </div>
                <h2>Follow each plug-in execution.</h2>
                <p>Trace related requests, compare execution times and inspect exception details across your Dataverse
                    environments.</p></div>
            <span className="welcome-trust"><Icon name="shield"/> Read-only Dataverse access</span></section>
        <section className="welcome-panel"><Tool icon={dark ? 'sun' : 'moon'} label="Toggle colour theme"
                                                 onClick={toggle}/>
            <div>
                <div className="eyebrow">{configured ? 'WORKSPACE' : 'SERVER SETUP'}</div>
                <h1>{configured ? 'Sign in to Studio' : 'Connect Microsoft Entra ID'}</h1>
                {error && <Notice danger>{error}</Notice>}
                {configured ? <><p>Use your work or school account. You’ll choose a customer tenant and Dataverse
                        account separately when you open an environment.</p>
                        <Btn kind="primary" disabled={busy} onClick={() => action('auth/login')}>
                            <svg width="17" height="17" viewBox="0 0 17 17" aria-hidden="true">{[0, 1, 2, 3].map(i => <rect
                                key={i} x={i % 2 * 9} y={Math.floor(i / 2) * 9} width="8" height="8"
                                fill="currentColor"/>)}</svg>
                            {busy ? 'Opening Microsoft…' : 'Sign in with Microsoft'}</Btn>
                        <small>Sign-in is handled by Microsoft. Studio never asks for your Microsoft password.</small></>
                    : <><p>Before anyone can sign in, a Studio administrator needs to configure this server.</p>
                        <ol className="setup-guide">
                            <li><strong>Register two Microsoft Entra applications</strong><span>Use one for Studio sign-in and one for delegated Dataverse access.</span>
                            </li>
                            <li><strong>Configure the server</strong><span>Follow the <a href="/docs/Live-Setup.md" target="_blank" rel="noopener noreferrer">live setup guide</a> for redirect addresses, permissions and server secrets.</span>
                            </li>
                            <li><strong>Restart
                                Studio</strong><span>The default development address is <code>https://localhost:7243</code>.</span>
                            </li>
                        </ol>
                        <Btn kind="primary" icon="refresh" onClick={() => location.reload()}>Check
                            configuration</Btn></>}
            </div>
        </section>
    </main>;
}

type ShellProps =
    { s: Session; page: Page; go: (p: Page) => void; manage: Manage; remove: (option: AppOption) => void; children: ReactNode }
    & Theme
    & ActionState;

export function Shell({s, page, go, manage, remove, children, dark, toggle, busy, error, action}: ShellProps) {
    const [mobile, menu] = useState(false), [quick, find] = useState(false), [q, filter] = useState('');
    const [compact, setCompact] = useState(() => localStorage.getItem('studio.compact') === 'true');
    const active = s.active, owner = s.owner?.name || 'Studio';
    const env = active?.name || 'Choose environment';
    const personal = (s.applications?.personal ?? s.applications?.options ?? []).filter(o => !o.shared);
    const navigation = pages.slice();
    if (s.auditEnabled && active?.method === 'microsoft') navigation.splice(7, 0, ['Audit administration', 'shield']);
    const allowed = (p: Page) => !!active && (active.traceAccess !== false || p === 'Audit administration') ||
        p === 'Settings' || p === 'Environments';

    function visit(p: Page) {
        menu(false);
        find(false);
        go(p);
        window.scrollTo(0, 0)
    }

    function commands() {
        filter('');
        find(true);
        menu(false)
    }

    useEffect(() => {
        function key(e: KeyboardEvent) {
            if (document.querySelector('dialog[open]')) return;
            if (e.key === 'Escape') menu(false);
            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
                e.preventDefault();
                commands()
            }
            if (e.key === '/' && !e.ctrlKey && !e.metaKey && !(e.target as HTMLElement).matches('input,select,textarea')) {
                const input = document.querySelector<HTMLInputElement>('#trace-search, #env-search');
                if (input) {
                    e.preventDefault();
                    input.focus()
                }
            }
        }

        document.addEventListener('keydown', key);
        return () => document.removeEventListener('keydown', key);
    }, []);

    function nav([p, icon]: [Page, SymbolName]) {
        return <button key={p} disabled={!allowed(p)} title={allowed(p) ? p : 'Open an environment first'}
                       onClick={() => visit(p)}
                       aria-current={page === p ? 'page' : undefined}
                       className={'nav-item ' + (page === p ? 'active' : '')}>
            <Icon name={icon} size={18}/><span>{p}</span>{p === 'Trace Explorer' && active &&
            <span className="nav-dot"/>}</button>;
    }

    return <div className={compact ? 'compact' : ''}>
        <aside className={'sidebar ' + (mobile ? 'open' : '')} aria-label="Main navigation"><Logo/>
            <button className="workspace-switch" onClick={() => visit('Environments')}><span
                className="workspace-avatar">{active?.name[0] || '+'}</span>
                <span>{active?.name || 'Workspace'}<small>{active ? environmentKind(active) : 'Choose environment'}</small></span><Icon
                    name="down" size={14}/></button>
            <div className="nav-caption">OBSERVABILITY</div>
            <nav>{navigation.slice(0, 4).map(nav)}</nav>
            <div className="nav-caption workspace-caption">WORKSPACE</div>
            <nav>{navigation.slice(4, -1).map(nav)}</nav>
            <div className="sidebar-bottom">
                <div className="local-notice"><span className="local-notice-icon"><Icon name="shield"/></span>
                    <strong>Read-only access</strong><p>{active ? access(active) + ' · ' + methodNames[active.method ?? 'microsoft'] :
                        'Access depends on the verified identity and environment.'}</p>
                    <button onClick={commands}>Quick find <Icon name="arrow" size={12}/></button>
                </div>
                <button className="profile" onClick={() => visit('Settings')}><span
                    className="avatar">{owner.slice(0, 2).toUpperCase()}</span><span>Settings<small>{owner}</small></span><Icon
                    name="settings" size={16}/></button>
            </div>
        </aside>
        {mobile && <button className="side-overlay" aria-label="Close menu" onClick={() => menu(false)}/>}
        <div className="app-shell">
            <header className="topbar"><Tool icon="menu" label="Toggle navigation" onClick={() => menu(!mobile)}/>
                <div className="breadcrumb"><span>Workspace</span><Icon name="chevron"
                                                                        size={13}/><strong>{page}</strong></div>
                <div className="topbar-actions">
                    <button className="command-trigger" aria-label="Open command palette" onClick={commands}><Icon
                        name="search" size={15}/><span>Quick find</span><kbd>Ctrl K</kbd></button>
                    <div className="topbar-divider"/>
                    <label className={'single-env v4-env ' + (active?.kind === 'production' ? 'tagged-prod' : '')}>
                        <span className="env-dot teal"/><span
                        className="env-id"><small>Environment {active?.kind === 'production' &&
                        <b>PROD</b>}{active?.kind === 'unknown' && <b>?</b>}</small><strong>{env}</strong></span><Icon
                        name="down" size={14}/>
                        <select id="environment-select" aria-label="Environment" disabled={busy}
                                value={active?.id || ''} onChange={e => {
                            const id = e.target.value, card = s.environments.find(x => x.id === id);
                            if (card) manage(card); else if (id === 'add') manage('add'); else visit('Environments');
                        }}>
                            {!active && <option disabled value="">Choose environment</option>}
                            {s.environments.map(c => <option value={c.id} key={c.id}>{c.name} — {c.url}</option>)}
                            <option value="add">＋ Add environment</option>
                            <option value="manage">Manage environments…</option>
                        </select></label>
                    {active && <button className="env-user-switch" title={[active.account, active.clientId, access(active)].filter(Boolean).join(' · ')}
                                       aria-label="Switch account" disabled={busy}
                                       onClick={() => manage(active, 'switch')}>
                        <span className="env-user-icon"><Icon
                            name="shield"/></span><span><small>{active.method === 'direct' ? 'Direct app' :
                                active.method === 'assigned' ? 'Assigned app' : 'Microsoft'}</small>
                        <strong>{active.account || active.clientId || 'Verified user'}</strong>
                        <span>{access(active)}</span></span><Icon name="down" size={14}/></button>}
                    <Tool icon={dark ? 'sun' : 'moon'} label="Toggle colour theme" onClick={toggle}/>
                    <Tool icon="settings" label="Studio settings" onClick={() => visit('Settings')}/></div>
            </header>
            <main id="main-content" className="main-content">
                {error && <Notice danger>{error}</Notice>}
                {page === 'Settings' && <>
                    <Heading title="Settings" area="Workspace"
                             description="Preferences apply to this browser. Dataverse access is specific to each tab.">
                        <Btn icon="lock" disabled={busy} onClick={() => action('auth/logout')}>Sign out of Studio</Btn>
                    </Heading>
                    <div className="live-columns">
                        <section className="surface live-box"><h2>Account</h2>
                            <Facts
                                items={[
                                    ['Studio user', owner], ['Studio tenant', s.owner?.tenantId],
                                    ['Studio object ID', s.owner?.objectId],
                                    ['Environment', active?.name || 'None'], ['Environment account', active?.account || 'None'],
                                    ['Identity type', active ? methodNames[active.method ?? 'microsoft'] : '—'],
                                    ['Application ID', active?.clientId || '—'],
                                    ['Environment tenant', active?.tenantId], ['Organization ID', active?.organizationId],
                                    ['Trace access', active ? access(active) : '—'],
                                    ['Trace capture', active ? capture(active) : '—']
                                ]}/>
                            <p>Signing out ends your Studio session across tabs. Your Microsoft sign-in is separate.</p>
                        </section>
                        {personal.length > 0 && <section className="surface live-box">
                            <h2>My saved credentials</h2>
                            {personal.map(o => <div className="app-grant" key={o.id}>
                                <strong>{o.label} · {credentialNames[o.kind]}</strong>
                                <small>{o.url}</small><small>Client ID · {o.clientId}</small>
                                <Btn icon="trash" disabled={busy} onClick={() => remove(o)}>Forget credential</Btn>
                            </div>)}
                            <p>To replace a credential, choose Switch account on the environment and remember a new credential for the same application.</p>
                        </section>}
                        <section className="surface live-box"><h2>Appearance</h2>
                            <label className="live-check"><input type="checkbox" checked={dark} onChange={toggle}/>Dark
                                theme</label>
                            <label className="live-check"><input type="checkbox" checked={compact} onChange={() => {
                                setCompact(!compact);
                                localStorage.setItem('studio.compact', String(!compact))
                            }}/>Compact timeline</label>
                            <h2>Shortcuts</h2><Facts
                                items={[['Quick find', 'Ctrl / ⌘ + K'], ['Focus search', '/'], ['Close dialog', 'Esc']]}/>
                        </section>
                    </div>
                </>}
                {children}
            </main>
            <footer className="app-footer"><span><span
                className="tiny-dot"/> {active ? 'Dataverse · ' + active.name : 'No active environment'}</span><span>Dataverse Studio</span>
            </footer>
        </div>
        {quick && <Dialog title="Quick find" close={() => find(false)}>
            <div className="search-field"><Icon name="search"/><input type="search" value={q}
                                                                      onChange={e => filter(e.target.value)}
                                                                      placeholder="Find a page or environment…"
                                                                      aria-label="Quick find"/></div>
            <div
                className="live-commands">{navigation.filter(([p]) => allowed(p) && p.toLowerCase().includes(q.toLowerCase())).map(nav)}
                {s.environments.filter(c => c.name.toLowerCase().includes(q.toLowerCase())).map(c => <Btn key={c.id}
                                                                                                          icon="database"
                                                                                                          kind="text-btn"
                                                                                                          onClick={() => {
                                                                                                              find(false);
                                                                                                              if (c.id === active?.id) visit('Trace Explorer'); else manage(c)
                                                                                                          }}>{c.name} · {c.url}</Btn>)}</div>
        </Dialog>}
    </div>;
}
