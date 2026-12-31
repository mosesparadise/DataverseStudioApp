import assert from 'node:assert/strict'
import {readdir} from 'node:fs/promises'
import {join} from 'node:path'
import {test} from 'node:test'
import {fileURLToPath} from 'node:url'
import {chromium} from 'playwright'

// Fixtures belong only to this test process. The renderer receives the field authorized
// by DesktopSession, whose actual masking and authorization are tested in .NET.
const origin = 'https://studio.test'
const dist = fileURLToPath(new URL('../ui/dist/', import.meta.url))
const id = n => '00000000-0000-4000-a000-' + String(n).padStart(12, '0')
const correlationId = id(1)
const root = {
    id: id(2), requestId: id(3), correlationId, typeName: 'Tests.CheckOrder', entity: 'order',
    message: 'Create', depth: 1, mode: 0, durationMs: 150, startedAt: '2025-03-09T16:00:00.000Z'
}
const child = {
    ...root, id: id(4), requestId: id(5), typeName: 'Tests.CheckLine', entity: 'orderline',
    message: 'Update', depth: 2, durationMs: 50, startedAt: '2025-03-09T16:00:00.010Z'
}
const exception = [
    'Microsoft.Xrm.Sdk.InvalidPluginExecutionException: Order line rejected',
    'ErrorCode: -2147220891',
    '---> System.InvalidOperationException: Missing reference [redacted]',
    ...Array.from({length: 72}, (_, i) => '   at Tests.OrderStep' + i + '.Execute(IServiceProvider provider)'),
    '   at Tests.EndOfStack.Execute()'
].join('\n')
const message = [
    '[12:03:04] [INFO] Inspecting order [redacted]',
    '[12:03:05] [WARN] Missing reference',
    ...Array.from({length: 64}, (_, i) => '[DEBUG] Reviewing item ' + i),
    '[ERROR] Stopped before update'
].join('\n')

function makeHost({unmasked = false} = {}) {
    let scope = null, snapshotId
    let revision = 10
    const calls = []
    const workspaces = () => scope ? [{
        id: id(6), tenantId: id(7), organizationId: id(6), url: origin, name: 'Renderer test',
        scope, live: true, method: 'microsoft', account: 'Unit ' + scope.slice(-2),
        capabilities: {detail: true, classify: true, unmasked}, capture: 'all', kind: 'unknown'
    }] : []
    const state = () => ({
        candidate: 'Electron', automation: false, liveConfigured: true, environmentName: 'Renderer test',
        canSignIn: true, canUseApplication: false, remembered: false, active: scope, workspaces: workspaces()
    })
    function handle({action, body}) {
        calls.push({action, body})
        if (action === 'session') return state()
        if (action === 'ready') return {}
        if (action === 'connect') {
            assert.deepEqual(body, {method: 'microsoft', live: true, remember: false, ...(scope ? {scope} : {})})
            scope = id(++revision)
            snapshotId = undefined
            return state()
        }
        if (action === 'signout') {
            scope = null
            snapshotId = undefined
            return state()
        }
        assert.ok(scope)
        assert.equal(body.scope, scope)
        if (action === 'maskDetails') {
            assert.ok(unmasked)
            assert.deepEqual(body, {scope})
            unmasked = false
            scope = id(++revision)
            snapshotId = undefined
            return state()
        }
        const rows = [root, child].map(row => ({...row, hasException: body.classify ? row === child : null}))
        if (action === 'search') {
            const hits = rows.filter(row => (!body.typeName || body.typeName === row.typeName) &&
                body.from <= row.startedAt && row.startedAt < body.to)
            return {rows: hits, limited: false, warnings: []}
        }
        if (action === 'open') {
            assert.equal(body.correlationId, correlationId)
            snapshotId = id(++revision)
            return {
                rows, snapshotId, warnings: [], partial: false, links: [],
                operations: rows.map(({requestId, message, entity, id}) => ({requestId, message, entity, rowIds: [id]})),
                metrics: {executionCount: 2, requestCount: 2, maxDepth: 2, syncWindowMs: 150, syncCoveredMs: 150,
                    exceptionCount: body.classify ? 1 : null, classifiedCount: body.classify ? 2 : 0}
            }
        }
        assert.equal(action, 'detail')
        assert.ok(snapshotId)
        assert.equal(body.snapshotId, snapshotId)
        assert.equal(body.traceId, child.id)
        assert.ok(['messageblock', 'exceptiondetails'].includes(body.field))
        assert.deepEqual(Object.keys(body).sort(), ['field', 'scope', 'snapshotId', 'traceId'])
        const text = body.field === 'messageblock' ? message : exception
        return unmasked ? {state: 'available', unmasked, text: text.replace('[redacted]', 'sensitive-fixture@example.test')} :
            {state: 'available', text}
    }
    return {calls, handle}
}

