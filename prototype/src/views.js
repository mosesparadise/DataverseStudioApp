// Bookmarks point at a record. Views store only the filters a user can see and edit.
const viewSorts = {recent: 'Most recent', duration: 'Longest', depth: 'Deepest'};
const viewWindows = {
    '0.25': '15 minutes',
    '1': '1 hour',
    '6': '6 hours',
    '24': '24 hours',
    '168': '7 days',
    '336': '14 days',
    all: 'All available',
    custom: 'Custom UTC'
};
const viewFields = {
    lookup: 'Lookup',
    status: 'Outcome',
    mode: 'Mode',
    message: 'Message',
    entity: 'Table',
    version: 'Assembly',
    coverage: 'Coverage',
    source: 'Source',
    step: 'Step',
    minDepth: 'Min. depth',
    maxDepth: 'Max. depth',
    minDuration: 'Min. ms'
};

function restoreViews(raw) {
    if (!Array.isArray(raw)) return [];
    const result = [], counts = new Map(), defaults = new Set();
    for (const v of raw) {
        if (!v || typeof v.id !== 'string' || typeof v.owner !== 'string' || !v.owner || typeof v.name !== 'string' || !v.name.trim() || !v.filters) continue;
        if ((counts.get(v.owner) || 0) >= 30 || result.some(x => x.id === v.id)) continue;
        const filters = defaultFilters();
        for (const key of Object.keys(filters)) if (typeof v.filters[key] === 'string') filters[key] = v.filters[key];
        if (!Object.hasOwn(viewWindows, filters.window) || !Object.hasOwn(viewSorts, v.sort) || (filters.query && !v.includeQuery)) continue;
        if (!['all', 'correlation', 'execution', 'request'].includes(filters.lookup)) continue;
        if (!Object.keys(filters).every(k => typeof v.filters[k] === 'string')) continue;
        if (v.name.trim().length > 80 || result.some(x => x.owner === v.owner && x.name.toLowerCase() === v.name.trim().toLowerCase())) continue;
        const primary = !!v.primary && !defaults.has(v.owner);
        if (primary) defaults.add(v.owner);
        counts.set(v.owner, (counts.get(v.owner) || 0) + 1);
        result.push({
            id: v.id, owner: v.owner, name: v.name.trim().slice(0, 80), filters, sort: v.sort,
            primary, favorite: !!v.favorite, includeQuery: !!v.includeQuery
        });
    }
    return result;
}

function viewsFor(s) {
    if (!s.envId) return [];
    const scope = activeBookmarkOwner(s);
    return s.views.filter(x => x.owner === scope).sort((a, b) => b.primary - a.primary || b.favorite - a.favorite || a.name.localeCompare(b.name));
}

function setDefaultView(s, view) {
    const apply = !view.primary;
    for (const v of viewsFor(s)) v.primary = apply && v.id === view.id;
}

function useView(s, view) {
    if (!view || view.owner !== activeBookmarkOwner(s)) return false;
    const restricted = accountReadOnly(s) || s.settings.preview === 'metadata';
    if ((restricted && (view.filters.status !== 'all' || !['all', 'metadata-only'].includes(view.filters.coverage))) ||
        (!restricted && view.filters.coverage === 'metadata-only')) return false;
    s.activeView = view.id;
    s.filters = {...view.filters};
    s.sort = view.sort;
    s.selectedGroup = s.selectedNode = s.subset = null;
    s.page = 0;
    s.showFilters = false;
    s.logQuery = '';
    s.collapsed.clear();
    return true;
}

function applyDefaultView(s) {
    return useView(s, viewsFor(s).find(v => v.primary));
}

function describeView(f, sort) {
    const when = f.window === 'custom' ? f.from.replace('T', ' ') + ' – ' + f.to.replace('T', ' ') + ' UTC' : viewWindows[f.window];
    const items = [when, viewSorts[sort]];
    if (f.query) items.push('Search “' + f.query + '”');
    for (const [key, label] of Object.entries(viewFields)) if (f[key] && f[key] !== 'all') items.push(label + ' · ' + f[key]);
    return `<div class="v4-tags">${items.map(x => `<span>${h(x)}</span>`).join('')}</div>`;
}

