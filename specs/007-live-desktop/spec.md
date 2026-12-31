# 007 · Live desktop trace investigations

[Build and setup](../../desktop/README.md) · [Workflow](../../.github/workflows/desktop.yml) · [Original trial](../006-desktop-host-comparison/spec.md)

[008 · Connection strings](../008-connection-strings/spec.md) supersedes the setup, storage and packaging requirements below.

## Outcome

A Windows user can run WPF, Avalonia or Electron without a hosted Studio instance, connect to a verified Dataverse environment and inspect a correlated execution. All three use the same viewer. No sample environment, persisted trace examples or fallback sign-in ships with the desktop products.

## Acceptance criteria

| ID | User outcome | Verification |
| --- | --- | --- |
| LD01 | Start disconnected. With no valid target, see setup guidance and no sign-in or trace results. | Isolated host startup in each package, renderer and credential tests. |
| LD02 | Configure one environment per Windows user and host. Microsoft sign-in and direct application identities validate the resource tenant, organization and caller. | Profile tests cover partial overrides, malformed settings and mismatched targets. Sign in to a permitted development environment separately from CI. |
| LD03 | Start with Metadata. Classify checks exception presence only. Detail allows masked trace and exception fields on demand. | Match all four Microsoft settings before enabling a display preference. Test mismatches, metadata denial and field masking before serialization. |
| LD04 | Search for retained records over 3, 7 or 30 days, or specify local calendar dates including the end day. | Client and transport tests check DST conversion, maximum duration, invalid ranges, exact IDs, paging and partial results. |
| LD05 | Review a correlation, choose an execution, expand the formatted or plain reader, toggle frames, search, wrap and scroll. | Run the isolated renderer regression and inspect a recorded failure in an approved environment. Empty and restricted results must remain explicit. |
| LD06 | Changing identity, revocation, expiry or sign-out removes prior results. Standalone links require a matching verified target and explicit review. | Test cancellation, changed caller, stale snapshot denial, missing row, link cancellation and confirmation. |
| LD07 | Each host produces a Windows x64 ZIP with its setup script and checksum after checks pass. | Dependency audits, desktop tests, three CodeQL categories, package inventory, resource scan and sandbox installation where supported. |

## Implementation

1. Keep authentication, access checks, link verification and Dataverse calls in `Studio.Identity` and `Studio.Desktop`. WPF and Avalonia host a packaged WebView2 document. Electron serves an allowlist of local viewer assets and passes validated requests through a sandboxed preload and a native Windows process. Tokens and credentials stay outside the renderer.
2. Bind an ephemeral scope to the active verified identity. Revalidate before reads. A ten-minute snapshot limits field reads and link creation to current investigation rows. Mask both fields before returning text. Invalidate stale work when a newer investigation begins.
3. Translate presets into rolling UTC intervals. Translate inclusive custom dates to local midnight through the next midnight after the end date. Limit elapsed duration to 366 days and results to ten pages or 1,000 rows. Exact IDs bypass the date selector. Trace capture and retention remain external.
4. Package the same compiled viewer in all three apps. Keep test inputs under test projects or isolated browser tests. Verify the packaged viewer inventory, reject disallowed artifacts, and keep local settings outside the checkout.

## Release boundary

Windows x64 development packages are unsigned. WPF and Avalonia support optional current-user protocol installation. Electron supports pasted investigation links. The administrator-managed enterprise service, central policy enforcement, macOS, Linux and public signing remain separate work. No tenant credentials or live evidence belong in GitHub Actions.

## Read-only validation procedure

With authorization, configure one WPF target and set Detail. Confirm the live access label, run the metadata query, enable classification and choose a range containing an existing exception. Inspect a failed execution within its correlation, switch between both fields and both text modes, and collapse and expand its stack. Record only pass or fail in public evidence. Leave capture settings and tenant data unchanged. Where no failure is retained, record that limitation and use isolated tests for the populated reader.
