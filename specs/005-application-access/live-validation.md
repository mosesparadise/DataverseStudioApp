# Feature 005 · Qualification record

[Acceptance cases](spec.md) · [Delivery](tasks.md)

## Baseline

Before application access changes, the existing .NET Release suite passed all 118 tests (19 correlation, 57 web, 42 adapter). The client built successfully with 17 passing Node tests. The [prior live evidence](../004-live-workspace/live-validation.md) covers delegated access in a development environment.

## Development evidence

The Release run on 2026-12-30 at 02:10 UTC used .NET 10, local temporary storage, synthetic owners and scripted network replies. All 202 .NET tests passed across correlation (19), Dataverse (78) and web (105). All 23 client tests passed and the TypeScript production build succeeded. No customer registration, role, policy or environment was changed.

| Scenario | Role and path | Observed outcome |
| --- | --- | --- |
| SP01 | Existing Microsoft owner | A legacy protected card loaded as Microsoft. No reusable application credential appeared. A different owner could not see the card. |
| SP02–SP04 | Direct investigator, authenticated test HTTP server | The server verified and opened without personal discovery, read metadata, rejected missing CSRF, unknown fields and oversized input, and kept prior work after cancellation or expiry. |
| SP05–SP08 | Owner, test certificates and simulated vault | Credential isolation, clean exchanges, invalid certificates, signer pinning, storage failure, abandoned replacement, successful rotation, logout and cleanup tests passed. |
| SP09–SP12 | Human administrator, manager and separate investigator | Role loss blocked shared enrollment. A downgrade cancelled a pending detail request. The same app’s direct credentials respected the individual cap and assigned-only policy. Unreadable policy storage blocked app reads and preserved Microsoft access. |
| SP13–SP15 | Two synthetic callers in one environment | The tab reconnected to the interrupted identity after another tab updated its card. New searches cleared stale correlations. The browser walkthrough covered both switches, delayed detail, assigned access, rotation and forgetting. |
| SP17–SP18 subset | Isolated local Production-mode publish | HTTPS shell returned 200 and anonymous verification returned 401. Package checks found no fixture markers, test assemblies, database, card or private certificate files. Disabling application access globally, by pilot, method, credential kind or environment blocked reads in controlled tests. |

The separate [client walkthrough](../../src/Studio.Client/acceptance.md) used 11 synthetic verification attempts with simulated sign-in and checks at widths of 320, 1024 and 1440 CSS pixels, including light and dark modes. The final build also labels credential storage and replacement on review. Full assistive technology, 200% zoom and customer-hosted browser qualification remain outstanding.

