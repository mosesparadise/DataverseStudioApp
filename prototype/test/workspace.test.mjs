import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

const read = file => readFileSync(new URL('../src/' + file + '.js', import.meta.url), 'utf8');
const js = ['core', 'data', 'icons', 'shell', 'analytics', 'environments', 'explorer', 'workflows', 'library', 'views', 'compare']
    .map(read).concat(read('app').split('\nrestoreTicks();')[0]).join('\n');
const ctx = runInNewContext(js + `
({state, DEMO_NOW, restoreViews, setDefaultView, applyDefaultView, useView, viewsFor, activeBookmarkOwner, renderEvents,
defaultFilters, filteredGroups, recalculate, limitedGroup, pairedExecutions, comparisonDuration, comparableGroups,
comparisonRoot, durationChange, resolvesSelection, renderCompare, resetComparison, visibleSaved})`,
    {
        window: {
            addEventListener() {
            }
        }, document: {
            addEventListener() {
            }, getElementById() {
            }
        }, TextEncoder
    });
const {state: s, defaultFilters, limitedGroup, comparisonRoot, comparableGroups, pairedExecutions} = ctx;
ctx.recalculate();
const failed = s.environmentGroups.find(g => g.flavour === 'validation' && g.guide);
const healthy = s.index.get(failed.compareId);
const sample = failed.executions.find(e => e.name === 'ValidateAddress');

