using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LiveMaker.Player.Shell;

internal static unsafe partial class Win32Theme
{
    private enum Part { Check, Group, Header, Status, Spin, Trackbar, TrackbarMuted }
    private const uint SingleLine = 0x24, LabelFlags = SingleLine | 0x800 | 0x8000; // VCENTER, NOPREFIX, END_ELLIPSIS
    private static void Hook(nint h, Part part)
    {
        if (IsDark) SetWindowSubclass(h, &PaintPart, 1, (nuint)part);
    }

    internal static void SetTrackbarMuted(nint h, bool muted)
    {
        // Keep the flag in this subclass's reference data even while native painting is active.
        var part = muted ? Part.TrackbarMuted : Part.Trackbar;
        SetWindowSubclass(h, &PaintPart, 1, (nuint)part);
        if (IsDark) RedrawWindow(h, 0, 0, 0x101);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint PaintPart(nint h, uint msg, nuint w, nint l, nuint id, nuint data)
    {
        if (!IsDark) return DefSubclassProc(h, msg, w, l);
        var part = (Part)data;
        if (msg == 0x14) return 1;
        if (msg is not (0xf or 0x318))
        {
            nint result = DefSubclassProc(h, msg, w, l);
            // Native state changes may draw synchronously or invalidate only the old thumb.
            if ((part == Part.Check && msg is 7 or 8 or 10 or 0xf1 or 0xf3) || (part == Part.Spin && msg == 10) ||
                (part is Part.Trackbar or Part.TrackbarMuted && msg is 7 or 8 or 10 or 0x100 or 0x200 or 0x201 or 0x202 or 0x215 or 0x405))
                RedrawWindow(h, 0, 0, 0x101);
            return result;
        }
        Paint paint = default;
        nint dc = msg == 0xf ? BeginPaint(h, out paint) : (nint)w;
        if (dc == 0) return 0;
        int saved = SaveDC(dc);
        try
        {
            nint font = SendMessageW(h, 0x31, 0, 0);
            if (font == 0) font = SendMessageW(GetParent(h), 0x31, 0, 0);
            if (font != 0) SelectObject(dc, font);
            SetBkMode(dc, 1); SetTextColor(dc, Text);
            GetClientRect(h, out var r);
            int dpi = (int)GetDpiForWindow(h);
            switch (part)
            {
                case Part.Check: DrawCheck(h, dc, r, dpi); break;
                case Part.Group: DrawGroup(h, dc, r, dpi); break;
                case Part.Header: DrawHeader(h, dc, r, dpi); break;
                case Part.Status: DrawStatus(h, dc, r, dpi); break;
                case Part.Spin: DrawSpin(h, dc, r, dpi); break;
                case Part.Trackbar or Part.TrackbarMuted: DrawTrackbar(h, dc, r, dpi, part == Part.TrackbarMuted); break;
            }
        }
        finally
        {
            RestoreDC(dc, saved);
            if (msg == 0xf) EndPaint(h, ref paint);
        }
        return 0;
    }

    private static int Scale(int px, int dpi) => (px * dpi + 48) / 96;

    private static void DrawTrackbar(nint h, nint dc, Rect client, int dpi, bool muted)
    {
        FillRect(dc, ref client, WindowBgBrush);
        // Keep the painted geometry aligned with native hit testing, including the end padding.
        Rect channel = default, thumb = default;
        SendMessageW(h, 0x41a, 0, (nint)(&channel)); // TBM_GETCHANNELRECT
        SendMessageW(h, 0x419, 0, (nint)(&thumb));   // TBM_GETTHUMBRECT
        if (channel.Right > channel.Left)
        {
            int height = Scale(4, dpi);
            channel.Top = (channel.Top + channel.Bottom - height) / 2;
            channel.Bottom = channel.Top + height;
            FillRect(dc, ref channel, ControlBgBrush);
            int fillRight = Math.Clamp((thumb.Left + thumb.Right) / 2, channel.Left, channel.Right);
            Fill(dc, channel.Left, channel.Top, fillRight, channel.Bottom, muted ? MutedTextBrush : SelectionBgBrush);
            FrameRect(dc, ref channel, BorderBrush);
        }
        bool focused = GetFocus() == h;
        FillRect(dc, ref thumb, muted ? MutedTextBrush : focused || GetCapture() == h ? HotThumbBrush : ThumbBrush);
        FrameRect(dc, ref thumb, BorderBrush);
        if (focused && (SendMessageW(h, 0x129, 0, 0) & 1) == 0) DrawFocusRect(dc, ref client);
    }

    private static void Fill(nint dc, int left, int top, int right, int bottom, nint brush)
    {
        var r = new Rect(left, top, right, bottom); FillRect(dc, ref r, brush);
    }
    private static string Caption(nint h)
    {
        char* title = stackalloc char[512];
        return new string(title, 0, GetWindowTextW(h, title, 512));
    }

    private static void DrawCheck(nint h, nint dc, Rect r, int dpi)
    {
        FillRect(dc, ref r, WindowBgBrush);
        int box = Scale(14, dpi), y = (r.Bottom - box) / 2;
        bool check = SendMessageW(h, 0xf0, 0, 0) != 0;
        var mark = new Rect(0, y, box, y + box);
        FillRect(dc, ref mark, check ? SelectionBgBrush : SurfaceBgBrush);
        FrameRect(dc, ref mark, BorderBrush);
        if (check)
        {
            nint pen = CreatePen(0, Math.Max(1, box / 7), SelectionText), old = SelectObject(dc, pen);
            Point* points = stackalloc Point[3] { new(box / 5, y + box / 2), new(2 * box / 5, y + 3 * box / 4), new(4 * box / 5, y + box / 4) };
            Polyline(dc, points, 3); SelectObject(dc, old); DeleteObject(pen);
        }
        r.Left = box + Scale(5, dpi);
        SetTextColor(dc, IsWindowEnabled(h) ? Text : MutedText);
        DrawTextW(dc, Caption(h), -1, ref r, SingleLine);
        if (GetFocus() == h && (SendMessageW(h, 0x129, 0, 0) & 1) == 0) DrawFocusRect(dc, ref r);
    }

    private static void DrawGroup(nint h, nint dc, Rect r, int dpi)
    {
        string title = Caption(h);
        GetTextExtentPoint32W(dc, title, title.Length, out var text);
        int y = text.Y / 2, gap = Scale(3, dpi), x = Scale(9, dpi);
        var label = new Rect(x - gap, 0, Math.Min(r.Right - 1, x + text.X + gap), text.Y);
        // Group boxes and their contents are siblings. Never erase the interior.
        Fill(dc, 0, y, label.Left, y + 1, BorderBrush);
        Fill(dc, label.Right, y, r.Right, y + 1, BorderBrush);
        Fill(dc, 0, y, 1, r.Bottom, BorderBrush);
        Fill(dc, r.Right - 1, y, r.Right, r.Bottom, BorderBrush);
        Fill(dc, 0, r.Bottom - 1, r.Right, r.Bottom, BorderBrush);
        FillRect(dc, ref label, WindowBgBrush); label.Left = x;
        DrawTextW(dc, title, -1, ref label, SingleLine);
    }

    private static void Triangle(nint dc, int x, int y, int radius, bool up, nint brush)
    {
        int offset = up ? radius / 2 : -radius / 2;
        Point* vertices = stackalloc Point[3] { new(x - radius, y + offset), new(x, y + offset + (up ? -radius : radius)), new(x + radius, y + offset) };
        SelectObject(dc, GetStockObject(8)); // NULL_PEN
        SelectObject(dc, brush); Polygon(dc, vertices, 3);
    }

    private static void DrawSpin(nint h, nint dc, Rect r, int dpi)
    {
        FillRect(dc, ref r, ControlBgBrush); FrameRect(dc, ref r, BorderBrush);
        int half = r.Bottom / 2, radius = Math.Max(2, Math.Min(Scale(4, dpi), r.Right / 3));
        Fill(dc, 0, half, r.Right, half + 1, BorderBrush);
        nint brush = IsWindowEnabled(h) ? TextBrush : MutedTextBrush;
        Triangle(dc, r.Right / 2, half / 2, radius, true, brush);
        Triangle(dc, r.Right / 2, half + half / 2, radius, false, brush);
    }

    private static void DrawHeader(nint h, nint dc, Rect bounds, int dpi)
    {
        FillRect(dc, ref bounds, HeaderBgBrush);
        int count = (int)SendMessageW(h, 0x1200, 0, 0), pad = Scale(6, dpi);
        char* text = stackalloc char[512];
        for (int i = 0; i < count; i++)
        {
            Rect r = default;
            var item = new HeaderItem { Mask = 2 | 4, Text = text, Capacity = 512 };
            if (SendMessageW(h, 0x1207, i, (nint)(&r)) == 0 || r.Right <= r.Left ||
                SendMessageW(h, 0x120b, i, (nint)(&item)) == 0) continue; // HDM_GETITEMRECT / GETITEMW
            Fill(dc, r.Right - 1, r.Top, r.Right, r.Bottom, BorderBrush);
            r.Left += pad; r.Right -= pad;
            if ((item.Format & 0x600) != 0)
            {
                int radius = Scale(4, dpi);
                Triangle(dc, r.Right - radius, (r.Top + r.Bottom) / 2, radius, (item.Format & 0x400) != 0, TextBrush);
                r.Right -= 2 * radius + pad;
            }
            uint alignment = (item.Format & 3) switch { 1 => 2u, 2 => 1u, _ => 0u };
            if (r.Right > r.Left) DrawTextW(dc, new string(item.Text), -1, ref r, LabelFlags | alignment);
        }
        Fill(dc, 0, bounds.Bottom - 1, bounds.Right, bounds.Bottom, BorderBrush);
    }

    private static void DrawStatus(nint h, nint dc, Rect bounds, int dpi)
    {
        FillRect(dc, ref bounds, HeaderBgBrush); Fill(dc, 0, 0, bounds.Right, 1, BorderBrush);
        int count = (int)SendMessageW(h, 0x406, 0, 0); // SB_GETPARTS
        for (int i = 0; i < count; i++)
        {
            Rect r = default;
            if (SendMessageW(h, 0x40a, i, (nint)(&r)) == 0) continue;
            if (i > 0) Fill(dc, r.Left, r.Top, r.Left + 1, r.Bottom, BorderBrush);
            int length = (int)SendMessageW(h, 0x40c, i, 0) & 0xffff;
            if (length == 0) continue;
            fixed (char* text = new char[length + 1])
            {
                SendMessageW(h, 0x40d, i, (nint)text); // SB_GETTEXTW
                r.Left += Scale(5, dpi); r.Right -= Scale(3, dpi);
                DrawTextW(dc, new string(text), -1, ref r, LabelFlags);
            }
        }
    }

    // UAH supplies the non-client DC for both live menu tracking and offscreen rendering.
    // The fallback after default frame painting uses the same native item rectangles and font.
    private static nint MenuMessage(nint hwnd, uint msg, nuint w, nint l, nint font)
    {
        if (msg == 0x92) // WM_UAHDRAWMENUITEM
        {
            var item = (MenuDraw*)l;
            MenuItem(item->Menu.Dc, item->Menu.Handle, item->Position, item->Bounds, font,
                (item->State & 0x41) != 0, (item->State & 6) != 0);
            return 0;
        }
        bool uah = msg == 0x91; // WM_UAHDRAWMENU
        nint result = uah ? 0 : DefWindowProcW(hwnd, msg, w, l);
        var bar = new BarInfo { Size = sizeof(BarInfo) };
        if (!GetMenuBarInfo(hwnd, -3, 0, ref bar) || !GetWindowRect(hwnd, out var frame)) return result;
        nint dc = uah ? ((MenuInfo*)l)->Dc : GetWindowDC(hwnd);
        if (dc == 0) return result;
        try
        {
            Rect Local(Rect r) => new(r.Left - frame.Left, r.Top - frame.Top, r.Right - frame.Left, r.Bottom - frame.Top);
            var bounds = Local(bar.Bounds);
            FillRect(dc, ref bounds, HeaderBgBrush);
            if (!uah)
            {
                int count = GetMenuItemCount(bar.Menu);
                for (int i = 0; i < count; i++)
                {
                    if (!GetMenuItemRect(hwnd, bar.Menu, i, out var r)) continue;
                    uint state = GetMenuState(bar.Menu, i, 0x400);
                    MenuItem(dc, bar.Menu, i, Local(r), font, (state & 0x80) != 0, (state & 3) != 0);
                }
            }
            MenuBorder(hwnd, dc, uah);
        }
        finally { if (!uah) ReleaseDC(hwnd, dc); }
        return result;
    }

    private static void MenuBorder(nint hwnd, nint dc, bool uah)
    {
        GetWindowRect(hwnd, out var frame); GetClientRect(hwnd, out var client);
        Point origin = default; ClientToScreen(hwnd, ref origin);
        int bottom = origin.Y - frame.Top, left = origin.X - frame.Left;
        Fill(dc, left, bottom - 1, left + client.Right, bottom, BorderBrush);
        // USER adds its own bright separator after the UAH background callback. Reserve
        // just this row for the duration of the native nonclient drawing pass.
        if (uah) ExcludeClipRect(dc, left, bottom - 1, left + client.Right, bottom);
    }

    private static void MenuItem(nint dc, nint menu, int index, Rect r, nint font, bool hot, bool disabled)
    {
        char* title = stackalloc char[256];
        int count = GetMenuStringW(menu, index, title, 256, 0x400);
        int saved = SaveDC(dc);
        FillRect(dc, ref r, hot ? MenuHotBgBrush : HeaderBgBrush);
        SelectObject(dc, font); SetTextColor(dc, disabled ? MutedText : Text); SetBkMode(dc, 1);
        DrawTextW(dc, new string(title, 0, count), count, ref r, SingleLine | 1);
        RestoreDC(dc, saved);
    }
}
