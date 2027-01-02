type Rule = { table: string; field: string; mask: boolean };
export type AuditPolicy = {
    serviceOnly: boolean; graceMinutes: number; fields: Rule[]; microsoftReveal: string;
    applicationReveal: string; maxDays: number; pageSize: number; snapshotDays: number;
    noteDays: number; archive: boolean; traceLookup: string; maxPages: number;
    sharing: boolean; earlyDeletion: boolean
};
export type Member = {objectId: string; clientId?: string | null; roles: string[]};
export type Proposal = {id: string; author: string; revision: number; policy: AuditPolicy};
export type AdminState = {
    administrator: boolean; revision: number; policy: AuditPolicy; pending?: Proposal;
    members: Member[];
    invitations: {id: string; member: Member; expires: string; accepted: boolean}[];
    history: {actor: string; time: string; action: string; reason: string; revision: number}[]
};

export const fieldText = (rules: Rule[]) =>
    rules.map(r => (r.mask ? 'mask ' : 'review ') + r.table + '.' + r.field).join('\n');

export function fieldRules(text: string): Rule[] {
    const used = new Set<string>();
    const rules: Rule[] = [];
    for (const [i, line] of text.split('\n').entries()) {
        if (!line.trim()) continue;
        const match = /^(mask|review) +([a-z][a-z0-9_]{0,127})\.([a-z][a-z0-9_]{0,127})$/.exec(line.trim());
        if (!match) throw new Error('Line ' + (i + 1) + ' needs mask or review followed by table.field in lowercase.');
        const [, mode, table, field] = match, name = table + '.' + field;
        if (used.has(name)) throw new Error('Remove the duplicate rule for ' + name + '.');
        used.add(name);
        rules.push({table, field, mask: mode === 'mask'});
    }
    if (rules.length > 128) throw new Error('Use up to 128 field rules.');
    return rules;
}

export const policyLabels = {
    serviceOnly: 'Require service processing', graceMinutes: 'Outage grace (minutes)',
    microsoftReveal: 'Microsoft account reveal ceiling', applicationReveal: 'Application reveal ceiling',
    traceLookup: 'Related traces', maxDays: 'Search window (days)', pageSize: 'Rows per page',
    maxPages: 'Pages per search', snapshotDays: 'Masked snapshots (days)', noteDays: 'Shared annotations (days)',
    sharing: 'Enable case sharing', archive: 'Allow independent archives', earlyDeletion: 'Allow early deletion'
};

export type Difference = [string, string, string];
export function policyChanges(before: AuditPolicy, after: AuditPolicy): Difference[] {
    const changes: Difference[] = [];
    const label = (v: boolean | number | string) => typeof v === 'boolean' ? v ? 'Yes' : 'No' : String(v);
    for (const key of Object.keys(policyLabels) as (keyof typeof policyLabels)[]) {
        if (before[key] !== after[key]) changes.push([policyLabels[key], label(before[key]), label(after[key])]);
    }
    const index = (p: AuditPolicy) => new Map(p.fields.map(r => [r.table + '.' + r.field, r.mask ? 'Always mask' : 'Reviewed']));
    const previous = index(before), next = index(after);
    for (const name of new Set([...previous.keys(), ...next.keys()])) {
        const from = previous.get(name) ?? 'Automatic', to = next.get(name) ?? 'Automatic';
        if (from !== to) changes.push([name, from, to]);
    }
    return changes;
}