async function mount(t, host = makeHost()) {
    const assets = new Map([['/index.html', join(dist, 'index.html')]])
    for (const file of await readdir(join(dist, 'assets')))
        if (/^[\w-]+\.(js|css)$/.test(file)) assets.set('/assets/' + file, join(dist, 'assets', file))
    const browser = await chromium.launch({headless: true, executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH})
    t.after(() => browser.close())
    const page = await browser.newPage({viewport: {width: 1450, height: 850}, serviceWorkers: 'block',
        reducedMotion: 'reduce', timezoneId: 'America/New_York'})
    await page.clock.setFixedTime(new Date('2025-03-10T14:00:00Z'))
    page.setDefaultTimeout(6000)
    const errors = []
    page.on('pageerror', error => errors.push(error.message))
    // No server or network access. Fulfill only the production build's HTML, JS and CSS.
    await page.route('**/*', route => {
        const url = new URL(route.request().url())
        const path = url.origin === origin && assets.get(url.pathname)
        if (path) return route.fulfill({path})
        errors.push('Unexpected request ' + url.origin + url.pathname)
        return route.abort()
    })
    await page.exposeFunction('handleTestRequest', async request => {
        try { return {id: request.id, result: await host.handle(request)} }
        catch (e) { errors.push(e.message); return {id: request.id, error: 'Invalid test request'} }
    })
    await page.addInitScript(() => {
        let receive
        window.activateStudioLink = link => receive({data: {event: 'link', link}})
        window.studioDesktop = {
            addEventListener(type, listener) { if (type === 'message') receive = listener },
            async postMessage(request) { receive({data: await window.handleTestRequest(request)}) }
        }
    })
    await page.goto(origin + '/index.html')
    return {page, calls: host.calls, errors}
}

const button = (root, name) => root.getByRole('button', {name, exact: typeof name === 'string'})

const activate = (page, traceId) => page.evaluate(link => window.activateStudioLink(link),
    'dsv-wpf://trace/' + 'a'.repeat(64) + '/live/' + traceId)

test('an activation during identity change cannot keep the former unmasked account on screen', async t => {
    const host = makeHost({unmasked: true}), handle = host.handle
    const started = Promise.withResolvers(), release = Promise.withResolvers()
    let previous, switched, resolvedWith
    host.handle = async req => {
        if (req.action === 'connect') {
            if (!previous) return previous = handle(req)
            started.resolve()
            await release.promise
            switched = handle(req)
            switched.workspaces[0].capabilities.unmasked = false
            return switched
        }
        if (req.action === 'resolve') {
            resolvedWith = switched || previous
            return {...resolvedWith, linkError: 'Not available in this environment.'}
        }
        return handle(req)
    }
    const {page, errors} = await mount(t, host)
    await button(page, 'Sign in to Renderer test').click()
    const inspector = page.getByRole('region', {name: 'Selected execution details'})
    await button(page, 'CheckLine').click()
    await button(inspector, 'Trace messages').click()
    await inspector.getByRole('region', {name: 'Unmasked trace messages'}).waitFor()
    await button(page, 'Connect an identity').click()
    await button(page.getByRole('dialog', {name: 'Connect an identity'}), 'Connect').click()
    await started.promise
    await activate(page, child.id)
    await page.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))))
    release.resolve()
    const dialog = page.getByRole('dialog', {name: 'Link unavailable'})
    await dialog.waitFor()
    assert.equal(resolvedWith, switched)
    await button(dialog, 'Close').click()
    await page.locator('header.d-topbar').getByText('Masked details', {exact: true}).waitFor()
    const body = await page.locator('body').textContent()
    assert.ok(body.includes(switched.workspaces[0].account))
    assert.ok(!body.includes(previous.workspaces[0].account))
    assert.ok(!body.includes('sensitive-fixture@example.test'))
    assert.deepEqual(errors, [])
})

test('cold requests wait for sign-in and subsequent activations each require their own review', async t => {
    const host = makeHost(), handle = host.handle
    let row, reviewId, connected
    const decisions = []
    const review = () => ({...connected, pendingLink: {
        name: 'Renderer test', account: connected.workspaces[0].account, traceId: row, reviewId
    }})
    host.handle = req => {
        if (req.action === 'resolve') {
            assert.equal(row, undefined)
            row = req.body.link.split('/').at(-1)
            reviewId = row === root.id ? id(701) : id(702)
            return connected ? review() : {...handle({action: 'session'}), waitingLinkId: id(700)}
        }
        if (req.action === 'connect') {
            connected = handle(req)
            return review()
        }
        if (req.action === 'cancel' || req.action === 'confirm') {
            assert.deepEqual(req.body, {reviewId})
            decisions.push([req.action, row])
            row = undefined
            return connected
        }
        return handle(req)
    }
    const {page, calls, errors} = await mount(t, host)
    await button(page, 'Sign in to Renderer test').waitFor()
    await activate(page, root.id)
    await button(page, 'Dismiss link').waitFor()
    assert.ok(!calls.some(c => ['connect', 'open', 'detail'].includes(c.action)))
    await button(page, 'Sign in to Renderer test').click()
    const dialog = page.getByRole('dialog', {name: 'Review investigation'})
    await dialog.getByText(root.id, {exact: true}).waitFor()
    await activate(page, child.id)
    await button(dialog, 'Cancel').click()
    await dialog.getByText(child.id, {exact: true}).waitFor()
    await button(dialog, 'Open investigation').click()
    await dialog.waitFor({state:'hidden'})
    assert.deepEqual(decisions, [['cancel', root.id], ['confirm', child.id]])
    assert.deepEqual(errors, [])
})

