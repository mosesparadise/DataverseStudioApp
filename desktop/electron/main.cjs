'use strict'
const {app, BrowserWindow, Menu, ipcMain, session, protocol, screen, dialog} = require('electron')
const {spawn} = require('node:child_process')
const {readFile} = require('node:fs/promises')
const path = require('node:path')
const {createInterface} = require('node:readline')
const {documentURL, link, viewerFiles, trustedSender, allowPermission, requestJSON} = require('./policy.cjs')

const args = process.argv.slice(1)
const smoke = args.length === 1 && args[0] === '--smoke'
const incoming = !smoke && args.length === 1 && link(args[0]) ? args[0] : undefined
const nativeRoot = path.join(process.resourcesPath, 'sidecar')
let window, child, ready = false, quitting = false
const pending = []

app.enableSandbox()
app.setPath('userData', path.join(app.getPath('userData'), smoke ? 'desktop-smoke' : 'desktop-v1'))
protocol.registerSchemesAsPrivileged([{
    scheme: 'studio', privileges: {standard: true, secure: true, corsEnabled: true}
}])

function fail() {
    if (quitting) return
    quitting = true
    if (!smoke) dialog.showErrorBox('Dataverse Studio',
        'Studio could not start the local viewer or lost its native connection. Close Studio and check the package.')
    app.exit(1)
}

function focus() {
    if (!window || window.isDestroyed()) return
    if (window.isMinimized()) window.restore()
    window.focus()
}

function deliver(data) {
    if (!window || window.isDestroyed()) return
    const web = window.webContents
    if (!web.isDestroyed() && web.getURL() === documentURL) web.send('studio:response', data)
}

function configureSession() {
    const files = viewerFiles(path.join(nativeRoot, 'wwwroot'))
    const viewer = session.fromPartition('studio-viewer', {cache: false})
    viewer.protocol.handle('studio', async request => {
        const entry = files.get(request.url)
        if (!entry || request.method !== 'GET') return new Response(null, {status: 404})
        const headers = {
            'Content-Type': entry.type,
            'X-Content-Type-Options': 'nosniff',
            'Cache-Control': 'no-store',
            'Content-Security-Policy': "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
                "img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"
        }
        try { return new Response(await readFile(entry.file), {headers}) }
        catch { return new Response(null, {status: 404}) }
    })
    viewer.webRequest.onBeforeRequest((request, reply) => reply({cancel: !files.has(request.url)}))
    viewer.setPermissionRequestHandler((web, permission, reply, details) =>
        reply(!smoke && allowPermission(window, web, permission, details)))
    viewer.setPermissionCheckHandler((web, permission, _origin, details) =>
        !smoke && allowPermission(window, web, permission, details))
    viewer.on('will-download', event => event.preventDefault())
    return viewer
}

function attachHost(web) {
    // Dedicated, inherited pipes. No network listener or renderer-accessible shell.
    child = spawn(path.join(nativeRoot, 'Studio.Electron.Host.exe'), smoke ? ['--smoke'] : incoming ? [incoming] : [],
        {cwd: nativeRoot, windowsHide: true, shell: false, stdio: ['pipe', 'pipe', 'ignore']})
    child.on('error', fail)
    child.stdin.on('error', fail)
    child.on('close', () => { if (!quitting) fail() })
    const start = setTimeout(fail, 30000)
    let attached = false
    const lines = createInterface({input: child.stdout, crlfDelay: Infinity})
    lines.on('line', line => {
        if (quitting) return
        try {
            const data = JSON.parse(line)
            if (data.event === 'attached' && !attached) {
                attached = true
                void window.loadURL(documentURL).catch(fail)
            } else if (data.event === 'close') {
                quitting = true
                app.quit()
            } else if (data.event === 'activate') focus()
            else if (Number.isInteger(data.id) || data.event === 'refresh' || data.event === 'link') deliver(data)
            else fail()
        } catch { fail() }
    })
    child.stdin.write(JSON.stringify({
        hwnd: window.getNativeWindowHandle().readBigUInt64LE().toString(),
        version: process.versions.electron, pid: process.pid
    }) + '\n')
    ipcMain.on('studio:request', (event, message) => {
        if (quitting || !trustedSender(event, web)) return
        const json = requestJSON(message, smoke)
        if (!json) {
            if (Number.isInteger(message?.id)) deliver({id: message.id, error: 'Unsupported request.'})
            return
        }
        if (message.action === 'session') clearTimeout(start)
        child.stdin.write(json + '\n')
        if (message.action === 'ready') {
            ready = true
            for (const value of pending.splice(0)) deliver({event: 'link', link: value})
        }
    })
}

function start() {
    Menu.setApplicationMenu(null)
    const {width, height} = screen.getPrimaryDisplay().workAreaSize
    window = new BrowserWindow({
        width: Math.min(width, 1360), height: Math.min(height, 860), minWidth: 360, minHeight: 480,
        title: 'Dataverse Studio · Electron', show: false,
        webPreferences: {
            preload: path.join(__dirname, 'preload.cjs'), session: configureSession(),
            sandbox: true, contextIsolation: true, nodeIntegration: false, webSecurity: true,
            webviewTag: false, devTools: false, navigateOnDragDrop: false, backgroundThrottling: !smoke
        }
    })
    const web = window.webContents
    web.setWindowOpenHandler(() => ({action: 'deny'}))
    for (const name of ['will-navigate', 'will-redirect', 'will-frame-navigate', 'will-attach-webview',
        'page-title-updated']) web.on(name, event => event.preventDefault())
    web.on('render-process-gone', fail)
    web.on('preload-error', fail)
    window.once('ready-to-show', () => { if (!smoke) window.show() })
    window.on('closed', () => { quitting = true; app.quit() })
    attachHost(web)
}

if (!app.requestSingleInstanceLock({link: incoming ?? ''})) app.quit()
else {
    app.on('second-instance', (_event, _args, _cwd, data) => {
        focus()
        if (smoke || !link(data?.link)) return
        if (ready) deliver({event: 'link', link: data.link})
        else if (pending.length < 4) pending.push(data.link)
    })
    app.on('before-quit', () => { quitting = true; child?.stdin.end() })
    void app.whenReady().then(start).catch(fail)
}
