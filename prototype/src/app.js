const STORAGE_KEY = 'dataverse-studio-offline.v4';
const defaultSettings = {theme: 'light', infer: true, compact: false, access: 'full', preview: 'full'};
let stored = {};
try {
    stored = JSON.parse(localStorage.getItem(STORAGE_KEY) || '{}') || {};
} catch {
}
const settings = {...defaultSettings};
if (stored.settings?.theme === 'dark') settings.theme = 'dark';
if (stored.settings?.infer === false) settings.infer = false;
if (stored.settings?.compact === true) settings.compact = true;
if (stored.settings?.preview === 'metadata') settings.preview = 'metadata';

function restoreBookmarks(stored) {
    return Array.isArray(stored.saved) ? stored.saved.filter(x => x && typeof x.id === 'string' && typeof x.groupId === 'string' && typeof x.envId === 'string').slice(0, 200).map(x => ({
        id: x.id,
        owner: x.owner,
        rowId: x.rowId,
        groupId: x.groupId,
        envId: x.envId,
        correlationId: typeof x.correlationId === 'string' ? x.correlationId : null,
        title: String(x.title || 'Investigation').slice(0, 120),
        note: String(x.note || '').slice(0, 3000),
        updatedAt: Number.isFinite(Date.parse(x.updatedAt)) ? x.updatedAt : new Date().toISOString()
    })) : [];
}

const state = {
    route: 'explorer',
    groups: createDemoData(),
    environments: DEMO_ENVIRONMENTS.map(x => ({...x})),
    envId: 'contoso-prod',
    settings,
    saved: restoreBookmarks(stored),
    views: restoreViews(stored.views), activeView: null,
    compareId: null, compareBase: null, compareZoom: 1, changesOnly: false,
    scopeGeneration: 0,
    dataVersion: 0,
    execOrder: "start",
    filters: defaultFilters(),
    ticks: new Map(),
    subset: null,
    environmentGroups: [],
    showFilters: false,
    sort: 'recent',
    page: 0,
    filtered: [],
    selectedGroup: null,
    current: null,
    graph: null,
    selectedNode: null,
    currentNode: null,
    view: 'waterfall',
    detailTab: 'logs',
    zoom: 1,
    collapsed: new Set(),
    modal: null,
    logQuery: '',
    commandQuery: '',
    exportScope: 'selected',
    mobileNav: false,
    anchorMs: DEMO_NOW,
    importError: null,
    storageAvailable: true
};
const app = document.getElementById('app');
let liveToastTimers = [], previousFocus = null;

function persist() {
    try {
        const prior = JSON.parse(localStorage.getItem(STORAGE_KEY) || '{}') || {};
        const owner = activeBookmarkOwner(state);
        const combine = (current, other) => current.filter(x => x.owner === owner).concat(other.filter(x => x.owner !== owner));
        state.views = combine(state.views, restoreViews(prior.views));
        state.saved = combine(state.saved, restoreBookmarks(prior));
        localStorage.setItem(STORAGE_KEY, JSON.stringify({
            settings: state.settings,
            saved: state.saved,
            views: state.views
        }));
        return true;
    } catch {
        state.storageAvailable = false;
        return false;
    }
}

function limitedGroup(g, access) {
    if (access !== 'metadata') {
        if (!g.executions.some(e => e.payloadState === 'restricted')) return g;
        return {
            ...g,
            executions: g.executions.map(e => e.payloadState === 'restricted' ? {
                ...e,
                messageBlock: null, initiatingUser: null, initiatingUserId: null, businessReference: null, recordId: null, asyncJobId: null,
                exception: null, errorMessage: null, spans: [],
                events: []
            } : e)
        };
    }
    return {
        ...g,
        businessReference: null,
        reference: null,
        customer: null,
        guide: null,
        scenario: null,
        description: null,
        status: 'unknown',
        exceptionCount: 0,
        executions: g.executions.map(e => ({
            ...e,
            status: 'unknown', initiatingUser: null, initiatingUserId: null, businessReference: null, recordId: null, asyncJobId: null,
            exception: null,
            messageBlock: null,
            errorMessage: null,
            events: [],
            spans: [],
            payloadState: 'restricted'
        }))
    };
}

