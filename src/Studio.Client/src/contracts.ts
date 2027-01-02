export type Target = {tenantId: string; organizationId: string; name: string; url: string};
export type Method = 'microsoft' | 'direct' | 'assigned';
export type CredentialKind = 'secret' | 'pfx' | 'installed' | 'vault';
export type Owner = {name: string; tenantId: string; objectId: string};
export type AppOption = Target & {
    id: string; clientId: string; label: string; kind: CredentialKind; shared: boolean
};
export type Applications = {
    enabled: boolean; installed: boolean; vault: boolean; remember: boolean; options: AppOption[]; managed: Target[];
    direct?: boolean; assigned?: boolean; secret?: boolean; pfx?: boolean; unavailable?: boolean; personal?: AppOption[]
};
export type Level = 'Metadata' | 'Classify' | 'Detail';
export type Grant = {tenantId: string; objectId: string; clientId: string; level: Level; manager: boolean};
export type Management = {
    administrator: boolean; assignedOnly: boolean; revision: number; applications: AppOption[]; grants: Grant[]
};
export type Change = Partial<Grant> & {
    action: 'policy' | 'grant' | 'revoke' | 'manager' | 'unmanage' | 'disable';
    revision: number; assignedOnly?: boolean
};
type Capabilities = {classify: boolean; detail: boolean};
export type Card = Target & {
    traceAccess?: boolean;
    id: string; kind: string; account?: string | null; capture?: string | null;
    method?: Method; clientId?: string | null; credentialId?: string | null;
    capabilities?: Capabilities | null; correlationId?: string | null
};
export type Workspace = Card & { scope: string; capabilities: Capabilities };
export type Session = {
    auditEnabled?: boolean;
    configured: boolean; authenticated: boolean; csrf: string; expiresInMs?: number;
    owner?: Owner | null;
    applications?: Applications | null;
    environments: Card[]; active: Workspace | null;
    pending: { tenantId: string; account: string; choices: Card[]; verified: Card | null; shared?: boolean;
        remember?: boolean; replacing?: boolean; credentialKind?: CredentialKind } | null;
    error: string | null
};
export type TraceRow = {
    id: string;
    correlationId?: string | null;
    requestId?: string | null;
    typeName?: string | null;
    message?: string | null;
    entity?: string | null;
    depth?: number | null;
    mode?: number | null;
    operationType?: number | null;
    stepId?: string | null;
    createdAt?: string | null;
    startedAt?: string | null;
    durationMs?: number | null;
    constructorStart?: string | null;
    constructorMs?: number | null;
    hasException?: boolean | null;
};
export type CallerEvidence = {
    rowId: string; status: string; parentId?: string | null; reason: string;
    strictCandidates: string[]; uncertainCandidates: string[]; provisional: boolean;
};
export type SearchResult = { rows: TraceRow[]; limited: boolean; warnings: string[] };
export type Investigation = {
    rows: TraceRow[];
    operations: { requestId: string | null; message: string | null; entity: string | null; rowIds: string[] }[];
    links: CallerEvidence[]; partial: boolean; warnings: string[]; snapshotId: string;
    metrics: {
        executionCount: number; requestCount: number; maxDepth: number | null; syncWindowMs: number | null;
        syncCoveredMs: number | null; exceptionCount: number | null; classifiedCount: number
    };
};
export type Detail = { state: 'available' | 'emptyOrRestricted' | 'clipped'; text: string | null; unmasked?: boolean };
export type TraceApi = <T>(path: 'search' | 'open' | 'detail', body: object, signal: AbortSignal) => Promise<T>;
export type Intent = 'open' | 'reconnect' | 'switch';
export type Page =
    'Overview'
    | 'Audit administration'
    | 'Trace Explorer'
    | 'Analytics'
    | 'Compare'
    | 'Investigations'
    | 'Saved views'
    | 'Environments'
    | 'Settings';
