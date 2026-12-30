# Live Web API adapter

This slice implements the read boundary in sections 2–4 of the [technical design](../../docs/Technical-Design.md). The
host acquires a delegated or application token for each audience, binds an environment to an owner, enforces field grants and snapshot
membership, and handles display masking. The adapter issues GET requests only.

1. Given discovery results across tenants, list only enabled commercial environments in the selected resource tenant.
   Validate the paired resource and API origins before attaching a token. Block redirects and nonpublic destinations.
2. Given a selected environment, require matching WhoAmI and a trace access probe. Empty accessible trace tables
   succeed. Optional capture reads can be unavailable. Reject changes of organization or user.
3. Given an exact request ID or a positive creation window up to 24 hours, query only metadata with typed, encoded
   predicates and stable ordering. Reject invalid input before any network call.
4. Given a selected trace, pin the verified row and load its correlation across operations without retaining search
   filters. Rows without correlation stay singletons. Reject conflicting scope, quarantine malformed IDs, and resolve
   conflicting duplicates.
5. Follow opaque pagination links only on the same API origin and resource. Stop on loops, unsafe links or budgets.
   Report bounded samples honestly.
6. Classify exception presence in batches of up to 25 known rows, inspecting at most 200 per scan. Read one approved
   detail field on demand. Verify ownership identifiers before using any value. Bound response sizes and avoid splitting
   Unicode when clipping.
7. Return safe errors, preserve cancellation, honor throttling and bound transient retries. Test with a scripted HTTP
   handler without credentials or network calls.
8. Provide bounded, best-effort display masking for credentials, common personal identifiers and control characters.
   Return no original text on masking timeout or excessive input. The host must explicitly authorize every detail
   read and call the masker before display.
9. For [application access](../../specs/005-application-access/spec.md), validate a commercial resource origin
   before acquiring a token. Derive the paired API host and compare the tenant, organization, environment,
   service endpoints and effective user with the [current organization response](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/web-api-functions-actions-sample#section-4-unbound-function-retrievecurrentorganization)
   and WhoAmI. Resolve identity without discovery or trace access. The host must check policy before the separate
   trace probe and confirm the effective user again before activation.
10. For administration, verify the active delegated caller again. Require the enabled human user to have the
    [System Administrator role template](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/security-roles)
    through direct or team membership. Fail closed on conflicting identity evidence.

ApplicationAccessTests exercises these cases using local HTTP responses, including a default environment
with separate URL and unique names. External verification remains tracked in the [live validation matrix](../../specs/005-application-access/live-validation.md).
