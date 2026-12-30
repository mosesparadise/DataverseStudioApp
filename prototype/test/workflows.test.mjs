import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

const read = name => readFileSync(new URL(name, import.meta.url), 'utf8');
const fixtures = JSON.parse(read('../../examples/trace-cases.json')).cases;
const readModule = name => read('../src/' + name + '.js');
// Load the same state machine and projections as the browser without starting the DOM.
const source = ['core', 'data', 'icons', 'shell', 'analytics', 'environments', 'explorer', 'workflows', 'library', 'views', 'compare']
    .map(readModule).concat(readModule('app').split('\nrestoreTicks();')[0]).join('\n');
const api = runInNewContext(source + '\n({state, recalculate, defaultFilters, correlate, parseImport, ' +
    'limitedGroup, visibleSaved, exportEnvelope, exportCsv, sanitizedSummary, filteredGroups, DEMO_NOW})', {
    window: {
        addEventListener() {
        }
    }, document: {
        getElementById() {
        }, addEventListener() {
        }
    }, TextEncoder
});
const {parseImport, correlate, exportEnvelope, state} = api;
const parse = data => parseImport(JSON.stringify(data));
const fault = fixtures.find(f => f.id === 'fault');

for (const {id, rows, expected} of fixtures) {
    test('native trace evidence matches fixture ' + id, () => {
        const result = parse({value: rows});
        assert.equal(result.groups.length, 1);
        const graph = correlate(result.groups[0]);
        const ids = new Map(rows.map(r => [r.alias, r.plugintracelogid]));
        const parent = alias => graph.operations.find(op => op.executions.some(e => e.id === ids.get(alias)));
        for (const [alias, caller] of Object.entries(expected.inferred)) {
            assert.equal(parent(alias).evidence, 'inferred');
            assert.equal(parent(alias).parentId, ids.get(caller));
        }
        for (const [alias, candidates] of Object.entries(expected.ambiguous)) {
            assert.equal(parent(alias).parentId, null);
            assert.deepEqual(Array.from(parent(alias).candidates).sort(), candidates.map(c => ids.get(c)).sort());
        }
        for (const alias of [...expected.unresolved, ...expected.async]) assert.equal(parent(alias).parentId, null);
        assert.equal(graph.inferred, Object.keys(expected.inferred).length);
        assert.equal(correlate(result.groups[0], {infer: false}).edges.length, 0);
        assert.equal(result.groups[0].exceptionCount, expected.exceptions.length);
    });
}

test('depth and exception filters count only the hit but open its entire investigation', () => {
    api.recalculate();
    const g = state.current;
    assert.equal(g.scenario, 'Nested validation failure');
    state.filters = {...api.defaultFilters(), query: 'ValidateAddress', minDepth: '3', status: 'exception'};
    api.recalculate();
    const hit = state.filtered.find(x => x.id === g.id);
    assert.equal(hit.executions.length, 1);
    assert.equal(hit.fullCount, 6);
    assert.equal(state.current.executions.length, 6);
    assert.equal(state.graph.operations.length, 3);
    const old = parse(fault.rows).groups;
    const search = query => api.filteredGroups({
        anchorMs: api.DEMO_NOW, filters: {...api.defaultFilters(), query}, settings: {access: 'full'}
    }, old);
    assert.equal(search('').length, 0);
    assert.equal(search(fault.correlationid.toUpperCase())[0].executions.length, 4);
    assert.equal(search(fault.rows[0].plugintracelogid)[0].executions.length, 1);
});

test('repeated records, incomplete pages, missing correlation IDs and mixed tenants', () => {
    const [a, b] = fault.rows;
    const data = parse({value: [a, b, a], '@odata.nextLink': 'another page'});
    assert.equal(data.recordCount, 2);
    assert.equal(data.duplicateCount, 1);
    assert.equal(data.groups[0].coverage, 'partial');
    assert.equal(parse([a, b].map(r => ({...r, correlationid: null}))).groups.length, 2);
    assert.throws(() => parse([a, {...b, organizationid: 'another-org'}]), /one organization/);
    assert.throws(() => parseImport('{'), /valid JSON/);
    assert.throws(() => parse([]), /no trace records/);
});

test('diagnostic round trip retains native execution and constructor timing, excludes secure configuration', () => {
    const example = {
        ...fault.rows[0], secureconfiguration: 'PRIVATE_SETTING',
        performanceconstructorstarttime: '2026-05-12T09:41:59.999Z', performanceconstructorduration: 1
    };
    const data = parse([example, ...fault.rows.slice(1)]);
    const exported = exportEnvelope(data.groups);
    assert.ok(!JSON.stringify(exported).includes('PRIVATE_SETTING'));
    assert.equal(exported.records[0].performanceconstructorstarttime, example.performanceconstructorstarttime);
    const imported = parse(exported);
    assert.equal(imported.recordCount, 4);
    assert.equal(imported.groups[0].executions[0].constructorMs, 1);
    assert.equal(correlate(imported.groups[0]).inferred, 2);
});

test('metadata, CSV and shared summaries exclude free text and summary aliases hide identifiers', () => {
    const ex = {...fault.rows[0], messageblock: 'PRIVATE_LOG', exceptiondetails: 'PRIVATE_ERROR', typename: '=TEST()'};
    const data = parse([ex]).groups;
    const metadata = api.limitedGroup(data[0], 'metadata');
    assert.equal(metadata.status, 'unknown');
    assert.equal(metadata.executions[0].messageBlock, null);
    const summary = JSON.stringify(api.sanitizedSummary(data));
    for (const value of [ex.plugintracelogid, ex.typename, ex.requestid, ex.correlationid, ex.performanceexecutionstarttime])
        assert.ok(!summary.includes(value));
    const csv = api.exportCsv(data);
    assert.ok(csv.includes("'=TEST()"));
    for (const value of [summary, csv, JSON.stringify(exportEnvelope(data, 'metadata'))])
        assert.doesNotMatch(value, /PRIVATE_/);
});

test('investigations are scoped to the active environment and selected user', () => {
    const env = {id: 'contoso-prod', sampleIndex: 0};
    const s = {
        envId: env.id, environments: [env], saved: [
            {envId: env.id, owner: 'contoso-prod-0', id: 'mine'},
            {envId: env.id, owner: 'contoso-prod-1', id: 'other'},
            {envId: 'contoso-sandbox', owner: 'contoso-sandbox-0', id: 'sandbox'}
        ]
    };
    assert.equal(api.visibleSaved(s).length, 1);
    assert.equal(api.visibleSaved(s)[0].id, 'mine');
    env.sampleIndex = 1;
    assert.equal(api.visibleSaved(s)[0].id, 'other');
});

test('the entire production dataset fits in a supported JSON round trip', () => {
    const all = state.groups.filter(g => g.envId === 'contoso-prod');
    const exported = JSON.stringify(exportEnvelope(all), null, 2);
    const imported = parseImport(exported);
    assert.equal(imported.groups.length, all.length);
    assert.equal(imported.recordCount, all.reduce((n, g) => n + g.executions.length, 0));
    assert.equal(imported.duplicateCount, 0);
});
