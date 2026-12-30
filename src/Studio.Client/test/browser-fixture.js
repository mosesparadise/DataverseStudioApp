// Load in an isolated playwright-cli session against local Vite preview on port 5181.
// No test route or data in this file is served by the application.
async page => {
    await page.unrouteAll();
    const tenantId = '11111111-1111-4111-8111-111111111111';
    const id = n => '22ba' + String(n).padStart(4, '0') + '-2222-4222-8222-222222222222';
    const card = {
        id: id(1), tenantId, organizationId: id(2), name: 'Finance • North America', kind: 'unknown',
        account: 'support@customer.example', url: 'https://north-america.example', capture: 'all', method: 'microsoft'
    };
    const owner = {name: 'Owner', tenantId, objectId: id(5)};
    const assigned = {...card, id: id(10), label: 'Finance triage', shared: true, kind: 'vault', clientId: id(11)};
    const managed = {tenantId, organizationId: id(20), name: 'Central support', url: 'https://central.example'};
    const delegated = {...managed, id: id(21), label: 'Central support', shared: true, kind: 'secret', clientId: id(22)};
    const applications = {enabled: true, installed: true, vault: true, remember: true, options: [assigned], managed: [managed]};
    const admin = {administrator: true, assignedOnly: false, revision: 1, applications: [assigned],
        grants: [{...owner, clientId: assigned.clientId, level: 'Metadata', manager: false}]};
    const manager = {administrator: false, assignedOnly: true, revision: 1, applications: [delegated],
        grants: [{...owner, clientId: delegated.clientId, level: 'Classify', manager: true}]};
    const state = {
        configured: true,
        authenticated: true,
        expiresInMs: 3_600_000,
        owner, applications,
        csrf: 'test-csrf',
        environments: [card],
        active: {...card, scope: 'only-in-test', capabilities: {classify: true, detail: true}},
        pending: null
    };
    const rows = Array.from({length: 40}, (_, i) => ({
        id: id(i + 100),
        correlationId: id(300 + Math.floor(i / 5)),
        requestId: id(400 + Math.floor(i / 5) * 10 + Math.floor(i % 5 / 2)),
        typeName: 'Ledger.Workflow.' + ['CalculateDiscount', 'CalculateSurcharges', 'RegisterPayment', 'UpdateBalance', 'PostReceipt'][i % 5],
        message: i % 5 < 2 ? 'Update' : 'Create',
        entity: i % 5 < 2 ? 'account' : 'invoice',
        mode: i % 5 === 4 ? 1 : 0,
        depth: 1 + Math.floor(i % 5 / 2),
        startedAt: new Date(Date.UTC(2026, 11, 15, 13, 54 - Math.floor(i / 5), 0, i % 5 * 30)).toISOString(),
        durationMs: 180 - (i % 5) * 32
    }));
    let snapshot = 0, challengeTab, staged, sequence = 50;
    await page.route('http://127.0.0.1:5181/api/v1/**', async route => {
        const req = route.request(), path = req.url().split('/api/v1/')[1], body = req.postDataJSON() || {},
            headers = req.headers();
        if (path === 'auth/challenge/fixture') {
            state.pending = {tenantId, account: card.account, choices: [card], verified: null};
            return route.fulfill({status: 302, headers: {location: '/'}});
        }
        if (!headers['x-studio-tab'] || (path !== 'session' && headers['x-csrf'] !== state.csrf) ||
            (challengeTab && challengeTab !== headers['x-studio-tab']) ||
            (path.startsWith('traces/') && headers['x-studio-scope'] !== state.active?.scope)) return route.abort();
        const json = data => route.fulfill({json: data});
        const reject = (message, status = 403) => route.fulfill({status, json: {message, code: 'forbidden'}});
        const all = rows.map((r, i) => ({...r, hasException: body.classify ? i % 5 === 2 : null}));
        if (path === 'session') return json(state);
        if (path === 'applications/admin' || path === 'applications/change') {
            const data = body.organizationId === managed.organizationId ? manager : admin;
            if (path === 'applications/admin') return json(data);
            const c = body.change;
            if (c.revision !== data.revision) return reject('Stale revision', 409);
            if (c.action === 'policy' && data.administrator) data.assignedOnly = c.assignedOnly;
            else if (c.action === 'disable' && data.administrator) {
                data.applications = data.applications.filter(a => a.clientId !== c.clientId);
                applications.options = applications.options.filter(a => a.clientId !== c.clientId || !a.shared);
            } else {
                const manager = ['manager', 'unmanage'].includes(c.action);
                if (!data.administrator && (manager || c.level === 'Detail' || c.objectId === owner.objectId)) return reject('Manager limit');
                data.grants = data.grants.filter(g => !(g.clientId === c.clientId && g.objectId === c.objectId &&
                    g.tenantId === c.tenantId && g.manager === manager));
                if (['manager', 'grant'].includes(c.action)) data.grants.push({...c, manager});
            }
            data.revision++;
            return json(data);
        }
        if (path === 'applications/verify') {
            const option = applications.options.find(o => o.id === body.optionId);
            if (body.optionId && (!option || body.credential || body.clientId || body.url)) return reject('Invalid selection');
            if (body.shared && body.revision !== admin.revision) return reject('Stale revision', 409);
            if (!body.shared && !option?.shared && admin.assignedOnly) return reject('This environment requires an assigned application.');
            if (body.credential?.secret === 'reject-me') return reject('Application verification failed.');
            if (!option && !body.credential) return reject('Missing credential');
            const target = (option?.url || body.url) === card.url ? card :
                {...card, name: 'Treasury', tenantId: body.tenantId, organizationId: id(6), url: body.url, id: id(7)};
            staged = option || (body.shared || body.remember ?
                {...target, id: id(++sequence), shared: Boolean(body.shared), clientId: body.clientId,
                    label: body.label, kind: body.credential.kind} : undefined);
            const verified = {...target, id: id(9), account: option?.label || body.label,
                clientId: option?.clientId || body.clientId, credentialId: staged?.id || null,
                method: option?.shared || body.shared ? 'assigned' : 'direct',
                capabilities: {classify: !option?.shared, detail: !option?.shared}};
            state.pending = {tenantId, verified, account: verified.account, choices: [], shared: Boolean(body.shared)};
            return json(verified);
        }
        if (path === 'applications/share' && state.pending?.shared && body.id === id(9)) {
            admin.applications = [...admin.applications.filter(a => a.clientId !== staged.clientId), staged];
            admin.revision++;
            state.pending = null;
            staged = null;
            return json({});
        }
        if (path === 'applications/forget') {
            applications.options = applications.options.filter(o => o.id !== body.id || o.shared);
            if (state.active?.credentialId === body.id) state.active = null;
            return json({});
        }
        if (path === 'environments/begin') {
            challengeTab = headers['x-studio-tab'];
            return json({redirect: '/api/v1/auth/challenge/fixture'});
        }
        if (path === 'environments/verify' && body.id === card.id) {
            state.pending.verified = {...card, id: id(9), capabilities: {classify: false, detail: false}};
            return json(state.pending.verified);
        }
        if (path === 'environments/open' && body.id === id(9) && !state.pending?.shared) {
            const verified = state.pending.verified;
            const saved = {...verified, id: verified.organizationId === card.organizationId ? card.id : id(7)};
            state.environments = [...state.environments.filter(e => e.id !== saved.id), saved];
            if (staged && !staged.shared)
                applications.options = [...applications.options.filter(o => o.shared || o.clientId !== staged.clientId), staged];
            state.active = {...saved, scope: 'new-scope-' + (++sequence)};
            staged = null;
            state.pending = null;
            return json({});
        }
        if (path === 'environments/cancel') {
            state.pending = null;
            staged = null;
            return json({});
        }
        if (path.startsWith('traces/') && ((body.classify && !state.active.capabilities.classify) ||
            (path === 'traces/detail' && !state.active.capabilities.detail))) return reject('Access level exceeded.');
        if (path === 'traces/search') {
            if (body.typeName === 'revoked') {
                state.active = null;
                return route.fulfill({status: 403, json: {code: 'forbidden', message: 'Access revoked'}});
            }
            return json({rows: all, limited: false, warnings: []});
        }
        if (path === 'traces/open') {
            const match = all.filter(r => r.correlationId === body.correlationId);
            state.active.correlationId = match.length ? body.correlationId : null;
            return json({
                rows: match, snapshotId: String(++snapshot), warnings: [], partial: false,
                links: match.map(r => ({
                    rowId: r.id,
                    status: r.depth === 1 ? 'topLevelObserved' : 'unavailable',
                    reason: 'precisionUnverified',
                    strictCandidates: [],
                    uncertainCandidates: []
                })),
                operations: [...new Set(match.map(r => r.requestId))].map(requestId => ({
                    requestId, message: match.find(r => r.requestId === requestId).message,
                    rowIds: match.filter(r => r.requestId === requestId).map(r => r.id)
                })),
                metrics: {
                    executionCount: match.length,
                    requestCount: 3,
                    maxDepth: 3,
                    syncWindowMs: 180,
                    syncCoveredMs: 180,
                    classifiedCount: body.classify ? 5 : 0
                }
            });
        }
        if (path === 'traces/detail' && body.snapshotId === String(snapshot)) {
            if (body.field === 'messageblock') {
                const execution = rows.find(r => r.id === body.traceId) || rows[0];
                const lines = [];
                const trace = (text, level = 'INFO') => {
                    const elapsed = Math.round(lines.length * execution.durationMs / 99);
                    const time = new Date(Date.parse(execution.startedAt) + elapsed).toISOString();
                    lines.push(`${time}  ${level.padEnd(5)}  ${text}`);
                };
                const field = (key, value) => trace(`${key.padEnd(20)} = ${value}`);
                trace(`Entering ${execution.typeName}.Execute`);
                field('CorrelationId', execution.correlationId);
                field('RequestId', execution.requestId);
                field('MessageName', execution.message);
                field('PrimaryEntityName', execution.entity);
                field('Depth', execution.depth);
                field('Mode', execution.mode === 1 ? 'Asynchronous' : 'Synchronous');
                field('Stage', execution.mode === 1 ? 'PostOperation (40)' : 'PreOperation (20)');
                field('InputParameters', 'Target');
                field('InitiatingUserId', '[redacted]');
                field('TransactionCurrency', 'USD');
                trace('RetrieveMultiple returned 84 ledger rules in 14 groups.');
                for (let group = 1; group <= 14; group++) {
                    const code = String(group).padStart(2, '0');
                    trace(`Rule group ${code} of 14 • evaluating six entries`);
                    field('LedgerCode', `GL-${1100 + group}`);
                    field('EffectiveOn', '2026-12-01');
                    if ([1, 5, 10, 14].includes(group))
                        trace(`Mapping fallback for group ${code}. Using the default tax region.`, 'WARN');
                    else trace('Resolved tax region from the billing address.', 'DEBUG');
                    trace('Checking the effective date and currency precision.', 'DEBUG');
                    trace(`Rule group ${code} complete. One matching entry retained.`);
                }
                trace(JSON.stringify({event: 'ledger.validation', evaluated: 84, matched: 14, fallbacks: 4}));
                trace('Masked text <img src=x>');
                trace(execution.typeName.endsWith('.RegisterPayment')
                    ? 'Payment reference missing. Rolling back this request.'
                    : 'Ledger rule validation complete.');
                trace('Operation finished.');
                return json({state: 'available', text: lines.join('\n')});
            }
            if (body.field === 'exceptiondetails') {
                const index = rows.findIndex(r => r.id === body.traceId);
                if (index % 5 !== 2) return json({state: 'emptyOrRestricted', text: null});
                const stack = [
                    'Microsoft.Xrm.Sdk.InvalidPluginExecutionException: Payment reference missing.',
                    ' ---> System.ArgumentException: A reference is required before posting. (Parameter \'reference\')',
                    '   at Ledger.Validation.RequiredField.Check(String reference) in RequiredField.cs:line 42',
                    '   at Ledger.Validation.PaymentValidator.Validate(Entity invoice) in PaymentValidator.cs:line 87',
                    '   at Ledger.Services.PostingService.Prepare(Entity target, ITracingService trace)',
                    '   at Ledger.Services.PaymentService.Register(Entity invoice)',
                    '   at Ledger.Workflow.RegisterPayment.Execute(IServiceProvider serviceProvider) in RegisterPayment.cs:line 116',
                    '   --- End of inner exception stack trace ---',
                    '   at Ledger.Workflow.RegisterPayment.Execute(IServiceProvider serviceProvider) in RegisterPayment.cs:line 124',
                    '   at Ledger.Workflow.PluginBase.ExecuteInternal(IServiceProvider serviceProvider)',
                    '   at Microsoft.Crm.Sandbox.SandboxWorker.ExecutePlugin(IPlugin plugin, IServiceProvider provider)',
                    '   at Microsoft.Crm.Sandbox.SandboxWorker.Execute(PluginExecutionContext context)',
                    '   at Microsoft.Crm.Sandbox.SandboxClient.ExecutePlugin(PluginRequest request)'
                ];
                // Two nested organization requests unwind through the same platform pipeline.
                const pipeline = [
                    'Extensibility.PluginStep.Execute(PipelineExecutionContext context)',
                    'Extensibility.PipelineInstrumentation.ExecuteStep(Action action)',
                    'Extensibility.Pipeline.ExecuteStep(IPipelineStep step, PipelineExecutionContext context)',
                    'Extensibility.Pipeline.ExecuteStage(Int32 stage, PipelineExecutionContext context)',
                    'Extensibility.Pipeline.Execute(PipelineExecutionContext context)',
                    'Extensibility.MessageProcessor.RunPipeline(ExecutionContext context)',
                    'Extensibility.MessageProcessor.ExecuteInternal(ExecutionContext context)',
                    'Extensibility.MessageProcessor.Execute(OrganizationRequest request, ExecutionContext context)',
                    'BusinessEntities.RequestExecutor.ExecuteInTransaction(OrganizationRequest request)',
                    'BusinessEntities.TransactionScope.Execute[T](Func`1 operation)',
                    'BusinessEntities.RequestExecutor.Execute(OrganizationRequest request)',
                    'BusinessEntities.PlatformMessageDispatcher.Dispatch(OrganizationRequest request)',
                    'ObjectModel.OrganizationService.ExecuteCore(OrganizationRequest request)',
                    'ObjectModel.OrganizationService.Execute(OrganizationRequest request)',
                    'Services.OrganizationServiceProxy.ExecuteInternal(OrganizationRequest request)',
                    'Services.ServiceChannel.Invoke[T](Func`1 action)',
                    'Services.OrganizationServiceProxy.Execute(OrganizationRequest request)',
                    'Sdk.Proxy.OrganizationService.Execute(OrganizationRequest request)',
                    'Sdk.Proxy.OrganizationService.ProcessRequest(OrganizationRequest request)',
                    'Sdk.Proxy.OrganizationService.Invoke(OrganizationRequest request)'
                ];
                const frames = pipeline.map(frame => `   at Microsoft.Crm.${frame}`);
                stack.push(...frames,
                    '   at Microsoft.Xrm.Sdk.Client.OrganizationServiceProxy.Create(Entity entity)',
                    '   at Ledger.Services.InvoiceFactory.CreateInvoice(Entity account)',
                    '   at Ledger.Workflow.CalculateSurcharges.Execute(IServiceProvider serviceProvider)',
                    '   at Ledger.Workflow.PluginBase.ExecuteInternal(IServiceProvider serviceProvider)',
                    '   at Microsoft.Crm.Sandbox.SandboxWorker.ExecutePlugin(IPlugin plugin, IServiceProvider provider)',
                    ...frames,
                    '   at Microsoft.Xrm.Sdk.Client.OrganizationServiceProxy.Update(Entity entity)',
                    '   at Ledger.Import.AccountWriter.Save(Entity account)',
                    '   at Ledger.Import.BatchProcessor.ApplyChanges(IEnumerable`1 accounts)',
                    '   at Ledger.Import.BatchProcessor.Run()',
                    '   at Ledger.Import.Program.Main(String[] args)',
                    'ErrorCode: -2147220891 (0x80040265)',
                    'Reference: [redacted] <img src=x>',
                    `DiagnosticBuffer: ${'0A1B2C3D4E5F6789'.repeat(64)}`,
                    `CorrelationId: ${rows[index].correlationId}`,
                    'End of exception details.');
                return json({state: 'available', text: stack.join('\n')});
            }
        }
        if (path === 'environments/disconnect') {
            state.active = null;
            return json({})
        }
        return route.abort();
    });
    await page.setViewportSize({width: 1440, height: 950});
    await page.goto('http://127.0.0.1:5181/');
}
