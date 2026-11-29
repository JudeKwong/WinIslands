using System;
using System.Globalization;
using System.Linq;

namespace WinIslands.Services;

/// <summary>
/// #34 launcher pure logic: arithmetic evaluation and unit conversion.
/// A tiny recursive-descent parser replaces DataTable.Compute, so every keystroke
/// stays allocation-light and runs without reflection on the UI thread.
/// </summary>
public static class LauncherMath
{
    private static readonly char[] Operators = { '+', '-', '*', '/', '%' };

    public static bool TryCalculate(string? query, out string result)
    {
        result = "";
        var expr = Normalize(query);
        if (expr.Length is < 3 or > 80) return false;
        if (!expr.Any(char.IsDigit)) return false;
        if (expr.IndexOfAny(Operators) < 0) return false;
        try
        {
            var parser = new Parser(expr);
            var value = parser.ParseExpression();
            parser.EnsureEnd();
            if (double.IsNaN(value) || double.IsInfinity(value)) return false;
            result = value.ToString("0.############", CultureInfo.InvariantCulture);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string Normalize(string? query)
    {
        var s = (query ?? "").Trim();
        if (s.StartsWith('=')) s = s[1..].Trim();
        // Accept full-width input from Chinese IMEs.
        return s.Replace('＋', '+').Replace('－', '-').Replace('×', '*').Replace('÷', '/')
                .Replace('（', '(').Replace('）', ')').Replace('％', '%');
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;

        public Parser(string s) => _s = s;

        public void EnsureEnd()
        {
            Skip();
            if (_i != _s.Length) throw new FormatException("trailing input");
        }

        public double ParseExpression()
        {
            var value = ParseTerm();
            while (true)
            {
                Skip();
                if (Take('+')) value += ParseTerm();
                else if (Take('-')) value -= ParseTerm();
                else return value;
            }
        }

        private double ParseTerm()
        {
            var value = ParseUnary();
            while (true)
            {
                Skip();
                if (Take('*')) value *= ParseUnary();
                else if (Take('/'))
                {
                    var divisor = ParseUnary();
                    if (divisor == 0) throw new DivideByZeroException();
                    value /= divisor;
                }
                else if (Take('%'))
                {
                    var divisor = ParseUnary();
                    if (divisor == 0) throw new DivideByZeroException();
                    value %= divisor;
                }
                else return value;
            }
        }

        private double ParseUnary()
        {
            Skip();
            if (Take('-')) return -ParseUnary();
            if (Take('+')) return ParseUnary();
            return ParsePrimary();
        }

        private double ParsePrimary()
        {
            Skip();
            if (Take('('))
            {
                var value = ParseExpression();
                Skip();
                if (!Take(')')) throw new FormatException("missing )");
                return value;
            }

            var start = _i;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
            if (start == _i) throw new FormatException("number expected");
            return double.Parse(_s.AsSpan(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

        private bool Take(char c)
        {
            if (_i < _s.Length && _s[_i] == c) { _i++; return true; }
            return false;
        }
    }

    private static readonly Dictionary<string, (string Dim, double Factor)> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mm"] = ("len", 0.001), ["cm"] = ("len", 0.01), ["m"] = ("len", 1), ["km"] = ("len", 1000),
        ["in"] = ("len", 0.0254), ["ft"] = ("len", 0.3048), ["yd"] = ("len", 0.9144), ["mi"] = ("len", 1609.344),
        ["g"] = ("mass", 1), ["kg"] = ("mass", 1000), ["lb"] = ("mass", 453.59237), ["oz"] = ("mass", 28.349523125),
        ["ml"] = ("vol", 0.001), ["l"] = ("vol", 1), ["gal"] = ("vol", 3.785411784),
        ["kmh"] = ("speed", 1), ["mph"] = ("speed", 1.609344), ["m/s"] = ("speed", 3.6),
    };

    public static bool TryConvertUnit(string? query, out string result)
    {
        result = "";
        if (string.IsNullOrWhiteSpace(query)) return false;
        var m = System.Text.RegularExpressions.Regex.Match(query,
            @"^\s*(-?\d+(?:\.\d+)?)\s*([a-zA-Z/°℃℉]+)\s*(?:to|in|→|转)\s*([a-zA-Z/°℃℉]+)\s*$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return false;
        var from = m.Groups[2].Value.Trim();
        var to = m.Groups[3].Value.Trim();
        double converted;
        if (IsTemp(from) && IsTemp(to))
        {
            var celsius = from.ToLowerInvariant() switch
            {
                "f" or "℉" => (value - 32) * 5 / 9,
                "k" => value - 273.15,
                _ => value,
            };
            converted = to.ToLowerInvariant() switch
            {
                "f" or "℉" => celsius * 9 / 5 + 32,
                "k" => celsius + 273.15,
                _ => celsius,
            };
        }
        else
        {
            if (!Units.TryGetValue(from, out var a) || !Units.TryGetValue(to, out var b) || a.Dim != b.Dim) return false;
            converted = value * a.Factor / b.Factor;
        }
        if (double.IsNaN(converted) || double.IsInfinity(converted)) return false;
        result = $"{value:0.############} {from} = {converted:0.############} {to}";
        return true;
    }

    private static bool IsTemp(string unit) => unit.ToLowerInvariant() is "c" or "f" or "k" or "℃" or "℉";
}
