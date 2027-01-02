# 016 · Independent access

[Feature index](../Audit-Explorer.md) · [Design](plan.md) · [Tasks](tasks.md)

Phase 1 · P59 · Prerequisites — Start here

## Required behavior

- **Independent tool access.** Verify the environment and identity once. Enable each permitted feature separately, including audit summaries for people who cannot read full audit details or plug-in traces.

## AT45 · Acceptance

An audit-only Microsoft user can open Audit Explorer when the trace probe returns 403. A trace-only user keeps Trace Explorer. A caller or organization mismatch closes the affected workspace.

Identity and host contract tests, plus `Studio.Dataverse.Tests`. Preserve saved environments, all authentication choices and cross-tenant switching.

Read-only Dataverse access is mandatory. Keep existing trace-only, identity and packaging contracts unless explicitly extended. A fixture result cannot qualify a live deployment.
