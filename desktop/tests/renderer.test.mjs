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

function auditHost({trace = false, audit = true} = {}) {
    const host = makeHost(), handle = host.handle
    const session = handle({action: 'connect', body: {method: 'microsoft', live: true, remember: false}})
    Object.assign(session.workspaces[0].capabilities, {trace, audit})
    const initial = {searchId: id(99), events: [], more: false, checked: 0, unavailable: 0, pending: 0,
        notice: null, detail: null, comparison: null, lifecycle: null, traces: null, records: null, report: null,
        managed: null, shared: null, paused: false, coveredFrom: null, coveredTo: null,
        privacy: false, settings: {hidden: [], visible: [], autoTrace: false, reveal: 'field'}, cases: []}
    host.reply = () => initial
    host.handle = request => {
        if (request.action === 'session') return session
        if (request.action !== 'audit') return handle(request)
        assert.equal(request.body.scope, session.active)
        host.calls.push(request)
        return host.reply(request.body, initial)
    }
    return host
}

test('audit-only access opens Audit Explorer without requesting trace data or automatically reading audit history', async t => {
    const {page, calls, errors} = await mount(t, auditHost())
    await button(page, 'Trace Explorer').waitFor()
    assert.equal(await button(page, 'Trace Explorer').isDisabled(), true)
    await page.getByRole('heading', {name: 'Audit Explorer'}).waitFor()
    await button(page, 'Search audit history').waitFor()
    assert.deepEqual(calls.filter(c => c.action === 'audit').map(c => c.body.op), ['state'])
    assert.equal(calls.some(c => ['search', 'open', 'detail'].includes(c.action)), false)
    assert.deepEqual(errors, [])
})

const activate = (page, traceId) => page.evaluate(link => window.activateStudioLink(link),
    'dsv-wpf://trace/' + 'a'.repeat(64) + '/live/' + traceId)

test('audit Back restores the inspector and seeks to the event after all pages arrive', async t => {
    const host = investigation(), reply = host.reply
    let searches = 0
    host.reply = (req, initial) => {
        const state = reply(req,initial)
        if (req.op === 'start') searches++
        if (req.op === 'start' && searches === 2) return {...state, detail:null, events:[], more:true}
        if (req.op === 'next' || (req.op === 'inspect' && searches === 2)) {
            const firstPage = Array.from({length:10}, (_, i) => ({...state.events[0],id:id(300+i),at:'2025-03-09T13:00:00Z'}))
            return {...state, detail:req.op === 'inspect' ? state.detail : null, events:[...firstPage,...state.events], more:false}
        }
        return state
    }
    const {page,errors} = await mount(t, host)
    await auditSearch(page)
    await auditRow(page).click()
    await button(page,'Transactions').click()
    await button(page,'Search across records').click()
    await button(page,'Back to search').click()
    await page.getByRole('complementary', {name:'Event details'}).getByText('£25,000').waitFor()
    await button(page,'Timeline').click()
    await page.getByText('11–13 of 13 events').waitFor()
    assert.deepEqual(errors,[])
})

test('audit grace only shows masked summaries until its deadline and allows rechecking', async t => {
    const host = investigation({managed:{sharing:true}}), reply = host.reply
    host.reply = (req, initial) => req.op === 'inspect' ?
        {...reply(req,initial), paused:true, graceUntil:'2025-03-10T14:00:20Z'} : reply(req,initial)
    const {page, errors} = await mount(t, host)
    await page.clock.install({time: new Date('2025-03-10T14:00:00Z')})
    await auditSearch(page)
    await auditRow(page).click()
    await page.getByText(/Masked summaries available until/).waitFor()
    assert.equal(await button(page,'Pin event').count(), 0)
    assert.equal((await page.content()).includes('£25,000'),false)
    await page.clock.fastForward(21000)
    await page.getByText(/Masked summaries available until/).waitFor({state:'detached'})
    await button(page,'Recheck access').click()
    await button(page, 'Search audit history').waitFor()
    assert.deepEqual(errors, [])
})

