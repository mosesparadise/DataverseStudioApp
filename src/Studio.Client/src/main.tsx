import {useCallback, useEffect, useRef, useState} from 'react';
import {createRoot} from 'react-dom/client';
import type {Card, Management, Page, Session, TraceApi} from './contracts';
import {StudioError, reason, request, session, startChallenge, tabIdentity} from './api';
import {sessionClock, sessionExpiry} from './sessionExpiry';
import {Shell, Welcome} from './Shell';
import {EnvironmentDialog, Environments, type AccessFlow, type Action, type Flow, type Manage} from './Environments';
import {AccessDialog, type AdminApi} from './AccessDialog';
import {AuditAdministration} from './AuditAdministration';
import {reopenId, sameTarget} from './applications';
import {Btn, Empty} from './Controls';
import {Workspace} from './Workspace';
import './styles/base.css';
import './styles/environments.css';
import './styles/studio.css';
import './styles/workspace.css';
import './styles/live.css';
import './styles/applications.css';

const channel = typeof BroadcastChannel !== 'undefined' ? new BroadcastChannel('studio-session') : null;
window.addEventListener('pageshow', e => {
    if (e.persisted) location.reload()
});
window.addEventListener('pagehide', () => {
    document.documentElement.hidden = true
});

type Switch = {verified: Card; reopen?: string};

