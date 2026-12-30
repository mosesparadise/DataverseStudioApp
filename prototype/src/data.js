// MODULE: data.js

// A fixed UTC snapshot keeps pasted investigation links reproducible across reloads.
const DEMO_NOW = Date.parse('2026-12-28T10:42:00.000Z');
const DEMO_ENVIRONMENTS = [
    {
        id: 'contoso-prod',
        name: 'Contoso',
        subtitle: 'Production',
        url: 'contoso.crm4.dynamics.com',
        region: 'Europe',
        kind: 'production',
        logging: 'All',
        role: 'Demo administrator',
        color: 'teal'
    },
    {
        id: 'contoso-sandbox',
        name: 'Contoso',
        subtitle: 'Sandbox',
        url: 'contoso-sandbox.crm4.dynamics.com',
        region: 'Europe',
        kind: 'sandbox',
        logging: 'Exceptions',
        role: 'Demo administrator',
        color: 'violet'
    },
    {
        id: 'fabrikam-dev',
        name: 'Fabrikam',
        subtitle: 'Development',
        url: 'fabrikam-dev.crm.dynamics.com',
        region: 'United States',
        kind: 'development',
        logging: 'All',
        role: 'Demo administrator',
        color: 'blue'
    }
];

function demoGuid(seed) {
    const s = Number(seed) >>> 0;
    const part = n => (Math.imul(s + n, 2654435761) >>> 0).toString(16).padStart(8, '0');
    return `${part(0)}-${part(1).slice(0, 4)}-4${part(2).slice(1, 4)}-a${part(3).slice(1, 4)}-${part(4)}${part(5).slice(0, 4)}`;
}

// Hand-authored trace messages for the four walkthrough cases.
const SAMPLE_MESSAGES = {
    ValidateAccount: 'Target includes address1_line1, address1_city and address1_country.\nCountry normalized to GB. Account is active.\nAddress synchronization enabled for related contacts.',
    SynchroniseContacts: '2 active contacts on ACC-00941 marked for address sync.\nUpdating contact 1 of 2 with the new billing address.\nOrganizationService.Update returned a fault from EnrichContact.\nSkipping remaining contacts.',
    NormaliseContact: 'Comparing the update with the pre-image of CNT-57122.\nCountry: GB. Postcode unchanged and empty.\nAddress hash changed. Contact enrichment is required.',
    AuditContactChange: 'Address change detected for CNT-57122.\n3 columns changed. No previous postcode recorded.\nPrepared audit entry in the current transaction.',
    EnrichContact: 'Creating a billing address for contact CNT-57122.\nUsing country GB and address type Billing.\nOrganizationService.Create returned an exception from ValidateAddress.',
    QualifyLead: 'Qualification rules evaluated for lead LD-00753.\nExisting parent account matched. Creating opportunity in EUR.\nOpportunity created. Notification work queued.',
    CreateOpportunity: 'Mapping source campaign, budget and account from lead LD-00753.\nOwner resolved from territory Dublin.\nInitial stage: Qualify.',
    SendWelcomeNotification: 'Loaded onboarding template sales-intro-en-IE.\nPOST /notifications returned HTTP 202 in 151 ms.\nDelivery accepted by notification service.',
    CalculateOrderTotals: 'Recalculating sales order SO-24510 in GBP.\nChanged lines: 1. Freight excluded.\nLine recalculation returned 1,080.00 GBP.',
    ValidateOrderLine: 'Unit of measure: EA. Quantity: 20. Unit price: 60.00 GBP.\nLine subtotal before discounts: 1,200.00 GBP.',
    ApplyLineDiscount: 'Price tier: partner, 20 units. Discount rate: 10%.\nApplied discount: 120.00 GBP. Net subtotal: 1,080.00 GBP.',
    ApplyPricingPolicy: 'Evaluating revised discount bands for opportunity OPP-22094.\nRequested discount is within the account ceiling.',
    RecalculateForecast: 'Territory: West. Forecast period: 2026-Q4.\nProjected pipeline adjusted using the latest win probability.',
    UpdateForecastDetail: 'Processing estimated value change on OPP-22094.\nRecomputed the weighted contribution for 2026-Q4.',
};

function demoExecution(seed, base, fields = {}) {
    const name = fields.name || 'ValidateAccount';
    const ex = {
        id: demoGuid(seed),
        envId: 'contoso-prod',
        correlationId: demoGuid(900),
        requestId: demoGuid(901),
        name,
        typeName: `Contoso.Plugins.${name}`,
        message: 'Update',
        entity: 'account',
        depth: 1,
        mode: 'sync',
        operationType: 'Plug-in',
        stepId: demoGuid(seed + 10000),
        stage: 40,
        stageSource: 'instrumentation',
        version: '2.4.1',
        rank: 1,
        startMs: base,
        durationMs: 38,
        startedAt: new Date(base).toISOString(),
        createdAt: new Date(base + 1200).toISOString(),
        status: 'completed',
        exception: null,
        messageBlock: null,
        payloadState: 'available',
        parentExecutionId: null,
        parentEvidence: null,
        source: 'enhanced',
        spans: [],
        events: [],
        warnings: [], ...fields
    };
    ex.startedAt = new Date(ex.startMs).toISOString();
    if (ex.source === 'enhanced') {
        ex.constructorMs = 1 + Math.abs(seed % 4);
        ex.constructorStart = new Date(ex.startMs - ex.constructorMs).toISOString();
    }
    ex.createdAt = new Date(ex.startMs + ex.durationMs + 10).toISOString();
    ex.typeName = fields.typeName || `Contoso.Plugins.${ex.name}`;
    if (ex.messageBlock === null) {
        ex.messageBlock = [
            `[${name}] Enter ${ex.message} of ${ex.entity}`,
            `Execution context: depth=${ex.depth}, mode=${ex.mode}`,
            SAMPLE_MESSAGES[name] || 'Evaluating target attributes.',
            ex.status === 'exception' ? 'Execution stopped: ' + ex.errorMessage : `Exit ${name} after ${ex.durationMs} ms.`
        ].join('\n');
    }
    if (ex.status === 'exception' && !ex.exception) ex.exception = `Microsoft.Xrm.Sdk.InvalidPluginExecutionException: ${ex.errorMessage || 'The operation could not be completed.'}\n   at ${ex.typeName}.Execute(IServiceProvider serviceProvider)\n   at Microsoft.Crm.Sandbox.SandboxWorker.ExecutePlugin()`;
    if (ex.source === 'native') {
        ex.stageSource = 'current-registration';
        ex.status = ex.status === 'exception' ? 'exception' : 'unknown';
    }
    return ex;
}

