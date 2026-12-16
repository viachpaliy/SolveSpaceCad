using System.Globalization;
using SolveSpace.Sketch.Solver;

namespace SolveSpaceCad.Model;

/// <summary>
/// The expression parser of src/expr.cpp (ExprParser): numbers, + - * /, parentheses,
/// sqrt, square, sin, cos, asin, acos (in degrees), pi, and the named parameters in scope.
/// It builds the package's <see cref="Expr"/> trees.
/// </summary>
public static class ExpressionParser
{
    public static readonly string[] Reserved = { "sqrt", "square", "sin", "cos", "asin", "acos", "pi" };

    public static Expr Parse(string input, IReadOnlyDictionary<string, uint> names, Sketch sk,
                             out string error, out int namesUsed)
    {
        var p = new P { S = input ?? "", Names = names, Sk = sk };
        error = null; namesUsed = 0;
        try {
            Expr e = p.ParseSum();
            p.SkipSpace();
            if(p.I < p.S.Length) throw new FormatException($"Unexpected character '{p.S[p.I]}'");
            namesUsed = p.Used;
            return e;
        } catch(FormatException ex) {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>The expression of a constraint, with the names of its group.</summary>
    public static Expr Parse(Sketch sk, uint group, string text, out string error)
    {
        Group g = sk.GetGroupOrNull(group);
        if(g == null) { error = "no group"; return null; }
        return Parse(text, g.ParamNames, sk, out error, out _);
    }

    public static Expr ParseRelation(Sketch sk, uint group, string text, out string error)
    {
        Group g = sk.GetGroupOrNull(group);
        if(g == null) { error = "no group"; return null; }
        return ParseRelation(text, g.ParamNames, sk, out error, out _);
    }

    public static Expr ParseRelation(string text, IReadOnlyDictionary<string, uint> names, Sketch sk,
                                     out string error, out int namesUsed)
    {
        namesUsed = 0;
        int eq = text.IndexOf('=');
        if(eq < 0 || eq != text.LastIndexOf('=')) {
            error = "A relation must have exactly one '='";
            return null;
        }
        string left = text[..eq], right = text[(eq + 1)..];
        if(left.Trim().Length == 0 || right.Trim().Length == 0) {
            error = "A relation must have an expression on each side of the '='";
            return null;
        }
        Expr l = Parse(left, names, sk, out error, out int ul);
        if(l == null) return null;
        Expr r = Parse(right, names, sk, out error, out int ur);
        if(r == null) return null;
        namesUsed = ul + ur;
        return l.Minus(r);
    }

    /// <summary>Parse a plain number or expression with no names (as typed into a dimension).</summary>
    public static Expr ParseConstant(string text) => Parse(text, null, null, out _, out _);

    sealed class P
    {
        public string S;
        public int I;
        public IReadOnlyDictionary<string, uint> Names;
        public Sketch Sk;
        public int Used;

        public void SkipSpace() { while(I < S.Length && char.IsWhiteSpace(S[I])) I++; }
        char Peek() { SkipSpace(); return I < S.Length ? S[I] : '\0'; }

        public Expr ParseSum()
        {
            Expr e = ParseProduct();
            while(true) {
                char c = Peek();
                if(c == '+') { I++; e = e.Plus(ParseProduct()); }
                else if(c == '-') { I++; e = e.Minus(ParseProduct()); }
                else return e;
            }
        }

        Expr ParseProduct()
        {
            Expr e = ParseUnary();
            while(true) {
                char c = Peek();
                if(c == '*') { I++; e = e.Times(ParseUnary()); }
                else if(c == '/') { I++; e = e.Div(ParseUnary()); }
                else return e;
            }
        }

        Expr ParseUnary()
        {
            char c = Peek();
            if(c == '-') { I++; return ParseUnary().Negate(); }
            if(c == '(') {
                I++;
                Expr e = ParseSum();
                if(Peek() != ')') throw new FormatException("Expected ')'");
                I++;
                return e;
            }
            if(char.IsDigit(c) || c == '.') return ParseNumber();
            if(char.IsLetter(c)) {
                int st = I;
                while(I < S.Length && char.IsLetterOrDigit(S[I])) I++;
                string w = S[st..I];
                switch(w) {
                    case "sqrt": return ParseUnary().Sqrt();
                    case "square": { Expr a = ParseUnary(); return a.Times(a); }
                    case "sin": return ParseUnary().Times(Expr.From(Math.PI / 180)).Sin();
                    case "cos": return ParseUnary().Times(Expr.From(Math.PI / 180)).Cos();
                    case "asin": return ParseUnary().ASin().Times(Expr.From(180 / Math.PI));
                    case "acos": return ParseUnary().ACos().Times(Expr.From(180 / Math.PI));
                    case "pi": return Expr.From(Math.PI);
                }
                if(Names != null && Sk != null && Names.TryGetValue(w, out uint hp)) {
                    var p = Sk.GetParamOrNull(hp);
                    if(p != null) { Used++; return Expr.From(p); }
                }
                throw new FormatException($"'{w}' is not a valid variable, function or constant");
            }
            if(c == '\0') throw new FormatException("Expected an operand");
            throw new FormatException($"'{c}' is not a valid operator");
        }

        Expr ParseNumber()
        {
            var sb = new System.Text.StringBuilder();
            while(I < S.Length) {
                char c = S[I];
                if(c == '_') { I++; continue; }
                if(char.IsDigit(c) || c == '.' || c == 'e' || c == 'E') { sb.Append(c); I++; continue; }
                if((c == '-' || c == '+') && sb.Length > 0 && (sb[^1] == 'e' || sb[^1] == 'E')) { sb.Append(c); I++; continue; }
                break;
            }
            string s = sb.ToString();
            if(!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                throw new FormatException($"'{s}' is not a valid number");
            return Expr.From(d);
        }
    }
}
