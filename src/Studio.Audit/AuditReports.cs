using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace Studio.Audit;

/// <summary>
/// Project authorized evidence again at export time. Renderers receive only the cells
/// shown in preview. Never pass field values, labels, annotations or identity objects.
/// </summary>
public static class AuditReports
{
    private sealed record Report(string Profile, string[] Columns, List<string[]> Rows);

    public static string Preview(IReadOnlyList<Evidence> evidence, string format, string profile)
    {
        var report = Project(evidence, format, profile);
        var text = new StringBuilder($"Audit Explorer / {report.Profile} / {format}\nSelected evidence only. Field values masked.\n");
        foreach (var row in report.Rows)
        {
            text.AppendLine();
            for (var i = 0; i < row.Length; i++)
                text.Append(report.Columns[i]).Append("    ").AppendLine(row[i]);
        }
        return text.ToString();
    }

    public static byte[] Render(IReadOnlyList<Evidence> evidence, string format, string profile)
    {
        var report = Project(evidence, format, profile);
        return format switch
        {
            "JSON" => JsonSerializer.SerializeToUtf8Bytes(new
            {
                profile, valuesMasked = true,
                rows = report.Rows.Select(row => report.Columns.Zip(row).ToDictionary(cell => cell.First, cell => cell.Second))
            }),
            "CSV" => Csv(report),
            "Excel" => Excel(report),
            "PDF" => Pdf(report),
            _ => throw new ArgumentException("Unsupported report format.")
        };
    }

    private static Report Project(IReadOnlyList<Evidence> evidence, string format, string profile)
    {
        if (format is not ("PDF" or "Excel" or "JSON" or "CSV") || profile is not ("standard" or "technical"))
            throw new ArgumentException("Unsupported report format or profile.");
        if (evidence.Count is < 1 or > 5000)
            throw new ArgumentException("Select 1 to 5,000 events for the report.");
        var technical = profile == "technical";
        string[] columns = ["Event", "Elapsed", "Operation", "Table", "Record", "Actor", "Transaction", "Coverage", "Fields"];
        if (technical) columns = [.. columns, "UTC", "Audit ID", "Record ID", "Transaction ID"];
        var rows = new List<string[]>(evidence.Count);
        var records = new Dictionary<(string, Guid), int>();
        var actors = new Dictionary<Guid, int>();
        var transactions = new Dictionary<Guid, int>();
        var start = evidence.Min(item => item.Event.CreatedOn);
        var remaining = 2_000_000;
        foreach (var item in evidence.OrderBy(item => item.Event.CreatedOn))
        {
            var e = item.Event;
            var table = Name(e.Table);
            var elapsed = e.CreatedOn - start;
            var detail = item.Detail;
            var coverage = e.IsTableAuditChange ? "Table setting" : detail switch
            {
                null => "Details unavailable",
                { Partial: true } => "Partial details",
                { Changes.Count: > 0 } => "Field values masked",
                { Kind: "RelationshipAuditDetail" } => "Relationship event",
                { Kind: "ShareAuditDetail" or "RolePrivilegeAuditDetail" or "UserAccessAuditDetail" } => "Access event",
                _ => "No field details"
            };
            var fields = e.IsTableAuditChange ? "Not applicable" : detail is { Changes.Count: > 0 }
                ? string.Join(", ", detail.Changes.Select(change => Name(change.Field)).Distinct().Order(StringComparer.Ordinal))
                : "Unavailable";
            if (fields.Length > 32_000 || (remaining -= fields.Length) < 0)
                throw new ArgumentException("The selection has too many fields. Select fewer events.");
            string[] row =
            [
                FormattableString.Invariant($"Event {rows.Count + 1}"),
                FormattableString.Invariant($"T+{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"),
                e.OperationLabel, table,
                e.IsTableAuditChange ? "Not applicable" :
                    HasId(e.RecordId) && table != "Unavailable" ? Alias(records, (table, e.RecordId!.Value), "Record") : "Unavailable",
                HasId(e.ActorId) ? Alias(actors, e.ActorId!.Value, "Actor") : "Unavailable",
                HasId(e.TransactionId) ? Alias(transactions, e.TransactionId!.Value, "Transaction") : "None recorded",
                coverage, fields
            ];
            if (technical)
                row = [.. row, e.CreatedOn.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                    Id(e.AuditId), e.IsTableAuditChange ? "Not applicable" : Id(e.RecordId), Id(e.TransactionId)];
            rows.Add(row);
        }
        return new Report(technical ? "Internal technical" : "Standard", columns, rows);

        // Use the Dataverse logical-name alphabet. No spreadsheet operators, URLs,
        // line separators, markup or free text are permitted in these cells.
        static string Name(string? value) => value is { Length: > 0 and <= 128 } && char.IsAsciiLetter(value[0])
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? value : "Unavailable";
        static bool HasId(Guid? id) => id is Guid value && value != Guid.Empty;
        static string Id(Guid? id) => HasId(id) ? id!.Value.ToString("D") : "Unavailable";
        static string Alias<T>(Dictionary<T, int> aliases, T id, string label) where T : notnull
        {
            aliases.TryAdd(id, aliases.Count + 1);
            return FormattableString.Invariant($"{label} {aliases[id]}");
        }
    }