test('audit shared archive remains readable on authorized open when a live source has disappeared', async t => {
    const host = investigation({managed:{sharing:true,canShare:false}}), reply = host.reply
    const shared = [{caseId:id(94),version:1,owner:false,created:'2025-03-09T15:00:00Z',auditIds:[],archive:true}]
    host.reply = (req, initial) => {
        const state = reply(req,initial)
        if (req.op === 'shared') return {...state, shared}
        if (req.op === 'openShared') return {...state, shared, unavailable:1, events:[], sharedEvidence:{
            archive:true, annotation:'verified', snapshots:[{auditId:id(80),fields:['creditlimit']}]
        }}
        return state
    }
    const {page, errors} = await mount(t, host)
    await button(page,'Pinned (0)').click()
    await button(page,'Shared investigations').click()
    await button(page,/Shared with you/).click()
    await page.getByText('creditlimit',{exact:true}).waitFor()
    await page.getByText(/Annotation · verified/).waitFor()
    assert.deepEqual(errors,[])
})

test('audit search supports URL, explicit IDs, record lookup, bounded fields and deletion history', async t => {
    const host = investigation(), reply = host.reply
    host.reply = (req, initial) => req.op === 'find' ?
        {...reply(req, initial), records: [{table:'account', id:id(81), name:'Masked record'}]} : reply(req, initial)
    const {page, errors, calls} = await mount(t, host)
    const url = origin + '/main.aspx?etn=account&id=' + id(81)
    const scope = name => page.getByRole('textbox', {name})
    const by = page.getByRole('combobox', {name:'Find by'})
    async function search() {
        await button(page, 'Search audit history').click()
        await auditRow(page).waitFor()
        return calls.filter(c => c.body.op === 'start').at(-1).body.query
    }
    await scope('Record URL').fill(url)
    assert.equal((await search()).url, url)
    await button(page,'Search').click()
    await by.selectOption({label:'Table and record ID'})
    await scope('Table logical name').fill('account')
    await scope('Record ID').fill(id(81))
    await page.getByRole('combobox', {name:'Date range'}).selectOption('30')
    const q = await search()
    assert.equal(q.recordId,id(81))
    assert.equal(Date.parse(q.to) - Date.parse(q.from), 30 * 86400000)
    await button(page,'Search').click()
    await by.selectOption({label:'Record search'})
    await scope('Record name').fill('query')
    await button(page,'Find').click()
    await page.getByRole('combobox',{name:'Record', exact:true}).selectOption(id(81))
    assert.equal((await search()).recordId,id(81))
    await button(page,'Search').click()
    await button(page,'All records').click()
    await page.getByRole('combobox', {name:'Date range'}).selectOption('7')
    await scope('Changed field').fill('creditlimit')
    await scope('Old or new value').fill('25000')
    const field = await search()
    assert.equal(field.table,'account')
    assert.equal(field.field,'creditlimit')
    assert.equal(field.value,'25000')
    await button(page,'Search').click()
    await button(page,'Deleted records').click()
    await page.getByText(/The actor filter applies to the deletion/).waitFor()
    await button(page,'Reset filters').click()
    assert.equal((await search()).operation,3)
    await button(page, /Delete · account/).click()
    await button(page, /Inspect earlier matching change/).click()
    await page.getByRole('complementary', {name: 'Event details'}).getByText(id(80)).waitFor()
    assert.equal(calls.filter(c => c.body.op === 'inspect').at(-1).body.eventId,id(80))
    assert.deepEqual(errors, [])
})

test('audit settings stay stronger in managed environments and receive-only roles cannot share or delete', async t => {
    const host = investigation({managed:{sharing:true,canShare:false,canDelete:false}}), reply = host.reply
    host.reply = (req, initial) => req.op === 'shared' ? {...reply(req,initial), shared:[{
        caseId:id(92),version:1,owner:true,created:'2025-03-09T15:00:00Z',auditIds:[id(80)],archive:false
    }]} : reply(req,initial)
    const {page, errors} = await mount(t, host)
    await button(page, 'Masking').click()
    assert.equal(await page.getByLabel('Reviewed non-sensitive fields').isDisabled(), true)
    await page.getByLabel('Always mask').fill('account.creditlimit')
    await button(page,'Apply settings').click()
    await button(page,'Pinned (0)').click()
    await button(page,'Shared investigations').click()
    await page.getByText(/Shared by you/).waitFor()
    assert.equal(await button(page,'Review sharing').count(),0)
    assert.equal(await button(page,'Delete shared copy').count(),0)
    assert.deepEqual(errors, [])
})

