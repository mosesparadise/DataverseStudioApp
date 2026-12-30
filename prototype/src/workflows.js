function renderInvestigations(s) {
    return `${pageHeading('WORKSPACE', 'Saved investigations', 'Reopen a bookmarked execution or update your handoff notes.', button('Explore traces', 'nav', 'arrow', 'primary', 'data-route="explorer"'))}<div class="coverage-banner">${icon('bookmark', 17)}<div><strong>Saved in this browser · current account and environment</strong><span>Bookmarks and your notes persist locally. Trace payloads do not. Imported datasets must be re-imported after a reload.</span></div></div>${visibleSaved(s).length ? `<div class="saved-grid">${visibleSaved(s).map(item => {
        const g = s.environmentGroups.find(g => g.id === item.groupId);
        return `<article class="saved-card"><div class="saved-card-header"><span class="saved-folder">${icon('bookmark', 20)}</span><span class="subtle-badge">${g ? 'Available' : 'Dataset not loaded'}</span>${iconButton('trash', 'delete-saved', 'Delete saved investigation', `data-id="${h(item.id)}"`)}</div><h2>${h(item.title)}</h2><p>${h(item.note || 'No investigation notes yet.')}</p><div class="saved-meta"><span>${h(s.environments.filter(e => e.id === item.envId).map(x => x.name + ' · ' + x.subtitle).join('') || 'Local import')}</span><code>${h(shortId(item.correlationId))}</code></div><div class="saved-card-footer"><small>Saved ${new Date(item.updatedAt).toLocaleDateString('en-GB')}</small>${button(g ? 'Open investigation' : 'Import dataset', g ? 'open-saved' : 'import', 'arrow', 'text-btn', `data-id="${h(item.id)}"`)}</div></article>`;
    }).join('')}</div>` : emptyState('A place for your investigations', 'Open a trace and use the bookmark button to save its correlation group and your notes.', 'nav-explorer', 'Explore traces', 'bookmark')}`;
}

function toggle(id, on, label, description) {
    return `<div class="setting-row"><div><label for="${id}">${label}</label><p>${description}</p></div><label class="switch"><input id="${id}" type="checkbox" ${on ? 'checked' : ''}><span></span></label></div>`;
}

function renderSettings(s) {
    return `${pageHeading('WORKSPACE', 'Studio settings', 'Make this workspace yours. All preferences stay in this browser.')}<div class="settings-layout"><section class="surface settings-section"><div class="section-title"><div><h2>Appearance & exploration</h2><p>Preferences for this prototype</p></div>${icon('settings', 20)}</div><div class="setting-row"><div><label for="theme-select">Colour theme</label><p>Choose a light or dark workspace.</p></div>${selectControl('theme-select', s.settings.theme, [['light', 'Light'], ['dark', 'Dark']], 'Colour theme')}</div>${toggle('inference-setting', s.settings.infer, 'Conservative native inference', 'Show a dashed inferred link only when a unique timing/depth candidate exists.')}${toggle('compact-setting', s.settings.compact, 'Compact execution rows', 'Fit more executions in the waterfall without hiding evidence.')}<div class="setting-row"><div><label for="access-select">Payload access preview</label><p>${accountReadOnly(s) ? 'Your active account is limited to metadata. Switch accounts to view trace text.' : 'Preview how traces appear with restricted access.'}</p></div>${selectControl('access-select', s.settings.access, [['full', 'Full sample text'], ['metadata', 'Metadata only']], 'Payload access preview', accountReadOnly(s) ? 'disabled' : '')}</div></section><section class="surface settings-section"><div class="section-title"><div><h2>Local data & privacy</h2><p>No outbound requests are made by the application</p></div>${icon('shield', 20)}</div><div class="setting-row"><div><strong>Imported logs</strong><p>Kept in memory only. Reloading the app removes them.</p></div><span class="subtle-badge">${s.groups.filter(g => g.envId === 'local-import').reduce((n, g) => n + g.executions.length, 0)} records</span></div><div class="setting-row"><div><strong>Bookmarks & notes</strong><p>Stored locally. Avoid including sensitive information in notes.</p></div><span class="subtle-badge">${visibleSaved(s).length} saved</span></div><div class="setting-row"><div><strong>Reset workspace</strong><p>Remove preferences, imported logs, saved views and investigations.</p></div>${button('Reset local data', 'reset-confirm', 'trash', 'danger-outline')}</div></section><aside class="settings-aside"><span class="aside-icon">${icon('code', 24)}</span><h3>Explore the demo</h3><p>The sample clock starts at 10:42 UTC. Refresh adds three correlated operations and advances the active sample clock by one minute.</p><button data-action="samples">Browse the scenario library ${icon('arrow', 14)}</button><hr><h4>Prototype boundaries</h4><p>No live authentication, remote collection, shared storage, or production access control. Nothing here modifies Dataverse.</p></aside></div>`;
}

