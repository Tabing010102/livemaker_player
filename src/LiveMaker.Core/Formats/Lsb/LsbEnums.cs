// Numeric tables follow pylivemaker (Peter Rowlands / tinfoil), GPL-3.0-or-later.
namespace LiveMaker.Core.Formats.Lsb;

public enum CommandType : byte
{
    If, Elseif, Else, Label, Jump, Call, Exit, Wait,
    BoxNew, ImgNew, MesNew, Timer, Movie, Flip, Calc, VarNew,
    VarDel, GetProp, SetProp, ObjDel, TextIns, MovieStop, ClrHist, Cinema,
    Caption, Menu, MenuClose, Comment, TextClr, CallHist, Button, While,
    WhileInit, WhileLoop, Break, Continue, ParticleNew, FireNew, GameSave, GameLoad,
    PCReset, Reset, Sound, EditNew, MemoNew, Terminate, DoEvent, ClrRead,
    MapImgNew, WaveNew, TileNew, SliderNew, ScrollbarNew, GaugeNew, CGCaption, MediaPlay,
    PrevMenuNew, PropMotion, FormatHist, SaveCabinet, LoadCabinet, IFDEF, IFNDEF, ENDIF
}

public enum OperandType : byte { Variable, Integer, Float, Boolean, String }

public enum OperatorType : byte
{
    None, Assign, Plus, Minus, Multiply, Divide, Modulo, Or, And, Xor, ArrayAccess, Function,
    Equal, Greater, Less, GreaterOrEqual, LessOrEqual, ShiftLeft, ShiftRight, Concat, NotEqual
}

public enum CalcFunction : byte
{
    IntToStr, IntToHex, GetProp, SetProp, GetArraySize, Length, JLength, Copy,
    JCopy, Delete, JDelete, Insert, JInsert, CompareStr, CompareText, Pos,
    JPos, Trim, JTrim, Exists, Not, SetArray, FillMem, CopyMem,
    GetCheck, SetCheck, Random, GetSaveCaption, ArrayToString, StringToArray, IndexOfStr, SortStr,
    ListCompo, ToClientX, ToClientY, ToScreenX, ToScreenY, Int, Float, Sin,
    Cos, Tan, ArcSin, ArcCos, ArcTan, ArcTan2, Hypot, IndexOfMenu,
    Abs, Fabs, VarExists, EncodeDate, EncodeTime, DecodeDate, DecodeTime, GetYear,
    GetMonth, GetDay, GetHour, GetMin, GetSec, GetWeek, GetWeekStr, GetWeekJStr,
    FixStr, GetDisplayMode, AddArray, InsertArray, DeleteArray, InPrimary, CopyArray, FileExists,
    LoadTextFile, LowerCase, UpperCase, ExtractFilePath, ExtractFileName, ExtractFileExt, IsPathDelimiter, AddBackSlash,
    ChangeFileExt, IsDelimiter, StringOfChar, StringReplace, AssignTemp, HanToZen, ZenToHan, DBCreateTable,
    DBSetActive, DBAddField, DBSetRecNo, DBInsert, DBDelete, DBGetInt, DBSetInt, DBGetFloat,
    DBSetFloat, DBGetBool, DBSetBool, DBGetStr, DBSetStr, DBRecordCount, DBFindFirst, DBFindLast,
    DBFindNext, DBFindPrior, DBLocate, DBLoadTsvFile, DBDirectGetInt, DBDirectSetInt, DBDirectGetFloat, DBDirectSetFloat,
    DBDirectGetBool, DBDirectSetBool, DBDirectGetStr, DBDirectSetStr, DBCopyTable, DBDeleteTable, DBInsertTable, DBCopy,
    DBClearTable, DBSort, DBGetActive, DBGetRecNo, DBClearRecord, SetWallPaper, Min, Max,
    Fmin, Fmax, GetVarType, GetEnabled, SetEnabled, AddDelimiter, ListSaveCaption, OpenUrl,
    Calc, SaveScreen, StrToIntDef, StrToFloatDef, GetVisible, SetVisible, GetHistoryCount, GetHistoryMaxCount,
    SetHistoryMaxCount, GetGroupIndex, GetSelected, SetSelected, SelectOpenFile, SelectSaveFile, SelectDirectory, ExtractFile,
    Chr, Ord, InCabinet, PushVar, PopVar, DeleteStack, CopyFile, DBGetTableCount,
    DBGetTable, CreateObject, DeleteObject, GetItem, UniqueArray, TrimArray, GetImeOpened, SetImeOpened,
    Alert, GetCinemaProp, SetCinemaProp
}