test('audit access is independent and a trace suggestion opens only the selected execution', async t => {
    const host = investigation({trace: true}), handle = host.handle
    host.handle = req => {
        if (req.action === 'open' && req.body.traceId) {
            assert.deepEqual(req.body, {scope:id(11), traceId:child.id, classify:false})
            host.calls.push(req)
            return handle({...req, body: {scope:id(11), correlationId}})
        }
        return handle(req)
    }
    const {page, errors, calls} = await mount(t, host)
    await button(page, 'Audit Explorer').click()
    await auditSearch(page)
    await auditRow(page).click()
    await button(page, 'Find nearby traces').click()
    await page.getByText(/Suggestions only/).waitFor()
    await button(page, /Tests.CheckLine/).click()
    await page.getByRole('region', {name: 'Selected execution details'}).waitFor()
    assert.equal(calls.filter(c => c.action === 'open' && c.body.traceId === child.id).length, 1)
    assert.equal(calls.some(c => c.action === 'detail'), false)
    assert.deepEqual(errors, [])
})

test('audit managed policy heartbeat removes open details and notes on pause', async t => {
    const host = investigation({managed: {sharing: true}}), reply = host.reply
    host.reply = (req, initial) => req.op === 'heartbeat' ?
        {...reply(req, initial), paused: true, notice: 'Policy service unavailable'} : reply(req, initial)
    const {page, errors} = await mount(t, host)
    await page.clock.install()
    await button(page,'Audit Explorer').click()
    await auditSearch(page)
    await auditRow(page).click()
    await button(page,'Pin event').click()
    await button(page,'Pinned (1)').click()
    await page.getByLabel('Private notes').fill('Private note')
    await page.getByLabel('Recipient object ID').fill(id(98))
    await button(page,'Review sharing').click()
    await button(page.getByRole('dialog'),'Share').click()
    const shared = host.calls.find(c => c.body.op === 'share')
    assert.deepEqual(shared.body.eventIds,[id(80)])
    assert.equal(JSON.stringify(shared).includes('Private note'),false)
    await page.clock.fastForward(31000)
    await page.getByText(/Policy service unavailable/).waitFor()
    assert.equal(await page.locator('textarea').count(),0)
    assert.equal(await page.getByText(/Actor 1/).count(),0)
    assert.deepEqual(errors, [])
})

test('audit and trace denial leave environments available without auto reads', async t => {
    const {page, calls, errors} = await mount(t, auditHost({audit:false}))
    await page.getByRole('heading', {name:'Environments', exact:true}).waitFor()
    assert.equal(await button(page, 'Trace Explorer').isDisabled(), true)
    assert.equal(await button(page, 'Audit Explorer').count(), 0)
    assert.equal(calls.some(c => ['search', 'audit', 'open', 'detail'].includes(c.action)), false)
    assert.deepEqual(errors, [])
})

function investigation(options) {
    const host = auditHost(options)
    const row = {
        id: id(80), at: '2025-03-09T12:00:00Z', table: 'account', recordId: id(81), actor: 'Actor 1',
        operation: 'Update', action: 2, transactionId: id(82), fields: ['creditlimit', 'emailaddress1']
    }
    const rows = [row, {...row, id: id(83), table: 'contact', recordId: id(84), fields: []},
        {...row, id: id(85), actor: 'Actor 2', operation: 'Delete', evidenceId: id(80), transactionId: null, fields: []}]
    const change = {field: 'creditlimit', before: '£15,000', after: '£25,000', masked: false, canReveal: false}
    const masked = {field: 'emailaddress1', before: 'Masked', after: 'Masked', masked: true, canReveal: true}
    const detail = {eventId: row.id, changes: [change, masked], kind: 'Attribute',
        related: [{table: 'contact', id: id(84), name: 'Recorded relationship · contact_customer_accounts'}]}
    let state
    host.reply = (req, initial) => {
        const {op} = req
        if (op === 'state') return state = {...initial, searchId: id(89), managed: options?.managed}
        if (op === 'start') return state = {...state, searchId: id(90), events: rows, checked: 3, coveredTo: req.query.to}
        if (op === 'inspect') return state = {...state, detail: {...detail, eventId: req.eventId}}
        if (op === 'compare') return {...state, comparison: [{...change, left: change.before, right: change.after,
            leftState: 'Recorded', rightState: req.mode === 'now' ? 'Observed' : 'Recorded', outcome: 'Changed'}]}
        if (op === 'lifecycle') return {...state, lifecycle: [{...change, eventId: row.id, actor: row.actor,
            at: row.at, note: 'Recorded change'}]}
        if (op === 'privacy') return state = {...state, privacy: req.enabled, detail: null, cases: []}
        if (op === 'preview') return {...state, report: 'Masked evidence report'}
        if (op === 'save') return state = {...state, cases: [{name: req.name, notes: req.notes, id: id(91), eventIds: req.eventIds}]}
        if (op === 'traces') return {...state, traces: [{id: child.id, name: child.typeName, at: row.at, reason: 'Possible match'}]}
        if (op === 'transaction') return state = {...state, events: rows.slice(0, 2), checked: 2}
        return state
    }
    return host
}

