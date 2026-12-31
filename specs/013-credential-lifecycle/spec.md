# 013 · Credential lifecycle across desktop hosts

Extends [saved environments](../009-saved-environments/spec.md) and [sign-in recovery](../012-desktop-trace-visibility/spec.md). WPF, Avalonia and Electron share one Windows user's catalog. Each active connection has its own verified Dataverse caller.

## Acceptance criteria

| Scenario | Expected outcome |
| --- | --- |
| Two hosts connect as the same Microsoft user | Signing out of either removes that caller's saved Microsoft sign-in even after the other host refreshes it. Keep current environment preferences and other active sessions. |
| Another account is saved, or a different account connects once | Sign-out preserves credentials belonging to a different verified caller. Preserve service principal credentials and unrelated entries. |
| Sign-out cannot read or update the protected entry | Close the session, preserve unreadable data, and surface the existing cleanup warning. A missing entry or one already forgotten needs no cleanup. |
| Setup or rediscovery overlaps another host's edit | Reject the delayed save after a removal, replacement, access change, forgotten credential or concurrent addition of the same target. Preserve the prior workspace. |
| Hosts edit unrelated entries | Accept both writes. A setup that cannot read a trustworthy initial catalog may connect temporarily but cannot update saved entries. |
| Cancellation or timeout during a native credential prompt | Dismiss owned prompts, discard any late response and allow a new connection attempt without replacing the current workspace. |

## Implementation and verification

Capture only target identity and revision metadata before interactive setup. After organization verification, match the complete catalog key and compare both the expected ID and revision inside the existing cross-process lock. A missing key means the entry must still be absent. Never hold the lock across user input or Dataverse calls.

For sign-out, compare the connected caller against the protected Microsoft caller under the catalog lock. Clear only a matching entry and never send credential material to the viewer. No catalog format changes, new tenant permissions or cloud actions are required.

Run the identity and desktop tests with synthetic callers, disposable Windows-protected catalogs and no live sign-in. Include concurrent host changes, failed cleanup, cancellation and reconnect.