function sampleShowcases() {
    const all = [], annotations = new Map();
    const base = DEMO_NOW - 74000, c = demoGuid(900), r1 = demoGuid(901), r2 = demoGuid(902), r3 = demoGuid(903);
    const root = demoGuid(102), enrich = demoGuid(105), leaf = demoGuid(106);
    const err = 'Postal code is required for country GB.';
    const records = [
        demoExecution(101, base, {name: 'ValidateAccount', durationMs: 18, stage: 20, requestId: r1}),
        demoExecution(102, base + 26, {
            name: 'SynchroniseContacts',
            durationMs: 894,
            requestId: r1,
            status: 'exception',
            errorMessage: 'Contact synchronisation failed. See the inner validation exception.',
            rank: 2
        }),
        demoExecution(103, base + 83, {
            name: 'NormaliseContact',
            durationMs: 44,
            depth: 2,
            entity: 'contact',
            requestId: r2,
            parentExecutionId: root,
            stage: 20
        }),
        demoExecution(104, base + 131, {
            name: 'AuditContactChange',
            durationMs: 8,
            depth: 2,
            entity: 'contact',
            requestId: r2,
            parentExecutionId: root,
            stage: 40,
            rank: 1
        }),
        demoExecution(105, base + 140, {
            name: 'EnrichContact',
            durationMs: 749,
            depth: 2,
            entity: 'contact',
            requestId: r2,
            parentExecutionId: root,
            status: 'exception',
            errorMessage: 'Address validation failed.',
            rank: 2
        }),
        demoExecution(106, base + 218, {
            name: 'ValidateAddress',
            durationMs: 653,
            depth: 3,
            entity: 'customeraddress',
            message: 'Create',
            requestId: r3,
            parentExecutionId: enrich,
            status: 'exception',
            errorMessage: err,
            stage: 20,
            messageBlock: '[ValidateAddress] Enter Create of customeraddress\nExecution context: depth=3, stage=20, mode=sync\nReading address validation policy: GB\nCalling configured address validation service\nDependency returned HTTP 422 (Unprocessable Entity)\nValidation rejected: postal code is required for country GB\nThrowing InvalidPluginExecutionException. No business payload captured.',
            events: [{offset: 0, level: 'info', text: 'ValidateAddress execution started'}, {
                offset: 2,
                level: 'debug',
                text: 'Context resolved · depth 3 · PreOperation'
            }, {offset: 28, level: 'info', text: 'Address validation dependency started'}, {
                offset: 614,
                level: 'error',
                text: 'Dependency returned HTTP 422 · postal code missing'
            }, {offset: 653, level: 'error', text: err}],
            spans: [{
                id: 'dep-address',
                name: 'POST /address/validate',
                target: 'Address validation API',
                startMs: base + 246,
                durationMs: 586,
                status: 'exception',
                mode: 'sync',
                code: 422,
                source: 'instrumentation',
                requestId: null,
                depth: 3
            }]
        })
    ];
    all.push(...records);
    annotations.set(c, {
        title: 'Update account',
        scenario: 'Nested validation failure',
        coverage: 'instrumented',
        description: 'A nested address-validation exception propagates through contact enrichment and account synchronisation.',
        defaultExecution: leaf
    });

    const b2 = DEMO_NOW - 210000, c2 = demoGuid(910), pr = demoGuid(201);
    all.push(
        demoExecution(201, b2, {
            correlationId: c2,
            requestId: demoGuid(911),
            name: 'QualifyLead',
            message: 'QualifyLead',
            entity: 'lead',
            durationMs: 182
        }),
        demoExecution(202, b2 + 23, {
            correlationId: c2,
            requestId: demoGuid(912),
            name: 'CreateOpportunity',
            message: 'Create',
            entity: 'opportunity',
            durationMs: 127,
            depth: 2,
            parentExecutionId: pr
        }),
        demoExecution(203, b2 + 1780, {
            correlationId: c2,
            requestId: demoGuid(913),
            name: 'SendWelcomeNotification',
            message: 'Create',
            entity: 'opportunity',
            durationMs: 235,
            mode: 'async',
            depth: 1,
            parentExecutionId: demoGuid(202),
            spans: [{
                id: 'dep-mail',
                name: 'POST /notifications',
                target: 'Notification service',
                startMs: b2 + 1815,
                durationMs: 151,
                status: 'completed',
                mode: 'async',
                code: 202,
                source: 'instrumentation'
            }]
        })
    );
    annotations.set(c2, {
        title: 'Qualify lead',
        scenario: 'Asynchronous continuation',
        coverage: 'instrumented',
        description: 'An explicitly linked asynchronous notification starts after the synchronous request completes.'
    });

    const b3 = DEMO_NOW - 420000, c3 = demoGuid(920);
    all.push(
        demoExecution(301, b3, {
            correlationId: c3,
            requestId: demoGuid(921),
            name: 'CalculateOrderTotals',
            message: 'Update',
            entity: 'salesorder',
            durationMs: 384,
            source: 'native'
        }),
        demoExecution(302, b3 + 58, {
            correlationId: c3,
            requestId: demoGuid(922),
            name: 'ValidateOrderLine',
            message: 'Update',
            entity: 'salesorderdetail',
            depth: 2,
            durationMs: 91,
            source: 'native'
        }),
        demoExecution(303, b3 + 161, {
            correlationId: c3,
            requestId: demoGuid(922),
            name: 'ApplyLineDiscount',
            message: 'Update',
            entity: 'salesorderdetail',
            depth: 2,
            durationMs: 87,
            source: 'native'
        })
    );
    annotations.set(c3, {
        title: 'Update sales order',
        scenario: 'Native correlation',
        coverage: 'unknown',
        description: 'The nested request has one timing/depth candidate. Its parent remains inferred, not proven.'
    });

    const b4 = DEMO_NOW - 680000, c4 = demoGuid(930);
    all.push(
        demoExecution(401, b4, {
            correlationId: c4,
            requestId: demoGuid(931),
            name: 'ApplyPricingPolicy',
            entity: 'opportunity',
            durationMs: 412,
            source: 'native'
        }),
        demoExecution(402, b4 + 5, {
            correlationId: c4,
            requestId: demoGuid(932),
            name: 'RecalculateForecast',
            entity: 'opportunity',
            durationMs: 401,
            source: 'native'
        }),
        demoExecution(403, b4 + 65, {
            correlationId: c4,
            requestId: demoGuid(933),
            name: 'UpdateForecastDetail',
            entity: 'opportunityproduct',
            depth: 2,
            durationMs: 105,
            source: 'native'
        })
    );
    annotations.set(c4, {
        title: 'Update opportunity',
        scenario: 'Ambiguous parent',
        coverage: 'partial',
        description: 'Two overlapping parent candidates satisfy the native evidence. The child operation is deliberately left unresolved.'
    });


    const groups = groupExecutions(all);
    for (const group of groups) Object.assign(group, annotations.get(group.correlationId));
    return groups;
}

