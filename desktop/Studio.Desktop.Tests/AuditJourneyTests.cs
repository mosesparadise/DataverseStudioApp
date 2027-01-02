using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Studio.Desktop.Tests;

public sealed partial class DesktopSessionTests
{
    private const string PrivateAuditValue = "server-only-email@example.invalid";
    private const string PrivateNote = "Check the regional credit exception";
    private static readonly Guid AuditAccount = Guid.NewGuid(), AuditActor = Guid.NewGuid(),
        FirstEvent = Guid.NewGuid(), SecondEvent = Guid.NewGuid(), AuditTransaction = Guid.NewGuid();
    private static readonly DateTimeOffset AuditDay = new(DateTime.UtcNow.Date.AddDays(-1));

    [Theory]
    [InlineData("WPF")]
    [InlineData("Avalonia")]
    [InlineData("Electron")]
    public async Task HostAuditJourneyKeepsSensitiveValuesOutOfTheBridgeAndReopensWithFreshPermissions(string candidate)
    {
        using var journey = new AuditJourney(candidate);
        await journey.Connect();
        var results = await journey.Start();
        var searchId = results.GetProperty("searchId").GetGuid();
        var rows = results.GetProperty("events");
        Assert.Equal(2, rows.GetArrayLength());
        var first = rows[1].GetProperty("id").GetGuid();
        var second = rows[0].GetProperty("id").GetGuid();
        Assert.Equal("Update", rows[0].GetProperty("operation").GetString());
        Assert.Equal(rows[0].GetProperty("actor").GetString(), rows[1].GetProperty("actor").GetString());
        Assert.Equal(rows[0].GetProperty("transactionId").GetGuid(), rows[1].GetProperty("transactionId").GetGuid());
        Assert.False(results.GetProperty("more").GetBoolean());
        Assert.Equal(0, journey.Api.DetailReads);

        var inspected = await journey.Audit(new { op = "inspect", searchId, eventId = first });
        var fields = inspected.GetProperty("detail").GetProperty("changes");
        Assert.Equal("2500", Field(fields, "creditlimit").GetProperty("after").GetString());
        Assert.Equal("Masked", Field(fields, "emailaddress1").GetProperty("after").GetString());
        Assert.False(Field(fields, "emailaddress1").GetProperty("canReveal").GetBoolean());
        var masked = await journey.Audit(new { op = "mask" });
        Assert.Equal(JsonValueKind.Null, masked.GetProperty("detail").ValueKind);

        var privacy = await journey.Audit(new { op = "privacy", enabled = true });
        Assert.True(privacy.GetProperty("privacy").GetBoolean());
        var alias = privacy.GetProperty("events")[1].GetProperty("id").GetGuid();
        var privateView = await journey.Audit(new { op = "inspect", searchId, eventId = alias });
        foreach (var raw in new[] { FirstEvent, SecondEvent, AuditAccount, AuditTransaction })
            Assert.DoesNotContain(raw.ToString(), privateView.GetRawText());
        Assert.Equal("Masked", Field(privateView.GetProperty("detail").GetProperty("changes"), "creditlimit")
            .GetProperty("after").GetString());
        await Assert.ThrowsAsync<DesktopError>(() => journey.Preview(searchId, alias));
        await journey.Audit(new { op = "privacy", enabled = false });

        var comparison = await journey.Audit(new
        {
            op = "compare", searchId, eventId = second, mode = "events",
            leftId = first, rightId = second, beforeLeft = false, beforeRight = false, recordedOnly = true
        });
        var compared = comparison.GetProperty("comparison");
        Assert.Equal("Changed", Field(compared, "creditlimit").GetProperty("outcome").GetString());
        Assert.Equal("Unknown", Field(compared, "emailaddress1").GetProperty("outcome").GetString());
        var lifecycle = await journey.Audit(new { op = "lifecycle", searchId, eventId = first, field = "creditlimit" });
        Assert.Equal(2, lifecycle.GetProperty("lifecycle").GetArrayLength());
        var saved = await journey.Save(searchId, first, second);
        var caseId = Assert.Single(saved.GetProperty("cases").EnumerateArray()).GetProperty("id").GetGuid();
        var vault = Assert.Single(journey.Folder.GetFiles());
        Assert.Equal(".bin", vault.Extension);
        var stored = File.ReadAllBytes(vault.FullName);
        foreach (var secret in new[] { PrivateNote, PrivateAuditValue, "Credit review", FirstEvent.ToString(), Marker })
        {
            Assert.Equal(-1, stored.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)));
            Assert.Equal(-1, stored.AsSpan().IndexOf(Encoding.Unicode.GetBytes(secret)));
        }

        var oldScope = journey.Scope;
        await journey.Restart();
        Assert.NotEqual(oldScope, journey.Scope);
        var state = await journey.Audit(new { op = "state" });
        Assert.Equal("Credit review", Assert.Single(state.GetProperty("cases").EnumerateArray()).GetProperty("name").GetString());
        Assert.DoesNotContain(PrivateNote, state.GetRawText());
        var opened = await journey.Audit(new { op = "reopen", caseId });
        Assert.Equal(2, journey.Api.ByIdReads);
        Assert.Equal(2, journey.Api.DetailReads);
        Assert.Equal(PrivateNote, opened.GetProperty("cases")[0].GetProperty("notes").GetString());
        var reopenedId = opened.GetProperty("searchId").GetGuid();
        var ids = opened.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(2, ids.Length);
        var preview = (await journey.Preview(reopenedId, ids)).GetProperty("report").GetString()!;
        Assert.Contains("creditlimit", preview);
        foreach (var omitted in new[] { "2500", "5500", PrivateNote, AuditTransaction.ToString(), AuditAccount.ToString() })
            Assert.DoesNotContain(omitted, preview);
        journey.Api.DenyDetail = true;
        await Assert.ThrowsAsync<DesktopError>(() => journey.Preview(reopenedId, ids));
        Assert.Equal(JsonValueKind.Null, (await journey.Audit(new { op = "heartbeat" })).GetProperty("report").ValueKind);
    }

    [Fact]
    public async Task ExportRechecksDetailAccessAfterChoosingThePathAndConsumesTheTicket()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var results = await journey.Start();
        var searchId = results.GetProperty("searchId").GetGuid();
        var eventId = results.GetProperty("events")[0].GetProperty("id").GetGuid();
        var export = new { op = "export", searchId };
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(export));
        Assert.Empty(journey.SaveRequests);
        var preview = await journey.Preview(searchId, eventId);
        Assert.Contains("creditlimit", preview.GetProperty("report").GetString());
        var file = Path.Combine(journey.Folder.FullName, "report.json");
        File.WriteAllText(file, "Existing report");
        var reads = journey.Api.DetailReads;
        journey.BeforeSave = () => journey.Api.DenyDetail = true;
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(export));
        Assert.Equal(reads + 1, journey.Api.DetailReads);
        Assert.Equal("Existing report", File.ReadAllText(file));
        Assert.Single(journey.Folder.GetFiles());
        journey.BeforeSave = null;
        journey.Api.DenyDetail = false;
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(export));
        Assert.Equal("json", Assert.Single(journey.SaveRequests));
    }

    [Theory]
    [InlineData("PDF", "pdf", "standard")]
    [InlineData("PDF", "pdf", "technical")]
    [InlineData("Excel", "xlsx", "standard")]
    [InlineData("Excel", "xlsx", "technical")]
    [InlineData("JSON", "json", "standard")]
    [InlineData("JSON", "json", "technical")]
    [InlineData("CSV", "csv", "standard")]
    [InlineData("CSV", "csv", "technical")]
    public async Task HostExportUsesExactlyThePreviewedProfileAndOmitsRevealedValues(
        string format, string extension, string profile)
    {
        using var journey = new AuditJourney("Electron");
        await journey.Connect();
        await journey.EnableFieldReveal();
        var results = await journey.Start();
        var searchId = results.GetProperty("searchId").GetGuid();
        var eventId = results.GetProperty("events")[0].GetProperty("id").GetGuid();
        await journey.Audit(new { op = "inspect", searchId, eventId });
        await journey.Reveal(searchId, eventId);
        var preview = await journey.Audit(new { op = "preview", searchId, eventIds = new[] { eventId }, format, profile });
        var saved = await journey.Audit(new { op = "export", searchId });
        Assert.Contains("saved", saved.GetProperty("notice").GetString());
        Assert.Equal(extension, Assert.Single(journey.SaveRequests));
        var file = Assert.Single(journey.Folder.GetFiles("report.*"));
        Assert.Equal("report." + extension, file.Name);
        Assert.Empty(journey.Folder.GetFiles("*.partial"));
        string exported;
        if (extension == "xlsx")
        {
            using var book = ZipFile.OpenRead(file.FullName);
            exported = string.Join("\n", book.Entries.Select(entry =>
            {
                using var input = new StreamReader(entry.Open());
                return input.ReadToEnd();
            }));
        }
        else exported = File.ReadAllText(file.FullName);
        if (extension == "pdf") Assert.StartsWith("%PDF-", exported);
        if (extension == "csv") Assert.StartsWith("\"Event\",\"Elapsed\",", exported);
        if (extension == "json")
        {
            using var data = JsonDocument.Parse(exported);
            Assert.Equal(profile, data.RootElement.GetProperty("profile").GetString());
        }
        foreach (var document in new[] { preview.GetProperty("report").GetString()!, exported })
        {
            Assert.Contains("creditlimit", document);
            Assert.Contains("emailaddress1", document);
            Assert.DoesNotContain(PrivateAuditValue, document);
            Assert.DoesNotContain("Sensitive label", document);
            Assert.DoesNotContain(AuditActor.ToString(), document);
            Assert.Equal(profile == "technical", document.Contains(SecondEvent.ToString(), StringComparison.Ordinal));
            Assert.Equal(profile == "technical", document.Contains(AuditAccount.ToString(), StringComparison.Ordinal));
        }
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(new { op = "export", searchId }));
        Assert.Single(journey.SaveRequests);
    }

    [Fact]
    public async Task AConfirmedFieldRevealDoesNotPersistOrEnableMatchingHiddenValues()
    {
        using var journey = new AuditJourney("Avalonia");
        await journey.Connect();
        await journey.EnableFieldReveal();
        var initial = await journey.Start();
        var searchId = initial.GetProperty("searchId").GetGuid();
        var eventId = initial.GetProperty("events")[0].GetProperty("id").GetGuid();
        var inspected = await journey.Audit(new { op = "inspect", searchId, eventId });
        Assert.True(Field(inspected.GetProperty("detail").GetProperty("changes"), "emailaddress1")
            .GetProperty("canReveal").GetBoolean());
        journey.ConfirmReveal = false;
        await Assert.ThrowsAsync<DesktopError>(() => journey.Reveal(searchId, eventId));
        Assert.Equal(1, journey.Api.DetailReads);
        journey.ConfirmReveal = true;
        await journey.Reveal(searchId, eventId);
        Assert.Equal(2, journey.Confirmations.Count);
        Assert.All(journey.Confirmations, prompt => Assert.Contains("account.emailaddress1",prompt));
        var masked = await journey.Audit(new { op = "mask" });
        Assert.Equal(JsonValueKind.Null, masked.GetProperty("detail").ValueKind);
        var reinspected = await journey.Audit(new { op = "inspect", searchId, eventId });
        Assert.Equal("Masked", Field(reinspected.GetProperty("detail").GetProperty("changes"), "emailaddress1")
            .GetProperty("after").GetString());
        await journey.Reveal(searchId, eventId);
        Assert.Equal(3, journey.Confirmations.Count);
        await journey.Save(searchId, eventId);

        // Independently read only this test's own protected case to verify that the
        // saved payload itself omits originals even before Windows encrypts it.
        var vault = Assert.Single(journey.Folder.GetFiles("*.bin"));
        var binding = Convert.FromHexString(Path.GetFileNameWithoutExtension(vault.Name));
        var payload = ProtectedData.Unprotect(File.ReadAllBytes(vault.FullName), binding, DataProtectionScope.CurrentUser);
        try
        {
            var stored = Encoding.UTF8.GetString(payload);
            Assert.Contains(PrivateNote, stored);
            Assert.Contains("emailaddress1", stored);
            Assert.DoesNotContain(PrivateAuditValue, stored);
            Assert.DoesNotContain("Sensitive label", stored);
        }
        finally { CryptographicOperations.ZeroMemory(payload); }

        var matching = await journey.Audit(new
        {
            op = "start", query = new
            {
                table = "account", recordId = AuditAccount, from = AuditDay, to = AuditDay.AddDays(1),
                field = "emailaddress1", value = PrivateAuditValue
            }
        });
        Assert.Empty(matching.GetProperty("events").EnumerateArray());
        Assert.Equal(2, matching.GetProperty("checked").GetInt32());
    }

    [Fact]
    public async Task HistoricalAndCurrentComparisonsShareTheSameFieldProtectionAndPreserveGaps()
    {
        using var journey = new AuditJourney("Avalonia");
        await journey.Connect();
        var state = await journey.Start();
        var searchId = state.GetProperty("searchId").GetGuid();
        var eventId = state.GetProperty("events")[0].GetProperty("id").GetGuid();
        var dates = await journey.Audit(new
        {
            op = "compare", searchId, eventId, mode = "dates", from = AuditDay.AddHours(9),
            to = AuditDay.AddHours(12), recordedOnly = true
        });
        var historical = Field(dates.GetProperty("comparison"), "creditlimit");
        Assert.Equal("2500", historical.GetProperty("left").GetString());
        Assert.Equal("5500", historical.GetProperty("right").GetString());
        Assert.Equal("Recorded", historical.GetProperty("rightState").GetString());
        var request = new { op = "compare", searchId, eventId, mode = "now", from = AuditDay.AddHours(12), recordedOnly = true };
        var current = (await journey.Audit(request)).GetProperty("comparison");
        var credit = Field(current, "creditlimit");
        Assert.Equal("Observed", credit.GetProperty("rightState").GetString());
        Assert.Equal("7200", credit.GetProperty("right").GetString());
        Assert.Equal("Masked", Field(current, "emailaddress1").GetProperty("right").GetString());
        journey.Api.CurrentUnavailable = true;
        var missing = await journey.Audit(request);
        Assert.Equal("Unknown", Field(missing.GetProperty("comparison"), "creditlimit").GetProperty("outcome").GetString());
        Assert.All(missing.GetProperty("events").EnumerateArray(), row =>
            Assert.Equal("Update", row.GetProperty("operation").GetString()));
    }

    [Fact]
    public async Task TamperedLocalCasesNeverOpenOrGetOverwritten()
    {
        using var journey = new AuditJourney("Electron");
        await journey.Connect();
        var state = await journey.Start();
        var saved = await journey.Save(state.GetProperty("searchId").GetGuid(),
            state.GetProperty("events")[0].GetProperty("id").GetGuid());
        var caseId = saved.GetProperty("cases")[0].GetProperty("id").GetGuid();
        await journey.Restart();
        var vault = Assert.Single(journey.Folder.GetFiles()).FullName;
        var content = File.ReadAllBytes(vault);
        content[^1] ^= 1;
        File.WriteAllBytes(vault, content);
        var error = await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(new { op = "reopen", caseId }));
        Assert.DoesNotContain(PrivateNote, error.Message);
        Assert.Equal(0, journey.Api.Requests);
        Assert.Equal(content, File.ReadAllBytes(vault));
    }

    [Fact]
    public async Task MissingAuditDetailPreservesSummaryButCannotBecomeASnapshotOrReport()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var state = await journey.Start();
        var searchId = state.GetProperty("searchId").GetGuid();
        var eventId = state.GetProperty("events")[0].GetProperty("id").GetGuid();
        journey.Api.DenyDetail = true;
        var gap = await journey.Audit(new { op = "inspect", searchId, eventId });
        Assert.Equal(1, gap.GetProperty("unavailable").GetInt32());
        Assert.Equal(2, gap.GetProperty("events").GetArrayLength());
        Assert.Empty(gap.GetProperty("detail").GetProperty("changes").EnumerateArray());
        await Assert.ThrowsAsync<DesktopError>(() => journey.Save(searchId, eventId));
        await Assert.ThrowsAsync<DesktopError>(() => journey.Preview(searchId, eventId));
        Assert.Empty(journey.Folder.GetFiles());
    }

    [Fact]
    public async Task PurgedEventsAreCoverageGapsWhenReopeningAndCannotBeCountedAsChecked()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var state = await journey.Start();
        var saved = await journey.Save(state.GetProperty("searchId").GetGuid(),
            state.GetProperty("events")[0].GetProperty("id").GetGuid());
        var caseId = saved.GetProperty("cases")[0].GetProperty("id").GetGuid();
        journey.Api.Purged = true;
        var reopened = await journey.Audit(new { op = "reopen", caseId });
        Assert.Empty(reopened.GetProperty("events").EnumerateArray());
        Assert.Equal(1, reopened.GetProperty("unavailable").GetInt32());
        Assert.Equal(0, reopened.GetProperty("checked").GetInt32());
    }

    [Fact]
    public async Task NewSearchOrEnvironmentSwitchRejectsOldHandlesBeforeTheNetwork()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var first = await journey.Start();
        var searchId = first.GetProperty("searchId").GetGuid();
        var eventId = first.GetProperty("events")[0].GetProperty("id").GetGuid();
        var second = await journey.Start();
        var newSearch = second.GetProperty("searchId").GetGuid();
        Assert.NotEqual(newSearch, searchId);
        var count = journey.Api.Requests;
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(new { op = "inspect", searchId, eventId }));
        var oldScope = journey.Scope;
        journey.Identity.NextChoice = (Other, false);
        var switched = await journey.Call("connect", new { method = "connectionString", scope = oldScope, live = true, remember = false });
        var current = switched.GetProperty("active").GetGuid();
        Assert.NotEqual(oldScope, current);
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(new { op = "inspect", searchId = newSearch, eventId }));
        await Assert.ThrowsAsync<DesktopError>(() => journey.Call("audit",
            new { op = "inspect", scope = current, searchId = newSearch, eventId }));
        Assert.Equal(count, journey.Api.Requests);
    }

    [Fact]
    public async Task MissingSearchIdCannotBypassTheCurrentInvestigationCheck()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var results = await journey.Start();
        var eventId = results.GetProperty("events")[0].GetProperty("id").GetGuid();
        var count = journey.Api.Requests;
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(new { op = "inspect", eventId }));
        Assert.Equal(count, journey.Api.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateAuditDetailsCannotSurviveSwitchingOrEnteringPrivacyMode(bool switchEnvironment)
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var state = await journey.Start();
        var searchId = state.GetProperty("searchId").GetGuid();
        var eventId = state.GetProperty("events")[0].GetProperty("id").GetGuid();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        journey.Api.DelayDetail = release;
        var pending = journey.Audit(new { op = "inspect", searchId, eventId });
        await journey.Api.DetailStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        journey.Identity.NextChoice = (Other, false);
        var changed = switchEnvironment
            ? journey.Call("connect", new { method = "connectionString", scope = journey.Scope, live = true, remember = false })
            : journey.Audit(new { op = "privacy", enabled = true });
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        var fresh = await changed.WaitAsync(TimeSpan.FromSeconds(5));
        if (switchEnvironment)
            Assert.NotEqual(journey.Scope, fresh.GetProperty("active").GetGuid());
        else
        {
            Assert.True(fresh.GetProperty("privacy").GetBoolean());
            Assert.Equal(JsonValueKind.Null, fresh.GetProperty("detail").ValueKind);
            Assert.DoesNotContain(eventId.ToString(), fresh.GetRawText());
        }
    }

    [Fact]
    public async Task CallerMismatchBeforeFieldReadClosesTheAffectedSession()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var state = await journey.Start();
        var searchId = state.GetProperty("searchId").GetGuid();
        var eventId = state.GetProperty("events")[0].GetProperty("id").GetGuid();
        journey.Api.Caller = Guid.NewGuid();
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(new { op = "inspect", searchId, eventId }));
        Assert.Equal(0, journey.Api.DetailReads);
        AssertEmpty(await journey.Call("session", new { }));
    }

    private static JsonElement Field(JsonElement list, string name) =>
        Assert.Single(list.EnumerateArray(), item => item.GetProperty("field").GetString() == name);

    private sealed class AuditJourney(string candidate) : IDisposable
    {
        public DirectoryInfo Folder { get; } = Directory.CreateTempSubdirectory("studio-audit-journey-");
        public Identity Identity { get; } = new("Metadata");
        public AuditTransport Api { get; private set; } = new();
        public Guid Scope { get; private set; }
        public bool ConfirmReveal { get; set; } = true;
        public Func<string,bool>? AnswerReveal { get; set; }
        public List<string> Confirmations { get; } = [];
        public List<string> SaveRequests { get; } = [];
        public Action? BeforeSave { get; set; }
        private DesktopSession? session;

        public async Task Connect()
        {
            session = new DesktopSession(candidate, Identity, new HttpClient(Api))
            {
                Owner = 1, AuditEnabled = true, AuditDirectory = Folder.FullName,
                AuditSave = (owner, extension, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    Assert.Equal((nint)1, owner);
                    Assert.Contains(extension, new[] { "json", "csv", "xlsx", "pdf" });
                    SaveRequests.Add(extension);
                    BeforeSave?.Invoke();
                    return Task.FromResult<string?>(Path.Combine(Folder.FullName, "report." + extension));
                },
                AuditConfirm = (owner, prompt, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    Assert.Equal((nint)1, owner);
                    Assert.Contains("account", prompt);
                    Assert.Contains(Environment.ResourceOrigin.Host, prompt);
                    Assert.DoesNotContain(PrivateAuditValue, prompt);
                    Confirmations.Add(prompt);
                    return Task.FromResult(AnswerReveal?.Invoke(prompt) ?? ConfirmReveal);
                }
            };
            var state = await Call("connect", new { method = "microsoft", live = true, remember = false });
            Scope = state.GetProperty("active").GetGuid();
        }

        public async Task Restart()
        {
            session!.Dispose();
            Api = new AuditTransport();
            await Connect();
        }

        public async Task<JsonElement> Call(string action, object body, bool reveal = false)
        {
            var response = await session!.RunAsync(action, JsonSerializer.SerializeToElement(body, JsonSerializerOptions.Web));
            var json = JsonSerializer.SerializeToElement(response, JsonSerializerOptions.Web);
            if (!reveal) Assert.DoesNotContain(PrivateAuditValue, json.GetRawText());
            foreach (var value in new[] { Marker, "Sensitive label", AuditActor.ToString() })
                Assert.DoesNotContain(value, json.GetRawText());
            return json;
        }

        public Task<JsonElement> Audit(object body)
        {
            var request = JsonSerializer.SerializeToElement(body, JsonSerializerOptions.Web)
                .EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            request.Add("scope", JsonSerializer.SerializeToElement(Scope));
            return Call("audit", request);
        }
        public Task<JsonElement> Start() => Audit(new
        {
            op = "start", query = new { table = "account", recordId = AuditAccount, from = AuditDay, to = AuditDay.AddDays(1) }
        });
        public Task<JsonElement> EnableFieldReveal() => Audit(new
        {
            op = "settings",
            settings = new { hidden = Array.Empty<string>(), visible = Array.Empty<string>(), reveal = "field", autoTrace = false }
        });
        public async Task Reveal(Guid searchId, Guid eventId)
        {
            var original = await Call("audit", new
            {
                op = "reveal", scope = Scope, searchId, eventId, field = "emailaddress1"
            }, reveal: true);
            var field = Field(original.GetProperty("detail").GetProperty("changes"), "emailaddress1");
            Assert.Equal(1, original.GetProperty("detail").GetProperty("revealedCount").GetInt32());
            Assert.Equal(PrivateAuditValue, field.GetProperty("after").GetString());
            Assert.False(field.GetProperty("masked").GetBoolean());
        }
        public Task<JsonElement> Save(Guid searchId, params Guid[] eventIds) =>
            Audit(new { op = "save", searchId, name = "Credit review", notes = PrivateNote, eventIds, snapshot = true });
        public Task<JsonElement> Preview(Guid searchId, params Guid[] eventIds) =>
            Audit(new { op = "preview", searchId, eventIds, format = "JSON", profile = "standard" });
        public void Dispose()
        {
            session?.Dispose();
            foreach (var file in Folder.GetFiles()) file.Delete();
            Folder.Delete();
        }
    }

    private sealed class AuditTransport : HttpMessageHandler
    {
        public ConfigurationEvents? Configuration { get; set; }
        public bool IncludeCreation { get; set; }
        public bool ExtraRevealFields { get; set; }
        public bool SecureName { get; set; }
        private static readonly Guid Creation = Guid.NewGuid();
        public int Requests { get; private set; }
        public int ByIdReads { get; private set; }
        public int DetailReads { get; private set; }
        public bool DenyDetail { get; set; }
        public bool CurrentUnavailable { get; set; }
        public bool Purged { get; set; }
        public Guid Caller { get; set; } = User;
        public TaskCompletionSource? DelayDetail { get; set; }
        public TaskCompletionSource DetailStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer " + Marker, request.Headers.Authorization?.ToString());
            var url = request.RequestUri!;
            Assert.Equal(Environment.ApiOrigin.Authority, url.Authority);
            var path = Uri.UnescapeDataString(url.PathAndQuery);
            const string root = "/api/data/v9.2/";
            static Task<HttpResponseMessage> Json(object value) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = JsonContent.Create(value, options: JsonSerializerOptions.Default) });
            static object Summary(Guid id) => new
            {
                auditid = id, createdon = AuditDay.AddHours(id == Creation ? 8 : id == FirstEvent ? 9 : 12),
                objecttypecode = "account", _objectid_value = AuditAccount, _userid_value = AuditActor,
                operation = id == Creation ? 1 : 2, action = id == Creation ? 1 : 2, transactionid = AuditTransaction
            };
            if (path == root + "WhoAmI") return Json(new { OrganizationId = Org, UserId = Caller });
            if (path.StartsWith(root + "EntityDefinitions(LogicalName='account')?", StringComparison.Ordinal))
                return Json(new
                {
                    LogicalName = "account", EntitySetName = "accounts", PrimaryIdAttribute = "accountid",
                    PrimaryNameAttribute = "name", IsAuditEnabled = new { Value = true },
                    Attributes = new[]
                    {
                        new { LogicalName = "accountid", AttributeType = "Uniqueidentifier", IsSecured = false, IsValidForRead = true },
                        new { LogicalName = "name", AttributeType = "String", IsSecured = SecureName, IsValidForRead = true },
                        new { LogicalName = "description", AttributeType = "Memo", IsSecured = false, IsValidForRead = true },
                        new { LogicalName = "new_secured", AttributeType = "String", IsSecured = true, IsValidForRead = true },
                        new { LogicalName = "creditlimit", AttributeType = "Money", IsSecured = false, IsValidForRead = true },
                        new { LogicalName = "emailaddress1", AttributeType = "String", IsSecured = false, IsValidForRead = true }
                    }
                });
            if (path.StartsWith($"{root}accounts({AuditAccount})?$select=", StringComparison.Ordinal))
            {
                Assert.Contains("creditlimit", path);
                Assert.DoesNotContain("name", path);
                return CurrentUnavailable ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)) :
                    Json(new { accountid = AuditAccount, creditlimit = 7200, emailaddress1 = PrivateAuditValue });
            }
            if (Configuration != null && path.StartsWith(root + "audits", StringComparison.Ordinal))
                return Task.FromResult(Configuration.Respond(path));
            if (path.StartsWith(root + "audits?", StringComparison.Ordinal))
            {
                Assert.Contains($"_objectid_value eq {AuditAccount}", path);
                Assert.Contains("objecttypecode eq 'account'", path);
                Assert.Contains("createdon ge ", path);
                Assert.Contains("createdon lt ", path);
                Assert.DoesNotContain("changedata", path);
                if (IncludeCreation)
                    return Json(new { value = new[] { Summary(SecondEvent), Summary(FirstEvent), Summary(Creation) } });
                return Json(new { value = new[] { Summary(SecondEvent), Summary(FirstEvent) } });
            }
            if (IncludeCreation && path == $"{root}audits({Creation})/Microsoft.Dynamics.CRM.RetrieveAuditDetails")
                return Json(new
                {
                    AuditDetail = new Dictionary<string, object>
                    {
                        ["@odata.type"] = "#Microsoft.Dynamics.CRM.AttributeAuditDetail",
                        ["NewValue"] = new { creditlimit = 11, name = PrivateAuditValue }
                    }
                });
            var id = path.Contains(FirstEvent.ToString(), StringComparison.Ordinal) ? FirstEvent : SecondEvent;
            Assert.StartsWith($"{root}audits({id})", path);
            if (path.Contains("?$select=", StringComparison.Ordinal))
            {
                ByIdReads++;
                return Purged ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)) : Json(Summary(id));
            }
            Assert.EndsWith("/Microsoft.Dynamics.CRM.RetrieveAuditDetails", path);
            DetailReads++;
            if (DenyDetail) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            if (DelayDetail != null) DetailStarted.TrySetResult();
            if (ExtraRevealFields)
                return AfterDelayAsync(new
                {
                    AuditDetail = new Dictionary<string, object>
                    {
                        ["@odata.type"] = "#Microsoft.Dynamics.CRM.AttributeAuditDetail",
                        ["OldValue"] = new { emailaddress1 = PrivateAuditValue, name = "First demo" },
                        ["NewValue"] = new { emailaddress1 = PrivateAuditValue, name = "Second demo",
                            creditlimit = 7200, new_secured = "Sensitive label", new_unknown = "Sensitive label",
                            description = "Sensitive label…" }
                    }
                });
            return AfterDelayAsync(new
            {
                AuditDetail = new Dictionary<string, object>
                {
                    ["@odata.type"] = "#Microsoft.Dynamics.CRM.AttributeAuditDetail",
                    ["OldValue"] = new { creditlimit = IncludeCreation ? (id == FirstEvent ? 11 : 22) : (id == FirstEvent ? 1000 : 2500), emailaddress1 = PrivateAuditValue },
                    ["NewValue"] = new Dictionary<string, object>
                    {
                        ["creditlimit"] = IncludeCreation ? (id == FirstEvent ? 22 : 33) : (id == FirstEvent ? 2500 : 5500),
                        ["creditlimit@OData.Community.Display.V1.FormattedValue"] = "Sensitive label",
                        ["emailaddress1"] = PrivateAuditValue
                    }
                }
            });

            async Task<HttpResponseMessage> AfterDelayAsync(object value)
            {
                // Simulate a server that finishes a successful response even after cancellation.
                if (DelayDetail != null) await DelayDetail.Task.WaitAsync(TimeSpan.FromSeconds(5));
                return await Json(value);
            }
        }
    }
}
