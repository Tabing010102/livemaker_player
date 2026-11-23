using LiveMaker.Core.Expressions;
using LiveMaker.Core.Formats.Gal;
using LiveMaker.Core.Formats.Lsb;

namespace LiveMaker.Core.Vm;

public sealed partial class LmVm
{
    private ValueReference? ResolveSystem(string name)
    {
        var normalized = name.ToUpperInvariant();
        if (normalized == "@RESULT") return ResultReference(Current);
        if (normalized == "@ACTIVECOMPO") return new(() => FocusedControl?.Name ?? "", value => FocusControl(value.AsString()));
        if (normalized == "@PARAMSTR") return ParameterReference(Current);
        if (normalized is "@KEYPUSH" or "@KEYCLICK" or "@KEYREPEAT")
        {
            var keys = normalized == "@KEYPUSH" ? Input.KeysDown : normalized == "@KEYCLICK" ? Input.KeysClicked : Input.KeysRepeated;
            return new(() => false, element: indices => new(() => keys.Contains(indices.Count > 0 ? indices[0] : 0)));
        }
        LmValue? fixedValue = normalized switch
        {
            "@PARAMCOUNT" => Current?.Parameters.Count ?? 0, "@SENDER" => Current?.Sender ?? "", "@STACKCOUNT" => StackDepth,
            "@SCRWIDTH" => Width, "@SCRHEIGHT" => Height, "@HISTORYCOUNT" => HistoryCount,
            "@TICKCOUNT" or "@PCTICKCOUNT" => unchecked((int)Now), "@TITLE" => Project?.ProjectName.Text ?? "",
            "@LCLICK" => Input.LeftClick, "@RCLICK" => Input.RightClick, "@LPUSH" => Input.LeftDown, "@RPUSH" => Input.RightDown,
            "@WHEELDOWN" => Input.KeysRepeated.Contains(256), "@WHEELUP" => Input.KeysRepeated.Contains(257),
            "@PI" => Math.PI, "@1HOUR" => 1.0 / 24, "@1MIN" => 1.0 / 1440, "@1SEC" => 1.0 / 86400,
            "@YEAR" => Options.CalendarEpoch.AddMilliseconds(Now).Year, "@MONTH" => Options.CalendarEpoch.AddMilliseconds(Now).Month,
            "@DAY" => Options.CalendarEpoch.AddMilliseconds(Now).Day, "@HOUR" => Options.CalendarEpoch.AddMilliseconds(Now).Hour,
            "@MIN" => Options.CalendarEpoch.AddMilliseconds(Now).Minute, "@SEC" => Options.CalendarEpoch.AddMilliseconds(Now).Second,
            "@WEEK" => (int)Options.CalendarEpoch.AddMilliseconds(Now).DayOfWeek + 1,
            "@DISPLAYMODECOUNT" => SystemHost.DisplayModes.Count, "@ISDEBUG" => false,
            "@FONTS" or "@FIXEDFONTS" => "sans-serif", "@MIDIPORTS" => "silent", _ => null
        };
        if (fixedValue is { } value) return new(() => value);
        if (normalized == "@MOUSEX") return new(() => Input.MouseX, v => Input.MouseX = v.AsInt());
        if (normalized == "@MOUSEY") return new(() => Input.MouseY, v => Input.MouseY = v.AsInt());
        if (normalized == "@HISTORYMAXCOUNT") return new(() => GetHistoryMaxCount(""), v => SetHistoryMaxCount("", v.AsInt()));
        if (normalized is "@FULLSCR" or "@ACTIVECompo" or "@ACTIVECOMPO" or "@CGDITHER" or "@CURSOR" or "@DISPLAYMODEINDEX" or "@HISTORYMAXCOUNT"
            or "@SOUNDON" or "@TEXTDELAY" or "@MIDIPORT" or "@SELINDEX" or "@SELSTR")
            return new(() => systemValues.GetValueOrDefault(name, normalized is "@CURSOR" or "@ACTIVECOMPO" or "@MIDIPORT" or "@SELSTR" ? LmValue.Empty : LmValue.Zero), v => systemValues[name] = v);
        ReportUnimplemented("sysvar", name);
        return new(() => systemValues.GetValueOrDefault(name, LmValue.Zero), v => systemValues[name] = v);
    }
    private static ValueReference ResultReference(Frame? frame) =>
        new(() => frame?.Result ?? LmValue.Empty, value => { if (frame is not null) frame.Result = value; }, frame?.ResultValues);
    private static ValueReference ParameterReference(Frame? frame)
    {
        var variable = frame?.Parameters ?? new LmVariable(OperandType.String);
        return new(() => variable.Get(), variable: variable, element: indices => new(() => variable.Get(indices.Count > 0 ? indices[0] : 0)));
    }
    private LmValue? InvokeHostFunction(CalcFunction function, IReadOnlyList<FunctionArgument> arguments)
    {
        LmValue V(int i, LmValue? fallback = null) => i < arguments.Count ? arguments[i].Value : fallback ?? LmValue.Zero;
        string S(int i, string fallback = "") => V(i, LmValue.From(fallback)).AsString();
        int I(int i, int fallback = 0) => V(i, LmValue.From(fallback)).AsInt();
        bool B(int i, bool fallback = false) => V(i, LmValue.From(fallback)).AsBool();
        switch (function)
        {
            case CalcFunction.GetProp: return GetProperty(S(0), PropertyDefaults.FromRuntimeId(I(1)));
            case CalcFunction.SetProp: SetProperty(S(0), PropertyDefaults.FromRuntimeId(I(1)), V(2)); return 0;
            case CalcFunction.Exists: return OwnerOfComponent(S(0)) is not null;
            case CalcFunction.InPrimary: return OwnerOfComponent(S(0)) is { } primary && Scene.InPrimary(primary);
            case CalcFunction.InCabinet:
                return OwnerOfComponent(S(0)) is { } container && Scene.InCabinet(container);
            case CalcFunction.DeleteObject: return Scene.Delete(S(0));
            case CalcFunction.CreateObject:
                var kind = Enum.GetValues<SceneObjectKind>().Cast<SceneObjectKind?>().FirstOrDefault(k => NativeKind(k!.Value) == I(0));
                if (kind is null) { ReportUnimplemented("object", "type:" + S(0)); return false; }
                Scene.Create(S(1), kind.Value, S(2)); return true;
            case CalcFunction.ListCompo:
                var parent = S(2, "ALL");
                var candidates = parent.Equals("ALL", StringComparison.OrdinalIgnoreCase) ? Scene.Objects
                    : B(3) ? Scene.DrawOrder(parent) : Scene.Children(parent);
                var names = candidates.Where(o => I(1) == 0 || NativeKind(o.Kind) == I(1)).Select(o => LmValue.From(o.Name)).ToArray();
                // ListCompo returns the match count separately. On no matches it leaves
                // one readable, empty name (2007 runtime 1736E0; sample 182BF3).
                arguments[0].RequireArray().Replace(names.Length == 0 ? [LmValue.Empty] : names);
                return names.Length;
            case CalcFunction.ToScreenX: case CalcFunction.ToScreenY: case CalcFunction.ToClientX: case CalcFunction.ToClientY:
                var position = Scene.Find(S(0)) is { } item ? Scene.Position(item) : default;
                var offset = function is CalcFunction.ToScreenX or CalcFunction.ToClientX ? position.X : position.Y;
                return I(1) + (function is CalcFunction.ToScreenX or CalcFunction.ToScreenY ? offset : -offset);
            case CalcFunction.GetItem:
                return Scene.Find(S(0)) is { } menu && (uint)I(1) < menu.MenuItems.Count ? menu.MenuItems[I(1)].Name : "";
            case CalcFunction.IndexOfMenu: return Scene.Find(S(0))?.MenuItems.FindIndex(m => string.Equals(m.Name, S(1), StringComparison.Ordinal)) ?? -1;
            case CalcFunction.GetCheck: case CalcFunction.SetCheck: case CalcFunction.GetEnabled: case CalcFunction.SetEnabled:
            case CalcFunction.GetVisible: case CalcFunction.SetVisible: case CalcFunction.GetSelected: case CalcFunction.SetSelected: case CalcFunction.GetGroupIndex:
                var options = Scene.Find(S(0))?.MenuItems;
                var option = V(1).Type == OperandType.String ? options?.FirstOrDefault(m => string.Equals(m.Name, S(1), StringComparison.Ordinal))
                    : options is not null && (uint)I(1) < options.Count ? options[I(1)] : null;
                if (option is null) return 0;
                switch (function)
                {
                    case CalcFunction.GetCheck: return option.Checked;
                    case CalcFunction.GetEnabled: return option.Enabled;
                    case CalcFunction.GetVisible: return option.Visible;
                    case CalcFunction.GetSelected: return option.Selected;
                    case CalcFunction.GetGroupIndex: return option.Group;
                    case CalcFunction.SetCheck: option.Checked = B(2); break;
                    case CalcFunction.SetEnabled:
                        if (option.Enabled != B(2)) { option.Enabled = B(2); option.ImagePhase = PreviewImagePhase.Base; }
                        break;
                    case CalcFunction.SetVisible:
                        if (option.Visible != B(2))
                        {
                            option.Visible = B(2); option.ChildVisible = null;
                            option.ImagePhase = option.Visible ? PreviewImagePhase.Base : PreviewImagePhase.Hidden;
                        }
                        break;
                    case CalcFunction.SetSelected: SetMenuSelected(Scene.Find(S(0))!, option, B(2)); break;
                }
                return 0;
            case CalcFunction.GetHistoryCount: return GetHistoryCount(S(0));
            case CalcFunction.GetHistoryMaxCount: return GetHistoryMaxCount(S(0));
            case CalcFunction.SetHistoryMaxCount: SetHistoryMaxCount(S(0), I(1)); return 0;
            case CalcFunction.GetDisplayMode:
                if ((uint)I(0) >= SystemHost.DisplayModes.Count || arguments.Count < 5) return false;
                var mode = SystemHost.DisplayModes[I(0)]; arguments[1].Set(mode.Width); arguments[2].Set(mode.Height); arguments[3].Set(mode.BitsPerPixel); arguments[4].Set(mode.RefreshRate); return true;
            case CalcFunction.GetSaveCaption: return Saves is null ? SystemHost.GetSaveCaption(I(0)) : GetSaveCaption(I(0));
            case CalcFunction.OpenUrl: return SystemHost.OpenUrl(S(0));
            case CalcFunction.SetWallPaper: return SystemHost.SetWallPaper(S(0), I(1));
            case CalcFunction.ExtractFile: return SystemHost.ExtractFile(arguments[0].Values.Select(v => v.AsString()).ToArray(), B(1, true), S(2));
            case CalcFunction.CopyFile:
                if (Files is not null && S(1).StartsWith("save:", StringComparison.OrdinalIgnoreCase) && Files.Exists(S(0)))
                { EnsureSaves(); Files.WriteAllBytes(S(1), Files.ReadAllBytes(S(0))); return true; }
                return Files is not null && SystemHost.CopyFile(Files, S(0), S(1));
            case CalcFunction.SaveScreen:
                var captureWidth = I(1) == 0 ? Width : I(1); var captureHeight = I(2) == 0 ? Height : I(2);
                if (captureWidth <= 0 || captureHeight <= 0 || Files is null ||
                    !(S(0).StartsWith("mem:", StringComparison.OrdinalIgnoreCase) || S(0).StartsWith("save:", StringComparison.OrdinalIgnoreCase))) return false;
                var image = ScreenCapture.Capture(captureWidth, captureHeight, B(3));
                if (image is null || Files is null) return false;
                if (S(0).StartsWith("save:", StringComparison.OrdinalIgnoreCase)) EnsureSaves();
                Files.WriteAllBytes(S(0), GalEncoder.Encode(image));
                var captureName = Archive.GamePath.ParseReference(S(0)).Path;
                deleteCapturesAtExit.Remove(captureName);
                if (I(4) == 1) deleteCapturesAtExit.Add(captureName);
                else if (I(4) == 2) ReportUnimplemented("save", "capture-delete-on-uninstall");
                return true;
            case CalcFunction.DeleteStack:
                var index = I(0);
                if (index < 0 || index >= frames.Count - 1) return false;
                if (frames[index].EventKey is { } removedKey) activeEvents.Remove(removedKey);
                Expressions.Variables.RemoveFrameDepth(index); frames.RemoveAt(index); Expressions.Variables.Depth = StackDepth; return true;
            default: return InvokeAdditionalHostFunction(function, arguments);
        }
    }
}
