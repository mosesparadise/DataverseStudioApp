# Dataverse Studio developer guide

Build the .NET server and React client, run the test suites, and open Studio locally. **You can do all three without a Dataverse account.** Live sign-in and reading customer data are separate, optional steps.

| What you want to do | Start here |
| --- | --- |
| Run the real application from a checkout | [First run](#first-run) |
| Explore synthetic traces immediately | [Offline prototype](#offline-prototype) |
| Find the code for a change | [Repository map](#repository-map) |
| Work on the UI or server | [Daily development](#daily-development) |
| Check a change before pushing | [Automated tests](#automated-tests) |
| Exercise the real UI with simulated identities | [Browser checks](#browser-checks) |
| Connect to a development organization | [Live Dataverse](#live-dataverse) |
| Produce a distributable build | [Publish locally](#publish-locally) |
| Understand the GitHub checks | [Continuous integration](#continuous-integration) |
| Diagnose a failure | [Troubleshooting](#troubleshooting) |

## First run

### 1. Check your tools

Use **PowerShell 7.2 or later** for these examples and the repository scripts. The build and automated tests run on Windows and Linux in CI. The scripted Entra setup uses Windows certificate tools.

| Tool | Purpose | Check |
| --- | --- | --- |
| [Git](https://git-scm.com/downloads) | Clone and review changes | `git --version` |
| [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | Build, test and host the ASP.NET Core API | `dotnet --list-sdks` |
| [Node.js 24](https://nodejs.org/en/download) with npm | Compile TypeScript, bundle React and run JavaScript tests | `node --version` and `npm --version` |
| [PowerShell](https://github.com/PowerShell/PowerShell/releases) | Run the examples and package checks | `$PSVersionTable.PSVersion` |

Use a current browser for the UI. The first restore needs access to NuGet and the npm registry. You can skip Azure CLI, Playwright and app registrations for this first run.

### 2. Get the source

Skip the clone if you already have a checkout. Run all subsequent commands from the directory that contains `DataverseStudio.slnx`, unless a step changes directories.

```powershell
git clone https://github.com/mosesparadise/DataverseStudioApp.git
Set-Location DataverseStudioApp
dotnet --version
```

The SDK selected in this directory should match CI's 10.0.x line. If only a runtime is installed, install the SDK before building.

### 3. Build both parts

```powershell
dotnet restore DataverseStudio.slnx
dotnet build DataverseStudio.slnx -c Release --no-restore
npm --prefix src/Studio.Client ci
npm --prefix src/Studio.Client run build
```

Stop at the first failed command. The .NET build compiles the three server projects and their test projects. `npm ci` installs the versions in the client lockfile. The client build type-checks the code and writes `src/Studio.Client/dist/index.html` and its assets. **Build the client before starting the host.** Studio selects its static files at startup.

### 4. Start the HTTPS host

Check that this machine trusts its ASP.NET Core development certificate.

```powershell
dotnet dev-certs https --check --trust
```

If the check fails, review the certificate and run `dotnet dev-certs https --trust` to create or trust a development certificate on your machine. Follow the OS trust prompt and repeat the check. This certificate secures localhost. Entra sign-in uses separate signing certificates.

```powershell
dotnet run --project src/Studio.Web -c Release --no-build
```

Keep the terminal open and visit **[https://localhost:7243](https://localhost:7243)**. The [launch profile](../src/Studio.Web/Properties/launchSettings.json) selects Development and leaves the browser closed. `Release` selects the compilation settings. `Development` selects the runtime configuration.

- **Connect Microsoft Entra ID** means the application is serving the setup screen. This is expected on a fresh machine.
- **Sign in to Studio** means the owner and connector settings loaded. You can continue with [live access](#live-dataverse) if authorized.

Press **Ctrl+C** in the host terminal to stop it. A restart ends in-memory sessions.

### 5. Check the server independently

With Studio running, use a second PowerShell terminal. This request creates a fresh anonymous tab and prints only two flags.

```powershell
$tab = [guid]::NewGuid().ToString('D')
Invoke-RestMethod -Uri 'https://localhost:7243/api/v1/session' -Headers @{'X-Studio-Tab' = $tab} |
    Select-Object configured, authenticated
```

Expect `authenticated` to be `False` because this request has no browser cookies. `configured` reflects the sign-in setup above. A successful response confirms the API is running even if the UI assets are missing. Avoid saving or sharing the full session response.

## Offline prototype

Open [Dataverse-Studio-v4.html](../Dataverse-Studio-v4.html) from disk in a browser to explore sample correlations, timelines and failures. No build, network or credentials are required to open it. The HTML file has its own synthetic dataset. It cannot verify a change to the React application or the server.

For prototype changes, edit [prototype/src](../prototype/src) and regenerate the HTML with `node prototype/build.mjs`. Review and commit the source and regenerated bundle together. See the [prototype tour](../prototype/README.md).

## Repository map

A trace search starts in the React workspace. The browser calls the same host under `/api/v1`. The server checks the current tab, environment and permissions, reads Dataverse, and groups the returned executions for the UI.

| Location | What to change or inspect |
| --- | --- |
| [Studio.Client](../src/Studio.Client/src) | React and TypeScript. Start with `main.tsx` for session state, `Workspace.tsx` for searches, `DiagnosticReader.tsx` for messages and `api.ts` for requests. |
| [Studio.Web](../src/Studio.Web) | ASP.NET Core entry point, authentication, environment cards, application credentials and access policy. Follow `Program.cs` into `StudioSessions.cs` and `Traces.cs`. |
| [Studio.Dataverse](../src/Studio.Dataverse) | Discovery, identity checks, Web API reads, field selection and masking. |
| [Studio.Correlation](../src/Studio.Correlation) | Correlation groups, execution ordering, timing and evidence for relationships. |
| [tests](../tests) and [client tests](../src/Studio.Client/test) | Server and client regressions, synthetic identities and browser fixtures. |
| [specs](../specs) | Behavior and acceptance criteria. Start with [live workspace](../specs/004-live-workspace/spec.md) and [application access](../specs/005-application-access/spec.md). |
| [scripts](../scripts) and [Studio CI](../.github/workflows/studio.yml) | Development registration, package validation and hosted checks. |

## Daily development

| What changed | What to run |
| --- | --- |
| C# code | Stop the host. Run `dotnet run --project src/Studio.Web -c Release` to rebuild and start. |
| React, TypeScript or CSS | Run `npm --prefix src/Studio.Client run build` and refresh the browser. Restart Studio if `dist` was absent when the host started. |
| Client lockfile or a branch with different dependencies | Run `npm --prefix src/Studio.Client ci` and rebuild the client. |
| .NET packages or project references | Repeat the solution restore and build. |
| Sign-in settings or certificates | Restart Studio and sign in again. Use the same checkout and OS user to access existing protected cards. |

There is no `npm start` or `npm run dev` script. For live development, the ASP.NET Core host serves both the client and API. To debug the server in an IDE, open `DataverseStudio.slnx`, select `Studio.Web` and use its HTTPS launch profile after building the client.

## Automated tests

### Run the full suite

Use these commands after the first build, with the local server stopped. No live tenant, client secret or registration is needed. The server tests use controlled HTTP responses and test identities.

```powershell
dotnet test DataverseStudio.slnx -c Release --no-build --logger trx
npm --prefix src/Studio.Client test
node --test "prototype/test/*.mjs"
```

**After changing C# or test code**, either rebuild the solution first or use `dotnet test DataverseStudio.slnx -c Release --logger trx` so the test runner compiles the changes. A successful `--no-build` run only covers the binaries already on disk.

| Suite | What it checks | Where to look for results |
| --- | --- | --- |
| .NET | Correlation, Dataverse requests and masking, authentication, identity changes, policies and session expiry | One summary per test project and a `.trx` under each project's `TestResults` directory |
| Client | Query filters, diagnostic rendering, session timing and application choices | Node's pass, fail and skipped counts in the terminal |
| Prototype | Synthetic data, workflows, environment selection and offline bundles | A separate Node summary |

All three commands should exit successfully. Check for unexpected skips or zero discovered tests. If a command fails, rerun the smallest relevant test below and inspect the first failure. Keep diagnostic output free of tenant data when reporting a problem.

### Run a focused test

Each line is independent. Run from the repository root.

```powershell
# Only application store tests
dotnet test tests/Studio.Web.Tests/Studio.Web.Tests.csproj -c Release --filter "FullyQualifiedName~ApplicationStoreTests"

# Only the client diagnostic reader
node --experimental-strip-types --test src/Studio.Client/test/reader.test.mjs

# Only prototype workflows
node --test prototype/test/workflows.test.mjs
```

### Reproduce the extra CI checks

```powershell
dotnet restore DataverseStudio.slnx -p:NuGetAudit=true -p:NuGetAuditMode=all -warnaserror:NU1900,NU1903,NU1904,NU1905
npm --prefix src/Studio.Client audit --audit-level=high
node prototype/build.mjs
git diff --exit-code --ignore-cr-at-eol -- Dataverse-Studio-v4.html
```

The last command should print no changes for a clean checkout. Generation rewrites the HTML. If you intentionally edited the prototype, inspect the diff and include the rebuilt file in the same commit. Avoid hand-editing the generated v4 bundle. CodeQL runs separately on GitHub.

## Browser checks

Use the optional Playwright CLI fixture to test the **compiled React application** with synthetic data. It supplies the API responses in an isolated browser. It requires a working `playwright-cli` installation and browser. Do not point the fixture at a live session.

In terminal A, start the preview after the client build.

```powershell
Set-Location src/Studio.Client
npx vite preview --host 127.0.0.1 --port 5181 --strictPort
```

In terminal B, start at the repository root. The fixture expects the exact loopback address and port above.

```powershell
Set-Location src/Studio.Client
playwright-cli -s=ds-client open about:blank
playwright-cli -s=ds-client run-code --filename=test/browser-fixture.js
playwright-cli -s=ds-client snapshot
playwright-cli -s=ds-client run-code --filename=test/selection-flow.js
playwright-cli -s=ds-client run-code --filename=test/browser-fixture.js
playwright-cli -s=ds-client run-code --filename=test/application-flow.js
playwright-cli -s=ds-client close
```

The initial fixture shows eight groups and 40 executions. The selection flow checks that a partial result missing the selected execution displays an error and recovers on retry. Load the fixture again for a fresh session. The application flow should return `result: passed`. Two synthetic HTTP 403 responses exercise rejection and withdrawal. Stop the preview with **Ctrl+C**. The [browser acceptance checklist](../src/Studio.Client/acceptance.md) covers the expanded reader, mobile layout, identity switches and negative tests.

The [desktop guide](../desktop/README.md) covers the three Windows hosts, environment setup, masked Detail, isolated tests and artifact verification. Desktop projects have their own Windows build and CI workflow.

## Live Dataverse

Only use an approved development organization and non-sensitive test data. The build, test and publish commands above do not provision Entra applications or change Dataverse roles.

1. **Configure the host once.** A new Windows workstation needs two distinct Entra clients and signing certificates. The owner registration signs you into Studio. The connector handles delegated Dataverse access in the resource tenant. Follow [Provision a development machine](Live-Setup.md#provision-a-development-machine) for callbacks, user secrets and the optional Azure CLI script. Running that script can create directory resources. Skip it on an already configured machine.
2. **Sign in and verify the target.** Use the HTTPS host. Select **Sign in with Microsoft → Add environment**. Choose the resource tenant and account, select the organization, then **Verify access**. Check the URL, identity and organization before **Open now**. A successful check can return zero traces.
3. **Choose an application identity if needed.** The signed-in person still owns the workspace. Use **Direct application** with an approved customer application user or **Assigned application** for an administrator-managed entry. Keep **Remember credentials** off for a session-only test. See [Application access](Live-Setup.md#application-access) for certificates, client secrets, reconnect and cleanup.
4. **Check a known correlation.** Start in **Trace Explorer**, widen the default 15-minute window if needed, or search using an exact correlation ID. Compare the operations, plug-ins and depths with the expected development trace. Opening an execution should show its metadata. Only **Detail** permits retrieving masked message and exception text. **Classify** alone permits the optional exception check. See [environment and tenant capabilities](Live-Setup.md#optional-environment-and-tenant-capabilities).
5. **Finish deliberately.** Disconnect to close the active workspace. Sign out to end the browser session across tabs. Remembered credentials persist until removed. Use **Forget credential** when you mean to delete your personal stored credential.

Do not commit a certificate, tenant configuration, token, trace dump or a local data file. Keep the same host content root and key ring when reusing protected environment cards. Follow the [two-tenant checklist](Live-Setup.md#live-qualification-still-required) for live qualification. Offline tests cannot establish tenant consent or Dataverse privileges.

## Publish locally

Run the following in one PowerShell session. Use a fresh output directory to keep older files out of the package. The [publish target](../src/Studio.Web/Studio.Web.csproj) runs its own npm install and React build in a staging directory. Node and npm are required on the build machine.

```powershell
$out = Join-Path (Get-Location) "artifacts/studio-$([guid]::NewGuid().ToString('N'))"
dotnet publish src/Studio.Web/Studio.Web.csproj -c Release -o $out -p:UseAppHost=false -p:DebugType=None
./scripts/Test-PublishedStudio.ps1 -PublishDir $out
```

Look for **Studio package checks passed**. The script checks the server files, setup guide, compiled UI assets and common unwanted files. The package is framework-dependent. Its host needs the **ASP.NET Core 10 runtime**. The compiled UI is in `wwwroot`.

For a local smoke test, stop anything already listening on port 7243. From the same terminal, run the package with the localhost development certificate.

```powershell
Push-Location $out
try {
    dotnet Studio.Web.dll --urls https://localhost:7243
} finally {
    Pop-Location
}
```

Open [https://localhost:7243](https://localhost:7243) and repeat the [session check](#5-check-the-server-independently). Press **Ctrl+C** to stop. The package has no development launch profile. Expect the setup screen on an unconfigured host. Supply host settings separately and avoid pointing a temporary build at an existing credential store.

For a **new hosted deployment** with application access, follow [storage, pilot and rollback](Live-Setup.md#storage-pilot-and-rollback). The hosted policy database needs one-time provisioning. Never initialize a replacement for a missing production database during startup or recovery.

## Continuous integration

Open [Studio CI runs](https://github.com/mosesparadise/DataverseStudioApp/actions/workflows/studio.yml) or read the [workflow](../.github/workflows/studio.yml). Choose the run for the exact commit you are checking. After a merge, check the **push** run on `main` separately from the pull request run.

| Job | Passing result |
| --- | --- |
| Build and test | Ubuntu and Windows both restore, audit, build and test. The regenerated prototype matches the committed file. Test result artifacts are retained for seven days. |
| CodeQL | Actions, C# and JavaScript/TypeScript complete. High and critical results block packaging. Review any remaining alerts in GitHub. |
| Publish tested Studio package | After the checks pass, the job uploads `dataverse-studio-<commit>` with a ZIP and SHA-256 checksum for 14 days. Weekly scheduled checks skip this job. |
| Draft versioned GitHub Release | A numeric version tag such as `v1.2.3` creates a draft. This job should be skipped on ordinary PR and `main` runs. Publishing a package does not deploy Studio. |

To check a downloaded artifact, extract the outer download and open PowerShell in the folder containing both files. The checksum covers the inner ZIP.

```powershell
$expected = ((Get-Content ./DataverseStudio.zip.sha256 -Raw).Trim() -split '\s+')[0]
$actual = (Get-FileHash ./DataverseStudio.zip -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw 'Package checksum mismatch' }
Expand-Archive -LiteralPath ./DataverseStudio.zip -DestinationPath ./studio-verified
```

Use a new destination for each extraction. The extracted directory has the same layout as a local publish.

## Troubleshooting

| Symptom | Check first |
| --- | --- |
| SDK cannot open the solution or target `net10.0` | Run `dotnet --version` in the repository root. Check that the .NET 10 SDK is installed and selected. |
| npm cannot find `package.json` | Run the commands from the repository root with `--prefix src/Studio.Client`. Check Node 24 and restore with `npm ci` in the client directory. |
| Browser warns about HTTPS or the server returns 400 | Check development certificate trust. Use exactly `https://localhost:7243`. The request host must match `Studio:Origin`. An API session request also needs a fresh tab GUID. |
| Address already in use or locked server binaries | Stop the earlier host from its own terminal before starting or rebuilding another copy. Changing only the port breaks origin and callback matching. |
| Homepage returns 404 or the UI looks old | Check `src/Studio.Client/dist/index.html`, rebuild the client, restart the host and refresh. Confirm you opened the HTTPS host instead of the standalone HTML file. |
| Setup screen persists on a configured workstation | Check both distinct client IDs and certificate thumbprints. The current user must have both valid private keys. Restart with the Development profile. |
| Sign-in succeeds but an environment or trace is missing | Verify the resource tenant and user, organization URL, trace read permission, time window, retention and tracing mode. Studio does not turn on tracing or generate rows. |
| Messages or exceptions are disabled | Check the active identity, assignment and effective environment and tenant limits. Metadata is the default. A stricter tenant policy caps the environment setting. |
| Remembered data becomes unavailable after moving the app | Return to the original checkout, OS account and key ring. Preserve the storage files and follow the recovery guidance before attempting any reset. |
| CI skips the package | Check both OS jobs and each CodeQL job first. A scheduled run intentionally skips packaging. |

## Before opening a pull request

- Match the change to an acceptance criterion in [specs](../specs) and add a regression test for changed behavior.
- Build both parts, run all three test suites and check the browser flow when the UI changes.
- Run `git status --short` and `git diff --check`. Review staged files with `git diff --cached` for accidental local configuration or diagnostic data.
- State what passed, what used fixtures and which live checks, if any, were authorized and completed.
