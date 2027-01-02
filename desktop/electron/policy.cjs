'use strict'
const fs = require('node:fs')
const path = require('node:path')

const origin = 'studio://viewer'
const documentURL = origin + '/index.html'
const desktopLink = value => typeof value === 'string' && value.length < 512 &&
    /^dsv-(?:electron|wpf|avalonia):\/\/trace\/[0-9a-f]{64}\/live\/[0-9a-f-]{36}$/.test(value)
// Manual paste can be from any Studio shell. OS activation is Electron only.
const link = value => desktopLink(value) && value.startsWith('dsv-electron:')

// Inventory files once, never translate a renderer-supplied URL into a disk path.
function viewerFiles(directory) {
    const entries = new Map()
    const assets = path.join(directory, 'assets')
    const mime = {css: 'text/css', js: 'text/javascript', woff2: 'font/woff2', svg: 'image/svg+xml'}
    if (![directory, assets].every(file => fs.lstatSync(file).isDirectory())) throw Error('Invalid viewer directory.')
    const index = path.join(directory, 'index.html')
    if (!fs.lstatSync(index).isFile()) throw Error('Missing viewer.')
    entries.set(documentURL, {file: index, type: 'text/html; charset=utf-8'})
    for (const asset of fs.readdirSync(assets, {withFileTypes: true})) {
        const match = /^[A-Za-z0-9_-]+\.(js|css|svg|woff2)$/.exec(asset.name)
        if (asset.isFile() && match)
            entries.set(origin + '/assets/' + asset.name, {file: path.join(assets, asset.name), type: mime[match[1]]})
    }
    return entries
}

function trustedSender(event, web) {
    const frame = event.senderFrame
    return event.sender === web && !web.isDestroyed() && frame != null && frame === web.mainFrame &&
        frame.url === documentURL && web.getURL() === documentURL
}

// Copy buttons use the browser's built-in text API. Never expose clipboard
// reads, Node clipboard bindings or writes from a background document.
function allowPermission(window, web, permission, details) {
    return permission === 'clipboard-sanitized-write' && details.isMainFrame === true &&
        details.requestingUrl === documentURL && !!window && !window.isDestroyed() && !!web &&
        web === window.webContents && !web.isDestroyed() && web.isFocused() && web.getURL() === documentURL
}

// Only the native process handles authentication. A connection request describes
// the method, never the credential, a certificate path or a target URL.
const signInMethods = ['microsoft', 'browser', 'pfx', 'installed', 'secret']
const setupMethods = new Set([...signInMethods, 'discover', 'discoverBrowser'])
const methods = new Set([...signInMethods, 'reconnect', 'connectionString', 'saved', 'changeAccess'])
const fields = {
    session: [], ready: [], signout: [], confirm: ['reviewId'], cancel: ['reviewId'], cancelConnect: [],
    maskDetails: ['scope'],
    select: ['scope'], resolve: ['link'], share: ['scope', 'traceId'],
    removeEnvironment: ['scope', 'environmentId'], forget: ['scope', 'environmentId', 'live'],
    connect: ['scope', 'environmentId', 'method', 'setupMethod', 'remember', 'live'],
    search: ['scope', 'from', 'to', 'requestId', 'classify', 'typeName', 'entity', 'message', 'mode',
        'minDepth', 'maxDepth', 'minDurationMs', 'stepId'],
    open: ['scope', 'correlationId', 'traceId', 'classify'],
    detail: ['scope', 'traceId', 'snapshotId', 'field'],
    finish: ['checks', 'error']
}
const record = value => value !== null && typeof value === 'object' && Object.getPrototypeOf(value) === Object.prototype
const guid = value => typeof value === 'string' && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value)
const nonemptyGuid = value => guid(value) && value !== '00000000-0000-0000-0000-000000000000'
const smokeChecks = ['emptySession', 'noCredentials', 'setupGuidance', 'signInDisabled', 'themeToggle', 'zoomControls']