// A native setup dialog returns only its verified state. The renderer never sees the pasted input.
function setupHost({locked = false, choices = []} = {}) {
    const calls = []
    let saved = null, current = locked ? 'Managed' : null, scope = null, attempts = 0
    const state = () => ({
        candidate: 'WPF', automation: false, liveConfigured: !!current, configLocked: locked,
        environmentName: current, savedEnvironment: !!saved, savedEnvironmentName: saved,
        temporaryEnvironment: !!current && current !== saved && !locked,
        canSignIn: !!current, canUseApplication: !!current, remembered: false, active: scope,
        workspaces: scope ? [{
            id: scope, tenantId: id(7), organizationId: scope, url: origin, name: current,
            scope, live: true, method: 'microsoft', account: 'Renderer test',
            capabilities: {detail: false, classify: false}, capture: 'unknown', kind: 'unknown'
        }] : []
    })
    return {calls, handle({action, body}) {
        calls.push({action, body})
        const expectedScope = scope ? {scope} : {}
        if (action === 'session') return state()
        if (action === 'ready') return {}
        if (action === 'search') {
            assert.ok(scope)
            assert.equal(body.scope, scope)
            return {rows: [], warnings: [], limited: false}
        }
        if (action === 'connect') {
            assert.equal(locked, false)
            const setupMethod = choices[attempts]
            assert.deepEqual(body, {method: 'connectionString', live: true, remember: false,
                ...(setupMethod ? {setupMethod} : {}), ...expectedScope})
            current = ++attempts === 1 ? (saved = 'Saved target') : 'Temporary target'
            scope = id(100 + attempts)
            return state()
        }
        if (action === 'removeEnvironment') {
            assert.ok(saved)
            assert.deepEqual(body, expectedScope)
            saved = null
        } else assert.equal(action, 'signout')
        scope = null
        current = saved
        return state()
    }}
}

test('Add environment offers all authentication methods and passes only a method hint to the native dialog',
    {timeout: 30000}, async t => {
    const choices = [
        ['Microsoft account', 'discover'], ['Microsoft in browser', 'discoverBrowser'],
        ['Microsoft account with URL', 'microsoft'], ['Microsoft in browser with URL', 'browser'],
        ['Client secret', 'secret'],
        ['Installed certificate', 'installed'], ['PFX file', 'pfx'], ['Paste a connection string', undefined]
    ]
    const {page, calls, errors} = await mount(t, setupHost({choices: choices.map(([, method]) => method)}))
    const add = button(page, 'Add environment')
    const dialog = page.getByRole('dialog', {name: 'Add environment', exact: true})
    const enterUrl = dialog.getByText('Environment missing? Enter its URL', {exact: true})
    await add.click()
    await dialog.getByText(/without entering a URL/).waitFor()
    await button(dialog, 'Microsoft account').waitFor()
    assert.equal(await button(dialog, 'Microsoft account with URL').count(), 0)
    await enterUrl.click()
    for (const [label] of choices) await button(dialog, label).waitFor()
    assert.equal(await dialog.locator('input, textarea, select').count(), 0)
    for (const width of [360, 760, 1024, 1450]) {
        await page.setViewportSize({width, height: width === 360 ? 480 : 850})
        assert.equal(await dialog.locator('.modal-body').evaluate(el => el.scrollWidth <= el.clientWidth + 1), true)
    }
    await page.keyboard.press('Escape')
    await dialog.waitFor({state: 'hidden'})
    assert.ok(calls.every(c => c.action !== 'connect'))
    for (const [label] of choices) {
        await add.click()
        if (label.endsWith('with URL')) await enterUrl.click()
        await button(dialog, label).click()
        await dialog.waitFor({state: 'hidden'})
        await button(page, 'Environments').click()
    }
    assert.equal(calls.filter(c => c.action === 'connect').length, choices.length)
    assert.deepEqual(errors, [])
})

test('failed discovery keeps the current investigation and offers direct Microsoft sign-in by URL', async t => {
    const host = setupHost({choices: ['discover']})
    const request = host.handle
    host.handle = data => {
        if (data.action === 'connect' && data.body.setupMethod === 'discoverBrowser') {
            assert.deepEqual(data.body, {method: 'connectionString', setupMethod: 'discoverBrowser',
                live: true, remember: false, scope: id(101)})
            throw new Error('Discovery failed')
        }
        return request(data)
    }
    const {page, calls, errors} = await mount(t, host)
    await button(page, 'Add environment').click()
    await button(page, 'Microsoft account').click()
    await page.getByLabel('Search traces').fill('Keep my investigation')
    await button(page, 'Environments').click()
    await button(page, 'Add environment').click()
    await button(page, 'Microsoft in browser').click()
    const dialog = page.getByRole('dialog', {name: 'Add environment', exact: true})
    await dialog.getByRole('alert').waitFor()
    await dialog.getByText('Environment missing? Enter its URL', {exact: true}).click()
    await button(dialog, 'Microsoft in browser with URL').waitFor()
    await button(dialog, 'Close dialog').click()
    await button(page, 'Trace Explorer').click()
    assert.equal(await page.getByLabel('Search traces').inputValue(), 'Keep my investigation')
    assert.deepEqual(calls.filter(c => c.action === 'connect').map(c => c.body.setupMethod), ['discover'])
    assert.deepEqual(errors, ['Discovery failed'])
})

