# 006 · Windows desktop host comparison

> Historical comparison. [Feature 007](../007-live-desktop/spec.md) supersedes this trial. Current builds have no sample workspaces or enterprise simulation.

[Design](plan.md) · [Delivery checklist](tasks.md) · [Evidence](results.md) · [Operator guide](../../desktop/README.md)

An investigator must be able to open the same customer trace, identify the failing execution, review its details and return to another customer without losing their place. Compare WPF with WebView2 and Avalonia 12 with NativeWebView using one React build, one .NET 10 engine, identical input and the same Windows PC. The decision is limited to the host. The web app remains available. No production migration or CRM deployment.

## Acceptance contract

| ID | Exercise in both candidates | Required evidence |
| --- | --- | --- |
| D01 | Install a Windows x64 Release build, launch, upgrade, restart, remove. | No SDK, CRM import, web server or developer HTTPS certificate required. Record prerequisites, runtime path, prompts, sizes and preservation of test settings. Test a missing runtime on a separate clean image. |
| D02 | Open fault, overlap, async and sparse cases. | Pricing selects C. Four executions in three requests reach depth 3. Window 270 ms, coverage 262 ms, gap 8 ms. Keep uncertainty and missing durations. |
| D03 | Use 40 ledger rows and eight groups, 68 exception lines, 55 frames and 100 trace lines. | Both Pipeline.ExecuteStage matches, expansion, wrapping, filtering, scrolling, keyboard, focus, copy, light and dark themes, narrow layout and 200% zoom. |
| D04 | Same Sales Test name and trace IDs across Northwind and Fabrikam. Interrupt a read, switch, revoke, expire and sign out. | No cross-target data. Old results cannot restore a cleared view. Only permitted accounts see detail. |
| D05 | Open standalone and managed links cold and warm, retire one, interrupt service, test an unknown target. | Exactly one review, exact target and selected execution, fresh access. Never silently choose another account, target or connection method. No credential or text in a link. |
| D06 | Broker and browser sign-in, cancel, application secret, PFX and installed certificate, Remember off/on, reconnect and forget. | No credentials or tokens in viewer, URLs or logs. Test Windows prompt ownership. Mark simulations and missing live evidence explicitly. |
| D07 | Accept an invitation, apply IT policy and require assigned applications. | IT wins. Block direct, saved and active application paths on the linked installation. No impact on unrelated workspaces. |

## Selection

Stop on unresolved target, access, secret, correlation, core keyboard or packaged startup failures. Fix shared defects once. A demonstrated failure differs from missing evidence. Score eligible builds 0–5 using 25% installation and daily use, 20% viewer and accessibility, 20% responsiveness and resources, 20% maintenance, 15% future platforms. 5 means no material workaround, 3 meets the criterion with extra work, 1 needs a major change, 0 is a demonstrated failure. Leave untested areas blank. A complete five-point lead determines the recommendation. Rerun close results and prefer a simpler Windows host only with evidence. No winner from incomplete totals. Missing packaging or live checks mean provisional results.

## Boundaries

Only synthetic or authorized read-only development environment checks. No directory changes, credential creation in Entra, customer provisioning, trace injection, production enterprise service, public signing or publication. Use fixtures for enterprise, isolation and timings. Record live results separately. No customer IDs, raw trace text or credentials in evidence. Future web and CRM companion work stay separate.