async function auditSearch(page) {
    await button(page, 'All records').click()
    await button(page, 'Search audit history').click()
}
const auditRow = page => button(page, /Update · account/).first()

test('AE32-01 Changed only survives a pin and rechecked case with narrower evidence', async t => {
    const host = investigation(), reply = host.reply
    const changed = {field:'numberofemployees', left:'11', right:'33', leftState:'Recorded', rightState:'Recorded', outcome:'Changed'}
    const other = {field:'description', left:'Masked', right:'Masked', leftState:'Masked', rightState:'Masked', outcome:'Unknown'}
    const fields = [changed, other, {...other, field:'creationonly'}]
    let pinned
    host.reply = (req, initial) => {
        const state = reply(req, initial)
        if (req.op === 'compare') return {...state, comparison:fields}
        if (req.op === 'pinComparison') pinned = {eventIds:[id(80)],mode:'events',fields,
            recordedOnly:true,changedOnly:req.changedOnly,rechecked:false}
        if (req.op === 'reopen') return {...state, pinnedComparison:{...pinned,rechecked:true,fields:[changed,other]}}
        return {...state, pinnedComparison:pinned}
    }
    const {page, errors} = await mount(t,host)
    await auditSearch(page)
    await auditRow(page).click()
    await button(page,'Snapshot Compare').click()
    await page.getByLabel('Recorded only').check()
    await page.getByLabel('Changed only').check()
    await button(page,'Run comparison').click()
    await page.getByText('Changed',{exact:true}).waitFor()
    await button(page,'Pin comparison').click()
    await button(page,'Pinned (1)').click()
    assert.equal(pinned.changedOnly,true)
    const group = page.locator('details').filter({hasText:'Snapshot comparison'})
    assert.match(await group.locator('summary').innerText(),/1 of 3 fields shown.*Loaded history/i)
    await page.getByLabel('Investigation name').fill('Scoped case')
    await button(page,'Save investigation').click()
    await button(page,'Saved (1)').click()
    await button(page,/^Scoped case/).click()
    await page.getByText(/Rechecked pins/i).first().waitFor()
    assert.match(await group.locator('summary').innerText(),/1 of 2 fields shown.*Rechecked pins/i)
    await group.locator('summary').click()
    const details = await group.innerText()
    for (const match of [/Changed only/i,/Recorded only/i,/numberofemployees/,/\b11\b/,/\b33\b/]) assert.match(details,match)
    assert.doesNotMatch(details,/description|creationonly/)
    assert.deepEqual(errors,[])
})

test('AE32-02 audit configuration shows the action, no fictitious record detail or trace lookup', async t => {
    const host = investigation({trace:true}), reply = host.reply
    host.reply = (req, initial) => {
        const state = reply(req,initial)
        if (!state.events.length) return state
        return {...state, events:[{...state.events[0], operation:'Table auditing changed',
            action:102,tableAuditChange:true,recordId:null,fields:[]}], detail:null}
    }
    const {page,errors} = await mount(t,host)
    await button(page,'Audit Explorer').click()
    await auditSearch(page)
    await button(page,/Table auditing changed · account/).click()
    const inspector = page.getByRole('complementary',{name:'Event details'})
    await inspector.waitFor()
    assert.match(await inspector.innerText(),/Table auditing changed \(102\)/)
    assert.match(await inspector.innerText(),/No record fields changed/)
    assert.equal(await button(inspector,'Find nearby traces').count(),0)
    assert.equal(await button(inspector,'Compare').isDisabled(),true)
    assert.deepEqual(errors,[])
})

