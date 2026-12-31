# Desktop comparison · decision record

> Historical comparison. [Feature 007](../007-live-desktop/spec.md) supersedes this trial. Current builds have no sample workspaces or enterprise simulation.

[Acceptance contract](spec.md) · [How to try both builds](../../desktop/README.md) · [Measurements, hashes and sample counts](measurements.json)

**Status** · Provisional Windows recommendation. Production framework selection is open.

**Subsequent WPF sign-in test** · [Interactive Microsoft authentication in a development environment](wpf-interactive.md) passed on a later WPF build. The original comparison builds and measurements below are unchanged.

**I would take WPF into the next Windows pilot.** The two builds behave almost identically in the trace reader. WPF has less Windows-specific integration to maintain, opens slightly sooner on this PC and uses a little less memory. Avalonia has the smaller package. Keep the common React viewer and .NET investigation workflow independent so either desktop host or the web app can use them.

## What was tested

Two self-contained Windows x64 Release builds use one packaged React application, the Studio.Dataverse transport, the Studio.Correlation engine and the same desktop protocol. Each runs without the Studio web server. Both contain a synthetic mode. The live path is separately configured and has no fallback to sample data.

- Source baseline `a6e73d005be7f9d56e9badd66f4e7e83e6957a5f` plus the local feature 006 change set. Test fixtures are [trace cases](../../examples/trace-cases.json), [tenant collisions](../../examples/tenant-cases.json) and a retired reader stack fixture.
- Windows 11 Pro build 26300, Intel Core i9-13900K, approximately 30 GiB of visible physical memory. .NET SDK 10.0.405, Node 24.19.0, Vite 7.3.8 and WebView2 Runtime 159.0.4402.78. Viewport 1,360 × 860 CSS pixels at 150% display scale. The runtime was already installed. No runtime download was measured.
- Each browser gets a separate user-data directory. The browser maps the packaged viewer to `https://studio.local/index.html`. The bridge checks both document and sender, blocks new windows and external navigation and exposes named operations. The native code checks scope, capability and snapshot on reads. See the [bridge](../../desktop/WebViewBridge.cs), [host](../../desktop/Studio.Desktop/DesktopHost.cs) and [read path](../../desktop/Studio.Desktop/DesktopSession.Reads.cs).
- Baseline web solution and final regression passed 19 correlation, 78 transport and 115 web tests plus 29 client tests. The final compiled client also passed the existing Playwright application flow using an isolated localhost fixture with 11 verifications, six authorized correlation reads and two detail requests. The developer web server stayed running. The .NET regression used a separate artifacts path to avoid locked server binaries.
- Desktop Release suites passed 25 host and session tests and 13 identity tests. Both packaged smoke runs exercised the 24 checks listed in the measurements. Synthetic viewer assertions run inside the actual WebView2 control using the same React to .NET path as interactive use. DOM events cover only part of native keyboard and accessibility behavior.

## Read-only live evidence

A separately authorized application certificate test verified environment and caller identity, metadata search and correlation opening in the common native session. Environment-specific data and observations stay private. The follow-up used [interactive Microsoft authentication](wpf-interactive.md).

## Measured Windows behavior

| Metric | WPF | Avalonia |
| --- | ---: | ---: |
| ZIP / application files, MiB | 75.01 / 178.29 | 62.75 / 152.30 |
| Fresh profile launch, s · median / min / max | 2.859 / 2.811 / 2.890 | 3.061 / 2.965 / 3.090 |
| Warm launch, s · median / min / max | 2.963 / 2.776 / 4.021 | 3.041 / 2.994 / 4.147 |
| Local row selection, ms · median / p95 | 16.7 / 16.8 | 16.6 / 16.8 |
| Local filter, ms · median / p95 | 16.6 / 17.1 | 16.6 / 18.1 |
| 250-row waterfall, ms · one observation | 85.3 | 83.7 |
| First usable investigation, MiB | 118.1 | 121.0 |
| Idle after 60 s, MiB | 109.7 | 116.8 |
| Two open investigations, MiB | 154.7 | 163.1 |
| Large list and 20 reader cycles, MiB | 269.2 | 282.4 |
| After 10 s settling, MiB | 252.6 | 267.0 |

