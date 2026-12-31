# 015 · Windows package integrity and recovery

## Goal

Users can install, upgrade and remove the per-user WebView2 clients without losing unrelated files or registrations. CI publishes only the three tested Windows builds. The optional two-host trial packager enforces the same payload rules.

## Acceptance

| Scenario | Expected behavior |
| --- | --- |
| Required startup checks | With `-Smoke`, missing interactive desktop support fails all hosts. Missing WebView2 fails WPF and Avalonia. Electron uses its bundled runtime. An absent, stale or failed startup report blocks publication. |
| Trial and CI archives | Validate every input against one allowlist before creating archives. Reject private settings, test files, sign-in material, unknown files, reparse points and debug-only builds. The trial command still supports existing release output without invoking the SDK. |
| Fresh installation | A failed protocol or shortcut registration unwinds only the resources this attempt created and removes the unchanged staged payload. Check ownership before cleanup. Leave foreign changes intact and report conflicts. Retrying a failed registration works. |
| Upgrade and uninstall | A failed switch restores the old payload. A failed unregister restores the installed payload and any integration already removed where safe. A working installation stays usable if cleanup of a retired folder fails. |
| Concurrent file additions | Remove only entries from the verified inventory. A changed, unexpected or newly added file must survive. Never recursively delete a directory to finish cleanup. |

## Verification

Use PowerShell 7 on Windows. Run the packaging regression suite with disposable files and simulated integration failures, followed by the existing per-host sandbox checks. Regression tests must never run customer applications or modify real shortcuts or protocol registrations. CI must run the tests and require fresh disconnected startup results for all three hosts before uploading any archive.