test('pending discovery can be cancelled and retried without ending the current session', async t => {
    const host = setupHost({choices: ['discover', 'discoverBrowser']})
    const request = host.handle
    let interrupt, cancellations = 0
    host.handle = data => {
        if (data.action === 'connect' && data.body.scope && data.body.setupMethod === 'discover')
            return new Promise((_, reject) => { interrupt = reject })
        if (data.action === 'cancelConnect') {
            assert.deepEqual(data.body, {})
            cancellations++
            interrupt(new Error('Discovery cancelled'))
            return {}
        }
        return request(data)
    }
    const {page, calls, errors} = await mount(t, host)
    await button(page, 'Add environment').click()
    await button(page, 'Microsoft account').click()
    await page.getByLabel('Search traces').fill('Keep this search')
    await button(page, 'Environments').click()
    await button(page, 'Add environment').click()
    const dialog = page.getByRole('dialog', {name: 'Add environment', exact: true})
    await button(dialog, 'Microsoft account').click()
    assert.equal(await button(dialog, 'Microsoft in browser').isDisabled(), true)
    await button(dialog, 'Cancel connection').click()
    await dialog.getByRole('alert').waitFor()
    assert.equal(cancellations, 1)
    await button(dialog, 'Close dialog').click()
    await button(page, 'Trace Explorer').click()
    assert.equal(await page.getByLabel('Search traces').inputValue(), 'Keep this search')
    await button(page, 'Environments').click()
    await button(page, 'Add environment').click()
    await button(dialog, 'Microsoft in browser').click()
    await page.getByLabel('Search traces').waitFor()
    assert.equal(calls.findLast(c => c.action === 'connect').body.scope, id(101))
    assert.deepEqual(errors, ['Discovery cancelled'])
})

test('first connection, session-only switch, removal and sign-out use native commands without credentials', {timeout: 30000}, async t => {
    const {page, calls, errors} = await mount(t, setupHost())
    const setup = button(page, 'Add environment')
    const paste = button(page, 'Paste a connection string')
    const remove = button(page, 'Remove saved environment')
    const environments = button(page, 'Environments')
    const signedOut = page.getByRole('heading', {name: 'Connect to Dataverse'})
    await signedOut.waitFor()
    assert.ok(await setup.isEnabled())
    assert.equal(await page.locator('input, textarea').count(), 0)
    await setup.click()
    await page.getByText('Connection string examples').click()
    assert.deepEqual((await page.locator('details code').allTextContents()).map(s => s.split(';')[0]),
        ['AuthType=OAuth', 'AuthType=ClientSecret', 'AuthType=Certificate'])
    assert.ok(calls.every(c => c.action === 'session' || c.action === 'ready'))
    await paste.click()
    await environments.click()
    await page.getByRole('heading', {name: 'Saved target'}).waitFor()
    await setup.click()
    await paste.click()
    await environments.click()
    await page.getByRole('heading', {name: 'Temporary target'}).waitFor()
    await page.getByText('Session only.', {exact: true}).waitFor()
    assert.equal(await button(page, /Change trace access/).count(), 0)
    await button(page.locator('main'), 'Connect an identity').click()
    const dialog = page.getByRole('dialog', {name: 'Connect an identity'})
    await button(dialog, 'Add environment').click()
    const choose = page.getByRole('dialog', {name: 'Add environment', exact: true})
    await button(choose, 'Microsoft account').waitFor()
    await button(choose, 'Close dialog').click()
    await dialog.getByLabel('Sign-in method').selectOption('secret')
    await dialog.getByText(/Save the environment first/).waitFor()
    assert.equal(await dialog.getByRole('checkbox').count(), 0)
    await button(dialog, 'Cancel').click()
    await button(page, 'Sign out').click()
    await button(page, 'Sign in to Saved target').waitFor()
    await remove.click()
    await button(page, 'Cancel').click()
    assert.equal(calls.filter(c => c.action === 'removeEnvironment').length, 0)
    await setup.click()
    await paste.click()
    await environments.click()
    await remove.click()
    const confirmation = page.getByRole('dialog', {name: 'Remove saved environment?'})
    await confirmation.getByText('Saved target', {exact: true}).waitFor()
    await confirmation.getByText('Temporary target', {exact: true}).waitFor()
    await button(confirmation, 'Remove from this device').click()
    await signedOut.waitFor()
    assert.equal(await remove.count(), 0)
    assert.equal(await page.getByText(/Saved target|Temporary target/).count(), 0)
    assert.equal(calls.filter(c => c.action === 'removeEnvironment').length, 1)
    assert.deepEqual(errors, [])
})

test('managed launch settings do not allow native environment changes', async t => {
    const {page, calls, errors} = await mount(t, setupHost({locked: true}))
    await button(page, 'Sign in to Managed').waitFor()
    await button(page, 'Other sign-in options').click()
    await page.getByRole('dialog', {name: 'Connect an identity'}).waitFor()
    assert.equal(await page.locator('[data-test=add-environment]').count(), 0)
    assert.equal(await button(page, 'Remove saved environment').count(), 0)
    assert.equal(await button(page, /Change trace access/).count(), 0)
    assert.ok(calls.every(c => c.action === 'session' || c.action === 'ready'))
    assert.deepEqual(errors, [])
})

