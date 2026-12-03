// PWA View: puts separate PWA windows behind one shared tab strip.
// Windows are never re-parented or hidden, so if this app stops, every PWA is still there.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

public static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] public struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] public struct PROPVARIANT { public ushort vt, a, b, c; public IntPtr p, p2; }
    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        [PreserveSig] int SetValue(ref PROPERTYKEY k, ref PROPVARIANT v);
        [PreserveSig] int Commit();
    }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc p, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint f);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint ms, out IntPtr res);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] public static extern IntPtr GetClassLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int n);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int r, int n);
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore s);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);

    public const uint NOSIZE = 1, NOMOVE = 2, NOZORDER = 4, NOACTIVATE = 0x10, ASYNC = 0x4000;

    public static string Title(IntPtr h) { StringBuilder s = new StringBuilder(300); GetWindowText(h, s, 300); return s.ToString(); }

    public static string AppId(IntPtr h)
    {
        Guid iid = typeof(IPropertyStore).GUID; IPropertyStore st;
        if (SHGetPropertyStoreForWindow(h, ref iid, out st) != 0 || st == null) return "";
        PROPVARIANT v = new PROPVARIANT();
        try
        {
            PROPERTYKEY k = new PROPERTYKEY(); k.fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); k.pid = 5;
            return st.GetValue(ref k, out v) == 0 && v.vt == 31 ? Marshal.PtrToStringUni(v.p) : "";
        }
        finally { PropVariantClear(ref v); Marshal.ReleaseComObject(st); }
    }

    // Chrome, Edge and other Chromium browsers mark installed-app windows with "_crx_".
    public static bool IsPwa(IntPtr h)
    {
        if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || Title(h) == "") return false;
        int cloaked; DwmGetWindowAttribute(h, 14, out cloaked, 4);
        return cloaked == 0 && AppId(h).IndexOf("_crx_") >= 0;
    }

    public static List<IntPtr> OpenPwas()
    {
        List<IntPtr> l = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr x) { if (IsPwa(h)) l.Add(h); return true; }, IntPtr.Zero);
        return l;
    }

    // The part of the window you can see (Windows adds invisible resize borders).
    public static Rectangle Frame(IntPtr h)
    {
        RECT r; if (DwmGetWindowAttribute(h, 9, out r, 16) != 0) GetWindowRect(h, out r);
        return Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
    }

    public static void SetFrame(IntPtr h, Rectangle want)
    {
        Rectangle f = Frame(h); if (f == want) return;
        RECT r; GetWindowRect(h, out r);
        int x = want.Left - (f.Left - r.L), y = want.Top - (f.Top - r.T);
        int w = want.Width + (r.R - r.L - f.Width), hh = want.Height + (r.B - r.T - f.Height);
        SetWindowPos(h, IntPtr.Zero, x, y, w, hh, NOZORDER | NOACTIVATE | ASYNC);
    }

    public static Image IconOf(IntPtr h)
    {
        try
        {
            foreach (int kind in new int[] { 2, 0, 1 })
            {
                IntPtr ic; SendMessageTimeout(h, 0x7F, (IntPtr)kind, IntPtr.Zero, 2, 100, out ic);
                if (ic != IntPtr.Zero) return Icon.FromHandle(ic).ToBitmap();
            }
            IntPtr c = GetClassLongPtr(h, -34); if (c == IntPtr.Zero) c = GetClassLongPtr(h, -14);
            if (c != IntPtr.Zero) return Icon.FromHandle(c).ToBitmap();
        }
        catch { }
        return SystemIcons.Application.ToBitmap();
    }
}

public class Tab { public IntPtr H; public string Title, WinId; public Image Icon; }

public class Strip : Form
{
    public readonly List<Tab> Tabs = new List<Tab>();
    public Tab Active;
    Rectangle box;            // the rectangle every merged window shares
    Rectangle beforeFill;     // size to return to after maximize
    bool filled;
    readonly Native.WinEventProc proc;
    readonly List<IntPtr> hooks = new List<IntPtr>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Dictionary<string, DateTime> pending = new Dictionary<string, DateTime>();
    readonly ToolTip tip = new ToolTip(); string tipText = "";
    Tab pressed; Point pressAt; Point stripAt; bool dragging, sizing;
    Tab hover;

