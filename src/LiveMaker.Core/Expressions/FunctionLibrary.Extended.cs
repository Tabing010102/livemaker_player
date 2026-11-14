using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Text;

namespace LiveMaker.Core.Expressions;

public sealed partial class FunctionLibrary
{
    private LmValue? InvokeExtended(CalcFunction function, IReadOnlyList<FunctionArgument> args)
    {
        LmValue V(int n) => n < args.Count ? args[n].Value : LmValue.Zero;
        switch (function)
        {
            case CalcFunction.PushVar: runtime.Variables.PushValues(args.Select(a => a.Value.AsString())); return true;
            case CalcFunction.PopVar: runtime.Variables.PopValues(); return true;
            case CalcFunction.HanToZen: return LegacyWidthConverter.ToWide(V(0).AsString());
            case CalcFunction.ZenToHan: return LegacyWidthConverter.ToNarrow(V(0).AsString());
            case CalcFunction.EncodeDate: return new DateTime(V(0).AsInt(), V(1).AsInt(), V(2).AsInt()).ToOADate();
            case CalcFunction.EncodeTime:
                var time = new TimeOnly(V(0).AsInt(), V(1).AsInt(), V(2).AsInt());
                return time.Ticks / (double)TimeSpan.TicksPerDay;
            case CalcFunction.DecodeDate:
                var date = DateTime.FromOADate(V(0).AsFloat()); args[1].Set(date.Year); args[2].Set(date.Month); args[3].Set(date.Day); return 0;
            case CalcFunction.DecodeTime:
                var clock = DateTime.FromOADate(V(0).AsFloat()); args[1].Set(clock.Hour); args[2].Set(clock.Minute); args[3].Set(clock.Second); return 0;
            case CalcFunction.GetYear: return DateTime.FromOADate(V(0).AsFloat()).Year;
            case CalcFunction.GetMonth: return DateTime.FromOADate(V(0).AsFloat()).Month;
            case CalcFunction.GetDay: return DateTime.FromOADate(V(0).AsFloat()).Day;
            case CalcFunction.GetHour: return DateTime.FromOADate(V(0).AsFloat()).Hour;
            case CalcFunction.GetMin: return DateTime.FromOADate(V(0).AsFloat()).Minute;
            case CalcFunction.GetSec: return DateTime.FromOADate(V(0).AsFloat()).Second;
            case CalcFunction.GetWeek: return (int)DateTime.FromOADate(V(0).AsFloat()).DayOfWeek + 1;
            case CalcFunction.GetWeekStr: return DateTime.FromOADate(V(0).AsFloat()).DayOfWeek.ToString();
            case CalcFunction.GetWeekJStr: return "日月火水木金土"[(int)DateTime.FromOADate(V(0).AsFloat()).DayOfWeek].ToString();
            default: return null;
        }
    }
}
