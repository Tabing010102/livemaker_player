using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Player.Diagnostics;

internal sealed partial class VariableInspector
{
    private enum Relation { Equal, NotEqual, Less, AtMost, Greater, AtLeast, Between }
    private readonly record struct NumericCondition(Relation Op, double A, double B = 0)
    {
        public bool Matches(double n) => Op switch { Relation.Equal => n == A, Relation.NotEqual => n != A, Relation.Less => n < A,
            Relation.AtMost => n <= A, Relation.Greater => n > A, Relation.AtLeast => n >= A, _ => n >= A && n <= B };

        public static NumericCondition? Parse(string search)
        {
            if (search.Length == 0) return null;
            // Fold only the condition grammar. An incomplete expression still searches the original text verbatim.
            string folded = string.Create(search.Length, search, static (dest, src) =>
            {
                for (int i = 0; i < src.Length; i++) dest[i] = src[i] is >= '０' and <= '９' or '＞' or '＜' or '＝' or '！' or '．' or '－' ? (char)(src[i] - 0xfee0) : src[i];
            });
            var s = folded.AsSpan().Trim(); int dots = s.IndexOf("..", StringComparison.Ordinal);
            if (dots >= 0) return Number(s[..dots], out var a) && Number(s[(dots + 2)..], out var b) ? new(Relation.Between, Math.Min(a, b), Math.Max(a, b)) : null;
            var (op, skip) = s switch
            {
                ['>', '=', ..] => (Relation.AtLeast, 2), ['<', '=', ..] => (Relation.AtMost, 2),
                ['!', '=', ..] or ['<', '>', ..] => (Relation.NotEqual, 2), ['≠', ..] => (Relation.NotEqual, 1),
                ['>', ..] => (Relation.Greater, 1), ['<', ..] => (Relation.Less, 1), ['=', ..] => (Relation.Equal, 1), _ => (Relation.Equal, 0)
            };
            return Number(s[skip..], out var n) ? new(op, n) : null;

            static bool Number(ReadOnlySpan<char> token, out double n)
            {
                token = token.Trim(); n = 0;
                var digits = token.StartsWith('-') ? token[1..] : token;
                if (digits.IsEmpty || !char.IsAsciiDigit(digits[^1]) || digits.ContainsAnyExcept("0123456789.")) return false;
                return double.TryParse(token, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n) && double.IsFinite(n);
            }
        }
    }

    private static bool Numeric(LmValue v) => v.Type is OperandType.Integer or OperandType.Float;
    private sealed class Criteria(BrowserQuery q, VariableTranslationIndex? index)
    {
        private readonly NumericCondition? condition = NumericCondition.Parse(q.Search);
        public bool CanMatchName => q.Search.Length > 0 && condition is null && q.Match != VarMatch.Value;
        public bool Name(string name) => CanMatchName && name.Contains(q.Search, StringComparison.OrdinalIgnoreCase);
        public bool Type(VarType type) => q.Type == VarType.All || q.Type == type || q.Parent is not null && q.Type is VarType.Array or VarType.Table;
        public bool ElementName(Root root, int flat, string[] fieldAliases, bool parentName)
        {
            if (parentName || !CanMatchName) return parentName;
            string address = root.Address + Subscript(root, flat);
            if (Name(address)) return true;
            if (root.Table is not { } t) return false;
            int col = flat % t.Fields.Count;
            return Name(t.Fields[col].Name) || Name(fieldAliases[col]) || Name(address + " " + t.Fields[col].Name);
        }
        private bool Value(LmValue v) => q.Match != VarMatch.Name && (condition is { } c ? Numeric(v) && c.Matches(v.AsFloat()) : v.Type switch
        {
            OperandType.Boolean => bool.TryParse(q.Search, out var b) && v.AsBool() == b,
            OperandType.String => index?.Matches(v.AsString(), q.Search, q.Text) ?? v.AsString().Contains(q.Search, StringComparison.OrdinalIgnoreCase), _ => false
        });
        public bool Scalar(LmValue v, bool name, LmValue? before = null) => Type(v.Type switch { OperandType.Float => VarType.Float,
            OperandType.Boolean => VarType.Boolean, OperandType.String => VarType.String, _ => VarType.Integer }) &&
            (q.Search.Length == 0 || name || Value(v)) && (q.Compare == VarCompare.All || before is { } old && Compare(v, old));
        private bool Compare(LmValue v, LmValue old)
        {
            bool numbers = Numeric(v) && Numeric(old);
            bool equal = numbers ? v.AsFloat().Equals(old.AsFloat()) : v == old;
            return q.Compare switch { VarCompare.Changed => !equal, VarCompare.Unchanged => equal, VarCompare.Increased => numbers && v.AsFloat() > old.AsFloat(),
                VarCompare.Decreased => numbers && v.AsFloat() < old.AsFloat(), _ => true };
        }
    }
}
