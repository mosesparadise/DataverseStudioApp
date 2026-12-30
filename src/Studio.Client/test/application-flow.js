// Run immediately after browser-fixture.js. Simulates application access without a Dataverse or Microsoft login.
async page => {
    if (page.url() !== 'http://127.0.0.1:5181/') throw new Error('Start with the isolated fixture.');
    const check = (ok, message) => { if (!ok) throw new Error(message); };
    const button = name => page.getByRole('button', {name, exact: true});
    const input = name => ['Credential type', 'Role', 'Maximum access', 'Shared application'].includes(name) ?
        page.getByRole('combobox', {name, exact: true}) : page.getByLabel(name, {exact: true});
    const click = name => button(name).click({timeout: 4000});
    const heading = name => page.getByRole('heading', {name, exact: true}).waitFor({timeout: 4000});
    const id = n => '22ba' + String(n).padStart(4, '0') + '-2222-4222-8222-222222222222';
    const client = id(42), secret = 'test-secret-marker';
    let reopened = 0, details = 0, detailScope, requests = [];
    function observe(req) {
        const path = req.url().split('/api/v1/')[1];
        if (path === 'applications/verify') {
            const {credential, remember, optionId, intent, clientId} = req.postDataJSON();
            requests.push({kind: credential?.kind, remember, optionId, intent, clientId});
        }
        if (path === 'traces/open') {
            const body = req.postDataJSON();
            if (body.correlationId === id(300) && !body.classify &&
                Object.keys(body).length === 2 && req.headers()['x-studio-scope'] !== 'only-in-test') reopened++;
        }
        if (path === 'traces/detail') {
            details++;
            detailScope = req.headers()['x-studio-scope'];
        }
    }
    page.on('request', observe);
    page.setDefaultTimeout(4500);
    const enter = async (label, value = client) => {
        await input('Application (client) ID').fill(value);
        await input('Application label').fill(label);
    };
    const verify = async () => {
        await click('Verify application');
        await heading('Review environment');
        check(!await page.locator('input[type=password]').count(), 'Credential retained on review');
    };
    const direct = async () => {
        await click('Switch account');
        await click('Direct application');
        await enter('Read diagnostics');
    };
    const assign = async (person, level) => {
        await input('Recipient Studio tenant ID').fill(id(70));
        await input('Recipient Studio object ID').fill(person);
        await input('Maximum access').selectOption(level);
        await click('Review access');
        await click('Confirm change');
        await heading('Manage access');
    };
    const layout = async () => {
        const dialog = page.locator('dialog[open]');
        check(await dialog.evaluate(d => d.scrollWidth === d.clientWidth &&
            d.querySelector('.modal-body').scrollWidth === d.querySelector('.modal-body').clientWidth),
            'Horizontal dialog overflow');
    };
    try {
        await button('Trace messages').waitFor();
        check(await page.locator('.trace-card').count() === 8, 'Baseline groups');
        await click('Trace messages');
        await page.getByText(/Entering Ledger/).first().waitFor({timeout: 4000});
        await direct();
        check(!await page.getByLabel(/Remember this credential/).isChecked(), 'Default storage');
        await input('Client secret').fill('reject-me');
        await click('Verify application');
        await page.getByText('Application verification failed.').waitFor({timeout: 4000});
        check(await input('Client secret').inputValue() === '', 'Failed secret retained');
        await click('Cancel');
        check(await page.locator('.trace-card').count() === 8, 'Failed verification removed prior results');
        check(await button('Switch account').evaluate(b => document.activeElement === b), 'Cancel did not restore focus');

        for (const kind of ['installed', 'vault', 'pfx']) {
            await direct();
            await input('Credential type').selectOption(kind);
            if (kind === 'pfx') {
                await page.getByText(/private key and PFX password/).waitFor();
                // This file has deliberately invalid bytes. Only the local mock reads it.
                await input('PFX file (up to 256 KiB)').evaluate(el => {
                    const data = new DataTransfer();
                    data.items.add(new File(['fixture'], 'synthetic.pfx'));
                    el.files = data.files;
                });
                await input('PFX password').fill(secret);
            } else await input('Approved signer alias').fill('test-signer');
            await verify();
            check(requests.at(-1).kind === kind && requests.at(-1).remember === false, 'Credential kind');
            await click('Cancel');
        }

        await click('Environments');
        await click('Manage access');
        await heading('System Administrator');
        await layout();
        await click('Require assignments');
        await click('Confirm change');
        await click('Allow direct connections');
        await click('Confirm change');
        await input('Role').waitFor();
        check(await input('Maximum access').inputValue() === 'Metadata', 'New access must default to metadata');
        await assign(id(71), 'Detail');
        await input('Role').selectOption('manager');
        await assign(id(72), 'Classify');
        await page.getByText('Access Manager · Classify').waitFor();
        await click('Add shared application');
        await enter('Operations');
        await input('Client secret').fill(secret);
        await click('Verify application');
        await click('Save shared application');
        await click('Manage access');
        await input('Shared application').selectOption(client);
        await click('Rotate credential');
        check(!await input('Application (client) ID').isEditable(), 'Rotation must pin client');
        await input('Client secret').fill(secret);
        await click('Verify application');
        await click('Save shared application');

        await page.getByRole('button', {name: /Central support/}).click();
        await heading('Studio Access Manager');
        check(await input('Maximum access').locator('option').count() === 2, 'Manager level cap');
        check(!await button('Add shared application').count() && !await input('Role').count(), 'Escalation controls');
        await assign(id(73), 'Metadata');
        await click('Revoke');
        await click('Confirm change');
        await heading('Studio Access Manager');
        await click('Close');
        await click('Open Trace Explorer');

        await page.setViewportSize({width: 320, height: 640});
        await click('Switch account');
        await click('Assigned application');
        await layout();
        check(!await page.locator('input[type=password]').count(), 'Assigned path asked for credentials');
        await verify();
        await layout();
        await click('Switch and reopen');
        await page.getByRole('button', {name: 'Trace messages', disabled: true}).waitFor();
        check(await button('Trace messages').isDisabled(), 'Metadata exposed detail');
        check(await input('Search traces').inputValue() === id(300), 'Wrong correlation');
        check(reopened === 1 && details === 1 && detailScope === 'only-in-test', 'Unsafe or duplicate open');
        check(!requests.at(-1).kind && requests.at(-1).optionId === id(10), 'Assignment selection');
        check(!await page.getByText(/Entering Ledger/).count(), 'Previous body visible');

        await page.setViewportSize({width: 1440, height: 950});
        await direct();
        await input('Client secret').fill(secret);
        await page.getByLabel(/Remember this credential/).check();
        await verify();
        await click('Switch only');
        await heading('Start a new investigation');
        check(requests.at(-1).remember && !await page.locator('.trace-card').count(), 'Switch-only or opt-in');
        await input('Search traces').fill('revoked');
        await click('Search');
        await heading('Environments');
        check(await page.locator('.environment-card').count() === 1, 'Duplicate environment');
        await click('Reconnect to Finance • North America');
        await verify();
        check(requests.at(-1).intent === 'reconnect' && requests.at(-1).optionId && !requests.at(-1).kind,
            'Reconnect must use remembered credential');
        await click('Open now');
        await button('Trace messages').waitFor();
        // Hold the old account's body until a different identity owns the workspace.
        let unblock, started;
        const gate = new Promise(resolve => { unblock = resolve; });
        const caught = new Promise(resolve => { started = resolve; });
        const delayed = async route => {
            started();
            await gate;
            await route.fulfill({json: {state: 'available', text: 'STALE-REPLY'}}).catch(() => {});
        };
        await page.route('**/api/v1/traces/detail', delayed);
        try {
            await click('Trace messages');
            await caught;
            await click('Switch account');
            await click('Assigned application');
            await verify();
            await click('Switch and reopen');
            await page.getByRole('button', {name: 'Trace messages', disabled: true}).waitFor();
        } finally {
            unblock();
            await page.unroute('**/api/v1/traces/detail', delayed);
        }
        check(await button('Trace messages').isDisabled() && !await page.getByText('STALE-REPLY').count(),
            'Stale diagnostic reply crossed scopes');

        for (const cancel of [true, false]) {
            await click('Switch account');
            await click('Microsoft account');
            await click('Continue with Microsoft');
            await heading('Choose environment');
            if (cancel) await click('Cancel');
            else {
                await page.getByRole('radio').check();
                await click('Verify access');
                await click('Switch and reopen');
            }
            await button('Trace messages').waitFor();
            check(await input('Search traces').inputValue() === id(300), 'Delegated roundtrip lost the correlation');
        }
        await click('Studio settings');
        await click('Forget credential');
        await page.locator('dialog').getByRole('button', {name: 'Forget credential'}).click();
        await click('Environments');
        await heading('Environments');
        await click('Add environment');
        await click('Direct application');
        await input('Customer tenant ID').fill(id(90));
        await input('Environment URL').fill('https://treasury.example');
        await enter('Treasury app');
        await input('Client secret').fill(secret);
        await verify();
        await click('Open now');
        await click('Environments');
        check(await page.locator('.environment-card').count() === 2, 'Missing tenant');
        check(!await page.evaluate(s => [localStorage, sessionStorage, location.href, document.body.innerText]
            .some(x => JSON.stringify(x).includes(s)), secret), 'Credential marker leaked');
        return {verifications: requests.length, authorizedCorrelationReads: reopened, detailRequests: details, result: 'passed'};
    } finally {
        page.off('request', observe);
        page.setDefaultTimeout(30000);
    }
}
