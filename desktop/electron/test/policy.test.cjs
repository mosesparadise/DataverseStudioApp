'use strict'
const test = require('node:test')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const os = require('node:os')
const path = require('node:path')
const {documentURL, link, viewerFiles, trustedSender, allowPermission, requestJSON} = require('../policy.cjs')

const scope = 'a2f1599d-e12b-4e76-bb3b-f99acd513304'
const traceId = '5fd862db-72b9-400f-b5fe-bb5c64414b64'
const send = (action, body = {}, smoke = false) => requestJSON({id: 1, action, body}, smoke)

test('only the original main frame at the exact packaged document may send requests', () => {
    const mainFrame = {url: documentURL}
    const web = {mainFrame, isDestroyed: () => false, getURL: () => documentURL}
    const event = {sender: web, senderFrame: mainFrame}
    assert.equal(trustedSender(event, web), true)
    for (const senderFrame of [null, {...mainFrame}, {url: 'https://viewer/index.html'}])
        assert.equal(trustedSender({...event, senderFrame}, web), false)
    assert.equal(trustedSender({...event, sender: {...web}}, web), false)
    mainFrame.url = documentURL + '#other'
    assert.equal(trustedSender(event, web), false)
    mainFrame.url = documentURL
    web.isDestroyed = () => true
    assert.equal(trustedSender(event, web), false)
})

test('only the focused viewer can write sanitized clipboard data, never read it', () => {
    const web = {isDestroyed: () => false, isFocused: () => true, getURL: () => documentURL}
    const window = {webContents: web, isDestroyed: () => false}
    const details = {requestingUrl: documentURL, isMainFrame: true}
    const write = 'clipboard-sanitized-write'
    assert.equal(allowPermission(window, web, write, details), true)
    for (const permission of ['clipboard-read', 'fileSystem', 'openExternal', 'media', 'fullscreen'])
        assert.equal(allowPermission(window, web, permission, details), false)
    assert.equal(allowPermission(window, web, write, {...details, isMainFrame: false}), false)
    assert.equal(allowPermission(window, web, write, {...details, requestingUrl: 'file:///a'}), false)
    assert.equal(allowPermission(window, {...web}, write, details), false)
    web.isFocused = () => false
    assert.equal(allowPermission(window, web, write, details), false)
})

test('local asset inventory excludes private files, unlisted paths and alternate origins', t => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'studio-electron-test-'))
    t.after(() => fs.rmSync(root, {recursive: true}))
    fs.mkdirSync(path.join(root, 'assets'))
    for (const file of ['index.html', 'config.json', 'assets/a-1.js', 'assets/a-2.css',
        'assets/app.js.map', 'assets/other.html', 'assets/photo.exe'])
        fs.writeFileSync(path.join(root, file), '')
    const files = viewerFiles(root)
    assert.equal(files.size, 3)
    assert.equal(files.get(documentURL).file, path.join(root, 'index.html'))
    assert.equal(files.get('studio://viewer/assets/a-1.js').type, 'text/javascript')
    for (const url of ['studio://viewer/assets/../config.json', 'studio://viewer/assets/a-2.css?x',
        'https://viewer/index.html', 'file:///index.html', 'studio://viewer/assets/app.js.map'])
        assert.equal(files.has(url), false)
})

test('manual review accepts all Studio schemes while Windows activation is limited to Electron', () => {
    for (const scheme of ['electron', 'avalonia', 'wpf']) {
        const url = 'dsv-' + scheme + '://trace/' + 'a'.repeat(64) + '/live/' + traceId
        assert.equal(link(url), scheme === 'electron')
        assert.ok(send('resolve', {link: url}))
        for (const invalid of [url + '?unexpected=value', url + '/more', 'https://viewer/', 'file:///app']) {
            assert.equal(link(invalid), false)
            assert.equal(send('resolve', {link: invalid}), undefined)
        }
    }
})

