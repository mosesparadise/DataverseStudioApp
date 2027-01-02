// Values, actor labels, evidence strength and gaps are projected by the authorized host.
// The renderer never reads a Dataverse response, credential, continuation URL or storage path.
export type AuditEvent = {
    id: string; at: string; table: string; recordId?: string; actor: string; caller?: string
    operation: string; action: number; transactionId?: string; fields?: string[]; evidenceId?: string; tableAuditChange?: boolean
}
export type RecordHit = {table: string; id: string; name: string}
export type Change = {field: string; before: string; after: string; masked: boolean; canReveal: boolean}
export type Detail = {eventId: string; kind: string; changes: Change[]; related: RecordHit[]; revealedCount?: number}
export type Comparison = {
    field: string; left: string; right: string; leftState: string; rightState: string
    leftSource?: string; rightSource?: string; outcome: string
}
export type PinnedComparison = {
    mode: Mode; recordedOnly: boolean; changedOnly: boolean; rechecked: boolean
    fields: Comparison[]; eventIds: string[]
}
export type Life = {eventId: string; at: string; actor: string; before: string; after: string; note: string}
export type TraceHint = {id: string; at: string; name: string; reason: string}
export type Investigation = {id: string; name: string; eventIds: string[]; notes: string; snapshotUntil?: string}
export type SharedCase = {
    caseId: string; version: number; owner: boolean; created: string; auditIds: string[]; annotation?: string; archive: boolean
}
export type Annotation = 'review' | 'verified' | 'follow-up'
export type Settings = {hidden: string[]; visible: string[]; autoTrace: boolean; reveal: 'never' | 'field' | 'session'}
export type AuditState = {
    searchId: string; events: AuditEvent[]; more: boolean; checked: number; unavailable: number
    pending: number; privacy: boolean; settings: Settings; cases: Investigation[]; notice?: string
    detail?: Detail; comparison?: Comparison[]; pinnedComparison?: PinnedComparison; lifecycle?: Life[]; traces?: TraceHint[]
    records?: RecordHit[]; report?: string
    managed?: {sharing: boolean; canShare?: boolean; canDelete?: boolean; archives?: boolean}
    shared?: SharedCase[]; paused?: boolean
    coveredFrom?: string; coveredTo?: string; incomplete?: boolean
    graceUntil?: string; restoredQuery?: AuditQuery; restoredComparison?: CompareRequest
    sharedEvidence?: {annotation?: string; archive: boolean; snapshots: {auditId: string; fields: string[]}[]}
}
export type AuditQuery = {
    from: string; to: string; table?: string; recordId?: string; url?: string; actorId?: string
    operation?: number; field?: string; value?: string
}
export type ReportFormat = 'PDF' | 'Excel' | 'JSON' | 'CSV'
export type ReportProfile = 'standard' | 'technical'
export type Mode = 'events' | 'dates' | 'now'
type OnSearch = {searchId: string}
type OnEvent = OnSearch & {eventId: string}
export type CompareRequest = OnEvent & {
    op: 'compare'; mode: Mode; from?: string; to?: string; leftId?: string; rightId?: string
    beforeLeft?: boolean; beforeRight?: boolean; recordedOnly: boolean
}
export type AuditRequest =
    | {op: 'state' | 'mask' | 'heartbeat'}
    | {op: 'start'; query: AuditQuery}
    | {op: 'find'; table: string; text: string}
    | ({op: 'next' | 'cancel' | 'export'} & OnSearch)
    | ({op: 'pinComparison'; changedOnly: boolean} & OnSearch)
    | ({op: 'inspect' | 'transaction' | 'traces' | 'revealAll'} & OnEvent)
    | ({op: 'lifecycle' | 'reveal'; field: string} & OnEvent)
    | CompareRequest
    | {op: 'privacy'; enabled: boolean}
    | {op: 'settings'; settings: Settings}
    | ({op: 'save'; name: string; notes: string; eventIds: string[]; caseId?: string; snapshot: boolean} & OnSearch)
    | {op: 'reopen' | 'delete'; caseId: string}
    | ({op: 'share'; recipientId: string; annotation: Annotation; eventIds: string[]; snapshot: boolean; archive?: boolean} & OnSearch)
    | {op: 'shared'}
    | {op: 'unshare' | 'openShared'; caseId: string; version: number}
    | ({op: 'preview'; eventIds: string[]; format: ReportFormat; profile: ReportProfile} & OnSearch)
export type AuditApi = (request: AuditRequest, signal?: AbortSignal) => Promise<AuditState>
export type Sender = (request: AuditRequest) => Promise<AuditState | undefined>
export const stamp = (at: string) => new Date(at).toISOString().slice(0, 19).replace('T', ' ') + ' UTC'
export const short = (value: string) => value.slice(0, 8) + '…'
export const recordLabel = (row: AuditEvent, privacy: boolean) =>
    row.table + (row.recordId && !privacy ? ' ' + short(row.recordId) : '')
