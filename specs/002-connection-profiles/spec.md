# Feature 002. Environments and cross-tenant access

**Dataverse Studio, shared application shell**  
Required for the first live pilot and release 1.0. [Feature 001](../001-correlation-investigation/spec.md) uses the verified environment and account in the current tab.

[Product requirements](../../docs/Product-Requirements.md) · [Technical design](../../docs/Technical-Design.md) · [UI baseline and interactive walkthrough](../../examples/Studio-Environment-Preview.html)

## 1. Outcome and launch scope

As a consultant, I can open a customer environment, see who I am working as and switch accounts without setting up a separate credential record. I can investigate two customers or use different accounts in two tabs without one changing the other.

**One user-managed item.** The owner saves an environment once. Its unique key consists of the Studio owner, cloud, resource tenant ID and verified Dataverse organization ID. A different account for the same environment uses the same card. Never ask users to create, name or maintain separate authentication and connection profiles.

**Cross-tenant from day one.** One public deployment accepts organizational accounts in the commercial cloud. Members of independent Microsoft Entra directories and eligible, already invited B2B guests can use the same service. No publisher invitation, customer-specific build or manually seeded customer list is required. Exclude personal-only accounts, access available solely through delegated administration, cross-cloud access and unattended access. Studio never invites users or changes Dataverse roles.

**Release contract.** P01, P02, P20, P24 and P25 through P41 apply together. The prototype governs visual hierarchy, navigation and interactions. The live checks, accessibility requirements and data policies in this specification govern behavior where the offline example simulates or omits it.

## 2. Interface contract

Use the [environment preview](../../examples/Studio-Environment-Preview.html) as the visual baseline. Preserve its dark sidebar, compact header, teal primary actions and selected states, light and dark themes, and uncluttered environment cards. Use text and icons to identify status. Keep **Environments** in the Workspace navigation and available from the header selector on every tool page.

| Surface | Required behavior |
| --- | --- |
| First visit | Start in Environments with **Add environment** and brief sign-in guidance. No sample environments or assumed production access in the live application. |
| Header and sidebar | Show the active customer and environment consistently. Keep the account visible in the header, identify guest access where known and flag Production or Unknown in text. Expose the verified tenant ID, organization ID and URL in the target details. Distinguish the Studio owner from the account in use. |
| Environment selector | List saved targets with customer, environment and account context. Include **Add environment** and **Manage environments**. Both lead to the same workflow as the sidebar. Pending choices leave the current header unchanged. |
| Environment card | Show customer, environment, classification, URL, account and member or guest status where known. Mark **Active in this tab** only for the current verified target. Offer **Explore** and **Switch account**. Use **Reconnect** on expiry. Show trace capture and group counts only for permitted, scoped observations. Label missing information as unavailable. |
| Account choice and review | Use Microsoft account selection for the chosen customer. Summarize the verified identity, customer, organization, risk and access result. Provide **Choose another account** and **Cancel**. Show **Open environment** only when checks pass. Confirm production and unclassified targets explicitly. |
| Trace Explorer | After opening, show the environment in the shared shell with scoped metrics, search and correlation groups. **Inspect** reveals the selected exception and focuses the inspector as specified in Feature 001. |
| Narrow screens and keyboard | Collapse navigation into the menu and stack cards. Preserve readable account and risk context. Support keyboard selection, visible focus, dialog focus containment, Escape to cancel and focus return. Announce verification, refusal and success. Preserve essential actions at 320 CSS pixels and 200% zoom. |

**Walkthrough.** In the offline example, open **Environments** from Contoso Production. Compare Contoso Sandbox and Fabrikam Development. Choose **Add environment**, select Northwind Sandbox, then try Sam Davis. The denied result leaves Contoso active. Choose Alex Morgan, an existing guest, and open Northwind. On the Fabrikam card use **Switch account** to choose Riley Lee, a member. The header and sidebar must now agree on Fabrikam.

The demo uses sample identities and a prefilled customer catalog, and environment changes reset on reload. Live onboarding authenticates before listing eligible environments. The demo's local imports, browser storage, friendly URL parameters and synthetic permissions do not define live data handling.

## 3. Live workflow and state

### Add and open

1. Select **Add environment**. Choose a known customer directory or enter a customer tenant GUID. Treat the GUID as routing input. Show what access Studio needs and why.
2. Sign in with Microsoft in that resource tenant as a member or existing guest. Validate the selected directory and account without replacing the Studio owner. Handle any consent or multifactor challenge for that exact context.
3. Discover eligible environments for this account in this directory. Show matching enabled instances with trusted endpoints. Distinguish colliding names by verified customer, URL and organization. A pasted URL can filter trusted results only.
4. Select an environment. Studio automatically validates the target and identity, verifies the organization and Dataverse user through `WhoAmI`, then performs a minimal trace metadata read. A successful empty collection passes. No trace content appears during verification.
5. Review the result and choose **Open environment**. Require a one-use confirmation naming the account, tenant, classification and organization for Production or Unknown. Revalidate the exact target, account, access and current tab generation at open. Expired or changed results require fresh verification.
6. On success, save or update one environment and replace only this tab's active context. Open Trace Explorer. An unsuccessful or cancelled attempt leaves any still-authorized investigation and previous account hint intact. A failed attempt creates no saved entry.

