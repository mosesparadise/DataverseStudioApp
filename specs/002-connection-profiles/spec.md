# Feature 002. Environments and cross-tenant access

**Application extension.** [Feature 005](../005-application-access/spec.md) preserves the one-card model. C10 and discovery checks govern Microsoft connections. Authenticated application setup uses SP02–SP04 and a separate server verification path.

**Dataverse Studio, shared application shell**  
Required for the first live pilot and release 1.0. [Feature 001](../001-correlation-investigation/spec.md) uses the verified environment and account in the current tab.

[Product requirements](../../docs/Product-Requirements.md) · [Technical design](../../docs/Technical-Design.md) · [Dataverse Studio v4](../../Dataverse-Studio-v4.html) · [Feature 003 · Investigation workspace](../003-investigation-workspace/spec.md)

## 1. Outcome and launch scope

As a consultant, I can open a customer environment, see who I am working as and switch accounts without setting up a separate credential record. I can investigate two customers or use different accounts in two tabs without one changing the other.

**One user-managed item.** The owner saves an environment once. Its unique key consists of the Studio owner, cloud, resource tenant ID and verified Dataverse organization ID. A different account for the same environment uses the same card. Never ask users to create, name or maintain separate authentication and connection profiles.

**Cross-tenant from day one.** One public deployment accepts organizational accounts in the commercial cloud. Members of independent Microsoft Entra directories and eligible, already invited B2B guests can use the same service. No publisher invitation, customer-specific build or manually seeded customer list is required. Exclude personal-only accounts, access available solely through delegated administration, cross-cloud access and unattended access. Studio never invites users or changes Dataverse roles.

**Release contract.** P01, P02, P20, P24 and P25 through P45 and P51 apply together. The prototype governs visual hierarchy, navigation and interactions. The live checks, accessibility requirements and data policies in this specification govern behavior where the offline example simulates or omits it.

## 2. Interface contract

Use the [v4 prototype](../../Dataverse-Studio-v4.html) as the visual baseline. Preserve its dark sidebar, compact header, teal primary actions and selected states, light and dark themes, and uncluttered environment cards. Use text and icons to identify status. Keep **Environments** in the Workspace navigation and available from the header selector on every tool page.

| Surface | Required behavior |
| --- | --- |
| First visit | Start in Environments with **Add environment** and brief sign-in guidance. No sample environments or assumed production access in the live application. |
| Header and sidebar | Show the active customer and environment consistently. Keep distinct adjacent Environment and Account controls, guest access where known and a textual PROD or Unknown marker. Expose verified tenant ID, organization ID and URL in target details. Distinguish the Studio owner from the active Dataverse account. |
| Environment selector | List favorite entries first. List saved targets with customer, environment and account context. Include **Add environment** and **Manage environments**. Both lead to the same workflow as the sidebar. Pending choices leave the current header unchanged. |
| Environment card | Show verified label, classification, URL, customer and account with member or guest status where known. Distinguish current tab, last selected and unavailable identities. Provide Explore, Accounts, Test, Edit, favorite and Forget actions. Prompt to reconnect on expiry. Only show permitted observations. |
| Search and filtering | Match private alias, discovery label, URL, account hint or tenant. Combine search with the tenant filter. A duplicate alias must never replace a customer or hide the verified URL. Support a clearable empty-result state. |
| Accounts | The header account switcher and **Accounts** on a card use the same scoped dialog. Show verified or last-known identities under this target only. Include a new sign-in action. Explain the impact before Sign out or Forget account. |
| Test and Activity log | The Test result distinguishes target, account, metadata, trace-body access and capture status. Activity log displays recent workspace actions and check outcomes for the current Studio owner. Separate it from the service audit trail and never include trace text. |
| Account choice and review | Use Microsoft account selection for the chosen customer. Summarize the verified identity, customer, organization, risk and access result. Provide **Choose another account** and **Cancel**. Show **Open environment** only when checks pass. Confirm production and unclassified targets explicitly. |
| Trace Explorer | After opening, show the environment in the shared shell with scoped metrics, search and correlation groups. **Inspect** reveals the selected exception and focuses the inspector as specified in Feature 001. |
| Narrow screens and keyboard | Collapse navigation into the menu and stack cards. Preserve readable account and risk context. Support keyboard selection, visible focus, dialog focus containment, Escape to cancel and focus return. Announce verification, refusal and success. Preserve essential actions at 320 CSS pixels and 200% zoom. |

**Walkthrough.** In the offline example, open **Environments** from Contoso Production. Compare Contoso Sandbox and Fabrikam Development. Choose **Add environment**, select Northwind Sandbox, then try Sam Davis. The denied result leaves Contoso active. Choose Alex Morgan, an existing guest, and open Northwind. On the Fabrikam card use **Accounts** to choose Riley Lee, a member. The header and sidebar agree on Fabrikam. Return to Contoso and select Support analyst to verify the metadata-only state. Compare the capabilities reported by Test with the allowed inspector tabs and actions.

