using System.Globalization;
using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Lsb;
using LiveMaker.Core.Host;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private LmValue? InvokeAdditionalHostFunction(CalcFunction function, IReadOnlyList<FunctionArgument> arguments)
    {
        string S(int n) => n < arguments.Count ? arguments[n].Value.AsString() : "";
        switch (function)
        {
            case CalcFunction.ListSaveCaption:
                var captions = Saves is null ? SystemHost.ListSaveCaptions() : Saves.File.Entries
                    .Where(e => e.Name.StartsWith("GAMESAVEDATA", StringComparison.OrdinalIgnoreCase))
                    .Select(e => int.TryParse(e.Name.AsSpan(12), NumberStyles.None, CultureInfo.InvariantCulture, out var slot) ? slot : -1)
                    .Where(slot => slot >= 0).Distinct().Order().Select(slot => new SaveCaption(slot, GetSaveCaption(slot)))
                    .Where(c => c.Caption.Length > 0).ToArray();
                arguments[0].RequireArray().Replace(captions.Select(c => LmValue.From(c.Caption)));
                arguments[1].RequireArray().Replace(captions.Select(c => LmValue.From(c.Slot))); return captions.Count;
            case CalcFunction.SelectOpenFile: case CalcFunction.SelectSaveFile: case CalcFunction.SelectDirectory:
                var kind = function == CalcFunction.SelectOpenFile ? PathDialogKind.OpenFile : function == CalcFunction.SelectSaveFile ? PathDialogKind.SaveFile : PathDialogKind.Directory;
                var selected = SystemHost.SelectPath(kind, S(0), S(1));
                if (selected is null) return false;
                arguments[0].Set(kind == PathDialogKind.Directory && !selected.EndsWith('\\') ? selected + "\\" : selected); return true;
            case CalcFunction.Alert: return SystemHost.Alert(S(0));
            case CalcFunction.GetImeOpened: return Scene.Find(S(0)) is { Kind: SceneObjectKind.Edit } && SystemHost.GetImeOpened(S(0));
            case CalcFunction.SetImeOpened: return Scene.Find(S(0)) is { Kind: SceneObjectKind.Edit } && SystemHost.SetImeOpened(S(0), arguments.Count > 1 && arguments[1].Value.AsBool());
            case CalcFunction.GetCinemaProp: return GetCinemaClipProperty(S(0), S(1), arguments.Count > 2 ? arguments[2].Value.AsInt() : 0);
            case CalcFunction.SetCinemaProp:
                SetCinemaClipProperty(S(0), S(1), arguments.Count > 2 ? arguments[2].Value.AsInt() : 0, arguments.Count > 3 ? arguments[3].Value : LmValue.Zero); return 0;
            default: return null;
        }
    }
}