function catalogHost({sessionWarning} = {}) {
    const calls = []
    let revision = 200, scope = null
    const entries = [
        ['Sales', 'sales-west', false, true], ['Operations', 'production', true, true],
        ['Finance', 'finance', true, false], ['Sales', 'sales-east', false, false]
    ].map(([name, host, application, remembered], i) => ({
        name, host: host + '.crm.dynamics.com', application, remembered, id: id(i + 40), clientId: id(i + 50),
        accessLevel: i === 0 ? 'Detail' : 'Metadata', browser: i === 3
    }))
    let selected = entries[0]
    const state = () => ({
        candidate: 'Avalonia', automation: false, liveConfigured: !!selected, configLocked: false,
        savedEnvironment: !!entries.length, environments: entries, selectedEnvironmentId: selected?.id,
        canSignIn: !!selected && !selected.application, canUseApplication: !!selected?.application,
        remembered: selected?.application && selected.remembered, active: scope,
        workspaces: scope ? [{
            id: selected.id, tenantId: id(7), organizationId: selected.id, url: 'https://' + selected.host,
            name: selected.name, account: selected.application ? 'Application user' : 'Microsoft account',
            method: selected.application ? 'direct' : 'microsoft', scope, live: true,
            capabilities: {detail: selected.accessLevel === 'Detail', classify: selected.accessLevel !== 'Metadata'},
            capture: 'unknown', kind: 'unknown'
        }] : []
    })
    return {entries, calls, handle({action, body}) {
        calls.push({action, body})
        if (action === 'session') return state()
        if (action === 'ready') return {}
        if (action === 'search') {
            assert.equal(body.scope, scope)
            return {rows: [], warnings: [], limited: false}
        }
        if (action === 'signout') {
            if (!selected.application && !sessionWarning) selected.remembered = false
            scope = null
            return {...state(), sessionWarning}
        }
        const item = entries.find(e => e.id === body.environmentId)
        assert.ok(item)
        const reference = {environmentId: item.id, ...(scope ? {scope} : {})}
        if (action === 'connect') {
            const {method, remember} = body
            assert.deepEqual(body, {method, remember, live: true, ...reference})
            assert.ok(['saved', 'changeAccess'].includes(method) ? !remember && (!item.application || item.remembered) :
                item.application ? ['secret', 'pfx', 'installed'].includes(method) : ['browser', 'microsoft'].includes(method))
            if (method === 'changeAccess') item.accessLevel = item.accessLevel === 'Detail' ? 'Classify' : 'Detail'
            if (remember) item.remembered = true
            selected = item
            scope = id(++revision)
        } else {
            if (action === 'forget') {
                assert.deepEqual(body, {live: true, ...reference})
                item.remembered = false
            } else {
                assert.equal(action, 'removeEnvironment')
                assert.deepEqual(body, reference)
                entries.splice(entries.indexOf(item), 1)
            }
            if (item === selected) {
                scope = null
                selected = entries[0]
            }
        }
        return state()
    }}
}

test('changing trace access opens the native chooser for a saved target and refreshes capabilities only on success',
    {timeout: 30000}, async t => {
    const host = catalogHost()
    const request = host.handle
    let cancelOnce = true
    host.handle = data => {
        if (data.action === 'connect' && data.body.method === 'changeAccess' && cancelOnce) {
            cancelOnce = false
            throw new Error('Expected cancelled access change')
        }
        return request(data)
    }
    const {page, calls, errors} = await mount(t, host)
    const footer = page.locator('footer.d-status')
    await button(page, 'Reconnect Operations').click()
    await footer.getByText(/Metadata only is selected.*without requesting/).waitFor()
    await page.getByLabel('Search traces').fill('Current investigation')
    await button(page, 'Change trace access · Metadata only').click()
    await page.getByRole('alert').waitFor()
    assert.equal(await page.getByLabel('Search traces').inputValue(), 'Current investigation')
    assert.ok(calls.every(c => c.action !== 'detail'))
    await button(footer, 'Change trace access').click()
    await button(page, 'Change trace access · Masked details').waitFor()
    assert.equal(await page.getByLabel('Search traces').inputValue(), '')
    assert.deepEqual(calls.findLast(c => c.action === 'connect').body,
        {environmentId: id(41), live: true, scope: id(201), method: 'changeAccess', remember: false})
    await button(page, 'Switch environment').click()
    await button(page, 'Sign-in options for Operations').click()
    const dialog = page.getByRole('dialog', {name: 'Connect an identity'})
    await button(dialog, 'Change trace access').click()
    await footer.getByText(/Exception status is selected/).waitFor()
    assert.deepEqual(calls.findLast(c => c.action === 'connect').body,
        {environmentId: id(41), live: true, scope: id(202), method: 'changeAccess', remember: false})
    assert.ok(host.entries[1].remembered)
    await button(page, 'Sign out').click()
    await button(page.getByRole('listitem', {name: /sales-east/}), 'Sign-in options for Sales').click()
    await button(dialog, 'Change trace access').click()
    await button(page, 'Change trace access · Masked details').waitFor()
    assert.deepEqual(calls.findLast(c => c.action === 'connect').body,
        {environmentId: id(43), live: true, method: 'changeAccess', remember: false})
    assert.equal(host.entries[3].remembered, false)
    assert.deepEqual(errors, ['Expected cancelled access change'])
})

