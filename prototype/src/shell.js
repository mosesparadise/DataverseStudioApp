// MODULE: ui.js


const h = escapeHtml;
const NAV_ITEMS = [['overview', 'grid', 'Overview'], ['explorer', 'activity', 'Trace Explorer'], ['analytics', 'chart', 'Analytics'], ['compare', 'sort', 'Compare'], ['investigations', 'bookmark', 'Investigations'], ['views', 'folder', 'Saved views'], ['environments', 'database', 'Environments'], ['library', 'spark', 'Scenario library'], ['settings', 'settings', 'Settings']];

function button(label, action, ico = '', cls = '', extra = '') {
    return `<button class="btn ${cls}" data-action="${action}" ${extra}>${ico ? icon(ico, 16) : ''}${label}</button>`;
}

function iconButton(name, action, label, extra = '') {
    return `<button class="icon-btn" data-action="${action}" aria-label="${h(label)}" title="${h(label)}" ${extra}>${icon(name, 16)}</button>`;
}

function statusBadge(status, small = false) {
    const labels = {exception: 'Exception observed', completed: 'Completed scope', unknown: 'Outcome unknown'};
    return `<span class="badge status-${h(status)} ${small ? 'small' : ''}" title="${status === 'completed' ? 'Instrumentation reports completion; this is not proof of transaction commit.' : status === 'unknown' ? 'No final outcome was captured.' : 'At least one execution recorded an exception.'}"><span class="dot"></span>${small ? ({
        exception: 'Exception',
        completed: 'Completed',
        unknown: 'Unknown'
    }[status]) : labels[status]}</span>`;
}

function evidenceBadge(evidence) {
    return `<span class="evidence ${h(evidence)}" title="${evidence === 'inferred' ? 'Timing and depth support this link, but do not prove it.' : evidence === 'explicit' ? 'A parent execution identity was captured.' : evidence === 'unresolved' ? 'Insufficient or conflicting parent evidence.' : 'Observed operation'}">${evidence === 'explicit' ? icon('link', 11) : evidence === 'inferred' ? icon('spark', 11) : evidence === 'unresolved' ? icon('help', 11) : ''}${h(evidence)}</span>`;
}

function selectControl(id, value, options, label, extra = '') {
    return `<label class="select-wrap" aria-label="${h(label)}"><select id="${id}" aria-label="${h(label)}" ${extra}>${options.map(([v, t]) => `<option value="${h(v)}" ${String(value) === String(v) ? 'selected' : ''}>${h(t)}</option>`).join('')}</select>${icon('down', 13)}</label>`;
}