function recalculate() {
    const s = state;
    if (s.comparisonGeneration !== s.scopeGeneration) {
        s.comparisonGeneration = s.scopeGeneration;
        s.compareBase = s.compareId = null;
        s.changesOnly = false;
        s.compareQuery = '';
        s.compareZoom = 1;
    }
    s.settings.access = accountReadOnly(s) ? 'metadata' : s.settings.preview;
    if (!s.envId && !['settings', 'environments'].includes(s.route)) s.route = 'environments';
    const generation = [s.scopeGeneration, s.dataVersion, s.envId, s.settings.access].join('/');
    if (s.envVersion !== generation) {
        s.envVersion = generation;
        s.environmentGroups = s.groups.filter(g => g.envId === s.envId).map(g => limitedGroup(g, s.settings.access));
        s.index = new Map(s.environmentGroups.map(g => [g.id, g]));
        const localTimes = s.envId === 'local-import' ? s.environmentGroups.flatMap(g => g.executions.map(asTime)).filter(Number.isFinite) : [];
        s.anchorMs = localTimes.length ? Math.max(...localTimes) : DEMO_NOW + (s.ticks.get(s.envId) || 0) * 60000;
    }
    const version = JSON.stringify([generation, s.filters, s.sort, s.subset?.version]);
    if (s.searchVersion !== version) {
        s.searchVersion = version;
        s.filtered = filteredGroups(s, s.environmentGroups);
        s.filtered.sort((a, b) => s.sort === 'duration' ? (b.durationMs ?? -1) - (a.durationMs ?? -1) : s.sort === 'depth' ? b.maxDepth - a.maxDepth : (b.startMs ?? 0) - (a.startMs ?? 0));
    }
    s.page = Math.min(Math.max(0, s.page), Math.max(0, Math.ceil(s.filtered.length / 12) - 1));
    let anchor = s.filtered.find(g => g.id === s.selectedGroup);
    if (!anchor) {
        anchor = s.filtered[s.page * 12];
        s.selectedGroup = anchor?.id || null;
        s.selectedNode = null;
        s.collapsed.clear();
    }
    const result = s.index.get(s.selectedGroup) || null;
    if (result !== s.current || s.graphPolicy !== s.settings.infer || (!s.graph && result)) {
        s.current = result;
        s.graphPolicy = s.settings.infer;
        s.graph = result ? correlate(result, {infer: s.settings.infer}) : null;
    }
    if (s.graph && !s.graph.rows.some(r => r.id === s.selectedNode)) {
        const matched = anchor?.executions || s.current.executions;
        const first = matched.find(e => e.id === s.current.defaultExecution) || matched.filter(e => e.status === 'exception').sort((a, b) => (a.startMs + a.durationMs) - (b.startMs + b.durationMs))[0] || matched[0];
        s.selectedNode = first?.id;
        s.detailTab = 'logs';
    }
    s.currentNode = s.graph?.rows.find(r => r.id === s.selectedNode) || null;
}

function render({focusId = null, preserve = true} = {}) {
    const active = document.activeElement;
    const action = active?.closest?.('[data-action]');
    const oldModal = document.querySelector('.modal-body')?.scrollTop || 0;
    const focus = focusId || (preserve && active?.id ? active.id : null);
    let selection = null;
    if (preserve && active instanceof HTMLInputElement && ['text', 'search'].includes(active.type)) selection = [active.selectionStart, active.selectionEnd];
    const scrollY = window.scrollY, graphScroll = document.getElementById('graph-scroll');
    const graphTop = graphScroll?.scrollTop || 0, graphLeft = graphScroll?.scrollLeft || 0;
    const list = document.querySelector('.trace-list'), listTop = list?.scrollTop || 0,
        listLeft = list?.scrollLeft || 0;
    recalculate();
    document.documentElement.dataset.theme = state.settings.theme;
    document.body.classList.toggle('compact', state.settings.compact);
    document.body.classList.toggle('modal-open', !!state.modal);
    app.innerHTML = renderApp(state);
    const nextGraph = document.getElementById('graph-scroll');
    if (nextGraph) {
        nextGraph.scrollTop = graphTop;
        nextGraph.scrollLeft = graphLeft;
    }
    const nextList = document.querySelector('.trace-list');
    if (nextList) {
        nextList.scrollTop = listTop;
        nextList.scrollLeft = listLeft;
    }
    if (focus) {
        const el = document.getElementById(focus);
        if (el) {
            el.focus({preventScroll: true});
            if (selection && el.setSelectionRange) try {
                el.setSelectionRange(...selection);
            } catch {
            }
        }
    }
    if (preserve && oldModal && state.modal) document.querySelector('.modal-body')?.scrollTo(0, oldModal);
    if (preserve && action && !focus) {
        const candidates = [...app.querySelectorAll('[data-action]')];
        const equivalent = candidates.find(x => x.dataset.action === action.dataset.action && x.dataset.id === action.dataset.id && x.dataset.view === action.dataset.view && x.dataset.tab === action.dataset.tab && x.dataset.env === action.dataset.env);
        equivalent?.focus({preventScroll: true});
    }
    if (preserve) window.scrollTo({top: scrollY, behavior: 'instant'});
}

