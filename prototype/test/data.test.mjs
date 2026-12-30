import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

// Evaluate the same graph, generator and library projections as the browser.
// The tests never need a customer tenant or network.
const read = name => readFileSync(new URL('../src/' + name + '.js', import.meta.url), 'utf8');
const contractCases = JSON.parse(readFileSync(new URL('../../examples/trace-cases.json', import.meta.url))).cases;
const context = {contractCases};
const {
    DEMO_NOW,
    createDemoData,
    nextDemoBatch,
    correlate,
    incidentGroups,
    librarySelection,
    renderLibrary,
    libraryAction
} = runInNewContext(
    "'use strict';\n" + ['core', 'data', 'icons', 'shell', 'library'].map(read).join('\n') +
    '\nconst customerCatalog = ARCHIVE_POOLS.map(p => ({...p, name:p.prefix, subtitle:p.id}));' +
    '\n({DEMO_NOW,createDemoData,nextDemoBatch,correlate,incidentGroups,librarySelection,renderLibrary,libraryAction})',
    context
);
const groups = createDemoData();
const environments = new Set(groups.map(g => g.envId));

test('every environment has fresh activity, with exceptions-only sandbox capture', () => {
    assert.equal(groups.length, 5612);
    assert.equal(environments.size, 8);
    assert.equal(groups.flatMap(g => g.executions).length, 24417);
    for (const id of environments) {
        const data = groups.filter(g => g.envId === id);
        assert.ok(data.every(g => g.startMs >= DEMO_NOW - 14 * 86400000 && g.endMs <= DEMO_NOW));
        assert.ok(data.some(g => g.startMs < DEMO_NOW - 13 * 86400000));
        const recent = data.filter(g => g.startMs >= DEMO_NOW - 900000);
        assert.ok(recent.length >= (id === 'contoso-prod' ? 30 : 10));
        assert.ok(recent.some(g => g.exceptionCount > 0));
        if (id === 'contoso-sandbox') {
            assert.ok(data.every(g => g.coverage === 'exceptions-only' &&
                g.executions.every(e => e.status === 'exception' && e.exception)));
        } else assert.ok(recent.some(g => g.exceptionCount === 0));
    }
});

test('reference investigation resolves the approved depth-3 address validation story', () => {
    const g = groups[0];
    assert.equal(g.title, 'Update account');
    assert.equal(g.durationMs, 920);
    assert.equal(g.executions.length, 6);
    assert.equal(g.maxDepth, 3);
    const graph = correlate(g);
    assert.equal(graph.operations.length, 3);
    const selected = g.executions.find(e => e.id === g.defaultExecution);
    assert.equal(selected.name, 'ValidateAddress');
    assert.match(selected.exception, /Postal code is required for country GB/);
    assert.equal(selected.spans[0].code, 422);
});

test('reference run compares the same account, operation and six registered steps', () => {
    const fault = groups[0], healthy = groups.find(g => g.id === fault.compareId);
    assert.equal(healthy.compareId, fault.id);
    assert.equal(healthy.businessReference, fault.businessReference);
    assert.equal(healthy.executions[0].recordId, fault.executions[0].recordId);
    assert.equal(healthy.exceptionCount, 0);
    assert.equal(healthy.durationMs, 388);
    assert.equal(healthy.executions[0].version, '2.4.0');
    assert.equal(fault.executions[0].version, '2.4.1');
    const signature = g => g.executions.map(e => [e.entity, e.message, e.mode, e.stepId, e.typeName]);
    assert.deepEqual(signature(healthy), signature(fault));
});

test('guided investigations open the specific evidence promised by each lesson', () => {
    const guides = groups.filter(g => g.guide);
    assert.equal(guides.length, 15);
    assert.ok(guides.every(g => g.executions.some(e => e.id === g.defaultExecution)));
    const cases = Object.fromEntries(guides.map(g => [g.flavour, g]));
    const focus = g => g.executions.find(e => e.id === g.defaultExecution);
    assert.equal(focus(cases.async).mode, 'async');
    assert.ok(focus(cases.async).asyncJobId);
    assert.equal(correlate(cases.native).inferred, 1);
    assert.equal(correlate(cases.ambiguous).unresolved, 1);
    assert.equal(correlate(cases.orphan).unresolved, 1);
    assert.equal(focus(cases.orphan).depth, 3);
    assert.equal(focus(cases.retry).spans[0].code, 429);
    const retry = cases.retry.executions.find(e => e.retryAttempt === 2);
    assert.equal(retry.parentExecutionId, focus(cases.retry).id);
    assert.equal(retry.status, 'completed');
    assert.ok(retry.startMs - (focus(cases.retry).startMs + focus(cases.retry).durationMs) >= 30000);
    assert.equal(focus(cases.slow).spans[0].durationMs > 3000, true);
    assert.equal(cases.access.coverage, 'exceptions-only');
    assert.match(focus(cases.access).exception, /privilege/);
    assert.ok(cases.rollback.executions.some(e => /rollback/.test(e.messageBlock)));
    assert.match(focus(cases.duplicate).exception, /alternate key/);
    assert.equal(focus(cases.truncated).payloadState, 'truncated');
    assert.equal(focus(cases.missing).durationMs, null);
    assert.equal(focus(cases.missing).messageBlock, null);
    assert.equal(focus(cases.recursion).depth, 6);
    assert.equal(focus(cases.nplusone).spans.length, 24);
    assert.equal(focus(cases.timeout).spans[0].code, 504);
    assert.equal(incidentGroups(groups).length, 61);
    assert.ok(!incidentGroups(groups).includes(cases.retry));
});