    public Strip()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true; BackColor = Color.FromArgb(32, 33, 36);
        Text = "PWA View"; Font = new Font("Segoe UI", 9f);
        IntPtr force = Handle;
        proc = OnEvent;
        Hook(0x0003, 0x0003); Hook(0x000A, 0x000B); Hook(0x0016, 0x0017); Hook(0x8001, 0x8001); Hook(0x800B, 0x800C);
        timer.Interval = 250; timer.Tick += delegate { Settle(); }; timer.Start();
    }

    void Hook(uint a, uint b) { hooks.Add(Native.SetWinEventHook(a, b, IntPtr.Zero, proc, 0, 0, 2)); }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    { get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; } }

    protected override void Dispose(bool d)
    {
        if (d) { timer.Dispose(); tip.Dispose(); foreach (IntPtr h in hooks) Native.UnhookWinEvent(h); hooks.Clear(); }
        base.Dispose(d);
    }

    int Px(int n) { uint d = Active == null ? 96 : Native.GetDpiForWindow(Active.H); return n * (int)(d == 0 ? 96 : d) / 96; }
    int StripH { get { return Px(34); } }
    Tab Find(IntPtr h) { return Tabs.Find(delegate(Tab t) { return t.H == h; }); }

    // ---- merge / unmerge ----
    public void Add(IntPtr h)
    {
        if (Find(h) != null || !Native.IsWindow(h)) return;
        Tab t = new Tab(); t.H = h; t.Title = Native.Title(h); t.Icon = Native.IconOf(h); t.WinId = Native.AppId(h);
        bool first = Tabs.Count == 0;
        if (first)
        {
            if (Native.IsIconic(h) || Native.IsZoomed(h)) Native.ShowWindow(h, 9);
            box = Native.Frame(h); filled = false;
        }
        Tabs.Add(t);
        Select(t);
        if (!restoring) SaveNow(true);
    }

    public void Remove(Tab t, Point? dropAt)
    {
        int i = Tabs.IndexOf(t); if (i < 0) return;
        Tabs.RemoveAt(i);
        bool alive = Native.IsWindow(t.H);
        if (Tabs.Count == 0) { Active = null; Hide(); }
        else if (Active == t) Select(Tabs[Math.Min(i, Tabs.Count - 1)]);
        if (alive)
        {
            // Offset it so it is clearly a separate window.
            Rectangle r = box; Point p = dropAt.HasValue ? new Point(dropAt.Value.X - Px(80), dropAt.Value.Y - Px(12)) : new Point(box.X + Px(48), box.Y + Px(48));
            r.Location = p;
            if (filled) r.Size = new Size(r.Width * 2 / 3, r.Height * 2 / 3);
            Native.SetFrame(t.H, r);
            Native.SetForegroundWindow(t.H);
        }
        pressed = null; hover = null; Invalidate();
        if (alive) { if (Tabs.Count > 0) SaveNow(true); else Saved.SetMerged(false); }
    }

    public void RemoveAll()
    {
        StopRestore(); pending.Clear();
        List<Tab> all = new List<Tab>(Tabs); Tabs.Clear(); Active = null; Hide();
        int n = 0;
        foreach (Tab t in all)
        {
            Rectangle r = box; if (filled) r.Size = new Size(r.Width * 2 / 3, r.Height * 2 / 3);
            r.Offset(Px(36) * n, Px(36) * n); n++;
            if (Native.IsWindow(t.H) && !Native.IsIconic(t.H)) Native.SetFrame(t.H, r);
        }
    }

    public void Select(Tab t)
    {
        Active = t;
        if (Native.IsIconic(t.H) || Native.IsZoomed(t.H)) Native.ShowWindow(t.H, 9);
        Native.SetFrame(t.H, box);
        Native.SetForegroundWindow(t.H);
        Place(true); Invalidate();
    }

    public void Expect(string id) { pending[id] = DateTime.Now; }

    // ---- keeping windows lined up ----
    void Place(bool raise)
    {
        if (Active == null) return;
        Rectangle scr = Screen.FromRectangle(box).Bounds;
        if (Native.IsIconic(Active.H) || (box.Top <= scr.Top && box.Bottom >= scr.Bottom && box.Width >= scr.Width)) { if (Visible) Hide(); return; }
        Rectangle want = new Rectangle(box.X, box.Y - StripH, box.Width, StripH);
        if (Bounds != want) { Bounds = want; Invalidate(); }
        if (!Visible) { Show(); raise = true; }
        if (raise)
        {
            IntPtr above = Native.GetWindow(Active.H, 3);
            if (above != Handle) Native.SetWindowPos(Handle, above, 0, 0, 0, 0, Native.NOMOVE | Native.NOSIZE | Native.NOACTIVATE);
        }
    }

    void SyncOthers()
    {
        foreach (Tab t in Tabs)
            if (t != Active && !Native.IsIconic(t.H) && !Native.IsZoomed(t.H)) Native.SetFrame(t.H, box);
    }

    void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || h == IntPtr.Zero) return;
        try
        {
            Tab t = Find(h);
            if (ev == 0x000B && t == null) { TryDropMerge(h); return; }
            if (t == null) return;
            switch (ev)
            {
                case 0x0003: if (Native.GetForegroundWindow() != h) break; if (Active != t) Select(t); else Place(true); break;
                case 0x000A: sizing = true; break;
                case 0x000B: sizing = false; filled = false; Settle(); break;
                case 0x0016: if (t == Active) MinimizeAll(); break;
                case 0x0017: if (Active != t) Select(t); else Place(true); break;
                case 0x8001: Remove(t, null); break;
                case 0x800B: if (t == Active) Follow(); break;
                case 0x800C: t.Title = Native.Title(h); Invalidate(); break;
            }
        }
        catch (Exception e) { Debug.WriteLine(e); }
    }

    void MinimizeAll()
    {
        Hide();
        foreach (Tab t in Tabs) if (!Native.IsIconic(t.H)) Native.ShowWindow(t.H, 7);
    }

    void Follow()
    {
        if (Native.IsIconic(Active.H) || Native.IsZoomed(Active.H)) return;
        box = Native.Frame(Active.H); Place(false);
    }

    void Settle()
    {
        if (pending.Count > 0) CheckPending();
        if (restoring) StepRestore();
        AutoSave();
        if (Active == null) return;
        foreach (Tab t in new List<Tab>(Tabs)) if (!Native.IsWindow(t.H)) Remove(t, null);
        if (Active == null || sizing || dragging || Native.IsIconic(Active.H)) return;
        if (Native.IsZoomed(Active.H)) { ToggleFill(); return; }
        Rectangle f = Native.Frame(Active.H);
        Screen s = Screen.FromRectangle(f);
        bool full = f.Top <= s.Bounds.Top && f.Bottom >= s.Bounds.Bottom && f.Width >= s.Bounds.Width;
        box = f;
        // Leave room for the strip when the window was put against the top of the screen.
        int gap = s.WorkingArea.Top + StripH - f.Top;
        if (!full && gap > 0 && gap < f.Height / 2)
        {
            box = new Rectangle(f.X, f.Y + gap, f.Width, f.Height - gap);
            Native.SetFrame(Active.H, box);
        }
        Place(false); SyncOthers();
    }

    void ToggleFill()
    {
        if (Native.IsZoomed(Active.H)) Native.ShowWindow(Active.H, 9);
        if (filled) { box = beforeFill; filled = false; }
        else
        {
            beforeFill = box;
            Rectangle w = Screen.FromRectangle(box).WorkingArea;
            box = new Rectangle(w.X, w.Y + StripH, w.Width, w.Height - StripH); filled = true;
        }
        Native.SetFrame(Active.H, box); Place(true); SyncOthers();
    }

    void TryDropMerge(IntPtr h)
    {
        if (Visible && Bounds.Contains(Cursor.Position) && Native.IsPwa(h)) Add(h);
    }

    void CheckPending()
    {
        foreach (IntPtr h in Native.OpenPwas())
        {
            if (Find(h) != null) continue;
            string id = Native.AppId(h);
            foreach (string want in new List<string>(pending.Keys))
                if (id == want || App.SameApp(id, want)) { pending.Remove(want); Add(h); break; }
        }
        foreach (string k in new List<string>(pending.Keys))
            if ((DateTime.Now - pending[k]).TotalSeconds > 60) pending.Remove(k);
    }

    // ---- remembering the group ----
    bool restoring, launched, ending; DateTime launchAt, changedAt; Saved plan; string lastState = "", seenState = "";

    Saved Current()
    {
        Saved v = new Saved(); v.Merged = true; v.Box = filled ? beforeFill : box; v.Filled = filled;
        List<App.Installed> apps = App.InstalledApps();
        foreach (Tab t in Tabs)
        {
            App.Installed a = apps.Find(delegate(App.Installed x) { return App.SameApp(t.WinId, x.Id); });
            v.Ids.Add(a != null ? a.Id : t.WinId);
        }
        v.Active = Tabs.IndexOf(Active);
        return v;
    }

    string State()
    {
        StringBuilder b = new StringBuilder();
        foreach (Tab t in Tabs) b.Append(t.WinId).Append('|');
        return b.Append(Tabs.IndexOf(Active)).Append(filled).Append(filled ? beforeFill : box).ToString();
    }

    public void SaveNow(bool force)
    {
        if (Tabs.Count == 0 || restoring || (ending && !force)) return;
        Current().Write(); lastState = seenState = State();
    }

    // Waits before saving, so apps closing one by one at shutdown are not forgotten.
    void AutoSave()
    {
        if (restoring || ending || Tabs.Count == 0) return;
        string st = State();
        if (st == lastState) { seenState = st; return; }
        if (st != seenState) { seenState = st; changedAt = DateTime.Now; }
        else if ((DateTime.Now - changedAt).TotalSeconds >= SaveDelay) SaveNow(false);
    }
    public static int SaveDelay = 30;

    // Merges the remembered apps, opening any that are not open after waitSeconds.
    public void Restore(int waitSeconds)
    {
        Saved v = Saved.Read(); if (v == null || v.Ids.Count == 0) return;
        plan = v; restoring = true; launched = false; launchAt = DateTime.Now.AddSeconds(waitSeconds);
        foreach (string id in v.Ids)
            if (!Tabs.Exists(delegate(Tab t) { return Match(t, id); })) Expect(id);
    }

    static bool Match(Tab t, string id) { return t.WinId == id || App.SameApp(t.WinId, id); }

    void StepRestore()
    {
        if (!launched && DateTime.Now >= launchAt)
        {
            launched = true;
            List<App.Installed> apps = App.InstalledApps();
            foreach (string id in new List<string>(pending.Keys))
            {
                App.Installed a = apps.Find(delegate(App.Installed x) { return x.Id == id; });
                if (a == null) { pending.Remove(id); continue; }
                try { Process.Start(a.File); } catch { pending.Remove(id); }
            }
        }
        if (pending.Count > 0) return;
        Saved v = plan; StopRestore();
        if (Tabs.Count == 0) return;
        // Back to the saved order, size and front tab.
        Dictionary<Tab, int> rank = new Dictionary<Tab, int>();
        foreach (Tab t in Tabs)
        {
            int n = v.Ids.FindIndex(delegate(string id) { return Match(t, id); });
            rank[t] = (n < 0 ? 1000 : n) * 1000 + Tabs.IndexOf(t);
        }
        Tabs.Sort(delegate(Tab a, Tab b) { return rank[a].CompareTo(rank[b]); });
        Rectangle grab = new Rectangle(v.Box.X, v.Box.Y, v.Box.Width, Px(60));
        bool onScreen = false;
        foreach (Screen sc in Screen.AllScreens) { Rectangle x = Rectangle.Intersect(sc.WorkingArea, grab); if (x.Width > 100 && x.Height > 20) onScreen = true; }
        if (onScreen && v.Box.Width > 100 && v.Box.Height > 100) { box = v.Box; filled = false; }
        Tab front = v.Active >= 0 && v.Active < v.Ids.Count ? Tabs.Find(delegate(Tab t) { return Match(t, v.Ids[v.Active]); }) : null;
        Select(front ?? Tabs[0]);
        if (v.Filled) ToggleFill();
        SyncOthers();
        // Apps that could not be opened this time stay in the saved group until the user changes it.
        lastState = seenState = State();
        Saved.SetMerged(true);
    }

    void StopRestore() { restoring = false; plan = null; }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x11) ending = true;                              // Windows is asking to shut down
        else if (m.Msg == 0x16 && m.WParam == IntPtr.Zero) ending = false; // shutdown was cancelled
        base.WndProc(ref m);
    }

    // ---- drawing ----
    int TabW { get { return Math.Max(Px(40), Math.Min(Px(220), (Width - Px(90)) / Math.Max(1, Tabs.Count))); } }
    Rectangle TabRect(int i) { return new Rectangle(Px(6) + i * TabW, Px(4), TabW - Px(2), Height - Px(4)); }
    Rectangle PlusRect { get { return new Rectangle(Px(8) + Tabs.Count * TabW, Px(5), Px(28), Height - Px(10)); } }
    Tab TabAt(Point p) { for (int i = 0; i < Tabs.Count; i++) if (TabRect(i).Contains(p)) return Tabs[i]; return null; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        for (int i = 0; i < Tabs.Count; i++)
        {
            Tab t = Tabs[i]; Rectangle r = TabRect(i);
            Color c = t == Active ? Color.FromArgb(70, 72, 78) : t == hover ? Color.FromArgb(50, 52, 57) : BackColor;
            using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r);
            if (t == Active) using (SolidBrush b = new SolidBrush(Color.FromArgb(138, 180, 248))) g.FillRectangle(b, r.X, r.Y, r.Width, Px(2));
            int s = Px(16);
            g.DrawImage(t.Icon, new Rectangle(r.X + Px(8), r.Y + (r.Height - s) / 2, s, s));
            Rectangle tr = Rectangle.FromLTRB(r.X + Px(30), r.Y, r.Right - Px(4), r.Bottom);
            if (tr.Width > Px(8)) TextRenderer.DrawText(g, t.Title, Font, tr, t == Active ? Color.White : Color.FromArgb(190, 193, 198),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        TextRenderer.DrawText(g, "+", Font, PlusRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    // ---- mouse ----
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (PlusRect.Contains(e.Location)) { App.AddMenu(this).Show(this, new Point(PlusRect.X, Height)); return; }
            pressed = TabAt(e.Location); pressAt = Cursor.Position; stripAt = box.Location;
            if (pressed != null) Select(pressed); else if (Active != null) { Native.SetForegroundWindow(Active.H); dragging = true; }
        }
        else if (e.Button == MouseButtons.Middle)
        {
            Tab t = TabAt(e.Location); if (t != null) Native.PostMessage(t.H, 0x10, IntPtr.Zero, IntPtr.Zero);
        }
        else if (e.Button == MouseButtons.Right) TabMenu(TabAt(e.Location)).Show(this, e.Location);
    }

    ContextMenuStrip TabMenu(Tab t)
    {
        ContextMenuStrip m = new ContextMenuStrip();
        if (t != null)
        {
            m.Items.Add("Unmerge this app", null, delegate { Remove(t, null); });
            m.Items.Add("Close this app", null, delegate { Native.PostMessage(t.H, 0x10, IntPtr.Zero, IntPtr.Zero); });
            m.Items.Add(new ToolStripSeparator());
        }
        m.Items.Add("Unmerge all", null, delegate { RemoveAll(); Saved.SetMerged(false); });
        return m;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point c = Cursor.Position;
        if (dragging && e.Button == MouseButtons.Left && Active != null)
        {
            box.Location = new Point(stripAt.X + c.X - pressAt.X, stripAt.Y + c.Y - pressAt.Y);
            if (box.Location != stripAt) filled = false;
            Native.SetFrame(Active.H, box); Place(false); return;
        }
        if (pressed != null && e.Button == MouseButtons.Left)
        {
            if (e.Y < -Px(30) || e.Y > Height + Px(30)) { Cursor = Cursors.SizeAll; }
            else
            {
                Cursor = Cursors.Default;
                int from = Tabs.IndexOf(pressed), to = Math.Max(0, Math.Min(Tabs.Count - 1, (e.X - Px(6)) / TabW));
                if (from >= 0 && to != from && Math.Abs(c.X - pressAt.X) > Px(8)) { Tabs.RemoveAt(from); Tabs.Insert(to, pressed); Invalidate(); }
            }
            return;
        }
        Tab h = TabAt(e.Location);
        if (h != hover) { hover = h; Invalidate(); }
        string want = h == null ? "" : h.Title;
        if (want != tipText) { tipText = want; tip.SetToolTip(this, want); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        Tab t = pressed; pressed = null; Cursor = Cursors.Default;
        bool wasDrag = dragging; dragging = false;
        if (wasDrag) Settle();
        else if (t != null && e.Button == MouseButtons.Left && (e.Y < -Px(30) || e.Y > Height + Px(30))) Remove(t, Cursor.Position);
    }
    protected override void OnMouseLeave(EventArgs e) { hover = null; Invalidate(); }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    { if (e.Button == MouseButtons.Left && Active != null && TabAt(e.Location) == null && !PlusRect.Contains(e.Location)) { dragging = false; ToggleFill(); } }
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) { dragging = false; } base.OnMouseCaptureChanged(e); }
}

