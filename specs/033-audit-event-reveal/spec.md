# 033 · Reveal eligible values in Event details

[Feature index](../Audit-Explorer.md) · [Plan](plan.md) · [Delivery record](tasks.md)

Extends P62 and AT48 for all three Windows desktop hosts. During a private review a user can reveal the permitted original before and after values together for the selected event. This is a temporary display action. Dataverse access stays read-only.

| Case | Acceptance |
| --- | --- |
| AE33-01 | With at least one eligible masked change, Event details offers **Reveal all** and the existing single-field option. A successful action shows eligible originals in that inspector and provides **Mask now**. |
| AE33-02 | The host derives the eligible set from the selected event. Reject a different event, expired search, supplied field list or approval flag. Never, Privacy mode, service-only processing, denied access, explicit masking, secured fields and missing metadata cannot be overridden. Unknown and truncated values remain unavailable. |
| AE33-03 | Confirm each field respects its individual native prompts. Session mode uses one event confirmation. Cancellation leaves no partial disclosure. Recheck access before returning values. |
| AE33-04 | Originals stay out of cached evidence, search results, saved references and reports. Mask now and Privacy mode invalidate pending disclosure. Switching to another event must not carry originals forward. |
| AE33-05 | Verify the Windows hosts with existing development data and the previous five regression cases. Separate live, user-confirmed and automated evidence. Do not capture or publish original values. |