Both packages met the local [Q03](../../docs/Product-Requirements.md) target of under 100 ms at p95 for selection and filtering. Their 1 ms filter difference is too small to drive the decision. WPF's warm median advantage was about 77 ms with overlapping ranges. Avalonia saved 12.26 MiB of download and about 26 MiB of extracted files. The two final ZIPs were extracted and their application inventories checked against the measured folders. Both passed the file-only installation suite. The final comparison had no crash or timeout.

I opened each extracted application on Windows and confirmed 40 matches in the synthetic workspace. In both windows I selected Inspect, expanded the exception, verified the 55-frame group through Windows accessibility, dismissed the reader with Escape and used Ctrl+K and Escape to open and close link review. I also checked the WPF inline reader and Avalonia expanded view visually. These were operator checks, separate from the timed DOM runs. No participant study was performed.

The clock starts at OS process creation and stops after eight groups and five waterfall rows are present and an additional animation frame has elapsed. This is stricter than the original environment-selector milestone. Each app had a separate untimed priming launch. Five fresh WebView2 profiles per host approximate first use on this PC. They share OS caches. Ten warm restarts reuse the normal measurement profile. Runs were sequential with alternating order. The test did not restore clean VMs or time first-time runtime provisioning.

The loaded list contains 1,000 rows. After six warm-up actions in each series, the test selects among five rows 100 times, then alternates between 200 filtered and 1,000 unfiltered results 100 times. It checks the actual selection or count and waits one more animation frame. Median uses the midpoint for even samples. P95 uses nearest rank. Timing includes rendering. It excludes human input, live traffic, authentication and hosted concurrency. A single waterfall load per host is descriptive only.

Private working set includes the host and each distinct WebView2 process, sampled at readiness, after 60 seconds idle, with two pricing investigations, after the large-list workload and 20 expansions of a cached reader, then after 10 seconds settling. The last two samples include previous work. A sustained growth claim would require a longer repeated workload.

## Failures found and changes made

1. The initial Avalonia NativeWebView child window failed at startup. A modern Windows compatibility declaration in [its manifest](../../desktop/Studio.Avalonia/app.manifest) resolved the crash. Both packaged hosts then completed the viewer sequence.
2. An early assertion treated the async row’s colour as its identity. The UI correctly prioritized an exception. The revised check verifies the async group, 250 ms synchronous window and separate 80 ms execution.
3. The shared simulation originally scoped revocation too narrowly and remembered demo credentials too broadly. Revocation now invalidates the workspace even for a synthetic Microsoft identity. Each organization has an independent protected sample. Tests cover both cases.
4. Focus and scrolling previously depended on the full viewport or the first matching document element. The viewer now uses the actual content width and the selected workspace. The WPF client area also accounts for its outer frame to match Avalonia.
5. Initial filter p95 exceeded 100 ms on both hosts. WPF measured 113.2 ms and Avalonia measured 118.4 ms. Each clear rebuilt 800 previously removed rows. Keeping them mounted but hidden still required substantial layout work. A second run measured 128.3 and 106.3 ms respectively. The final shared list filters all 1,000 records and renders a sliding window of 32 options plus the current selection when needed. It reports position and list size for accessibility. Before each timed series, the test reaches the last row with End, finds that row by ID, clears the filter and checks Page Down and Home. Each timed input must produce the expected count and a rendered selection or matching visible rows.

6. A review found that a selected row could be absent in a later correlation read, for example if retention removed it. The shared viewer now requests a refresh in that case. A [Playwright regression](../../src/Studio.Client/test/selection-flow.js) confirmed that no replacement inspector appeared and Retry recovered. The large-list test checks adjacent rows halfway through and at the end, then verifies that **Inspect execution** opens the last row's exact ID.

## Acceptance ledger