public enum PropertyType
{
    PR_NONE, PR_NAME, PR_PARENT, PR_SOURCE, PR_LEFT, PR_TOP, PR_WIDTH, PR_HEIGHT,
    PR_ZOOMX, PR_COLOR, PR_BORDERWIDTH, PR_BORDERCOLOR, PR_ALPHA, PR_PRIORITY, PR_OFFSETX, PR_OFFSETY,
    PR_FONTNAME, PR_FONTHEIGHT, PR_FONTSTYLE, PR_LINESPACE, PR_FONTCOLOR, PR_FONTLINKCOLOR, PR_FONTBORDERCOLOR, PR_FONTHOVERCOLOR,
    PR_FONTHOVERSTYLE, PR_HOVERCOLOR, PR_ANTIALIAS, PR_DELAY, PR_PAUSED, PR_VOLUME, PR_REPEAT, PR_BALANCE,
    PR_ANGLE, PR_ONPLAYING, PR_ONNOTIFY, PR_ONMOUSEMOVE, PR_ONMOUSEOUT, PR_ONLBTNDOWN, PR_ONLBTNUP, PR_ONRBTNDOWN,
    PR_ONRBTNUP, PR_ONWHEELDOWN, PR_ONWHEELUP, PR_BRIGHTNESS, PR_ONPLAYEND, PR_INDEX, PR_COUNT, PR_ONLINK,
    PR_VISIBLE, PR_COLCOUNT, PR_ROWCOUNT, PR_TEXT, PR_MARGINX, PR_MARGINY, PR_HALIGN, PR_BORDERSOURCETL,
    PR_BORDERSOURCETC, PR_BORDERSOURCETR, PR_BORDERSOURCECL, PR_BORDERSOURCECC, PR_BORDERSOURCECR, PR_BORDERSOURCEBL, PR_BORDERSOURCEBC, PR_BORDERSOURCEBR,
    PR_BORDERHALIGNT, PR_BORDERHALIGNC, PR_BORDERHALIGNB, PR_BORDERVALIGNL, PR_BORDERVALIGNC, PR_BORDERVALIGNR, PR_SCROLLSOURCE, PR_CHECKSOURCE,
    PR_AUTOSCRAP, PR_ONSELECT, PR_RCLICKSCRAP, PR_ONOPENING, PR_ONOPENED, PR_ONCLOSING, PR_ONCLOSED, PR_CARETX,
    PR_CARETY, PR_IGNOREMOUSE, PR_TEXTPAUSED, PR_TEXTDELAY, PR_HOVERSOURCE, PR_PRESSEDSOURCE, PR_GROUPINDEX, PR_ALLOWALLUP,
    PR_SELECTED, PR_CAPTUREMASK, PR_POWER, PR_ORIGWIDTH, PR_ORIGHEIGHT, PR_APPEARX, PR_APPEARY, PR_PARTMOTION,
    PR_PARAM, PR_PARAM2, PR_TOPINDEX, PR_READONLY, PR_CURSOR, PR_POSZOOMED, PR_ONPLAYSTART, PR_PARAM3,
    PR_ONMOUSEIN, PR_ONMAPIN, PR_ONMAPOUT, PR_MAPSOURCE, PR_AMP, PR_WAVELEN, PR_SCROLLX, PR_SCROLLY,
    PR_FLIPH, PR_FLIPV, PR_ONIDLE, PR_DISTANCEX, PR_DISTANCEY, PR_CLIPLEFT, PR_CLIPTOP, PR_CLIPWIDTH,
    PR_CLIPHEIGHT, PR_DURATION, PR_THUMBSOURCE, PR_BUTTONSOURCE, PR_MIN, PR_MAX, PR_VALUE, PR_ORIENTATION,
    PR_SMALLCHANGE, PR_LARGECHANGE, PR_MAPTEXT, PR_GLYPHWIDTH, PR_GLYPHHEIGHT, PR_ZOOMY, PR_CLICKEDSOURCE, PR_ANIPAUSED,
    PR_ONHOLD, PR_ONRELEASE, PR_REVERSE, PR_PLAYING, PR_REWINDONLOAD, PR_COMPOTYPE, PR_FONTSHADOWCOLOR, PR_FONTBORDER,
    PR_FONTSHADOW, PR_ONKEYDOWN, PR_ONKEYUP, PR_ONKEYREPEAT, PR_HANDLEKEY, PR_ONFOCUSIN, PR_ONFOCUSOUT, PR_OVERLAY,
    PR_TAG, PR_CAPTURELINK, PR_FONTHOVERBORDER, PR_FONTHOVERBORDERCOLOR, PR_FONTHOVERSHADOW, PR_FONTHOVERSHADOWCOLOR, PR_BARSIZE, PR_MUTEONLOAD,
    PR_PLUSX, PR_PLUSY, PR_CARETHEIGHT, PR_REPEATPOS, PR_BLURSPAN, PR_BLURDELAY, PR_FONTCHANGEABLED, PR_IMEMODE,
    PR_FLOATANGLE, PR_FLOATZOOMX, PR_FLOATZOOMY, PR_CAPMASKLEVEL, PR_PADDINGLEFT, PR_PADDING_RIGHT
}
