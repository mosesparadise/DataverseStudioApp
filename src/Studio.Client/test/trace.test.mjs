import assert from 'node:assert/strict';
import {test} from 'node:test';
import {buildQuery, defaultFilters, groupsOf, stats, sameOperation, align, isGuid, timeline, name} from '../src/trace.ts';

const id = '11111111-2222-4333-8444-555555555555';
const trace = {
    id: 'a',
    correlationId: id,
    message: 'Update',
    entity: 'account',
    depth: 1,
    typeName: 'A.Run',
    mode: 0,
    startedAt: '2026-01-02T10:00:00Z',
    durationMs: 80,
    hasException: null
};
test('assembly-qualified Dataverse types display the class name without losing identity', () => {
    const typeName = 'Example.Plugins.CheckLink, Example.Plugins, Version=1.2.3456.7, Culture=neutral, PublicKeyToken=null';
    const qualified = {...trace, typeName};
    assert.equal(name(qualified), 'CheckLink');
    assert.equal(qualified.typeName, typeName);
    assert.equal(name(trace), 'Run');
    assert.equal(name({...trace, typeName: 'CheckLink, Assembly.V2'}), 'CheckLink');
    assert.equal(name({...trace, typeName: '  '}), 'Unknown plug-in');
    assert.equal(name({...trace, typeName: null}), 'Unknown plug-in');
    assert.equal(align([qualified], [{...qualified, typeName: typeName.replace('Example.', 'Other.')}]).length, 2);
});
test('time queries are bounded and exact IDs do not silently become time queries', () => {
    const now = Date.parse('2026-01-02T10:15:00Z');
    const base = buildQuery(defaultFilters, now);
    assert.equal(base.path, 'search');
    assert.equal(base.body.from, '2026-01-02T10:00:00.000Z');
    assert.equal(base.body.to, '2026-01-02T10:15:00.000Z');
    for (const kind of ['traceId', 'correlationId', 'requestId']) {
        const exact = buildQuery({...defaultFilters, kind, query: id}, now);
        assert.equal(exact.path, kind === 'requestId' ? 'search' : 'open');
        assert.deepEqual(exact.body, {[kind]: id, classify: false});
        assert.equal(buildQuery({...defaultFilters, kind, query: id, classify: true}).body.classify, true);
        assert.throws(() => buildQuery({...defaultFilters, kind, query: 'bad'}));
    }
    assert.throws(() => buildQuery({...defaultFilters, minDepth: '4', maxDepth: '2'}));
    assert.equal(isGuid('00000000-0000-0000-0000-000000000000'), false);
});
test('rolling day presets keep the exact instant and the other filters', () => {
    const now = Date.parse('2026-08-01T17:23:01.420Z');
    for (const days of [1, 3, 7, 30]) {
        const result = buildQuery({...defaultFilters, window: String(days * 1440), classify: true, entity: 'contact'}, now);
        assert.equal(result.path, 'search');
        assert.deepEqual(result.body, {
            from: new Date(now - days * 86400000).toISOString(), to: new Date(now).toISOString(), classify: true, entity: 'contact'
        });
    }
});
test('custom dates use inclusive local calendar days and reject invalid or unbounded ranges', () => {
    const now = Date.parse('2026-12-05T12:00:00Z');
    const custom = (fromDate, toDate) => buildQuery({...defaultFilters, window: 'custom', fromDate, toDate}, now).body;
    for (const day of ['2026-03-08', '2026-11-01', '2026-03-29', '2026-10-25']) {
        const start = new Date(day + 'T00:00:00'), next = new Date(start);
        next.setDate(next.getDate() + 1);
        assert.deepEqual(custom(day, day), {from: start.toISOString(), to: next.toISOString(), classify: false});
    }
    assert.equal(custom('2024-01-01','2024-12-31').to, new Date('2025-01-01T00:00:00').toISOString());
    assert.throws(() => custom('2024-01-01','2025-01-01'), /366/);
    assert.throws(() => custom('2026-02-29','2026-03-01'), /valid/);
    assert.throws(() => custom('', ''), /valid/);
    assert.throws(() => custom('2026-03-01','2026-02-28'), /on or after/);
    assert.throws(() => custom('2027-01-01','2027-01-01'), /today/);
    assert.deepEqual(buildQuery({...defaultFilters, window:'custom', kind:'requestId', query:id}, now).body,
        {requestId:id, classify:false});
});
test('filter bounds match Dataverse depth, duration and execution mode', () => {
    for (const key of ['minDepth', 'maxDepth', 'minDurationMs']) {
        const query = value => buildQuery({...defaultFilters, [key]: value}).body;
        const min = key === 'minDurationMs' ? 0 : 1;
        assert.equal(query('')[key], undefined);
        assert.equal(query(String(min))[key], min);
        assert.equal(query('2147483647')[key], 2147483647);
        for (const invalid of [String(min - 1), '2147483648', '1.5', '1e1', 'Infinity'])
            assert.throws(() => query(invalid), /whole number/);
    }
    for (const mode of ['0', '1']) assert.equal(buildQuery({...defaultFilters, mode}).body.mode, Number(mode));
    assert.throws(() => buildQuery({...defaultFilters, mode: '2'}), /execution mode/);
    const exact = buildQuery({...defaultFilters, kind: 'traceId', query: id, minDepth: '0'});
    assert.deepEqual(exact.body, {traceId: id, classify: false});
});
test('uncorrelated rows remain separate and null exceptions are never counted as clear', () => {
    const rows = [trace, {...trace, id: 'b', correlationId: null}, {...trace, id: 'c', correlationId: null}];
    assert.equal(groupsOf(rows).length, 3);
    assert.equal(stats(rows).classified, 0);
    assert.equal(stats(rows).correlations, 1);
    assert.equal(stats(rows).errors, null);
    assert.equal(stats(rows).p95, null);
    const twenty = Array.from({length: 20}, (_, i) => ({...trace, id: String(i), durationMs: i + 1}));
    assert.equal(stats(twenty).p95, 19);
    assert.equal(stats(twenty).median, 10.5);
});
test('waterfall positions respect unknown timing and separate execution modes', () => {
    assert.equal(timeline([trace]).duration, 80);
    assert.equal(timeline([{...trace, durationMs: null}]).duration, null);
    assert.equal(timeline([{...trace, durationMs: 0}]).duration, 0);
});
test('comparison requires the same full root operation, mode, distinct correlation and full type', () => {
    const b = {...trace, correlationId: 'aaaaaaaa-2222-4333-8444-555555555555'};
    assert.equal(sameOperation([trace], [b]), true);
    for (const variant of [{entity: 'order'}, {message: 'Create'}, {mode: 1}, {correlationId: id}, {depth: 2}])
        assert.equal(sameOperation([trace], [{...b, ...variant}]), false);
    const pairs = align([trace, trace], [b, {...b, typeName: 'B.Run'}]);
    assert.equal(pairs.length, 3);
    assert.equal(pairs[1].selected, undefined);
    assert.equal(pairs[2].base, undefined);
});
