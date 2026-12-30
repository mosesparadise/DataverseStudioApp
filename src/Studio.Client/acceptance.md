# Dataverse Studio client acceptance

The [live environment](../../specs/002-connection-profiles/spec.md), [correlation](../../specs/001-correlation-investigation/spec.md)
and [workspace](../../specs/003-investigation-workspace/spec.md) specifications and
[application access](../../specs/005-application-access/spec.md) govern this
slice. [Studio v4](../../Dataverse-Studio-v4.html) supplies visual targets. The browser is a same-origin API consumer.
It cannot authenticate or authorize a Dataverse request by itself.

| Acceptance          | Observable result                                                                                                                                                                                                                                                                     |
|---------------------|---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| Startup and C01–C04 | An unconfigured service presents setup guidance. A configured service offers only organizational sign-in until the user authenticates. Application setup requires a signed-in Studio owner and enabled server capabilities. |
| C05–C17             | Enter a customer tenant GUID, select the Microsoft identity, discover eligible organizations and verify the chosen target. Review identity, tenant, organization and capture before opening. Cancel, failed consent or a mismatch never promotes a candidate to the active workspace. |
| F01–F08             | The selected workspace supplies one environment, account and generation. Search the last 15 minutes or by exact GUID. Match the returned rows, open the full correlation and show exceptions, evidence, operations, depth, timing and unavailable states.                             |
| F09–F13             | Updating a query, selection, account or environment invalidates older responses. The detail inspector requests permitted bodies on demand only. Unknown duration is not zero and inferred links remain labelled.                                                                      |
| W02, W05, W07       | Reports use the currently loaded authorized matches. Reopening a bookmark performs a new read. Eligible comparisons require the same root operation, table and mode in the same verified environment.                                                                                 |
| Shell               | Check keyboard focus, small screens, light and dark themes. All available actions work against the server. No silent fixture fallback, sample catalog, raw export, or browser token storage.                                                                                          |

Run `npm ci` then `npm test` and `npm run build` in this folder. The server serves `dist` at the application origin. Run
the hosted qualification checks separately with two real customer tenants.

## Isolated browser validation

The optional [browser fixture](test/browser-fixture.js) intercepts requests in Playwright CLI.
Its test data stays outside the client entry graph and published application.

After building, start `npx vite preview --host 127.0.0.1 --port 5181 --strictPort` in a separate terminal in this
folder.
Open an isolated Playwright CLI session.

```powershell
playwright-cli -s=ds-client open about:blank
playwright-cli -s=ds-client run-code --filename=test/browser-fixture.js
playwright-cli -s=ds-client snapshot
```

1. Expect eight groups and 40 executions. Exception status remains unknown until classification is selected under
   Filters and the search runs again.
2. Inspect an exception. The tag in the masked text should appear literally. Check the request grouping, separate
   synchronous and asynchronous scales, execution list and evidence.
   - Expand **RegisterPayment**. Confirm the summary points to the inner exception, RequiredField.cs line 42
     and error code 0x80040265. Collapse the 55-frame stack and find `Pipeline.ExecuteStage`. It reopens.
     Press Enter and Shift+Enter to visit both matches. Check that the filter shows two of 68 lines.
   - Clear the search. Jump to the bottom and test the long value with wrapping on and off. Switch to **Trace
     messages** without closing the dialog. Search for `WARN` and visit all four occurrences. Plain text has
     100 lines. Formatted text indents the JSON. Verify that the footer remains accessible at 390 × 844.
   - Close the reader and verify the matching line and focus are restored. Try a different execution with
     empty exception details. No previous exception should remain on screen.
3. Compare the first correlation with `22ba0301-2222-4222-8222-222222222222`. Return to Trace Explorer and read masked
   text again. This checks renewal of the detail snapshot.
4. At 390 × 844, check mobile navigation and the account switch dialog. Continue the simulated account choice, select
   the organization, verify access and review the target. Choose **Switch and reopen** to request the current
   correlation as the new identity. Message and exception actions should then be disabled. Use **Clear filters**.
5. Search by exact plug-in type `revoked`. The fixture returns HTTP 403 and removes the active environment. Check that
   trace rows and previously visible text disappear.

## Feature 005 browser checks

Run these two commands in sequence with an isolated browser and the same loopback preview. The first resets
the synthetic environment, permissions and trace rows. The second exercises the UI and checks the resulting
requests. Never use this script with a live account.

```powershell
playwright-cli -s=ds-client run-code --filename=test/browser-fixture.js
playwright-cli -s=ds-client run-code --filename=test/application-flow.js
```

Expect a `passed` result. Two deliberate HTTP 403 replies exercise rejection of a synthetic credential and
withdrawal of access. The file used in the PFX case contains placeholder bytes. These observations cover client
behavior only. They cannot verify Entra tokens, private key protection or Dataverse privileges.

| Scenarios | Browser checks |
| --- | --- |
| SP01–SP04 | Start with eight groups and 40 executions. Verify a second tenant by URL without discovery. Reject a secret, clear the field and retain the existing workspace. Verify the simulated Microsoft challenge and cancellation. |
| SP05–SP08 | Check default session-only access, opt-in storage, reconnect and forgetting. Confirm the private-key warning appears before synthetic PFX upload. Submit installed and vault aliases. Rotate a shared credential with the client ID pinned. Check browser storage for the synthetic marker. |
| SP09–SP11 | Toggle the assignment requirement, add a shared application, grant Detail, delegate Classify and revoke an assignment. A manager sees only the entitled application, with no policy, credential or manager controls. The assigned Metadata viewer sees no credential fields or message access. |
| SP12–SP14 | Delay a detail reply until after a scope switch. Reopen only the current correlation, without classification. Check that **Switch only** starts empty and that a revoked scope reconnects to the same saved credential. Verify a single card per environment. Check for horizontal overflow at 320 px. |

For manual qualification, inspect dark mode and keyboard focus on all dialogs, repeat with application features
disabled, and revoke access from a second tab while the inspector is open. The active application checks the
session on foreground visibility, access-change notifications and every 15 seconds while visible. Server
authorization remains mandatory on every read. Run the separate live and operational checks in the feature
specification before rollout.

Close the session with `playwright-cli -s=ds-client close`. Stop Vite before restoring dependencies or publishing on
Windows.
