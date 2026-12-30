import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

const modules = ['core', 'data', 'icons', 'shell', 'environments'].map(
    name => readFileSync(new URL('../src/' + name + '.js', import.meta.url), 'utf8')
).join('\n');

function storage() {
    const values = new Map();
    return {getItem: key => values.get(key) ?? null, setItem: (key, value) => values.set(key, value)};
}

// Two copies can share browser storage while keeping independent tab selections.
// Use the production account, template and verification logic with inert UI hooks.
function tab(localStorage = storage(), sessionStorage = storage()) {
    const state = {scopeGeneration: 0, environments: [], settings: {preview: 'full'}, collapsed: new Set()};
    const noop = () => {
    };
    const api = runInNewContext(modules + `
        initializeEnvironments();
        ({environmentAction, environmentTemplate, parseEnvironmentTemplate, envCard,
          envSaved, envSession, goEnvironment, receiveEnvChanges, canOpenEnvironment,
          accountReadOnly, recordEnvAction, envInput, envChange, environmentModal, renderEnvironments})
    `, {
        STORAGE_KEY: 'v4-test', localStorage, sessionStorage, state, TextEncoder,
        window: {addEventListener: noop, scrollTo: noop}, document: {getElementById: () => null},
        openModal(type, data) {
            state.modal = {type, ...data};
        },
        closeModal() {
            state.modal = null;
        },
        setEnvironment(id) {
            state.envId = id;
            state.modal = null;
            state.scopeGeneration++;
        },
        navigate: noop, render: noop, toast: noop, resetFilters: noop, setHash: noop
    });
    const click = (action, env, index) => api.environmentAction(action, {dataset: {env, index}});
    return {...api, click, state};
}

test('production changes require explicit confirmation, with no silent promotion between tabs', () => {
    const shared = storage(), a = tab(shared), b = tab(shared);
    const id = 'contoso-prod';
    assert.equal(a.state.environments.length, 7);
    assert.equal(new Set(a.state.environments.map(e => e.tenantId)).size, 4);
    assert.equal(a.state.envId, id);
    assert.equal(b.state.envId, null);
    b.goEnvironment(id);
    assert.equal(b.state.modal.type, 'env-accounts');
    b.click('env-use', id, 3);
    assert.equal(b.state.modal.type, 'env-review');
    assert.equal(b.state.envId, null);
    b.click('env-open');
    assert.equal(b.accountReadOnly(b.state), true);
    a.receiveEnvChanges();
    assert.equal(a.accountReadOnly(a.state), false);
    assert.equal(a.envSaved(id).sampleIndex, 0);
    assert.equal(b.envSaved(id).sampleIndex, 3);
    a.click('env-account', id);
    a.click('env-unlink', id, 3);
    a.click('env-account-confirm');
    b.receiveEnvChanges();
    assert.equal(b.state.envId, null);
    assert.equal(a.state.envId, id);
    assert.equal(b.canOpenEnvironment(id), false);
    b.goEnvironment(id);
    assert.equal(b.state.modal.expected, 3);
    b.click('env-check', null, 0);
    assert.equal(b.environmentModal(b.state, b.state.modal).title, 'Account mismatch');
    assert.equal(b.state.envId, null);
});

test('forgotten account is cleared on reload, with no fallback to linked accounts', () => {
    const local = storage(), session = storage(), a = tab(local, session);
    const id = 'contoso-prod';
    a.click('env-account', id);
    a.click('env-drop', id, 0);
    a.click('env-account-confirm');
    const b = tab(local, session);
    assert.equal(b.state.envId, null);
    assert.equal(b.envSaved(id).sampleIndex, null);
    b.goEnvironment(id);
    assert.equal(b.state.modal.type, 'env-accounts');
    assert.match(b.environmentModal(b.state, b.state.modal).body, /Support analyst/);
});

