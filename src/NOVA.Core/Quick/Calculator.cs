using System.Globalization;

namespace Nova.Core.Quick;

/// <summary>Calculadora del lanzador: + - * / ^ ( ), 15% de 200, sqrt(2), pi… Acepta coma o punto decimal.</summary>
public ref struct Calculator
{
    ReadOnlySpan<char> s; int i; int depth;

    public static bool TryEvaluate(string text, out double value)
    {
        value = 0;
        var t = text.Trim().TrimStart('=').ToLowerInvariant().Replace(" de ", "*").Replace(" ", "").Replace('×', '*').Replace('÷', '/').Replace('−', '-');
        if (t.Length == 0 || !t.Any(char.IsDigit) && !t.Contains("pi")) return false;
        var c = new Calculator { s = t };
        try { value = c.Sum(); return c.i == t.Length && double.IsFinite(value); }
        catch (FormatException) { return false; }
    }

    readonly char Peek => i < s.Length ? s[i] : '\0';
    bool Eat(char c) { if (Peek != c) return false; i++; return true; }

    double Sum() { var v = Product(); while (true) { if (Eat('+')) v += Product(); else if (Eat('-')) v -= Product(); else return v; } }
    double Product() { var v = Unary(); while (true) { if (Eat('*')) v *= Unary(); else if (Eat('/')) v /= Unary(); else return v; } }
    double Unary() { if (++depth > 200) throw new FormatException(); var v = Eat('-') ? -Unary() : Eat('+') ? Unary() : Power(); depth--; return v; }
    double Power() { var v = Postfix(); return Eat('^') ? Math.Pow(v, Unary()) : v; }
    double Postfix() { var v = Atom(); while (Eat('%')) v /= 100; return v; }

    double Atom()
    {
        if (Eat('(')) { var v = Sum(); return Eat(')') ? v : throw new FormatException(); }
        int start = i;
        if (char.IsLetter(Peek))
        {
            while (char.IsLetter(Peek)) i++;
            var name = s[start..i].ToString();
            if (name == "pi") return Math.PI;
            if (name == "e") return Math.E;
            if (!Eat('(')) throw new FormatException();
            var x = Sum();
            if (!Eat(')')) throw new FormatException();
            return name switch
            {
                "sqrt" or "raiz" => Math.Sqrt(x), "sin" or "sen" => Math.Sin(x), "cos" => Math.Cos(x), "tan" => Math.Tan(x), "ln" => Math.Log(x),
                "log" => Math.Log10(x), "abs" => Math.Abs(x), "round" => Math.Round(x), _ => throw new FormatException(),
            };
        }
        while (char.IsAsciiDigit(Peek) || Peek is '.' or ',') i++;
        return double.TryParse(s[start..i].ToString().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : throw new FormatException();
    }
}
