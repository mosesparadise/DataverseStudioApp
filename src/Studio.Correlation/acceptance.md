# Live correlation domain

This increment covers T01–T02 of [Feature 001](../../specs/001-correlation-investigation/spec.md). The caller supplies
metadata from one verified organization and account. Tenant validation, grants, continuation, conflict re-read and
selected-row authorization stay at the adapter and host boundaries. The engine has no transport, credentials, UI,
fixture loader or diagnostic text.

| Order | Scenario      | Executable check                                                                                                                                                                                                           |
|-------|---------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| 1     | F01, F02      | Deserialize the shared test-only pricing fixture. Expect four executions, three requests, two strict inferred links with precise synthetic timing, a 270 ms window and 262 ms union. Verify disabled inference by default. |
| 2     | F03, F06      | Deliver overlap in both orders. Withdraw the provisional inference and preserve both candidate IDs. Never select a candidate after budget exhaustion. Quarantine conflicting deliveries and reject mixed investigations.   |
| 3     | F04, F05      | Keep background work independent. Preserve a sparse duration, missing time, restricted classification and unknown mode. Test zero-length markers, tied endpoints, imprecise times, overflow and pagination.                |
| 4     | F06, F07, F11 | Verify stable sort, per-row missing-request groups, singleton boundaries, identical rows in independent snapshots and duration statistics.                                                                                 |

Run `dotnet test tests/Studio.Correlation.Tests` from the repository root. The synthetic zero-bound policy is explicit
in tests. Real data defaults to no inferred callers until a timing error bound is qualified. The public release still
requires integrated browser, authorization and two-tenant qualification.
