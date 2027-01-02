# Audit Explorer · Verification

[Requirements and feature coverage](../specs/Audit-Explorer.md) · [Release evidence](../specs/031-audit-release-readiness/live-validation.md)

# Quality gates

**Q10 · Isolation.** Exercise an audit-only user, a summary-only user, a trace-only user, both privileges and neither. Include a member, a guest and two humans sharing one app. Across every role switch, stale data and unapproved reads must be zero. Retain the existing saved-environment and authentication regressions.

**Q11 · Disclosure.** Seed distinctive values in field data, lookup names, errors, labels, private notes and identifiers. Assert zero forbidden matches in bridge replies, UI text, accessibility names, tooltips, suggestions, result counts, trace handoff, copied data, logs, indexes, error reports, package files and exports. Check the explicit reveal path separately.

**Q12 · Evidence integrity.** Keep the 29-event prototype story and additional test-only cases for gaps, ties, clear versus absent, deleted, restored, truncated and late records. Verify stable deduplication, both sides of every comparison, exact links and unchanged evidence classifications across routes and hosts.

**Q13 · Responsiveness and coverage.** Start with 100-row pages, a decision point at 1,000 summaries and configurable windows of one day across all tables or seven days with a table or actor. These are proposed Studio defaults. Respect service throttling and the existing [per-caller read gate](https://github.com/mosesparadise/DataverseStudioApp/blob/890b61e4cd03161f195b899a186e2992f63505ce/src/Studio.Dataverse/ReadGate.cs). Validate paging within each supported operation. [Microsoft paging guidance](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/query/page-results)

**Proposed performance test.** On a recorded Windows reference machine, replay 10,000 candidate events with 100 ms simulated network latency, 100 per page and 20 repetitions per host. Target first visible summaries within two seconds at p95. Acknowledge pause or cancel within 500 ms, stop new dispatch and accept zero late rows. Measure peak memory and retained objects across ten switches. Reassess targets with recorded evidence before pilot. Report actual live latency separately.

**Q14 · Managed availability.** With the last successful policy check at 10:00 and an outage at 10:04, a five-minute exception ends at 10:05. Permit only already loaded masked viewing during that minute. No new reads, copying, sharing, reveal or export. Test immediate default pause, service recovery, known revocation and an unsupported client version.

**Q15 · Persistence and reports.** Simulate a crash after commit, early deletion, offline expiry and restored backups. Verify no duplicate case or invitation and zero resurrected deletions. Independently parse the eight profile and format combinations. Include formula-like text, non-ASCII values, multiline data, hidden metadata and a failed save. Remove incomplete output safely.

**Q16 · Interface parity.** Compare all six views against the adopted prototype. Verify day and table navigation, original query restoration, keyboard-only operation, accessible names, focus after returning, zoom, dark and light themes, narrow screens, high contrast and clear progress announcements. Evidence categories must be distinguishable without color.

**Q17 · Release integrity.** Require separate clean builds for the portal and three Windows hosts at the same revision. Keep development data, local profile settings, case stores, sample endpoints, credentials and unfinished reports out of shipped packages. Repeat with new features disabled and verify Trace Explorer still opens an authorized correlation.

# Verification entry points

These are existing commands from the [desktop guide](https://github.com/mosesparadise/DataverseStudioApp/blob/890b61e4cd03161f195b899a186e2992f63505ce/desktop/README.md#build-and-test-from-a-checkout) and [developer guide](https://github.com/mosesparadise/DataverseStudioApp/blob/890b61e4cd03161f195b899a186e2992f63505ce/docs/Developer-Guide.md). Run from the repository root on Windows x64 with PowerShell 7.2+, .NET 10 SDK, Node.js 24 x64, npm and WebView2. Stop on a failed command. The plans add tests to these entry points.

## Run both existing test paths

```powershell
npm.cmd --prefix src/Studio.Client ci
node desktop/ui/build.mjs
npm.cmd --prefix src/Studio.Client test
./desktop/CI-BuildDotNet.ps1 -RunTests
npm.cmd --prefix desktop/electron ci --ignore-scripts
npm.cmd --prefix desktop/electron test
Push-Location desktop/tests
try {
    npm.cmd ci --ignore-scripts
    npx.cmd playwright install --only-shell chromium
    npm.cmd test
} finally { Pop-Location }
dotnet test DataverseStudio.slnx -c Release --artifacts-path "$PWD/artifacts/web-tests"
```

**Portal browser test.** After the locked restores and Chromium install above, run `npm.cmd --prefix src/Studio.Client run build` then `node --test desktop/tests/portal.test.mjs`. Studio CI performs this check on Windows. The portal and desktop browser fixtures intercept requests locally. `Studio.Audit.Tests` runs both in the solution and in the desktop CI script. Count that suite once when combining totals.

**Build order.** Finish the desktop UI build before starting any desktop host builds or packaging. Running Vite again replaces hashed assets and can invalidate a concurrently running publish.

**Actual host checks.** Add an isolated test harness for packaged-host equivalents, separate from the release content. Confirm startup, navigation, cancellation, bridge validation, file dialogs and privacy in each host. Current packaging smoke tests cover disconnected startup. They cannot establish a successful authenticated audit investigation.

## Reproduce dependency checks

```powershell
dotnet restore DataverseStudio.slnx -p:NuGetAudit=true -p:NuGetAuditMode=all -warnaserror:NU1900,NU1903,NU1904,NU1905
npm.cmd --prefix src/Studio.Client audit --include=dev --audit-level=high
npm.cmd --prefix desktop/electron audit --include=dev --audit-level=high
npm.cmd --prefix desktop/tests audit --include=dev --audit-level=high
```

## Package the three desktop hosts

```powershell
$out = Join-Path $PWD ("artifacts/windows-" + [guid]::NewGuid().ToString("N"))
foreach ($hostName in 'Wpf','Avalonia') {
    dotnet publish "desktop/Studio.$hostName/Studio.$hostName.csproj" -c Release -r win-x64 --self-contained true -p:DebugSymbols=false -p:DebugType=None -o "$out/$hostName"
    if ($LASTEXITCODE) { throw "Publish failed for $hostName" }
}
./desktop/electron/Build-Electron.ps1 -OutputRoot $out
./desktop/CI-Package.ps1 -OutputRoot $out -Smoke
Get-ChildItem "$out/packages" -Recurse -File
```

## Package the administration portal

```powershell
$out = Join-Path (Get-Location) "artifacts/studio-$([guid]::NewGuid().ToString('N'))"
dotnet publish src/Studio.Web/Studio.Web.csproj -c Release -o $out -p:UseAppHost=false -p:DebugType=None
./scripts/Test-PublishedStudio.ps1 -PublishDir $out
```

## Verify the exact revision

**Automation.** Use a pull request targeting main or a manual dispatch of both [Desktop CI](https://github.com/mosesparadise/DataverseStudioApp/blob/890b61e4cd03161f195b899a186e2992f63505ce/.github/workflows/desktop.yml) and [Studio CI](https://github.com/mosesparadise/DataverseStudioApp/blob/890b61e4cd03161f195b899a186e2992f63505ce/.github/workflows/studio.yml). Ordinary feature branch pushes do not trigger both by default. Confirm tests, dependency audits, CodeQL for C#, JavaScript/TypeScript and Actions, and the workflows’ security thresholds. Scheduled scans alone do not prove packaging.

**Artifacts.** Verify the SHA, job conclusion, download and SHA-256 of `dataverse-studio-<sha>` and `DataverseStudio-{Wpf,Avalonia,Electron}-win-x64-<sha>`. Inspect extracted contents, launch each build in a clean profile, and verify a missing dependency or disallowed payload fails packaging. Repeat on the merge SHA. Record evidence before artifact expiry. Artifact upload does not deploy the portal or publish a release.
