import type {Applications, Card, CredentialKind, Grant, Intent, Level, Management, Method, Owner, Target} from './contracts';
import {isGuid} from './trace.ts';

export const methodNames: Record<Method, string> = {
    microsoft: 'Microsoft account', direct: 'Direct application', assigned: 'Assigned application'
};
export const credentialNames: Record<CredentialKind, string> = {
    secret: 'Client secret', pfx: 'PFX certificate', installed: 'Installed certificate', vault: 'Azure Key Vault'
};
export const access = (card: Card) => card.traceAccess === false ? 'Audit administration only' : !card.capabilities ? 'Unconfirmed' :
    card.capabilities.detail ? 'Detail (masked)' : card.capabilities.classify ? 'Classify' : 'Metadata only';

export function sameTarget(a: Target, b: Target) {
    return a.tenantId.toLowerCase() === b.tenantId.toLowerCase() &&
        a.organizationId.toLowerCase() === b.organizationId.toLowerCase() &&
        a.url.toLowerCase().replace(/\/$/, '') === b.url.toLowerCase().replace(/\/$/, '');
}

export function reopenId(active: Card | null | undefined, verified: Card) {
    return active?.correlationId && isGuid(active.correlationId) && sameTarget(active, verified)
        ? active.correlationId : undefined;
}

export function connectionMethods(target: Card | null, intent: Intent, apps?: Applications | null): Method[] {
    const last = target?.method ?? 'microsoft';
    const methods: Method[] = ['microsoft'];
    if (apps?.enabled && !apps.unavailable && credentialKinds(apps).length) {
        if (apps.direct !== false) methods.push('direct');
        if (apps.assigned !== false) methods.push('assigned');
    }
    return target && intent !== 'switch' ? methods.filter(m => m === last) : methods;
}

export function availableOptions(apps: Applications, target: Card | null, intent: Intent, method: Method) {
    if (method === 'microsoft' || !connectionMethods(target, intent, apps).includes(method)) return [];
    const kinds = credentialKinds(apps);
    return apps.options.filter(option => kinds.includes(option.kind) && option.shared === (method === 'assigned') && (!target ||
        (sameTarget(target, option) && (intent === 'switch' ||
            (target.clientId === option.clientId && target.credentialId === option.id)))));
}

export function credentialKinds(apps: Applications): CredentialKind[] {
    const kinds: CredentialKind[] = [];
    if (apps.secret !== false) kinds.push('secret');
    if (apps.pfx !== false) kinds.push('pfx');
    if (apps.installed) kinds.push('installed');
    if (apps.vault) kinds.push('vault');
    return kinds;
}

export function appOrigin(value: string) {
    return /^https:\/\/[a-z0-9.-]+\/?$/i.test(value);
}

export const maxCertificateBytes = 256 * 1024;
export async function credential(kind: CredentialKind, fields: {
    secret: string; password: string; reference: string; file?: Blob
}) {
    if (kind === 'secret') {
        if (!fields.secret.trim()) throw new Error('Enter a client secret.');
        return {kind, secret: fields.secret};
    }
    if (kind === 'pfx') {
        if (!fields.file?.size || fields.file.size > maxCertificateBytes)
            throw new Error('Choose a nonempty PFX file up to 256 KiB.');
        if (!fields.password) throw new Error('Enter the PFX password.');
        const bytes = new Uint8Array(await fields.file.arrayBuffer());
        try {
            let binary = '';
            for (let i = 0; i < bytes.length; i += 8192) {
                binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
            }
            return {kind, pfx: btoa(binary), password: fields.password};
        } finally {
            bytes.fill(0);
        }
    }
    if (!fields.reference.trim()) throw new Error('Enter the signer alias supplied by your administrator.');
    return {kind, reference: fields.reference.trim()};
}

const levels: Level[] = ['Metadata', 'Classify', 'Detail'];
const isOwner = (owner: Owner, grant: Grant) => owner.tenantId.toLowerCase() === grant.tenantId.toLowerCase() &&
    owner.objectId.toLowerCase() === grant.objectId.toLowerCase();

export function allowedLevels(admin: Management, owner: Owner, clientId: string) {
    if (admin.administrator) return levels;
    const assignment = admin.grants.find(g => g.manager && g.clientId === clientId && isOwner(owner, g));
    return assignment ? levels.slice(0, levels.indexOf(assignment.level) + 1) : [];
}

export function canManageRecipient(admin: Management, owner: Owner, grant: Grant) {
    return admin.administrator || (!grant.manager && !isOwner(owner, grant) &&
        allowedLevels(admin, owner, grant.clientId).includes(grant.level));
}