| Case | Evidence on both hosts | Remaining qualification |
| --- | --- | --- |
| D01 | Self-contained publishes, identical viewer inventory, portable launches, file-only install, upgrade, foreign-file refusal and removal. | Clean standard-user images, missing runtime, OS prompts, real Start menu and URL association lifecycle. |
| D02 | Pricing selects C at depth 3. Four executions, three requests, 270 ms window, 262 ms coverage, 8 ms gap. Ambiguous, async and missing-duration cases preserved. | Real data cannot guarantee a complete caller tree. |
| D03 | 40 rows, eight groups, 68 lines, 55 frames, two search matches, 100 messages, scroll, wrap, focus return, theme toggle, 200% zoom and narrow preview assertions. | Human keyboard-only walkthrough, clipboard, assistive technology and mixed-DPI review. |
| D04 | Same customer display name and matching row IDs across two synthetic tenants. Metadata-only restrictions, stale snapshot denial and cancellation on expiry, revoke and sign out passed. | Real independent customers and Windows accounts. |
| D05 | Both protocols exercised for initial arguments and second-instance delivery using an isolated Windows pipe. Review, cancel, exact reopen, unavailable target, offline service and retired managed links tested. | Real OS dispatch and service-backed cross-device redemption. Live sharing is disabled in the UI. |
| D06 | Per-user protected storage, target binding, restart, forget and invalid configuration tested offline. One approved shared-code live certificate check as described above. | Native interactive logins and actual credential dialogs in both hosts. |
| D07 | Simulated invitation, IT precedence, assigned-only policy, existing direct-session invalidation, saved and new direct denial, unrelated tenant continuity. | A production policy service and its deployment are outside this trial. |

## Maintenance and next decision

| Factor | WPF | Avalonia |
| --- | --- | --- |
| Host-only nonblank lines | 62 C#, 16 project, 9 manifest | 152 C#, 29 project, 16 manifest |
| Host-specific dependency surface | WebView2 SDK 1.0.4443.33 | Avalonia.Desktop and Themes.Simple 12.2.2, Controls.WebView 12.1.2 and the same WebView2 managed core |
| Integration work | Direct WPF control and native handle, client sizing | NativeWebView adapter callbacks, Windows COM handle for origin verification, compatibility manifest, explicit core reference and graphics symbol exclusion |
| Future platforms | Replace window and browser host | Potential reuse of window lifecycle and layout. The existing browser adapter is Windows-specific. |

Maintenance counts exclude the common bridge, React UI, engine, identity and packaging. They represent integration surface. Actual engineering hours were not captured independently because the implementations ran concurrently. Both need replacements for WAM, Windows Forms prompts, DPAPI, certificate selection, protocol activation, process measurement and packaging on other systems. No macOS or Linux build was tested.

**Decision rule.** Installation and everyday use carry 25%, viewer and accessibility 20%, responsiveness 20%, maintenance 20% and future platforms 15%. Leave incomplete criteria unscored. With no complete eligibility assessment there is no valid total or five-point winner. Preserve the comparison and avoid a production migration until the missing evidence is available.

| Area | Weight | WPF / 5 | Avalonia / 5 | Basis |
| --- | ---: | ---: | ---: | --- |
| Windows setup and daily use | 25% | | | Clean image and real associations outstanding |
| Viewer and accessibility | 20% | | | Human keyboard and assistive technology tests outstanding |
| Responsiveness and resources | 20% | 4 | 4 | Both meet the local target. Further observation is needed for retained memory after sustained use. |
| Maintenance | 20% | 4 | 3 | WPF uses the control directly. Avalonia additionally requires managed access to a Windows COM adapter and the manifest fix. |
| Future desktop platforms | 15% | | | No second platform measured |

The maintenance ratings are engineering judgments about the observed Windows implementations. Neither candidate guarantees portability of the current authentication or browser integration. If a second operating system becomes a release requirement, trial an actual browser adapter and sign-in on that platform before selecting a framework.

**Smallest next experiment.** Use two restored Windows images with and without the runtime. Install each ZIP as a standard user, verify a closed and running link, upgrade, remove and check ownership of shortcuts and schemes. Budget half a day for that pass. Allow another half day for keyboard, clipboard and screen-reader tasks in both candidates, including an unaided A/B run. Reserve a day for approved public-client and application identity trials once registrations and testers are available. These are estimates, separate from the time spent running the comparison.
