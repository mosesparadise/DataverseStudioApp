import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseDiagnostics} from '../src/diagnostics.ts';

function parse(input, exception = false) {
    const doc = parseDiagnostics(input, exception);
    doc.lines.forEach((line, i) => {
        assert.equal(line.number, i + 1);
        for (const key of ['timestamp', 'level', 'key', 'value']) {
            if (line[key] !== undefined) assert.ok(line.text.includes(line[key]), key + ' is a literal substring');
        }
    });
    return doc;
}

test('Dataverse offsets and categories preserve exact visible text, including blanks', () => {
    const rows = [
        '[+123ms] - [SomeComponent] - Message', '[+0ms] - Message', '  [+0] - [Validation.Run] - Depth: 2',
        '[+0.33s] - [WARN] - Check input', '[+67ticks] - [ERROR] - Invalid table', '', '---------', ''
    ];
    const doc = parse(rows.join('\r\n'));
    assert.deepEqual(doc.lines.map(l => l.text), rows);
    assert.deepEqual(doc.lines.map(l => l.kind), ['trace','trace','key','warning','error','plain','divider','plain']);
    assert.deepEqual(doc.lines.map(l => l.timestamp).slice(0, 5), ['+123ms','+0ms','+0','+0.33s','+67ticks']);
    assert.equal(doc.lines[0].level, 'SomeComponent');
    assert.equal(doc.lines[1].level, undefined);
    assert.equal(doc.lines[2].key, 'Depth');
    assert.equal(doc.lines[2].value, '2');
    assert.equal(doc.summary, undefined);
});

test('recognizes severity, timestamps, property values and inert text', () => {
    const doc = parse('2026-01-03T23:59:58.0001234Z | INF | Done\r[12:31:55] [DEBUG] Useful\n' +
        '[ERR] 12:32:09.733 - Failed\nwarn: retry\nTRACE | Execute\n' +
        '  Target.Code = A=B:C  \n<img src=x onerror="ignored">\nhttps://example.org\n[redacted]');
    assert.deepEqual(doc.lines.map(l=>l.kind), ['info','debug','error','warning','trace','key','plain','plain','plain']);
    assert.equal(doc.lines[0].timestamp,'2026-01-03T23:59:58.0001234Z');
    assert.equal(doc.lines[1].level,'DEBUG');
    assert.equal(doc.lines[2].timestamp,'12:32:09.733');
    assert.equal(doc.lines[5].value,'A=B:C');
    assert.equal(doc.lines[6].text,'<img src=x onerror="ignored">');
});

test('uses the reported outer .NET exception only and recognizes stack and inner boundaries', () => {
    const input = [
        'Microsoft.Xrm.Sdk.InvalidPluginExecutionException: Rule failed: [redacted]',
        ' ---> System.InvalidOperationException: Unexpected state',
        '   at Customer.Plugin.Provider.Get() in C:\\Source\\Provider.cs:line 42',
        '   --- End of inner exception stack trace ---',
        '   at Customer.Plugin.<Execute>d__2.MoveNext()',
        '--- End of stack trace from previous location ---'
    ].join('\n');
    const doc = parse(input, true);
    assert.equal(doc.lines[0].key, undefined);
    assert.equal(parse('System.Exception: ' + 'x'.repeat(4096), true).summary, undefined);
    assert.deepEqual(doc.summary,{type:'Microsoft.Xrm.Sdk.InvalidPluginExecutionException',message:'Rule failed: [redacted]'});
    assert.deepEqual(doc.lines.map(l=>l.kind), ['exception','inner','frame','divider','frame','divider']);
    assert.equal(parse(input).summary,undefined);
    for (const text of ['Cannot proceed', '[ERROR] denied', 'Message: No type', ' ---> System.ArgumentException: Inner']) {
        assert.equal(parse(text,true).summary,undefined);
    }
});

test('reads typed Dataverse faults without XML decoding or changing reported text', () => {
    const type = 'System.ServiceModel.FaultException`1[Microsoft.Xrm.Sdk.OrganizationServiceFault]';
    const doc = parse('Exception type: ' + type + '\nMessage: Request rejected\nErrorCode: -2147220891\n' +
        '<OrganizationServiceFault>\n<Message>More detail</Message>\n</OrganizationServiceFault>',true);
    assert.deepEqual(doc.summary,{type,message:'Request rejected'});
    assert.equal(doc.lines[2].key,'ErrorCode');
    const xml = parse('<a:OrganizationServiceFault xmlns:a="urn:test">\n  <a:Message>A &amp; B</a:Message>\n</a:OrganizationServiceFault>',true);
    assert.deepEqual(xml.summary,{type:'OrganizationServiceFault',message:'A &amp; B'});
    const single = parse('Unhandled Exception: ' + type + ': Timeout.',true);
    assert.deepEqual(single.summary,{type,message:'Timeout.'});
});

test('JSON preserves numeric lexemes, escaped characters, duplicate properties, and value order', () => {
    const input = '{"n":900719925474099399999,"n":1.2500e+100,"x":"a , {} \\" b","__proto__":{},"e":"\\u003c","b":[true,-0,null]}';
    const doc = parse(input);
    assert.ok(doc.lines.every(l=>l.kind==='json'));
    assert.deepEqual(doc.lines.map(l=>l.text),[
        '{','  "n": 900719925474099399999,','  "n": 1.2500e+100,','  "x": "a , {} \\" b",',
        '  "__proto__": {},','  "e": "\\u003c",','  "b": [','    true,','    -0,','    null','  ]','}'
    ]);
    assert.equal(Object.prototype.n, undefined);
});

test('formatted multiline payload keeps its original prefix and subsequent trace entries', () => {
    const heading = '  [+0ms] - [SomeComponent] - Payload: {';
    const doc = parse(heading + '\n    "a":{"x":1},\n    "b":"[]:}"\n  }\n[+12ms] - [INFO] - Done');
    assert.equal(doc.lines[0].text,heading);
    assert.equal(doc.lines[0].key,'Payload');
    assert.equal(doc.lines[0].level,'SomeComponent');
    assert.equal(doc.lines[0].value,'{');
    assert.equal(doc.lines[2].text,'    "x": 1');
    assert.equal(doc.lines.at(-1).kind,'info');
    assert.deepEqual(doc.lines.slice(1,-1).map(x=>x.kind),Array(5).fill('json'));
});

test('invalid, clipped, oversized and deeply nested bodies retain their original text', () => {
    for (const text of [
        'Payload: {"partial":[redacted]', '[INFO] - ordinary text', '[[[[', '{"x": }', '["}", "unterminated]',
        '['.repeat(1000) + ']'.repeat(1000), '1'.repeat(140000), '\n'.repeat(9000), '[]\n'.repeat(4096),
        '{\n'.repeat(3000), 'a'.repeat(120000) + ': [masked]'
    ]) {
        const doc = parse(text);
        assert.ok(doc.lines.length <= 4096);
        assert.equal(doc.lines.map(l=>l.text).join('\n'),text);
    }
});
