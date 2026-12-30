// The catalog and account choices are offline fixtures. Tenant and organization
// identity always come from the catalog, never from display names or imports.
const demoTenants = ['Contoso', 'Fabrikam', 'Northwind', 'Adventure Works'];
const customerCatalog = [
    ...DEMO_ENVIRONMENTS,
    {
        id: 'northwind-uat', name: 'Northwind', subtitle: 'Sandbox', url: 'northwind-uat.crm.dynamics.com',
        kind: 'sandbox', region: 'United States', color: 'violet'
    },
    {
        id: 'contoso-uat', name: 'Contoso', subtitle: 'UAT', url: 'contoso-uat.crm4.dynamics.com',
        kind: 'sandbox', region: 'Europe', color: 'blue'
    },
    {
        id: 'fabrikam-prod', name: 'Fabrikam', subtitle: 'Production', url: 'fabrikam.crm.dynamics.com',
        kind: 'production', region: 'United States', color: 'violet'
    },
    {
        id: 'northwind-prod', name: 'Northwind', subtitle: 'Service operations', url: 'northwind.crm11.dynamics.com',
        kind: 'production', region: 'United Kingdom', color: 'teal'
    },
    {
        id: 'adventureworks-int',
        name: 'Adventure Works',
        subtitle: 'Integration',
        url: 'adventureworks-int.crm4.dynamics.com',
        kind: 'sandbox',
        region: 'Europe',
        color: 'blue'
    }
].map((env, i) => ({
    logging: 'All', ...env,
    tenantName: ['Contoso Retail', 'Fabrikam Manufacturing', 'Northwind Services', 'Adventure Works'][demoTenants.indexOf(env.name)],
    tenantId: demoGuid(64000 + demoTenants.indexOf(env.name)),
    organizationId: demoGuid(65000 + i)
}));

function choicesFor(env) {
    const tenant = env.name.toLowerCase().replaceAll(' ', '');
    return [
        {
            name: 'Alex Morgan',
            initials: 'AM',
            email: 'alex@contoso.example',
            type: tenant === 'contoso' ? 'Member' : 'Guest'
        },
        {name: 'Riley Lee', initials: 'RL', email: 'riley@' + tenant + '.example', type: 'Member'},
        {name: 'Sam Davis', initials: 'SD', email: 'sam@' + tenant + '.example', type: 'Member', denied: true},
        {
            name: 'Support analyst',
            initials: 'SA',
            email: 'support@' + tenant + '.example',
            type: 'Member',
            metadataOnly: true
        }
    ];
}

const envSession = {
    book: null,
    expired: null,
    active: null,
    storage: true,
    selected: {},
    query: '',
    tenant: 'all',
    panel: 'cards'
};
const envKey = suffix => STORAGE_KEY + '.environments.v4.' + suffix;
const envCatalogEntry = id => customerCatalog.find(e => e.id === id);
const envSaved = id => state.environments.find(e => e.id === id);
const envCard = id => envSession.book?.cards.find(c => c.id === id);
const envBlocked = env => !!env && envSession.book?.blocked.includes(env.tenantId);
const envLabel = env => env.alias || env.name + ' · ' + env.subtitle;
const envRisk = env => env.kind === 'production' || env.kind === 'unknown';
const envStamp = () => Date.now().toString(36) + '-' + Math.random().toString(36).slice(2);
const envAlias = value => typeof value === 'string' ? value.replace(/[\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]/g, '').trim().slice(0, 80) : '';
const accountIndex = idx => [0, 1, 3].includes(idx);
const accountLinked = (card, idx) => !!card?.accounts.includes(idx) && !card.signedOut.includes(idx);

function connectedAs(env) {
    if (!env?.id || env.kind === 'local') return {name: 'Offline', initials: 'DS', email: '', type: 'Local'};
    return choicesFor(env)[env.sampleIndex] || {name: 'Choose account', initials: '—', email: '', type: 'Disconnected'};
}

function activeEnvironment(s) {
    return s.environments.find(e => e.id === s.envId) || {
        id: '', name: 'Environments', subtitle: envSession.book?.signedOut ? 'Signed out' : 'Disconnected',
        kind: 'offline', color: ''
    };
}

function accountReadOnly(s) {
    return !!connectedAs(activeEnvironment(s)).metadataOnly;
}

function canOpenEnvironment(id) {
    const env = envSaved(id);
    return !!env && !envSession.book.signedOut && (env.kind === 'local' ||
        (!envBlocked(env) && envSession.expired?.id !== id && accountLinked(envCard(id), env.sampleIndex)));
}

function newCard(id, initial = false) {
    return {
        id, alias: '', favorite: initial && id === 'contoso-prod', signedOut: [],
        accounts: initial ? (id === 'contoso-prod' ? [0, 3] : [0]) : []
    };
}

function freshEnvBook() {
    return {
        epoch: envStamp(), revision: envStamp(), signedOut: false, blocked: [], activity: [],
        cards: customerCatalog.filter(e => e.id !== 'northwind-uat').map(e => newCard(e.id, true))
    };
}

function loadEnvBook() {
    try {
        const data = JSON.parse(localStorage.getItem(envKey('saved')));
        if (!data || !Array.isArray(data.cards) || !Array.isArray(data.blocked) || !data.epoch || !data.revision) return null;
        const cards = [];
        for (const c of data.cards) {
            if (!envCatalogEntry(c?.id) || cards.some(old => old.id === c.id)) continue;
            const accounts = [...new Set(Array.isArray(c.accounts) ? c.accounts.filter(accountIndex) : [])];
            cards.push({
                id: c.id,
                accounts,
                signedOut: accounts.filter(i => Array.isArray(c.signedOut) && c.signedOut.includes(i)),
                favorite: c.favorite === true,
                alias: envAlias(c.alias)
            });
        }
        const activity = (Array.isArray(data.activity) ? data.activity : []).slice(0, 50)
            .filter(a => a && Number.isFinite(Date.parse(a.time)) && typeof a.action === 'string')
            .map(a => ({
                time: new Date(a.time).toISOString(), action: envAlias(a.action),
                envId: envCatalogEntry(a.envId)?.id || null, idx: [0, 1, 2, 3].includes(a.idx) ? a.idx : null
            }));
        return {
            cards, activity, epoch: data.epoch, revision: data.revision, signedOut: data.signedOut === true,
            blocked: data.blocked.filter(id => customerCatalog.some(e => e.tenantId === id))
        };
    } catch {
        envSession.storage = false;
        return null;
    }
}

// This activity feed is a bounded history for the demo workspace owner.
// It only holds catalog references, fixed action labels and UTC times.
function recordEnvAction(action, env = null, idx = null) {
    envSession.book.activity.unshift({time: new Date().toISOString(), action, envId: env?.id || null, idx});
    envSession.book.activity.length = Math.min(50, envSession.book.activity.length);
}

function saveEnvBook() {
    envSession.book.revision = envStamp();
    try {
        localStorage.setItem(envKey('saved'), JSON.stringify(envSession.book));
    } catch {
        envSession.storage = false;
    }
}

function saveEnvTab() {
    try {
        sessionStorage.setItem(envKey('tab'), JSON.stringify({
            epoch: envSession.book.epoch,
            active: envSession.active,
            expired: envSession.expired,
            selected: envSession.selected
        }));
    } catch {
        envSession.storage = false;
    }
}