function renderModal(s) {
    const m = s.modal;
    let title = '', body = '', footer = '', width = '';
    const environmentDialog = environmentModal(s, m);
    if (m.type === 'remove-note') {
        title = 'Remove saved investigation?';
        body = '<p>This deletes this bookmark and its notes from this browser. The source trace is unchanged.</p>';
        footer = button('Cancel', 'close-modal', '', 'secondary') + button('Remove', 'confirm-remove', 'trash', 'danger-outline');
        return `<div class="modal-backdrop" data-action="backdrop-close"><section class="modal" role="dialog" aria-modal="true" aria-labelledby="modal-title"><div class="modal-header"><h2 id="modal-title">${title}</h2>${iconButton('close', 'close-modal', 'Close dialog')}</div><div class="modal-body">${body}</div><div class="modal-footer">${footer}</div></section></div>`;
    }
    if (environmentDialog) ({title, body, footer, width} = environmentDialog);
    else if (m.type.startsWith('view-')) ({title, body, footer, width} = viewDialog(s, m));
    else if (m.type === 'safe-summary') {
        const groups = getExportGroups(), summary = sanitizedSummary(groups);
        title = 'Preview sanitized summary';
        body = `<p class="single-note">${groups.length} investigations · ${groups.reduce((n, g) => n + g.executions.length, 0)} executions. Excludes text, GUIDs, names, absolute timestamps and account information.</p><pre class="summary-preview">${h(JSON.stringify(summary, null, 2).slice(0, 3000))}</pre><small>Preview shows up to 3,000 characters.</small>`;
        footer = button('Cancel', 'close-modal', '', 'secondary') + button('Download summary', 'download-safe', 'download', 'primary');
    } else if (m.type === 'help') {
        title = 'Welcome to Dataverse Studio';
        body = `<div class="modal-hero">${brand()}<div><h3>Follow the evidence.</h3><p>A working, local-first Trace Explorer prototype.</p></div></div><div class="help-grid"><div><h4>Start an investigation</h4><p>Choose a correlation group. Click any operation, plug-in, or dependency to inspect its context and evidence.</p></div><div><h4>Try different scenarios</h4><p>Open the Scenario library for nested exceptions, asynchronous work, missing evidence and overlapping calls.</p></div><div><h4>Bring your own logs</h4><p>Import a Dataverse OData JSON response. Trace bodies stay in memory and never leave this browser.</p></div><div><h4>Keep the context</h4><p>Save notes, copy deep links, and export JSON or CSV. A bookmark does not persist imported payloads.</p></div></div><div class="shortcut-row"><span><kbd>/</kbd> Search traces</span><span><kbd>⌘ / Ctrl K</kbd> Quick find</span><span><kbd>Esc</kbd> Close dialog</span></div><div class="inline-notice">All bundled organisations, plug-ins, events, and identifiers are synthetic. Completion refers to an execution scope, not transaction commit.</div>`;
        footer = button('Start exploring', 'close-modal', 'arrow', 'primary');
    } else if (m.type === 'export') {
        title = 'Export diagnostics';
        footer = button('Preview sanitized summary', 'safe-summary', 'shield', 'primary');
        const count = s.current?.executions.length || 0;
        body = `<p class="modal-description">Create a local diagnostic file. Raw JSON may contain sensitive trace text. For sharing, preview the sanitized summary below.</p><label class="form-label" for="export-scope">Scope</label>${selectControl('export-scope', s.exportScope || 'selected', [['selected', `Selected correlation group (${count} ${count === 1 ? 'execution' : 'executions'})`], ['filtered', `Current explorer results (${s.filtered.length} ${s.filtered.length === 1 ? 'group' : 'groups'})`], ['environment', 'All records in this environment']], 'Export scope')}<div class="export-options"><button data-action="download-json" aria-label="Download JSON investigation"><span class="export-icon">${icon('code', 22)}</span><strong>JSON investigation</strong><p>Native record fields, coverage, and correlation evidence.</p><span>Download .json ${icon('download', 14)}</span></button><button data-action="download-csv" aria-label="Download CSV execution summary"><span class="export-icon">${icon('list', 22)}</span><strong>CSV execution summary</strong><p>Metadata only. Formula-safe cells without trace bodies.</p><span>Download .csv ${icon('download', 14)}</span></button></div><div class="inline-notice">Secure configuration and profile data are never imported or exported. The metadata-only preview excludes trace and exception text.</div>`;
    } else if (m.type === 'import') {
        title = 'Explore your trace logs';
        body = `<p class="modal-description">Import an exported Dataverse trace-log response. The entire dataset is processed locally, with no sign-in or upload to a server.</p><button class="drop-zone" data-action="choose-file">${icon('upload', 30)}<strong>Choose a JSON file</strong><span>OData response, record array, or Studio JSON export</span><small>Up to 32 MB · 20,000 records · local memory only</small></button><div class="import-instructions"><h4>Supported Dataverse fields</h4><code>plugintracelogid · correlationid · requestid · typename<br>messagename · primaryentity · depth · mode<br>performanceexecutionstarttime · performanceexecutionduration<br>messageblock · exceptiondetails</code></div><div class="inline-notice">Null trace text is shown as unavailable, not empty. Native imports do not invent parent IDs, pipeline stages, or successful outcomes. You can try a native sample without a file.</div>${button('Choose sample data', 'samples', 'database', 'text-btn')}${s.importError ? `<div class="error-message" role="alert">${h(s.importError)}</div>` : ''}`;
    } else if (m.type === 'save') {
        const existing = visibleSaved(s).find(x => x.groupId === s.current?.id);
        title = existing ? 'Edit investigation' : 'Save investigation';
        body = `<p class="modal-description">Save a bookmark and your notes in this browser. Trace payloads are not persisted.</p><label class="form-label" for="save-title">Investigation title</label><input class="form-input" id="save-title" maxlength="120" value="${h(existing?.title || s.current?.title || 'Investigation')}"><label class="form-label" for="save-note">Notes</label><textarea id="save-note" rows="5" maxlength="3000" placeholder="What did you observe? What should someone check next?">${h(existing?.note || '')}</textarea><div class="save-correlation">${icon('link', 14)}<code>${h(s.current?.correlationId || 'Unresolved correlation')}</code></div>`;
        footer = button('Cancel', 'close-modal', '', 'secondary') + button('Save investigation', 'confirm-save', 'bookmark', 'primary');
    } else if (m.type === 'evidence') {
        title = 'Relationship evidence';
        body = `<p class="modal-description">A correlation group is not automatically a complete transaction. Studio separates known structure from inferred relationships.</p><div class="evidence-explainer">${[['explicit', 'Captured parent execution or dependency identity. Shown as a solid relationship.'], ['inferred', 'A unique previous-depth synchronous execution contains the child interval. Shown as a dashed relationship; it remains a hypothesis.'], ['unresolved', 'The parent is absent, timing is missing, or multiple candidates fit. No arbitrary parent is chosen.'], ['root', 'A top-level observed operation. The absence of a caller is not proof that there was no caller.']].map(([type, text]) => `<div>${evidenceBadge(type)}<p>${text}</p></div>`).join('')}</div><div class="inline-notice">Request IDs group sibling executions. Depth alone never turns those siblings into a parent-child chain. Observed duration is the outer interval, not a sum of nested plug-in times.</div>`;
    } else if (m.type === 'reset') {
        title = 'Reset this workspace?';
        body = '<p class="modal-description">This removes saved investigations, notes, views, imported datasets, and preferences from this browser. The synthetic demo will be restored.</p>';
        footer = button('Cancel', 'close-modal', '', 'secondary') + button('Reset workspace', 'confirm-reset', 'trash', 'danger');
    } else if (m.type === 'command') {
        title = 'Quick find';
        body = `<div class="command-search">${icon('search', 20)}<input id="command-input" placeholder="Search pages, actions, or a correlation ID…" autocomplete="off" value="${h(s.commandQuery)}" aria-label="Search commands"></div><div class="command-results">${renderCommands(s)}</div><div class="shortcut-row"><span><kbd>Enter</kbd> Open first match</span><span><kbd>Esc</kbd> Close</span></div>`;
        width = 'command-modal';
    }
    return `<div class="modal-backdrop" data-action="backdrop-close"><section class="modal ${width}" role="dialog" aria-modal="true" aria-labelledby="modal-title"><div class="modal-header"><h2 id="modal-title">${title}</h2>${iconButton('close', 'close-modal', 'Close dialog')}</div><div class="modal-body">${body}</div>${footer ? `<div class="modal-footer">${footer}</div>` : ''}</section></div>`;
}