function toast(message, type = 'success') {
    const region = document.getElementById('toast-region');
    if (!region) return;
    const el = document.createElement('div');
    el.className = `toast ${type}`;
    el.innerHTML = icon(type === 'error' ? 'alert' : 'checkCircle', 18) + `<span>${escapeHtml(message)}</span>`;
    region.append(el);
    liveToastTimers.push(setTimeout(() => el.remove(), 5500));
}

function resetFilters() {
    state.activeView = null;
    state.filters = defaultFilters();
    if (state.envId === 'local-import') state.filters.window = 'all';
    state.page = 0;
    state.subset = null;
    state.showFilters = false;
    state.logQuery = '';
}

function setEnvironment(id) {
    Object.assign(state, {
        envId: id, detailTab: 'logs', view: 'waterfall', execOrder: 'start', sort: 'recent', zoom: 1, mobileNav: false,
        selectedGroup: null, selectedNode: null, modal: null, scopeGeneration: state.scopeGeneration + 1
    });
    state.collapsed.clear();
    state.compareId = state.compareBase = null;
    state.compareQuery = state.libraryQuery = '';
    state.libraryScope = 'all';
    state.commandQuery = '';
    resetFilters();
    applyDefaultView(state);
    navigate('explorer');
}

function navigate(route) {
    if (route === 'compare' && state.route !== 'compare') resetComparison(state);
    state.route = route;
    state.modal = null;
    state.mobileNav = false;
    render({preserve: false});
    setHash(true);
    window.scrollTo({top: 0, behavior: 'instant'});
}

// Keep searches and contributor IDs out of browser-persisted history entries.
const navigationCache = new Map();
let navigationScope = null;
let navigationSequence = 0;

function setHash(push = false) {
    const params = new URLSearchParams();
    if (state.envId) params.set('env', state.envId);
    if (state.route === 'explorer' && state.current) {
        if (state.current.correlationId) params.set('correlation', state.current.correlationId);
        if (state.selectedNode) params.set('execution', state.selectedNode);
        if (state.view !== 'waterfall') params.set('view', state.view);
        if (state.detailTab !== 'logs') params.set('detail', state.detailTab);
    }
    const hash = '#/' + state.route + (params.size ? '?' + params : '');
    if (navigationScope !== state.scopeGeneration) {
        navigationCache.clear();
        navigationScope = state.scopeGeneration;
    }
    const newPage = push && hash !== location.hash;
    const key = !newPage && navigationCache.has(history.state?.key) ? history.state.key : envSession.book.epoch + '-' + Date.now() + '-' + (++navigationSequence);
    navigationCache.set(key, {
        version: state.scopeGeneration,
        page: state.page,
        filters: {...state.filters},
        sort: state.sort,
        subset: state.subset, activeView: state.activeView
    });
    if (navigationCache.size > 100) navigationCache.delete(navigationCache.keys().next().value);
    try {
        history[newPage ? 'pushState' : 'replaceState']({key}, '', hash);
    } catch {
        if (location.hash !== hash) location.hash = hash;
    }
}