// Each path represents actual request boundaries. A validation step runs in the
// root request. The other steps are nested messages; the last step can call a
// downstream service. The final optional subscriber runs asynchronously.
const SAMPLE_FLOWS = [
    {
        label: 'Order pricing', prefix: 'SO', guard: 'ValidateOrderHeader',
        path: [
            ['Update', 'salesorder', 'RepriceOrder', 'Repricing changed lines against {list} in {currency}.'],
            ['Update', 'salesorderdetail', 'CalculateLine', 'Line {line}: {qty} units of {sku}. Checking volume discount tier.'],
            ['RetrieveMultiple', 'productpricelevel', 'ResolveRate', 'Looking up {sku}, price list {list}, currency {currency} and unit EA.']
        ],
        error: 'No active price for {sku} in {currency} on price list {list}.',
        repeat: true, subscriber: 'PublishOrderTotals'
    },
    {
        label: 'Case assignment', prefix: 'CAS', guard: 'ValidateCase',
        path: [
            ['Create', 'incident', 'RouteCase', 'Classifying inbound {channel} case. Requested queue: {region} {tier} Support.'],
            ['AddToQueue', 'queueitem', 'SetCasePriority', 'Resolving queue members and active routing calendar for {region}.'],
            ['Create', 'task', 'AssignFollowUp', 'Scheduling the next response using the {tier} service window.']
        ],
        error: 'No active queue member is eligible for the {region} {tier} assignment rule.',
        subscriber: 'SendCaseAcknowledgement'
    },
    {
        label: 'Stock allocation', prefix: 'FUL', guard: 'CheckShippingWindow',
        path: [
            ['Update', 'salesorder', 'AllocateStock', 'Order released to warehouse {depot} for standard delivery.'],
            ['Create', 'ops_reservation', 'ReserveInventory', 'Allocating {qty} units of {sku} from bin {depot}-{line}.'],
            ['Update', 'ops_stockbalance', 'ValidateAvailableStock', 'Read inventory snapshot for {sku}. Requested quantity: {qty}.']
        ],
        api: ['POST /inventory/reservations', 'Warehouse gateway', 201, 409],
        error: 'Reservation conflict for {sku} at {depot}. On-hand quantity changed while processing {ref}.',
        repeat: true, subscriber: 'PushFulfilmentNotice'
    },
    {
        label: 'Lead qualification', prefix: 'LD', guard: 'CheckLeadConsent',
        path: [
            ['QualifyLead', 'lead', 'QualifyLead', 'Qualification source: {channel}. Resolving owner in {region}.'],
            ['Create', 'opportunity', 'CreateOpportunity', 'Mapping product family and {currency} forecast values from {ref}.'],
            ['Associate', 'opportunity', 'AssignOpportunityTeam', 'Locating a covering account team for territory {region}.']
        ],
        error: 'The selected owner has no active sales team in territory {region}.',
        subscriber: 'SendWelcomeNotification'
    },
    {
        label: 'Invoice posting', prefix: 'INV', guard: 'ValidateTaxProfile',
        path: [
            ['Update', 'invoice', 'PostInvoice', 'Posting {ref} with invoice amount {amount} {currency}.'],
            ['Create', 'fin_journal', 'MapLedgerAccounts', 'Mapping chart of accounts by {region} and ledger category SALES.'],
            ['Create', 'fin_journalline', 'CheckPeriodStatus', 'Checking whether the {region} posting period permits journals in {currency}.']
        ],
        error: 'The posting period for ledger {region} is closed. Reopen it or choose another posting date.',
        subscriber: 'PublishInvoiceToErp'
    },
    {
        label: 'Address enrichment', prefix: 'ACC', guard: 'ValidateAccount',
        path: [
            ['Update', 'account', 'SynchroniseContacts', 'Billing address changed. Planning contact updates for {ref}.'],
            ['Update', 'contact', 'EnrichContact', 'Validating primary delivery details. Country code: {country}.'],
            ['Create', 'customeraddress', 'ValidateAddress', 'Applying postcode rules and validating the {country} address format.']
        ],
        api: ['POST /address/validate', 'Address validation API', 200, 422],
        error: 'Postal code is required for country {country}.',
        repeat: true
    },
    {
        label: 'Credit review', prefix: 'CR', guard: 'CheckReviewStatus',
        path: [
            ['Update', 'account', 'RefreshCreditLimit', 'Reviewing the {tier} credit band for account reference {ref}.'],
            ['Create', 'fin_creditreview', 'ReadRiskBand', 'Requesting a revised exposure score. Balance: {amount} {currency}.']
        ],
        api: ['POST /risk/scores', 'Credit scoring service', 200, 503],
        error: 'The credit service is temporarily unavailable. An active credit review is required.',
        subscriber: 'NotifyCreditController'
    },
    {
        label: 'Contract renewal', prefix: 'REN', guard: 'ValidateRenewalDate',
        path: [
            ['Update', 'ops_contract', 'CreateRenewal', 'Renewal of the {tier} service plan in {region}.'],
            ['Create', 'quote', 'CopyContractTerms', 'Resolving the current revision of the {tier} renewal price list.'],
            ['Create', 'quotedetail', 'AddRenewalLine', 'Adding {qty} licences for {sku} under the new term.'],
            ['RetrieveMultiple', 'productpricelevel', 'ResolveRate', 'Matching {sku} on {list} for {currency} with the contract unit schedule.']
        ],
        error: 'The renewal price list does not contain an active {currency} unit price for {sku}.',
        repeat: true, subscriber: 'QueueRenewalReminder'
    },
    {
        label: 'Resource scheduling', prefix: 'WO', guard: 'ValidateServiceArea',
        path: [
            ['Update', 'msdyn_workorder', 'DispatchTechnician', 'Searching available technicians in the {region} service territory.'],
            ['Create', 'bookableresourcebooking', 'CheckAvailability', 'Validating primary calendar, travel buffer and approved time off.'],
            ['Update', 'msdyn_resourcerequirement', 'ReserveCalendarSlot', 'Reserving a calendar slot for the {tier} response requirement.']
        ],
        error: 'The resource has an overlapping booking. Refresh availability before rescheduling {ref}.',
        subscriber: 'SendBookingConfirmation'
    },
    {
        label: 'Case closure', prefix: 'CAS', guard: 'ValidateResolution',
        path: [
            ['CloseIncident', 'incident', 'ResolveCase', 'Resolution received via {channel}. Classifying the closure reason.'],
            ['Create', 'incidentresolution', 'CaptureResolution', 'Calculating billable support minutes under the {tier} entitlement.'],
            ['Update', 'entitlement', 'AdjustSupportBalance', 'Applying {qty} support units to the {region} balance.']
        ],
        error: 'Insufficient remaining entitlement for this case. The request needs {qty} support units.',
        subscriber: 'QueueSatisfactionSurvey'
    },
    {
        label: 'Customer onboarding', prefix: 'CNT', guard: 'NormaliseContact',
        path: [
            ['Create', 'contact', 'SetContactDefaults', 'Applying {country} preferences and the {region} business unit.'],
            ['Create', 'ops_consent', 'RecordConsent', 'Validating the {channel} consent source and active purpose version.']
        ],
        error: 'A valid opt-in for the {channel} communication purpose was not supplied.',
        subscriber: 'SyncContactPreferences'
    },
    {
        label: 'Freight quotation', prefix: 'SHIP', guard: 'CheckDeliveryZone',
        path: [
            ['Update', 'quote', 'CalculateFreight', 'Updated delivery zone {country}. Dispatch warehouse: {depot}.'],
            ['Create', 'ops_freightrate', 'ResolveFreightRate', 'Estimating shipping for {qty} units in {currency}.']
        ],
        api: ['POST /shipping/rates', 'Freight rate gateway', 200, 429],
        error: 'Carrier rate limit exceeded. Retry the freight calculation after 30 seconds.',
        subscriber: 'PublishQuoteRevision'
    },
    {
        label: 'Opportunity close', prefix: 'OPP', guard: 'CheckCloseReadiness',
        path: [
            ['WinOpportunity', 'opportunity', 'ConvertOpportunity', 'Closing the opportunity with revenue {amount} {currency}.'],
            ['Create', 'salesorder', 'CopyOpportunityProducts', 'Copying product lines using {list}.'],
            ['Create', 'salesorderdetail', 'ResolveSalesUnit', 'Looking up base unit for {sku}, quantity {qty}.']
        ],
        error: 'Product {sku} has been retired. Replace it before converting {ref}.',
        repeat: true, subscriber: 'PublishOrderToErp'
    },
    {
        label: 'Data retention', prefix: 'DOC', guard: 'CheckRetentionPolicy',
        path: [
            ['Delete', 'annotation', 'ValidateDelete', 'Validating the {region} retention schedule for document {ref}.'],
            ['RetrieveMultiple', 'ops_legalhold', 'CheckLegalHold', 'Checking for unresolved case references and active legal holds.']
        ],
        error: 'Document {ref} is subject to a legal hold and cannot be deleted.'
    },
    {
        label: 'Payment matching', prefix: 'PAY', guard: 'ValidateRemittance',
        path: [
            ['Create', 'fin_payment', 'ApplyRemittance', 'Looking up open invoices for {amount} {currency}.'],
            ['Update', 'invoice', 'RecordSettlement', 'Matching incoming settlement reference {ref}.'],
            ['Update', 'account', 'RefreshExposure', 'Recalculating total open balance and {tier} credit threshold.']
        ],
        error: 'The invoice was settled by another payment. Review the unmatched amount before retrying.',
        subscriber: 'PublishPaymentReceipt'
    },
    {
        label: 'Identity sync', prefix: 'USR', guard: 'CheckPortalEligibility',
        path: [
            ['Update', 'contact', 'SyncContactPreferences', 'Preference centre update for {country}. Changed channel: {channel}.'],
            ['Update', 'ops_portalidentity', 'UpdatePortalIdentity', 'Updating locale and notification flags for portal member {ref}.']
        ],
        api: ['PATCH /members/preferences', 'Member preferences API', 204, 409],
        error: 'A newer preference version exists for {ref}. Refresh the member record and try again.',
        subscriber: 'RefreshAudienceMembership'
    }
];