    private static byte[] Csv(Report report)
    {
        var text = new StringBuilder();
        foreach (var row in report.Rows.Prepend(report.Columns))
            text.AppendJoin(',', row.Select(cell => "\"" + cell.Replace("\"", "\"\"") + "\"")).Append("\r\n");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static byte[] Excel(Report report)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            Part("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Part("xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);
            Part("xl/workbook.xml", $"""
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="{report.Profile}" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            Part("xl/styles.xml", """
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <fonts count="2">
                    <font><sz val="11"/><name val="Calibri"/></font>
                    <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>
                  </fonts>
                  <fills count="3">
                    <fill><patternFill patternType="none"/></fill>
                    <fill><patternFill patternType="gray125"/></fill>
                    <fill><patternFill patternType="solid"><fgColor rgb="FF163B61"/><bgColor indexed="64"/></patternFill></fill>
                  </fills>
                  <borders count="1"><border/></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="2">
                    <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
                    <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
                  </cellXfs>
                  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """);
            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            using var sheet = XmlWriter.Create(Entry("xl/worksheets/sheet1.xml"), new XmlWriterSettings
                { CloseOutput = true, Encoding = new UTF8Encoding(false) });
            sheet.WriteStartElement("worksheet", ns);
            sheet.WriteRaw("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
            sheet.WriteStartElement("cols", ns);
            for (var i = 0; i < report.Columns.Length; i++)
            {
                var width = i switch { 3 or 7 => 28, 8 => 54, >= 9 => 42, _ => 19 };
                sheet.WriteRaw(FormattableString.Invariant($"""<col min="{i + 1}" max="{i + 1}" width="{width}" customWidth="1"/>"""));
            }
            sheet.WriteEndElement();
            sheet.WriteStartElement("sheetData", ns);
            int index = 0;
            foreach (var row in report.Rows.Prepend(report.Columns))
            {
                index++;
                sheet.WriteStartElement("row", ns);
                sheet.WriteAttributeString("r", XmlConvert.ToString(index));
                for (var i = 0; i < row.Length; i++)
                {
                    sheet.WriteStartElement("c", ns);
                    sheet.WriteAttributeString("r", (char)('A' + i) + XmlConvert.ToString(index));
                    sheet.WriteAttributeString("t", "inlineStr");
                    if (index == 1) sheet.WriteAttributeString("s", "1");
                    sheet.WriteStartElement("is", ns);
                    sheet.WriteElementString("t", ns, row[i]);
                    sheet.WriteEndElement();
                    sheet.WriteEndElement();
                }
                sheet.WriteEndElement();
            }
            sheet.WriteEndElement();
            sheet.WriteRaw(FormattableString.Invariant($"""<autoFilter ref="A1:{(char)('A' + report.Columns.Length - 1)}{index}"/>"""));
            sheet.WriteEndElement();

            Stream Entry(string name)
            {
                var part = archive.CreateEntry(name, CompressionLevel.Fastest);
                part.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                return part.Open();
            }
            void Part(string name, string xml)
            {
                using var stream = Entry(name);
                stream.Write(Encoding.UTF8.GetBytes(xml));
            }
        }
        return output.ToArray();
    }

    // A single font pair and a constrained ASCII text layout keep the file self-contained.
    // All object references and content lengths are derived from the final page streams.
    private static byte[] Pdf(Report report)
    {
        const int linesPerPage = 43;
        var pages = new List<string>();
        var page = new StringBuilder();
        var line = 0;
        foreach (var row in report.Rows)
        {
            var fields = Wrap(row[8]).ToArray();
            var table = Wrap(row[3]).ToArray();
            var height = 4 + table.Length + fields.Length + row.Length - 9;
            if (line > 0 && line + height > linesPerPage) FinishPage();

            Heading(row);
            foreach (var part in table) Detail("Table", part);
            Detail("Participants", $"{row[4]}    /    {row[5]}    /    {row[6]}");
            Detail("Coverage", row[7]);
            foreach (var part in fields) Detail("Fields", part);
            for (var i = 9; i < row.Length; i++) Detail(report.Columns[i], row[i]);
            line++;

            void Detail(string label, string value)
            {
                if (line >= linesPerPage)
                {
                    FinishPage();
                    Heading(row, "   /   continued");
                }
                var y = 720 - line++ * 15;
                Text(page, 42, y, 9, label, bold: true);
                Text(page, 140, y, 9, value);
            }
        }
        FinishPage();
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            FormattableString.Invariant($"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => FormattableString.Invariant($"{5 + i * 2} 0 R")))}] >>"),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>"
        };
        for (var i = 0; i < pages.Count; i++)
        {
            var body = new StringBuilder("0.08 0.21 0.36 rg\n0 756 595 86 re f\n1 1 1 rg\n");
            Text(body, 42, 806, 11, "Dataverse Studio    /    Audit Explorer", bold: true);
            Text(body, 42, 779, 18, report.Profile + " report", bold: true);
            body.Append("0.08 0.21 0.36 rg\n").Append(pages[i]);
            Text(body, 42, 39, 9, "Selected evidence only. Field values masked.");
            Text(body, 432, 39, 9, FormattableString.Invariant($"Page {i + 1} of {pages.Count}"));
            objects.Add(FormattableString.Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {6 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> >>"));
            objects.Add(FormattableString.Invariant($"<< /Length {body.Length} >>\nstream\n{body}endstream"));
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var positions = new List<int>();
        foreach (var obj in objects)
        {
            positions.Add(pdf.Length);
            pdf.Append(FormattableString.Invariant($"{positions.Count} 0 obj\n")).Append(obj).Append("\nendobj\n");
        }
        var start = pdf.Length;
        pdf.Append(FormattableString.Invariant($"xref\n0 {positions.Count + 1}\n0000000000 65535 f \n"));
        foreach (var position in positions)
            pdf.Append(FormattableString.Invariant($"{position:D10} 00000 n \n"));
        pdf.Append(FormattableString.Invariant($"trailer\n<< /Size {positions.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n"));
        return Encoding.ASCII.GetBytes(pdf.ToString());

        void FinishPage()
        {
            pages.Add(page.ToString());
            page.Clear();
            line = 0;
        }
        void Heading(string[] row, string suffix = "")
        {
            var y = 720 - line++ * 15;
            page.Append(FormattableString.Invariant($"0.91 0.95 0.98 rg\n36 {y - 4} 523 15 re f\n0.08 0.21 0.36 rg\n"));
            Text(page, 42, y, 10, $"{row[0]}     /     {row[1]}     /     {row[2]}{suffix}", bold: true);
        }
        static void Text(StringBuilder target, int x, int y, int size, string value, bool bold = false)
        {
            var literal = value.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
            target.Append(FormattableString.Invariant($"BT /F{(bold ? 1 : 2)} {size} Tf {x} {y} Td ({literal}) Tj ET\n"));
        }
        static IEnumerable<string> Wrap(string value)
        {
            const int width = 76;
            for (var offset = 0; offset < value.Length;)
            {
                var length = Math.Min(width, value.Length - offset);
                if (offset + length < value.Length)
                {
                    var separator = value.LastIndexOf(' ', offset + length - 1, length);
                    if (separator > offset) length = separator - offset + 1;
                }
                yield return value.Substring(offset, length).TrimEnd();
                offset += length;
            }
        }
    }
}