// The shared book lists known accounts. Only this tab can select its account.
// If a binding disappears, remove the affected selection. Never choose another.
function rebuildEnvCards() {
    const local = state.environments.filter(e => e.kind === 'local');
    if (envSession.book.signedOut) {
        state.environments = [];
        return;
    }
    for (const [id, idx] of Object.entries(envSession.selected)) {
        if (!envCard(id)?.accounts.includes(idx)) delete envSession.selected[id];
    }
    state.environments = envSession.book.cards.map(({id, alias, favorite}) => ({
        ...envCatalogEntry(id), alias, favorite, sampleIndex: envSession.selected[id] ?? null
    })).sort((a, b) => Number(b.favorite) - Number(a.favorite)).concat(local);
}

function clearEnvSelection() {
    Object.assign(envSession, {expired: null, active: null, selected: {}, query: '', tenant: 'all', panel: 'cards'});
}

function initializeEnvironments() {
    envSession.book = loadEnvBook();
    const initial = !envSession.book;
    if (initial) {
        envSession.book = freshEnvBook();
        saveEnvBook();
    }
    const book = envSession.book;
    let tab = null;
    try {
        tab = JSON.parse(sessionStorage.getItem(envKey('tab')));
    } catch {
        envSession.storage = false;
    }
    const restored = tab?.epoch === book.epoch && !book.signedOut;
    for (const card of book.cards) {
        const chosen = initial ? 0 : restored ? tab.selected?.[card.id] : null;
        if (card.accounts.includes(chosen)) envSession.selected[card.id] = chosen;
    }
    const permitted = ref => ref && envSession.selected[ref.id] === ref.idx && accountLinked(envCard(ref.id), ref.idx) &&
        !book.signedOut && !envBlocked(envCatalogEntry(ref.id));
    const active = initial ? {id: 'contoso-prod', idx: 0} : restored ? tab.active : null;
    envSession.active = permitted(active) ? {id: active.id, idx: active.idx} : null;
    envSession.expired = restored && permitted(tab.expired) ? tab.expired : null;
    rebuildEnvCards();
    state.envId = envSession.active?.id || null;
    if (!state.envId) state.route = 'environments';
    saveEnvTab();
}

function resetEnvironments() {
    clearEnvSelection();
    envSession.book = freshEnvBook();
    envSession.active = {id: 'contoso-prod', idx: 0};
    for (const c of envSession.book.cards) envSession.selected[c.id] = 0;
    state.envId = 'contoso-prod';
    state.environments = [];
    rebuildEnvCards();
    saveEnvBook();
    saveEnvTab();
}

// The confirmation describes the private items removed. Signing out does not purge them.
function forgetPersonalItems(ids, accountIndex = null) {
    const owners = new Set(ids.flatMap(id => (accountIndex === null
        ? choicesFor(envCatalogEntry(id)).map((_, index) => index) : [accountIndex]).map(n => id + '-' + n)));
    const retain = x => !owners.has(x.owner);
    state.views = (state.views || []).filter(retain);
    state.saved = (state.saved || []).filter(retain);
    try {
        const raw = localStorage.getItem(STORAGE_KEY);
        if (!raw) return;
        const stored = JSON.parse(raw);
        for (const key of ['saved','views']) if (Array.isArray(stored[key])) stored[key] = stored[key].filter(retain);
        localStorage.setItem(STORAGE_KEY, JSON.stringify(stored));
    } catch {
        toast('Browser storage could not be cleared. Remove site data to erase all saved items.', 'error');
    }
}

function disconnectEnvironment(message) {
    envSession.active = null;
    state.scopeGeneration++;
    resetFilters();
    Object.assign(state, {
        envId: null, route: 'environments', modal: null, mobileNav: false, selectedGroup: null,
        selectedNode: null, current: null, currentNode: null, graph: null, filtered: [], logQuery: '', commandQuery: '',
        page: 0, zoom: 1, showFilters: false, detailTab: 'logs', view: 'waterfall'
    });
    state.collapsed.clear();
    rebuildEnvCards();
    saveEnvTab();
    render({preserve: false});
    setHash(true);
    window.scrollTo(0, 0);
    if (message) toast(message);
}

function receiveEnvChanges() {
    const previous = envSession.book, next = loadEnvBook();
    if (!previous || !next || previous.revision === next.revision) return;
    const old = envSaved(state.envId);
    envSession.book = next;
    if (previous.epoch !== next.epoch || next.signedOut) {
        clearEnvSelection();
        disconnectEnvironment(next.signedOut ? 'Studio signed out in another tab.' : 'The Studio session changed. Choose an environment.');
        return;
    }
    if (envSession.expired && !accountLinked(envCard(envSession.expired.id), envSession.expired.idx)) envSession.expired = null;
    rebuildEnvCards();
    saveEnvTab();
    if (old && old.kind !== 'local' && !canOpenEnvironment(old.id)) {
        disconnectEnvironment('Access changed in another tab. This workspace has been cleared.');
    } else if (state.route === 'environments' || state.modal?.type?.startsWith('env-')) {
        render();
    }
}

window.addEventListener('storage', event => {
    if (event.key === envKey('saved')) receiveEnvChanges();
});
window.addEventListener('pageshow', () => {
    if (envSession.book) receiveEnvChanges();
});

// The header and cards use the same explicit account choice for this tab.
function environmentSwitcher(s, env) {
    const current = env?.id, who = connectedAs(env), signedOut = envSession.book.signedOut;
    const label = current ? envLabel(env) : signedOut ? 'Sign in to Studio' : 'Choose environment';
    const hint = current ? (env.kind === 'local' ? 'Local import' : who.email + (who.type === 'Guest' ? ' · Guest' : '')) : 'No active environment';
    const separate = !!current && env.kind !== 'local';
    return `<label class="single-env v4-env ${envRisk(env) ? 'tagged-prod' : ''}">
        <span class="env-dot ${h(env.color)}"></span>
        <span class="env-id"><small>Environment ${envRisk(env) ? '<b>PROD</b>' : ''}</small><strong>${h(label)}</strong></span>${icon('down', 14)}
        <select id="environment-select" aria-label="Environment" title="${h(label + ' · ' + hint)}">
          ${current ? '' : '<option value="" disabled selected>' + h(label) + '</option>'}
          ${s.environments.map(e => `<option value="${h(e.id)}" ${e.id === current ? 'selected' : ''}>${e.favorite ? '★ ' : ''}${h(envLabel(e))}${e.alias && e.alias !== e.name + ' ' + e.subtitle ? ' (' + h(e.name + ' ' + e.subtitle) + ')' : ''}${e.kind === 'local' ? '' : ' — ' + h(connectedAs(e).name)}</option>`).join('')}
          <option value="add">${signedOut ? 'Sign in to Studio' : '＋ Add environment'}</option>
          ${signedOut ? '' : '<option value="manage">Manage environments…</option>'}
        </select>
    </label>
    ${separate ? `<button class="env-user-switch" data-action="env-account" data-env="${h(current)}" title="${h(hint)}" aria-label="Switch account">
        <span class="env-user-icon">${icon(who.metadataOnly ? 'lock' : 'shield', 17)}</span>
        <span><small>${who.metadataOnly || s.settings.access === 'metadata' ? 'Metadata only' : 'Account' + (who.type === 'Guest' ? ' · Guest' : '')}</small>
        <strong>${h(who.name)}</strong><span>${h(who.email)}</span></span>${icon('down', 14)}</button>` : ''}`;
}