function viewNotice(s) {
    const view = viewsFor(s).find(x => x.id === s.activeView);
    return view ? `<div class="v4-applied">${icon('folder', 14)}<b>${h(view.name)}</b>${describeView(view.filters, view.sort)}${button('Manage', 'nav', '', 'text-btn', 'data-route="views"')}${button('Clear view', 'clear-filters', 'close', 'text-btn')}</div>` : '';
}

function viewRow(v, mini = false) {
    const id = `data-id="${h(v.id)}"`;
    return `<article class="v4-view ${mini ? 'v4-mini' : ''}"><div><div class="v4-title"><strong>${h(v.name)}</strong>${v.primary ? '<span class="v4-mark">Default</span>' : ''}${v.favorite ? '<span class="v4-mark">★ Favourite</span>' : ''}</div>
        ${describeView(v.filters, v.sort)}</div><div class="v4-actions">
        ${mini ? '' : button(v.favorite ? '★ Favourited' : '☆ Favourite', 'view-favorite', '', 'text-btn', id + ' aria-pressed="' + v.favorite + '"') + button(v.primary ? 'Unset default' : 'Make default', 'view-default', '', 'text-btn', id) + iconButton('trash', 'view-delete', 'Delete ' + v.name, id)}
        ${button('Apply', 'view-apply', 'arrow', 'secondary', id)}</div></article>`;
}

function renderViews(s) {
    const list = viewsFor(s), env = activeEnvironment(s);
    return pageHeading('WORKSPACE', 'Saved views', 'Reuse search filters and sorting for this environment and account.', button('Trace Explorer', 'nav', 'activity', 'secondary', 'data-route="explorer"') + button('Save current view', 'view-create', 'plus', 'primary')) +
        `<section class="surface v4-saved"><div class="section-title"><div><h2>${h(env.name)} · ${h(env.subtitle)}</h2><p>${h(connectedAs(env).email || 'Local dataset')} · ${list.length} of 30 views</p></div></div>
        ${list.map(v => viewRow(v)).join('') || emptyState('No saved views yet', 'Choose filters in Trace Explorer, then save a view for your next investigation.', 'nav-explorer', 'Open Trace Explorer', 'folder')}</section>
        <div class="inline-notice">A default view opens when you enter this environment. A direct investigation link or bookmark takes priority. Saved views contain no trace rows or report selections.</div>`;
}

function viewDialog(s, m) {
    const list = viewsFor(s);
    const cancel = button('Cancel', 'close-modal', '', 'secondary');
    if (m.type === 'view-menu') return {
        title: 'Saved search views',
        body: `<p class="modal-description">Apply a search for this account or save the filters currently shown in Trace Explorer.</p>${list.map(v => viewRow(v, true)).join('') || '<div class="inline-notice">No views saved for this account yet.</div>'}`,
        footer: button('Manage views', 'nav', 'folder', 'secondary', 'data-route="views"') + button('Save current view', 'view-create', 'plus', 'primary')
    };
    if (m.type === 'view-delete') return {
        title: 'Delete saved view?',
        body: `<p>Remove <strong>${h(list.find(v => v.id === m.id)?.name)}</strong> from this account?</p>`,
        footer: cancel + button('Delete view', 'view-confirm-delete', 'trash', 'danger-outline', `data-id="${h(m.id)}"`)
    };
    return {
        title: 'Save current view',
        body: `<p class="modal-description">Stored locally for this account. Review the filters before saving.</p>${describeView(s.filters, s.sort)}
        <label class="v4-label" for="v4-name">View name</label><input id="v4-name" class="v4-input" maxlength="80" placeholder="e.g. Slow account updates" autocomplete="off">
        ${s.filters.query ? '<label class="v4-check"><input id="v4-query" type="checkbox"> Include this search text in local storage. Remove sensitive terms first.</label>' : ''}
        <label class="v4-check"><input type="checkbox" id="v4-default"> Open this view by default for this account</label>
        <label class="v4-check"><input type="checkbox" id="v4-favorite"> Add to favourites</label>
        <div id="view-alert" role="alert" class="text-error"></div>`,
        footer: cancel + button('Save view', 'view-confirm', 'check', 'primary')
    };
}