test('missing scenario target uses guest verification and only runs its callback after successful open', () => {
    const a = tab();
    let opened = 0;
    const id = 'northwind-uat';
    a.goEnvironment(id, () => opened++);
    assert.equal(a.state.modal.type, 'env-identities');
    a.click('env-check', null, 2);
    assert.equal(a.environmentModal(a.state, a.state.modal).title, 'Trace access denied');
    assert.equal(a.envCard(id), undefined);
    assert.equal(a.state.envId, 'contoso-prod');
    assert.equal(opened, 0);
    a.click('env-retry');
    a.click('env-check', null, 0);
    assert.match(a.environmentModal(a.state, a.state.modal).body, /Guest/);
    a.click('env-open');
    assert.equal(a.state.envId, id);
    assert.equal(opened, 1);
    assert.equal(a.state.environments.length, 8);
});

test('withdrawal blocks a tenant until approval and exact identity re-verification', () => {
    const a = tab(), id = 'contoso-prod';
    a.click('env-details', id);
    a.click('env-revoke');
    a.click('env-remove-commit');
    assert.equal(a.state.envId, null);
    assert.equal(a.canOpenEnvironment('contoso-sandbox'), false);
    assert.equal(a.canOpenEnvironment('fabrikam-dev'), true);
    a.goEnvironment(id);
    a.click('env-check', null, 0);
    assert.equal(a.state.modal.type, 'env-approval');
    a.click('env-request');
    a.click('env-approve');
    a.click('env-retry');
    a.click('env-check', null, 1);
    assert.equal(a.environmentModal(a.state, a.state.modal).title, 'Account mismatch');
    a.click('env-retry');
    a.click('env-check', null, 0);
    assert.equal(a.state.envId, null);
    a.click('env-open');
    assert.equal(a.state.envId, id);
    assert.equal(a.canOpenEnvironment('contoso-sandbox'), true);
});

test('configuration export, template allowlist, tenant checks and alias escaping', () => {
    const a = tab(), id = 'contoso-prod';
    const config = a.environmentTemplate(a.envSaved(id));
    assert.deepEqual(Object.keys(config).sort(), ['environmentUrl', 'kind', 'name', 'schemaVersion', 'tenantId']);
    const parse = extra => a.parseEnvironmentTemplate(JSON.stringify({...config, ...extra}));
    const draft = parse({accounts: [3], token: 'Secret', favorite: true});
    assert.deepEqual(Object.keys(draft).sort(), ['alias', 'env']);
    assert.equal(parse({schemaVersion: 3, tenantId: 'contoso'}).env.id, id);
    assert.throws(() => parse({tenantId: 'other'}), /tenant/);
    assert.throws(() => parse({environmentUrl: config.environmentUrl + '/other'}), /HTTPS/);
    assert.throws(() => parse({environmentUrl: 'http://contoso.crm4.dynamics.com'}), /HTTPS/);
    assert.throws(() => a.parseEnvironmentTemplate('a'.repeat(65537)), /64 KB/);
    a.click('env-edit', id);
    a.envInput({id: 'env-alias', value: '<em>West</em>'});
    a.click('env-save');
    assert.match(a.renderEnvironments(a.state), /&lt;em&gt;West/);
    a.click('env-test', id);
    assert.doesNotMatch(a.environmentModal(a.state, a.state.modal).title, /<em>/);
    assert.equal(a.envSaved(id).sampleIndex, 0);
    assert.equal(a.state.scopeGeneration, 0);
});

test('diagnostic checks are read-only, respect access preview and bound the activity log', () => {
    const a = tab(), id = 'contoso-prod';
    a.state.settings.preview = 'metadata';
    a.click('env-test', id);
    assert.match(a.environmentModal(a.state, a.state.modal).body, /Metadata only/);
    for (const [scenario, evidence] of [['unknown', /<small>Unknown/], ['empty', /no matching records/], ['denied', /<small>Trace read denied/]]) {
        a.envChange({id: 'env-check-case', value: scenario});
        assert.match(a.environmentModal(a.state, a.state.modal).body, evidence);
        assert.equal(a.canOpenEnvironment(id), true);
        assert.equal(a.envSaved(id).sampleIndex, 0);
    }
    assert.equal(a.state.scopeGeneration, 0);
    for (let i = 0; i < 75; i++) a.recordEnvAction('Test', a.envSaved(id), 0);
    assert.equal(a.envSession.book.activity.length, 50);
    assert.doesNotMatch(JSON.stringify(a.envSession.book.activity), /@|\.dynamics\.com|payload/);
});