function envIdentity(env, idx, caption = '') {
    if (env.kind === 'local') return `<div class="env-account"><span class="env-monogram">${icon('upload', 17)}</span><span><strong>Local import</strong><small>In memory only</small></span></div>`;
    const who = choicesFor(env)[idx];
    if (!who) return '<p class="inline-notice">Choose an account to see access details.</p>';
    return `<div class="env-account"><span class="env-monogram">${who.initials}</span><span>
        ${caption ? `<small class="env-caption">${h(caption)}</small>` : ''}
        <strong>${h(who.name)} · ${who.type}</strong><small>${h(who.email)}${who.metadataOnly ? ' · Metadata only' : ''}</small>
    </span></div>`;
}

function envStatus(e) {
    if (e.kind === 'local') return 'Local import';
    if (envBlocked(e)) return 'Approval required';
    if (envSession.expired?.id === e.id) return 'Sign-in expired';
    if (e.sampleIndex == null) return 'Choose an account';
    if (!accountLinked(envCard(e.id), e.sampleIndex)) return 'Sign in again';
    return connectedAs(e).metadataOnly ? 'Metadata only' : 'Full trace access';
}

function environmentCard(s, env) {
    const active = env.id === s.envId, local = env.kind === 'local', tag = `data-env="${h(env.id)}"`;
    const card = envCard(env.id), who = connectedAs(env), usable = canOpenEnvironment(env.id);
    const accounts = card?.accounts.length || 0;
    const label = env.alias || env.name + ' ' + env.subtitle;
    const status = active ? `<span class="current-env">${icon('checkCircle', 14)} In this tab</span>` : '';
    const action = usable ? 'Open Trace Explorer' : env.sampleIndex != null ? 'Reconnect' : 'Choose account';
    return `<article class="environment-card v4-card ${active ? 'env-on' : ''}" aria-label="${h(label)}">
        <div class="environment-card-top"><div class="env-large-icon ${h(env.color)}">${icon(local ? 'upload' : 'database', 21)}</div>
        <span class="env-kind ${h(env.kind)}">${h(env.kind === 'production' ? 'Production' : env.subtitle)}</span>
        <div class="env-card-actions">${status}${local ? '' : `<button class="icon-btn favorite-env" aria-pressed="${env.favorite}" title="${env.favorite ? 'Unpin' : 'Pin'} environment" aria-label="Favorite ${h(label)}" data-action="env-favorite" ${tag}>${icon('bookmark', 17)}</button>`}</div></div>
        <h2>${h(label)}</h2><code>${h(env.url)}</code>
        <div class="env-place">${icon('globe', 14)} ${local ? 'This browser only' : h(env.tenantName + ' · ' + env.region)}</div>
        ${local ? envIdentity(env) : `<button class="env-person" data-action="env-account" ${tag}>
            <span class="env-person-heading"><span>${active ? 'Current account' : env.sampleIndex == null ? 'Available accounts' : 'Last selected in this tab'}</span>
            <span>${accounts} account${accounts === 1 ? '' : 's'} ${icon('chevron', 12)}</span></span>
            <strong>${h(who.email || 'Select an account')}</strong>
            <span class="env-person-details"><span class="${usable ? 'current-env' : 'env-alert'}">${icon(usable ? (who.metadataOnly ? 'lock' : 'checkCircle') : 'alert', 13)} ${h(envStatus(env))}</span>${who.email ? h(who.type) : ''}</span>
        </button>`}
        <div class="env-open-row">${button(action, 'switch-env', usable ? 'arrow' : 'refresh', active ? 'primary' : 'secondary', tag)}
        ${local ? '' : button('Accounts', 'env-account', 'shield', 'secondary', tag)}</div>
        <div class="environment-card-footer">
            ${local ? 'Reload to clear this in-memory dataset.' :
        button('Edit', 'env-edit', 'settings', 'text-btn', tag) + button('Test', 'env-test', 'checkCircle', 'text-btn', tag) +
        `<div class="env-card-actions">${iconButton('info', 'env-details', 'Environment details for ' + label, tag)}
                ${iconButton('download', 'env-export', 'Export environment configuration', tag)}
                ${iconButton('trash', 'env-remove-one', 'Forget environment', tag)}</div>`}
        </div>
    </article>`;
}

function renderEnvHistory() {
    const entries = envSession.book.activity;
    return `<section class="surface env-history"><div><div><h2>Local workspace activity</h2><p>Last 50 changes and checks for this Studio owner. Only this browser stores these events.</p></div>
        ${entries.length ? button('Clear activity', 'env-clear-log', 'trash', 'secondary') : ''}</div>
        ${entries.length ? entries.map(a => {
        const env = envCatalogEntry(a.envId), who = env && choicesFor(env)[a.idx];
        return `<div><span class="env-action-name">${icon('clock', 15)} ${h(a.action)}</span><span>${env ? h(env.name + ' · ' + env.subtitle) : 'Studio'}
            ${who ? ' · ' + h(who.name) : ''}</span><time>${h(a.time.slice(0, 19).replace('T', ' '))} UTC</time></div>`;
    }).join('') : '<p>Your activity appears here when you check access, switch accounts or change an environment.</p>'}
    </section>`;
}

function renderEnvironments(s) {
    const signedOut = envSession.book.signedOut, activity = envSession.panel === 'activity';
    const targets = s.environments.filter(e => e.kind !== 'local');
    const tenants = [...new Map(targets.map(e => [e.tenantId, e.tenantName])).entries()];
    if (!tenants.some(([id]) => id === envSession.tenant)) envSession.tenant = 'all';
    const ready = targets.filter(e => canOpenEnvironment(e.id)).length;
    const actions = (s.envId ? button('Disconnect this tab', 'env-disconnect', '', 'text-btn') : '') +
        (signedOut ? '' : button('Import environment', 'env-import', 'upload', 'secondary')) +
        button(signedOut ? 'Sign in to Studio' : 'Add environment', 'env-add', signedOut ? 'arrow' : 'plus', 'primary');
    const filtered = s.environments.filter(e => {
        if (envSession.tenant !== 'all' && e.tenantId !== envSession.tenant) return false;
        const identities = (envCard(e.id)?.accounts || []).map(i => choicesFor(e)[i]).flatMap(who => [who.name, who.email]);
        const hay = [e.tenantName, e.tenantId, e.organizationId, e.name, e.subtitle, e.alias, e.url, e.region, ...identities].join(' ').toLowerCase();
        return envSession.query.trim().toLowerCase().split(/\s+/).every(term => hay.includes(term));
    });
    const cards = filtered.length ? `<div class="environments-grid v4-grid">${filtered.map(e => environmentCard(s, e)).join('')}</div>` :
        s.environments.length ? emptyState('No matching environments', 'Try a different account, environment or directory.', 'env-clear-search', 'Clear search') :
            emptyState('Add your first environment', 'Choose a customer and a sample account. Studio checks trace access before opening.', 'env-add', 'Add environment', 'database');
    return pageHeading('WORKSPACE', 'Environments', 'Open a customer workspace. Account selection is independent in each tab.', actions) +
        (signedOut ? '<div class="env-empty surface"><h2>You’re signed out</h2><p>Sign in to restore your saved environments.</p></div>' :
            `<div class="env-numbers">${[[targets.length, 'Saved environments'], [tenants.length, 'Tenants'], [ready, 'Ready to explore'], [targets.length - ready, 'Need account or sign-in']].map(([n, label]) => `<div><strong>${n}</strong>${label}</div>`).join('')}</div>
        <div class="segmented env-panel-select">${[['cards', 'database', 'Environments'], ['activity', 'list', 'Activity log']].map(([key, i, text]) => `<button class="${envSession.panel === key ? 'active' : ''}" aria-pressed="${envSession.panel === key}" data-action="env-panel" data-tab="${key}">${icon(i, 15)} ${text}</button>`).join('')}</div>
        ${activity ? renderEnvHistory() : `<div class="env-filters"><div class="search-field">${icon('search', 16)}<input id="env-search" type="search" aria-label="Search environments" placeholder="Find an environment, account, tenant or URL…" value="${h(envSession.query)}"></div>
        ${selectControl('env-tenant', envSession.tenant, [['all', 'All tenants'], ...tenants], 'Filter by tenant')}</div>${cards}`}`) +
        `<div class="env-foot"><span>${icon('shield', 16)} ${envSession.storage ? 'Offline demo. All access and permission checks are simulated.' : 'Storage is unavailable. Changes are limited to this tab.'}</span>
        ${signedOut ? '' : `<span>Studio owner · Taylor Park ${button('Sign out', 'env-signout', '', 'text-btn')}</span>`}</div>`;
}

