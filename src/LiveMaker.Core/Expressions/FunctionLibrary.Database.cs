using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Expressions;

public sealed partial class FunctionLibrary
{
    private LmValue? InvokeDatabase(CalcFunction function, IReadOnlyList<FunctionArgument> args)
    {
        LmValue V(int n) => n < args.Count ? args[n].Value : LmValue.Zero;
        string S(int n) => n < args.Count ? V(n).AsString() : "";
        IReadOnlyList<LmValue> A(int n) => n < args.Count ? args[n].Values : [];
        var db = runtime.Database; var active = db.Active;
        switch (function)
        {
            case CalcFunction.DBCreateTable: return db.Create(S(0), V(1).AsBool());
            case CalcFunction.DBGetTableCount: return db.Tables.Count;
            case CalcFunction.DBGetTable:
                if ((uint)V(0).AsInt() >= db.Tables.Count || args.Count < 3) return false;
                var table = db.Tables[V(0).AsInt()]; args[1].Set(table.Name); args[2].Set(table.IsStatus); return true;
            case CalcFunction.DBDeleteTable: return db.Delete(args.Count == 0 ? null : S(0));
            case CalcFunction.DBClearTable: db.Clear(); return true;
            case CalcFunction.DBSetActive: return db.Activate(S(0));
            case CalcFunction.DBGetActive: return active?.Name ?? "";
            case CalcFunction.DBRecordCount: return (args.Count == 0 ? active : db.Find(S(0)))?.Records.Count ?? -1;
            case CalcFunction.DBGetRecNo: return (args.Count == 0 ? active : db.Find(S(0)))?.RecordNumber ?? -1;
            case CalcFunction.DBSetRecNo: return active?.Select(V(0).AsInt()) ?? false;
            case CalcFunction.DBFindFirst: return active is { Records.Count: > 0 } && active.Select(0);
            case CalcFunction.DBFindLast: return active is { Records.Count: > 0 } && active.Select(active.Records.Count - 1);
            case CalcFunction.DBFindNext: return active is { RecordNumber: >= 0 } && active.Select(active.RecordNumber + 1);
            case CalcFunction.DBFindPrior: return active is { RecordNumber: > 0 } && active.Select(active.RecordNumber - 1);
            case CalcFunction.DBAddField: return active?.AddField(S(0), (OperandType)V(1).AsInt(), V(2).AsInt()) ?? false;
            case CalcFunction.DBInsert: return active?.Insert(args.Select(a => a.Value).ToArray(), runtime.Bytes) ?? false;
            case CalcFunction.DBDelete: return active?.DeleteRecord() ?? false;
            case CalcFunction.DBClearRecord:
                var cleared = args.Count == 0 ? active : db.Find(S(0));
                if (cleared is null) return false;
                cleared.ClearRecords(); return true;
            case CalcFunction.DBLocate:
                var match = active?.Find(A(0), A(1), V(2).AsBool(), V(3).AsBool()) ?? -1;
                return match >= 0 && active!.Select(match);
            case CalcFunction.DBSort: return active?.Sort(A(0), A(1)) ?? false;
            case CalcFunction.DBGetInt: case CalcFunction.DBGetFloat: case CalcFunction.DBGetBool: case CalcFunction.DBGetStr:
                var type = DatabaseValueType(function);
                return (active?.Get(S(0)) ?? LmValue.Default(type)).ConvertTo(type);
            case CalcFunction.DBSetInt: case CalcFunction.DBSetFloat: case CalcFunction.DBSetBool: case CalcFunction.DBSetStr:
                return active?.Set(S(0), V(1).ConvertTo(DatabaseValueType(function)), runtime.Bytes) ?? false;
            case CalcFunction.DBLoadTsvFile:
                if (active is null || runtime.Files?.Exists(S(0)) != true) return false;
                // Native skips an empty file without clearing the active table; otherwise the load result is returned.
                var tsv = runtime.Files.ReadAllBytes(S(0));
                return tsv.Length > 0 && active.LoadTsv(runtime.Encoding.DecodeText(tsv), runtime.Bytes);
            case CalcFunction.DBDirectGetStr: case CalcFunction.DBDirectGetInt: case CalcFunction.DBDirectGetFloat: case CalcFunction.DBDirectGetBool:
                return (db.Find(S(0))?.DirectGet(A(1), A(2), V(3).AsBool(), V(4).AsBool(), S(5)) ?? V(6)).ConvertTo(DatabaseValueType(function));
            case CalcFunction.DBDirectSetStr: case CalcFunction.DBDirectSetInt: case CalcFunction.DBDirectSetFloat: case CalcFunction.DBDirectSetBool:
                var destination = db.Find(S(0));
                return destination?.Set(S(5), V(6).ConvertTo(DatabaseValueType(function)), runtime.Bytes,
                    destination.Find(A(1), A(2), V(3).AsBool(), V(4).AsBool())) ?? false;
            case CalcFunction.DBCopyTable: case CalcFunction.DBInsertTable:
                var other = db.Find(S(0));
                if (active is null || other is null) return false;
                var source = function == CalcFunction.DBCopyTable ? active : other;
                var target = function == CalcFunction.DBCopyTable ? other : active;
                if (function == CalcFunction.DBCopyTable && ReferenceEquals(source, target)) return false;
                var rows = source.MatchingRows(A(1), A(2), V(3).AsBool(), V(4).AsBool());
                return rows is not null && source.CopyRowsTo(target, rows, function == CalcFunction.DBCopyTable, runtime.Bytes);
            case CalcFunction.DBCopy:
                var copyTo = db.Find(S(0));
                return active is not null && copyTo is not null && (uint)active.RecordNumber < active.Records.Count
                    && active.CopyRowsTo(copyTo, [active.RecordNumber], false, runtime.Bytes);
            default: return null;
        }
    }

    private static OperandType DatabaseValueType(CalcFunction function) => function switch
    {
        CalcFunction.DBGetStr or CalcFunction.DBSetStr or CalcFunction.DBDirectGetStr or CalcFunction.DBDirectSetStr => OperandType.String,
        CalcFunction.DBGetFloat or CalcFunction.DBSetFloat or CalcFunction.DBDirectGetFloat or CalcFunction.DBDirectSetFloat => OperandType.Float,
        CalcFunction.DBGetBool or CalcFunction.DBSetBool or CalcFunction.DBDirectGetBool or CalcFunction.DBDirectSetBool => OperandType.Boolean,
        _ => OperandType.Integer
    };
}
