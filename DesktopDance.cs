// 奶蛙桌面舞：把桌面所有图标排列成视频中的奶蛙形象，跳完视频动作后定格在最后一帧，最后有序回归原位
// 编译: C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /out:DesktopDance.exe DesktopDance.cs
// 运行: 双击 DesktopDance.exe ；按 Esc 可提前平滑回归 ；DesktopDance.exe /restore 可从备份恢复
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[StructLayout(LayoutKind.Sequential)]
public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IShellWindows
{
    int Count { get; }
    [return: MarshalAs(UnmanagedType.IDispatch)] object Item(object index);
    [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
    void Register([MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass, out int plCookie);
    void RegisterPending(int lThreadId, ref object pvarloc, ref object pvarlocRoot, int swClass, out int plCookie);
    void Revoke(int lCookie);
    void OnNavigate(int lCookie, ref object pvarloc);
    void OnActivated(int lCookie, bool fActive);
    [return: MarshalAs(UnmanagedType.IDispatch)]
    object FindWindowSW(ref object pvarloc, ref object pvarlocRoot, int swClass, out int pHWND, int swfwOptions);
}

[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IServiceProvider_
{
    [return: MarshalAs(UnmanagedType.IUnknown)]
    object QueryService(ref Guid guidService, ref Guid riid);
}

[ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IShellBrowser
{
    void GetWindow(out IntPtr h); void ContextSensitiveHelp(bool f);
    void InsertMenusSB(); void SetMenuSB(); void RemoveMenusSB(); void SetStatusTextSB();
    void EnableModelessSB(); void TranslateAcceleratorSB(); void BrowseObject();
    void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
    [return: MarshalAs(UnmanagedType.IUnknown)] object QueryActiveShellView();
}

[ComImport, Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFolderView2
{
    void GetCurrentViewMode(out uint m); void SetCurrentViewMode(uint m);
    void GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    void Item(int i, out IntPtr pidl);
    void ItemCount(uint flags, out int c);
    void Items(uint flags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    void GetSelectionMarkedItem(out int i); void GetFocusedItem(out int i);
    void GetItemPosition(IntPtr pidl, out POINT pt);
    void GetSpacing(out POINT pt); void GetDefaultSpacing(out POINT pt);
    [PreserveSig] int GetAutoArrange();
    void SelectItem(int i, uint flags);
    void SelectAndPositionItems(uint cidl, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl,
                                [In, MarshalAs(UnmanagedType.LPArray)] POINT[] apt, uint flags);
    void SetGroupBy(); void GetGroupBy(); void SetViewProperty(); void GetViewProperty();
    void SetTileViewProperties(); void SetExtendedTileViewProperties(); void SetText();
    void SetCurrentFolderFlags(uint mask, uint flags);
    void GetCurrentFolderFlags(out uint flags);
}

class StatusHud : Form
{
    Label lbl;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /*WS_EX_NOACTIVATE*/ | 0x00000080 /*WS_EX_TOOLWINDOW*/ | 0x00000020 /*WS_EX_TRANSPARENT*/;
            return cp;
        }
    }
    public StatusHud()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(24, 28, 36);
        Opacity = 0.86;
        Size = new Size(390, 38);
        var wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + 14);
        lbl = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(245, 247, 250),
            Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "奶蛙桌面舞 · 即将开始 (Esc 随时归位)"
        };
        Controls.Add(lbl);
    }
    public void SetText(string s)
    {
        if (lbl.Text != s) { lbl.Text = s; lbl.Refresh(); }
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr FindWindow(string c, string n);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string n);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);

    const uint FWF_AUTOARRANGE = 0x1, FWF_SNAPTOGRID = 0x4;
    const uint SVSI_POSITIONITEM = 0x80;
    static string BackupPath = Path.Combine(Path.GetTempPath(), "desktop_dance_backup.txt");
    static string LogPath = Path.Combine(Path.GetTempPath(), "desktop_dance.log");

    static IFolderView2 view;
    static IntPtr[] pidls;
    static POINT[] orig;
    static uint origFlags;
    static StatusHud hud;

    static void Log(string msg)
    {
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff ") + msg + "\r\n"); } catch { }
    }

    static bool IsDesktopFocused()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        var sb = new StringBuilder(128);
        GetClassName(fg, sb, sb.Capacity);
        string cls = sb.ToString();
        return cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd";
    }

    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDPIAware();
        if (args.Length > 0 && args[0].ToLower().StartsWith("/preview"))
        {
            RenderPreview(args.Length > 1 ? args[1] : "preview.png", args.Length > 2 ? int.Parse(args[2]) : 94);
            return;
        }

        bool createdNew;
        using (var mutex = new Mutex(true, "Global\\NaiwaDesktopDanceSingleInstance", out createdNew))
        {
            if (!createdNew) return;
            try
            {
                try { File.WriteAllText(LogPath, "=== Start " + DateTime.Now.ToString("s") + " ===\r\n"); } catch { }
                view = GetDesktopView();
                int n; view.ItemCount(2, out n);
                Log("iconCount=" + n);
                pidls = new IntPtr[n]; orig = new POINT[n];
                for (int i = 0; i < n; i++) { view.Item(i, out pidls[i]); view.GetItemPosition(pidls[i], out orig[i]); }

                if (args.Length > 0 && args[0].ToLower().Contains("restore")) { RestoreFromBackup(); return; }
                if (n == 0) { MessageBox.Show("桌面上没有找到图标。", "奶蛙桌面舞"); return; }

                SaveBackup();
                object shellApp = null;
                bool toggledDesktop = false;
                try
                {
                    if (!IsDesktopFocused())
                    {
                        var t = Type.GetTypeFromProgID("Shell.Application");
                        if (t != null)
                        {
                            shellApp = Activator.CreateInstance(t);
                            t.InvokeMember("ToggleDesktop", System.Reflection.BindingFlags.InvokeMethod, null, shellApp, null);
                            toggledDesktop = true;
                            Log("ToggleDesktop -> show desktop");
                            Thread.Sleep(550);
                        }
                    }
                }
                catch (Exception ex) { Log("ToggleDesktop err: " + ex.Message); }

                hud = new StatusHud();
                hud.Show();
                Application.DoEvents();

                view.GetCurrentFolderFlags(out origFlags);
                view.SetCurrentFolderFlags(FWF_AUTOARRANGE | FWF_SNAPTOGRID, 0);
                try { Run(n); }
                finally
                {
                    Move(orig);
                    view.SetCurrentFolderFlags(FWF_AUTOARRANGE | FWF_SNAPTOGRID, origFlags);
                    Move(orig);
                    foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
                    if (hud != null) { hud.Close(); hud.Dispose(); hud = null; }
                    if (toggledDesktop && shellApp != null)
                    {
                        try
                        {
                            Thread.Sleep(300);
                            shellApp.GetType().InvokeMember("ToggleDesktop", System.Reflection.BindingFlags.InvokeMethod, null, shellApp, null);
                            Log("ToggleDesktop -> restore windows");
                        }
                        catch { }
                    }
                    Log("=== Done ===");
                }
            }
            catch (Exception e)
            {
                Log("EXCEPTION: " + e.ToString());
                MessageBox.Show("出错了：" + e.Message + "\n\n可运行 恢复桌面图标.bat 恢复图标位置。", "奶蛙桌面舞");
            }
        }
    }

    static IFolderView2 GetDesktopView()
    {
        var sw = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
        object loc = 0, root = 0; int hwnd;
        object disp = sw.FindWindowSW(ref loc, ref root, 8 /*SWC_DESKTOP*/, out hwnd, 1 /*SWFO_NEEDDISPATCH*/);
        Guid sid = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), iid = typeof(IShellBrowser).GUID;
        var browser = (IShellBrowser)((IServiceProvider_)disp).QueryService(ref sid, ref iid);
        return (IFolderView2)browser.QueryActiveShellView();
    }

    static void Move(POINT[] pts)
    {
        view.SelectAndPositionItems((uint)pts.Length, pidls, pts, SVSI_POSITIONITEM);
    }

    static void SaveBackup()
    {
        var lines = new List<string>();
        for (int i = 0; i < orig.Length; i++) lines.Add(orig[i].X + "," + orig[i].Y);
        File.WriteAllLines(BackupPath, lines.ToArray());
    }

    static void RestoreFromBackup()
    {
        if (!File.Exists(BackupPath)) { MessageBox.Show("没有找到备份。", "奶蛙桌面舞"); return; }
        var lines = File.ReadAllLines(BackupPath);
        var pts = (POINT[])orig.Clone();
        for (int i = 0; i < Math.Min(lines.Length, pts.Length); i++)
        { var s = lines[i].Split(','); pts[i] = new POINT(int.Parse(s[0]), int.Parse(s[1])); }
        Move(pts);
        MessageBox.Show("已恢复桌面图标位置。", "奶蛙桌面舞");
    }

    // ---------------- 奶蛙姿态关键帧（取自视频 1920x1080 坐标） ----------------
    static double[][][] K = new double[][][] {
        Pose( // 0: 0.00s 站立憨笑 (f00)
            new double[]{965,108, 1055,165, 1135,310, 1215,480, 1185,685, 1085,785, 845,785, 750,670, 755,470, 835,315, 880,175},
            new double[]{825,425, 765,540, 735,665}, new double[]{1115,425, 1150,565, 1145,725},
            new double[]{845,785, 865,865, 840,910, 745,925}, new double[]{1070,795, 1125,920, 1135,990, 1020,1040},
            new double[]{885,180, 1005,175}),
        Pose( // 1: 0.62s 弯腰捂肚子大笑 (f02 / f07)
            new double[]{910,305, 1105,355, 1215,455, 1240,580, 1190,715, 1105,775, 875,765, 800,645, 725,525, 635,435, 725,335},
            new double[]{835,475, 815,570, 860,650}, new double[]{1090,465, 1065,575, 985,645},
            new double[]{880,765, 855,865, 835,910, 740,925}, new double[]{1110,775, 1125,905, 1125,995, 1020,1040},
            new double[]{695,485, 755,515}),
        Pose( // 2: 1.45s 后仰望天大笑，抱肚子 (f05 / f10)
            new double[]{1145,260, 1245,320, 1245,455, 1195,620, 1130,755, 1055,840, 825,805, 740,675, 740,515, 855,395, 1045,325},
            new double[]{870,445, 765,500, 770,585}, new double[]{1125,490, 1040,575, 915,605},
            new double[]{845,805, 820,880, 835,910, 745,925}, new double[]{1065,840, 1110,945, 1125,1005, 1025,1045},
            new double[]{1175,285, 1225,295}),
        Pose( // 3: 3.72s 回正收势 (f12)
            new double[]{795,115, 915,200, 1065,320, 1185,495, 1165,685, 1085,785, 845,790, 740,675, 715,475, 710,335, 705,215},
            new double[]{755,425, 725,550, 775,655}, new double[]{1065,430, 1060,570, 960,655},
            new double[]{850,785, 865,865, 840,905, 745,920}, new double[]{1065,795, 1120,925, 1135,990, 1020,1035},
            new double[]{705,195, 780,195}),
        Pose( // 4: 4.15s 功夫起手式（定格） (f15)
            new double[]{865,120, 965,190, 1085,330, 1155,505, 1145,660, 1075,785, 730,785, 665,675, 675,515, 750,345, 795,195},
            new double[]{735,415, 595,380, 485,285}, new double[]{1055,445, 1020,545, 870,490},
            new double[]{720,780, 650,860, 665,945, 545,965}, new double[]{1075,790, 1165,875, 1190,990, 1265,1025},
            new double[]{790,195, 855,195}),
    };

    static double[] KT = { 0.00, 0.62, 1.45, 2.35, 3.25, 3.72, 4.15, 4.65 };
    static int[]    KI = { 0,    1,    2,    1,    2,    3,    4,    4    };
    const double DanceSpeed = 1.20;

    static double[][] Pose(double[] body, double[] la, double[] ra, double[] ll, double[] rl, double[] eyes)
    { return new double[][] { body, la, ra, ll, rl, eyes }; }

    static bool[] Closed = { true, false, false, false, false, false };

    struct Slot { public int stroke; public double t; }

    static double StrokeLen(double[] s, bool closed)
    {
        int m = s.Length / 2; double L = 0;
        for (int i = 0; i < (closed ? m : m - 1); i++)
        { int j = (i + 1) % m; L += Math.Sqrt(Sq(s[2*j]-s[2*i]) + Sq(s[2*j+1]-s[2*i+1])); }
        return L;
    }
    static double Sq(double x) { return x * x; }

    static double[] SubdivideClosed(double[] s)
    {
        int m = s.Length / 2, sub = 4;
        var o = new double[m * sub * 2];
        int k = 0;
        for (int i = 0; i < m; i++)
        {
            int i0 = (i + m - 1) % m, i1 = i, i2 = (i + 1) % m, i3 = (i + 2) % m;
            for (int j = 0; j < sub; j++)
            {
                double t = (double)j / sub, t2 = t * t, t3 = t2 * t;
                o[k++] = 0.5 * (2*s[2*i1] + (-s[2*i0]+s[2*i2])*t + (2*s[2*i0]-5*s[2*i1]+4*s[2*i2]-s[2*i3])*t2 + (-s[2*i0]+3*s[2*i1]-3*s[2*i2]+s[2*i3])*t3);
                o[k++] = 0.5 * (2*s[2*i1+1] + (-s[2*i0+1]+s[2*i2+1])*t + (2*s[2*i0+1]-5*s[2*i1+1]+4*s[2*i2+1]-s[2*i3+1])*t2 + (-s[2*i0+1]+3*s[2*i1+1]-3*s[2*i2+1]+s[2*i3+1])*t3);
            }
        }
        return o;
    }

    static double[] PointOn(double[] s, bool closed, double t)
    {
        if (closed) s = SubdivideClosed(s);
        int m = s.Length / 2;
        double L = StrokeLen(s, closed), target = t * L, acc = 0;
        int segs = closed ? m : m - 1;
        for (int i = 0; i < segs; i++)
        {
            int j = (i + 1) % m;
            double d = Math.Sqrt(Sq(s[2*j]-s[2*i]) + Sq(s[2*j+1]-s[2*i+1]));
            if (acc + d >= target || i == segs - 1)
            {
                double u = d < 1e-9 ? 0 : Math.Min(1, Math.Max(0, (target - acc) / d));
                return new[] { s[2*i] + (s[2*j]-s[2*i]) * u, s[2*i+1] + (s[2*j+1]-s[2*i+1]) * u };
            }
            acc += d;
        }
        return new[] { s[0], s[1] };
    }

    static List<Slot> MakeSlots(int n)
    {
        var slots = new List<Slot>();
        var k0 = K[0];
        int eyes = n >= 14 ? 2 : 0;
        for (int e = 0; e < eyes; e++) slots.Add(new Slot { stroke = 5, t = e });
        int rest = n - eyes;
        double[] w = new double[5];
        for (int s = 0; s < 5; s++) w[s] = StrokeLen(k0[s], Closed[s]);
        w[1] *= 1.25; w[2] *= 1.25; w[3] *= 1.15; w[4] *= 1.15;
        int[] cnt = new int[5]; int used = 0;
        if (rest >= 5) for (int s = 0; s < 5; s++) { cnt[s] = 1; used++; }
        while (used < rest)
        {
            int best = 0; double bv = -1;
            for (int s = 0; s < 5; s++) { double v = w[s] / (cnt[s] + 1); if (v > bv) { bv = v; best = s; } }
            cnt[best]++; used++;
        }
        for (int s = 0; s < 5; s++)
            for (int i = 0; i < cnt[s]; i++)
            {
                double t = Closed[s] ? (double)i / cnt[s] : (cnt[s] == 1 ? 1.0 : (double)i / (cnt[s] - 1));
                if (!Closed[s] && cnt[s] > 1) t = 0.10 + t * 0.90;
                slots.Add(new Slot { stroke = s, t = t });
            }
        return slots;
    }

    static double[][] LerpPose(double[][] a, double[][] b, double u)
    {
        var r = new double[a.Length][];
        for (int s = 0; s < a.Length; s++)
        {
            r[s] = new double[a[s].Length];
            for (int i = 0; i < a[s].Length; i++) r[s][i] = a[s][i] + (b[s][i] - a[s][i]) * u;
        }
        return r;
    }

    static double Smooth(double u) { u = Math.Max(0, Math.Min(1, u)); return u * u * (3 - 2 * u); }
    static double EaseInOut(double u) { u = Math.Max(0, Math.Min(1, u)); return u < 0.5 ? 4*u*u*u : 1 - Math.Pow(-2*u + 2, 3) / 2; }

    static double[][] PoseAt(double t)
    {
        if (t <= KT[0]) return K[KI[0]];
        for (int i = 0; i < KT.Length - 1; i++)
            if (t <= KT[i + 1]) return LerpPose(K[KI[i]], K[KI[i + 1]], Smooth((t - KT[i]) / (KT[i + 1] - KT[i])));
        return K[KI[KI.Length - 1]];
    }

    static double sc, ox, oy; static int halfW, halfH;
    static POINT[] Layout(List<Slot> slots, double[][] pose)
    {
        var pts = new POINT[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            var sl = slots[i]; double[] p;
            if (sl.stroke == 5) { int e = (int)sl.t; p = new[] { pose[5][2*e], pose[5][2*e+1] }; }
            else p = PointOn(pose[sl.stroke], Closed[sl.stroke], sl.t);
            pts[i] = new POINT((int)Math.Round(ox + p[0] * sc) - halfW, (int)Math.Round(oy + p[1] * sc) - halfH);
        }
        return pts;
    }

    static void RenderPreview(string outPath, int n)
    {
        var slots = MakeSlots(n);
        int cellW = 480, cellH = 320;
        using (var bmp = new Bitmap(cellW * 5, cellH))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(24, 28, 38));
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            string[] labels = { "0.00s 站立", "0.62s 弯腰笑", "1.45s 后仰笑", "3.72s 回正", "4.15s 功夫定格" };
            for (int k = 0; k < 5; k++)
            {
                sc = (cellH - 40) / 1000.0;
                ox = k * cellW + cellW / 2.0 - 900 * sc;
                oy = 26 - 100 * sc;
                halfW = 0; halfH = 0;
                var pts = Layout(slots, K[k]);
                using (var font = new Font("Microsoft YaHei", 11))
                using (var tb = new SolidBrush(Color.White))
                    g.DrawString(labels[k], font, tb, k * cellW + 12, 8);
                for (int i = 0; i < pts.Length; i++)
                {
                    Color c = slots[i].stroke == 5 ? Color.Cyan :
                              slots[i].stroke == 0 ? Color.Gold :
                              (slots[i].stroke <= 2 ? Color.OrangeRed : Color.LimeGreen);
                    using (var b = new SolidBrush(c))
                        g.FillEllipse(b, pts[i].X - 4, pts[i].Y - 4, 8, 8);
                }
            }
            bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    static int[] Hungarian(double[,] a, int n)
    {
        var u = new double[n + 1]; var v = new double[n + 1]; var p = new int[n + 1]; var way = new int[n + 1];
        for (int i = 1; i <= n; i++)
        {
            p[0] = i; int j0 = 0; var minv = new double[n + 1]; var used = new bool[n + 1];
            for (int j = 0; j <= n; j++) minv[j] = double.MaxValue;
            do
            {
                used[j0] = true; int i0 = p[j0], j1 = 0; double delta = double.MaxValue;
                for (int j = 1; j <= n; j++) if (!used[j])
                {
                    double cur = a[i0 - 1, j - 1] - u[i0] - v[j];
                    if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
                    if (minv[j] < delta) { delta = minv[j]; j1 = j; }
                }
                for (int j = 0; j <= n; j++) if (used[j]) { u[p[j]] += delta; v[j] -= delta; } else minv[j] -= delta;
                j0 = j1;
            } while (p[j0] != 0);
            do { int j1 = way[j0]; p[j0] = p[j1]; j0 = j1; } while (j0 != 0);
        }
        var res = new int[n];
        for (int j = 1; j <= n; j++) res[p[j] - 1] = j - 1;
        return res;
    }

    static bool EscPressed() { return (GetAsyncKeyState(0x1B) & 0x8000) != 0; }

    static void Run(int n)
    {
        POINT spacing; view.GetSpacing(out spacing);
        halfW = spacing.X / 2; halfH = Math.Min(spacing.Y, spacing.X) / 2;
        var wa = Screen.PrimaryScreen.WorkingArea;
        IntPtr lv = FindListView();
        POINT origin = new POINT(0, 0);
        if (lv != IntPtr.Zero) ClientToScreen(lv, ref origin);
        double minX = 485, maxX = 1265, minY = 108, maxY = 1045;
        sc = wa.Height * 0.86 / (maxY - minY);
        ox = (wa.Left - origin.X) + wa.Width / 2.0 - (minX + maxX) / 2.0 * sc;
        oy = (wa.Top - origin.Y) + wa.Height * 0.07 - minY * sc;

        var slots = MakeSlots(n);
        var startShape = Layout(slots, PoseAt(0));

        var cost = new double[n, n];
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
            cost[i, j] = Sq(orig[i].X - startShape[j].X) + Sq(orig[i].Y - startShape[j].Y);
        int[] assign = Hungarian(cost, n);
        Log("Hungarian done");

        var cur = new POINT[n];
        Func<POINT[], int, POINT> slotOf = (arr, i) => arr[assign[i]];

        double cx = 0, cy = 0; foreach (var p in startShape) { cx += p.X; cy += p.Y; } cx /= n; cy /= n;
        var delay = new double[n]; double maxD = 1;
        for (int i = 0; i < n; i++) { delay[i] = Math.Sqrt(Sq(orig[i].X - cx) + Sq(orig[i].Y - cy)); maxD = Math.Max(maxD, delay[i]); }
        for (int i = 0; i < n; i++) delay[i] = delay[i] / maxD;

        var sw = Stopwatch.StartNew();
        bool abort = false;

        // ---- 1. 开始动画：图标按波纹顺序平滑汇聚成奶蛙 ----
        if (hud != null) hud.SetText("奶蛙桌面舞 · 图标有序汇聚中… (Esc 随时归位)");
        int frames = 0;
        double introDur = 2.0, stagger = 0.55;
        while (true)
        {
            double t = sw.Elapsed.TotalSeconds; bool done = true;
            for (int i = 0; i < n; i++)
            {
                double u = (t - delay[i] * stagger) / (introDur - stagger);
                if (u < 1) done = false;
                double e = EaseInOut(u);
                var a = orig[i]; var b = slotOf(startShape, i);
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx*dx + dy*dy) + 1e-6;
                double arc = Math.Sin(Math.PI * e) * Math.Min(28, len * 0.06);
                cur[i] = new POINT((int)(a.X + dx * e - dy / len * arc), (int)(a.Y + dy * e + dx / len * arc));
            }
            Move(cur); frames++; Tick();
            if (EscPressed()) { abort = true; break; }
            if (done) break;
        }
        Log("Intro done, frames=" + frames);

        // ---- 2. 成型亮相：轻呼吸 0.6s ----
        if (!abort) abort = Hold(0.6, () => Layout(slots, PoseAt(0)), assign, cur, true);

        // ---- 3. 奶蛙动作表演 ----
        if (!abort)
        {
            if (hud != null) hud.SetText("奶蛙桌面舞 · 奶蛙动作表演中… (Esc 随时归位)");
            sw.Restart(); frames = 0;
            double end = KT[KT.Length - 1] * DanceSpeed;
            while (true)
            {
                double t = sw.Elapsed.TotalSeconds;
                var shape = Layout(slots, PoseAt(Math.Min(t, end) / DanceSpeed));
                for (int i = 0; i < n; i++) cur[i] = shape[assign[i]];
                Move(cur); frames++; Tick();
                if (EscPressed()) { abort = true; break; }
                if (t >= end) break;
            }
            Log("Dance done, frames=" + frames);
        }

        // ---- 4. 定格最后一帧（功夫起手式）3.0s ----
        if (!abort)
        {
            if (hud != null) hud.SetText("奶蛙桌面舞 · 功夫起手式定格！(Esc 提前归位)");
            abort = Hold(3.0, () => Layout(slots, PoseAt(99)), assign, cur, false);
        }

        // ---- 5. 结束动画：轻收拢蓄力后，按逆向波纹平滑回归原来顺序 ----
        if (hud != null) hud.SetText("奶蛙桌面舞 · 正在有序回归原位…");
        var from = (POINT[])cur.Clone();
        double fcx = 0, fcy = 0; foreach (var p in from) { fcx += p.X; fcy += p.Y; } fcx /= n; fcy /= n;
        var d2 = new double[n]; double md = 1;
        for (int i = 0; i < n; i++) { d2[i] = Math.Sqrt(Sq(orig[i].X - fcx) + Sq(orig[i].Y - fcy)); md = Math.Max(md, d2[i]); }
        sw.Restart(); frames = 0;
        double squeeze = 0.38, outroDur = 2.0;
        while (true)
        {
            double t = sw.Elapsed.TotalSeconds; bool done = true;
            for (int i = 0; i < n; i++)
            {
                POINT a = from[i];
                double sq = Smooth(Math.Min(1, t / squeeze));
                double ax = a.X + (fcx - a.X) * 0.08 * sq, ay = a.Y + (fcy - a.Y) * 0.08 * sq;
                double u = (t - squeeze - (1 - d2[i] / md) * 0.55) / (outroDur - 0.55);
                if (u < 1) done = false;
                double e = EaseInOut(u);
                var b = orig[i];
                double dx = b.X - ax, dy = b.Y - ay, len = Math.Sqrt(dx*dx + dy*dy) + 1e-6;
                double arc = Math.Sin(Math.PI * e) * Math.Min(28, len * 0.06);
                cur[i] = new POINT((int)(ax + dx * e + dy / len * arc), (int)(ay + dy * e - dx / len * arc));
            }
            Move(cur); frames++; Tick();
            if (done) break;
        }
        Log("Outro done, frames=" + frames);
        Move(orig);
    }

    static bool Hold(double dur, Func<POINT[]> shapeFn, int[] assign, POINT[] cur, bool breathe)
    {
        var sw = Stopwatch.StartNew(); var shape = shapeFn();
        double cx = 0, cy = 0; foreach (var p in shape) { cx += p.X; cy += p.Y; } cx /= shape.Length; cy /= shape.Length;
        while (sw.Elapsed.TotalSeconds < dur)
        {
            double t = sw.Elapsed.TotalSeconds;
            double k = breathe ? 1 + 0.022 * Math.Sin(t / dur * Math.PI) : 1;
            for (int i = 0; i < cur.Length; i++)
            {
                var p = shape[assign[i]];
                cur[i] = new POINT((int)(cx + (p.X - cx) * k), (int)(cy + (p.Y - cy) * k));
            }
            Move(cur); Tick();
            if (EscPressed()) return true;
        }
        return false;
    }

    static void Tick() { Application.DoEvents(); Thread.Sleep(15); }

    static IntPtr FindListView()
    {
        IntPtr progman = FindWindow("Progman", null);
        IntPtr def = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr w = IntPtr.Zero;
        while (def == IntPtr.Zero && (w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
            def = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
        return def == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(def, IntPtr.Zero, "SysListView32", null);
    }
}