// Counts exclude the four curated Contoso incidents above. Keep different usage
// mixes in each customer so an environment switch changes the operational story.
const SAMPLE_POOLS = [
    {
        id: 'contoso-prod',
        prefix: 'Contoso',
        total: 1596,
        recent: 42,
        problems: 0.108,
        preferred: [0, 3, 5, 6, 7, 10, 12]
    },
    {id: 'contoso-sandbox', prefix: 'Contoso', total: 220, recent: 10, problems: 1, preferred: [0, 4, 7, 12, 15]},
    {id: 'fabrikam-dev', prefix: 'Fabrikam', total: 620, recent: 22, problems: 0.15, preferred: [1, 5, 8, 9, 13, 15]},
    {id: 'northwind-uat', prefix: 'Northwind', total: 760, recent: 24, problems: 0.17, preferred: [0, 2, 4, 11, 12, 14]}
];

const SAMPLE_REGIONS = [
    ['London', 'GB', 'GBP', 'LHR'], ['Dublin', 'IE', 'EUR', 'DUB'],
    ['Chicago', 'US', 'USD', 'ORD'], ['Toronto', 'CA', 'CAD', 'YYZ'],
    ['Sydney', 'AU', 'AUD', 'SYD'], ['Seattle', 'US', 'USD', 'SEA']
];

function sampleRandom(seed) {
    let s = (seed ^ 0x7b38de15) >>> 0;
    return limit => {
        s ^= s << 13;
        s ^= s >>> 17;
        s ^= s << 5;
        return Math.floor((s >>> 0) * limit / 4294967296);
    };
}