test('connection metadata can request a native prompt without carrying credentials', () => {
    const connect = {method: 'secret', remember: false, live: true}
    for (const method of ['microsoft', 'browser', 'secret', 'installed', 'pfx', 'reconnect'])
        assert.ok(send('connect', {...connect, method}))
    assert.ok(send('connect', {...connect, scope, remember: true}))
    for (const extra of [{token: 'invalid'}, {password: 'invalid'}, {certificatePath: 'invalid'},
        {scope: 'invalid'}, {method: 'other'}, {live: false}, {remember: 1}, {url: 'https://viewer/'}])
        assert.equal(send('connect', {...connect, ...extra}), undefined)
    assert.ok(send('forget', {live: true}))
    assert.equal(send('forget'), undefined)
})

test('only open the native setup dialog and never pass a connection string through IPC', () => {
    const setup = {method: 'connectionString', live: true, remember: false}
    assert.ok(send('connect', setup))
    assert.ok(send('connect', {...setup, scope}))
    for (const extra of [{connectionString: 'private'}, {clientSecret: 'private'}, {remember: true}, {tenant: scope}])
        assert.equal(send('connect', {...setup, ...extra}), undefined)
    assert.ok(send('removeEnvironment', {}))
    assert.ok(send('removeEnvironment', {scope}))
    assert.equal(send('removeEnvironment', {scope: 'bad'}), undefined)
    assert.equal(send('removeEnvironment', {url: 'untrusted'}), undefined)
    assert.equal(send('removeEnvironment', {}, true), undefined)
    assert.equal(send('connect', setup, true), undefined)
})

test('a sign-in preset only opens a new native setup dialog', () => {
    const setup = {method: 'connectionString', live: true, remember: false}
    for (const setupMethod of ['discover', 'discoverBrowser', 'microsoft', 'browser', 'secret', 'installed', 'pfx']) {
        const request = {...setup, setupMethod}
        assert.deepEqual(JSON.parse(send('connect', request)).body, request)
        assert.ok(send('connect', {...request, scope}))
        assert.equal(send('connect', request, true), undefined)
        for (const extra of [{method: setupMethod}, {method: 'saved', environmentId: scope}, {method: 'reconnect'},
            {method: 'changeAccess', environmentId: scope}, {environmentId: scope}, {remember: true}, {live: false},
            {url: 'private'}, {clientSecret: 'private'}, {accessLevel: 'Detail'}, {tenantId: scope}, {token: 'private'}])
            assert.equal(send('connect', {...request, ...extra}), undefined)
        assert.equal(send('forget', {setupMethod, live: true}), undefined)
        assert.equal(send('removeEnvironment', {setupMethod}), undefined)
    }
    for (const setupMethod of [null, 5, true, '', 'saved', 'changeAccess', 'reconnect', 'connectionString', 'private', ['secret']])
        assert.equal(send('connect', {...setup, setupMethod}), undefined)
    for (const method of ['discover', 'discoverBrowser'])
        assert.equal(send('connect', {...setup, method}), undefined)
})

test('trace access changes only open a native dialog for a saved environment', () => {
    const change = {method: 'changeAccess', live: true, remember: false}
    assert.equal(send('connect', change), undefined)
    const request = {...change, environmentId: traceId}
    assert.deepEqual(JSON.parse(send('connect', request)).body, request)
    assert.deepEqual(JSON.parse(send('connect', {...request, scope})).body, {...request, scope})
    assert.equal(send('connect', request, true), undefined)
    for (const extra of [{remember: true}, {live: false}, {environmentId: 'invalid'}, {scope: null},
        {setupMethod: 'discover'}, {accessLevel: 'Detail'}, {url: 'private'}, {token: 'private'}])
        assert.equal(send('connect', {...request, ...extra}), undefined)
})

test('connection cancellation takes no target and masking can only downgrade a specific workspace', () => {
    assert.ok(send('cancelConnect'))
    assert.equal(send('cancelConnect', {scope}), undefined)
    assert.equal(send('cancelConnect', {}, true), undefined)
    assert.ok(send('maskDetails', {scope}))
    assert.equal(send('maskDetails'), undefined)
    assert.equal(send('maskDetails', {scope, unmasked: true}), undefined)
    assert.equal(send('unmaskDetails', {scope}), undefined)
    assert.equal(send('detail', {scope, traceId, snapshotId: scope, field: 'messageblock', unmasked: true}), undefined)
})

