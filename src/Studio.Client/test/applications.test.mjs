import test from 'node:test';
import assert from 'node:assert/strict';
import {
    sameTarget, availableOptions, allowedLevels, credentialKinds, canManageRecipient, reopenId,
    credential, maxCertificateBytes, appOrigin, connectionMethods
} from '../src/applications.ts';

const tenantId = '22222222-1111-1111-1111-111111111111';
const organizationId = '33333333-1111-1111-1111-111111111111';
const correlationId = '55555555-1111-1111-1111-111111111111';
const direct = {tenantId, organizationId, url: 'https://north.crm.dynamics.com', method: 'direct',
    clientId: 'application', scope: 'active', correlationId, credentialId: 'saved'};
const owner = {tenantId, objectId: 'owner'};
const options = [{...direct, kind: 'secret', id: 'saved', shared: false}, {...direct, kind: 'pfx', id: 'shared', shared: true},
    {...direct, kind: 'pfx', id: 'another', shared: true, organizationId: 'different'}];
const apps = {enabled: true, options, installed: false, vault: false, remember: true};

test('reopen carries only a correlation for the exact verified target', () => {
    const other = {...direct, clientId: 'different', url: 'https://NORTH.crm.dynamics.com/'};
    assert.equal(sameTarget(direct, other), true);
    assert.equal(reopenId(direct, other), correlationId);
    for (const key of ['tenantId', 'organizationId', 'url']) {
        assert.equal(reopenId(direct, {...other, [key]: 'different'}), undefined);
    }
    for (const id of [null, 'detail', '', '00000000-0000-0000-0000-000000000000']) {
        assert.equal(reopenId({...direct, correlationId: id}, other), undefined);
    }
    assert.equal(reopenId(undefined, other), undefined);
});

test('reconnect cannot fall back to Microsoft, different client or another saved credential', () => {
    assert.deepEqual(connectionMethods(direct, 'switch', apps), ['microsoft', 'direct', 'assigned']);
    assert.deepEqual(connectionMethods(direct, 'reconnect', apps), ['direct']);
    assert.deepEqual(connectionMethods(direct, 'open', undefined), []);
    assert.deepEqual(connectionMethods(null, 'open', undefined), ['microsoft']);
    assert.deepEqual(availableOptions(apps, direct, 'reconnect', 'direct').map(x => x.id), ['saved']);
    assert.deepEqual(availableOptions(apps, {...direct, clientId: 'x'}, 'reconnect', 'direct'), []);
    assert.deepEqual(availableOptions(apps, {...direct, credentialId: null}, 'reconnect', 'direct'), []);
    assert.deepEqual(availableOptions(apps, direct, 'switch', 'assigned').map(x => x.id), ['shared']);
    assert.equal(availableOptions(apps, null, 'open', 'assigned').length, 2);
});

test('credential fields never cross methods and host capabilities constrain signers', async () => {
    assert.deepEqual(credentialKinds(apps), ['secret', 'pfx']);
    assert.deepEqual(credentialKinds({...apps, installed: true, vault: true}), ['secret', 'pfx', 'installed', 'vault']);
    const inputs = {secret: '  synthetic  ', password: 'synthetic', reference: 'approved', file: new Blob(['dummy'])};
    assert.deepEqual(await credential('secret', inputs), {kind: 'secret', secret: inputs.secret});
    assert.deepEqual(await credential('pfx', inputs), {kind: 'pfx', pfx: 'ZHVtbXk=', password: 'synthetic'});
    for (const kind of ['vault', 'installed']) {
        assert.deepEqual(await credential(kind, inputs), {kind, reference: 'approved'});
    }
    for (const file of [undefined, new Blob(), new Blob([new Uint8Array(maxCertificateBytes + 1)])]) {
        await assert.rejects(credential('pfx', {...inputs, file}), /256 KiB/);
    }
    await assert.rejects(credential('pfx', {...inputs, password: ''}), /password/i);
});

test('rollout switches hide disabled methods, even for previously saved cards', () => {
    const limited = {...apps, secret: false, pfx: false, installed: false, vault: true};
    assert.deepEqual(credentialKinds(limited), ['vault']);
    assert.deepEqual(credentialKinds({...limited, vault: false}), []);
    assert.deepEqual(connectionMethods(null, 'open', {...limited, direct: false}), ['microsoft', 'assigned']);
    assert.deepEqual(connectionMethods(direct, 'reconnect', {...limited, direct: false}), []);
    assert.deepEqual(connectionMethods(null, 'open', {...limited, assigned: false}), ['microsoft', 'direct']);
    assert.deepEqual(connectionMethods(null, 'open', {...limited, unavailable: true}), ['microsoft']);
    assert.deepEqual(availableOptions({...apps, assigned: false}, null, 'open', 'assigned'), []);
    assert.deepEqual(availableOptions({...apps, options: [], personal: options}, null, 'open', 'direct'), []);
});

test('URL input accepts only a bare HTTPS origin', () => {
    assert.equal(appOrigin(direct.url + '/'), true);
    for (const bad of ['http://host', 'https://user@host', 'https://host:80', direct.url + '/api', direct.url + '?x=1', direct.url + '#fragment']) {
        assert.equal(appOrigin(bad), false);
    }
});

test('manager is limited to their own assigned ceiling and cannot grant themselves', () => {
    const grant = {...owner, clientId: 'app', level: 'Classify', manager: true};
    const state = {administrator: false, grants: [grant]};
    assert.deepEqual(allowedLevels(state, owner, 'app'), ['Metadata', 'Classify']);
    assert.deepEqual(allowedLevels(state, owner, 'other'), []);
    assert.deepEqual(allowedLevels({...state, administrator: true}, owner, 'other'), ['Metadata', 'Classify', 'Detail']);
    assert.equal(canManageRecipient(state, owner, grant), false);
    assert.equal(canManageRecipient(state, owner, {...grant, manager: false}), false);
    assert.equal(canManageRecipient(state, owner, {...grant, manager: false, objectId: 'other'}), true);
    assert.equal(canManageRecipient(state, owner, {...grant, objectId: 'other'}), false);
    assert.equal(canManageRecipient(state, owner, {...grant, manager: false, objectId: 'peer', level: 'Detail'}), false);
});
