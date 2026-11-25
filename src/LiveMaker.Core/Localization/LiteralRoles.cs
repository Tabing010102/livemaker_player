using LiveMaker.Core.Cinema;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Vm;

namespace LiveMaker.Core.Localization;

// Higher priority wins when one temporary flows into several consumers. Protected uses always win.
internal enum LiteralRole
{
    Other, Assign, Param, Property, Menu, Compare,
    NonText, ObjectName, VariableName, PropertyName, EventName, Resource, DatabaseKey, Code, StaticText, PreviewName, ParameterSelector, PropertyTag
}

internal static class LiteralRoles
{
    internal static bool Allowed(this LiteralRole role) => role <= LiteralRole.Compare;
    internal static LiteralRole Merge(this LiteralRole a, LiteralRole b) => (LiteralRole)Math.Max((int)a, (int)b);

    internal static LiteralRole Property(PropertyType? p) => p switch
    {
        PropertyType.PR_TEXT => LiteralRole.Property,
        PropertyType.PR_NAME or PropertyType.PR_PARENT => LiteralRole.ObjectName,
        PropertyType.PR_CURSOR or PropertyType.PR_FONTNAME => LiteralRole.Resource,
        { } id when id.ToString().Contains("SOURCE", StringComparison.Ordinal) => LiteralRole.Resource,
        { } id when id.ToString().StartsWith("PR_ON", StringComparison.Ordinal) => LiteralRole.EventName,
        _ => LiteralRole.NonText // unknown, numeric, map encodings and application-defined tags
    };

    internal static PropertyType? RuntimeProperty(Operand? operand) => operand switch
    {
        Operand.Integer i => PropertyDefaults.FromRuntimeId(i.Value),
        Operand.Variable v when Enum.TryParse<PropertyType>(v.Name.Text, out var p) && Enum.IsDefined(p) => p,
        _ => null
    };