function commandEntries(s) {
    const items = [...NAV_ITEMS.map(([route, i, label]) => ({
        label,
        description: 'Go to page',
        icon: i,
        action: 'nav',
        extra: `data-route="${route}"`
    })), {
        label: 'Sample cases',
        description: 'Try common investigation scenarios',
        icon: 'activity',
        action: 'samples',
        extra: ''
    }, {
        label: 'Import Dataverse logs',
        description: 'Read JSON locally',
        icon: 'upload',
        action: 'import',
        extra: ''
    }, {
        label: 'Export investigation',
        description: 'Download JSON or CSV',
        icon: 'download',
        action: 'export',
        extra: ''
    }, {
        label: 'Switch colour theme',
        description: 'Light / dark',
        icon: 'moon',
        action: 'theme',
        extra: ''
    }, ...s.environmentGroups.map(g => ({
        label: g.title,
        description: `${shortId(g.correlationId)} · ${g.scenario || 'Trace'}`,
        search: [g.correlationId, g.businessReference, g.customer, ...g.executions.map(e => e.name)].join(' '),
        icon: 'activity',
        action: 'open-group',
        extra: `data-id="${h(g.id)}"`
    }))];
    const q = s.commandQuery.toLowerCase();
    return items.filter(x => `${x.label} ${x.description} ${x.search || ''}`.toLowerCase().includes(q)).slice(0, 9);
}