function sampleScenario(pool, sequence, start, fresh = false) {
    const rand = sampleRandom(Math.imul(sequence, 0x9e3779b1));
    const pick = values => values[rand(values.length)];
    const age = (DEMO_NOW - start) / 60000;
    const sandbox = pool.id === 'contoso-sandbox';
    // A short carrier outage and a nightly invoice run form identifiable clusters.
    const outage = age >= 37 && age < 63 && pool.id === 'contoso-prod' && rand(100) < 72;
    const nightly = age > 510 && age <= 550 && rand(100) < 65;
    const index = outage ? 11 : nightly ? pick([4, 14]) :
        rand(100) < 78 ? pick(pool.preferred) : rand(SAMPLE_FLOWS.length);
    const flow = SAMPLE_FLOWS[index];
    const [region, country, currency, depot] = pick(SAMPLE_REGIONS);
    const ref = flow.prefix + '-' + (530000 + sequence);
    const vars = {
        region, country, currency, depot, ref, list: region + ' FY26',
        channel: pick(['web', 'email', 'partner', 'phone']), tier: pick(['Gold', 'Premium', 'Standard']),
        qty: 1 + rand(50), amount: ((3000 + rand(980000)) / 100).toFixed(2),
        sku: pick(['PRT-382', 'KBD-142', 'LIC-300', 'DCK-920', 'SRV-044', 'DIS-117'])
    };
    const fill = (text, line) => text.replace(/\{(\w+)\}/g, (_, field) => field === 'line' ? line : vars[field]);
    const failing = rand(1000) < (outage ? 840 : pool.problems * 1000);
    const background = !!flow.subscriber && !sandbox && rand(100) < 35;
    const failAsync = failing && background && rand(100) < 38;
    const failSync = failing && !failAsync;
    const native = sandbox || rand(100) < 43;
    const partial = native && !sandbox && rand(40) === 0;
    const slow = outage || rand(100) < 7;
    const count = flow.repeat && rand(100) < 45 ? 2 + rand(3) : 1;
    const rows = [];
    // Each case receives its own disjoint range for traces, correlation and requests.
    const base = 50000 + sequence * 100;
    const correlationId = demoGuid(base);
    let slot = 0;
    const next = () => base + (++slot);
    const request = () => demoGuid(next());
    const rootRequest = request();
    const [rootMessage, rootEntity] = flow.path[0];
    const type = name => pool.prefix + '.Plugins.' + name;
    const step = (name, stage, mode) => demoGuid(0xf0000000 +
        (parseInt(stableId([pool.id, name, rootMessage, rootEntity, stage, mode].join('/')), 16) & 0x0fffffff));
    const version = sandbox ? '3.9.0' : pool.prefix === 'Contoso' ? '3.8.2' : pool.prefix === 'Northwind' ? '2.12.3' : '1.7.5';

    function record(seed, requestId, path, depth, begin, durationMs, parentId, line, result, failure, spans = [], mode = 'sync', stage = 40) {
        if (sandbox && !failure) return;
        const [message, entity, name, text] = path;
        const label = type(name);
        const info = [
            `[${name}] ${message} ${entity} | ${ref} | stage ${stage} | depth ${depth} | ${mode}`,
            fill(text, line),
            ...spans.map(span => `${span.target} · ${span.name} · HTTP ${span.code} · ${span.durationMs} ms`),
            result,
            failure ? `Rejected: ${failure}` : `Finished ${name} in ${durationMs} ms.`
        ].join('\n');
        const restricted = rand(83) === 0;
        const ex = demoExecution(seed, begin, {
            name, typeName: label, envId: pool.id, correlationId, requestId, message, entity, stage,
            depth, durationMs, version, mode, rank: stage === 10 ? 10 : 20, stepId: step(name, stage, mode),
            source: native ? 'native' : 'enhanced', parentExecutionId: native ? null : parentId,
            status: failure ? 'exception' : 'completed', errorMessage: failure || null,
            exception: failure ? `Microsoft.Xrm.Sdk.InvalidPluginExecutionException: ${failure}\n   at ${label}.Execute(IServiceProvider serviceProvider)\n   at Microsoft.Crm.Sandbox.SandboxWorker.ExecutePlugin()` : null,
            payloadState: restricted ? 'restricted' : 'available', messageBlock: info, spans
        });
        if (restricted) ex.messageBlock = null;
        rows.push(ex);
    }

    const guardMs = 4 + rand(34);
    record(next(), rootRequest, [rootMessage, rootEntity, flow.guard, 'Validating {ref} against the {region} business rules.'],
        1, start, guardMs, null, 1, 'Mandatory fields and active references checked.', null, [], 'sync', 10);
    // Compute inner intervals first. The caller's duration includes elapsed time
    // inside the service calls. Each repeated line has a distinct request GUID.
    function invoke(level, begin, parentId, line) {
        const seed = next(), requestId = level === 0 ? rootRequest : request();
        const item = flow.path[level], leaf = level === flow.path.length - 1;
        const spans = [];
        let end = begin, failure = null, result;
        if (leaf) {
            const rejected = failSync && line === count;
            if (rejected) failure = fill(flow.error, line);
            const latency = slow ? 1250 + rand(3150) : flow.api ? 90 + rand(640) : 10 + rand(115);
            const before = 5 + rand(16);
            end += before + latency + 4 + rand(15);
            if (flow.api && !native) {
                const [name, target, okCode, errorCode] = flow.api;
                spans.push({
                    id: 'dep-' + demoGuid(seed), name, target, startMs: begin + before, durationMs: latency,
                    status: rejected ? 'exception' : 'completed', mode: 'sync', code: rejected ? errorCode : okCode,
                    source: 'instrumentation', depth: level + 1, requestId: null
                });
            }
            result = flow.api ? `${flow.api[1]} returned HTTP ${rejected ? flow.api[3] : flow.api[2]}.` :
                rejected ? 'No eligible record met all business rules.' : 'Matched one active record. Validation passed.';
        } else {
            end += 7 + rand(28);
            const calls = level === 0 ? count : 1;
            for (let i = 1; i <= calls; i++) {
                const child = invoke(level + 1, end, demoGuid(seed), level === 0 ? i : line);
                end = child.end + 4 + rand(24);
                if (child.failure) {
                    failure = `${flow.path[level + 1][2]} rejected ${ref}. See the nested exception.`;
                    break;
                }
            }
            result = `${flow.path[level + 1][0]} ${flow.path[level + 1][1]} · ${calls} call${calls === 1 ? '' : 's'} · ${failure ? 'failed' : 'returned'}.`;
        }
        record(seed, requestId, item, level + 1, begin, end - begin, parentId, line, result, failure, spans);
        return {end, failure, id: demoGuid(seed)};
    }

    const first = start + guardMs + 7 + rand(15);
    const parent = invoke(0, first, null, 1);
    if (background && !failSync) {
        const queueDelay = 400 + rand(fresh ? 3800 : 38000);
        const subscriber = [rootMessage, rootEntity, flow.subscriber, 'Dequeued {ref} for delivery to the {region} integration route.'];
        const failure = failAsync ? 'The outbound integration endpoint is unavailable. Delivery will be retried by the integration service.' : null;
        record(next(), request(), subscriber, 1, parent.end + queueDelay, 75 + rand(490), parent.id, 1,
            `Queue delay: ${queueDelay} ms. Delivery attempt 1.${failure ? ' No acknowledgement.' : ' Acknowledgement received.'}`, failure, [], 'async');
    }
    if (partial) {
        const leaf = rows.find(x => x.depth === flow.path.length);
        if (sequence % 2 === 0) {
            leaf.requestId = null;
            leaf.warnings.push('Request ID missing from this trace.');
        } else {
            leaf.startMs = null;
            leaf.startedAt = null;
            leaf.warnings.push('Start time is absent. The reported duration is retained.');
        }
    }
    const [group] = groupExecutions(rows);
    group.reference = ref;
    group.scenario = flow.label + ' · ' + ref;
    group.description = `${flow.label} for ${ref} in ${region} (${country}).`;
    group.coverage = sandbox ? 'exceptions-only' : partial ? 'partial' : native ? 'unknown' : 'instrumented';
    return enrichSample(group, ref);
}

// Additional environments and synthetic archive workloads from the v3 walkthrough.
// Keep the first four pools and their sequence numbers fixed for existing links.
const ARCHIVE_POOLS = [
    ...SAMPLE_POOLS,
    {id: 'contoso-uat', prefix: 'Contoso', problems: .16, preferred: [0, 1, 4, 6, 9]},
    {id: 'fabrikam-prod', prefix: 'Fabrikam', problems: .09, preferred: [2, 4, 6, 7, 12]},
    {id: 'northwind-prod', prefix: 'Northwind', problems: .12, preferred: [2, 3, 6, 7, 11]},
    {id: 'adventureworks-int', prefix: 'AdventureWorks', problems: .22, preferred: [1, 4, 8, 10, 14]}
];