test('the saved list refreshes, searches and switches by ID while preserving the active scope on unrelated changes',
    {timeout: 30000}, async t => {
    const host = catalogHost()
    const {page, calls, errors} = await mount(t, host)
    const list = page.getByRole('region', {name: 'Saved environments'})
    const item = key => list.getByRole('listitem', {name: new RegExp(key)})
    const filter = list.getByRole('searchbox')
    await item('sales-west').getByText('Last used').waitFor()
    for (const width of [360, 760, 1024, 1450]) {
        await page.setViewportSize({width, height: 850})
        assert.ok(await list.evaluate(el => el.scrollWidth <= el.clientWidth), 'List overflow at ' + width)
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
    }
    host.entries[2].name = 'Consumer services'
    await button(list, 'Refresh saved environments').click()
    await item('Consumer services').waitFor()
    assert.equal(await page.getByRole('alert').count(), 0)
    await filter.fill('no result')
    await list.getByText(/No saved environments/).waitFor()
    await filter.fill(id(50))
    assert.equal(await list.getByRole('listitem').count(), 1)
    await button(item('sales-west'), 'Reconnect Sales').click()
    const switcher = button(page, 'Switch environment')
    await switcher.click()
    const switchDialog = page.getByRole('dialog', {name: 'Switch environment'})
    await button(switchDialog, 'Add environment').click()
    const chooseDialog = page.getByRole('dialog', {name: 'Add environment', exact: true})
    await button(chooseDialog, 'Client secret').waitFor()
    await button(chooseDialog, 'Close dialog').click()
    await button(switchDialog, 'Close dialog').click()
    await switcher.waitFor()
    const lastConnect = () => calls.findLast(c => c.action === 'connect').body
    assert.deepEqual(lastConnect(), {environmentId: id(40), live: true, method: 'saved', remember: false})
    await page.getByLabel('Search traces').fill('old search')
    await switcher.click()
    await item('sales-west').getByText('Active').waitFor()
    await filter.fill('PRODUCTION')
    await button(item('production'), 'Switch to Operations').click()
    await page.getByRole('dialog').waitFor({state: 'hidden'})
    assert.deepEqual(lastConnect(), {environmentId: id(41), live: true, scope: id(201), method: 'saved', remember: false})
    assert.equal(await page.getByLabel('Search traces').inputValue(), '')
    await button(page, 'Environments').click()
    await item('production').getByText('Active').waitFor()
    await button(item('sales-west'), 'Sign-in options for Sales').click()
    await button(page, 'Forget remembered credential').click()
    const forget = page.getByRole('dialog', {name: 'Forget saved credential?'})
    assert.doesNotMatch(await forget.innerText(), /closes your current workspace/)
    await button(forget, 'Forget credential').click()
    await item('production').getByText('Active').waitFor()
    assert.deepEqual(calls.findLast(c => c.action === 'forget').body, {environmentId: id(40), scope: id(202), live: true})
    await button(item('sales-east'), 'Remove Sales').click()
    const confirm = page.getByRole('dialog', {name: 'Remove saved environment?'})
    await confirm.getByText(/sales-east\.crm/).waitFor()
    assert.doesNotMatch(await confirm.innerText(), /closes your current workspace/)
    await button(confirm, 'Remove from this device').click()
    await item('sales-east').waitFor({state: 'hidden'})
    assert.deepEqual(calls.findLast(c => c.action === 'removeEnvironment').body, {environmentId: id(43), scope: id(202)})
    await item('production').getByText('Active').waitFor()
    await button(page, 'Sign out').click()
    await button(item('production'), 'Reconnect Operations').waitFor()
    assert.deepEqual(errors, [])
})

test('saved applications without credentials and Microsoft browser sign-in support explicit remember and forget',
    {timeout: 30000}, async t => {
    const {page, calls, errors} = await mount(t, catalogHost())
    const list = page.getByRole('region', {name: 'Saved environments'})
    const item = key => list.getByRole('listitem', {name: new RegExp(key)})
    const dialog = page.getByRole('dialog', {name: 'Connect an identity'})
    const lastConnect = () => calls.findLast(c => c.action === 'connect').body
    await button(item('finance'), 'Connect Finance').click()
    assert.equal(await button(dialog, 'Change trace access').count(), 0)
    await dialog.getByLabel('Sign-in method').selectOption('installed')
    await dialog.getByLabel('Remember credentials on this device').check()
    await button(dialog, 'Connect').click()
    const switcher = button(page, 'Switch environment')
    await switcher.waitFor()
    assert.deepEqual(lastConnect(), {environmentId: id(42), live: true, method: 'installed', remember: true})
    await switcher.click()
    await button(item('sales-east'), 'Sign-in options for Sales').click()
    assert.equal(await dialog.getByLabel('Sign-in method').inputValue(), 'browser')
    await dialog.getByLabel('Remember Microsoft sign-in on this device').check()
    await button(dialog, 'Connect').click()
    await page.getByRole('dialog', {name: 'Switch environment'}).waitFor({state: 'hidden'})
    assert.deepEqual(lastConnect(), {environmentId: id(43), live: true, scope: id(201), method: 'browser', remember: true})
    await button(page, 'Settings').click()
    await page.getByText('Saved on this device', {exact: true}).waitFor()
    await switcher.click()
    await button(item('sales-east'), 'Sign-in options for Sales').click()
    await dialog.getByText(/keep the previous sign-in/).waitFor()
    await button(dialog, 'Forget remembered credential').click()
    const forget = page.getByRole('dialog', {name: 'Forget saved credential?'})
    await forget.getByText(/closes your current workspace/).waitFor()
    await button(forget, 'Forget credential').click()
    await button(item('finance'), 'Reconnect Finance').waitFor()
    assert.deepEqual(calls.findLast(c => c.action === 'forget').body, {environmentId: id(43), scope: id(202), live: true})
    assert.deepEqual(errors, [])
})