test('link decisions require the specific review ID, never a replacement trace', () => {
    for (const action of ['confirm', 'cancel']) {
        assert.ok(send(action, {reviewId: scope}))
        assert.equal(send(action), undefined)
        assert.equal(send(action, {reviewId: 'not-a-guid'}), undefined)
        assert.equal(send(action, {reviewId: '00000000-0000-0000-0000-000000000000'}), undefined)
        assert.equal(send(action, {reviewId: scope, traceId}), undefined)
    }
})

test('trace requests remain bounded and scoped', () => {
    const search = {scope, typeName: 'Task', mode: 0, classify: true, minDepth: 1, minDurationMs: 0}
    assert.deepEqual(JSON.parse(send('search', search)).body, search)
    assert.ok(send('open', {scope, traceId, classify: false}))
    for (const field of ['messageblock', 'exceptiondetails'])
        assert.ok(send('detail', {scope, traceId, snapshotId: scope, field}))
    for (const body of [{}, {...search, query: 'invalid'}, {...search, stepId: {}},
        {...search, mode: NaN}, {...search, message: 'x'.repeat(20480)}])
        assert.equal(send('search', body), undefined)
    assert.equal(send('detail', {scope, traceId, snapshotId: scope, field: 'other'}), undefined)
    assert.equal(send('constructor'), undefined)
    assert.equal(requestJSON({id: -1, action: 'session', body: {}}), undefined)
})

test('saved environment requests carry an opaque ID and optional current scope only', () => {
    const environmentId = '90fa32cc-f4aa-43e4-b3a0-69e6a0aed51b'
    const saved = {method: 'saved', live: true, remember: false}
    for (const action of ['connect', 'removeEnvironment', 'forget']) {
        const fields = action === 'connect' ? saved : action === 'forget' ? {live: true} : {}
        const request = {...fields, environmentId}
        assert.deepEqual(JSON.parse(send(action, request)).body, request)
        assert.deepEqual(JSON.parse(send(action, {...request, scope})).body, {...request, scope})
        for (const extra of [{scope: null}, {scope: false}, {environmentId: null}, {environmentId: 'invalid'},
            {environmentId: '00000000-0000-0000-0000-000000000000'}, {scope: '00000000-0000-0000-0000-000000000000'},
            {clientSecret: 'private'}, {clientId: scope}, {url: 'https://untrusted.invalid'}, {accessLevel: 'Detail'}])
            assert.equal(send(action, {...request, ...extra}), undefined)
        assert.equal(send(action, request, true), undefined)
    }
    for (const method of ['secret', 'pfx', 'installed', 'microsoft', 'browser'])
        assert.ok(send('connect', {...saved, environmentId, method, remember: true}))
    assert.equal(send('connect', saved), undefined)
    for (const extra of [{remember: true}, {method: 'connectionString'}, {method: 'reconnect'}, {live: false}])
        assert.equal(send('connect', {...saved, environmentId, ...extra}), undefined)
    assert.equal(send('forget', {environmentId, live: false}), undefined)
    assert.equal(send('removeEnvironment', {environmentId, live: true}), undefined)
    assert.equal(send('detail', {scope, traceId, snapshotId: scope, field: 'messageblock', environmentId}), undefined)
})

test('smoke accepts only startup checks and cannot request sign-in or a trace', () => {
    assert.ok(send('session', {}, true))
    assert.ok(send('ready', {}, true))
    assert.ok(send('finish', {checks: ['emptySession']}, true))
    assert.equal(send('finish', {checks: ['emptySession']}), undefined)
    assert.equal(send('finish', {checks: [], error: 'unexpected'}, true), undefined)
    const cyclic = []
    cyclic.push(cyclic)
    assert.equal(send('finish', {checks: cyclic}, true), undefined)
    assert.equal(send('connect', {method: 'browser', remember: false, live: true}, true), undefined)
    assert.equal(send('search', {scope}, true), undefined)
})