The demo has a fixed catalog of eight environments across four simulated tenants. Seven cards are saved initially. Northwind Sandbox is available to add. When storage is available, browser-local preferences and saved cards can survive reload and the active selection belongs to the tab. Clearing demo data restores the initial workspace. An imported configuration can create an inactive demo card. Only successful verification and Open can create a hosted saved environment. Local storage, synthetic activity, friendly identifiers and access previews do not define the hosted security boundary.

## 3. Live workflow and state

### Add and open

1. Select **Add environment**. Choose a known customer directory or enter a customer tenant GUID. Treat the GUID as routing input. Show what access Studio needs and why.
2. Sign in with Microsoft in that resource tenant as a member or existing guest. Validate the selected directory and account without replacing the Studio owner. Handle any consent or multifactor challenge for that exact context.
3. Discover eligible environments for this account in this directory. Show matching enabled instances with trusted endpoints. Distinguish colliding names by verified customer, URL and organization. A pasted URL can filter trusted results only.
4. Select an environment. Studio automatically validates the target and identity, verifies the organization and Dataverse user through `WhoAmI`, then performs a minimal trace metadata read. A successful empty collection passes. No trace content appears during verification.
5. Review the result and choose **Open environment**. Require a one-use confirmation naming the account, tenant, classification and organization for Production or Unknown. Revalidate the exact target, account, access and current tab generation at open. Expired or changed results require fresh verification.
6. On success, save or update one environment and replace only this tab's active context. Open Trace Explorer. An unsuccessful or cancelled attempt leaves any still-authorized investigation and previous account hint intact. A failed attempt creates no saved entry.

**Explore** or a header selection on a saved environment starts the same checks. Use its verified identity hint when possible. Prompt for sign-in when needed. The user's open action is sufficient for a known, permitted nonproduction target when no further interaction is required. Optional **Test** is available for troubleshooting. It never replaces automatic verification or grants permission to Open.

### Manage an existing workspace

1. **Edit** changes the owner's display alias or favorite status. Preserve the target key, actual label, URL, classification and current account. Editing a favorite cannot invalidate another tab or switch identity.
2. **Test** verifies the intended target and account without committing a switch. Report the observation time and separate success, denial, unknown and unavailable states. A successful empty metadata probe establishes read access. It cannot prove diagnostic text availability. Do not probe bodies as a side effect. Confirmed revocation still invalidates affected sessions.
3. **Export environment configuration** displays the exact fields to be shared. The v4 format includes kind, schema version, label, HTTPS environment origin and tenant ID only. Exclude credentials, principal identifiers, policies, preferred account, access state, notes, queries and trace data. This is separate from trace export. Warn that names and hostnames can identify the customer.
4. **Import environment** validates a bounded configuration file, checks its schema and presents the proposed target. A tenant mismatch or unsafe origin blocks use. Treat the URL as a filter on trusted discovery. Never forward credentials to it. Use the standard identity, discovery and confirmation path before activating anything. Reimport converges on one verified card.
5. **Activity log** shows a bounded owner-private history of workspace actions. The offline example keeps the latest 50 with time, sample target, sample identity where relevant, action and result. Clearing it leaves cards, investigations and separate security audit records unchanged. Do not display diagnostic history or text from other principals.

### Account and tab boundaries

- **Remembered environment.** Keep private target metadata and minimal hints for previously verified accounts inside the environment. Identify the last successful selection. Treat the hint as a convenience only. Never persist credentials or trace content in the entry. Repeated adds and concurrent opens of one verified target converge on a single card.
- **Active tab.** Bind a verified tenant-local principal, Dataverse user, capabilities and workspace generation to one tab. Derive requests and visible active labels from that binding. A newer saved hint cannot silently change an open tab's account.
- **Switch account.** Keep the target fixed and let the user explicitly select a different identity in its directory. Repeat discovery and verification before committing. Update the hint after success. Existing tabs continue under their verified accounts.
- **Reconnect.** Require the same tenant-local principal and target for the interrupted session. A different identity requires **Switch account**. A matching email, display label or home account cannot establish identity.
- **Commit.** Reject stale or replayed completions. On success cancel old requests and clear old search, rows, details, cursors, watches, drafts, reports, comparison pairs, event detail, view defaults, saved-item badges and pending exports in this tab. Reject late responses on both client and server. A failed attempt cannot restore an independently revoked session.

### Consent, recovery and removal