test('a failed switch keeps the current workspace and offers a way to replace the expired credential', async t => {
    const host = catalogHost()
    const request = host.handle
    host.handle = data => {
        if (data.action === 'connect' && data.body.method === 'saved' && data.body.environmentId === id(41))
            throw new Error('Expected expired credential')
        return request(data)
    }
    const {page, errors} = await mount(t, host)
    await button(page, 'Reconnect Sales').click()
    await page.getByLabel('Search traces').fill('Unfinished investigation')
    await button(page, 'Switch environment').click()
    const dialog = page.getByRole('dialog', {name: 'Switch environment'})
    await button(dialog, 'Switch to Operations').click()
    await dialog.getByRole('alert').waitFor()
    await dialog.getByRole('listitem', {name: /sales-west/}).getByText('Active').waitFor()
    await button(dialog, 'Sign-in options for Operations').click()
    const prompt = page.getByRole('dialog', {name: 'Connect an identity'})
    await prompt.getByLabel('Sign-in method').selectOption('secret')
    await prompt.getByLabel('Remember credentials on this device').check()
    await prompt.getByText(/replaces the saved credential/).waitFor()
    await button(prompt, 'Cancel').click()
    await button(dialog, 'Close dialog').click()
    assert.equal(await page.getByLabel('Search traces').inputValue(), 'Unfinished investigation')
    assert.deepEqual(errors, ['Expected expired credential'])
})

test('a sign-out storage warning remains visible after returning to saved environments', async t => {
    const sessionWarning = 'Windows could not remove the saved sign-in.'
    const {page, errors} = await mount(t, catalogHost({sessionWarning}))
    await button(page, 'Reconnect Sales').click()
    await button(page, 'Sign out').click()
    await page.getByRole('alert').getByText(sessionWarning).waitFor()
    await button(page, 'Reconnect Sales').waitFor()
    assert.deepEqual(errors, [])
})

async function scrollThrough(dialog, region) {
    await button(dialog, 'Jump to bottom').click()
    assert.ok(await region.evaluate(el => el.scrollTop > 0 && el.scrollTop + el.clientHeight >= el.scrollHeight - 1))
    await button(dialog, 'Jump to top').click()
    assert.equal(await region.evaluate(el => el.scrollTop), 0)
}

test('unmasked sessions label both readers and Mask now clears the investigation without reconnecting', async t => {
    const {page, calls, errors} = await mount(t, makeHost({unmasked: true}))
    const inspector = page.getByRole('region', {name: 'Selected execution details'})
    const dialog = page.getByRole('dialog', {name: 'Expanded execution details'})
    const privateText = 'sensitive-fixture@example.test'
    await button(page, 'Sign in to Renderer test').click()
    await page.locator('header.d-topbar').getByText('Unmasked details').waitFor()
    await page.locator('.reader-warning').getByText(/Unmasked for this session.*credentials/).waitFor()
    await button(page, 'Mask now').waitFor()
    await button(page, 'CheckLine').click()
    await button(inspector, 'Trace messages').click()
    const trace = inspector.getByRole('region', {name: 'Unmasked trace messages'})
    await trace.waitFor()
    assert.ok((await trace.textContent()).includes(privateText))
    await button(inspector, 'Expand').click()
    await button(dialog, 'Exception').click()
    const exception = dialog.getByRole('region', {name: 'Unmasked exception details'})
    await exception.waitFor()
    assert.ok((await exception.textContent()).includes(privateText))
    await dialog.getByRole('searchbox', {name: 'Find in unmasked text'}).fill(privateText)
    await dialog.getByText('1 / 1', {exact: true}).waitFor()
    assert.equal(await button(dialog, /Copy/).count(), 0)
    await dialog.getByText(/Unmasked for this session/).waitFor()
    await button(dialog, 'Mask now').click()
    await page.locator('header.d-topbar').getByText('Masked details', {exact: true}).waitFor()
    assert.equal(await page.locator('.reader,.reader-warning').count(), 0)
    assert.ok(!(await page.locator('body').textContent()).includes(privateText))
    assert.equal(calls.filter(c => c.action === 'connect').length, 1)
    assert.equal(calls.filter(c => c.action === 'maskDetails').length, 1)
    assert.ok(!JSON.stringify(calls).includes(privateText))
    await button(page, 'CheckLine').click()
    await button(inspector, 'Trace messages').click()
    const masked = inspector.getByRole('region', {name: 'Masked trace messages'})
    await masked.waitFor()
    assert.match(await masked.textContent(), /\[redacted\]/)
    assert.ok(!(await masked.textContent()).includes(privateText))
    assert.deepEqual(errors, [])
})

test('a response marked unmasked is never displayed in a masked workspace', async t => {
    const host = makeHost()
    const request = host.handle
    host.handle = data => data.action === 'detail' ?
        {state: 'available', text: 'unauthorized-fixture', unmasked: true} : request(data)
    const {page, errors} = await mount(t, host)
    await button(page, 'Sign in to Renderer test').click()
    await button(page, 'CheckLine').click()
    await button(page, 'Trace messages').click()
    await page.getByText(/Trace access changed/).waitFor()
    assert.doesNotMatch(await page.locator('body').textContent(), /unauthorized-fixture/)
    assert.equal(await page.locator('.reader').count(), 0)
    assert.deepEqual(errors, [])
})

