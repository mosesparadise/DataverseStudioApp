// The catalog is made solely of bundled lessons. Never search or summarize
// user-imported trace contents, account notes or saved views in this page.
const LIBRARY_NATIVE_NOTES = [
    'Inspect a pricing exception with two inferred caller links.',
    'Compare two valid caller candidates for one nested operation.',
    'Separate a follow-up job from synchronous account processing.',
    'Inspect a sparse capture without guessing at its parent.'
];

function libraryEnvironment(id) {
    const env = customerCatalog.find(e => e.id === id);
    return env ? env.name + ' · ' + env.subtitle : '';
}

function librarySelection(s) {
    // Labels and aggregate counts describe the public sample archive only.
    const samples = s.groups.filter(g => g.envId !== 'local-import' && ARCHIVE_POOLS.some(p => p.id === g.envId));
    const scope = s.libraryScope === 'current' && ARCHIVE_POOLS.some(p => p.id === s.envId) ? 'current' : 'all';
    const query = (s.libraryQuery || '').trim().toLowerCase().split(/\s+/).filter(Boolean);
    const matches = fields => {
        const search = fields.join(' ').toLowerCase();
        return query.every(token => search.includes(token));
    };
    const guides = samples.filter(g => {
        if (!g.guide || (scope === 'current' && g.envId !== s.envId)) return false;
        const fields = [g.guide.title, g.guide.tag, g.guide.lesson, g.flavour, libraryEnvironment(g.envId),
            g.title, g.workload, g.source, ...g.executions.map(e => e.name)];
        if (s.settings.access !== 'metadata') fields.push(g.businessReference, g.customer);
        return matches(fields);
    }).sort((a, b) => a.guide.order - b.guide.order);
    const native = contractCases.map((item, index) => ({title: item.title, lesson: LIBRARY_NATIVE_NOTES[index], index}))
        .filter(item => scope === 'all' && matches([item.title, item.lesson, 'Native sample JSON']));
    const incident = (scope === 'all' || s.envId === 'contoso-prod') &&
        matches(['Carrier incident · HTTP 429', 'contoso production throttling rate limit cluster']);
    return {samples, guides, native, incident, scope};
}

function renderLibrary(s) {
    const {samples, guides, native, incident, scope} = librarySelection(s);
    const count = value => value.toLocaleString('en-US');
    const all = samples.filter(g => g.guide);
    const current = libraryEnvironment(s.envId);
    const options = [['all', 'All sample environments']];
    if (current) options.push(['current', 'Current environment']);
    const ready = guides.length || native.length || incident;
    const route = button('Open Trace Explorer', 'nav', 'activity', 'secondary', 'data-route="explorer"');
    const recent = 'data-action="library-incident"';
    return `${pageHeading('LEARNING', 'Scenario library', 'Practice investigating synthetic traces. Each lesson opens a working example in Trace Explorer.', route)}
    <section class="lab-hero" aria-label="Synthetic sample archive">
        <div class="lab-intro">
            <span class="lab-kicker">${icon('spark', 14)} 14-DAY SAMPLE ARCHIVE</span>
            <h2>Follow a failure across three requests</h2>
            <p>Open the account update, trace the failed address check and compare it with an earlier successful run.</p>
            <button class="lab-start" data-action="library-investigate" data-id="${h(all.find(g => g.flavour === 'validation')?.id)}">Start with the account update ${icon('arrow', 15)}</button>
        </div>
        <div class="lab-flow" aria-hidden="true">
            <div>${icon('layers', 15)} Update account <small>Depth 1</small></div>
            <div>${icon('code', 15)} Enrich contact <small>Depth 2</small></div>
            <div>${icon('error', 15)} Validate address <small>HTTP 422</small></div>
        </div>
        <div class="lab-inventory">
            <span><b>${count(all.length)}</b> guided scenarios</span>
            <span><b>${count(samples.length)}</b> correlation groups</span>
            <span><b>${count(samples.reduce((n, g) => n + g.executions.length, 0))}</b> executions</span>
            <span><b>${ARCHIVE_POOLS.length}</b> environments</span>
        </div>
    </section>
    <div class="lab-toolbar">
        <label class="lab-search">${icon('search', 17)}<input type="search" id="library-query" value="${h(s.libraryQuery || '')}" autocomplete="off" aria-label="Search scenarios" placeholder="Search by scenario, plug-in or keyword…"></label>
        ${selectControl('library-scope', scope, options, 'Scenario environment scope')}
        ${scope !== 'all' || s.libraryQuery ? button('Clear', 'library-clear', 'close', 'text-btn') : ''}
    </div>
    <div class="lab-status" role="status">${guides.length} guided ${guides.length === 1 ? 'scenario' : 'scenarios'} ${scope === 'current' ? 'in ' + h(current) : 'across sample environments'}${s.settings.access === 'metadata' ? ' · Lessons use synthetic examples. Details remain subject to account access.' : ''}</div>
    ${guides.length ? `<div class="lab-grid">${guides.map(g => libraryCard(g)).join('')}</div>` : ''}
    ${incident ? `<div class="lab-cluster">
        <span class="lab-cluster-mark">${icon('activity', 22)}</span>
        <div><strong>Carrier incident · HTTP 429</strong>
        <p>Contoso Production · Explore the affected correlations together and drill into the carrier rate limit.</p></div>
        <button class="btn secondary" ${recent}>Explore incident ${icon('arrow', 14)}</button></div>` : ''}
    ${native.length ? `<section class="lab-native"><h2>Native trace examples</h2><p>Each example opens an isolated local JSON dataset. It replaces any previous file import.</p>
        <div>${native.map(item => `<button data-action="sample-file" aria-label="${h(item.title)}" data-index="${item.index}">${icon('database', 17)}
            <span><strong>${h(item.title)}</strong><small>${h(item.lesson)}</small></span>${icon('arrow', 15)}</button>`).join('')}</div></section>` : ''}
    ${ready ? '' : emptyState('No matching scenarios', 'Try a different keyword or search all sample environments.', 'library-clear', 'Show all scenarios')}
    `;
}