| Event | Required outcome |
| --- | --- |
| First-use approval required | Distinguish approval for Studio sign-in from the Dataverse connector in the customer tenant. Provide administrator instructions even before an owner session exists. Support user consent where permitted. |
| Approval pending, refused or reported | Preserve unrelated work. Offer retry, cancel or administrator guidance. An administrator may use another device. The callback grants no access and never signs in the requester. Require the original user to retry and pass all checks. |
| No eligible environments or access denied | Distinguish empty discovery, blocked sign-in, target mismatch, trace denial and temporary service failure when known. Offer safe recovery without assuming a cause or picking a fallback identity. |
| Grant loss or challenge | On detected loss, stop affected reads and downloads across tabs, clear protected output and invalidate affected handles. Reauthenticate the exact account where appropriate. A single denied account cannot disable another customer's workspace. |
| Shared investigation | Resolve the exact versioned target against the recipient's own saved environments. Unknown, retired and unmatched references offer the same generic setup path. Reverify the recipient's access and perform a fresh read. No sender identity or name-based fallback. |
| Disconnect this tab | End its active context and clear protected results. Leave the saved environment and other authorized tabs intact. |
| Sign out of account or Forget account | Explain which owner, account and target will be affected. End only those active bindings. Sign-out retains a hint and requires a new sign-in. Forget removes its hint and private view references. Show Choose account when there is no active identity. Never auto-select a different principal. |
| Forget environment or customer | List affected environments and active workspaces. Require explicit confirmation, then invalidate this owner's affected sessions and tabs, delete the selected entries, personal hints and dependent views and release cached credentials when no longer referenced. No manual dependency removal. Preserve unrelated work, other owners and upstream grants. Explain how administrators revoke consent separately. |
| Studio sign-out | End all tabs, pending challenges and token partitions in the Studio session. Saved environment metadata remains private across sign-ins until forgotten or expired under retention policy. |

## 4. Acceptance examples

Run the walkthrough for visual comparison. Use automated tests for the state transitions and authorized live tenants for identity, consent and Dataverse verification.

| Scenario | Given and when | Then |
| --- | --- | --- |
| C01. Reuse a target | Alex opens Contoso Production and Sandbox, then re-adds Sandbox and switches it to Riley. Sign in to Studio again. | Exactly two private cards remain. Sandbox suggests Riley and must reverify access. The owner is unchanged. P25, P26, AT13. |
| C02. Preserve an investigation | While investigating Fabrikam, try a restricted account in Contoso Production. Then cancel an authorized production confirmation. | No trace data is shown for the candidate. Both attempts preserve Fabrikam. A previous confirmation cannot be reused. P27, P28, AT14. |
| C03. Isolate tabs | Open Fabrikam as Alex in two tabs. In tab B switch to Riley while an old request is in flight. | Tab A stays with Alex. Tab B shows Riley and discards prior output. A single saved card remains. P02, P26, P28, AT15. |
| C04. Reconnect exactly | Reconnect Alex but return Riley, the wrong issuer or an unexpected organization. | Reject the mismatch before trace access. Offer explicit account switching or rediscovery. Do not rewrite the remembered identity. P30, AT16. |
| C05. Disconnect and forget | Disconnect a tab. Attempt to forget a target open elsewhere, cancel, then explicitly confirm. | Disconnect preserves the card. Cancellation changes nothing. Confirmation ends affected work before removal. Other environments survive. P29, AT17. |
| C06. Reopen and sign out | A second owner follows a link, encounters expiry, reconnects and signs out with two tabs open. | Only the recipient's verified access can reopen the target. All session tabs lose access on sign-out. P20, P30, AT18. |
| C07. Onboard independently | A and B have no publisher setup. B requires approval for Studio sign-in. | Both can use one deployment after any required approval. No publisher invitation or automatic customer administrator rights. P31, AT19. |
| C08. Use a guest | Alex is a Contoso member and a Fabrikam guest with one email. Try the Contoso tenant identity for Fabrikam, then the correct guest. | Reject the wrong tenant. Only the verified Fabrikam principal can discover its targets. Studio ownership stays fixed. P32, AT20. |
| C09. Obtain customer approval | A permits user consent. B requires connector approval. Decline, then approve from another device. Replay or alter the callback. | Invalid responses fail. A valid callback still requires the intended user's fresh sign-in and verification. A remains usable. P33, AT21. |
| C10. Discover safely | Return identical names, a disabled instance, a foreign tenant, an unsupported hostname or no eligible instances. Paste a URL. | Only eligible verified targets can be selected. No token reaches an untrusted origin. Explain discovery limits. P34, AT22. |
| C11. Verify privileges | After consent, block a guest, deny Sam's trace read, change the expected organization, then return a successful empty collection. | Only the final read passes. Open rechecks access. Unknown classification requires explicit confirmation. P35, AT22. |
| C12. Race customers | Use the separate [Northwind and Fabrikam Sales Test fixture](../../examples/tenant-cases.json) with matching identifiers. Switch while a detail, report or export is pending. Reuse an old cursor and try opening a link under a same-named target. | No leaked results, counts or downloads. A link works only with an exact authorized match. P20, P36, AT23, AT24. |
| C13. Withdraw and forget | Challenge an account in B, deny renewal, then withdraw B's connector grant. Forget B and sign out. | Clear affected work on detection. A remains usable until sign-out. Forgetting B leaves unrelated users and upstream grants unchanged. P37, AT25. |
| C14. Review public trust | Have a customer administrator compare both app identities, consent screens, processing terms and support instructions, then remove the connector grant. | Instructions identify the correct app. Record denial and observed delay without secrets or diagnostic content. P38, Q07, AT26. |
| C15. Find the exact target | Two cards share an alias. Filter by customer, account and partial URL. Favorite one and reload. | Only the intended card is favored. Verified host, risk and organization disambiguate the targets. No discovery or trace requests while filtering. P42, AT29. |
| C16. Change an identity | From the header verify Support analyst for a production environment. Cancel once, then accept. Repeat from Accounts on the card. | One card remains. The visible account is the tab's verified principal. No prior private notes, names, comparison details or snippets remain. The other tab is unchanged. P43, P51, AT29, AT32. |
| C17. Test capabilities | Run Test for a permitted empty environment, metadata-only identity, denied account and inaccessible capture setting. | Show each capability independently. No diagnostic payload or Open receipt, committed identity change or automatic elevation. P44, AT30. |
| C18. Exchange configuration | Export configuration, inspect its keys and import it back. Supply a tenant mismatch, arbitrary host, unknown schema, injected token and alias collision. | No identity or grant is accepted. Unsafe target or schema is rejected. Legal candidates still require review, trusted discovery and fresh account checks. P45, AT31. |
| C19. Review activity | Open, test, edit and switch a sample target. Generate 51 environment actions and clear the local log. | At most 50 recent entries for the demo owner. No search values, trace content or stored credentials. Clearing leaves the target and investigation intact. P45, AT31. |
| C20. Remove one account | With two identities on the same card, sign out of one, reconnect, then confirm Forget account. | Existing unrelated workspaces remain intact. The affected sessions lose access with no automatic substitution. Forget removes that account's hint and scoped view references. Studio sign-out still affects the whole session. P43, P51, AT30, AT32. |

