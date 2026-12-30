using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio.Dataverse;

/// <summary>
/// Best-effort masking of bounded trace text. This cannot recognize arbitrary customer-specific data.
/// Apply before display and disable detail access wherever the policy requires stronger guarantees.
/// </summary>
public static class TraceMask
{
    private const string Redacted = "[redacted]";
    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    // Remove the rest of a credential line as the value may contain spaces or multiple quoted segments.
    private static readonly Regex KeyValue = new("""
        \b(?:authorization|proxy-authorization|cookie|set-cookie|user[ _-]?id|[a-z]*password|pwd|(?:client[ _-]?)?secret|(?:access[ _-]?|id[ _-]?|refresh[ _-]?)?token|(?:api|account|subscription|private|sharedaccess)[ _-]?key|sig(?:nature)?|credential|(?:full|first|last)[ _-]?name|address[12]?|e[ _-]?mail(?:address[123]?)?|phone|mobilephone|telephone[123]?)["']?[ \t]*[:=][^\r\n]*
        """, Options, Timeout);
    private static readonly Regex Auth = new(@"\b(?:bearer|basic)[ \t]+[^\r\n]+|\beyJ[\w-]+\.[\w-]+\.[\w.-]*", Options, Timeout);
    private static readonly Regex GuidValue = new(@"\b[0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12}\b", Options, Timeout);
    private static readonly Regex Email = new(@"[\w.!#$%&'*+/=?^_{|}~-]+@[\w.-]+", Options, Timeout);
    private static readonly Regex Phone = new(@"(?:\+|\()?\d(?:[ .()/\-]*\d){7,}\b", Options, Timeout);

    public static string Mask(string text)
    {
        const int limit = 128 * 1024;
        if (text.Length > limit || Encoding.UTF8.GetByteCount(text) > limit) return Redacted;
        var clean = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is not ('\r' or '\n' or '\t') &&
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format)
                continue;
            clean.Append(rune);
        }

        try
        {
            var result = KeyValue.Replace(clean.ToString(), Redacted);
            result = Auth.Replace(result, Redacted);
            result = Email.Replace(result, Redacted);
            result = GuidValue.Replace(result, Redacted);
            result = Phone.Replace(result, Redacted);
            return Encoding.UTF8.GetByteCount(result) <= limit ? result : Redacted;
        }
        catch (RegexMatchTimeoutException)
        {
            return Redacted;
        }
    }
}