test('classify, inspect and clear populated diagnostics in the packaged desktop renderer', {timeout: 45000}, async t => {
    const {page, calls, errors} = await mount(t)
    const inspector = page.getByRole('region', {name: 'Selected execution details'})
    const dialog = page.getByRole('dialog', {name: 'Expanded execution details'})
    const search = page.getByLabel('Search traces')
    const details = () => calls.filter(c => c.action === 'detail').map(c => c.body.field)
    const noDiagnostics = async () => {
        assert.equal(await page.locator('.reader').count(), 0)
        assert.doesNotMatch(await page.locator('body').textContent(), /Order line rejected|Inspecting order/)
    }

    const login = button(page, 'Sign in to Renderer test')
    await login.waitFor()
    assert.ok(calls.every(c => ['session', 'ready'].includes(c.action)))
    await login.click()
    await inspector.getByText('CheckOrder', {exact: true}).waitFor()
    const range = page.getByLabel('Time range')
    const lastQuery = () => calls.findLast(c => c.action === 'search').body
    assert.equal(lastQuery().classify, false)
    await page.locator('.results-meta').getByText(/Exception classification off/).waitFor()
    assert.doesNotMatch(await page.locator('.results-meta').innerText(), /Metadata only/)
    assert.equal(await range.inputValue(), '1440')
    assert.equal(lastQuery().from, '2025-03-09T14:00:00.000Z')
    await range.selectOption('10080')
    await button(page, 'Search').click()
    await page.locator('.results-meta').getByText(/2 matches · Last 7 days/).waitFor()
    assert.equal(lastQuery().from, '2025-03-03T14:00:00.000Z')
    assert.equal(lastQuery().to, '2025-03-10T14:00:00.000Z')

    // The end date is inclusive. The clock change on March 9 makes this a 47-hour interval.
    await range.selectOption('custom')
    await page.getByLabel('Start date').fill('2025-03-08')
    await page.getByLabel('End date').fill('2025-03-09')
    await search.fill(child.typeName)
    await button(page, 'Filters').click()
    await page.getByRole('checkbox', {name: /Classify exceptions/}).check()
    await button(page, 'Search').click()
    await page.getByText('1 recorded exception', {exact: true}).waitFor()
    await page.locator('.results-meta').getByText(/Exception classification requested/).waitFor()
    const query = lastQuery()
    assert.equal(query.from, '2025-03-08T05:00:00.000Z')
    assert.equal(query.to, '2025-03-10T04:00:00.000Z')
    assert.equal(query.typeName, child.typeName)
    assert.equal(query.classify, true)
    assert.equal(calls.findLast(c => c.action === 'open').body.classify, true)
    assert.match(await page.locator('.expansion-note').innerText(), /1 matched · 2 with context/)
    await button(page, 'CheckOrder').click()
    await inspector.getByText('CheckOrder', {exact: true}).waitFor()
    await button(page, 'CheckLine').click()
    await inspector.getByText('CheckLine', {exact: true}).waitFor()
    assert.deepEqual(details(), [])

    await button(inspector, /^Exception/).click()
    await button(inspector, 'Expand').click()
    const fault = dialog.getByRole('region', {name: 'Masked exception details'})
    await fault.waitFor()
    assert.match(await fault.locator('.reader-summary').innerText(), /InvalidPluginExecutionException.*\s+Order line rejected/)
    assert.match(await fault.locator('.kind-inner').innerText(), /Missing reference \[redacted\]/)
    assert.equal(await fault.locator('.kind-frame').count(), 73)
    await button(fault, /Stack trace/).click()
    assert.equal(await fault.locator('.kind-frame').count(), 0)
    const find = dialog.getByRole('searchbox', {name: 'Find in masked text'})
    await find.fill('EndOfStack')
    await dialog.getByText('1 / 1', {exact: true}).waitFor()
    await fault.locator('mark').waitFor()
    await find.fill('')
    await button(fault, /Stack trace/).click()
    await scrollThrough(dialog, fault)
    await button(dialog, 'Plain text').click()
    assert.equal((await fault.locator('.reader-text').allTextContents()).join('\n'), exception)
    assert.equal(await fault.locator('.reader-summary').count(), 0)
    await button(dialog, 'Formatted').click()
    await fault.locator('.reader-summary').waitFor()

    await button(dialog, 'Trace messages').click()
    const trace = dialog.getByRole('region', {name: 'Masked trace messages'})
    await trace.waitFor()
    assert.doesNotMatch(await page.locator('body').textContent(), /Order line rejected/)
    assert.match(await trace.locator('.kind-info').textContent(), /Inspecting order \[redacted\]/)
    await scrollThrough(dialog, trace)
    await button(dialog, 'Plain text').click()
    assert.equal((await trace.locator('.reader-text').allTextContents()).join('\n'), message)
    await page.keyboard.press('Escape')
    await dialog.waitFor({state: 'hidden'})
    await button(inspector, 'Expand').waitFor()
    assert.ok(await button(inspector, 'Expand').evaluate(el => el === document.activeElement))
    await button(inspector, 'Context').click()
    await noDiagnostics()
    assert.deepEqual(details(), ['exceptiondetails', 'messageblock'])

    await button(page, 'Inspect').click()
    await inspector.getByRole('region', {name: 'Masked exception details'}).waitFor()
    await button(page, 'Connect an identity').click()
    await button(page.getByRole('dialog', {name: 'Connect an identity'}), 'Connect').click()
    await inspector.getByText('CheckOrder', {exact: true}).waitFor()
    await noDiagnostics()
    assert.equal(await search.inputValue(), '')
    assert.equal(await range.inputValue(), '1440')
    await button(page, 'CheckLine').click()
    await button(inspector, 'Trace messages').click()
    await inspector.getByRole('region', {name: 'Masked trace messages'}).waitFor()
    await button(page, 'Sign out').click()
    await login.waitFor()
    await noDiagnostics()
    assert.deepEqual(details(), ['exceptiondetails', 'messageblock', 'exceptiondetails', 'messageblock'])
    assert.deepEqual(errors, [])
})
