# Investigation links and workspace isolation

This extends [live desktop investigations](../007-live-desktop/spec.md) and
[session-only detail access](../012-desktop-trace-visibility/spec.md) on WPF, Avalonia and Electron.

## Acceptance criteria

| Situation | Required behavior | Regression check |
| --- | --- | --- |
| A link opens Studio before sign-in | Keep a bounded in-memory request. Offer dismissal. Never select a connection, start authentication or fetch the linked execution automatically. | Cold activation followed by a canceled or mismatched connection and a successful matching connection |
| A link arrives while a workspace change is pending | Apply the native result before processing the link. After success, remove the former account, trace text, unmasked state and investigation. On failure keep the prior verified workspace. | Delayed identity switch with original text visible and a link arriving mid-request |
| A second link arrives during review | Queue it separately. A new resolve request cannot overwrite the native selection. Show the account, verified environment and trace ID for each review. | Two activations in order, cancel the first, confirm the second |
| A confirmation or dismissal is stale | Bind it to a fresh native review ID, scope and selected trace. Reject missing, substituted or replayed IDs without modifying a different review. | Desktop session tests and Electron IPC allowlist tests |
| A matching request is approved | Clear unmasked access, rotate the workspace scope and read the exact trace under current authorization. | Confirm, replay, switch, expiry and sign-out tests |

## Boundaries

Only the host parses and validates the environment fingerprint and row. A waiting link has no authority.
Neither the link nor a review can grant trace access. Keep identifiers out of durable settings, logs
and credentials. End an outstanding review on revocation, sign-out or a scope change. Keep an unmatched
request only until dismissal, explicit sign-out, closure or a verified matching connection.