**Explore** or a header selection on a saved environment starts the same checks. Use its verified identity hint when possible. Prompt for sign-in when needed. The user's open action is sufficient for a known, permitted nonproduction target when no further interaction is required. No separate testing or activation screen is needed.

### Account and tab boundaries

- **Remembered environment.** Keep private target metadata and a hint for the last account that successfully opened it. Treat the hint as a convenience only. Never persist credentials or trace content in the entry. Repeated adds and concurrent opens of one verified target converge on a single card.
- **Active tab.** Bind a verified tenant-local principal, Dataverse user, capabilities and workspace generation to one tab. Derive requests and visible active labels from that binding. A newer saved hint cannot silently change an open tab's account.
- **Switch account.** Keep the target fixed and let the user explicitly select a different identity in its directory. Repeat discovery and verification before committing. Update the hint after success. Existing tabs continue under their verified accounts.
- **Reconnect.** Require the same tenant-local principal and target for the interrupted session. A different identity requires **Switch account**. A matching email, display label or home account cannot establish identity.
- **Commit.** Reject stale or replayed completions. On success cancel old requests and clear old search, rows, details, cursors, watches, drafts, reports and pending exports in this tab. Reject late responses on both client and server. A failed attempt cannot restore an independently revoked session.

### Consent, recovery and removal

| Event | Required outcome |
| --- | --- |
| First-use approval required | Distinguish approval for Studio sign-in from the Dataverse connector in the customer tenant. Provide administrator instructions even before an owner session exists. Support user consent where permitted. |
| Approval pending, refused or reported | Preserve unrelated work. Offer retry, cancel or administrator guidance. An administrator may use another device. The callback grants no access and never signs in the requester. Require the original user to retry and pass all checks. |
| No eligible environments or access denied | Distinguish empty discovery, blocked sign-in, target mismatch, trace denial and temporary service failure when known. Offer safe recovery without assuming a cause or picking a fallback identity. |
| Grant loss or challenge | On detected loss, stop affected reads and downloads across tabs, clear protected output and invalidate affected handles. Reauthenticate the exact account where appropriate. A single denied account cannot disable another customer's workspace. |
| Shared investigation | Resolve the exact versioned target against the recipient's own saved environments. Unknown, retired and unmatched references offer the same generic setup path. Reverify the recipient's access and perform a fresh read. No sender identity or name-based fallback. |
| Disconnect this tab | End its active context and clear protected results. Leave the saved environment and other authorized tabs intact. |
| Forget environment or customer | List affected environments and active workspaces. Require explicit confirmation, then invalidate this owner's affected sessions and tabs, delete the selected entries and release cached credentials when no longer referenced. No manual dependency removal. Preserve unrelated work, other owners and upstream grants. Explain how administrators revoke consent separately. |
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

## 5. Implementation tasks and controls

| Work item | Prerequisite | Evidence required |
| --- | --- | --- |
| T01. Define the environment key and per-tab context | Shared contract with Feature 001 | C01, C03, C04, C12 and F07 test ownership, deduplication, tenant collisions and late responses. |
| T02. Configure owner sign-in and tenant-specific connector authorization | T01 | C07–C09 cover consent, issuer and audience checks, guest identity, callback replay and account substitution. |
| T03. Build discovery, automatic verification and atomic open | T02 | C01–C04, C10 and C11 pass against controlled responses and authorized tenants. Verify trusted request origins and read-only Dataverse calls. |
| T04. Implement the shared selector, cards, dialogs and inspector handoff | T03 and the UI baseline | P39, P40 and AT27 cover the walkthrough, scoped Trace Explorer and visible exception details. P41, Q04 and AT28 cover keyboard and narrow-screen journeys. |
| T05. Implement cleanup, links and customer removal | T03 and T04 | C05, C06, C12 and C13 verify cancellation, cross-tab cleanup, reauthorization and independent owners. |
| T06. Qualify the hosted release | T01–T05 and published customer guidance | C14 and Q07 have reviewed evidence. Report live checks, synthetic tests and unrun cases separately. |

## 6. Completion evidence

- Compare the shell, cards, account selection, refusal and production confirmation to the preview in both themes. At 1366 × 768, selecting **Inspect** must reveal the relevant detail without a manual search. Complete the same journey by keyboard and at the narrow widths in Q04.
- Run C01–C14 and the Feature 001 integration tests. Include duplicate adds, delayed and replayed callbacks, version conflicts, denied access, disconnect, sign-out and owner isolation. No sign-in secrets or diagnostic text may appear in saved environment metadata, logs or links.
- Before the first live pilot and public release, qualify the same build in at least two independently administered test tenants. Exercise a member of each, a guest from A in B, admin-required consent, refusal, successful recovery and grant withdrawal. Record build, scenario, expected and observed outcomes, test aliases and reviewer. Mandatory failures or missing live evidence block release. The offline preview alone cannot qualify authentication.
