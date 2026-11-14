namespace LiveMaker.Core.Host;

public partial interface ISystemHost
{
    IReadOnlyList<SaveCaption> ListSaveCaptions() => [];
    string? SelectPath(PathDialogKind kind, string initialPath, string filter) => null;
    bool Alert(string message) => false;
    bool GetImeOpened(string component) => false;
    bool SetImeOpened(string component, bool opened) => false;
}

public enum PathDialogKind { OpenFile, SaveFile, Directory }
public sealed record SaveCaption(int Slot, string Caption);