test('library excludes imports and keeps account checks on cross-customer navigation', () => {
    const sample = groups[0];
    const fake = {...sample, id: 'private', envId: 'local-import', guide: {...sample.guide, title: 'Private note'}};
    const s = {envId: 'contoso-prod', groups: [...groups, fake], settings: {access: 'full'}};
    assert.doesNotMatch(renderLibrary(s), /Private note/);
    assert.equal(librarySelection(s).native.length, 4);
    s.libraryQuery = 'Pricing reads';
    const [match] = librarySelection(s).guides;
    assert.equal(match.envId, 'fabrikam-prod');
    s.libraryScope = 'current';
    assert.equal(librarySelection(s).guides.length, 0);
    s.libraryQuery = 'ACC-00941';
    assert.equal(librarySelection(s).guides.length, 1);
    s.settings.access = 'metadata';
    assert.equal(librarySelection(s).guides.length, 0);
    s.libraryQuery = '<input onload="malicious()"/>';
    assert.doesNotMatch(renderLibrary(s), /<input onload=/);
    const calls = [];
    Object.assign(context, {
        state: s, goEnvironment: id => calls.push(['check', id]), openGroup: id => calls.push(['open', id]),
        toast: () => calls.push(['denied'])
    });
    libraryAction('library-investigate', {dataset: {id: match.id}});
    libraryAction('library-investigate', {dataset: {id: fake.id}});
    assert.deepEqual(calls, [['check', 'fabrikam-prod'], ['denied']]);
});

test('IDs stay scoped, synthetic intervals are coherent and graph rows are complete', () => {
    const traces = new Set(), requests = new Map(), evidence = new Set();
    assert.equal(new Set(groups.map(g => g.correlationId)).size, groups.length);
    for (const g of groups) {
        const graph = correlate(g);
        const plotted = graph.rows.filter(r => r.kind === 'execution');
        assert.equal(plotted.length, g.executions.length);
        for (const op of graph.operations) evidence.add(op.evidence);
        for (const e of g.executions) {
            assert.equal(e.correlationId, g.correlationId);
            assert.equal(e.envId, g.envId);
            assert.ok(!traces.has(e.id));
            traces.add(e.id);
            if (e.requestId) {
                const signature = [g.id, e.depth, e.message, e.entity, e.mode].join('|');
                if (requests.has(e.requestId)) assert.equal(requests.get(e.requestId), signature);
                requests.set(e.requestId, signature);
            }
            if (e.parentExecutionId) {
                const parent = g.executions.find(p => p.id === e.parentExecutionId);
                assert.ok(parent);
                if (e.mode === 'sync') {
                    assert.equal(e.depth, parent.depth + 1);
                    assert.ok(e.startMs > parent.startMs);
                    assert.ok(e.startMs + e.durationMs < parent.startMs + parent.durationMs);
                } else assert.ok(e.startMs >= parent.startMs + parent.durationMs);
            }
            if (e.source === 'native') {
                assert.equal(e.parentExecutionId, null);
                assert.equal(e.spans.length, 0);
            }
            for (const span of e.spans) {
                assert.ok(span.startMs >= e.startMs);
                assert.ok(span.startMs + span.durationMs <= e.startMs + e.durationMs);
            }
            for (const event of e.events) assert.ok(event.offset >= 0 && event.offset <= e.durationMs);
            assert.doesNotMatch(e.messageBlock || '', /\{\w+\}|\bundefined\b/);
            assert.equal(e.status === 'exception', !!e.exception);
        }
    }
    for (const kind of ['explicit', 'inferred', 'unresolved']) assert.ok(evidence.has(kind));
});

test('refresh is repeatable, tenant-specific, and bounded by its simulated minute', () => {
    const ids = new Set(groups.map(g => g.id));
    for (const envId of environments) {
        for (let minute = 1; minute <= 30; minute++) {
            const batch = nextDemoBatch(envId, minute);
            assert.equal(batch.length, 3);
            assert.deepEqual(batch, nextDemoBatch(envId, minute));
            for (const g of batch) {
                assert.equal(g.envId, envId);
                assert.ok(g.startMs > DEMO_NOW + (minute - 1) * 60000);
                assert.ok(g.endMs < DEMO_NOW + minute * 60000);
                assert.ok(!ids.has(g.id));
                ids.add(g.id);
            }
        }
    }
    assert.equal(nextDemoBatch('local-import', 1).length, 0);
});
