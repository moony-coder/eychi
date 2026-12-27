// Ported from openSkydive/bridge/openskydive_bridge/redact.py at fdd52e9a4b2fffcce89407aaf7065aeb835677df. Modified for Eychi.
// Apache-2.0, see third_party/openSkydive-LICENSE.
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Keeps model keys, tokens and proxy passwords out of the logs.</summary>
public static class Redact
{
    private const string Token = @"(?=[A-Za-z._~+/=-]{0,256}[0-9])[A-Za-z0-9._~+/=-]{16,}";
    private static readonly Regex[] Shapes =
    [
        new(@"(?i)(\bbearer[ \t]+)" + Token),
        new(@"()(?<![\w-])sk-(?=[A-Za-z_-]{0,256}[0-9])[A-Za-z0-9_-]{16,}"),
        new(@"()(?<![\w-])AIza[A-Za-z0-9_-]{20,}"),
        new(@"()(?<![\w-])gsk_[A-Za-z0-9_-]{20,}"),
        new(@"(?i)((?<![a-z0-9])(?:[a-z0-9]{1,32}[_-]){0,6}(?:api)?(?:key|token|secret)[""']?[ \t]*[=:][ \t]*[""']?)" + Token),
        new(@"(://[^/\s:@]+:)[^/\s@]+(?=@)"),
    ];

    public static string Scrub(string text) => Shapes.Aggregate(text, (t, shape) => shape.Replace(t, "${1}[redacted]"));
}