function renderCommands(s) {
    return commandEntries(s).map(x => `<button class="command-item" data-action="${x.action}" ${x.extra}>${icon(x.icon, 18)}<span><strong>${h(x.label)}</strong><small>${h(x.description)}</small></span>${icon('arrow', 14)}</button>`).join('') || '<p class="inline-notice">No matching commands or loaded traces.</p>';
}

function openModal(type, extra = {}) {
    previousFocus = document.activeElement?.dataset?.action || null;
    state.modal = {type, ...extra};
    state.importError = null;
    if (type === 'command') state.commandQuery = '';
    render({preserve: false});
    const initial = type === 'command' ? 'command-input' : type === 'save' ? 'save-title' : null;
    requestAnimationFrame(() => {
        if (initial) document.getElementById(initial)?.focus(); else document.querySelector('.modal-header .icon-btn')?.focus();
    });
}

function closeModal() {
    state.modal = null;
    render();
    if (previousFocus) document.querySelector(`[data-action="${previousFocus}"]`)?.focus({preventScroll: true});
}

async function copyText(text) {
    if (text === null || text === undefined || text === '') {
        toast('No readable text is available to copy.', 'error');
        return;
    }
    try {
        if (navigator.clipboard?.writeText) {
            await navigator.clipboard.writeText(String(text));
            toast('Copied to clipboard.');
            return;
        }
    } catch {
    }
    const el = document.createElement('textarea');
    el.value = String(text);
    el.style.cssText = 'position:fixed;left:-9999px;top:0';
    document.body.append(el);
    el.select();
    let ok = false;
    try {
        ok = document.execCommand('copy');
    } catch {
    }
    el.remove();
    toast(ok ? 'Copied to clipboard.' : 'Clipboard access is unavailable in this browser. Use Export to save the data.', ok ? 'success' : 'error');
}

