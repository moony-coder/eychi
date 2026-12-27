using System.Text.Json;
using System.Text.RegularExpressions;
namespace Eychi.Services;

/// <summary>Rules for writing into the Excel or Word the user already has open.</summary>
public static class LiveOfficeRules
{
    public const int MaxRows = 100, MaxCols = 30, MaxCells = 500, MaxText = 20_000;

    /// <summary>"B3" → (row 3, column 2).</summary>
    public static (int Row, int Col) Cell(string a1)
    {
        var m = Regex.Match(a1.Trim().ToUpperInvariant(), @"^([A-Z]{1,3})([1-9][0-9]{0,6})$");
        if (!m.Success) throw new ToolException("'start' must be one cell such as A1 or C12.");
        int col = m.Groups[1].Value.Aggregate(0, (n, c) => n * 26 + (c - 'A' + 1)), row = int.Parse(m.Groups[2].Value);
        if (col > 16384 || row > 1_048_576) throw new ToolException("That cell is outside the sheet.");
        return (row, col);
    }

    public static string Name(int row, int col)
    {
        var s = "";
        for (; col > 0; col = (col - 1) / 26) s = (char)('A' + (col - 1) % 26) + s;
        return s + row;
    }

    private static readonly Regex Dangerous = new(@"(WEBSERVICE|FILTERXML|HYPERLINK|IMAGE|IMPORT\w*|RTD|CALL|REGISTER(\.ID)?|EXEC|STOCKHISTORY|ENCODEURL|INDIRECT|SQL\.REQUEST|EVALUATE|(?<![A-Z])PY|TRANSLATE|DETECTLANGUAGE|CUBE\w+)\s*\(|\||\[|\\\\|https?:|ftp:|file:|smb:|mailto:", RegexOptions.IgnoreCase);

    /// <summary>A number stays a number. Text that Excel would run as a formula is stored as text, unless it is a real "=" formula that reaches nothing outside the workbook.</summary>
    public static object Value(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
        var s = v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ValueKind == JsonValueKind.Null ? "" : v.ToString();
        if (s.Length > 8000) throw new ToolException("A cell is too long.");
        if (s.StartsWith('='))
        {
            if (Dangerous.IsMatch(s)) throw new ToolException($"This formula is not allowed (it can reach outside the workbook): {Arg.Cut(s, 60)}");
            return s;
        }
        // keep "007", "+998901234567" and "-x" exactly as written
        bool leadingZero = s.Length > 1 && s[0] == '0' && s.All(char.IsAsciiDigit);
        return leadingZero || (s.Length > 0 && s[0] is '+' or '-' or '@' or '\'') ? "'" + s : s;
    }

    public static object[][] Grid(JsonElement[] rows)
    {
        if (rows.Length == 0) throw new ToolException("'rows' is empty.");
        var grid = rows.Select(r => r.ValueKind == JsonValueKind.Array ? r.EnumerateArray().Select(Value).ToArray() : [Value(r)]).ToArray();
        if (grid.Length > MaxRows) throw new ToolException($"Write at most {MaxRows} rows at a time.");
        if (grid.Any(r => r.Length > MaxCols) || grid.Sum(r => r.Length) is > MaxCells or 0) throw new ToolException($"Write 1-{MaxCells} cells, at most {MaxCols} columns, at a time.");
        return grid;
    }
}
