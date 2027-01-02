# Audit Explorer preview

Use Audit Explorer to answer three questions about a Dataverse record. What changed, who made each change, and which other events have supporting evidence? The same workspace runs in WPF, Avalonia and Electron on Windows. All Dataverse operations are reads. Audit investigations do not require installing a solution in the environment.

[Verification and build](Audit-Verification.md) · [Delivery status](../specs/Audit-Explorer.md) · [Optional central administration](Audit-Administration.md)

## Run a local evaluation

1. Close any running instance of the host you intend to test. Unzip the corresponding Windows package into its own folder. For a source checkout, use the [packaging commands](Audit-Verification.md#package-the-three-desktop-hosts).
2. In PowerShell, change to the extracted `app` directory and run the command for **one** host. The flag is local to this process and its children.

```powershell
$env:DATAVERSE_STUDIO_AUDIT = '1'
./Studio.Wpf.exe
# Other choices are ./Studio.Avalonia.exe and ./Studio.Electron.exe
```

3. Use **Add environment** to sign in or choose a saved authorized environment. Confirm the tenant, host and identity before searching. For an initial test, use an existing nonproduction record with known audit history and no personal data. Keep secrets, sign-in codes and report contents out of chat and source control.
4. Choose **Audit Explorer**. If the account has audit access only, Studio can open it directly. Trace text settings do not grant audit access. Dataverse decides whether the caller can read audit summaries, details, metadata and current records. A denial may leave only part of the investigation available.
5. Exit the app and run `Remove-Item Env:DATAVERSE_STUDIO_AUDIT` in that shell to return to the default on the next launch. This does not delete investigations or change Dataverse settings.

## Investigate a change

Start with **One record**. Paste a model-driven record URL from the connected environment, supply a logical table name and record GUID, or search a readable primary name by prefix. Studio parses links locally. Results from name search hide record labels. Verify the GUID before choosing a hit. A URL from another organization is rejected.

Use **All records** to narrow by table, user, operation or changed field. The default limits are 24 hours across all tables, seven days with a table or actor and 30 days for a record. A managed policy can lower them. Times are UTC. The start is included and the end excluded. The app processes pages of 100 summaries by default, checks up to ten pending field details per batch and pauses for review on large results. Search by permitted value uses a case-insensitive exact match on the serialized value. Masked values never match.

Use **Deleted records** to look for retained deletion events. With a field filter, Studio also checks earlier changes for the same record in the selected dates. The actor filter applies to the deletion. Supporting events can appear beside deletions. A creation, another deletion or ambiguous order can interrupt attribution. A missing current record by itself cannot establish deletion.

| View | How to read it |
| --- | --- |
| Timeline | Review events, caller aliases, UTC timestamps, operations and changed fields. Select an event for its inspector. An unavailable detail can coexist with a valid summary. |
| Transactions | Expand a recorded transaction across permitted records in the selected dates. Only a shared nonempty transaction ID forms a group. A suggestion in Trace Explorer is based on the table, operation and a two-minute window on either side. It cannot prove causation. |
| Snapshot Compare | Select before or after two events, two times, or a historical point and a fresh current read. Inspect each field's evidence state. **Recorded only** suppresses historical inferences. A missing side, ambiguous tie, masked or truncated value cannot prove a change. |
| Field Lifecycle | Follow one field, inspect a source event and pin it. An interval without recorded changes describes available evidence. It cannot rule out an unrecorded edit. |
| Related Records | Inspect named historical relationships returned by Dataverse. Open a permitted record and return to the prior search. General current relationship traversal remains pending. |
| Summary | Pin up to 20 events, explicitly pin a comparison, keep private notes and save a local investigation. Open a saved case to recheck the source. Use **Review saved search** to rerun the stored scope. Value search text is deliberately omitted. |

**Repeating a search.** Review saved search keeps UTC seconds and fractions, including the unchanged endpoint when you edit just one date. **Table auditing changed (102)** records a settings change. It stays in the timeline and is excluded from record-field scans.

**Reading comparison counts.** Pin the comparison after choosing **Recorded only** and **Changed only**. The first number counts visible fields. The second counts the fields evaluated from the available evidence. **Loaded history** can show 1 of 29 fields. **Rechecked pins** may show 1 of 2 after reopening because only the pinned events were reloaded. Rerun the saved search for the wider history. Cases saved before this update open with Changed only off.

**Coverage matters.** A completed search covers the selected dates and filters. It cannot establish that auditing was always enabled or that all older history was retained. Paused, cancelled, denied or partial reads require follow-up. A current table setting only describes the present. A large comparison checks up to 20 additional events per request. Repeat to load more, or narrow the search.

## Control disclosure

**Masking** accepts up to 32 entries per list in `table.field` form. Hidden fields win. A reviewed field still passes type and sensitivity checks. Missing metadata, secured fields, personal names and unreviewed text are protected by default. Personal settings are scoped to the verified identity and environment. In a managed environment you can add stricter masking.

### Reveal values for one event

1. Stop screen sharing. Open **Masking** and review the **Reveal policy** for the connected account and environment. The default is **Never reveal**. Changes to masking settings clear the current investigation. Save any work first.
2. Select an event in **Timeline**. In **Event details**, use **Reveal** for a single eligible field or **Reveal all** for the eligible before and after values in that event.
3. Review the native confirmation. **Confirm each field** asks separately for each field. **Allow approved session access** asks once for the event when using Reveal all. Cancelling leaves the group masked. The event action does not approve other events.
4. Select **Mask now** before returning to shared work. **Privacy mode** removes original values, identifiers, notes and case controls and cancels pending disclosures.

Reveal all respects explicit masking rules, field access and centrally managed policy. Unknown, truncated, secured and service-masked values stay protected. Original values are temporary and stay out of search, comparisons, local evidence and reports.

**Sharing your screen.** Privacy mode also hides account and environment labels throughout the Studio window. Transaction groups still show event counts and say **Record count hidden**. Table names, field names, actions and times remain visible. Check the banner before sharing. Exit Privacy mode to switch tools or environments.

**Save** protects references, preferences and notes using Windows current-user protection under the app's shared local audit directory. Optional snapshots preserve field names only. Local notes expire after 30 days and snapshots after seven by default. Expiry is checked on use. References remain until deletion. Access to saved material depends on the current identity and policy. Treat typed notes, case names and downloaded files as potentially sensitive.

**Preview** supports PDF, Excel, JSON and CSV. Standard reports use aliases and elapsed time. Internal technical reports add identifiers and precise timestamps. Both exclude original field values and private notes. Studio rechecks source access when saving and uses a native file picker. Manage downloaded files separately because deleting a case cannot recall them.

## Managed desktop configuration

An administrator first configures the [service and portal](Audit-Administration.md). The desktop reads the 64-bit machine registry key `HKLM\SOFTWARE\DataverseStudio\Audit\<tenant-guid>\<organization-guid>` using GUIDs with hyphens. Use an IT-managed deployment and protect write access to this key. Do not put secrets in any of these string values.

| REG_SZ | Purpose |
| --- | --- |
| `Origin` | Approved public HTTPS service origin on port 443 with no path, query or credentials |
| `ApiClientId` | Audit API registration that exposes the delegated Audit.Access scope |
| `DesktopClientId` | Approved public client with a localhost browser redirect |
| `AssignedClientId` | Optional assigned application held by the service. Omit for delegated access. |
| `InvitationId` | Optional recipient-bound invitation. Remove it after redemption. |

Use a Microsoft connection to the target environment. The managed API requests a separate Microsoft sign-in in the resource tenant. Direct Microsoft reads require matching Dataverse callers. Assigned applications always use the service. Locally supplied app credentials cannot be transferred. Invalid configurations and failed policy checks block the affected managed work. An optional grace period can retain a reduced, read-only summary for up to five minutes after the last successful policy check. An unenrolled computer has no automatic knowledge of a web policy. Enrolment must cover every intended client.

**Evaluation limits.** The service-only path currently requires record IDs or a scoped search. Name lookup, trace suggestions and original-value reveal remain unavailable on that path. Direct personal service principals use standalone settings. Managed invitations currently require machine configuration. Live qualification across two tenants, operational load, disaster recovery and signed public release are outstanding. See the [release record](../specs/031-audit-release-readiness/live-validation.md).