test('P46. Version, table, status, duration and depth must match a single execution', () => {
    function find(query, filters = {}) {
        return ctx.filteredGroups({...s, filters: {...defaultFilters(), query, minDepth: '3', ...filters}}, [failed]);
    }

    assert.equal(find('NormaliseContact').length, 0);
    const [hit] = find('ValidateAddress', {version: '2.4.1', coverage: 'instrumented'});
    assert.equal(hit.executions.length, 1);
    assert.equal(hit.fullCount, 6);
    for (const mismatch of [{version: '2.4.0'}, {entity: 'account'}, {coverage: 'partial'}, {mode: 'async'}, {minDuration: '700'}])
        assert.equal(find('ValidateAddress', mismatch).length, 0);
    assert.equal(find(failed.businessReference).length, 1);
    assert.equal(find(sample.recordId).length, 1);
    assert.equal(find('ValidateAddress', {window: '336'}).length, 1);
});
test('P47. Saved views round trip every field, sort, opt-in, membership, limit and default', () => {
    const env = {...s.environments[0], sampleIndex: 0};
    const viewState = {...s, environments: [env], collapsed: new Set()};
    const owner = ctx.activeBookmarkOwner(viewState);
    const filters = {
        ...defaultFilters(),
        query: 'ValidateAddress',
        window: 'custom',
        from: '2026-12-28T10:00',
        to: '2026-12-28T10:41',
        version: '2.4.1',
        coverage: 'instrumented',
        mode: 'sync',
        source: 'enhanced',
        message: 'Create',
        entity: 'customeraddress',
        minDepth: '2',
        maxDepth: '4',
        minDuration: '50',
        step: sample.stepId,
        status: 'exception'
    };
    const v = {
        id: '1',
        owner,
        filters,
        sort: 'duration',
        name: 'Deep failures',
        favorite: true,
        primary: true,
        includeQuery: true
    };
    const copy = JSON.parse(JSON.stringify(v));
    viewState.views = ctx.restoreViews([copy]);
    assert.ok(ctx.applyDefaultView(viewState));
    assert.deepEqual({...viewState.filters}, filters);
    assert.equal(viewState.sort, 'duration');
    viewState.filters.entity = 'other';
    assert.equal(viewState.views[0].filters.entity, 'customeraddress');
    assert.equal(ctx.restoreViews([{...copy, includeQuery: false}]).length, 0);
    viewState.views = ctx.restoreViews(Array.from({length: 32}, (_, i) => ({
        ...copy,
        name: 'View ' + i,
        id: String(i)
    })));
    assert.equal(ctx.viewsFor(viewState).length, 30);
    ctx.setDefaultView(viewState, viewState.views[1]);
    assert.equal(viewState.views.filter(v => v.primary).length, 1);
    assert.equal(viewState.views[1].primary, true);
    env.sampleIndex = 3;
    assert.equal(ctx.viewsFor(viewState).length, 0);
    assert.equal(ctx.useView(viewState, v), false);
});
test('P48. Timestamped events and context respect access and never invent trace-line timestamps', () => {
    assert.match(ctx.renderEvents(s, sample), /\+614 ms[\s\S]*HTTP 422/);
    assert.match(ctx.renderEvents(s, {events: []}), /No timed events/);
    const projected = limitedGroup(failed, 'metadata');
    const restricted = projected.executions.find(e => e.id === sample.id);
    assert.doesNotMatch(ctx.renderEvents(s, restricted), /422|postal/);
    for (const key of ['businessReference', 'recordId', 'initiatingUserId', 'initiatingUser', 'asyncJobId', 'exception', 'messageBlock'])
        assert.equal(restricted[key], null, key);
    for (const key of ['customer', 'businessReference', 'guide', 'scenario']) assert.equal(projected[key], null, key);
    assert.equal(restricted.events.length, 0);
});
test('P49. Default baseline is the earlier success and every alternative is compatible', () => {
    const choices = comparableGroups(s, failed);
    assert.equal(choices[0].id, healthy.id);
    assert.equal(ctx.comparisonDuration(healthy), 388);
    assert.equal(ctx.comparisonDuration(failed), 920);
    assert.equal(comparisonRoot({...failed, correlationId: null}), null);
    assert.equal(comparisonRoot({...failed, executions: failed.executions.filter(e => e.depth > 1)}), null);
    for (const change of [{message: 'Create'}, {entity: 'salesorder'}, {mode: 'async'}, {mode: 'unknown'}]) {
        const mixed = {...failed, executions: [{...failed.executions[0], ...change}, ...failed.executions.slice(1)]};
        assert.equal(comparisonRoot(mixed), null);
    }
    for (const g of choices) {
        assert.equal(g.envId, failed.envId);
        assert.equal(comparisonRoot(g), comparisonRoot(failed));
        assert.notEqual(g.correlationId, failed.correlationId);
    }
    assert.equal(comparableGroups({...s, envId: 'fabrikam-prod'}, failed).length, 0);
    assert.equal(comparableGroups({...s, environmentGroups: [{...healthy, coverage: 'partial'}]}, failed).length, 0);
    const view = {...s, current: failed};
    ctx.resetComparison(view);
    assert.match(ctx.renderCompare(view), /\+532 ms \(\+137.1%\)/);
    [view.compareId, view.compareBase] = [view.compareBase, view.compareId];
    assert.match(ctx.renderCompare(view), /−532 ms \(−57.8%\)/);
});
test('P50. Match full types and occurrences with explicit unknown, added, removed and delayed work', () => {
    const ex = (typeName, durationMs, startMs = 0, mode = 'sync') => ({...sample, typeName, durationMs, startMs, mode});
    const a = {executions: [ex('A.Validate', 80), ex('A.Validate', 0), ex('B.Validate', null), ex('C.Validate', 42)]};
    const b = {executions: [ex('A.Validate', 120), ex('B.Validate', 90), ex('A.Validate', 20), ex('D.Validate', 15)]};
    const pairs = pairedExecutions(a, b);
    assert.equal(pairs.length, 5);
    assert.equal(pairs[0].diff, 40);
    assert.match(ctx.durationChange(40, 80), /50.0%/);
    assert.equal(pairs[1].ordinal, 2);
    assert.equal(pairs[1].diff, 20);
    assert.doesNotMatch(ctx.durationChange(20, 0), /%/);
    assert.equal(pairs[2].diff, null);
    assert.equal(pairs[3].change, 'Removed');
    assert.equal(pairs[4].change, 'Added');
    assert.equal(ctx.comparisonDuration(a), null);
    const delayed = {executions: [ex('A', 250), ex('B', 80, 6000, 'async')]};
    assert.equal(ctx.comparisonDuration(delayed, true), 250);
    assert.equal(ctx.comparisonDuration(delayed), 6080);
});
test('P51. Account switching invalidates the previous pair and preserves no hidden detail', () => {
    const prior = s.environments[0].sampleIndex;
    ctx.resetComparison(s);
    s.compareBase = healthy.id;
    s.compareQuery = 'private sample';
    s.environments[0].sampleIndex = 3;
    s.scopeGeneration++;
    ctx.recalculate();
    assert.equal(s.settings.access, 'metadata');
    assert.equal(s.compareBase, null);
    assert.equal(s.compareQuery, '');
    assert.equal(ctx.resolvesSelection(failed, sample.spans[0].id), false);
    assert.equal(ctx.resolvesSelection(failed, 'missing-row'), false);
    assert.equal(ctx.resolvesSelection(failed, sample.id), true);
    s.environments[0].sampleIndex = prior;
    s.scopeGeneration++;
    ctx.recalculate();
    assert.equal(s.settings.access, 'full');
});