function envSummary(env) {
    return `<div class="single-summary"><strong>${h(envLabel(env))}</strong><code>${h(env.url)}</code>
        <span>${h(env.tenantName + ' · ' + env.subtitle + (envRisk(env) ? ' · PROD' : ''))}</span></div>`;
}

function envPick(action, caption, detail, mark, extra = '') {
    return `<button class="pick-option" data-action="${action}" ${extra}><span class="env-monogram">${mark}</span>
    <span><strong>${h(caption)}</strong><small>${h(detail)}</small></span>${icon('arrow', 16)}</button>`;
}

function envTargets(env) {
    return customerCatalog.filter(e => e.tenantId === env.tenantId);
}

function envCustomerCards(env) {
    return state.environments.filter(e => e.tenantId === env.tenantId);
}

function envDialog(type, data = {}) {
    openModal('env-' + type, {...data, type: 'env-' + type});
}

function envFlow(env, extra = {}) {
    return {env, revision: envSession.book.revision, generation: state.scopeGeneration, ...extra};
}

function beginEnvironment() {
    if (envSession.book.signedOut) {
        envDialog('owner');
        return;
    }
    envDialog('choice');
}

function goEnvironment(id, afterOpen = null) {
    const env = envSaved(id);
    if (!env && !envSession.book.signedOut && envCatalogEntry(id)) {
        envDialog('identities', envFlow(envCatalogEntry(id), {afterOpen}));
        return;
    }
    if (!env || envSession.book.signedOut) {
        toast('Add the environment to continue.', 'error');
        return;
    }
    if (state.envId === id && canOpenEnvironment(id)) {
        if (afterOpen) afterOpen(); else navigate('explorer');
        return;
    }
    if (env.kind === 'local') {
        envSession.active = null;
        saveEnvTab();
        setEnvironment(id);
        if (afterOpen) afterOpen();
        return;
    }
    const flow = envFlow(env, {idx: env.sampleIndex, afterOpen});
    if (flow.idx == null) {
        envDialog('accounts', flow);
        return;
    }
    if (!canOpenEnvironment(id)) {
        envDialog('identities', {...flow, reconnect: true, expected: env.sampleIndex});
        return;
    }
    verifyEnvironment(flow, !envRisk(env));
}

function envIssue(flow) {
    const who = choicesFor(flow.env)[flow.idx];
    if (!who || flow.expected != null && flow.idx !== flow.expected)
        return ['Account mismatch', 'Reconnect requires the account originally used here. To use a different identity, select Switch account.'];
    if (flow.scenario === 'target') return ['Organization mismatch', 'The returned organization does not match the selected environment. No trace request was made. Rediscover the environment.'];
    if (flow.scenario === 'policy') return ['Sign-in blocked', 'The customer’s access policy blocked this sign-in. Ask the customer administrator to review guest and application access.'];
    if (flow.scenario === 'none') return ['No eligible environments', 'This account did not discover any eligible environments in the selected directory. Try another account or check membership.'];
    if (who.denied) return ['Trace access denied', 'This account signed in successfully but cannot read plug-in traces here. Ask a Dataverse administrator for the appropriate permissions or choose another account.'];
    return null;
}

function verifyEnvironment(flow, quick = false) {
    if (!envIssue(flow) && (envBlocked(flow.env) || flow.scenario === 'approval') && !flow.approved) {
        envDialog('approval', flow);
        return;
    }
    const issue = envIssue(flow);
    if (issue && !envFlowStale(flow)) {
        recordEnvAction(issue[0], flow.env, flow.idx);
        saveEnvBook();
        flow = {...flow, revision: envSession.book.revision};
    }
    const review = {...flow, expiresAt: Date.now() + 120000};
    if (quick && !envIssue(review)) commitEnvironment(review);
    else envDialog('review', review);
}

function envFlowStale(flow) {
    const book = loadEnvBook() || envSession.book;
    return flow.generation !== state.scopeGeneration || flow.revision !== book.revision ||
        book.signedOut || flow.expiresAt < Date.now();
}

function commitEnvironment(flow) {
    if (envFlowStale(flow) || envIssue(flow) || (envBlocked(flow.env) && !flow.approved)) {
        closeModal();
        receiveEnvChanges();
        toast('Access changed. Reopen the environment to check again.', 'error');
        return;
    }
    const {env, idx} = flow;
    if (!envCatalogEntry(env.id)) return;
    const book = envSession.book;
    if (flow.approved) book.blocked = book.blocked.filter(tenant => tenant !== env.tenantId);
    let card = envCard(env.id);
    if (!card) {
        card = newCard(env.id);
        book.cards.push(card);
        recordEnvAction('Environment added', env);
    }
    if (!card.accounts.includes(idx)) card.accounts.push(idx);
    card.signedOut = card.signedOut.filter(i => i !== idx);
    envSession.selected[env.id] = idx;
    envSession.panel = 'cards';
    recordEnvAction(flow.approved ? 'Approval granted and opened' : 'Environment opened', env, idx);
    envSession.active = {id: env.id, idx};
    if (envSession.expired?.id === env.id) envSession.expired = null;
    rebuildEnvCards();
    saveEnvBook();
    saveEnvTab();
    setEnvironment(env.id);
    if (typeof flow.afterOpen === 'function') flow.afterOpen();
    toast(envLabel(env) + ' opened as ' + choicesFor(env)[idx].name + '.');
}

