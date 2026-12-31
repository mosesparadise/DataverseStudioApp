# Desktop sign-in recovery and trace visibility

Applies to the WPF, Avalonia and Electron desktop builds. Extends [desktop discovery](../011-desktop-discovery/spec.md).

## Sign-in

- Electron launches its interactive Windows host without a hidden startup window. For each request, verify the viewer handle and process before showing the native owner on the viewer's display. Check native visibility before starting authentication. A hidden or minimized viewer produces an actionable error. Smoke runs stay isolated.
- A pending Add environment request offers **Cancel connection**. Cancel only the connection attempt. Reject concurrent attempts, discard late results and preserve the prior investigation. Distinguish the five-minute timeout from user cancellation. Offer browser sign-in as a recovery option.

## Access and search

- Fresh connections start at metadata. A search reports whether classification was requested independently of the workspace access badge. Unchecked exceptions remain unknown.
- Native discovery, guided setup, connection-string review and eligible saved access changes offer **Unmasked trace messages and exception details (this session only)**. Show the target host and the risk of sensitive text in a separate default-No confirmation. Declining keeps the chooser editable. No renderer field, saved record, link, connection string or managed launch can request originals.
- After identity verification and successful connection, save at most masked detail access. Only the confirming workspace may request unmasked text. Keep the existing revalidation, expiry, field allowlist, size bounds, snapshot and row checks. Classification, search, sharing and diagnostics never return original text. The web viewer keeps existing masking.
- Show a visible warning and **Mask now** in the workspace and expanded reader. Identify originals in formatted and plain text. Fail closed if the response visibility conflicts with the workspace. Masking rotates the scope, cancels reads and clears the investigation without another Microsoft sign-in. Link confirmation also drops unmasked access. Reconnect, switch, expiry, sign-out or application exit require a new opt-in.

## Verification

1. On a cold Electron launch start Microsoft discovery. Verify first-prompt visibility, successful selection and recovery after cancellation. Check the hidden smoke path independently.
2. In each host search with classification off at masked access. Confirm the badge stays masked and the search shows classification off. Enable classification and check a retained failed execution when available.
3. Exercise original and masked message and exception responses using synthetic identifiers. Verify cancellation during a read, link review, a second host, temporary setup, a saved restart, managed policy and renderer-supplied flags. Use only private local viewing for an authorized real-data check. Keep sensitive text out of test results and artifacts.