const ARCHIVE_WORK = [
    {
        key: 'order', label: 'Order fulfilment', message: 'Create', entity: 'salesorder', child: 'salesorderdetail',
        names: ['ValidateOrder', 'CalculateOrderTotals', 'ReserveInventory', 'PublishOrderEvent'],
        error: 'Insufficient available stock for SKU AW-1042 in warehouse LON-01.',
        dependency: ['POST /inventory/reservations', 'Inventory API'], customer: 'Alpine Ski House'
    },
    {
        key: 'case', label: 'Customer service', message: 'Create', entity: 'incident', child: 'task',
        names: ['ValidateCase', 'EvaluateSlaPolicy', 'RouteCase', 'NotifyCaseOwner'],
        error: 'No active routing rule matches product group Enterprise Support.',
        dependency: ['POST /notifications', 'Notification service'], customer: 'Fourth Coffee'
    },
    {
        key: 'quote', label: 'Quote pricing', message: 'new_CalculateQuote', entity: 'quote', child: 'quotedetail',
        names: ['ValidateQuoteRequest', 'LoadPricingRules', 'ApplyVolumeDiscount', 'CalculateQuoteTax'],
        error: 'The external pricing service did not respond within the configured timeout.',
        dependency: ['POST /pricing/calculate', 'Pricing gateway'], customer: 'Litware'
    },
    {
        key: 'lead', label: 'Lead qualification', message: 'QualifyLead', entity: 'lead', child: 'opportunity',
        names: ['ValidateQualification', 'ResolveAccount', 'CreateOpportunity', 'AssignSalesTeam'],
        error: 'An active opportunity already exists for this lead and product family.',
        dependency: ['GET /enrichment/company', 'Company enrichment'], customer: 'Blue Yonder Airlines'
    },
    {
        key: 'invoice', label: 'Invoice posting', message: 'new_PostInvoice', entity: 'invoice', child: 'invoicedetail',
        names: ['ValidateInvoice', 'ResolveLedgerMapping', 'PostLedgerEntry', 'UpdateInvoiceStatus'],
        error: 'Finance integration returned 503 Service Unavailable. Posting was not confirmed.',
        dependency: ['POST /ledger/entries', 'Finance integration'], customer: 'Coho Winery'
    },
    {
        key: 'contact',
        label: 'Customer synchronisation',
        message: 'Update',
        entity: 'contact',
        child: 'customeraddress',
        names: ['NormaliseContact', 'ValidateContactPreferences', 'SynchroniseAddress', 'PublishCustomerUpdate'],
        error: 'A record with this alternate key already exists. Duplicate email key rejected.',
        dependency: ['PATCH /customers/profile', 'Customer data platform'],
        customer: 'Tailspin Toys'
    },
    {
        key: 'asset',
        label: 'Field service',
        message: 'Update',
        entity: 'msdyn_workorder',
        child: 'msdyn_workorderservice',
        names: ['ValidateWorkOrder', 'CalculateTravelWindow', 'AssignTechnician', 'NotifyDispatch'],
        error: 'The selected technician is not available in the requested service window.',
        dependency: ['POST /dispatch/schedule', 'Dispatch API'],
        customer: 'A. Datum Corporation'
    },
    {
        key: 'credit',
        label: 'Credit approval',
        message: 'new_ApproveCredit',
        entity: 'account',
        child: 'new_creditassessment',
        names: ['ValidateCreditRequest', 'ReadCreditPolicy', 'AssessCreditExposure', 'RecordCreditDecision'],
        error: 'The caller does not have the required privilege for credit-approval operations.',
        dependency: ['GET /risk/score', 'Credit risk service'],
        customer: 'City Power & Light'
    },
    {
        key: 'consent', label: 'Consent management', message: 'Update', entity: 'contact', child: 'new_consent',
        names: ['ValidateConsentChange', 'ResolveConsentPolicy', 'UpdateChannelPreferences', 'AuditConsentChange'],
        error: 'Consent policy version has changed. Reload the record before resubmitting.',
        dependency: ['POST /consent/events', 'Consent event sink'], customer: 'Proseware'
    },
    {
        key: 'shipment',
        label: 'Shipment booking',
        message: 'new_BookShipment',
        entity: 'new_shipment',
        child: 'new_shipmentitem',
        names: ['ValidateShipment', 'ResolveCarrierService', 'BookCarrierCollection', 'SaveTrackingReference'],
        error: 'Carrier booking returned HTTP 429. Retry after 30 seconds.',
        dependency: ['POST /shipments/book', 'Carrier gateway'],
        customer: 'Consolidated Messenger'
    },
    {
        key: 'renewal', label: 'Contract renewal', message: 'Update', entity: 'contract', child: 'contractdetail',
        names: ['ValidateRenewal', 'CalculateRenewalPrice', 'ApplyContractEntitlements', 'QueueRenewalNotice'],
        error: 'The contract end date must be later than the current service period.',
        dependency: ['POST /documents/renewal', 'Document service'], customer: 'Trey Research'
    },
    {
        key: 'delete', label: 'Retention cleanup', message: 'Delete', entity: 'annotation', child: 'new_retentionaudit',
        names: ['ValidateRetentionPolicy', 'VerifyLegalHold', 'RemoveDocumentReference', 'WriteRetentionAudit'],
        error: 'Deletion is blocked because the record is subject to a legal hold.',
        dependency: ['DELETE /documents/reference', 'Document repository'], customer: 'Woodgrove Bank'
    }
];

// Each guide is attached to a real generated group, never to an imported trace.
const LAB_CASES = [
    ['validation', 'Nested exception', 'A failure that travels up the stack',
        'Start at ValidateAddress. Follow the missing postal code from the HTTP 422 response back to the failed account update.'],
    ['async', 'Async continuation', 'What happened after the save?',
        'Compare the qualification request with the background notification. Look for the gap before the queued work starts.'],
    ['native', 'Native correlation', 'Which plug-in called the order line?',
        'Check Evidence on the sales order detail. One execution fits the timing and depth. Turn inference off to see what remains.'],
    ['ambiguous', 'Ambiguous parent', 'Two possible callers',
        'The forecast request fits inside two plug-in executions. Review both candidates and see why the caller stays unresolved.'],
    ['retry', '429 + retry', 'Throttled, then delivered',
        'Follow a carrier rejection and a successful second attempt. Separate the 30-second retry delay from execution time.', 'contoso-prod', 'shipment'],
    ['slow', 'Slow dependency', 'Where did the pricing time go?',
        'Inspect the pricing gateway call. Compare its duration with the enclosing operation before adding any timings.', 'contoso-prod', 'quote'],
    ['access', 'Access denial', 'A missing credit approval privilege',
        'Find the denied business operation in an exceptions-only sandbox. The analyst can read the trace even though the original caller lacked permission.', 'contoso-sandbox', 'credit'],
    ['rollback', 'Rollback', 'Logs after a rejected invoice',
        'Find the ledger error and the recorded rollback. A completed validation step alone cannot tell you whether the invoice was posted.', 'contoso-prod', 'invoice'],
    ['duplicate', 'Duplicate key', 'An alternate key collision',
        'Find the duplicate email key during contact synchronization. Identify the conflicting constraint without exposing any field values.', 'contoso-prod', 'contact'],
    ['truncated', 'Truncated trace', 'The opening lines are missing',
        'Inspect the retained end of an inventory trace. Use its warnings to explain which parts of the request are still unknown.', 'contoso-prod', 'order'],
    ['missing', 'Missing data', 'A gap in the work order trace',
        'Open the dispatch step. Its missing duration and unavailable message body leave only partial evidence of what happened.', 'contoso-prod', 'asset'],
    ['orphan', 'Orphan operation', 'A child without its caller',
        'Examine a depth-three consent request. Its parent was never captured, so the operation stays separate in the tree.', 'contoso-prod', 'consent'],
    ['recursion', 'Recursion', 'A depth-six feedback loop',
        'Follow repeated parent rollups on the account until the application guard rejects the sixth level.', 'contoso-uat', 'credit'],
    ['nplusone', 'N+1 dependency calls', 'Twenty-four pricing reads',
        'Expand the quote tax step. Count the repeated RetrieveMultiple calls and compare their cost with the full plug-in duration.', 'fabrikam-prod', 'quote'],
    ['timeout', 'Integration timeout', 'The finance gateway timed out',
        'Inspect the recorded HTTP 504 response. Compare the dependency duration with the time spent in the surrounding invoice operation.', 'adventureworks-int', 'invoice']
];

function attachGuide(group, i) {
    const [flavour, tag, title, lesson] = LAB_CASES[i];
    group.flavour = flavour;
    group.guide = {tag, title, lesson, order: i + 1};
    return group;
}

function incidentGroups(groups) {
    return groups.filter(g => g.envId === 'contoso-prod' && !g.archive && g.executions.some(ex =>
        ex.spans.some(sp => String(sp.code) === '429') || ex.exception?.includes('Carrier rate limit')));
}