function App({tab}: { tab: string }) {
    const [s, update] = useState<Session>(), [page, go] = useState<Page>('Environments');
    const [error, fail] = useState(''), [busy, setBusy] = useState(false), [flow, dialog] = useState<Flow | AccessFlow>();
    const [switched, start] = useState<{reopen?: string; awaitingReview?: boolean}>();
    const [dark, theme] = useState(() => localStorage.getItem('studio.theme') === 'dark');
    const version = useRef(0), scope = useRef<string | undefined>(undefined);
    const [expired, setExpired] = useState(false);
    const [expiry] = useState(() => sessionExpiry(() => {
        ++version.current;
        scope.current = undefined;
        setExpired(true);
        update(undefined);
        dialog(undefined);
        start(undefined);
        setBusy(false);
        fail('');
    }));
    useEffect(() => {
        document.documentElement.dataset.theme = dark ? 'dark' : 'light'
    }, [dark]);
    const reload = useCallback(async (problem = '', change?: Switch, background = false) => {
        if (expiry.expired()) return;
        const key = ++version.current;
        try {
            const started = sessionClock();
            const next = await session(tab, expiry.signal);
            if (key !== version.current || !expiry.accept(started, next.expiresInMs)) return;
            if (!next.authenticated || scope.current !== next.active?.scope) {
                const active = next.active;
                const expected = change && active && sameTarget(change.verified, active) &&
                    change.verified.clientId === active.clientId && change.verified.method === active.method &&
                    change.verified.account === active.account;
                // A Microsoft redirect replaces the document. Keep its previous server-side
                // correlation untouched until review ends, so Cancel can issue a fresh read.
                if (change) start({reopen: expected ? change.reopen : undefined});
                else if (active && next.pending) start({reopen: reopenId(active, active), awaitingReview: true});
                else start(undefined);
                if (!active && scope.current && !problem) problem = 'This tab’s access ended. Reconnect or choose an account explicitly.';
                go(next.active ? next.active.traceAccess === false ? 'Audit administration' : 'Trace Explorer' : 'Environments');
                scope.current = next.active?.scope;
                dialog(undefined);
            } else if (!next.pending) start(previous => previous?.awaitingReview ? {reopen: previous.reopen} : previous);
            update(next);
            if (!background || problem || next.error) fail(problem || next.error || '');
        } catch (e) {
            if (key === version.current) {
                update(undefined);
                fail(reason(e))
            }
        }
    }, [tab, expiry]);
    useEffect(() => {
        void reload();
        window.addEventListener('focus', expiry.expired);
        return () => {
            window.removeEventListener('focus', expiry.expired);
            expiry.dispose();
        };
    }, [reload, expiry]);
    useEffect(() => {
        const application = s?.active?.method === 'assigned' || s?.active?.method === 'direct';
        function check() {
            if (expiry.expired()) return;
            if (!document.hidden && !busy && (application || (!flow && !s?.pending))) void reload('', undefined, true)
        }

        function changed(e: MessageEvent) {
            if (e.data === 'access-changed') {
                if (!busy) void reload('', undefined, true);
                return;
            }
            if (e.data !== 'signed-out') return;
            update(undefined);
            dialog(undefined);
            void reload()
        }

        const timer = application ? window.setInterval(check, 15000) : undefined;
        channel?.addEventListener('message', changed);
        document.addEventListener('visibilitychange', check);
        return () => {
            window.clearInterval(timer);
            channel?.removeEventListener('message', changed);
            document.removeEventListener('visibilitychange', check);
        };
    }, [reload, busy, flow, s?.pending, s?.active?.method, expiry]);
    const admin = useCallback<AdminApi>(async (target, signal, change) => {
        const {tenantId, organizationId} = target;
        try {
            const result = await request<Management>(tab, change ? 'applications/change' : 'applications/admin',
                {tenantId, organizationId, change}, s?.csrf, s?.active?.scope, signal);
            if (change) {
                channel?.postMessage('access-changed');
                await reload('', undefined, true);
            }
            return result;
        } catch (e) {
            if (!signal.aborted && e instanceof StudioError && [401, 403, 409].includes(e.status))
                await reload('', undefined, true);
            throw e;
        }
    }, [tab, s?.csrf, s?.active?.scope, reload]);
    const api = useCallback<TraceApi>(async (path, body, signal) => {
        try {
            return await request(tab, 'traces/' + path, body, s?.csrf, s?.active?.scope, signal);
        } catch (e) {
            if (!signal.aborted && e instanceof StudioError &&
                ([401, 403, 409].includes(e.status) || ['organization_mismatch', 'user_mismatch'].includes(e.code))) {
                update(undefined);
                void reload(e.message);
            }
            throw e;
        }
    }, [tab, s?.csrf, s?.active?.scope, reload]);
    if (expired) return <main className="live-boot"><Empty title="Session expired" icon="clock">
        <p>Reload Studio to start a new session.</p>
        <Btn icon="refresh" onClick={() => location.reload()}>Reload Studio</Btn>
    </Empty></main>;
    if (!s) return <Boot error={error}/>;
    const action: Action = async (path, body = {}, reopen) => {
        if (busy || expiry.expired()) return;
        setBusy(true);
        fail('');
        const key = ++version.current;
        try {
            const result = await request<{ redirect?: string }>(tab, path, body, s.csrf, s.active?.scope, expiry.signal);
            if (key !== version.current || expiry.expired()) return;
            if (result?.redirect) {
                startChallenge(result.redirect);
                return
            }
            if (path === 'auth/logout') channel?.postMessage('signed-out');
            if (path === 'applications/share' || path === 'applications/forget') channel?.postMessage('access-changed');
            dialog(undefined);
            const verified = path === 'environments/open' && s.pending?.verified;
            const change = verified && s.active && sameTarget(s.active, verified) ?
                {verified, reopen: reopen && reopen === reopenId(s.active, verified) ? reopen : undefined} : undefined;
            if (['auth/logout', 'environments/disconnect', 'environments/open'].includes(path)) update(undefined);
            await reload('', change);
        } catch (e) {
            if (key !== version.current) return;
            if (s.pending || path === 'applications/verify' || (e instanceof StudioError && [401, 403, 409].includes(e.status))) {
                await reload(reason(e));
            } else fail(reason(e));
        } finally {
            setBusy(false)
        }
    };
    const state = {action, busy, error};
    const appearance = {
        dark, toggle() {
            localStorage.setItem('studio.theme', dark ? 'light' : 'dark');
            theme(!dark)
        }
    };
    if (!s.configured || !s.authenticated) return <Welcome {...state} {...appearance} configured={s.configured}/>;
    const manage: Manage = (target, intent = 'open') => {
        fail('');
        dialog({target, intent})
    };

    function cancel() {
        if (!busy) {
            if (s?.pending) action('environments/cancel'); else {
                fail('');
                dialog(undefined)
            }
        }
    }

    return <Shell s={s} {...appearance} {...state} error={s.pending || flow ? '' : error} page={page} go={go}
                  manage={manage} remove={target => {fail(''); dialog({intent: 'remove', target})}}>
        {s.pending ? <EnvironmentDialog key={s.pending.verified?.id || 'choose'} {...state} s={s} close={cancel}/> :
            flow?.intent === 'manage' || flow?.intent === 'remove' ?
                <AccessDialog {...state} s={s} flow={flow} close={cancel} admin={admin}/> :
                flow && <EnvironmentDialog key="setup" {...state} s={s} flow={flow} close={cancel}/>}
        {page === 'Environments' &&
            <Environments {...state} s={s} manage={manage} explore={() => go(s.active?.traceAccess === false ? 'Audit administration' : 'Trace Explorer')}
                administer={target => {fail(''); dialog({intent: 'manage', target})}}/>}
        {page === 'Audit administration' && s.auditEnabled && s.active?.method === 'microsoft' && !s.pending && !flow &&
            <AuditAdministration key={s.active.scope} tab={tab} active={s.active} csrf={s.csrf}/>}
        {s.active && s.active.traceAccess !== false && !switched?.awaitingReview &&
            <Workspace key={[s.active.scope, s.active.capabilities.classify, s.active.capabilities.detail].join(':')}
                       active={s.active} page={page} go={go} api={api} reopen={switched?.reopen}
                       autoLoad={!s.pending && !error && (!switched || Boolean(switched.reopen))}/>}
    </Shell>;
}

function Boot({error}: { error?: string }) {
    return <main className="live-boot"><Empty title={error ? 'Studio is unavailable' : 'Opening Dataverse Studio…'}
                                              icon={error ? 'alert' : 'layers'}>
        {error && <><p role="alert">{error}</p><Btn icon="refresh" onClick={() => location.reload()}>Try again</Btn></>}
    </Empty></main>;
}

const root = createRoot(document.getElementById('root')!);
root.render(<Boot/>);
tabIdentity().then(tab => root.render(<App tab={tab}/>)).catch(e => root.render(<Boot error={reason(e)}/>));
