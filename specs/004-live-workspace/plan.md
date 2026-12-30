# Implementation plan for the first live investigation

[Acceptance criteria](spec.md) · [Task record](tasks.md) · [Operator guide](../../docs/Live-Setup.md)

## Architecture

Serve a same-origin React and TypeScript client from an ASP.NET Core .NET 10 backend. The browser never composes an OData URL. The server owns the Entra protocol, delegated token cache, discovery, access probes and query construction. The domain library accepts typed native metadata and has no HTTP, persistence or identity dependency. The first deployment boundary is a single local Windows process.

| Component | Responsibility | Invariant |
| --- | --- | --- |
| Studio.Client | v4 shell, tenant selection, review, trace list, waterfall, operations, evidence, comparison, analytics | Never request trace content on page load. Never use offline records in the application. |
| Studio.Web | Authentication, per-owner cards, candidate transitions, capability checks, cancellations and API | A saved environment is a hint. Reopening requires discovery and a verified account. |
| Studio.Dataverse | Commercial discovery, transport, WhoAmI, access probes, allowed filters and projections, response limits and masking | Only service-issued and validated targets. Use separate discovery and organization tokens. |
| Studio.Correlation | Group rows across request IDs, compute durations and report evidence | Preserve unknowns and separate synchronous and asynchronous work. No inferred live parent without a qualified timing bound. |

## Decisions for this increment

1. Use ASP.NET Core OpenID Connect middleware with Microsoft identity issuer validation and MSAL.NET directly for two separate certificate clients. This gives each connector flow an isolated in-memory user token cache. The production design's Microsoft.Identity.Web integration remains an option for distributed cache lifecycle. Both clients use authorization code with S256 PKCE, a dedicated callback and protected state. A connector callback cannot establish a Studio owner.
2. Select a commercial customer directory GUID before asking the user to choose an account. Treat the resource tenant's local object ID, the MSAL home account and the Dataverse user ID as distinct identifiers. Validate organization and user again on every read. Reconnect pins the target and prior identity. Switch account preserves the target and requests explicit account selection.
3. Protect owner-specific card files with Data Protection. Store the last verified account hint per environment. A new card is committed only after a second successful probe on explicit Open. A changed revision requires a fresh review. An active scope holds one investigation snapshot containing row-to-correlation IDs, never text. An accepted account change cancels old work in that tab. Server restart discards all sessions and token caches.
4. Treat every environment as unverified risk until trusted classification is available. Disable capture probes, exception classification and text by default. Gate additional access by resource tenant and Dataverse permissions. Classifications are explicit and bounded. Return one masked field at a time. Sensitive customer data may remain after masking.
5. Produce analytics and comparison locally from currently authorized results. The first client keeps saved views and investigation bookmarks in workspace memory. Persistent templates, multiple remembered identities per card, export, shared investigations and a server comparison protocol remain separate work.
6. Keep the offline v4 demo available for design review. Publish the compiled client and host without prototype code, routes, trace fixtures or test authority. The publisher registration script is development infrastructure.

## Contract and sequencing

The service uses `/api/v1`. The client sends a random `X-Studio-Tab` GUID, its opaque HttpOnly session cookie, and `X-CSRF` on JSON POST requests. Trace operations also require the active `X-Studio-Scope`. A new scope invalidates previously returned handles. The server rejects unknown JSON properties in typed payloads and validates the configured HTTPS origin.

| Action | Contract |
| --- | --- |
| GET `/session` | Bootstraps the tab. Returns setup and sign-in state, CSRF, owner label, private cards, active workspace, pending choices or review and any safe sign-in error. |
| POST `/auth/login` or `/environments/begin` | Submit an empty object for owner entry. Submit `tenantId` to add or `id` and `intent` to open, reconnect or switch. Navigate once to the returned local challenge. |
| GET `/auth/challenge/{ticket}` | Consume the ticket and send a protected Entra challenge. Bind the callback to the same cookie, scheme, transaction and tab. Rotate the session on owner success. The connector populates only the pending candidate. |
| POST `/environments/verify` and `/environments/open` | Verify a choice ID. Obtain a **different** short-lived receipt ID. Open accepts the reviewed receipt only. Cancel does not replace an active scope. |
| POST `/environments/cancel`, `/environments/disconnect`, `/environments/forget`, `/auth/logout` | Discard pending state, close a tab, forget the specified card across the owner's sessions, or terminate a browser session respectively. |
| POST `/traces/search` | UTC time bounds and optional native filters, or exact request ID. Return rows, warnings and the limit indicator. |
| POST `/traces/open` | Exact correlation or trace row ID. Expand independently of search and issue a fresh snapshot with rows, operations, evidence, metrics, warnings and partial status. |
| POST `/traces/detail` | Require a valid snapshot ID, row ID and one allowed section. Revalidate before and after the read. Return a safe availability state and masked text where allowed. |

See [client contracts](../../src/Studio.Client/src/contracts.ts), [endpoint registrations](../../src/Studio.Web/Program.cs), [reader contracts](../../src/Studio.Dataverse/Contracts.cs) and the [live test matrix](../../docs/Live-Setup.md). A passing synthetic test never closes the two-tenant acceptance gate.