function viewAction(action, target) {
    if (!action.startsWith('view-') && action !== 'views-menu') return false;
    if (!state.envId) return true;
    const list = viewsFor(state), item = list.find(v => v.id === target.dataset.id);
    if (action === 'views-menu') {
        openModal('view-menu');
        return true;
    }
    if (action === 'view-create') {
        if (state.filterProblem || state.subset || list.length >= 30) {
            const message = state.filterProblem || (state.subset ? 'Clear the report selection and choose explicit filters before saving.' : 'Delete a view to free one of the 30 slots.');
            toast(message, 'error');
        } else {
            openModal('view-create');
            document.getElementById('v4-name')?.focus();
        }
        return true;
    }
    if (action === 'view-confirm') {
        const name = document.getElementById('v4-name').value.trim();
        const warn = document.getElementById('view-alert');
        if (!name || name.length > 80 || list.some(x => x.name.toLowerCase() === name.toLowerCase())) {
            warn.textContent = 'Choose a unique name for this view.';
            return true;
        }
        if (state.filters.query && !document.getElementById('v4-query')?.checked) {
            warn.textContent = 'Confirm storage of the search text or clear the search before saving.';
            return true;
        }
        if (list.length >= 30) {
            warn.textContent = 'This account has reached 30 views.';
            return true;
        }
        const view = {
            id: 'view-' + envStamp(),
            owner: activeBookmarkOwner(state),
            name,
            sort: state.sort,
            filters: {...state.filters},
            includeQuery: !!state.filters.query,
            primary: false,
            favorite: document.getElementById('v4-favorite').checked
        };
        state.views.unshift(view);
        if (document.getElementById('v4-default').checked) setDefaultView(state, view);
        state.activeView = view.id;
        const stored = persist();
        closeModal();
        setHash();
        toast(stored ? 'Saved for this account.' : 'Saved for this session only.');
        return true;
    }
    if (!item) {
        closeModal();
        toast('This view is no longer available.', 'error');
        return true;
    }
    if (action === 'view-apply') {
        if (useView(state, item)) navigate('explorer');
        else toast('This view needs a different payload access setting.', 'error');
        return true;
    }
    if (action === 'view-delete') {
        openModal('view-delete', {id: item.id});
        return true;
    }
    if (action === 'view-confirm-delete') {
        state.views = state.views.filter(x => x.id !== item.id);
        if (state.activeView === item.id) state.activeView = null;
        state.modal = null;
    } else if (action === 'view-default') setDefaultView(state, item);
    else if (action === 'view-favorite') item.favorite = !item.favorite;
    const stored = persist();
    render();
    if (!stored) toast('Changes apply in this session only.');
    return true;
}

function businessContext(s, g) {
    if (s.settings.access === 'metadata' || !(g.businessReference || g.customer || g.guide)) return '';
    return `<div class="v4-business">${g.businessReference ? `<code>${h(g.businessReference)}</code>` : ''}<span>${h(g.customer || '')}</span>
        ${g.guide ? button('Guided scenario', 'guide-open', 'spark', 'text-btn', `data-id="${h(g.id)}"`) : ''}</div>`;
}

function renderEvents(s, ex) {
    if (s.settings.access === 'metadata' || ex?.payloadState === 'restricted') return '<div class="inline-notice">Event details are restricted for this account or preview.</div>';
    const events = ex?.events?.filter(e => Number.isFinite(e.offset) && e.offset >= 0).sort((a, b) => a.offset - b.offset) || [];
    if (!events.length) return '<div class="inline-notice">No timed events were recorded. Trace messages preserve the original line order.</div>';
    return `<div class="log-meta">Time from execution start · ${events.length} recorded events</div><ol class="v4-events">${events.map(e => `<li class="${['error', 'warn', 'debug'].includes(e.level) ? e.level : 'info'}"><time>+${h(e.offset)} ms</time><span>${h(e.level)}</span><div>${h(e.text)}</div></li>`).join('')}</ol>`;
}