## 5. Implementation tasks and controls

| Work item | Prerequisite | Evidence required |
| --- | --- | --- |
| T01. Define the environment key and per-tab context | Shared contract with Feature 001 | C01, C03, C04, C12 and F07 test ownership, deduplication, tenant collisions and late responses. |
| T02. Configure owner sign-in and tenant-specific connector authorization | T01 | C07–C09 cover consent, issuer and audience checks, guest identity, callback replay and account substitution. |
| T03. Build discovery, automatic verification and atomic open | T02 | C01–C04, C10 and C11 pass against controlled responses and authorized tenants. Verify trusted request origins and read-only Dataverse calls. |
| T04. Implement the adjacent header controls, cards, dialogs and inspector handoff | T03 and the UI baseline | P39, P40 and AT27 cover the walkthrough, scoped Trace Explorer and visible exception details. P41, Q04 and AT28 cover keyboard and narrow-screen journeys. C15–C17 cover search, risk labels, switching and diagnostics. |
| T05. Implement cleanup, links and customer removal | T03 and T04 | C05, C06, C12, C13, C16 and C20 verify cancellation, cross-tab cleanup, reauthorization and independent owners. |
| T06. Deliver configuration exchange and recent activity | T03–T05 and reviewed policy | C18 and C19 cover the allowlist, tenant mismatch, no automatic sign-in, scoped activity and deletion. Verify conditional feature disablement separately. |
| T07. Qualify the hosted release | T01–T06 and published customer guidance | C14 and Q07 have reviewed evidence. Report live checks, synthetic tests and unrun cases separately. |

## 6. Completion evidence

- Compare the shell, cards, account selection, refusal and production confirmation to the preview in both themes. At 1366 × 768, selecting **Inspect** must reveal the relevant detail without a manual search. Complete the same journey by keyboard and at the narrow widths in Q04.
- Run C01–C20 and the Feature 001 and 003 integration tests. Include duplicate adds, delayed and replayed callbacks, version conflicts, denied access, disconnect, sign-out and owner isolation. No sign-in secrets or diagnostic text may appear in saved environment metadata, logs or links.
- Before the first live pilot and public release, qualify the same build in at least two independently administered test tenants. Exercise a member of each, a guest from A in B, admin-required consent, refusal, successful recovery and grant withdrawal. Record build, scenario, expected and observed outcomes, test aliases and reviewer. Mandatory failures or missing live evidence block release. The offline preview alone cannot qualify authentication.