// The remembered group, kept in a small text file.
public class Saved
{
    public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PwaView");
    static string GroupFile { get { return Path.Combine(Dir, "group.txt"); } }
    static string NoReopenFile { get { return Path.Combine(Dir, "no-reopen"); } }
    public List<string> Ids = new List<string>();
    public Rectangle Box; public bool Filled, Merged; public int Active;

    public void Write()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            List<string> l = new List<string>();
            l.Add("merged=" + (Merged ? 1 : 0)); l.Add("filled=" + (Filled ? 1 : 0)); l.Add("active=" + Active);
            l.Add("box=" + Box.X + "," + Box.Y + "," + Box.Width + "," + Box.Height);
            foreach (string id in Ids) l.Add("app=" + id);
            string tmp = GroupFile + ".tmp";
            File.WriteAllLines(tmp, l.ToArray());
            if (File.Exists(GroupFile)) File.Replace(tmp, GroupFile, null); else File.Move(tmp, GroupFile);
        }
        catch (Exception e) { Debug.WriteLine(e); }
    }

    public static Saved Read()
    {
        try
        {
            Saved v = new Saved();
            foreach (string line in File.ReadAllLines(GroupFile))
            {
                int i = line.IndexOf('='); if (i < 0) continue;
                string k = line.Substring(0, i), x = line.Substring(i + 1);
                if (k == "merged") v.Merged = x == "1";
                else if (k == "filled") v.Filled = x == "1";
                else if (k == "active") v.Active = int.Parse(x);
                else if (k == "app" && x != "" && !v.Ids.Contains(x)) v.Ids.Add(x);
                else if (k == "box") { string[] n = x.Split(','); v.Box = new Rectangle(int.Parse(n[0]), int.Parse(n[1]), int.Parse(n[2]), int.Parse(n[3])); }
            }
            return v;
        }
        catch { return null; }
    }

    public static void SetMerged(bool on) { Saved v = Read(); if (v != null && v.Merged != on) { v.Merged = on; v.Write(); } }

    public static bool Reopen
    {
        get { return !File.Exists(NoReopenFile); }
        set
        {
            try { if (value) File.Delete(NoReopenFile); else { Directory.CreateDirectory(Dir); File.WriteAllText(NoReopenFile, ""); } }
            catch (Exception e) { Debug.WriteLine(e); }
        }
    }
}