function readHash() {
    const [path, search = ''] = location.hash.replace(/^#\/?/, '').split('?'), params = new URLSearchParams(search);
    const env = params.get('env'), corr = params.get('correlation'), row = params.get('execution'),
        prev = navigationCache.get(history.state?.key);
    const route = NAV_ITEMS.some(x => x[0] === path) ? path : 'explorer';

    function show() {
        state.modal = null;
        state.route = route;
        state.collapsed.clear();
        state.logQuery = '';
        if (prev && prev.version === state.scopeGeneration && env === state.envId && prev.filters) {
            state.filters = {...prev.filters};
            state.activeView = prev.activeView;
            state.page = prev.page;
            state.sort = prev.sort;
            state.subset = prev.subset;
        }
        if (route === 'explorer' && (corr || row)) {
            const found = state.groups.find(g => g.envId === state.envId && (corr ? g.correlationId === corr : g.executions.some(e => e.id === row)));
            if (!found || (row && !resolvesSelection(found, row))) {
                state.selectedGroup = state.selectedNode = null;
                state.route = 'investigations';
                render();
                toast('This record is unavailable in the current dataset.', 'error');
                return;
            }
            state.selectedGroup = found.id;
            state.selectedNode = row;
            state.view = ['tree', 'executions'].includes(params.get('view')) ? params.get('view') : 'waterfall';
            state.detailTab = ['exception', 'evidence', 'context', 'overview', 'events'].includes(params.get('detail')) ? params.get('detail') : 'logs';
            recalculate();
            if (state.selectedGroup !== found.id) {
                resetFilters();
                state.filters.window = 'all';
                state.selectedGroup = found.id;
                state.selectedNode = row;
                state.detailTab = params.get('detail') || 'logs';
                recalculate();
            }
            state.page = Math.max(0, Math.floor(state.filtered.findIndex(g => g.id === found.id) / 12));
        }
        render({preserve: false});
        setHash();
    }

    if (env && env !== state.envId) {
        state.route = 'environments';
        state.modal = null;
        render({preserve: false});
        goEnvironment(env, show);
        return;
    }
    show();
}

function resolvesSelection(group, rowId) {
    const visible = limitedGroup(group, accountReadOnly(state) ? 'metadata' : state.settings.preview);
    return correlate(visible, {infer:state.settings.infer}).rows.some(r => r.id === rowId);
}

function openGroup(id, rowId = null) {
    const g = state.groups.find(g => g.id === id);
    if (!g) {
        toast('This dataset is unavailable. Re-import the matching file.', 'error');
        return;
    }
    if (g.envId !== state.envId) {
        goEnvironment(g.envId, () => openGroup(id, rowId));
        return;
    }
    if (rowId && !resolvesSelection(g, rowId)) {
        state.selectedGroup = state.selectedNode = null;
        navigate('investigations');
        toast('The selected execution is no longer available in this workspace.', 'error');
        return;
    }
    resetFilters();
    state.filters.window = 'all';
    state.selectedGroup = id;
    state.selectedNode = rowId;
    state.collapsed.clear();
    state.zoom = 1;
    state.view = 'waterfall';
    state.detailTab = 'logs';
    recalculate();
    state.page = Math.max(0, Math.floor(state.filtered.findIndex(x => x.id === id) / 12));
    navigate('explorer');
    revealSelection();
}

let subsetSequence = 0;

function exploreSubset(groupIds, title, selectedExecutionId = null, matchingRowIds = null) {
    resetFilters();
    state.filters.window = 'all';
    state.subset = {
        ids: new Set(groupIds),
        title,
        rows: matchingRowIds ? new Set(matchingRowIds) : null,
        version: ++subsetSequence
    };
    state.selectedGroup = selectedExecutionId ? state.environmentGroups.find(g => state.subset.ids.has(g.id) && g.executions.some(e => e.id === selectedExecutionId))?.id : null;
    state.selectedNode = selectedExecutionId;
    state.collapsed.clear();
    state.zoom = 1;
    recalculate();
    state.page = Math.max(0, Math.floor(state.filtered.findIndex(g => g.id === state.selectedGroup) / 12));
    navigate('explorer');
    revealSelection();
}

function revealSelection() {
    const card = document.querySelector('.trace-card.selected'), list = document.querySelector('.trace-list');
    if (card && list) {
        list.scrollTop += card.getBoundingClientRect().top - list.getBoundingClientRect().top;
        list.scrollLeft += card.getBoundingClientRect().left - list.getBoundingClientRect().left;
    }
}

function selectGroup(id) {
    state.selectedGroup = id;
    state.selectedNode = null;
    state.collapsed.clear();
    state.logQuery = '';
    state.zoom = 1;
    render();
    setHash(true);
    document.getElementById('graph-scroll')?.scrollTo(0, 0);
    if (innerWidth < 800) document.querySelector('.investigation-header')?.focus();
}

function filterChange() {
    state.activeView = null;
    state.page = 0;
    state.selectedGroup = null;
    state.selectedNode = null;
    state.logQuery = '';
    state.collapsed.clear();
    render();
    setHash();
    document.querySelector('.trace-list')?.scrollTo(0, 0);
}

function refreshSamples() {
    if (state.envId === 'local-import') {
        render();
        toast('Local results re-evaluated. Import again to update the source.');
        return;
    }
    const env = envCatalogEntry(state.envId);
    if (!env) return;
    if (state.subset) {
        resetFilters();
        toast('The previous report selection was cleared. Open Analytics to refresh its contributors.');
    }
    const tick = (state.ticks.get(env.id) || 0) + 1;
    state.ticks.set(env.id, tick);
    const groups = nextDemoBatch(env.id, tick);
    state.groups.unshift(...groups);
    state.dataVersion++;
    try {
        localStorage.setItem(STORAGE_KEY + '.ticks', JSON.stringify(Object.fromEntries(state.ticks)));
    } catch {
    }
    recalculate();
    state.page = Math.max(0, Math.floor(state.filtered.findIndex(g => g.id === state.selectedGroup) / 12));
    render();
    setHash();
    revealSelection();
    toast('Advanced the sample clock one minute · ' + groups.length + ' new operations.');
}

document.addEventListener('click', event => {
    const target = event.target.closest('[data-action]');
    if (!target || target.disabled) return;
    const action = target.dataset.action;
    if (action === 'backdrop-close' && event.target !== target) return;
    event.preventDefault();
    if (environmentAction(action, target) || libraryAction(action, target) || analyticsAction(action, target) ||
        viewAction(action, target) || compareAction(action, target)) return;
    switch (action) {
        case 'nav':
            navigate(target.dataset.route);
            break;
        case 'nav-explorer':
            navigate('explorer');
            break;
        case 'select-group':
            selectGroup(target.dataset.id);
            break;
        case 'open-group':
            openGroup(target.dataset.id);
            break;
        case 'select-node':
            chooseExecution(target.dataset.id);
            break;
        case 'follow-link':
            chooseExecution(target.dataset.id, 'evidence');
            break;
        case 'back-list':
            document.querySelector('.trace-card.selected')?.focus();
            break;
        case 'collapse':
            state.collapsed.has(target.dataset.id) ? state.collapsed.delete(target.dataset.id) : state.collapsed.add(target.dataset.id);
            render();
            break;
        case 'expand-all':
            state.collapsed.clear();
            render();
            break;
        case 'graph-view':
            state.view = target.dataset.view;
            state.collapsed.clear();
            state.zoom = 1;
            if (state.view === 'executions' && state.currentNode.kind !== 'execution') {
                state.selectedNode = state.currentNode.executionId || state.currentNode.executions?.[0].id;
                state.detailTab = 'logs';
            }
            render();
            setHash();
            break;
        case 'detail-tab':
            state.detailTab = target.dataset.tab;
            render();
            setHash();
            break;
        case 'zoom-in':
            state.zoom = Math.min(4, state.zoom * 2);
            render();
            break;
        case 'zoom-out':
            state.zoom = Math.max(1, state.zoom / 2);
            render();
            break;
        case 'focus-error':
            changeError(0);
            break;
        case 'prev-error':
            changeError(-1);
            break;
        case 'next-error':
            changeError(1);
            break;
        case 'show-evidence': {
            const op = state.graph.operations.find(x => x.evidence === 'unresolved' || x.evidence === 'inferred');
            if (op) chooseExecution(op.id, 'evidence');
            break;
        }
        case 'evidence-help':
            openModal('evidence');
            break;
        case 'copy-correlation':
            copyText(state.current?.correlationId);
            break;
        case 'copy-link':
            setHash();
            copyText(location.href);
            break;
        case 'copy-detail':
            copyDetails();
            break;
        case 'toggle-filters':
            state.showFilters = !state.showFilters;
            render();
            break;
        case 'clear-search':
            state.filters.query = '';
            filterChange();
            document.getElementById('trace-search')?.focus();
            break;
        case 'clear-filters':
            resetFilters();
            filterChange();
            break;
        case 'next-page':
        case 'prev-page':
            state.page += action === 'prev-page' ? -1 : 1;
            state.selectedGroup = null;
            state.collapsed.clear();
            render();
            setHash(true);
            document.querySelector('.trace-list')?.scrollTo(0, 0);
            break;
        case 'refresh':
            refreshSamples();
            break;
        case 'save':
            if (state.current) openModal('save');
            break;
        case 'confirm-save':
            saveInvestigation();
            break;
        case 'delete-saved':
            if (visibleSaved(state).some(x => x.id === target.dataset.id)) openModal('remove-note', {id: target.dataset.id});
            break;
        case 'confirm-remove':
            if (!visibleSaved(state).some(x => x.id === state.modal.id)) {closeModal(); break;}
            state.saved = state.saved.filter(x => !(x.owner === activeBookmarkOwner(state) && x.id === state.modal.id));
            persist();
            closeModal();
            toast('Removed the saved investigation.');
            break;
        case 'open-saved': {
            const item = visibleSaved(state).find(x => x.id === target.dataset.id);
            if (item) openGroup(item.groupId, item.rowId);
            break;
        }
        case 'export':
            if (!state.envId) {
                toast('Open an environment to export.', 'error');
                break;
            }
            state.exportScope = state.route === 'explorer' && state.current ? 'selected' : 'filtered';
            openModal('export');
            break;
        case 'safe-summary':
            if (getExportGroups().length) openModal('safe-summary'); else toast('There are no records in the selected scope.', 'error');
            break;
        case 'download-safe':
            download('studio-summary.json', JSON.stringify(sanitizedSummary(getExportGroups()), null, 2), 'application/json');
            closeModal();
            toast('Sanitized summary downloaded.');
            break;
        case 'samples':
            navigate('library');
            break;
        case 'sample-file': {
            const item = contractCases[+target.dataset.index];
            openDataset(parseImport(JSON.stringify(item.rows)), item.title);
            break;
        }
        case 'incident': {
            const groups = incidentGroups(state.environmentGroups);
            exploreSubset(groups.map(g => g.id), 'Carrier incident · Rate limit failures');
            break;
        }
        case 'download-json':
            exportFile('json');
            break;
        case 'download-csv':
            exportFile('csv');
            break;
        case 'import':
            openModal('import');
            break;
        case 'choose-file':
            document.getElementById('file-input')?.click();
            break;
        case 'help':
            openModal('help');
            break;
        case 'connection-guide':
            openModal('connection');
            break;
        case 'command':
            state.modal?.type === 'command' ? closeModal() : openModal('command');
            break;
        case 'theme':
            state.settings.theme = state.settings.theme === 'light' ? 'dark' : 'light';
            state.modal = null;
            persist();
            render();
            break;
        case 'mobile-nav':
            state.mobileNav = !state.mobileNav;
            render();
            break;
        case 'close-modal':
        case 'backdrop-close':
            closeModal();
            break;
        case 'reset-confirm':
            openModal('reset');
            break;
        case 'confirm-reset': {
            try {
                localStorage.removeItem(STORAGE_KEY);
                localStorage.removeItem(STORAGE_KEY + '.ticks');
            } catch {
            }
            state.settings = {...defaultSettings};
            state.saved = [];
            state.views = [];
            state.importInfo = state.importId = null;
            state.dataVersion++;
            state.groups = createDemoData();
            state.ticks.clear();
            resetEnvironments();
            setEnvironment('contoso-prod');
            toast('Sample workspace restored.');
            break;
        }
    }
});
document.addEventListener('input', event => {
    const el = event.target;
    if (envInput(el) || libraryInput(el) || compareInput(el)) return;
    const fields = {
        'trace-search': 'query',
        'depth-filter': 'minDepth',
        'max-depth-filter': 'maxDepth',
        'duration-filter': 'minDuration',
        'step-filter': 'step'
    };
    if (fields[el.id]) {
        state.filters[fields[el.id]] = el.value;
        filterChange();
    }
    if (el.id === 'log-search') {
        state.logQuery = el.value;
        render();
    }
    if (el.id === 'command-input') {
        state.commandQuery = el.value;
        render();
    }
});
document.addEventListener('change', event => {
    const el = event.target;
    if (envChange(el) || libraryChange(el) || compareChange(el)) return;
    const fields = {
        'coverage-filter': 'coverage',
        'version-filter': 'version',
        'time-filter': 'window',
        'status-filter': 'status',
        'mode-filter': 'mode',
        'message-filter': 'message',
        'source-filter': 'source',
        'lookup-filter': 'lookup',
        'entity-filter': 'entity',
        'range-from': 'from',
        'range-to': 'to'
    };
    if (fields[el.id]) {
        state.filters[fields[el.id]] = el.value;
        if (el.id === 'time-filter' && el.value === 'custom' && !state.filters.from) {
            state.filters.from = new Date(state.anchorMs - 3600000).toISOString().slice(0, 16);
            state.filters.to = new Date(state.anchorMs).toISOString().slice(0, 16);
        }
        filterChange();
        return;
    }
    switch (el.id) {
        case 'exec-order':
            state.execOrder = el.value;
            render();
            break;
        case 'environment-select': {
            const destination = el.value;
            el.value = state.envId;
            if (destination === 'add') beginEnvironment(); else if (destination === 'manage') navigate('environments'); else goEnvironment(destination);
            break;
        }
        case 'sort-select':
            state.sort = el.value;
            filterChange();
            break;
        case 'file-input':
            importFile(el.files?.[0]);
            break;
        case 'export-scope':
            state.exportScope = el.value;
            break;
        case 'theme-select':
            state.settings.theme = el.value;
            persist();
            render();
            break;
        case 'inference-setting':
            state.settings.infer = el.checked;
            persist();
            render();
            break;
        case 'compact-setting':
            state.settings.compact = el.checked;
            persist();
            render();
            break;
        case 'access-select':
            if (accountReadOnly(state)) return;
            state.settings.preview = el.value;
            persist();
            resetFilters();
            state.selectedGroup = null;
            state.selectedNode = null;
            state.scopeGeneration++;
            render();
            setHash();
            break;
    }
});
document.addEventListener('keydown', event => {
    const editable = ['INPUT', 'TEXTAREA', 'SELECT'].includes(event.target.tagName) || event.target.isContentEditable;
    if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        state.modal?.type === 'command' ? closeModal() : openModal('command');
        return;
    }
    if (event.key === 'Escape') {
        if (state.modal) closeModal(); else if (state.mobileNav) {
            state.mobileNav = false;
            render();
        }
        return;
    }
    if (event.key === '/' && !editable && !state.modal) {
        event.preventDefault();
        if (state.route !== 'explorer') navigate('explorer');
        document.getElementById('trace-search')?.focus();
        return;
    }
    if (event.key === 'Enter' && state.modal?.type === 'command' && event.target.id === 'command-input') {
        event.preventDefault();
        document.querySelector('.command-item')?.click();
        return;
    }
    if (event.key === 'Tab' && state.modal) {
        const controls = [...document.querySelectorAll('.modal button:not(:disabled), .modal input:not([hidden]), .modal select, .modal textarea, .modal a[href]')].filter(x => x.offsetParent !== null);
        if (!controls.length) return;
        const first = controls[0], last = controls.at(-1);
        if (event.shiftKey && document.activeElement === first) {
            event.preventDefault();
            last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
            event.preventDefault();
            first.focus();
        }
    }
});

function restoreTicks() {
    let storedTicks = {};
    try {
        storedTicks = JSON.parse(localStorage.getItem(STORAGE_KEY + '.ticks') || '{}');
    } catch {
    }
    for (const e of customerCatalog) {
        const count = Math.min(1000, Math.max(0, Math.trunc(Number(storedTicks?.[e.id]) || 0)));
        for (let i = 1; i <= count; i++) state.groups.unshift(...nextDemoBatch(e.id, i));
        state.ticks.set(e.id, count);
    }
}

restoreTicks();
initializeEnvironments();
applyDefaultView(state);
window.addEventListener('storage', event => {
    if (event.key !== STORAGE_KEY) return;
    try {
        const incoming = JSON.parse(event.newValue || '{}');
        state.views = restoreViews(incoming.views);
        state.saved = restoreBookmarks(incoming);
        if (!state.modal && ['views', 'investigations'].includes(state.route)) render();
    } catch {
    }
});
window.addEventListener('popstate', readHash);
window.addEventListener('hashchange', () => {
    if (location.hash === '#main-content') {
        document.getElementById('main-content')?.focus();
    }
});
readHash();
