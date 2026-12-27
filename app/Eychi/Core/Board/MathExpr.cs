using System.Globalization;
namespace Eychi.Services;

/// <summary>
/// "2x+1", "x^2-4", "3sin(x)" → a function of x. A small parser of our own: the text comes from speech and the AI, so nothing is ever
/// executed as code, and length and nesting are limited. Returns null for anything it does not fully understand.
/// </summary>
public static class MathExpr
{
    private static readonly Dictionary<string, Func<double, double>> Functions = new(StringComparer.Ordinal)
    {
        ["sin"] = Math.Sin, ["cos"] = Math.Cos, ["tan"] = Math.Tan, ["tg"] = Math.Tan, ["sqrt"] = Math.Sqrt, ["abs"] = Math.Abs,
        ["ln"] = Math.Log, ["log"] = Math.Log10, ["lg"] = Math.Log10, ["exp"] = Math.Exp,
    };

    public static Func<double, double>? Compile(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 80) return null;
        var s = text.ToLowerInvariant().Replace(" ", "").Replace('−', '-').Replace("²", "^2").Replace("³", "^3").Replace("π", "pi").Replace(',', '.');
        if (s.StartsWith("y=", StringComparison.Ordinal)) s = s[2..];
        var p = new Parser(s);
        var f = p.Sum(0);
        return f != null && p.End ? f : null;
    }

    private sealed class Parser(string s)
    {
        private int _i;
        public bool End => _i >= s.Length;
        private char Peek => _i < s.Length ? s[_i] : '\0';

        public Func<double, double>? Sum(int depth)
        {
            var left = Product(depth);
            while (left != null && Peek is '+' or '-')
            {
                char op = s[_i++];
                var right = Product(depth);
                if (right == null) return null;
                var a = left;
                left = op == '+' ? x => a(x) + right(x) : x => a(x) - right(x);
            }
            return left;
        }

        private Func<double, double>? Product(int depth)
        {
            var left = Unary(depth);
            while (left != null)
            {
                char op = Peek;
                bool implied = char.IsLetterOrDigit(op) || op == '('; // 2x, 3(x+1), 2sin(x)
                if (op is not ('*' or '/' or '·' or '×' or ':') && !implied) break;
                if (!implied) _i++;
                var right = Unary(depth);
                if (right == null) return null;
                var a = left;
                left = op is '/' or ':' ? x => a(x) / right(x) : x => a(x) * right(x);
            }
            return left;
        }

        private Func<double, double>? Unary(int depth)
        {
            if (++depth > 24) return null;
            if (Peek == '-') { _i++; var v = Unary(depth); return v == null ? null : x => -v(x); }
            if (Peek == '+') { _i++; return Unary(depth); }
            var b = Atom(depth);
            if (b == null || Peek != '^') return b;
            _i++;
            var e = Unary(depth);
            return e == null ? null : x => Math.Pow(b(x), e(x));
        }

        private Func<double, double>? Atom(int depth)
        {
            if (Peek == '(')
            {
                _i++;
                var v = Sum(depth);
                if (v == null || Peek != ')') return null;
                _i++;
                return v;
            }
            int start = _i;
            if (char.IsAsciiDigit(Peek) || Peek == '.')
            {
                while (char.IsAsciiDigit(Peek) || Peek == '.') _i++;
                return double.TryParse(s.AsSpan(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? _ => n : null;
            }
            foreach (var (name, fn) in Functions)
                if (string.CompareOrdinal(s, _i, name, 0, name.Length) == 0)
                {
                    _i += name.Length;
                    if (Peek != '(') return null;
                    var arg = Atom(depth);
                    return arg == null ? null : x => fn(arg(x));
                }
            if (string.CompareOrdinal(s, _i, "pi", 0, 2) == 0) { _i += 2; return _ => Math.PI; }
            if (Peek == 'x') { _i++; return x => x; }
            if (Peek == 'e') { _i++; return _ => Math.E; }
            return null;
        }
    }
}
