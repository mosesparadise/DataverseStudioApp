// Run after browser-fixture.js in the isolated local preview. Simulate a disappearing execution.
async page => {
    if (page.url() !== 'http://127.0.0.1:5181/') throw new Error('Start the isolated browser fixture first.');
    const inspector = page.locator('.execution-inspector');
    await inspector.waitFor({timeout: 6000});
    const groups = page.locator('.trace-card');
    if (await groups.count() !== 8) throw new Error('Expected eight sample groups.');
    const endpoint = 'http://127.0.0.1:5181/api/v1/traces/open';
    const missing = async route => {
        const {correlationId} = route.request().postDataJSON();
        // A partial response still has another execution from the same correlation.
        return route.fulfill({json: {
            rows: [{id: '22ba0999-2222-4222-8222-222222222222', correlationId, depth: 1}],
            snapshotId: 'partial', warnings: [], partial: true, links: [], operations: [], metrics: {}
        }});
    };
    await page.route(endpoint, missing);
    try {
        await groups.nth(1).click({timeout: 4000});
        await page.getByText('The selected execution is absent', {exact: false}).waitFor({timeout: 4000});
        if (await inspector.count()) throw new Error('A different execution was shown.');
    } finally {
        await page.unroute(endpoint, missing);
    }
    await page.getByRole('button', {name: 'Retry', exact: true}).click({timeout: 4000});
    await inspector.waitFor({timeout: 4000});
    await groups.first().click({timeout: 4000});
    await inspector.waitFor({timeout: 4000});
    return {missingExecution: 'rejected', retry: 'passed'};
}