function spark(values, color = 'teal') {
    const max = Math.max(1, ...values),
        points = values.map((x, i) => `${i * 80 / Math.max(1, values.length - 1)},${27 - x / max * 22}`).join(' ');
    return `<svg class="sparkline ${color}" viewBox="0 0 84 30" role="img" aria-label="Distribution across filtered groups"><polyline points="${points}" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
}

function emptyState(title, text, action = 'clear-filters', label = 'Clear filters', ico = 'search') {
    return `<div class="empty-state"><div class="empty-icon">${icon(ico, 28)}</div><h3>${h(title)}</h3><p>${h(text)}</p>${action ? button(h(label), action, '', 'secondary') : ''}</div>`;
}

function brand() {
    return `<div class="brand-mark"><svg viewBox="0 0 36 36" fill="none" aria-hidden="true"><path d="m18 4 12 7-12 7-12-7 12-7Z" fill="currentColor"/><path d="m6 16 12 7 12-7v5l-12 7-12-7v-5Z" fill="currentColor" opacity=".75"/><path d="m6 25 12 7 12-7" stroke="currentColor" stroke-width="3"/></svg></div>`;
}

function sidebar(s) {
    const scope = activeEnvironment(s);
    return `<aside class="sidebar ${s.mobileNav ? 'open' : ''}" aria-label="Main navigation"><a class="brand" href="#/explorer" data-action="nav" data-route="explorer">${brand()}<span>Dataverse<span class="brand-sub">STUDIO</span></span></a>
    <button class="workspace-switch" data-action="nav" data-route="environments"><span class="workspace-avatar">${h(scope.name.charAt(0))}</span><span>${h(scope.name)}<small>${h(scope.subtitle)}</small></span>${icon('down', 14)}</button>
    <div class="nav-caption">OBSERVABILITY</div><nav>${NAV_ITEMS.slice(0, 4).map(([r, i, l]) => navItem(s, r, i, l)).join('')}</nav>
    <div class="nav-caption workspace-caption">WORKSPACE</div><nav>${NAV_ITEMS.slice(4, 7).map(([r, i, l]) => navItem(s, r, i, l)).join('')}</nav>
    <div class="nav-caption workspace-caption">LEARNING</div><nav>${NAV_ITEMS.slice(7, 8).map(([r, i, l]) => navItem(s, r, i, l)).join('')}</nav>
    <div class="sidebar-bottom"><div class="local-notice"><span class="local-notice-icon">${icon('shield', 17)}</span><strong>Your data stays local</strong><p>Simulated access and local data. No live requests.</p><button data-action="help">Help & shortcuts ${icon('arrow', 12)}</button></div><button class="profile" data-action="nav" data-route="settings"><span class="avatar">DS</span><span>Settings<small>${s.settings.access === 'metadata' ? 'Metadata-only preview' : 'Offline preview'}</small></span>${icon('settings', 16)}</button></div></aside>`;
}

function navItem(s, r, i, l) {
    return `<button aria-current="${r === s.route ? 'page' : 'false'}" class="nav-item ${s.route === r ? 'active' : ''}" data-action="nav" data-route="${r}">${icon(i, 18)}<span>${l}</span>${r === 'explorer' ? '<span class="nav-dot"></span>' : r === 'investigations' && visibleSaved(s).length ? `<span class="nav-count">${visibleSaved(s).length}</span>` : ''}</button>`;
}

function topbar(s) {
    const env = activeEnvironment(s);
    return `<header class="topbar">${iconButton('menu', 'mobile-nav', 'Toggle navigation')}<div class="breadcrumb"><span>Workspace</span>${icon('chevron', 13)}<strong>${NAV_ITEMS.find(x => x[0] === s.route)?.[2] || 'Trace Explorer'}</strong></div><div class="topbar-actions"><button class="command-trigger" data-action="command" aria-label="Open command palette">${icon('search', 15)}<span>Quick find</span><kbd>${/Mac/i.test(navigator.platform) ? '⌘' : 'Ctrl'} K</kbd></button><div class="topbar-divider"></div>${environmentSwitcher(s, env)}<span class="demo-chip"><span class="dot"></span>${env.kind === 'local' ? 'Local import' : 'Demo data'}</span>${iconButton(s.settings.theme === 'dark' ? 'sun' : 'moon', 'theme', 'Toggle colour theme')}${iconButton('help', 'help', 'Help and keyboard shortcuts')}</div></header>`;
}

function renderRoute(s) {
    switch (s.route) {
        case 'overview': return renderOverview(s);
        case 'analytics': return renderAnalytics(s);
        case 'investigations': return renderInvestigations(s);
        case 'environments': return renderEnvironments(s);
        case 'settings': return renderSettings(s);
        case 'library': return renderLibrary(s);
        case 'views': return renderViews(s);
        case 'compare': return renderCompare(s);
        case 'explorer':
        default: return renderExplorer(s);
    }
}

function renderApp(s) {
    return `${sidebar(s)}${s.mobileNav ? '<button data-action="mobile-nav" class="side-overlay" aria-label="Close menu"></button>' : ""}<div class="app-shell">${topbar(s)}<main id="main-content" class="main-content">${renderRoute(s)}</main><footer class="app-footer"><span><span class="tiny-dot"></span> ${s.envId === 'local-import' ? 'Local JSON import · in-memory only' : 'Offline prototype · synthetic sample data'}</span><span>Evidence-aware tracing <span class="footer-divider">/</span> Studio v4</span></footer></div>${s.modal ? renderModal(s) : ''}<div id="toast-region" class="toast-region" aria-live="polite"></div><input type="file" id="file-input" accept=".json,application/json" hidden>`;
}

function pageHeading(eyebrow, title, description, actions = '') {
    return `<div class="page-heading"><div><div class="eyebrow">${eyebrow}</div><div class="title-row"><h1>${title}</h1>${title === 'Trace Explorer' ? '<span class="preview-tag">DEMO</span>' : ''}</div><p>${description}</p></div><div class="heading-actions">${actions}</div></div>`;
}
