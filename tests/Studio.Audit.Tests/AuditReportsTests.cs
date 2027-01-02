using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;
using Studio.Dataverse;
using Xunit;

namespace Studio.Audit.Tests;

public sealed class AuditReportsTests
{
    private static readonly Guid Record = Guid.NewGuid(), Actor = Guid.NewGuid(), Transaction = Guid.NewGuid();
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-02-19T13:04:05.1234567+01:00");
    private static readonly AuditEvent First = new(Guid.NewGuid(), Start, "account", Record,
        Actor, null, 2, 2, Transaction);
    private static readonly Evidence[] Selected =
    [
        new(First, new("AttributeAuditDetail",
        [
            new("creditlimit", new("number", "123456789"), new("string", "private@example.invalid", "PrivateName")),
            new("=HYPERLINK(\"https://example.invalid\")", null, new("lookup", Actor.ToString(), "PrivateName")),
            new("\t+SUM(1,2)", null, null),
            new("address1_city", new("string","Private city"), new("masked", null))
        ]) { Partial = true }),
        new(First with { AuditId = Guid.NewGuid(), CreatedOn = Start.AddSeconds(65), Operation = 3 }, null)
    ];

    [Theory]
    [InlineData("JSON", "standard")]
    [InlineData("CSV", "standard")]
    [InlineData("Excel", "standard")]
    [InlineData("PDF", "standard")]
    [InlineData("JSON", "technical")]
    [InlineData("CSV", "technical")]
    [InlineData("Excel", "technical")]
    [InlineData("PDF", "technical")]
    public void PreviewAndFilesContainOnlyThePermittedEvidence(string format, string profile)
    {
        var preview = AuditReports.Preview(Selected, format, profile);
        var bytes = AuditReports.Render(Selected, format, profile);
        var parsed = format switch
        {
            "Excel" => ReadWorkbook(bytes),
            "CSV" => ReadCsv(bytes),
            "PDF" => ReadPdf(bytes, 1),
            _ => ReadJson(bytes)
        };
        foreach (var text in new[] { preview, parsed })
        {
            foreach (var expected in new[] { "creditlimit", "address1_city", "Update", "Delete",
                "Partial", "Details unavailable", "T+00:01:05", "Record 1", "Actor 1", "Transaction 1" })
                Assert.Contains(expected, text);
            foreach (var forbidden in new[] { "123456789", "PrivateName", "Private city", "example.invalid",
                "HYPERLINK", "SUM(", Actor.ToString() })
                Assert.DoesNotContain(forbidden, text);
            foreach (var identifier in new[] { "2026-02-19T12:04:05.1234567Z", Record.ToString(),
                Transaction.ToString(), First.AuditId.ToString(), Selected[1].Event.AuditId.ToString() })
                Assert.Equal(profile == "technical", text.Contains(identifier, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void PdfPaginatesWithoutLosingTheLastEventOrItsCoverage()
    {
        var evidence = Enumerable.Range(0, 80)
            .Select(index => new Evidence(First with { AuditId = Guid.NewGuid(), CreatedOn = Start.AddMinutes(index) }, null))
            .ToArray();
        var text = ReadPdf(AuditReports.Render(evidence, "PDF", "technical"), 2);
        Assert.Contains(evidence[^1].Event.AuditId.ToString(), text);
        Assert.Equal(80, Regex.Count(text, "Details unavailable"));
    }

    [Fact]
    public void UnknownFormatsAndProfilesAndEmptyEvidenceCannotRender()
    {
        Assert.Throws<ArgumentException>(() => AuditReports.Render(Selected, "HTML", "standard"));
        Assert.Throws<ArgumentException>(() => AuditReports.Preview(Selected, "JSON", "raw"));
        Assert.Throws<ArgumentException>(() => AuditReports.Render([], "PDF", "technical"));
    }

    private static string ReadJson(byte[] bytes)
    {
        using var json = JsonDocument.Parse(bytes);
        var rows = json.RootElement.GetProperty("rows");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.True(json.RootElement.GetProperty("valuesMasked").GetBoolean());
        Assert.Equal(3, json.RootElement.EnumerateObject().Count());
        return string.Join("\n", rows.EnumerateArray().SelectMany(row =>
            row.EnumerateObject().Select(cell => cell.Value.GetString())));
    }

    private static string ReadCsv(byte[] bytes)
    {
        using var parser = new TextFieldParser(new MemoryStream(bytes));
        parser.SetDelimiters(",");
        var headers = parser.ReadFields()!;
        var rows = new List<string>();
        while (!parser.EndOfData)
        {
            var cells = parser.ReadFields()!;
            Assert.Equal(headers.Length, cells.Length);
            Assert.All(cells, cell => Assert.False("=+-@".Contains(cell.TrimStart().FirstOrDefault())));
            rows.Add(string.Join(" ", cells));
        }
        Assert.Equal(2, rows.Count);
        return string.Join("\n", rows);
    }

    private static string ReadWorkbook(byte[] bytes)
    {
        using var workbook = new ZipArchive(new MemoryStream(bytes));
        var parts = workbook.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var stream = entry.Open();
            return XDocument.Load(stream);
        });
        Assert.Equal(new[] { "[Content_Types].xml", "_rels/.rels", "xl/_rels/workbook.xml.rels",
            "xl/styles.xml", "xl/workbook.xml", "xl/worksheets/sheet1.xml" }.Order(), parts.Keys.Order());
        XNamespace sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var worksheet = parts["xl/worksheets/sheet1.xml"];
        Assert.Equal(3, worksheet.Descendants(sheet + "row").Count());
        Assert.All(worksheet.Descendants(sheet + "c"), cell => Assert.Equal("inlineStr", (string?)cell.Attribute("t")));
        Assert.Empty(worksheet.Descendants(sheet + "f"));
        Assert.Empty(worksheet.Descendants(sheet + "hyperlink"));
        var all = string.Join("\n", parts.Values);
        Assert.DoesNotContain("External", all);
        Assert.DoesNotContain("hidden", all, StringComparison.OrdinalIgnoreCase);
        return all;
    }

    private static string ReadPdf(byte[] bytes, int minimumPages)
    {
        var raw = Encoding.ASCII.GetString(bytes);
        Assert.StartsWith("%PDF-", raw);
        Assert.EndsWith("%%EOF\n", raw);
        Assert.DoesNotContain("/JavaScript", raw);
        Assert.DoesNotContain("/URI", raw);
        Assert.DoesNotContain("/Metadata", raw);
        var start = int.Parse(Regex.Match(raw, @"startxref\n(\d+)").Groups[1].Value);
        var xref = raw[start..].Split('\n');
        Assert.Equal("xref", xref[0]);
        var count = int.Parse(xref[1].Split(' ')[1]);
        for (var index = 1; index < count; index++)
        {
            var offset = int.Parse(xref[index + 2][..10]);
            Assert.StartsWith($"{index} 0 obj", raw[offset..]);
        }
        Assert.True(Regex.Count(raw, @"/Type /Page\b") >= minimumPages);
        return string.Join("\n", Regex.Matches(raw, @"\(([^()]*)\) Tj").Select(match => match.Groups[1].Value));
    }
}
