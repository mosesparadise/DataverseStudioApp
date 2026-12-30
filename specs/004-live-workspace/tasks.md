# Delivery record

Each item maps to the [slice acceptance criteria](spec.md). The upstream [product](../../docs/Product-Requirements.md) and [technical design](../../docs/Technical-Design.md) retain the wider public release scope.

| State | Acceptance | Evidence |
| --- | --- | --- |
| Implemented | L01 | [HTTP boundary tests](../../tests/Studio.Web.Tests/BoundaryTests.cs) cover setup, anonymous, host, tab, CSRF and cross-site behavior. |
| Implemented locally | L02 | [Registration script](../../scripts/Register-Development.ps1), [signed callback tests](../../tests/Studio.Web.Tests/SignInTests.cs) and [isolated sessions](../../tests/Studio.Web.Tests/SessionTests.cs) exercise the two schemes, PKCE, nonce, owner, tenant, replay and expiry. Real owner challenge reached Microsoft's sign-in page. |
| Implemented with test transports | L03–L05 | [Reader tests](../../tests/Studio.Dataverse.Tests) and [investigation tests](../../tests/Studio.Web.Tests/InvestigationTests.cs) cover discovery, verification, confirmation, scope isolation, cancellation, access changes and sensitive detail policy. |
| Implemented with test data | L06–L08 | [Correlation tests](../../tests/Studio.Correlation.Tests), [client checks](../../src/Studio.Client/acceptance.md) and host tests exercise native evidence, timing, bounded expansion, masking, permission failures, mobile and desktop views. |
| Verified locally | L09 | Clean Release build, client build, tests and publish. Reviewed release assets under `wwwroot` for separation from prototype and fixtures. |
| Partially verified | Live qualification | [One live cross-directory investigation](live-validation.md) passed for metadata, correlation expansion, depth filters, evidence, comparison and analytics. The remaining [member and guest matrix](../../docs/Live-Setup.md) includes guest access, renewal, revocation and live multi-operation examples. |
| Open | Public distribution | Verify both publishers, move signing keys to production storage, implement shared state and revocation, qualify privacy controls, consent and admin flows, accessibility, scale and remaining Feature 001–003 gates. |

The local sign-in and integration tests run with ephemeral test certificates and controlled HTTP responses. The registration script and local HTTPS launch are separate from the automated tests.
