# Live investigation test record

**29 December 2026 UTC · Local development build · One authorized Dataverse environment**

The signed-in Studio owner and the delegated Dataverse account belonged to different Microsoft Entra directories. The user completed interactive Microsoft sign-in and returned to an open, verified environment. The test used the local application with its live adapter. It did not use fixture routes, change customer data or settings, grant admin consent, or inspect diagnostic bodies.

## Results

| Case | Observation | Result |
| --- | --- | --- |
| L02–L04 · Cross-directory access | Studio kept the owner identity while the active environment displayed the delegated account from the resource directory. A separate tab opened the intended organization. An authenticated search succeeded again after a client reload. | Passed |
| L06 · Time range and pagination | The 15-minute query returned an empty state. The 24-hour query returned 36 timed executions across 22 correlations with no standalone rows. Pages contained 12 and 10 groups. Four groups contained 2, 3, 4 and 9 records respectively. | Passed |
| L06 · Trace, request and correlation lookup | An exact trace log ID produced one match and nine rows of context, retaining the selected execution. Exact request and correlation searches both returned the same nine-row group. | Passed |
| L06 · Filter-independent expansion | At minimum depth 3 in asynchronous mode, nine matches spanned two groups. The larger group had eight matches. Opening it restored one depth-1 execution and retained the eight depth-3 executions. | Passed |
| L06 · Evidence views | Waterfall, operation tree and execution table agreed on nine asynchronous executions and one request. The evidence panel treated asynchronous executions as independent. The missing depth-2 link was not invented. | Passed |
| L06 · Type filter | A short class name did not match. The full native type from Context matched under the same filters. The UI specifies exact type matching. | Passed |
| L07 · Metadata policy | Trace messages, exceptions and classification were unavailable as configured. The UI reported unknown exception status. No raw diagnostic text was requested. | Passed for the default policy |
| Feature 003 · Comparison | Comparing the nine-row group with a separate single-row group produced one paired occurrence and eight absent counterparts. Returning restored the original correlation and selected execution. | Passed |
| Feature 003 · Analytics | Grouping by plug-in and operation each accounted for all 36 records. Median duration was 31 ms and P95 was 468 ms. | Passed |

## Defect fixed and retested

The short plug-in label took the last dot-separated part of the assembly-qualified type. This displayed a version suffix and assembly metadata. A new regression test reproduced the defect. The client now abbreviates only the class portion and preserves the native identity for grouping, comparison and the Context panel. The live retest verified all nine waterfall and table labels plus the inspector. The Release test suite passed 110 .NET tests and 5 client tests.

## Limits of the initial metadata run

The accessible data contained one plug-in type and one operation. No multi-request group was available. Cross-plug-in, cross-operation and multi-request expansion still need a suitable live example. Cross-directory access succeeded with separate accounts. A B2B guest, a second customer environment, permission revocation, token renewal, opt-in diagnostic text and policy changes were outside this run. The [remaining qualification matrix](../../docs/Live-Setup.md) stays open. No tenant, organization, account, trace or correlation identifiers are included in this record.

## Follow-up · Environment-specific Detail access

**29 December 2026 UTC** · After the first run, the operator authorized masked Detail access to one environment. The local server was restarted with the new policy. The owner and connector signed in separately, and the previously saved organization was rediscovered and verified. Settings displayed **Detail (masked)**. Dataverse tracing settings, data and roles were unchanged.

| Check | Result |
| --- | --- |
| Scope | The policy uses the verified resource tenant and organization. No tenant-wide grant was added. Automated tests covered other organizations, other tenants, tenant restrictions and revocation during reads. |
| Live trace messages | A new correlation contained three executions across two plug-in classes. The inspector rendered separate 22-line and 38-line masked messages. Filtering the second message and then clearing the filter restored its text. |
| Live exceptions | The Exception tab accepted the request and showed the empty or restricted state. All 66 executions in 36 correlations retrieved over the preceding 24 hours were classified. None contained a recorded exception during that run. |
| Positive exception test | In an isolated synthetic browser session, Inspect and direct tab selection both displayed the expected masked exception. Switching to Trace messages cleared the exception text. Markup rendered literally. No failure was induced in Dataverse. |
| Regression suite | All 118 .NET tests and 5 client tests passed. |

## Follow-up · Populated live exception

**29 December 2026 UTC** · The operator authorized one controlled failure. The Dataverse organization, tenant and
user matched the open Studio workspace. Dataverse reported a Developer environment with tracing already set to All.
The test used a separate, authenticated Dataverse read. Studio retained its read-only configuration.

The tester checked the registered read steps and verified that a generated lookup ID had no matching parent row.
One filtered virtual-table read returned a formatting fault in the synchronous pre-operation plug-in. The fault
occurred before the anticipated missing-record check. Only the pre-operation execution appeared in the new
correlation. The test made no business-record writes, deployments or configuration changes.

| Check | Observed result |
| --- | --- |
| Discovery | Refresh changed the 24-hour result from 69 classified executions and zero exceptions to 70 classified executions and one exception. The selected correlation matched the new Dataverse trace. |
| Details | Inspect displayed the same message returned by Dataverse, an exception summary and seven stack frames. The inline reader scrolled to both ends. Expanded and plain text views retained the message. |
| Navigation | Searching a collapsed stack revealed three matches. Advancing selected the second match and filtering reduced the eight displayed lines to three. Clearing search restored the full content after reopening the stack. |
| Field isolation | Switching to Trace messages displayed 12 lines. Switching back restored the exception with no stale trace content. |

The server supplied a platform fault and stack. The underlying source line was not confirmed. The live response
did not exercise nested exception chains. The isolated fixture remains the test for that case.

## Follow-up · Controlled retest after the tracing fix

**30 December 2026 UTC · Same development environment · Live Detail access**

The source investigation reproduced the original failure. The tracing helper passed an already composed
FetchXML string to `string.Format` with an empty argument array. The format parser interpreted the braces
around the lookup GUID as a placeholder. The updated helper formats templates only when arguments are
present, then passes the resulting text to the platform as a value in a fixed template.

The signed assembly was updated separately from Studio. A read-back confirmed the deployed bytes matched
the tested build. All three registered plug-in types retained their IDs. Studio continued to use read-only
access. The tester verified the same lookup ID was still absent and repeated the single filtered read.

| Check | Before | After |
| --- | --- | --- |
| Correlation | One pre-operation execution | Two executions with the same correlation ID and request ID, both at depth 1 |
| Pre-operation | 12 messages and a format exception before FetchXML conversion | 34 messages including the FetchXML, converted query and criteria, with no exception |
| Provider | Never reached | Five trace messages and the expected missing-record fault for the absent lookup |
| Studio | One recorded exception in pre-operation | One recorded exception in the provider. The inline and expanded readers showed the missing-record message and masked the lookup ID. |

The raw pre-operation trace preserved the braced GUID. Studio displayed the masked value inside the braces.
Neither execution contained the original formatting fault. This negative test covered the tracing fix and
the exception reader. It did not exercise a successful transaction lookup or make business-record writes.