function enrichSample(group, ref, customer) {
    const seed = parseInt(group.correlationId.slice(0, 8), 16);
    group.businessReference = ref;
    group.customer = customer || ARCHIVE_WORK[seed % ARCHIVE_WORK.length].customer;
    const user = ['Avery Morgan', 'Riley Chen', 'Jordan Patel', 'Sam Taylor', 'Sofia Baker', 'Evan Cole'][seed % 6];
    for (const e of group.executions) {
        if (e.source !== 'enhanced' || e.payloadState === 'restricted') continue;
        e.businessReference = ref;
        e.initiatingUser = user;
        e.initiatingUserId = demoGuid(parseInt(stableId(group.envId + '/' + user), 16));
        e.recordId = demoGuid(parseInt(stableId([group.envId, ref, e.entity, e.entity === group.executions[0].entity ? '' : e.requestId].join('/')), 16));
        if (e.mode === 'async') e.asyncJobId = demoGuid(parseInt(stableId(e.id + '/job'), 16));
        if (!e.events.length && Number.isFinite(e.durationMs) && e.payloadState === 'available') {
            e.events = [{offset: 0, level: 'info', text: e.name + ' started'}];
            for (const span of e.spans) {
                const offset = span.startMs - e.startMs;
                e.events.push({offset, level: 'debug', text: span.name + ' started'});
                e.events.push({
                    offset: offset + span.durationMs, level: span.status === 'exception' ? 'error' : 'info',
                    text: span.target + ' returned ' + span.code + ' in ' + span.durationMs + ' ms'
                });
            }
            e.events.push({
                offset: e.durationMs, level: e.status === 'exception' ? 'error' : 'info',
                text: e.status === 'exception' ? e.errorMessage : e.name + ' completed'
            });
        }
    }
    return group;
}

// The reference run uses the same steps and business record as the failing case.
function successfulAddressRun(failed) {
    const start = DEMO_NOW - 2 * 3600000, correlationId = demoGuid(940);
    const timings = [[0, 14], [21, 367], [50, 28], [85, 8], [106, 245], [135, 197]];
    const notes = [
        'Account accepted. Billing postcode present.',
        'Updated the active billing contact and received a successful response.',
        'Postal code normalized for GB.',
        'Prepared the address change audit entry.',
        'Created a billing address for the synchronized contact.',
        'Address validation returned HTTP 200. The postal code passed the GB rule.'
    ];
    const executions = failed.executions.map((e, i) => {
        const [offset, durationMs] = timings[i];
        return demoExecution(501 + i, start + offset, {
            name: e.name, correlationId, requestId: demoGuid(940 + e.depth), entity: e.entity, message: e.message,
            depth: e.depth, durationMs, stepId: e.stepId, stage: e.stage, rank: e.rank, version: '2.4.0',
            parentExecutionId: e.depth === 1 ? null : demoGuid(e.depth === 2 ? 502 : 505),
            messageBlock: '[' + e.name + '] ' + notes[i] + '\nCompleted in ' + durationMs + ' ms.',
            spans: i === 5 ? [{
                ...e.spans[0],
                id: 'dep-address-ok',
                startMs: start + 160,
                durationMs: 155,
                status: 'completed',
                code: 200
            }] : []
        });
    });
    const [g] = groupExecutions(executions, {coverage: 'instrumented'});
    g.defaultExecution = executions[5].id;
    g.scenario = 'Address validation passed';
    g.description = 'Earlier account update on version 2.4.0 with the same six registered steps.';
    g.compareId = failed.id;
    failed.compareId = g.id;
    return enrichSample(g, failed.businessReference, failed.customer);
}