test('AE32-03 review and edit keep exact UTC boundaries across a DST transition', async t => {
    const host = investigation(), reply = host.reply
    const saved = {name:'Precision case',id:id(97),eventIds:[id(80)]}
    const query = {from:'2025-03-09T06:59:59.999Z',to:'2025-03-09T07:00:10.1234567Z',table:'account'}
    host.reply = (req,initial) => ({...reply(req,initial),cases:[saved],
        restoredQuery:req.op === 'reopen' ? query : undefined})
    const {page,calls,errors} = await mount(t,host)
    const queries = () => calls.filter(c => c.body?.op === 'start').map(c => c.body.query)
    await button(page,'Pinned (0)').click()
    await button(page,'Saved (1)').click()
    await button(page,/^Precision case/).click()
    await button(page,'Review saved search').click()
    assert.equal(await page.getByLabel('From · UTC').inputValue(),'2025-03-09T06:59:59.999')
    assert.equal(await page.getByLabel('Until · UTC').inputValue(),'2025-03-09T07:00:10.123')
    await button(page,'Search audit history').click()
    await auditRow(page).waitFor()
    assert.equal(queries()[0].from,query.from)
    assert.equal(queries()[0].to,query.to)
    await button(page,'Search').click()
    const start = page.getByLabel('From · UTC')
    await start.fill('2025-03-09T07:00:11')
    assert.equal(await button(page,'Search audit history').isDisabled(),true)
    await start.fill('2025-03-02T07:00:09')
    assert.equal(await button(page,'Search audit history').isDisabled(),true)
    // The preserved four sub-millisecond digits put this just beyond the seven-day limit.
    await start.fill('2025-03-02T07:00:10.123')
    assert.equal(await button(page,'Search audit history').isDisabled(),true)
    await start.fill('2025-03-02T07:00:10.124')
    assert.equal(await button(page,'Search audit history').isEnabled(),true)
    await start.fill('2025-03-09T07:00:00.125')
    await button(page,'Search audit history').click()
    await auditRow(page).waitFor()
    assert.equal(queries()[1].from,'2025-03-09T07:00:00.125Z')
    assert.equal(queries()[1].to,query.to)
    assert.deepEqual(errors,[])
})

test('AE32-04 private transactions retain event counts without deriving record counts from withheld IDs', async t => {
    const host = investigation(), reply = host.reply
    host.reply = (req,initial) => {
        const state = reply(req,initial)
        return state.privacy ? {...state,events:state.events.map(r => ({...r,recordId:null,actor:'Unknown actor'}))} : state
    }
    const {page, errors} = await mount(t,host)
    await auditSearch(page)
    await button(page,'Transactions').click()
    const group = page.locator('.ae-group summary')
    assert.match(await group.innerText(),/2 events · 2 known records/)
    await button(page,'Privacy mode').click()
    await button(page,'Exit Privacy mode').waitFor()
    await button(page,'Transactions').click()
    assert.equal(await group.innerText(),'Transaction 1 · 2 events · Record count hidden')
    await group.click()
    assert.equal(await button(page,'Pin group').count(),0)
    await button(page,'Search across records').click()
    await auditRow(page).waitFor()
    assert.deepEqual(errors,[])
})

test('AE32-05 privacy protects the desktop shell and accessible names through a delayed exit', async t => {
    const host = investigation(), reply = host.reply, handle = host.handle
    const exit = Promise.withResolvers()
    host.handle = async req => {
        const result = await handle(req)
        if (req.action === 'session') {
            result.workspaces[0].account = 'sensitive-user@local.invalid'
            result.workspaces[0].url = 'https://private-environment.test'
            result.workspaces.push({...result.workspaces[0],scope:id(99),name:'Second private org',account:'other@local.invalid'})
        }
        return result
    }
    host.reply = async (req, initial) => {
        const state = reply(req,initial)
        if (req.op === 'privacy' && !req.enabled) await exit.promise
        return state
    }
    const {page, errors} = await mount(t,host)
    const body = page.locator('body')
    const labels = ['sensitive-user@local.invalid','Renderer test','Second private org','other@local.invalid','private-environment.test']
    const hidden = async () => {
        const rendered = (await body.innerHTML()) + (await body.ariaSnapshot()) + (await page.title())
        for (const label of labels) assert.equal(rendered.includes(label),false,label)
    }
    await button(page,'Privacy mode').waitFor()
    assert.match(await body.innerHTML(),/sensitive-user@local.invalid/)
    await button(page,'Privacy mode').click()
    await button(page,'Exit Privacy mode').waitFor()
    await hidden()
    await auditSearch(page)
    await auditRow(page).waitFor()
    await page.keyboard.press('Control+k')
    await hidden()
    assert.equal(await page.getByRole('dialog').count(),0)
    assert.equal(await button(page,'Sign out').isEnabled(),true)
    await button(page,'Exit Privacy mode').click()
    await page.getByText(/Checking audit access/).waitFor()
    await hidden()
    exit.resolve()
    await button(page,'Privacy mode').waitFor()
    assert.match(await body.innerHTML(),/sensitive-user@local.invalid/)
    assert.match(await body.innerHTML(),/Second private org/)
    assert.deepEqual(errors,[])
})

