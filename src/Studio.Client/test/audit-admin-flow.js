// Browser fixture for the isolated Playwright runner. No external connections.
export default async function auditAdministration(page, origin) {
    const id = i => 'fc15a71a-04d9-4d0c-8ec9-02afa437f0a' + i;
    const active = {
        id: id(0), tenantId: id(1), organizationId: id(2), method: 'microsoft', name: 'Test environment',
        account: 'Policy administrator', url: 'https://studio-test.example', kind: 'sandbox', scope: 'verified-test',
        traceAccess: false, capabilities: {classify: false, detail: false}
    };
    const session = {configured: true, authenticated: true, csrf: 'browser-test', auditEnabled: true,
        active, owner: {name: 'Studio user', tenantId: id(3), objectId: id(4)},
        environments: [active], expiresInMs: 3600000};
    const state = {administrator: true, revision: 0, invitations: [], history: [], members: [], policy: {
        fields: [], serviceOnly: true, graceMinutes: 0, microsoftReveal: 'masked', applicationReveal: 'masked',
        traceLookup: 'off', pageSize: 100, maxDays: 7, maxPages: 10, archive: false,
        sharing: false, earlyDeletion: false, noteDays: 30, snapshotDays: 7
    }};
    const unexpected = [];
    await page.route('**/api/v1/**', async route => {
        const req = route.request(), path = req.url().split('/api/v1/')[1], headers = req.headers();
        if (path === 'session') return route.fulfill({json: session});
        if (path !== 'audit/admin' || headers['x-studio-scope'] !== active.scope || headers['x-csrf'] !== session.csrf) {
            unexpected.push(path);
            return route.abort();
        }
        const {tenantId, organizationId, command} = req.postDataJSON();
        if (organizationId !== active.organizationId || tenantId !== active.tenantId || !command.operationId)
            return route.abort();
        if (command.action !== 'describe') {
            if (command.revision !== state.revision) return route.fulfill({status: 409});
            if (command.action === 'policy') state.policy = command.policy;
            else if (command.action === 'grant') state.members = [command.member];
            else if (command.action === 'approve' && command.proposalId === state.pending.id) {
                state.policy = state.pending.policy;
                delete state.pending;
            }
            state.history.unshift({actor: id(5), action: command.action, revision: ++state.revision,
                time: new Date().toISOString(), reason: command.reason || 'policy-review'});
        }
        return route.fulfill({json: state});
    });
    page.setDefaultTimeout(10000);
    await page.goto(origin);
    const click = label => page.getByRole('button', {name: label, exact: true}).click();
    await click('Enrol environment');
    await page.getByLabel('Rules by table and field').fill('mask account.taxid');
    await click('Review changes');
    await click('Publish policy');
    await page.getByText('Saved. Version 2 is active.').waitFor();
    if (!state.policy.fields[0]?.mask) throw new Error('Mask missing');
    await click('Access');
    await page.getByLabel('Person’s object ID').fill(id(6));
    await page.getByLabel('Policy manager').check();
    await click('Set access');
    await click('Confirm access');
    await page.getByText('Saved. Version 3 is active.').waitFor();
    if (state.members[0].objectId !== id(6) || !state.members[0].roles.includes('manager')) throw new Error('Invalid grant');
    state.pending = {id: id(7), author: id(6), revision: 3, policy: {...state.policy, graceMinutes: 4}};
    await click('Reload policy');
    await click('Approve version');
    await page.getByText('Saved. Version 4 is active.').waitFor();
    await click('Policy');
    if (await page.getByLabel('Outage grace (minutes)').inputValue() !== '4') throw new Error('Policy unchanged');
    state.administrator = false;
    state.pending = {id: id(8), author: id(6), revision: 4, policy: {...state.policy, serviceOnly: false}};
    await click('Reload policy');
    await page.getByRole('heading', {name: 'Pending approval · v4'}).waitFor();
    if (await page.getByRole('button', {name: 'Access', exact: true}).count() ||
        await page.getByRole('button', {name: 'Approve version'}).count()) throw new Error('Unexpected manager permissions');
    await page.getByLabel('Rules by table and field').fill('mask account.taxid\nreview account.taxid');
    await click('Review changes');
    await page.getByText('Remove the duplicate rule for account.taxid.').waitFor();
    if (state.revision !== 4) throw new Error('Invalid bulk edits reached the service');
    if (unexpected.length) throw new Error('Unexpected data access');
    return 'Enrolment, masking, scoped grant and approval passed without investigation requests.';
}
