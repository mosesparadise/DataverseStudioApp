import {useCallback, useEffect, useRef, useState} from 'react'
import type {AuditApi, AuditRequest, AuditState, Detail, Sender} from './contracts'

// A revoked projection must never be repopulated by an old response, even if the
// host finishes an earlier interactive approval after the local bridge aborted.
export function useAudit(api: AuditApi) {
    const [data, setData] = useState<AuditState>()
    // Temporary originals belong only to the inspector. Keep the masked search,
    // pinned evidence and comparison inputs independent of this presentation.
    const [disclosure, setDisclosure] = useState<Detail>()
    const [error, setError] = useState('')
    const [pending, setPending] = useState<AuditRequest['op']>()
    const [running, setRunning] = useState(false)
    const [revision, reset] = useState(0)
    const [grace, setGrace] = useState<{until: string; summaries: string[]}>()
    const active = useRef<AbortController | null>(null)
    const managed = useRef(false)
    const privacy = useRef(false)
    const searchId = useRef<string | undefined>(undefined)
    const clear = useCallback(() => {
        setDisclosure(undefined)
        setData(undefined)
        setRunning(false)
        reset(n => n + 1)
    }, [])
    const send: Sender = useCallback(async request => {
        const {op} = request
        const protect = op === 'privacy' || op === 'mask' || op === 'settings'
        const revealing = op === 'reveal' || op === 'revealAll'
        // Managed commands verify authorization independently. Do not interrupt
        // an approved save or export for a background policy check.
        if (active.current && !protect && op !== 'cancel') return
        active.current?.abort()
        const controller = new AbortController()
        active.current = controller
        setDisclosure(undefined)
        setPending(op)
        setError('')
        if (protect) clear()
        // Keep the user's choice through a failed request or policy pause. Rechecking
        // access must not silently exit Privacy mode if the host reset its projection.
        if (request.op === 'privacy' && request.enabled) privacy.current = true
        const exit = request.op === 'privacy' && !request.enabled
        try {
            const result = await api(op === 'state' && privacy.current ?
                {op: 'privacy', enabled: true} : request, controller.signal)
            if (controller.signal.aborted) return
            if (result.paused) {
                clear()
                if (result.graceUntil && Date.parse(result.graceUntil) > Date.now())
                    setGrace({until: result.graceUntil, summaries: result.events.map(row =>
                        row.at + ' · ' + row.operation + ' · ' + row.table)})
                else setGrace(undefined)
                setError(result.notice || 'Access paused. Recheck the environment policy to continue.')
                return
            }
            if (privacy.current && result.privacy !== true && !(exit && result.privacy === false)) {
                clear()
                throw new Error('Studio could not confirm Privacy mode. Recheck access to retry.')
            }
            if (result.detail?.revealedCount) {
                if (!revealing || result.privacy || result.searchId !== searchId.current ||
                    request.searchId !== result.searchId || request.eventId !== result.detail.eventId)
                    throw new Error('The event changed. Recheck access before revealing values.')
                // Keep any updated coverage or notice. Never replace the safe detail
                // with the transient copy, even if a later tab reuses this selection.
                setData(previous => ({...result, detail: previous?.detail}))
                setDisclosure(result.detail)
                return
            }
            setGrace(undefined)
            // A policy change or a second window can invalidate a host search.
            // Remove client-only filters, notes, pins and open dialogs too.
            if (privacy.current !== result.privacy || (searchId.current && result.searchId !== searchId.current &&
                !['start', 'transaction', 'reopen', 'openShared', 'delete'].includes(op))) clear()
            searchId.current = result.searchId
            managed.current = !!result.managed
            privacy.current = result.privacy
            setData(result)
            if (!result.more || op === 'cancel' || result.notice?.includes('Large search')) setRunning(false)
            return result
        } catch (e) {
            if (controller.signal.aborted) return
            setGrace(undefined)
            setRunning(false)
            if (managed.current || protect || op === 'heartbeat' || revealing) clear()
            setError(e instanceof Error ? e.message : 'Studio could not complete the audit request.')
        } finally {
            if (active.current === controller) {
                active.current = null
                setPending(undefined)
            }
        }
    }, [api, clear])
    useEffect(() => {
        if (!grace) return
        const expiry = setTimeout(() => {
            setGrace(undefined)
            setError('The grace period ended. Recheck managed access.')
        }, Math.max(0, Date.parse(grace.until) - Date.now()))
        return () => clearTimeout(expiry)
    }, [grace])
    useEffect(() => {
        void send({op: 'state'})
        return () => {
            active.current?.abort()
            active.current = null
            // Drop reveal grants on tool change. Host also clears grants on scope changes.
            void api({op: 'mask'}).catch(() => {})
        }
    }, [api, send])
    const isManaged = !!data?.managed
    useEffect(() => {
        if (!isManaged) return
        const timer = setInterval(() => void send({op: 'heartbeat'}), 30000)
        return () => clearInterval(timer)
    }, [isManaged, send])
    useEffect(() => {
        if (!running || !data?.more || pending) return
        // A short yield gives assistive technology and Pause an opportunity between batches.
        const timer = setTimeout(() => void send({op: 'next', searchId: data.searchId}), 200)
        return () => clearTimeout(timer)
    }, [data, pending, running, send])
    function hideDisclosure() {
        setDisclosure(undefined)
        if (pending === 'reveal' || pending === 'revealAll') void send({op: 'mask'})
    }
    return {send, data, disclosure, hideDisclosure, pending, running, setRunning, error, setError, revision, grace}
}