test('AE32-05b a failed Privacy entry stays protected when a recheck returns a stale public projection', async t => {
    const host = auditHost(), retry = Promise.withResolvers()
    let attempts = 0
    host.reply = async (req, initial) => {
        if (req.op !== 'privacy' || !req.enabled) return initial
        if (++attempts === 1) return {...initial, paused:true, notice:'Policy check paused.'}
        if (attempts === 2) {
            await retry.promise
            return initial
        }
        return {...initial, privacy:true}
    }
    const {page, calls, errors} = await mount(t,host)
    const body = page.locator('body')
    const hidden = async () => assert.doesNotMatch(await body.innerHTML(), /Renderer test|Unit 11|https:\/\/studio\.test/)
    await button(page,'Privacy mode').click()
    await page.getByText(/Policy check paused/).waitFor()
    await hidden()
    await button(page,'Recheck access').click()
    await page.getByText(/Checking audit access/).waitFor()
    await hidden()
    retry.resolve()
    await page.getByText(/could not confirm Privacy mode/).waitFor()
    await hidden()
    await button(page,'Recheck access').click()
    await button(page,'Exit Privacy mode').waitFor()
    await hidden()
    assert.deepEqual(calls.filter(c => c.action === 'audit').map(c => [c.body.op,c.body.enabled]),
        [['state',undefined],['privacy',true],['privacy',true],['privacy',true]])
    await button(page,'Exit Privacy mode').click()
    await button(page,'Privacy mode').waitFor()
    assert.match(await body.innerHTML(),/Renderer test/)
    assert.deepEqual(errors,[])
})

test('audit views link selected evidence, isolate drafts, and require a masked preview before export', async t => {
    const {page, calls, errors} = await mount(t, investigation())
    await auditSearch(page)
    await auditRow(page).click()
    const inspector = page.getByRole('complementary', {name: 'Event details'})
    await inspector.getByText('£25,000').waitFor()
    const byOp = op => calls.filter(c => c.action === 'audit' && c.body.op === op).map(c => c.body)
    const query = byOp('start')[0].query
    assert.deepEqual(JSON.parse(JSON.stringify(query)), {from: '2025-03-09T14:00:00.000Z', to: '2025-03-10T14:00:00.000Z'})
    await button(page, 'Transactions').click()
    await page.getByText(/2 events · 2 known records/).waitFor()
    assert.equal(await page.locator('.ae-group').count(), 1)
    await button(page, 'Search across records').click()
    await button(page, 'Back to search').click()
    await inspector.getByText('£25,000').waitFor()
    assert.equal(byOp('transaction')[0].eventId, id(80))
    assert.deepEqual(byOp('start')[1].query, query)
    await button(page, 'Related Records').click()
    await page.getByText(/Recorded relationship · contact_customer_accounts/).waitFor()
    await button(inspector, 'creditlimit').click()
    await button(page, 'Follow field').click()
    await page.getByText('Recorded change', {exact: true}).waitFor()
    await button(page, 'Pin change').click()
    await button(inspector, 'Compare').click()
    for (const mode of ['events', 'dates', 'now']) {
        await page.getByLabel('Comparison mode').selectOption(mode)
        await button(page, 'Run comparison').click()
        await page.getByText('Changed', {exact: true}).waitFor()
    }
    assert.deepEqual(byOp('compare').map(c => c.mode), ['events','dates','now'])
    await button(page, 'Pin comparison').click()
    await button(page, 'Pinned (1)').click()
    assert.equal(byOp('pinComparison').length,1)
    await page.getByLabel('Investigation name').fill('Review')
    await page.getByLabel('Private notes').fill('Fixture note')
    await button(page, 'Save investigation').click()
    await button(page, 'Saved (1)').waitFor()
    assert.equal(byOp('save')[0].notes,'Fixture note')
    assert.deepEqual(byOp('save')[0].eventIds, [id(80)])
    for (const profile of ['standard','technical']) {
        await page.getByLabel('Report profile').selectOption(profile)
        for (const format of ['PDF','Excel','CSV','JSON']) {
            await page.getByRole('combobox', {name:'Format'}).selectOption(format)
            await button(page, 'Preview report').click()
            await page.getByText('Masked evidence report').waitFor()
            assert.equal(JSON.stringify(byOp('preview')).includes('Fixture note'), false)
            await button(page,'Save ' + format).click()
            await page.getByRole('dialog').waitFor({state:'detached'})
        }
    }
    assert.equal(byOp('export').length, 8)
    assert.deepEqual(errors, [])
})

