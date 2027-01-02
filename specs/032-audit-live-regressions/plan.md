# 032 · Implementation plan

1. Reproduce the five [acceptance cases](spec.md) against the prior renderer or the existing development evidence. Use fixtures without tenant or customer values.
2. Keep source data authoritative. Classify configuration actions at the audit boundary. Preserve the original timestamps, requested scope and real gaps. Persist only the comparison options and evidence references needed to reconstruct the selected view.
3. Make the shared UI describe the actual comparison scope. Treat withheld identifiers as unavailable for counting. Apply the privacy state to the outer desktop window and protect the handoff to and from the host.
4. Run focused tests, then the renderer, host, reader and applicable cross-host regressions. Publish a fresh local WPF build to an isolated directory. Verify its files before replacing the running process.
5. Reconnect using the saved identity. Compare the retained development history against the prior verified results, including pin/reopen, interval round-trip, field and deletion searches, and the shared transaction. Let the user control privacy transitions. Record live observations separately from offline regressions.
