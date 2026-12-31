# 010 · Desktop authentication choices

[Connection guide](../../desktop/Connect.md) · [Build guide](../../desktop/README.md) · [Saved environments](../009-saved-environments/spec.md)

## Outcome

[011 · Desktop discovery](../011-desktop-discovery/spec.md) updates the default Microsoft sign-in paths and adds trace access changes for saved connections. The guided URL paths below remain available.

A user can choose how to sign in before entering an environment URL. All three Windows apps use the same **Add environment** chooser. The connection string path remains optional. The storage, switching and verification rules in [009](../009-saved-environments/spec.md) still apply.

## Acceptance criteria

| Scenario | Expected behavior |
| --- | --- |
| New or additional environment | Offer **Microsoft account**, **Microsoft in browser**, **Client secret**, **Installed certificate**, **PFX file** and **Paste a connection string**. Support keyboard navigation and narrow windows. |
| Guided setup | Accept a commercial Dataverse HTTPS origin and client GUID in separate fields. Allow an optional resource tenant GUID, local name and trace access level. Prompt for credentials only after native review. |
| Microsoft account or browser | Suggest the public client GUID from the local shared catalog directory's optional `public-client-id.txt`. When absent, use a single distinct saved public client ID. Allow corrections and keep the field blank for invalid configuration or ambiguous choices. |
| Service principal | Require its own application ID. Prompt for the secret, Windows Personal certificate or password-protected PFX/P12 file. Never prefill an application credential from the Microsoft sign-in suggestion. |
| Existing connection string | Keep the masked single-line entry and supported parser rules. Never persist the raw string. |
| Cancel or failure | Keep the previous workspace and saved targets intact. Only accept a verified target with an unexpired session and current scope. |
| Managed or automated launch | Prevent self-service setup and authentication through both the UI and native request handler. |

## Contract and verification

The renderer sends the existing new-connection request with `method=connectionString`, `live=true`, `remember=false` and the active scope if connected. A guided request adds one `setupMethod` from `microsoft`, `browser`, `secret`, `installed` or `pfx`. Omit it for the paste path. Reject preset fields on unrelated actions or saved-target requests. URLs, paths, credentials and both persistence choices stay in the native dialog.

Run identity, desktop session, renderer and Electron policy tests. Verify disconnected startup for all three release packages. For live acceptance, use two authorized environments, choose both remember options on each, then switch back and forth. Reconnect from the two other hosts and confirm the target and caller are verified. Record any Microsoft interaction or Windows confirmation separately from credential re-entry. Keep actual account information and trace data out of test fixtures.
