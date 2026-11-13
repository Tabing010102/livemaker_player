using System.Globalization;
using System.Text;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Expressions;

/// <summary>Manual calc.html builtins. Mutating arguments retain their lvalues.</summary>
public sealed class FunctionLibrary(ExpressionRuntime runtime)
{
    public uint RandomState { get; set; } = 0x4c4d3301;
    public LmValue Invoke(CalcFunction function, IReadOnlyList<FunctionArgument> arguments)
    {
        LmValue V(int n, LmValue? fallback = null) => n < arguments.Count ? arguments[n].Value : fallback ?? LmValue.Zero;
        string S(int n, string fallback = "") => V(n, LmValue.From(fallback)).AsString();
        int I(int n, int fallback = 0) => V(n, LmValue.From(fallback)).AsInt();
        bool B(int n, bool fallback = false) => V(n, LmValue.From(fallback)).AsBool();
        FunctionArgument A(int n) => n < arguments.Count ? arguments[n] : throw new ExpressionEvaluationException($"{function} requires argument {n + 1}.");
        switch (function)
        {
            case CalcFunction.Int: return I(0);
            case CalcFunction.Float: return V(0).AsFloat();
            case CalcFunction.Not: return !B(0);
            case CalcFunction.Abs: return unchecked((int)Math.Abs((long)I(0)));
            case CalcFunction.Fabs: return Math.Abs(V(0).AsFloat());
            case CalcFunction.Min: return Math.Min(I(0), I(1));
            case CalcFunction.Max: return Math.Max(I(0), I(1));
            case CalcFunction.Fmin: return Math.Min(V(0).AsFloat(), V(1).AsFloat());
            case CalcFunction.Fmax: return Math.Max(V(0).AsFloat(), V(1).AsFloat());
            case CalcFunction.Sin: return Math.Sin(V(0).AsFloat());
            case CalcFunction.Cos: return Math.Cos(V(0).AsFloat());
            case CalcFunction.Tan: return Math.Tan(V(0).AsFloat());
            case CalcFunction.ArcSin: return Math.Asin(V(0).AsFloat());
            case CalcFunction.ArcCos: return Math.Acos(V(0).AsFloat());
            case CalcFunction.ArcTan: return Math.Atan(V(0).AsFloat());
            case CalcFunction.ArcTan2: return Math.Atan2(V(0).AsFloat(), V(1).AsFloat());
            case CalcFunction.Hypot: return double.Hypot(V(0).AsFloat(), V(1).AsFloat());
            case CalcFunction.Random:
                var state = RandomState; state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                RandomState = state; return I(0) > 0 ? (int)(state % (uint)I(0)) : 0;
            case CalcFunction.IntToStr: return I(0).ToString("D" + Math.Clamp(I(1), 0, 1024).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            case CalcFunction.IntToHex: return I(0).ToString("X" + Math.Clamp(I(1), 0, 1024).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            case CalcFunction.StrToIntDef: return LmValue.ParseInt(S(0), I(1));
            case CalcFunction.StrToFloatDef: return double.TryParse(S(0), NumberStyles.Float, CultureInfo.InvariantCulture, out var real) ? real : V(1).AsFloat();
            case CalcFunction.Length: return runtime.Bytes.Length(S(0));
            case CalcFunction.JLength: return LegacyByteView.JLength(S(0));
            case CalcFunction.Copy: return runtime.Bytes.Copy(S(0), I(1), I(2, int.MaxValue));
            case CalcFunction.JCopy: return LegacyByteView.JCopy(S(0), I(1), I(2, int.MaxValue));
            case CalcFunction.Delete: A(0).Set(runtime.Bytes.Delete(S(0), I(1), I(2, int.MaxValue))); return 0;
            case CalcFunction.JDelete: A(0).Set(LegacyByteView.JDelete(S(0), I(1), I(2, int.MaxValue))); return 0;
            case CalcFunction.Insert: A(1).Set(runtime.Bytes.Insert(S(0), S(1), I(2))); return 0;
            case CalcFunction.JInsert: A(1).Set(LegacyByteView.JInsert(S(0), S(1), I(2))); return 0;
            case CalcFunction.Pos: return runtime.Bytes.Pos(S(0), S(1));
            case CalcFunction.JPos: return LegacyByteView.JPos(S(0), S(1));
            case CalcFunction.FixStr: return LegacyByteView.FixStr(S(0));
            case CalcFunction.CompareStr: return string.Compare(S(0), S(1), StringComparison.Ordinal);
            case CalcFunction.CompareText: return string.Compare(S(0), S(1), StringComparison.OrdinalIgnoreCase);
            case CalcFunction.LowerCase: return S(0).ToLowerInvariant();
            case CalcFunction.UpperCase: return S(0).ToUpperInvariant();
            case CalcFunction.Trim: return Trim(S(0), false);
            case CalcFunction.JTrim: return Trim(S(0), true);
            case CalcFunction.StringReplace: return Replace(S(0), S(1), S(2), B(3), B(4));
            case CalcFunction.StringOfChar:
                var character = LegacyByteView.JCopy(S(0), 1, 1);
                return string.Concat(Enumerable.Repeat(character, Math.Clamp(I(1), 0, 1_000_000)));
            case CalcFunction.Chr: return runtime.Encoding.GameEncoding.GetString([(byte)I(0)]);
            case CalcFunction.Ord: return S(0).Length == 0 ? 0 : runtime.Encoding.GameEncoding.GetBytes(LegacyByteView.JCopy(S(0), 1, 1))[0];
            case CalcFunction.AddDelimiter: return S(1).Length == 0 ? "" : S(1) + S(0);
            case CalcFunction.IsDelimiter:
                var at = runtime.Bytes.Copy(S(1), I(2), 1);
                return at.Length == 1 && S(0).Contains(at, StringComparison.Ordinal);
            case CalcFunction.IsPathDelimiter: return runtime.Bytes.Copy(S(0), I(1), 1) == "\\";
            case CalcFunction.AddBackSlash: return S(0).EndsWith('\\') ? S(0) : S(0) + "\\";
            case CalcFunction.ExtractFileName: return S(0)[(S(0).LastIndexOfAny(['/', '\\', ':']) + 1)..];
            case CalcFunction.ExtractFilePath: return S(0)[..(S(0).LastIndexOfAny(['/', '\\', ':']) + 1)];
            case CalcFunction.ExtractFileExt: return Extension(S(0));
            case CalcFunction.ChangeFileExt: return S(0)[..(S(0).Length - Extension(S(0)).Length)] + S(1);
            case CalcFunction.VarExists: return runtime.Resolve(S(0)) is not null;
            case CalcFunction.GetVarType: return (int)V(0).Type;
            case CalcFunction.AssignTemp:
                if (runtime.Variables.Find(S(0)) is null) return false;
                runtime.TempVariable = S(0); return true;
            case CalcFunction.Calc:
                runtime.Evaluator.Evaluate(S(0)); return true;
            case CalcFunction.SetArray: A(0).RequireArray().Resize(arguments.Skip(1).Select(a => a.Value.AsInt()).ToArray()); return 0;
            case CalcFunction.GetArraySize:
                var array = A(0).Reference?.Variable;
                return array is null ? A(0).Values.Count : arguments.Count < 2 ? array.Count
                    : (uint)I(1) < array.Dimensions.Count ? array.Dimensions[^(I(1) + 1)] : 0;
            case CalcFunction.AddArray:
                var append = A(0).RequireArray(); append.Replace(append.Values.Concat(A(1).Values).ToArray()); return append.Count;
            case CalcFunction.InsertArray:
                var insert = A(0).RequireArray(); var list = insert.Values.ToList(); list.InsertRange(Math.Clamp(I(1), 0, list.Count), A(2).Values.ToArray()); insert.Replace(list); return insert.Count;
            case CalcFunction.DeleteArray:
                var delete = A(0).RequireArray(); var items = delete.Values.ToList(); var start = Math.Clamp(I(1), 0, items.Count);
                items.RemoveRange(start, Math.Clamp(I(2), 0, items.Count - start)); delete.Replace(items); return delete.Count;
            case CalcFunction.TrimArray:
                var trim = A(0).RequireArray(); var removed = V(1, LmValue.Default(trim.Type)).ConvertTo(trim.Type);
                trim.Replace(trim.Values.Where(v => v != removed).ToArray()); return trim.Count;
            case CalcFunction.UniqueArray:
                var unique = A(0).RequireArray(); unique.Replace(unique.Values.Distinct().ToArray()); return unique.Count;
            case CalcFunction.CopyArray:
                A(0).RequireArray().Replace(A(1).Values.ToArray()); return 0;
            case CalcFunction.CopyMem:
                var target = A(0).RequireArray(); var source = A(1).RequireArray();
                if (target.Type != source.Type || target.Count != source.Count) throw new ExpressionEvaluationException("CopyMem requires matching type and size.");
                for (var i = 0; i < target.Count; i++) target.Set(source.Get(i), i); return 0;
            case CalcFunction.FillMem:
                var fill = A(0).RequireArray(); for (var i = 0; i < fill.Count; i++) fill.Set(V(1), i); return 0;
            case CalcFunction.ArrayToString: return string.Join(S(1, "\r\n"), A(0).Values.Select(v => v.AsString()));
            case CalcFunction.StringToArray: A(1).RequireArray().Replace(Split(S(0), arguments.Count > 2 ? S(2) : null).Select(LmValue.From)); return 0;
            case CalcFunction.IndexOfStr:
                for (var i = 0; i < A(0).Values.Count; i++)
                {
                    var comparison = B(2, true) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                    var candidate = A(0).Values[i].AsString();
                    if (B(3) ? candidate.Contains(S(1), comparison) : string.Equals(candidate, S(1), comparison)) return i;
                }
                return -1;
            case CalcFunction.SortStr:
                var sort = A(0).RequireArray(); var sorted = sort.Values.ToArray();
                Array.Sort(sorted, (a, b) => (B(2) ? a.AsFloat().CompareTo(b.AsFloat()) : string.Compare(a.AsString(), b.AsString(), StringComparison.Ordinal)) * (B(1) ? -1 : 1));
                sort.Replace(sorted); return 0;
            case CalcFunction.FileExists: return runtime.Files?.Exists(S(0)) ?? false;
            case CalcFunction.LoadTextFile:
                if (runtime.Files?.Exists(S(1)) != true) return false;
                A(0).RequireArray().Replace(EventGlyph.SplitParameters(runtime.Encoding.DecodeText(runtime.Files.ReadAllBytes(S(1)))).Select(LmValue.From)); return true;
            case CalcFunction.DBCreateTable: return runtime.Database.Create(S(0), B(1));
            case CalcFunction.DBGetTableCount: return runtime.Database.Tables.Count;
            case CalcFunction.DBGetTable:
                if ((uint)I(0) >= runtime.Database.Tables.Count) return false;
                var table = runtime.Database.Tables[I(0)]; A(1).Set(table.Name); A(2).Set(table.IsStatus); return true;
            case CalcFunction.DBDeleteTable: return runtime.Database.Delete(arguments.Count == 0 ? null : S(0));
            case CalcFunction.DBSetActive: return runtime.Database.Activate(S(0));
            case CalcFunction.DBGetActive: return runtime.Database.Active?.Name ?? "";
            case CalcFunction.DBRecordCount: return (arguments.Count == 0 ? runtime.Database.Active : runtime.Database.Find(S(0)))?.Records.Count ?? -1;
            case CalcFunction.DBLoadTsvFile:
                if (runtime.Database.Active is not { } active || runtime.Files?.Exists(S(0)) != true) return false;
                active.LoadTsv(runtime.Encoding.DecodeText(runtime.Files.ReadAllBytes(S(0))), runtime.Bytes); return true;
            case CalcFunction.DBDirectGetStr:
            case CalcFunction.DBDirectGetInt:
            case CalcFunction.DBDirectGetFloat:
            case CalcFunction.DBDirectGetBool:
                var found = runtime.Database.Find(S(0))?.DirectGet(A(1).Values, A(2).Values, B(3), B(4), S(5)) ?? V(6);
                return found.ConvertTo(function switch { CalcFunction.DBDirectGetStr => OperandType.String, CalcFunction.DBDirectGetFloat => OperandType.Float, CalcFunction.DBDirectGetBool => OperandType.Boolean, _ => OperandType.Integer });
            default: return runtime.HostFunction?.Invoke(function, arguments) ?? runtime.Unimplemented(function);
        }
    }
    public static IReadOnlyList<string> Split(string text, string? delimiters)
    {
        if (delimiters is null) return EventGlyph.SplitParameters(text);
        if (text.Length == 0) return [];
        if (delimiters.Length == 0) return [text];
        var parts = text.Split(delimiters.ToCharArray());
        return parts.Length > 0 && parts[^1].Length == 0 ? parts[..^1] : parts;
    }
    private static string Extension(string path)
    {
        var dot = path.LastIndexOf('.'); return dot > path.LastIndexOfAny(['/', '\\', ':']) ? path[dot..] : "";
    }
    private static string Trim(string value, bool fullWidth)
    {
        var start = 0; var end = value.Length;
        bool Space(char c) => c <= ' ' || fullWidth && c == '\u3000';
        while (start < end && Space(value[start])) start++;
        while (end > start && Space(value[end - 1])) end--;
        return value[start..end];
    }
    private static string Replace(string value, string search, string replacement, bool all, bool ignoreCase)
    {
        if (search.Length == 0) return value;
        var result = new StringBuilder(); var p = 0;
        do
        {
            var index = value.IndexOf(search, p, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if (index < 0) break;
            result.Append(value.AsSpan(p, index - p)).Append(replacement); p = index + search.Length;
        } while (all);
        return result.Append(value.AsSpan(p)).ToString();
    }
    public static LmValue DefaultResult(CalcFunction function) => function is CalcFunction.GetSaveCaption or CalcFunction.GetItem
        or CalcFunction.GetWeekStr or CalcFunction.GetWeekJStr or CalcFunction.SelectDirectory ? LmValue.Empty : LmValue.Zero;
}