public static class App
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool StartsWithWindows
    {
        get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("PwaView") != null; }
        set
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (value) k.SetValue("PwaView", "\"" + typeof(App).Assembly.Location + "\" --startup"); else k.DeleteValue("PwaView", false);
        }
    }

    // Chrome may drop letters from the middle of a long app ID on its windows, so compare both ends.
    public static bool SameApp(string windowId, string appId)
    {
        Match m = Regex.Match(windowId, "_crx_+([a-p]+)");
        if (!m.Success) return false;
        string w = m.Groups[1].Value;
        if (w.Length < 16 || w.Length > appId.Length) return false;
        int i = 0, j = 0;
        while (i < w.Length && w[i] == appId[i]) i++;
        while (j < w.Length && w[w.Length - 1 - j] == appId[appId.Length - 1 - j]) j++;
        return i + j >= w.Length;
    }

    public class Installed { public string Name, File, Id; }
    public static List<Installed> InstalledApps()
    {
        List<Installed> l = new List<Installed>();
        string root = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        foreach (string f in Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories))
        {
            try
            {
                // Shortcut arguments are stored as UTF-16 text inside the .lnk file.
                byte[] raw = File.ReadAllBytes(f);
                Match m = Regex.Match(Encoding.Unicode.GetString(raw), "--app-id=([a-p]{32})");
                if (!m.Success && raw.Length > 1) m = Regex.Match(Encoding.Unicode.GetString(raw, 1, raw.Length - 1), "--app-id=([a-p]{32})");
                if (!m.Success) continue;
                Installed a = new Installed(); a.Name = Path.GetFileNameWithoutExtension(f); a.File = f; a.Id = m.Groups[1].Value;
                l.Add(a);
            }
            catch { }
        }
        return l;
    }

    public static void Fill(ToolStripItemCollection items, Strip s)
    {
        items.Clear();
        foreach (IntPtr w in Native.OpenPwas())
        {
            IntPtr h = w;
            if (s.Tabs.Exists(delegate(Tab t) { return t.H == h; })) continue;
            items.Add("Add: " + Native.Title(h).Replace("&", "&&"), null, delegate { s.Add(h); });
        }
        if (items.Count == 0) { ToolStripItem none = items.Add("No other PWAs are open"); none.Enabled = false; }
        else items.Add("Add all open PWAs", null, delegate { MergeAll(s); });
        ToolStripMenuItem open = new ToolStripMenuItem("Open and add");
        foreach (Installed x in InstalledApps())
        {
            Installed a = x;
            open.DropDownItems.Add(a.Name.Replace("&", "&&"), null, delegate { s.Expect(a.Id); Process.Start(a.File); });
        }
        if (open.DropDownItems.Count > 0) { items.Add(new ToolStripSeparator()); items.Add(open); }
    }

    public static ContextMenuStrip AddMenu(Strip s) { ContextMenuStrip m = new ContextMenuStrip(); Fill(m.Items, s); return m; }
    public static void MergeAll(Strip s) { foreach (IntPtr h in Native.OpenPwas()) s.Add(h); }

    static Icon MakeIcon()
    {
        Bitmap b = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.FillRectangle(Brushes.SteelBlue, 2, 10, 28, 20);
            g.FillRectangle(Brushes.SteelBlue, 2, 3, 12, 8);
            g.FillRectangle(Brushes.LightSteelBlue, 16, 3, 12, 6);
        }
        return Icon.FromHandle(b.GetHicon());
    }

    [STAThread]
    public static void Main(string[] args)
    {
        bool mine;
        using (Mutex m = new Mutex(true, "PwaView.SingleInstance", out mine))
        {
            if (!mine) { if (Array.IndexOf(args, "--startup") < 0) MessageBox.Show("PWA View is already running. Look for its icon near the clock.", "PWA View"); return; }
            Application.EnableVisualStyles();
            Strip s = new Strip();
            NotifyIcon n = new NotifyIcon(); n.Icon = MakeIcon(); n.Text = "PWA View"; n.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Opening += delegate(object o, System.ComponentModel.CancelEventArgs e)
            {
                Fill(menu.Items, s);
                menu.Items.Add(new ToolStripSeparator());
                ToolStripItem un = menu.Items.Add("Unmerge all", null, delegate { s.RemoveAll(); Saved.SetMerged(false); }); un.Enabled = s.Tabs.Count > 0;
                ToolStripItem last = menu.Items.Add("Restore last group", null, delegate { s.Restore(0); }); last.Enabled = Saved.Read() != null;
                menu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem st = new ToolStripMenuItem("Start with Windows"); st.Checked = StartsWithWindows;
                st.Click += delegate { StartsWithWindows = !StartsWithWindows; }; menu.Items.Add(st);
                ToolStripMenuItem re = new ToolStripMenuItem("Reopen my group at start"); re.Checked = Saved.Reopen;
                re.Click += delegate { Saved.Reopen = !Saved.Reopen; }; menu.Items.Add(re);
                menu.Items.Add("Exit", null, delegate { s.SaveNow(false); s.RemoveAll(); Application.Exit(); });
                e.Cancel = false;
            };
            n.ContextMenuStrip = menu;
            n.DoubleClick += delegate { MergeAll(s); };
            bool atLogin = Array.IndexOf(args, "--startup") >= 0;
            Saved g = Saved.Read();
            if (g != null && g.Merged && Saved.Reopen) s.Restore(atLogin ? 8 : 0);
            if (!atLogin) n.ShowBalloonTip(5000, "PWA View is running", "Double-click this icon to merge all open PWAs. Right-click it to pick them.", ToolTipIcon.Info);
            Application.Run();
            n.Visible = false; s.Dispose();
        }
    }
}
