# 004 · First live investigation

**Subsequent increment.** [Feature 005](../005-application-access/spec.md) adds direct and assigned application readers. L03 still applies to Microsoft sign-in. All readers use the same read-only trace, masking and correlation boundaries.

**Increment 1** uses [001](../001-correlation-investigation/spec.md), [002](../002-connection-profiles/spec.md) and
the [v4 workspace](../003-investigation-workspace/spec.md) to implement the first read-only hosted path. The v4 demo
remains independent. No production route can load its fixture reader.

## Acceptance before implementation

| ID  | Scenario                                              | Required observation                                                                                                                                                                                                                 |
|-----|-------------------------------------------------------|--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| L01 | No application credentials or an anonymous visitor    | Setup or sign-in is visible. Data routes reject the request. No sample or personal data is shown.                                                                                                                                    |
| L02 | A signed-in Studio owner selects a customer tenant    | Only a GUID is accepted. A separate organizational client issues a tenant-specific PKCE challenge. A replay, changed owner, mismatched tenant or stale tab cannot commit.                                                            |
| L03 | A member or guest discovers environments              | Only enabled organizations from authenticated discovery in that tenant appear. A client cannot provide the API host. Verification binds WhoAmI and the trace read probe.                                                             |
| L04 | Open a verified candidate, then switch or cancel      | Require confirmation, including unknown environment type. Persist one private card per owner, tenant and organization. Cancel preserves the previous verified tab. Successful replacement invalidates all prior handles in that tab. |
| L05 | Two tabs or two users access the same environment     | Require the original browser session, tab and workspace handle on every read. Revalidate the delegated identity before every query. Deny access after disconnect, forget, expiry or sign-out.                                        |
| L06 | Search by time or request, open by correlation or row | Filter metadata server-side, expand independently of filters, use deterministic native grouping. Show limits and unknowns. Never infer a caller without qualified precision evidence.                                                |
| L07 | Read one detail                                       | Require an unexpired snapshot, verified scope, exact row and permitted field. Reauthorize. Never send token material or other trace fields to the client.                                                                            |
| L08 | A tenant blocks access or an upstream request fails   | Surface a safe actionable error. No automatic alternative account. No raw exception, token, origin from user input, redirect or trace body in logs.                                                                                  |
| L09 | Ship the application                                  | Build the same-origin React client, .NET 10 application and live adapter. Keep tests, fixture handlers, raw demo downloads and synthetic records outside the deployment.                                                             |

### L07 · Reviewing a selected diagnostic field

- A permitted reader can scroll, resize and expand either field. The expanded view identifies the execution,
  supports keyboard navigation and returns focus to the inspector. Resizing and searching reuse the selected
  field. Switching fields requests only that field and discards stale results.
- Preserve access checks, masking, truncation warnings, line breaks and literal markup. Formatting is local and
  optional. Unrecognized text remains readable. A display hint never changes the recorded outcome or caller evidence.
- Highlight timestamps, elapsed times, severity and structured values. Show only reported exception types and
  messages. Allow jumping to reported inner exceptions, source locations and error codes. Search covers folded
  stack frames and keeps surrounding lines visible unless the user filters.

## Delivery order

1. Establish two development registrations, local configuration checks and transport contracts. Prove isolation with
   test-only directory, authority and HTTP handlers.
2. Build the pure correlation domain and Dataverse reader in parallel against the shared native row contract.
3. Connect sign-in, candidate discovery, verification, explicit Open, account switching and revocation to a server-held
   session and encrypted private card store.
4. Integrate v4 navigation, active identity, investigation and evidence views. Run deterministic and browser tests.
5. Qualify with a real member and invited guest across two test tenants. Track unverified gates
   in [the live runbook](../../docs/Live-Setup.md).

Features outside this first path remain governed by their existing specifications. No narrowing of public pilot
acceptance is implied.
