# 030 · Technical plan

**Owner.** Test engineering and release. **Dependencies.** [029](../029-audit-masked-reports/spec.md) and all prior increments.

Finish the WPF, Avalonia, Electron and portal test matrix. Extend `desktop/tests`, Electron command checks, .NET test selection, packaging allowlists, `scripts/Test-PublishedStudio.ps1` and both workflows. Add package checks for fixtures, local settings and case data. Register each test as its feature lands.

## Design constraints

**Automation.** The solution and desktop CI test selection include `tests/Studio.Audit.Tests`. Keep the renderer suite in `desktop/tests/renderer.test.mjs`. Run `desktop/tests/portal.test.mjs` against the built client in Windows Studio CI. The portal and desktop suites use isolated sessions and the same locked Playwright dependency.

**Actual host checks.** Add an isolated test harness for packaged-host equivalents, separate from the release content. Confirm startup, navigation, cancellation, bridge validation, file dialogs and privacy in each host. Current packaging smoke tests cover disconnected startup. They cannot establish a successful authenticated audit investigation.

[Shared contracts and rollback](../../docs/Technical-Design.md#audit-explorer) · [Verification matrix](../../docs/Audit-Verification.md)