const auditKeys = {
    state: '',
    heartbeat: '',
    mask: '',
    start: 'query',
    find: 'table text',
    privacy: 'enabled',
    settings: 'settings',
    next: 'searchId',
    cancel: 'searchId',
    export: 'searchId',
    inspect: 'searchId eventId',
    transaction: 'searchId eventId',
    traces: 'searchId eventId',
    lifecycle: 'searchId eventId field',
    reveal: 'searchId eventId field',
    revealAll: 'searchId eventId',
    compare: 'searchId eventId mode from to leftId rightId beforeLeft beforeRight recordedOnly',
    save: 'searchId name notes eventIds caseId snapshot',
    preview: 'searchId eventIds format profile',
    pinComparison: 'searchId changedOnly',
    reopen: 'caseId',
    delete: 'caseId',
    shared: '',
    openShared: 'caseId version',
    share: 'searchId eventIds recipientId annotation snapshot archive',
    unshare: 'caseId version',
}
function validAudit(body) {
    if (!nonemptyGuid(body.scope) ||
        typeof body.op !== 'string' || !Object.hasOwn(auditKeys,body.op)) return false
    const allowed = ['op','scope',...auditKeys[body.op].split(' ')]
    if (allowed.includes('searchId') && !nonemptyGuid(body.searchId)) return false
    if (allowed.includes('eventId') && !nonemptyGuid(body.eventId)) return false
    const primitive = value => typeof value === 'string' || typeof value === 'boolean' || Number.isSafeInteger(value)
    const rules = values => Array.isArray(values) && values.length <= 32 &&
        values.every(value => typeof value === 'string' && value.length <= 257)
    return Object.entries(body).every(([k,v]) => {
        if (!allowed.includes(k)) return false
        if (v === undefined) return true
        if (k === 'changedOnly') return typeof v === 'boolean'
        if (k === 'eventIds') return Array.isArray(v) && v.length <= 20 && v.every(guid)
        if (k.endsWith('Id')) return guid(v)
        if (k === 'query') return record(v) && Object.entries(v).every(([key,value]) =>
            ['from','to','operation','table','recordId','actorId','url','field','value'].includes(key) &&
            (value === undefined || primitive(value)))
        if (k === 'settings') return record(v) && Object.entries(v).every(([key,value]) =>
            ['hidden','visible'].includes(key) ? rules(value) : ['autoTrace','reveal'].includes(key) && primitive(value))
        return primitive(v)
    })
}

function requestJSON(message, smoke) {
    if (!record(message) || Object.keys(message).some(key => !['id', 'action', 'body'].includes(key))) return
    const {id, action, body} = message
    if (!Number.isInteger(id) || id < 1 || id > 2147483647 || typeof action !== 'string' ||
        (action !== 'audit' && !Object.hasOwn(fields, action)) || !record(body)) return
    if (smoke ? !['session', 'ready', 'finish'].includes(action) : action === 'finish') return
    if (action === 'audit') {
        if (!validAudit(body)) return
        const json = JSON.stringify({id, action, body})
        return json.length <= 20480 ? json : undefined
    }
    if (Object.keys(body).some(key => !fields[action].includes(key))) return
    if (action === 'finish') {
        if (!Array.isArray(body.checks) || body.checks.length > smokeChecks.length ||
            body.checks.some(check => !smokeChecks.includes(check)) ||
            (body.error !== undefined && body.error !== 'startupControls')) return
    } else if (Object.values(body).some(value =>
        typeof value !== 'string' && typeof value !== 'boolean' && !Number.isSafeInteger(value))) return
    if (fields[action].includes('scope') && !fields[action].includes('environmentId') && !guid(body.scope)) return
    for (const key of ['scope', 'environmentId', 'requestId', 'stepId', 'correlationId', 'traceId', 'snapshotId'])
        if (key in body && !guid(body[key])) return
    const emptyId = '00000000-0000-0000-0000-000000000000'
    if (body.scope === emptyId || body.environmentId === emptyId) return
    if (['confirm', 'cancel'].includes(action) && (!guid(body.reviewId) || body.reviewId === emptyId)) return
    if (action === 'detail' && !['messageblock', 'exceptiondetails'].includes(body.field)) return
    if (action === 'connect') {
        if (!methods.has(body.method) || body.live !== true || typeof body.remember !== 'boolean') return
        if (Object.hasOwn(body, 'setupMethod') &&
            (body.method !== 'connectionString' || !setupMethods.has(body.setupMethod))) return
        if (['saved', 'changeAccess'].includes(body.method) &&
            (!Object.hasOwn(body, 'environmentId') || body.remember)) return
        if (['connectionString', 'reconnect'].includes(body.method) &&
            (Object.hasOwn(body, 'environmentId') || body.remember)) return
    }
    if (action === 'forget' && body.live !== true) return
    if (action === 'resolve' && !desktopLink(body.link)) return
    const json = JSON.stringify({id, action, body})
    if (json.length <= 20480) return json
}

// The sidecar is a WinExe with no console. STARTUPINFO.SW_HIDE suppresses
// its first sign-in window even when WinForms reports the form is visible.
function sidecarOptions(nativeRoot, smoke) {
    return {cwd: nativeRoot, windowsHide: smoke, shell: false, stdio: ['pipe', 'pipe', 'ignore']}
}

module.exports = {documentURL, link, viewerFiles, trustedSender, allowPermission, requestJSON, sidecarOptions}
