// Binary field ordering and version gates follow pylivemaker command.py, GPL-3.0-or-later.
namespace LiveMaker.Core.Formats.Lsb;

internal enum FieldKind { String, Byte, UInt32, Label, Expression, Expressions, Pair, Text, Components }
internal sealed record CommandField(string Name, FieldKind Kind = FieldKind.Expression, uint MinimumVersion = 103);

internal static class CommandSchema
{
    private static CommandField E(string name, uint version = 103) => new(name, FieldKind.Expression, version);
    private static CommandField S(string name) => new(name, FieldKind.String);
    private static CommandField B(string name) => new(name, FieldKind.Byte);
    private static CommandField U(string name, uint version = 103) => new(name, FieldKind.UInt32, version);
    private static CommandField A(string name) => new(name, FieldKind.Expressions);
    private static readonly CommandField Page = new("Page", FieldKind.Label);
    private static readonly CommandField Components = new("Components", FieldKind.Components);

    private static readonly CommandField[][] Schemas = CreateSchemas();

    public static IEnumerable<CommandField> Fields(CommandType type, uint version)
    {
        if ((int)type >= Schemas.Length) throw new InvalidDataException($"Unknown command ID {(byte)type}.");
        return Schemas[(int)type].Where(field => version >= field.MinimumVersion);
    }

    private static CommandField[][] CreateSchemas()
    {
        var result = new CommandField[64][];
        void Set(CommandField[] fields, params CommandType[] commands)
        {
            foreach (var command in commands) result[(int)command] = fields;
        }
        Set([], CommandType.Else, CommandType.ClrHist, CommandType.Terminate, CommandType.DoEvent,
            CommandType.ClrRead, CommandType.IFDEF, CommandType.IFNDEF, CommandType.ENDIF);
        Set([E("Calc")], CommandType.If, CommandType.Elseif, CommandType.Exit, CommandType.Calc, CommandType.WhileInit);
        Set([S("Name")], CommandType.Label, CommandType.VarDel, CommandType.Comment);
        Set([Page, E("Calc")], CommandType.Jump);
        Set([Page, S("Result"), E("Calc"), A("Params")], CommandType.Call);
        Set([E("Calc"), E("Time"), E("StopEvent", 107)], CommandType.Wait);
        Set([Components], CommandType.BoxNew, CommandType.ImgNew, CommandType.MesNew, CommandType.Timer,
            CommandType.Movie, CommandType.Cinema, CommandType.Caption, CommandType.Menu, CommandType.Button,
            CommandType.ParticleNew, CommandType.FireNew, CommandType.Sound, CommandType.EditNew, CommandType.MemoNew,
            CommandType.MapImgNew, CommandType.WaveNew, CommandType.TileNew, CommandType.SliderNew,
            CommandType.ScrollbarNew, CommandType.GaugeNew, CommandType.CGCaption, CommandType.PrevMenuNew);
        Set([E("Wipe"), E("Time"), E("Reverse"), E("Act"), A("Targets"), E("Delete"), new("Param", FieldKind.Pair),
            E("Source", 101), E("StopEvent", 107), E("DifferenceOnly", 117)], CommandType.Flip);
        Set([S("Name"), B("Type"), E("InitVal"), B("Scope")], CommandType.VarNew);
        Set([E("ObjName"), E("ObjProp"), S("VarName")], CommandType.GetProp);
        Set([E("ObjName"), E("ObjProp"), E("Value")], CommandType.SetProp);
        Set([E("Name")], CommandType.ObjDel);
        Set([new("Text", FieldKind.Text), E("Target"), E("Hist"), E("Wait"), E("StopEvent", 107)], CommandType.TextIns);
        Set([E("Target"), E("Time"), E("Wait"), E("StopEvent", 107)], CommandType.MovieStop);
        Set([E("Target")], CommandType.MenuClose, CommandType.TextClr, CommandType.MediaPlay);
        Set([E("Target"), E("Index"), E("Count"), E("CutBreak"), E("FormatName", 111)], CommandType.CallHist);
        Set([E("Calc"), U("End")], CommandType.While, CommandType.Break);
        Set([E("Calc"), U("Start")], CommandType.WhileLoop, CommandType.Continue);
        Set([E("No"), S("Page"), U("Label", 105), E("Caption")], CommandType.GameSave);
        Set([E("No")], CommandType.GameLoad);
        Set([Page, B("AllClear")], CommandType.PCReset, CommandType.Reset);
        Set([E("Name"), E("ObjName"), E("ObjProp"), E("Value"), E("Time"), E("MoveType"), E("Paused", 108)], CommandType.PropMotion);
        Set([E("Name"), E("Target", 111)], CommandType.FormatHist);
        Set([Components, E("Act"), A("Targets")], CommandType.SaveCabinet, CommandType.LoadCabinet);
        return result;
    }
}
