import assert from 'node:assert/strict';
import {test} from 'node:test';
import {exceptionLinks, findMatches, frameGroups, plainLines, tokensFor} from '../src/reader.ts';
import {parseDiagnostics} from '../src/diagnostics.ts';

test('literal search retains line positions and counts repeated, case-insensitive occurrences', () => {
    const lines = plainLines('A.B then a.b\r\n\rAdaB\nİa.b');
    assert.equal(lines.length, 4);
    const result = findMatches(lines, 'a.b');
    assert.deepEqual(result.hits.map(({line, start}) => [line, start]), [[1, 0], [1, 9], [4, 1]]);
    assert.equal(result.byLine.get(1).length, 2);
    assert.equal(findMatches(lines, '').hits.length, 0);
    assert.equal(findMatches(plainLines('x'.repeat(50000)), 'x').limited, true);
});
test('stack groups retain inner exception boundaries and stop at the final frame', () => {
    const lines = ['exception','frame','frame','inner','frame','key','frame'].map((kind,i) => ({number:i+1,kind,text:''}));
    assert.deepEqual([...frameGroups(lines)], [[2,2],[5,1],[7,1]]);
});
test('style spans match only real source text in order', () => {
    const text = '[+14ms] - [Info] - Action: <script>';
    const spans = tokensFor({number:1,kind:'info',text,timestamp:'+14ms',level:'Info',key:'Action'});
    assert.deepEqual(spans.map(t=>text.slice(t.start,t.end)), ['+14ms','Info','Action']);
    assert.equal(tokensFor({number:1,kind:'plain',text:'anything',key:'not present'}).length, 0);
    const [reversed] = parseDiagnostics('[ERR] 12:32:09.733 Failure', false).lines;
    assert.deepEqual(tokensFor(reversed).map(t=>t.style), ['level','time']);
});
test('exception highlighting inspects the type prefix without truncating or mislabeling long messages', () => {
    const type = 'System.ArgumentException';
    const prefix = ' '.repeat(1024 - type.length);
    for (const kind of ['exception', 'inner']) {
        const tokens = text => tokensFor({number: 1, kind, text});
        const longMessage = 'x'.repeat(120000) + ' ' + type;
        assert.deepEqual(tokens(longMessage), []);
        assert.deepEqual(tokens(prefix + type + 'Suffix'), []);
        assert.deepEqual(tokens(prefix + type + ': ' + longMessage),
            [{start: prefix.length, end: 1024, style: 'exception'}]);
        assert.equal(findMatches([{number: 1, kind, text: longMessage}], type).hits.length, 1);
    }
});
test('pretty printing keeps source line anchors for the original text view', () => {
    const doc = parseDiagnostics('Before\nPayload: {"a":1,"b":2}\nAfter',false);
    assert.deepEqual(doc.lines.map(l=>l.sourceNumber),[1,2,2,2,2,3]);
});
test('exception links reflect only reported fields, including a Windows source location', () => {
    const doc = parseDiagnostics([
        'System.Exception: Failed', ' ---> System.ArgumentException: Missing value',
        '   at Plugin.Check(String s) in C:\\dev\\Plugin.cs:line 11', 'ErrorCode: 0x80040265'
    ].join('\n'),true);
    assert.deepEqual(exceptionLinks(doc.lines),[
        {line:2, label:'Inner exception'}, {line:3, label:'Plugin.cs · line 11'}, {line:4, label:'Error code 0x80040265'}
    ]);
    assert.deepEqual(exceptionLinks(parseDiagnostics('System.Exception: retry later', true).lines),[]);
});
