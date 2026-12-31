# Cancelling native credential prompts

Applies to service principal connections in WPF, Avalonia and Electron. Extends [desktop sign-in recovery](../012-desktop-trace-visibility/spec.md).

## Acceptance criteria

1. Cancelling a connection or reaching the native deadline releases the pending attempt without waiting for user input. The current investigation remains valid, and the user can retry. The host distinguishes timeouts from manual cancellation.
2. Studio closes its own client secret, PFX password, stored credential confirmation and certificate approval dialogs on the dialog thread. A cancellation before display opens no prompt. Any remaining password or secret input is cleared on exit.
3. Cancellation requests dismissal of a file or certificate picker only when it belongs to the current prompt. Never close unrelated or external windows. A slow system picker cannot hold the connection slot or supply a result to the next attempt.
4. Discard and dispose a late credential or connection input. Do not read another credential, show another dialog, persist data or initiate a connection based on a cancelled prompt. Transfer ownership of a result delivered before cancellation to its caller.

## Regression checks

Use a hidden synthetic owner and disposable test values. Exercise cancellation before display, cancellation while a Studio dialog is active, timeout while a simulated picker is blocked, retry before that picker finishes, and disposal of late results. Verify the same code still returns a successful credential to the caller. The tests must not read personal certificates, connect to Dataverse, display real credential prompts or operate on other applications.