function libraryCard(g) {
    const info = g.guide;
    return `<article class="lab-card">
        <header><span>${String(info.order).padStart(2, '0')}</span><span>${h(info.tag)}</span></header>
        <h2>${h(info.title)}</h2>
        <p>${h(info.lesson)}</p>
        <div class="lab-details">
            <span>${icon('code', 14)} ${g.executions.length} ${g.executions.length === 1 ? 'execution' : 'executions'}</span>
            <span>${icon('layers', 13)} Depth ${g.maxDepth}</span>
            <span>${icon('clock', 13)} ${formatDuration(g.durationMs)}${g.hasAsync ? ' span' : ''}</span>
        </div>
        <footer><span>${h(libraryEnvironment(g.envId))}</span>
            <button aria-label="Investigate ${h(info.title)}" data-action="library-investigate" data-id="${h(g.id)}">Investigate ${icon('arrow', 14)}</button>
        </footer>
    </article>`;
}

function libraryInput(el) {
    if (el.id !== 'library-query') return false;
    state.libraryQuery = el.value;
    render({focusId: 'library-query'});
    return true;
}

function libraryChange(el) {
    if (el.id !== 'library-scope') return false;
    state.libraryScope = el.value;
    render();
    return true;
}

function libraryAction(action, target) {
    if (action === 'library-clear') {
        state.libraryQuery = '';
        state.libraryScope = 'all';
        render({focusId: 'library-query'});
        return true;
    }
    if (action === 'library-incident') {
        const showIncident = () => {
            const groups = incidentGroups(state.environmentGroups);
            if (!groups.length) {
                toast('The carrier incident requires trace text access. Choose a full-access demo account.', 'error');
                return;
            }
            exploreSubset(groups.map(g => g.id), 'Carrier incident · Rate limit failures');
        };
        if (state.envId === 'contoso-prod') showIncident();
        else goEnvironment('contoso-prod', showIncident);
        return true;
    }
    if (!['guide-open', 'library-investigate'].includes(action)) return false;
    const g = state.groups.find(group => group.id === target.dataset.id && group.envId !== 'local-import' && group.guide);
    if (!g) {
        toast('This sample is no longer available.', 'error');
        return true;
    }
    if (action === 'guide-open') {
        state.libraryQuery = g.guide.title;
        state.libraryScope = 'all';
        navigate('library');
    } else {
        const investigate = () => {
            openGroup(g.id, g.defaultExecution);
            if (state.envId !== g.envId || state.current?.id !== g.id) return;
            const tab = ['ambiguous', 'native', 'orphan'].includes(g.flavour) ? 'evidence' :
                g.flavour === 'retry' ? 'events' : 'logs';
            if (tab !== 'logs' && state.settings.access !== 'metadata') chooseExecution(g.defaultExecution, tab);
        };
        if (state.envId !== g.envId) goEnvironment(g.envId, investigate);
        else investigate();
    }
    return true;
}