    // Positional string contracts of FunctionLibrary{,.Database,.Extended} and LmVm{.Functions,.HostFunctions}.
    // No default 'all strings are text': numeric arguments, lvalues and unknown/new builtins stay protected.
    internal static LiteralRole Parameter(CalcFunction? f, int n, LiteralRole result, Operand? property) => f switch
    {
        CalcFunction.VarExists or CalcFunction.AssignTemp or CalcFunction.PushVar => LiteralRole.VariableName,
        CalcFunction.GetProp or CalcFunction.SetProp => n switch
        {
            0 => LiteralRole.ObjectName, 1 => LiteralRole.PropertyName, 2 when f == CalcFunction.SetProp => Property(RuntimeProperty(property)), _ => LiteralRole.NonText
        },
        CalcFunction.GetCinemaProp or CalcFunction.SetCinemaProp => n switch
        {
            0 or 1 => LiteralRole.ObjectName, 2 => LiteralRole.PropertyName,
            3 when property is Operand.Integer { Value: (int)CinemaProperty.COP_TEXT } or Operand.Variable { Name.Text: "COP_TEXT" } => LiteralRole.Property,
            _ => LiteralRole.NonText
        },
        CalcFunction.GetItem or CalcFunction.Exists or CalcFunction.InPrimary or CalcFunction.InCabinet or CalcFunction.DeleteObject
            or CalcFunction.GetHistoryCount or CalcFunction.GetHistoryMaxCount or CalcFunction.SetHistoryMaxCount
            or CalcFunction.GetImeOpened or CalcFunction.SetImeOpened or CalcFunction.ToClientX or CalcFunction.ToClientY
            or CalcFunction.ToScreenX or CalcFunction.ToScreenY when n == 0 => LiteralRole.ObjectName,
        CalcFunction.CreateObject when n is 1 or 2 => LiteralRole.ObjectName,
        CalcFunction.ListCompo when n == 2 => LiteralRole.ObjectName,
        CalcFunction.GetCheck or CalcFunction.SetCheck or CalcFunction.GetEnabled or CalcFunction.SetEnabled or CalcFunction.GetVisible
            or CalcFunction.SetVisible or CalcFunction.GetSelected or CalcFunction.SetSelected or CalcFunction.GetGroupIndex or CalcFunction.IndexOfMenu
            => n switch { 0 => LiteralRole.ObjectName, 1 => LiteralRole.Compare, _ => LiteralRole.NonText },
        CalcFunction.OpenUrl or CalcFunction.FileExists or CalcFunction.ExtractFile or CalcFunction.CopyFile or CalcFunction.LoadTextFile
            or CalcFunction.SetWallPaper or CalcFunction.SaveScreen or CalcFunction.SelectDirectory or CalcFunction.SelectOpenFile or CalcFunction.SelectSaveFile
            or CalcFunction.DBLoadTsvFile or CalcFunction.ExtractFileExt or CalcFunction.ExtractFileName or CalcFunction.ExtractFilePath
            or CalcFunction.ChangeFileExt or CalcFunction.IsPathDelimiter or CalcFunction.AddBackSlash => LiteralRole.Resource,
        CalcFunction.Calc => LiteralRole.Code,
        CalcFunction.DBCreateTable or CalcFunction.DBSetActive or CalcFunction.DBDeleteTable or CalcFunction.DBRecordCount or CalcFunction.DBGetRecNo
            or CalcFunction.DBClearRecord or CalcFunction.DBCopy or CalcFunction.DBAddField or CalcFunction.DBSort or CalcFunction.DBLocate
            or CalcFunction.DBGetStr or CalcFunction.DBGetInt or CalcFunction.DBGetFloat or CalcFunction.DBGetBool or CalcFunction.DBSetStr
            or CalcFunction.DBSetInt or CalcFunction.DBSetFloat or CalcFunction.DBSetBool when n == 0 => LiteralRole.DatabaseKey,
        CalcFunction.DBDirectGetStr or CalcFunction.DBDirectSetStr or CalcFunction.DBDirectGetInt or CalcFunction.DBDirectSetInt
            or CalcFunction.DBDirectGetFloat or CalcFunction.DBDirectSetFloat or CalcFunction.DBDirectGetBool or CalcFunction.DBDirectSetBool
            or CalcFunction.DBInsertTable or CalcFunction.DBCopyTable when n is 0 or 1 or 2 or 5 => LiteralRole.DatabaseKey,
        CalcFunction.DBInsert or CalcFunction.DBSetStr when n > 0 || f == CalcFunction.DBInsert => LiteralRole.Param,
        CalcFunction.DBDirectSetStr or CalcFunction.DBDirectGetStr when n == 6 => LiteralRole.Param,
        CalcFunction.AddArray when n == 1 => LiteralRole.Menu,
        CalcFunction.InsertArray when n == 2 => LiteralRole.Menu,
        CalcFunction.JPos or CalcFunction.Pos or CalcFunction.CompareStr or CalcFunction.CompareText when n < 2 => LiteralRole.Compare,
        CalcFunction.IndexOfStr or CalcFunction.TrimArray when n == 1 => LiteralRole.Compare,
        CalcFunction.Alert or CalcFunction.StringToArray or CalcFunction.Insert or CalcFunction.JInsert when n == 0 => LiteralRole.Param,
        CalcFunction.FillMem when n == 1 => LiteralRole.Assign,
        CalcFunction.Length or CalcFunction.JLength or CalcFunction.Copy or CalcFunction.JCopy or CalcFunction.LowerCase or CalcFunction.UpperCase
            or CalcFunction.Trim or CalcFunction.JTrim or CalcFunction.HanToZen or CalcFunction.ZenToHan or CalcFunction.FixStr or CalcFunction.StringOfChar
            when n == 0 => result.Merge(LiteralRole.Other),
        CalcFunction.StringReplace when n < 3 => result.Merge(n == 1 ? LiteralRole.Compare : LiteralRole.Param),
        _ => LiteralRole.NonText
    };
}
