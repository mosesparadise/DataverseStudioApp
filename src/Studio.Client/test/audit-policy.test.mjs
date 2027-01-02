import test from 'node:test';
import assert from 'node:assert/strict';
import {fieldRules, fieldText, policyChanges} from '../src/auditPolicy.ts';

test('AT49 a policy edit is an exact schema-only diff including removed masks', () => {
    const before = {graceMinutes: 0, fields: fieldRules('mask account.taxid\nreview case.level')};
    const after = {graceMinutes: 5, fields: fieldRules('review case.level\nmask contact.email')};
    assert.deepEqual(fieldRules(fieldText(after.fields)), after.fields);
    assert.deepEqual(policyChanges(before, after), [
        ['Outage grace (minutes)', '0', '5'],
        ['account.taxid', 'Always mask', 'Automatic'],
        ['contact.email', 'Automatic', 'Always mask']
    ]);
});

test('AT49 duplicate, mixed-case, invalid and over-budget identifiers never submit', () => {
    for (const value of ['mask a.b\nreview a.b','mask Account.name','mask user.name=example','unmask x.y',
        Array.from({length: 129}, (_, n) => 'mask account.field' + n).join('\n')])
        assert.throws(() => fieldRules(value));
});
