import type {Workspace} from '../../src/Studio.Client/src/contracts'
import type {AuditRequest, AuditState} from '../../src/Studio.Client/src/audit/contracts'

type SignInMethod = 'microsoft' | 'browser' | 'pfx' | 'installed' | 'secret'
export type Connection = SignInMethod | 'reconnect' | 'connectionString' | 'saved' | 'changeAccess'
export type SetupMethod = SignInMethod | 'discover' | 'discoverBrowser'
export type SavedEnvironment = {
    id: string
    name: string
    host: string
    clientId: string
    accessLevel: 'Metadata' | 'Classify' | 'Detail'
    application: boolean
    remembered: boolean
    browser: boolean
}
export type DesktopWorkspace = Workspace & {
    live: true
    capabilities: Workspace['capabilities'] & {unmasked?: boolean; trace?: boolean; audit?: boolean}
}
export type DesktopState = {
    candidate: 'WPF' | 'Avalonia' | 'Electron'
    automation: boolean
    environmentName?: string | null
    environments?: SavedEnvironment[]
    selectedEnvironmentId?: string | null
    savedEnvironment?: boolean
    savedEnvironmentName?: string | null
    configLocked?: boolean
    temporaryEnvironment?: boolean
    liveConfigured: boolean
    canSignIn: boolean
    canUseApplication: boolean
    remembered: boolean
    active: string | null
    workspaces: DesktopWorkspace[]
    waitingLinkId?: string | null
    pendingLink?: {reviewId: string; traceId: string; name: string; account: string} | null
    linkError?: string | null
    sessionWarning?: string | null
    reopenTraceId?: string
}
export type Commands = {
    session: {}
    select: {scope: string}
    connect: {scope?: string; environmentId?: string; method: Connection; setupMethod?: SetupMethod; remember: boolean; live: true}
    maskDetails: {scope: string}
    removeEnvironment: {scope?: string; environmentId?: string}
    forget: {live: true; scope?: string; environmentId?: string}
    resolve: {link: string}
    confirm: {reviewId: string}
    cancel: {reviewId: string}
    signout: {}
}
export type Commit = <K extends keyof Commands>(action: K, body: Commands[K]) => Promise<DesktopState>
type Actions = Commands & {
    audit: AuditRequest & {scope: string}
    cancelConnect: {}
    search: object
    open: object
    detail: object
    share: {scope: string; traceId: string}
    ready: {}
    finish: {checks: string[]; error?: string}
}
export function audit(scope: string, request: AuditRequest, signal?: AbortSignal) {
    return invoke<AuditState>('audit', {...request, scope}, signal)
}
type HostEvent = {event: 'link'; link: string} | {event: 'refresh'}
type Reply = {id: number; result?: unknown; error?: string}
interface NativePort {
    postMessage(message: {id: number; action: string; body: object}): void
    addEventListener(name: 'message', listener: (e: MessageEvent<Reply | HostEvent>) => void): void
}
const port = (window as Window & {studioDesktop?: NativePort}).studioDesktop ??
    (window as Window & {chrome?: {webview?: NativePort}}).chrome?.webview
let cursor = 0
const pending = new Map<number, (reply: Reply) => void>()
let onEvent: ((event: HostEvent) => void) | undefined
export function listen(cb: (event: HostEvent) => void) {
    onEvent = cb
    return () => {onEvent = undefined}
}
port?.addEventListener('message', ({data}) => {
    if (!data || typeof data !== 'object') return
    if ('event' in data) onEvent?.(data)
    else pending.get(data.id)?.(data)
})

// Only explicit requests cross the local bridge. Never send credential bytes, paths or auth tokens.
export function invoke<T>(action: keyof Actions, body: object = {}, signal?: AbortSignal): Promise<T> {
    return new Promise((resolve, reject) => {
        if (!port) return reject(new Error('Open this workspace from the Dataverse Studio desktop app.'))
        const id = ++cursor
        const abort = () => fail('Request cancelled.')
        // The native sign-in deadline is five minutes. Allow time for IPC and the catalog write.
        const timer = window.setTimeout(() => fail('The desktop app did not respond. Try again.'),
            action === 'connect' || action === 'audit' ? 330000 : 45000)
        function clean() {
            window.clearTimeout(timer)
            pending.delete(id)
            signal?.removeEventListener('abort', abort)
        }
        function fail(reason: string) {
            clean()
            reject(new Error(reason))
        }
        if (signal?.aborted) return abort()
        signal?.addEventListener('abort', abort, {once: true})
        pending.set(id, reply => {
            clean()
            if (reply.error) reject(new Error(reply.error))
            else resolve(reply.result as T)
        })
        try {
            port.postMessage({id, action, body})
        } catch {
            fail('The desktop connection is unavailable.')
        }
    })
}