// Configuration files intentionally exclude bindings, permissions, tokens,
// activity and favorites. A known URL resolves all authoritative target facts.
function envFromUrl(value) {
    const raw = String(value || '').trim();
    const host = raw.replace(/^https:\/\//i, '').replace(/\/$/, '').toLowerCase();
    const env = customerCatalog.find(item => item.url === host);
    if (!env) throw new Error('Use the HTTPS root URL of a bundled environment. Paths, query strings and credentials are unsupported.');
    return env;
}

function environmentTemplate(env) {
    const canonical = envCatalogEntry(env.id);
    if (!canonical) throw new Error('Choose a catalog environment.');
    return {
        schemaVersion: 4,
        kind: 'dataverse-studio-environment',
        name: envAlias(env.alias) || canonical.name + ' ' + canonical.subtitle,
        environmentUrl: 'https://' + canonical.url,
        tenantId: canonical.tenantId
    };
}

function parseEnvironmentTemplate(text) {
    if (new TextEncoder().encode(text).length > 65536) throw new Error('Choose a configuration of 64 KB or less.');
    let input;
    try {
        input = JSON.parse(text);
    } catch {
        throw new Error('Choose a valid JSON environment configuration.');
    }
    if (input?.kind !== 'dataverse-studio-environment' || ![3, 4].includes(input.schemaVersion) ||
        typeof input.environmentUrl !== 'string' || !/^https:\/\//i.test(input.environmentUrl))
        throw new Error('Choose a v3 or v4 Studio environment configuration with an HTTPS URL.');
    const env = envFromUrl(input.environmentUrl);
    const expected = input.schemaVersion === 3 ? env.name.toLowerCase().replaceAll(' ', '') : env.tenantId;
    if (input.tenantId !== expected) throw new Error('The configuration tenant does not match this environment.');
    const alias = envAlias(input.name);
    if (!alias) throw new Error('The environment configuration needs a display name.');
    return {env, alias};
}

async function envImportFile(file, modal) {
    if (!file) return;
    try {
        if (file.size > 65536) throw new Error('Choose a configuration of 64 KB or less.');
        const draft = parseEnvironmentTemplate(await file.text());
        if (state.modal !== modal || envFlowStale(modal)) return;
        envDialog('editor', envFlow(draft.env, {
            imported: true,
            alias: draft.alias,
            favorite: !!envCard(draft.env.id)?.favorite
        }));
    } catch (err) {
        if (state.modal !== modal) return;
        modal.error = err.message;
        render();
    }
}

function envInput(el) {
    if (el.id === 'env-search') {
        envSession.query = el.value;
        render();
        return true;
    }
    if (state.modal?.type !== 'env-editor') return false;
    if (el.id === 'env-alias') state.modal.alias = el.value;
    else if (el.id === 'env-url') state.modal.url = el.value;
    else return false;
    return true;
}

function envChange(el) {
    if (el.id === 'env-check-case' && state.modal?.type === 'env-test') {
        state.modal.checkCase = el.value;
        render();
        return true;
    }
    if (el.id === 'env-tenant') {
        envSession.tenant = el.value;
        render();
        return true;
    }
    const m = state.modal;
    if (el.id === 'env-file' && m?.type === 'env-import') {
        envImportFile(el.files?.[0], m);
        return true;
    }
    if (m?.type !== 'env-editor') return false;
    if (el.id === 'env-pin') m.favorite = el.checked;
    else if (el.id === 'env-target-picker' && !m.edit && !m.imported) {
        const e = envCatalogEntry(el.value);
        if (e) {
            Object.assign(m, {
                env: e, alias: envSaved(e.id)?.alias || e.name + ' ' + e.subtitle,
                favorite: !!envCard(e.id)?.favorite, url: 'https://' + e.url, error: ''
            });
            render();
        }
    } else return false;
    return true;
}

function saveEnvironmentEditor(m) {
    if (m.type !== 'env-editor' || envFlowStale(m)) return;
    let env;
    try {
        env = envFromUrl(m.url ?? m.env.url);
    } catch (err) {
        m.error = err.message;
        render();
        return;
    }
    if (env.id !== m.env.id) {
        if (!m.edit && !m.imported) Object.assign(m, {
            env, alias: env.name + ' ' + env.subtitle,
            favorite: !!envCard(env.id)?.favorite, url: 'https://' + env.url
        });
        m.error = 'The URL selects a different target. Review this environment and save again.';
        render();
        return;
    }
    const alias = envAlias(m.alias);
    if (!alias) {
        m.error = 'Give this environment a display name.';
        render({focusId: 'env-alias'});
        return;
    }
    let card = envCard(env.id);
    if (!card) {
        card = newCard(env.id);
        envSession.book.cards.push(card);
    }
    card.alias = alias;
    card.favorite = !!m.favorite;
    recordEnvAction(m.imported ? 'Configuration imported' : 'Configuration saved', env);
    saveEnvBook();
    rebuildEnvCards();
    Object.assign(envSession, {query: '', tenant: 'all', panel: 'cards'});
    closeModal();
    toast('Environment saved. No sign-in or access changes were made.');
}

function accountList(s, env) {
    const card = envCard(env.id);
    if (!card?.accounts.length) return '<p class="inline-notice">No accounts are linked. Sign in with a sample identity to continue.</p>';
    return card.accounts.map(i => {
        const who = choicesFor(env)[i], active = env.id === s.envId && env.sampleIndex === i;
        const signedOut = card.signedOut.includes(i),
            expired = envSession.expired?.id === env.id && envSession.expired.idx === i;
        const tag = `data-index="${i}" data-env="${env.id}"`;
        const caption = active ? 'Selected in this tab' : signedOut ? 'Signed out' : expired ? 'Sign-in expired' : who.metadataOnly ? 'Metadata only' : 'Full sample text';
        return `<article class="env-account-item">${envIdentity(env, i, caption)}<div class="env-admin">
            ${button(active ? 'Open Trace Explorer' : signedOut || expired ? 'Sign in again' : 'Use this account', 'env-use', '', active ? 'primary' : 'secondary', tag)}
            ${signedOut ? '' : button('Sign out', 'env-unlink', '', 'text-btn', tag)}
            ${iconButton('trash', 'env-drop', 'Forget account for ' + who.email, tag)}
        </div></article>`;
    }).join('');
}

function envDiagnostics(s, env, test) {
    const available = canOpenEnvironment(env.id), who = connectedAs(env);
    const scenario = available ? test.checkCase : 'current';
    const valid = available && scenario !== 'denied';
    const metadata = who.metadataOnly || s.settings.preview === 'metadata';
    const checks = [
        ['Target organization', env.tenantName + ' · ' + env.region],
        ['Selected account', who.email || 'Choose an account first'],
        ['Trace metadata', !available ? envStatus(env) : !valid ? 'Trace read denied' : scenario === 'empty' ? 'Readable · no matching records' : 'Available'],
        ['Trace payloads', !valid ? 'Unchecked' : metadata ? 'Hidden · Metadata only' : scenario === 'empty' ? 'Unchecked · no records' : 'Readable · synthetic text'],
        ['Capture coverage', !valid || scenario === 'unknown' ? 'Unknown' : env.logging === 'Exceptions' ? 'Exceptions only' : 'All · synthetic sample']
    ];
    const options = [['current', 'Current access'], ['denied', 'Trace read denied'], ['empty', 'No records returned'], ['unknown', 'Capture setting unavailable']];
    return envSummary(env) + `<div class="env-check-controls"><time>${h(test.checkedAt)}</time>
        ${available ? selectControl('env-check-case', scenario, options, 'Simulate a test result') : ''}</div>
        <div class="env-test">${checks.map(([label, value], i) => `<div>${icon(i === 3 && valid && metadata ? 'lock' : (!valid && i > 1) || value === 'Unknown' || value.startsWith('Unchecked') ? 'alert' : 'checkCircle', 17)}
        <span><strong>${h(label)}</strong><small>${h(value)}</small></span></div>`).join('')}</div>
        <p class="inline-notice">Simulated checks only. This test does not switch accounts or contact Microsoft.</p>`;
}

function environmentModal(s, m) {
    if (!m?.type?.startsWith('env-')) return null;
    const env = m.env, cancel = button('Cancel', 'close-modal', '', 'secondary');
    const confirm = (text, action, ico = 'arrow') => button(text, action, ico, 'primary');
    const again = button('Choose another account', 'env-retry', '', 'text-btn');
    const note = text => `<p class="single-note">${text}</p>`;
    let title = '', body = '', footer = cancel;
    switch (m.type) {
        case 'env-accounts':
            title = 'Accounts · ' + h(envLabel(env));
            body = envSummary(env) + accountList(s, env) +
                button('Sign in with another account', 'env-link', 'plus', 'text-btn') +
                note('This tab uses the selected account. Studio checks access before opening another workspace.');
            footer = button('Done', 'close-modal', '', 'secondary');
            break;
        case 'env-account-confirm':
            title = m.forget ? 'Forget account?' : 'Sign out of this account?';
            body = envSummary(env) + envIdentity(env, m.idx) +
                note('Tabs using this account in this environment will disconnect. ' +
                    (m.forget ? 'The account will also disappear from this card.' : 'The account stays listed for explicit sign-in.')) +
                note(m.forget ? 'This also removes local notes, investigations and saved views for this account in this environment.' : 'Your local bookmarks and views will be available when you sign in again.');
            footer = cancel + button(m.forget ? 'Forget account' : 'Sign out', 'env-account-confirm', '', 'danger-outline');
            break;
        case 'env-test':
            title = 'Access checks · ' + h(envLabel(env));
            body = envDiagnostics(s, env, m);
            footer = (!canOpenEnvironment(env.id) ? button('Choose account', 'env-account', '', 'text-btn', `data-env="${h(env.id)}"`) : '') +
                button('Done', 'close-modal', '', 'secondary');
            break;
        case 'env-import':
            title = 'Import environment';
            body = note('Choose a Studio environment configuration file, up to 64 KB. Review the name and catalog target before saving. Accounts, secrets, permissions and sessions are excluded.') +
                `<input type="file" id="env-file" accept=".json,application/json" hidden>${button('Choose JSON file', 'env-pick-file', 'upload', 'secondary')}
                ${m.error ? `<div class="single-error" role="alert">${h(m.error)}</div>` : ''}`;
            break;
        case 'env-editor': {
            const fixed = m.edit || m.imported;
            title = m.edit ? 'Edit environment' : m.imported ? 'Import environment' : 'Save an environment';
            body = note('Only bundled environments are available in this offline demo. No network requests will be made.') +
                `<div class="env-form">
                ${fixed ? '' : `<label for="env-target-picker">Sample environment</label>${selectControl('env-target-picker', env.id, customerCatalog.map(e => [e.id, envLabel(e)]), 'Sample environment')}`}
                <label for="env-alias">Display name</label>
                <input id="env-alias" maxlength="80" value="${h(m.alias)}">
                <label for="env-url">Environment URL</label>
                <input id="env-url" value="${h(m.url ?? 'https://' + env.url)}" ${fixed ? 'readonly' : ''}>
                <span>${h(env.tenantName)} · ${h(env.kind)} · ${h(env.region)}</span>
                <label class="env-check-label"><input id="env-pin" type="checkbox" ${m.favorite ? 'checked' : ''}> Favorite environment</label>
                </div>
                <p class="inline-notice">${envCard(env.id) ? 'Saving updates this card’s name and favorite status. Existing account links stay unchanged.' : 'Studio saves the environment without signing in. Select an account on its card to start exploring.'}</p>
                ${m.error ? `<div class="single-error" role="alert">${h(m.error)}</div>` : ''}`;
            footer = cancel + confirm('Save environment', 'env-save', 'check');
            break;
        }
        case 'env-clear-log':
            title = 'Clear local activity?';
            body = note('Remove the environment activity history for this Studio owner in this browser. Saved environments and investigations will stay in place.');
            footer = cancel + button('Clear activity', 'env-clear-log-confirm', 'trash', 'danger-outline');
            break;
        case 'env-choice': {
            title = 'Add environment';
            footer = cancel + button('Save by URL', 'env-create', 'link', 'secondary');
            const tenants = customerCatalog.filter((candidate, i, all) => all.findIndex(e => e.tenantId === candidate.tenantId) === i)
                .sort((a, b) => Number(!!envCustomerCards(a).length) - Number(!!envCustomerCards(b).length));
            body = note('Select a customer directory. Use a sample Microsoft account to discover its environments.') +
                `<div class="env-options">${tenants.map(e => envPick('env-directory',
                    envTargets(e).length === 1 ? envLabel(e) : e.name,
                    envTargets(e).length === 1 ? e.url : envTargets(e).map(t => t.subtitle).join(' · '),
                    icon('database', 18), `data-env="${e.id}"`)).join('')}</div>
        <details class="env-scenarios"><summary>Try a sign-in scenario</summary>
          ${selectControl('env-scenario', 'normal', [
                    ['normal', 'Standard access'], ['approval', 'Administrator approval required'],
                    ['policy', 'Sign-in blocked by policy'], ['none', 'No eligible environments'],
                    ['target', 'Organization mismatch'], ['unknown', 'Unknown environment type']
                ], 'Sign-in scenario')}
        </details>
        <div class="env-hint">${icon('shield', 16)} Offline simulation. No credentials are required.</div>`;
            break;
        }
        case 'env-identities': {
            title = m.reconnect ? 'Reconnect' : 'Choose an account';
            const expected = choicesFor(env)[m.expected];
            const caption = m.discover && envTargets(env).length > 1 ? env.name : envLabel(env);
            body = note(`Sign in to <strong>${h(caption)}</strong> using a sample Microsoft account. ${expected ? 'Continue as ' + h(expected.email) + '.' : 'Studio will verify read access to plug-in trace logs.'}`) +
                `<div class="env-options">${choicesFor(env).map((who, i) => envPick('env-check', who.name + ' · ' + who.type,
                    who.email + (who.denied ? ' · Restricted example' : who.metadataOnly ? ' · Metadata only' : ''), who.initials, `data-index="${i}"`)).join('')}</div>`;
            break;
        }
        case 'env-target': {
            title = 'Choose an environment';
            body = note('Available for ' + h(choicesFor(env)[m.idx].email) + ' in ' + h(env.name) + '.') +
                `<div class="env-options">${envTargets(env).map(e => envPick('env-select', envLabel(e), e.url, icon('database', 18), `data-env="${e.id}"`)).join('')}</div>`;
            footer = cancel + again;
            break;
        }
        case 'env-review': {
            const problem = envIssue(m), prod = env.kind === 'production',
                unknown = m.scenario === 'unknown' || env.kind === 'unknown';
            title = problem ? problem[0] : unknown ? 'Open unclassified environment?' : prod ? 'Open production?' : 'Ready to explore';
            body = envSummary(env) + envIdentity(env, m.idx);
            if (problem) body += `<div class="single-error" role="alert">${h(problem[1])}</div>`;
            else body += `<div class="env-checks" role="status">${icon('checkCircle', 17)} Identity, organization and trace read verified</div>` +
                note(unknown ? 'Classification is unknown. Confirm this target as carefully as production.' : prod ? 'This is a production environment. Confirm the organization and account before opening.' : 'Open this environment in the current tab. Other tabs keep their own accounts.');
            if (!problem && choicesFor(env)[m.idx]?.metadataOnly) body += note('Metadata only. Trace bodies and exception text are hidden for this account.');
            if (!problem) body += `<div class="env-tenant">Directory · ${h(env.tenantId)}</div>`;
            footer = cancel + (problem && m.expected != null ? button('Switch account', 'env-account', '', 'text-btn', `data-env="${env.id}"`) + button('Retry original account', 'env-retry', '', 'secondary') : again) +
                (problem ? '' : confirm(unknown ? 'Confirm and open' : prod ? 'Open production' : 'Open environment', 'env-open'));
            break;
        }
        case 'env-approval': {
            title = 'Administrator approval required';
            body = note(`<strong>${h(env.name)}</strong> requires approval for the Dataverse connector. An administrator must review delegated access. Dataverse still checks the selected user’s permissions.`) +
                `<div class="single-summary"><strong>Studio Dataverse connector</strong><code>${env.tenantId}</code><span>Dynamics CRM · user_impersonation</span></div>` +
                note('This demo simulates the request and the administrator’s response locally.');
            footer = cancel + confirm('Request approval', 'env-request');
            break;
        }
        case 'env-pending': {
            title = 'Approval pending';
            body = note(`The original account is waiting for <strong>${h(env.name)}</strong> to review the app. Choose a simulated administrator response below.`);
            footer = cancel + button('Decline', 'env-decline', '', 'danger-outline') + confirm('Approve for ' + env.name, 'env-approve', 'check');
            break;
        }
        case 'env-decision': {
            title = m.approved ? 'Approval received' : 'Approval declined';
            body = note(m.approved ? 'Sign in again as ' + h(choicesFor(env)[m.idx].email) + ' to verify access. The administrator’s decision cannot open an environment for you.' : 'The customer declined this request. Existing workspaces have not been changed.');
            footer = cancel + (m.approved ? confirm('Sign in again', 'env-retry') : confirm('Try again', 'env-request'));
            break;
        }
        case 'env-details': {
            title = 'Environment details';
            body = envSummary(env) + envIdentity(env, env.sampleIndex, s.envId === env.id ? 'Active in this tab' : 'Last used') +
                `<dl class="env-identifiers"><div><dt>Tenant ID</dt><dd>${env.tenantId}</dd></div>
          <div><dt>Organization ID</dt><dd>${env.organizationId}</dd></div>
          <div><dt>Region</dt><dd>${h(env.region)}</dd></div></dl>
         <div class="env-admin">
          ${s.envId === env.id ? button('Disconnect this tab', 'env-disconnect', 'close', 'secondary') + button('Simulate expiry', 'env-expire', 'clock', 'secondary') : ''}
          ${!envBlocked(env) ? button('Simulate consent withdrawal', 'env-revoke', 'lock', 'secondary') : ''}
          ${button('Forget environment', 'env-forget', 'trash', 'danger-outline')}
          ${button('Forget customer', 'env-forget-tenant', 'trash', 'danger-outline')}
         </div>`;
            footer = button('Done', 'close-modal', '', 'secondary');
            break;
        }
        case 'env-remove': {
            const list = m.mode === 'one' ? [env] : envCustomerCards(env);
            title = m.mode === 'revoke' ? 'Withdraw consent?' : m.mode === 'one' ? 'Forget environment?' : 'Forget ' + env.name + '?';
            body = note(m.mode === 'revoke' ? 'Simulate this customer withdrawing connector approval. Affected environments remain saved but require fresh approval.' : 'Remove the listed environments, their accounts, saved views and local investigations from this browser. Dataverse records and Microsoft permissions stay unchanged.') +
                `<div class="single-summary">${list.map(e => `<strong>${h(envLabel(e))}</strong><code>${h(e.url)}</code>`).join('')}</div>` +
                note('All tabs using the listed environments will disconnect.');
            footer = cancel + button(m.mode === 'revoke' ? 'Withdraw consent' : m.mode === 'one' ? 'Forget environment' : 'Forget customer', 'env-remove-commit', m.mode === 'revoke' ? 'lock' : 'trash', 'danger-outline');
            break;
        }
        case 'env-signout': {
            title = 'Sign out of Studio?';
            body = note('End all active demo sessions in this browser. Your saved environment list will be available when you sign in again.');
            footer = cancel + confirm('Sign out', 'env-signout-confirm');
            break;
        }
        case 'env-owner': {
            title = 'Sign in to Studio';
            body = note('Restore your private list of sample environments. Choose an environment to verify access before opening it.') +
                envPick('env-owner-open', 'Taylor Park · Studio owner', 'taylor@studio.example · Simulated sign-in', 'TP');
            break;
        }
        default:
            return null;
    }
    return {title, body, footer, width: ''};
}

function environmentAction(action, target) {
    if (!action.startsWith('env-') && action !== 'switch-env') return false;
    const m = state.modal || {}, id = target.dataset.env, env = envSaved(id) || envCatalogEntry(id);
    if (m.type?.startsWith('env-') && m.revision && action !== 'env-disconnect' &&
        (m.revision !== envSession.book.revision || m.generation !== state.scopeGeneration)) {
        closeModal();
        toast('The environment changed in another tab. Start again.', 'error');
        return true;
    }
    switch (action) {
        case 'env-panel':
            envSession.panel = target.dataset.tab === 'activity' ? 'activity' : 'cards';
            render();
            break;
        case 'env-clear-search':
            Object.assign(envSession, {tenant: 'all', query: ''});
            render();
            break;
        case 'env-clear-log':
            envDialog('clear-log', envFlow(null));
            break;
        case 'env-clear-log-confirm':
            if (m.type === 'env-clear-log') {
                envSession.book.activity = [];
                saveEnvBook();
                closeModal();
            }
            break;
        case 'env-favorite': {
            const card = envCard(id);
            if (!card) break;
            card.favorite = !card.favorite;
            recordEnvAction(card.favorite ? 'Added to favorites' : 'Removed from favorites', env);
            saveEnvBook();
            rebuildEnvCards();
            render();
            break;
        }
        case 'env-create':
        case 'env-edit': {
            const edit = action === 'env-edit';
            const e = edit ? env : customerCatalog.find(t => !envCard(t.id)) || customerCatalog[0];
            if (e) envDialog('editor', envFlow(e, {
                edit,
                alias: e.alias || e.name + ' ' + e.subtitle,
                favorite: !!e.favorite
            }));
            break;
        }
        case 'env-save':
            saveEnvironmentEditor(m);
            break;
        case 'env-import':
            envDialog('import', envFlow(null));
            break;
        case 'env-pick-file':
            document.getElementById('env-file')?.click();
            break;
        case 'env-export':
            if (!envCard(id)) break;
            download('studio-' + id + '.json', JSON.stringify(environmentTemplate(env), null, 2), 'application/json');
            recordEnvAction('Configuration exported', env);
            saveEnvBook();
            toast('Environment exported without accounts or permissions.');
            break;
        case 'env-test':
            if (!envCard(id)) break;
            recordEnvAction(canOpenEnvironment(id) ? 'Test completed' : 'Test needs sign-in', env, env.sampleIndex);
            saveEnvBook();
            envDialog('test', envFlow(env, {
                checkedAt: new Date().toISOString().slice(0, 19).replace('T', ' ') + ' UTC',
                checkCase: 'current'
            }));
            break;
        case 'env-link':
            if (m.type === 'env-accounts') envDialog('identities', envFlow(m.env, {afterOpen: m.afterOpen}));
            break;
        case 'env-use': {
            const idx = Number(target.dataset.index);
            if (m.type !== 'env-accounts' || m.env.id !== id || !envCard(id)?.accounts.includes(idx)) break;
            const flow = envFlow(env, {idx, afterOpen: m.afterOpen});
            if (state.envId === id && env.sampleIndex === idx && canOpenEnvironment(id)) goEnvironment(id, m.afterOpen);
            else if (!accountLinked(envCard(id), idx) || (envSession.expired?.id === id && envSession.expired?.idx === idx)) {
                envDialog('identities', {...flow, expected: idx, reconnect: true});
            } else verifyEnvironment(flow, !envRisk(env));
            break;
        }
        case 'env-drop':
        case 'env-unlink': {
            const idx = Number(target.dataset.index);
            if (m.type !== 'env-accounts' || m.env.id !== id || !envCard(id)?.accounts.includes(idx)) break;
            envDialog('account-confirm', envFlow(env, {idx, forget: action === 'env-drop'}));
            break;
        }
        case 'env-account-confirm': {
            if (m.type !== 'env-account-confirm' || envFlowStale(m)) break;
            const {env: e, idx, forget} = m, card = envCard(e.id);
            if (!card?.accounts.includes(idx)) break;
            if (forget) {
                forgetPersonalItems([e.id], idx);
                card.accounts = card.accounts.filter(n => n !== idx);
                card.signedOut = card.signedOut.filter(n => n !== idx);
            } else if (!card.signedOut.includes(idx)) card.signedOut.push(idx);
            if (envSession.expired?.id === e.id && envSession.expired?.idx === idx) envSession.expired = null;
            recordEnvAction(forget ? 'Account forgotten' : 'Account signed out', e, idx);
            saveEnvBook();
            rebuildEnvCards();
            saveEnvTab();
            const message = forget ? 'Account forgotten for this environment.' : 'Account signed out of this environment.';
            if (state.envId === e.id && e.sampleIndex === idx) disconnectEnvironment(message);
            else {
                closeModal();
                toast(message);
            }
            break;
        }
        case 'env-remove-one':
            if (envCard(id)) envDialog('remove', envFlow(env, {mode: 'one'}));
            break;
        case 'env-add':
            beginEnvironment();
            break;
        case 'switch-env':
            goEnvironment(id);
            break;
        case 'env-directory': {
            const scenario = document.getElementById('env-scenario')?.value || 'normal';
            if (env) envDialog('identities', envFlow(env, {scenario, discover: true}));
            break;
        }
        case 'env-details':
            if (env) envDialog('details', envFlow(env));
            break;
        case 'env-account':
            if (env) envDialog('accounts', envFlow(env, {afterOpen: m.afterOpen}));
            break;
        case 'env-check': {
            if (m.type !== 'env-identities') break;
            const flow = {...m, idx: Number(target.dataset.index)};
            if (flow.discover && envTargets(flow.env).length > 1 && !['none', 'policy'].includes(flow.scenario)) envDialog('target', flow);
            else verifyEnvironment(flow);
            break;
        }
        case 'env-select':
            if (m.type === 'env-target' && env?.tenantId === m.env.tenantId) verifyEnvironment({
                ...m,
                env,
                discover: false
            });
            break;
        case 'env-retry': {
            const expected = m.expected ?? (m.approved ? m.idx : null);
            envDialog('identities', {...m, expected});
            break;
        }
        case 'env-open':
            if (m.type === 'env-review') commitEnvironment(m);
            break;
        case 'env-request':
            envDialog('pending', m);
            break;
        case 'env-approve':
        case 'env-decline':
            envDialog('decision', {...m, approved: action === 'env-approve'});
            break;
        case 'env-expire':
            recordEnvAction('Sign-in expired', m.env, m.env.sampleIndex);
            saveEnvBook();
            envSession.expired = {id: m.env.id, idx: m.env.sampleIndex};
            disconnectEnvironment('Simulated session expired. Select Reconnect to verify the same account.');
            break;
        case 'env-disconnect':
            recordEnvAction('Tab disconnected', envSaved(state.envId), envSaved(state.envId)?.sampleIndex);
            saveEnvBook();
            disconnectEnvironment('This tab is disconnected. Your saved environments remain available.');
            break;
        case 'env-revoke':
        case 'env-forget':
        case 'env-forget-tenant':
            envDialog('remove', {
                ...m,
                mode: action === 'env-revoke' ? 'revoke' : action === 'env-forget' ? 'one' : 'tenant'
            });
            break;
        case 'env-remove-commit': {
            if (m.type !== 'env-remove' || envFlowStale(m)) {
                closeModal();
                receiveEnvChanges();
                toast('Review the affected environments again.', 'error');
                break;
            }
            const ids = (m.mode === 'one' ? [m.env] : envCustomerCards(m.env)).map(e => e.id);
            recordEnvAction(m.mode === 'revoke' ? 'Consent withdrawn' : m.mode === 'one' ? 'Environment forgotten' : 'Customer forgotten', m.env);
            if (m.mode === 'revoke') envSession.book.blocked.push(m.env.tenantId);
            else {
                forgetPersonalItems(ids);
                envSession.book.cards = envSession.book.cards.filter(c => !ids.includes(c.id));
            }
            if (ids.includes(envSession.expired?.id)) envSession.expired = null;
            if (ids.includes(envSession.active?.id)) envSession.active = null;
            saveEnvBook();
            saveEnvTab();
            rebuildEnvCards();
            const msg = m.mode === 'revoke' ? 'Access withdrawn. Reconnect to request approval.' : 'Removed from your saved environments.';
            if (ids.includes(state.envId)) disconnectEnvironment(msg);
            else {
                closeModal();
                toast(msg);
            }
            break;
        }
        case 'env-signout':
            envDialog('signout');
            break;
        case 'env-signout-confirm':
            envSession.book.signedOut = true;
            envSession.book.epoch = envStamp();
            clearEnvSelection();
            recordEnvAction('Studio signed out');
            saveEnvBook();
            disconnectEnvironment('Signed out of Studio.');
            break;
        case 'env-owner-open':
            envSession.book.signedOut = false;
            clearEnvSelection();
            recordEnvAction('Studio signed in');
            envSession.book.epoch = envStamp();
            saveEnvBook();
            disconnectEnvironment('Signed in as Taylor Park. Choose an environment.');
            break;
        default:
            return false;
    }
    return true;
}