// Build coherent nested intervals. Archive, refresh and legacy sample IDs use
// disjoint ranges so a browser link can be reopened after any number of batches.
function archiveWorkload(pool, index, start, guideIndex = null) {
    const guide = guideIndex == null ? null : LAB_CASES[guideIndex];
    const flavour = guide?.[0];
    const work = guide ? ARCHIVE_WORK.find(w => w.key === guide[5]) :
        ARCHIVE_WORK[(Math.floor(index / ARCHIVE_POOLS.length) + (index % ARCHIVE_POOLS.length) * 3) % ARCHIVE_WORK.length];
    const rand = sampleRandom(index * 7919 + 73);
    const sandbox = pool.id === 'contoso-sandbox';
    const native = sandbox || flavour === 'orphan' || (!guide && rand(100) < 37);
    const failed = sandbox || (guide ? ['retry', 'rollback', 'duplicate', 'truncated', 'recursion', 'timeout'].includes(flavour) :
        (Math.floor(index / ARCHIVE_POOLS.length) === 1 || rand(1000) < pool.problems * 1000));
    const slow = flavour === 'slow' || flavour === 'nplusone' || (!guide && rand(20) === 0);
    const offset = 0x40000000 + index * 96;
    const reference = work.key.toUpperCase() + '-' + (20260000 + index);
    const correlationId = demoGuid(offset), rootRequest = demoGuid(offset + 1), childRequest = demoGuid(offset + 2);
    const version = start < DEMO_NOW - 4 * 86400000 ? '3.7.2' : '3.8.0';
    const source = native ? 'native' : 'enhanced';
    const duration = flavour === 'timeout' ? 30140 : slow ? 4800 + rand(2000) : 460 + rand(1350);
    const rows = [];
    const recursion = flavour === 'recursion';
    const error = recursion ? 'Repeated parent rollup detected. The application depth guard stopped the update.' :
        flavour === 'timeout' ? 'Ledger submission timed out after 30 seconds. The gateway returned HTTP 504.' : work.error;
    const boundary = flavour === 'timeout' ? 49 : Math.round(duration * .24);
    const shape = {message: work.message, entity: work.entity, requestId: rootRequest, depth: 1};
    const captured = {
        source, version, envId: pool.id, correlationId, ...shape
    };

    function add(name, at, durationMs, options = {}) {
        const position = rows.length;
        const e = demoExecution(offset + 16 + position, start + at, {
            ...captured, name, durationMs, typeName: pool.prefix + '.Plugins.' + name, ...options
        });
        e.stepId = demoGuid(0xe0000000 + (parseInt(stableId([pool.id, e.typeName, e.message, e.entity, e.stage, e.mode].join('/')), 16) & 0x0fffffff));
        const detail = [
            '[' + name + '] ' + e.message + ' ' + e.entity + ' · ' + reference,
            'Processing ' + work.label.toLowerCase() + ' in ' + e.mode + ' mode at depth ' + e.depth + '.',
            'Assembly ' + e.typeName + ' · ' + version,
            ...e.spans.map(span => span.name + ' → ' + span.code + ' in ' + span.durationMs + ' ms.'),
            e.status === 'exception' ? e.errorMessage : 'Execution completed in ' + e.durationMs + ' ms.'
        ];
        e.messageBlock = detail.join('\n');
        rows.push(e);
        return e;
    }

    function dependency(at, ms, mode, code, suffix, label = work.dependency) {
        return {
            id: 'archive-' + index + '-' + suffix, name: label[0], target: label[1], startMs: start + at,
            durationMs: ms, status: code >= 400 ? 'exception' : 'completed', mode, code, source: 'instrumentation',
            depth: mode === 'async' ? 1 : 2, requestId: null
        };
    }

    const fault = failed ? {status: 'exception', errorMessage: error} : {};
    let focus;
    if (flavour === 'orphan') {
        focus = add(work.names[2], 0, 160, {
            message: 'Update', entity: work.child, depth: 3, requestId: childRequest,
            warnings: ['No parent request was retained for this depth-three operation.']
        });
    } else {
        add(work.names[0], 0, 12 + rand(31), {stage: 10});
        const parent = add(work.names[1], 55, duration, {rank: 2, ...fault});
        const child = {
            message: recursion ? 'Update' : 'Create', entity: recursion ? 'account' : work.child, depth: 2,
            requestId: childRequest, parentExecutionId: native ? null : parent.id
        };
        add(work.names[2], 90, boundary - 40, {...child, stage: 20});
        const leafAt = 80 + boundary, leafDuration = duration - boundary - 58;
        const spans = [];
        if (flavour === 'nplusone') {
            for (let i = 0; i < 24; i++) spans.push(dependency(leafAt + 16 + i * 100, 90, 'sync', 200, i,
                ['RetrieveMultiple pricing rule (' + (i + 1) + '/24)', 'Dataverse organization service']));
        } else if (!native && !recursion && flavour !== 'missing') {
            const code = !failed ? 200 : flavour === 'timeout' ? 504 :
                ({shipment: 429, invoice: 503, credit: 403, contact: 409}[work.key] || 422);
            const ms = flavour === 'timeout' ? 30000 : slow ? leafDuration - 56 : Math.round(leafDuration * .64);
            spans.push(dependency(leafAt + 18, ms, 'sync', code, 1));
        }
        focus = add(recursion ? 'RecalculateParentRollup' : work.names[3], leafAt, leafDuration,
            {...child, spans, ...fault});
        if (flavour === 'missing') {
            focus.durationMs = null;
            focus.messageBlock = null;
            focus.payloadState = 'unavailable';
            focus.warnings = ['Duration missing from the export.', 'Trace payload unavailable.'];
        }
        if (flavour === 'truncated') {
            focus.messageBlock = '[Earlier lines unavailable]\n' + Array.from({length: 84}, (_, i) =>
                'Allocation ' + (120 + i) + ' · ' + reference + ' · warehouse LON-01 · reservation release check for lot ' +
                String(3500 + i).padStart(6, '0') + ' completed.'
            ).join('\n') + '\n' + error;
            focus.payloadState = 'truncated';
            focus.warnings = ['Trace text truncated. The oldest lines were not retained.'];
        }
        if (flavour === 'rollback') {
            parent.messageBlock += '\nThe transaction rollback was recorded by the sample application.';
            parent.transactionObserved = 'Rollback recorded by sample instrumentation';
        }
        if (recursion) {
            for (let depth = 3; depth <= 6; depth++) {
                focus = add('RecalculateParentRollup', leafAt + (depth - 2) * 12, leafDuration - (depth - 2) * 26, {
                    message: 'Update', entity: 'account', requestId: demoGuid(offset + depth),
                    depth, parentExecutionId: focus.id, ...fault
                });
            }
        }
        if (flavour === 'retry') {
            focus.retryAttempt = 1;
            const attempt = add('RetryIntegrationDelivery', 55 + duration + 30000, 298, {
                mode: 'async', requestId: demoGuid(offset + 7), parentExecutionId: focus.id, retryAttempt: 2,
                spans: [dependency(55 + duration + 30024, 222, 'async', 201, 2)]
            });
            attempt.messageBlock += '\nRetry attempt 2 succeeded after the 30-second backoff. Carrier booking accepted.';
        } else if (!guide && !failed && !sandbox && index % 7 === 0) {
            add('DeliverIntegrationEvent', duration + 950 + rand(8000), 95 + rand(450), {
                mode: 'async', requestId: demoGuid(offset + 7), parentExecutionId: native ? null : focus.id
            });
        }
    }
    const [group] = groupExecutions(sandbox ? rows.filter(e => e.exception) : rows);
    group.archive = true;
    group.defaultExecution = focus.id;
    group.workload = work.label;
    group.coverage = sandbox ? 'exceptions-only' : ['missing', 'orphan', 'truncated'].includes(flavour) ?
        'partial' : native ? 'unknown' : 'instrumented';
    group.scenario = (guide ? guide[1] : work.label) + ' · ' + reference;
    group.description = work.label + ' for ' + work.customer + '. ' + (guide ? guide[3] : 'Compare the recorded request and dependency timings.');
    if (guide) attachGuide(group, guideIndex);
    return enrichSample(group, reference, work.customer);
}

function addArchive(groups) {
    // The additional four environments have their own recent traffic. Keep the
    // original trace windows unchanged for the other four organizations.
    for (let index = 0; index < 2400; index++) {
        const poolId = index % ARCHIVE_POOLS.length, pool = ARCHIVE_POOLS[poolId];
        const sequence = Math.floor(index / ARCHIVE_POOLS.length);
        const rand = sampleRandom(6701 + index * 479);
        const age = poolId >= 4 && sequence < 20 ? 96000 + sequence * 38500 + rand(24000) :
            poolId >= 4 && sequence < 120 ? 1000000 + rand(84500000) :
                (1 + sequence % 13) * 86400000 + rand(86300000);
        groups.push(archiveWorkload(pool, index, DEMO_NOW - age));
    }
    LAB_CASES.slice(4).forEach(([, , , , envId], index) => {
        const pool = ARCHIVE_POOLS.find(p => p.id === envId);
        groups.push(archiveWorkload(pool, 5000 + index, DEMO_NOW - (9 + index) * 110000, index + 4));
    });
}

function createDemoData() {
    const groups = sampleShowcases();
    const primaryRecords = [
        ['ACC-00941', 'Alpine Ski House'], ['LD-00753', 'Litware'],
        ['SO-24510', 'Tailspin Toys'], ['OPP-22094', 'Fourth Coffee']
    ];
    groups.forEach((g, i) => {
        attachGuide(enrichSample(g, ...primaryRecords[i]), i);
        if (i !== 0) g.defaultExecution = g.executions.at(-1).id;
    });
    groups.push(successfulAddressRun(groups[0]));
    addArchive(groups);
    SAMPLE_POOLS.forEach((pool, poolId) => {
        const rand = sampleRandom(5239 + poolId * 779);
        for (let i = 0; i < pool.total; i++) {
            // Use concentrated business hours and a quieter overnight period.
            const age = i < pool.recent ? 88000 + Math.floor((i + rand(80) / 100) * 796000 / pool.recent) :
                rand(100) < 56 ? 900000 + rand(3 * 3600000) : 3.25 * 3600000 + rand(20.74 * 3600000);
            groups.push(sampleScenario(pool, 1 + i * SAMPLE_POOLS.length + poolId, DEMO_NOW - age));
        }
    });
    return groups.sort((a, b) => b.startMs - a.startMs || a.id.localeCompare(b.id));
}

// A refresh advances only the requested environment by one simulated minute.
// Sequence numbers, timestamps and IDs are stable when the batch is replayed.
function nextDemoBatch(envId, tick) {
    const index = ARCHIVE_POOLS.findIndex(pool => pool.id === envId);
    if (index < 0 || !Number.isSafeInteger(tick) || tick < 1) return [];
    const offset = 10000 + ((tick - 1) * ARCHIVE_POOLS.length + index) * 3;
    return [26000, 15000, 3000].map((ms, i) => sampleScenario(ARCHIVE_POOLS[index], offset + i, DEMO_NOW + (tick - 1) * 60000 + ms, true));
}
