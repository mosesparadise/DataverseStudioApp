# 011 · Sign in and choose a Dataverse environment

[Connection guide](../../desktop/Connect.md) · [Authentication choices](../010-authentication-choices/spec.md) · [Saved environments](../009-saved-environments/spec.md)

## User experience

As an investigator I can sign in with my work or school account and select a Dataverse environment without knowing its URL. I can tell which trace fields Studio requests and change the choice for a saved connection.

This updates the two primary Microsoft options in 010. WPF, Avalonia and Electron share the experience. Direct URL entry remains available for both Microsoft methods, including a different registration, and for application users. Pasting a connection string stays optional.

## Acceptance criteria

| Case | Expected result |
| --- | --- |
| Microsoft account or Microsoft in browser | Start interactive sign-in using a locally configured public client ID or the single distinct saved desktop ID. With no valid choice, request only an approved public client GUID. Never bundle a customer target or development client ID. |
| Discovery | Use the commercial [Global Discovery Service](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/discovery-service). Show a searchable list of enabled, supported organizations belonging to the authenticated tenant, with friendly names and host names. Do not access any organization until the user confirms a choice. |
| Guest and empty results | Allow discovery in another explicitly chosen resource tenant by GUID using the same account. Replace the list. Do not enumerate other directories automatically. Offer direct entry for organizations outside discovery. Discovery failure does not imply a trace permission failure. |
| Select and connect | Acquire a token for the selected organization separately. Try the same account silently, allow Microsoft to challenge it and reject a change in account or tenant. Verify origin, organization ID, caller and metadata access before replacing the current investigation. |
| Storage | Default to remembering the environment and keeping sign-in ephemeral. Do not allow remembering sign-in without the environment. Only save settings for the chosen verified target. Keep discovery results and discovery bearer tokens out of storage and the renderer. Existing saved entries retain their own credentials unless explicitly replaced or forgotten. |
| Trace access | Metadata is the default. It excludes both text fields. Classification permits checking exception status without exposing text. Detail permits reading masked messages and exception text on demand. These settings cannot grant Dataverse privileges or recover missing data. |
| Update saved access | Require native confirmation for a saved personal account or remembered application. Reconnect using existing saved settings, recheck the caller when remembered, and commit against the original revision. Keep the saved ID and reset the investigation on success. Other open hosts retain their current session until reconnect. |
| Cancel, fail or expire | The prior investigation and saved entries stay intact on cancellation, discovery failure, access denial and failed verification. Reject stale scopes, cross-tenant or substituted selections and expired attempts. Managed and automated launches cannot use either self-service action. |

## Trust boundary and verification

The renderer adds `discover` and `discoverBrowser` to the new-environment `setupMethod` values in 010. A saved access change uses `method=changeAccess` and an opaque `environmentId`. Both use `live=true`, `remember=false` and the current scope when connected. No renderer field can supply an access level, URL, directory, account, credential or discovery result. Native prompts own the choices.

Run identity, session, Dataverse transport, Electron policy and renderer tests plus disconnected startup checks for each Windows package. For supervised acceptance use a permitted account and organization, cancel once, then confirm the host, save, change access and reopen the same trace. Check for masked text only on a populated execution. Record live results separately and never copy trace text or tokens into evidence.