test('AE33 Reveal all requests the selected event once and keeps temporary values in the inspector', async t => {
    const host = investigation(), reply = host.reply
    const secret = 'private-fixture-text'
    host.reply = (req, initial) => {
        const data = reply(req, initial)
        if (!data.detail) return data
        const [numeric, masked] = data.detail.changes
        const eligible = [masked, {...masked,field:'description'}]
        const protectedField = {...masked,field:'securedfield',canReveal:false}
        const approved = req.op === 'revealAll'
        const changes = approved ? eligible.map(c => ({...c,masked:false,canReveal:false,
            before:secret+'-old',after:secret+'-new'})) : eligible
        return {...data,detail:{...data.detail,changes:[numeric,...changes,protectedField],revealedCount:approved ? 2 : 0}}
    }
    const {page,calls,errors} = await mount(t,host)
    const inspector = page.getByRole('complementary',{name:'Event details'})
    await auditSearch(page)
    await auditRow(page).click()
    await button(inspector,'Reveal all').waitFor()
    assert.equal(await button(inspector,'Reveal').count(),2)
    await button(inspector,'Reveal all').click()
    await inspector.getByText(/2 fields temporarily revealed/).waitFor()
    const requests = calls.filter(c => c.body?.op === 'revealAll')
    assert.equal(requests.length,1)
    assert.deepEqual(requests[0].body,{op:'revealAll',scope:requests[0].body.scope,searchId:id(90),eventId:id(80)})
    assert.equal(await inspector.getByText(secret+'-old',{exact:true}).count(),2)
    assert.equal(await inspector.getByText(secret+'-new',{exact:true}).count(),2)
    assert.equal(await inspector.getByText('Masked',{exact:true}).count(),2)
    await button(page,'Transactions').click()
    assert.ok(!(await page.content()).includes(secret))
    await button(page,'Timeline').click()
    await button(inspector,'Reveal all').click()
    await button(inspector,'Mask now').click()
    await auditRow(page).waitFor()
    assert.ok(!(await page.content()).includes(secret))
    assert.ok(!JSON.stringify(calls).includes(secret))
    assert.deepEqual(errors,[])
})

test('AE33 policy-blocked fields explain masking and cannot trigger either reveal action', async t => {
    const host = investigation(), reply = host.reply
    host.reply = (req, initial) => {
        const data = reply(req, initial)
        return {...data,settings:{...data.settings,reveal:'never'},detail:data.detail && {...data.detail,
            changes:data.detail.changes.map(c => ({...c,canReveal:false}))}}
    }
    const {page,errors} = await mount(t,host)
    await auditSearch(page)
    await auditRow(page).click()
    const inspector = page.getByRole('complementary',{name:'Event details'})
    await inspector.getByText(/Never reveal/).waitFor()
    assert.equal(await button(inspector,/^Reveal/).count(),0)
    await button(page,'Privacy mode').click()
    await button(page,'Exit Privacy mode').waitFor()
    await auditRow(page).click()
    await inspector.getByText('Masked',{exact:true}).first().waitFor()
    assert.equal(await button(inspector,/^Reveal/).count(),0)
    assert.equal(await inspector.getByText(/Never reveal/).count(),0)
    assert.deepEqual(errors,[])
})