function download(name, content, mime) {
    const blob = new Blob([content], {type: mime}), url = URL.createObjectURL(blob), a = document.createElement('a');
    a.href = url;
    a.download = name;
    document.body.append(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function getExportGroups() {
    return state.exportScope === 'environment' ? state.environmentGroups : state.exportScope === 'filtered' ? state.filtered : state.current ? [state.current] : [];
}

function exportFile(format) {
    const groups = getExportGroups();
    if (!groups.length) {
        toast('There are no records in the selected export scope.', 'error');
        return;
    }
    const suffix = new Date().toISOString().slice(0, 10), filename = `dataverse-studio-${suffix}.${format}`;
    const content = format === 'json' ? JSON.stringify(exportEnvelope(groups, state.settings.access, state.settings.infer), null, 2) : '\uFEFF' + exportCsv(groups);
    download(filename, content, format === 'json' ? 'application/json' : 'text/csv;charset=utf-8');
    closeModal();
    toast(`${groups.length} correlation group${groups.length === 1 ? '' : 's'} exported as ${format.toUpperCase()}.`);
}

function sanitizedSummary(groups) {
    const alias = new Map();
    return {
        format: 'Dataverse Studio · sanitized summary', version: 1, groups: groups.map((g, i) => {
            const requests = new Map();
            return {
                group: i + 1, coverage: g.coverage, correlated: !!g.correlationId, rows: g.executions.map(x => {
                    if (!alias.has(x.typeName)) alias.set(x.typeName, 'Plugin ' + (alias.size + 1));
                    if (x.requestId && !requests.has(x.requestId)) requests.set(x.requestId, requests.size + 1);
                    return {
                        type: alias.get(x.typeName),
                        request: requests.get(x.requestId) ?? null,
                        mode: x.mode,
                        depth: x.depth,
                        offsetMs: Number.isFinite(x.startMs) && Number.isFinite(g.startMs) ? x.startMs - g.startMs : null,
                        durationMs: x.durationMs,
                        outcome: x.status
                    };
                })
            };
        })
    };
}

function openDataset(result, info) {
    state.groups = state.groups.filter(g => g.envId !== 'local-import').concat(result.groups);
    state.dataVersion++;
    state.importInfo = info + ' · ' + result.recordCount + (result.recordCount === 1 ? ' trace row' : ' trace rows') + ' · ' + result.groups.length + (result.groups.length === 1 ? ' group' : ' groups') + (result.duplicateCount ? ' · ' + result.duplicateCount + (result.duplicateCount === 1 ? ' duplicate removed' : ' duplicates removed') : '');
    state.importId = stableId(result.groups.flatMap(g => g.executions.map(x => x.id)).join('|'));
    if (!state.environments.some(e => e.id === 'local-import')) state.environments.push({
        id: 'local-import',
        name: 'Local dataset',
        subtitle: 'Imported',
        url: 'Local file · no network connection',
        region: 'This browser only',
        kind: 'local',
        logging: 'Unknown',
        role: 'Local file access',
        color: 'blue'
    });
    envSession.active = null;
    saveEnvTab();
    setEnvironment('local-import');
    toast('Loaded ' + result.recordCount + (result.recordCount === 1 ? ' execution from ' : ' executions from ') + info + '.');
}

async function importFile(file) {
    if (!file) return;
    const generation = state.scopeGeneration, initialModal = state.modal;
    try {
        if (file.size > MAX_IMPORT_BYTES) throw new Error('The JSON file exceeds 32 MB.');
        const text = await file.text();
        if (generation !== state.scopeGeneration || state.modal !== initialModal) return;
        const result = parseImport(text);
        openDataset(result, 'Local JSON');
    } catch (error) {
        if (generation !== state.scopeGeneration || state.modal !== initialModal) return;
        state.importError = error.message || 'The file could not be read.';
        state.modal = {type: 'import'};
        render();
    }
}

function activeBookmarkOwner(s) {
    const env = activeEnvironment(s);
    return env.kind === 'local' ? 'local-' + s.importId : (env.id + '-' + (env.sampleIndex || 0));
}

function visibleSaved(s) {
    return s.saved.filter(item => item.envId === s.envId && item.owner === activeBookmarkOwner(s));
}

function saveInvestigation() {
    const title = document.getElementById('save-title')?.value.trim(),
        note = document.getElementById('save-note')?.value.trim() || '';
    if (!title) {
        toast('Give this investigation a title.', 'error');
        document.getElementById('save-title')?.focus();
        return;
    }
    const g = state.current;
    if (!g) return;
    const existing = visibleSaved(state).find(x => x.groupId === g.id);
    const item = {
        id: existing?.id || 'saved-' + Date.now() + '-' + Math.random().toString(16).slice(2, 8),
        title: title.slice(0, 120),
        note: note.slice(0, 3000),
        groupId: g.id,
        envId: g.envId,
        owner: activeBookmarkOwner(state),
        correlationId: g.correlationId,
        rowId: state.selectedNode,
        updatedAt: new Date().toISOString()
    };
    state.saved = state.saved.filter(x => x.id !== item.id);
    state.saved.unshift(item);
    const ok = persist();
    closeModal();
    toast(ok ? 'Investigation saved for this account.' : 'Saved for this session only. Browser storage is unavailable.', ok ? 'success' : 'error');
}

function copyDetails() {
    const node = state.currentNode;
    if (!node) return;
    const ex = state.current.executions.find(e => e.id === node.id);
    if (state.detailTab === 'logs' && ex) copyText(payloadText(ex, state.settings.access));
    else if (state.detailTab === 'exception' && ex) copyText(state.settings.access === 'metadata' || ex.payloadState === 'restricted' ? null : ex.exception);
    else copyText(document.getElementById('inspector-content')?.innerText);
}

function changeError(direction) {
    const list = orderedErrors();
    if (!list.length) return;
    const current = list.findIndex(e => e.id === state.selectedNode);
    const next = direction == 0 || current < 0 ? 0 : (current + direction + list.length) % list.length;
    chooseExecution(list[next].id, 'exception');
}

function chooseExecution(id, tab) {
    const row = state.graph?.rows.find(r => r.id === id);
    if (!row) return;
    if (state.view === 'executions' && row.kind !== 'execution') state.view = 'tree';
    state.collapsed.clear();
    state.selectedNode = id;
    state.detailTab = tab || (row.kind === 'execution' ? 'logs' : 'overview');
    state.logQuery = '';
    render();
    setHash();
    const node = Array.from(document.querySelectorAll('[data-node]')).find(el => el.dataset.node === id);
    if (node) {
        const viewport = document.getElementById('graph-scroll');
        viewport.scrollTop += node.getBoundingClientRect().top - viewport.getBoundingClientRect().top - viewport.clientHeight / 2;
    }
    const detail = document.querySelector('.execution-inspector');
    if (detail) {
        detail.focus({preventScroll: true});
        detail.scrollIntoView({block: 'center', behavior: 'instant'});
    }
}