The local publish used `Studio.Web.dll` SHA-256 `70512277949E6D9347D77CB7A7650035B99C32E113D2C9C68C87C17FC2FA4AAA` and client `index-DWeRtvHE.js`. The isolated smoke host was stopped after the check. Use the current source and [setup guide](../../docs/Live-Setup.md#application-access) to reproduce. The production package contains no test login route.

## Live direct application check

**2026-12-30, 02:35 UTC · Tenant A · Windows Development · Release build identified above.** An authorized investigator signed into Studio with a work account. A dedicated single-tenant application authenticated to one development organization using an owner-bound, non-exportable installed certificate. The approved setup changed only the dedicated Entra and Dataverse test resources and local signer configuration. All investigation requests were read-only. The test used existing exceptions.

| Scenario | Expected | Observed |
| --- | --- | --- |
| SP02, SP06 | Verify and open the pinned target using the approved certificate and a restricted application user. | Passed for an existing card. Verified the client, tenant, organization, application identity and session-only choice. The human already had a saved card, so absence from discovery remains untested. |
| SP05 | No remembered credential when the option is unchecked. | The live session audit recorded verification, opening and authorized reads. The application store contained zero saved credential rows for this client. Sign-out and expiry remain separate checks. |
| SP11 subset | Verify the minimum read grant and render authorized metadata, correlation and masked fields. | Confirmed exactly one effective privilege, organization-level Plug-in Trace Log read, and no additional team roles. The 24-hour window contained 73 executions across 40 correlations. Classification found two recorded exceptions. A three-execution waterfall and a two-execution fault were opened. The trace reader rendered content and an expanded exception showed eight masked lines. A separate request displayed the empty-or-restricted state. These field results apply only to this environment. |

**Setup observations.** A newly created role initially contained unrelated privileges. Replacing the privilege list left four SharePoint privileges. Explicit removal and an independent role read confirmed only trace read before assignment. The first CLI attempt created the application user without its role. Retrying with the verified role name and checking the resulting user and effective privileges resolved it. Launching from a different content root also prevented reading the protected card. Starting the same binaries from the original development project root restored access without modifying keys.

## Live remembered client secret

**2026-12-30, 02:57–03:02 UTC · Tenant A · Windows Development · Same Release build.** The same investigator used the dedicated application and existing environment card. With approval, the operator added one 24-hour Entra client secret and left it remembered for retesting. A post-test check confirmed the original certificate and exactly one effective Dataverse privilege, organization-wide Plug-in Trace Log read.

| Scenario | Expected | Observed |
| --- | --- | --- |
| SP05 · Opt in | Verify first and save only on opening. | The masked client-secret form defaulted to Remember off. After opt-in the review showed **Remember after opening**. The application had zero saved rows through verification. **Open now** created one protected personal entry that appeared under **My saved credentials**. |
| SP05 · Reconnect | Reuse the saved credential for the verified target and application without re-entry. | **Disconnect this tab** disabled Trace Explorer. **Reconnect** preselected the personal client secret with no secret input. Verification showed **Previously saved** and the same application, tenant, origin and masked access. A new workspace tab repeated this successfully under the same Studio sign-in. |
| SP02, SP11 subset · Read after reconnect | Start with an empty workspace and fetch live data again. | The initial session and both reconnects each returned 73 executions in 40 correlations over the last 24 hours. A two-execution correlation rendered masked trace messages and an expanded masked exception. No new fault was triggered. |

The audit delta was three allowed verifications, three opens, one save and two authorized detail reads. The protected entry stayed at revision 1. The extra workspace was disconnected. The existing Studio browser sign-in was preserved. Full owner sign-out, host restart, expiry, rotation, another owner's access and Forget were outside this live run.

## SP05 · Remembered secret after Studio sign-out and host restart

**2026-12-30, 13:38–13:42 UTC · Tenant A · Windows Development · Same Release build and Windows user.** The previous Studio session had expired. The original investigator signed in again, verified the saved client secret and opened the restricted application before testing an explicit logout.

| Step | Observed result |
| --- | --- |
| Sign out of Studio with the application connected | The sign-in page remained after reload. The account, environment and saved credential were hidden. |
| Stop and restart Studio | The original process exited and the HTTPS listener closed. A new process started from the same content root. Studio still required sign-in. |
| Sign in as the same owner and reconnect | The personal credential appeared in Settings. No environment opened automatically. Reconnect preselected **Client secret** without an input field. Review showed **Previously saved** and the expected application, tenant, origin and masked access. |
| Open and read live metadata | A fresh 24-hour search returned 7 executions in 4 correlations. A two-execution correlation opened with both steps visible. |

The single protected entry remained byte-for-byte unchanged at revision 1 through logout, restart and reconnect. The comparison used the protected data without decrypting it. After restart the audit added one allowed verification, one open and four metadata reads with no additional save. This test covered Studio sign-out while retaining Microsoft single sign-on. It did not test expiration of the Entra secret.

## Qualification gates

The new live scenarios require authorized nonproduction resources. Record build, UTC time, deployment, anonymous tenant, user role, scenario, expected behavior and outcome. Never store actual credentials, organization identifiers, search values or diagnostic content here.

| Scenario | Evidence | Status |
| --- | --- | --- |
| SP02, SP04 | Restricted app and absent personal discovery | Restricted direct read passed. Absent discovery and failure cases pending. |
| SP05–SP08 | Credential storage, certificate, vault, expiry and rotation in both deployment types | Local session-only installed certificate and remembered client-secret reconnect after Studio sign-out and host restart passed. Other methods, hosted storage and remaining lifecycle checks pending. |
| SP09–SP12 | Managed application and human authority, role and grant revocation | Pending live validation |
| SP13–SP16 | Two independent directories, members, guest, policy and both switches | Pending live validation |
| SP17, SP18 | Capacity, privacy, staging, rollout and recovery | Pending operational validation |

Production enablement stays off until these gates pass.
