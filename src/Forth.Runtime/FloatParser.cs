using System.Globalization;

namespace Forth.Runtime;

/// <summary>Parses floating-point numbers the two ways Forth 2012 allows.</summary>
public static class FloatParser
{
    /// <summary>
    /// A float literal in source text: <c>[sign] digits [. digits] E [sign] [digits]</c>, such as
    /// <c>1E</c>, <c>1.5e3</c> or <c>-2E-1</c>. The exponent marker is required, so <c>1.5</c>
    /// stays a double-cell integer.
    /// </summary>
    public static bool TryParseLiteral(string s, out double value)
    {
        value = 0;
        int i = 0;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
        int digits = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        if (i == digits) return false;
        if (i < s.Length && s[i] == '.')
        {
            i++;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        }
        if (i >= s.Length || (s[i] != 'E' && s[i] != 'e')) return false;
        int mantEnd = i;
        i++;
        int expStart = i;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        if (i != s.Length) return false;
        return Build(s[..mantEnd], s[expStart..], out value);
    }

    /// <summary>
    /// The text accepted by <c>&gt;FLOAT</c>: a significand with an optional exponent, where the
    /// exponent marker is E, e, D or d with an optional sign, or a sign alone. A string of
    /// blanks converts to zero.
    /// </summary>
    public static bool TryParseToFloat(string s, out double value)
    {
        value = 0;
        if (s.Trim(' ').Length == 0) return true;
        int i = 0;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
        int intStart = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        int intDigits = i - intStart;
        int fracDigits = 0;
        if (i < s.Length && s[i] == '.')
        {
            i++;
            int fs = i;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            fracDigits = i - fs;
        }
        if (intDigits + fracDigits == 0) return false;
        int mantEnd = i;
        string exp = "";
        if (i < s.Length)
        {
            char c = s[i];
            if (c is 'E' or 'e' or 'D' or 'd')
            {
                i++;
            }
            else if (c is not ('+' or '-'))
            {
                return false;
            }
            int es = i;
            if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            if (i != s.Length) return false;
            exp = s[es..];
        }
        return Build(s[..mantEnd], exp, out value);
    }

    private static bool Build(string mantissa, string exponent, out double value)
    {
        if (mantissa.EndsWith('.')) mantissa += "0";
        if (mantissa.StartsWith('.') || mantissa.StartsWith("-.") || mantissa.StartsWith("+."))
            mantissa = mantissa.Replace(".", "0.");
        if (exponent is "" or "+" or "-") exponent = "0";
        return double.TryParse(mantissa + "E" + exponent, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