test('AE33 cancellation stays masked and an approval for another event never displays', async t => {
    const host = investigation(), reply = host.reply
    let cancel = true
    host.reply = (req,initial) => {
        const data = reply(req,initial)
        if (req.op !== 'revealAll') return data
        if (cancel) return {...data,notice:'Reveal cancelled. The values are still masked.'}
        return {...data,detail:{...data.detail,eventId:id(83),revealedCount:1,changes:[
            {field:'emailaddress1',before:'Masked',after:'wrong-event@test.invalid',masked:false,canReveal:false}]}}
    }
    const {page, errors} = await mount(t,host)
    await auditSearch(page)
    await auditRow(page).click()
    await button(page,'Reveal all').click()
    await page.getByText(/Reveal cancelled/).waitFor()
    assert.equal(await page.getByText('Masked',{exact:true}).count(),2)
    cancel = false
    await button(page,'Reveal all').click()
    await button(page,'Recheck access').waitFor()
    assert.ok(!(await page.content()).includes('wrong-event@test.invalid'))
    assert.deepEqual(errors,[])
})

test('AE33 Privacy mode interrupts a pending single-eligible-field Reveal all', async t => {
    const host = investigation(), reply = host.reply
    const release = Promise.withResolvers()
    const requested = Promise.withResolvers()
    host.reply = async (req,initial) => {
        const data = reply(req,initial)
        if (req.op !== 'revealAll') return data
        requested.resolve()
        await release.promise
        return {...data,detail:{...data.detail,revealedCount:1,changes:[
            {field:'emailaddress1',before:'Masked',after:'late-bulk@test.invalid',masked:false,canReveal:false}]}}
    }
    const {page, errors} = await mount(t,host)
    await auditSearch(page)
    await auditRow(page).click()
    await button(page,'Reveal all').click()
    await requested.promise
    await button(page,'Privacy mode').click()
    await button(page,'Exit Privacy mode').waitFor()
    release.resolve()
    await page.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))))
    assert.ok(!(await page.content()).includes('late-bulk@test.invalid'))
    await auditRow(page).click()
    await page.getByText('Masked',{exact:true}).first().waitFor()
    assert.equal(await button(page,/^Reveal/).count(),0)
    assert.deepEqual(errors,[])
})

test('audit Privacy mode clears originals and rejects a late approved reveal', async t => {
    const host = investigation(), reply = host.reply
    const release = Promise.withResolvers()
    host.reply = async (req, initial) => {
        const data = reply(req, initial)
        if (req.op !== 'reveal') return data
        await release.promise
        return {...data, detail: {...data.detail, changes: [{field:'emailaddress1', before:'Masked', after:'private@test.invalid'}]}}
    }
    const {page, errors} = await mount(t, host)
    await auditSearch(page)
    await auditRow(page).click()
    await button(page,'Reveal').click()
    await button(page,'Privacy mode').click()
    await button(page,'Exit Privacy mode').waitFor()
    release.resolve()
    await page.evaluate(() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done))))
    const html = await page.content()
    for (const val of ['private@test.invalid','£15,000','£25,000',id(80),id(81),'Actor 1'])
        assert.equal(html.includes(val), false, val)
    assert.deepEqual(errors, [])
})

test('audit progress shows coverage gaps across paused and resumed pages and ignores a cancelled page', async t => {
    const host = investigation(), reply = host.reply
    const pending = Promise.withResolvers(), release = Promise.withResolvers()
    host.reply = async (req, initial) => {
        const state = reply(req, initial)
        if (req.op === 'start') return {...state, checked: 600, pending: 380, unavailable: 20, more: true}
        if (req.op === 'next') {
            pending.resolve()
            await release.promise
            return {...state, events: [], checked: 1000}
        }
        if (req.op === 'cancel') return {...state, checked: 600, pending: 380, unavailable: 20, more: false}
        return state
    }
    const {page, errors} = await mount(t, host)
    await auditSearch(page)
    await button(page,'Pause').click()
    await page.getByText(/3 matches so far · 600 checked · 20 unavailable · 380 pending/).waitFor()
    await button(page,'Resume').click()
    await pending.promise
    await button(page,'Cancel search').click()
    await page.getByText('Search cancelled',{exact:true}).waitFor()
    release.resolve()
    await auditRow(page).click()
    await page.getByText('£25,000').waitFor()
    assert.deepEqual(errors, [])
})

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
