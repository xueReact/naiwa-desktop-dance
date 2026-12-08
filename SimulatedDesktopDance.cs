// 奶蛙模拟桌面舞：读取本机真实壁纸与桌面所有 App 图标，在全屏 60fps 模拟桌面上演绎奶蛙动作
// 编译: C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /out:奶蛙模拟桌面舞.exe SimulatedDesktopDance.cs
// 操作: 双击直接播放 | 空格/单击重播 | Esc 或右键退出
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

class DesktopItem
{
    public string Name;
    public Bitmap IconBmp;
    public float OrigX, OrigY;
    public float CurX, CurY;
}

class SimulatedDesktopForm : Form
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", SetLastError = true)] static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    const uint SHGFI_ICON = 0x100;
    const uint SHGFI_LARGEICON = 0x0;

    List<DesktopItem> items = new List<DesktopItem>();
    Bitmap wallpaper;
    System.Windows.Forms.Timer timer;
    Stopwatch sw = new Stopwatch();

    enum Phase { IdleStart, Intro, Breathe, Dance, Freeze, Outro, Done }
    Phase phase = Phase.IdleStart;
    string statusText = "奶蛙桌面舞 · 即将开始 (Esc 退出)";
    float labelAlpha = 1.0f;
    float iconScale = 1.0f; // 桌面 1.0 -> 变身奶蛙时柔和缩小至 0.78，让五官和头部轮廓更清晰

    // 动画布局参数
    // stroke 0: 身体+圆润头部闭合轮廓 (16控制点)
    // stroke 1: 左臂 (3点)
    // stroke 2: 右臂 (3点)
    // stroke 3: 左腿+脚 (4点)
    // stroke 4: 右腿+脚 (4点)
    // stroke 5: 嘴巴 (4点开放弧线：大笑张嘴 / 功夫微笑)
    // stroke 6: 双眼 (2个独立点)
    struct Slot { public int stroke; public double t; }
    List<Slot> slots;
    int[] assign;
    double[] introDelay, outroDelay;
    PointF[] startShape, outroFrom;
    float outroCx, outroCy;
    double sc, ox, oy;
    int iconDrawSize = 44;

    // ---------------- 奶蛙高清姿态关键帧（对照 奶蛙.mp4 精细重绘圆润大头+五官） ----------------
    static double[][][] K = new double[][][] {
        Pose( // 0: 0.00s 站立憨笑（圆圆大头 + 明显双眼 + 开心张大嘴）
            new double[]{
                955,95,   1030,115, 1075,180, 1110,275, 1185,395, 1220,545, 1190,695, 1100,785,
                965,805,  835,785,  745,690,  735,535,  785,390,  845,275,  850,180,  890,115
            },
            new double[]{805,435, 745,555, 725,675},
            new double[]{1135,435, 1170,565, 1160,715},
            new double[]{845,785, 865,865, 840,915, 745,930},
            new double[]{1070,790, 1125,915, 1135,990, 1020,1040},
            new double[]{895,245, 930,285, 975,285, 1005,245}, // 张嘴大笑 U 形嘴
            new double[]{885,185, 1005,185}),

        Pose( // 1: 0.62s 弯腰捂肚大笑（圆头向前低俯 + 捂肚子 + 张嘴笑）
            new double[]{
                780,295,  935,295,  1095,335, 1205,435, 1245,575, 1205,710, 1115,780, 990,795,
                865,770,  795,665,  765,555,  705,535,  625,495,  600,415,  645,340,  705,305
            },
            new double[]{835,485, 815,580, 865,655},
            new double[]{1095,470, 1065,585, 985,650},
            new double[]{880,770, 855,865, 835,915, 740,930},
            new double[]{1115,780, 1125,905, 1125,995, 1020,1040},
            new double[]{705,475, 735,510, 765,505, 775,465}, // 低头张嘴大笑
            new double[]{665,420, 710,385}),

        Pose( // 2: 1.45s 后仰望天大笑（圆头大幅向后仰起 + 朝天大嘴 + 抱肚子）
            new double[]{
                1140,210, 1220,235, 1265,305, 1265,415, 1225,565, 1165,715, 1085,815, 965,840,
                830,810,  745,700,  735,550,  785,425,  885,355,  995,300,  1055,245, 1090,215
            },
            new double[]{860,460, 765,515, 775,595},
            new double[]{1130,500, 1045,585, 920,610},
            new double[]{845,810, 820,880, 835,915, 745,930},
            new double[]{1070,825, 1110,945, 1125,1005, 1025,1045},
            new double[]{1115,285, 1155,255, 1200,265, 1215,305}, // 仰天张大嘴
            new double[]{1145,330, 1210,340}),

        Pose( // 3: 3.72s 回正收势（圆润奶蛙头朝左前方 + 淡定小嘴 + 双眼清晰）
            new double[]{
                785,105,  865,125,  935,190,  1035,285, 1145,405, 1195,555, 1165,700, 1085,785,
                960,805,  835,785,  745,685,  715,535,  720,385,  740,290,  705,215,  725,135
            },
            new double[]{760,435, 730,555, 780,655},
            new double[]{1070,435, 1065,575, 965,655},
            new double[]{850,785, 865,865, 840,910, 745,925},
            new double[]{1065,790, 1120,925, 1135,990, 1020,1035},
            new double[]{735,255, 765,260, 795,258, 825,252}, // 淡定微笑
            new double[]{745,185, 825,185}),

        Pose( // 4: 4.15s 功夫起手式定格（圆头正气凛然 + 清晰双眼微笑 + 左掌右拳 + 扎马步）
            new double[]{
                855,105,  935,125,  995,195,  1065,295, 1145,420, 1170,565, 1135,700, 1065,785,
                905,805,  735,785,  660,680,  660,535,  715,395,  775,295,  770,210,  795,135
            },
            new double[]{730,420, 595,385, 480,285},
            new double[]{1055,450, 1020,550, 865,495},
            new double[]{725,780, 645,860, 665,945, 545,965},
            new double[]{1070,785, 1165,875, 1190,990, 1265,1025},
            new double[]{805,255, 835,260, 865,258, 890,252}, // 自信功夫微笑
            new double[]{815,185, 895,185}),
    };

    static double[] KT = { 0.00, 0.62, 1.45, 2.35, 3.25, 3.72, 4.15, 4.65 };
    static int[]    KI = { 0,    1,    2,    1,    2,    3,    4,    4    };
    static bool[] StrokeClosed = { true, false, false, false, false, false, false };
    const double DanceSpeed = 1.20;

    static double[][] Pose(double[] body, double[] la, double[] ra, double[] ll, double[] rl, double[] mouth, double[] eyes)
    { return new double[][] { body, la, ra, ll, rl, mouth, eyes }; }

    public SimulatedDesktopForm(bool headless, int customW, int customH)
    {
        var wa = Screen.PrimaryScreen.WorkingArea;
        int w = headless ? customW : wa.Width;
        int h = headless ? customH : wa.Height;
        if (headless) iconDrawSize = Math.Max(28, (int)Math.Round(44.0 * h / 1392.0));

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = headless ? new Rectangle(0, 0, w, h) : wa;
        TopMost = !headless;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(14, 24, 44);
        Text = "奶蛙模拟桌面舞";

        LoadWallpaper(w, h);
        LoadRealDesktopIcons(w, h, headless ? (float)w / wa.Width : 1f, headless ? (float)h / wa.Height : 1f);
        PrepareAnimation(w, h);

        if (!headless)
        {
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
                else if (e.KeyCode == Keys.Space && phase == Phase.Done) Restart();
            };
            MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right) Close();
                else if (e.Button == MouseButtons.Left && phase == Phase.Done) Restart();
            };

            timer = new System.Windows.Forms.Timer { Interval = 16 };
            timer.Tick += (s, e) => { StepFrame(sw.Elapsed.TotalSeconds, false); Invalidate(); };
            sw.Start();
            timer.Start();
        }
    }

    public void RecordFrames(string outDir, int fps, int w, int h)
    {
        Directory.CreateDirectory(outDir);
        double dt = 1.0 / fps;
        double phaseT = 0;
        int idx = 0;
        double doneHold = 0;
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            while (idx < fps * 25)
            {
                bool phaseChanged = StepFrame(phaseT, true);
                if (phaseChanged) phaseT = 0;
                else phaseT += dt;
                RenderScene(g);
                bmp.Save(Path.Combine(outDir, string.Format("f_{0:D4}.png", idx++)), ImageFormat.Png);
                if (phase == Phase.Done)
                {
                    doneHold += dt;
                    if (doneHold >= 0.8) break;
                }
            }
        }
    }

    void Restart()
    {
        phase = Phase.IdleStart;
        labelAlpha = 1f;
        iconScale = 1f;
        statusText = "奶蛙桌面舞 · 即将开始 (Esc 退出)";
        for (int i = 0; i < items.Count; i++) { items[i].CurX = items[i].OrigX; items[i].CurY = items[i].OrigY; }
        sw.Restart();
    }

    void LoadWallpaper(int w, int h)
    {
        wallpaper = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(wallpaper))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            bool loaded = false;
            try
            {
                string path = null;
                using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                    if (key != null) path = key.GetValue("WallPaper") as string;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    using (var src = Image.FromFile(path))
                    {
                        float rw = (float)w / src.Width, rh = (float)h / src.Height;
                        float s = Math.Max(rw, rh);
                        float dw = src.Width * s, dh = src.Height * s;
                        g.DrawImage(src, (w - dw) / 2f, (h - dh) / 2f, dw, dh);
                        loaded = true;
                    }
                }
            }
            catch { }

            if (!loaded)
            {
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, w, h),
                    Color.FromArgb(14, 30, 62), Color.FromArgb(24, 62, 118), 45f))
                    g.FillRectangle(br, 0, 0, w, h);
            }
            using (var dim = new SolidBrush(Color.FromArgb(26, 0, 0, 0)))
                g.FillRectangle(dim, 0, 0, w, h);
        }
    }

    void LoadRealDesktopIcons(int w, int h, float sx, float sy)
    {
        var paths = new List<string>();
        string[] dirs = {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in dirs)
        {
            if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
            try
            {
                foreach (var entry in Directory.GetFileSystemEntries(d))
                {
                    string fn = Path.GetFileName(entry);
                    if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Add(fn)) paths.Add(entry);
                }
            }
            catch { }
        }

        var savedPts = new List<PointF>();
        string backup = Path.Combine(Path.GetTempPath(), "desktop_dance_backup.txt");
        if (File.Exists(backup))
        {
            try
            {
                foreach (var line in File.ReadAllLines(backup))
                {
                    var parts = line.Split(',');
                    if (parts.Length == 2)
                        savedPts.Add(new PointF((float.Parse(parts[0]) + 36) * sx, (float.Parse(parts[1]) + 32) * sy));
                }
            }
            catch { }
        }

        int cellW = Math.Max(48, (int)Math.Round(84 * sx));
        int cellH = Math.Max(56, (int)Math.Round(100 * sy));
        int startX = Math.Max(26, (int)Math.Round(48 * sx));
        int startY = Math.Max(26, (int)Math.Round(46 * sy));
        int rows = Math.Max(4, (h - startY) / cellH);

        for (int i = 0; i < paths.Count; i++)
        {
            string p = paths[i];
            string name = Path.GetFileName(p);
            if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                name = Path.GetFileNameWithoutExtension(p);

            Bitmap bmp = ExtractIconBitmap(p);
            float x, y;
            if (i < savedPts.Count && savedPts[i].X >= 10 && savedPts[i].X <= w - 20 && savedPts[i].Y >= 10 && savedPts[i].Y <= h - 20)
            {
                x = savedPts[i].X; y = savedPts[i].Y;
            }
            else
            {
                int col = i / rows, row = i % rows;
                x = startX + col * cellW;
                y = startY + row * cellH;
            }
            items.Add(new DesktopItem { Name = name, IconBmp = bmp, OrigX = x, OrigY = y, CurX = x, CurY = y });
        }

        int minCount = 60;
        Color[] palette = { Color.FromArgb(52,152,219), Color.FromArgb(46,204,113), Color.FromArgb(155,89,182), Color.FromArgb(230,126,34), Color.FromArgb(231,76,60), Color.FromArgb(26,188,156) };
        while (items.Count < minCount)
        {
            int i = items.Count;
            int col = i / rows, row = i % rows;
            float x = startX + col * cellW, y = startY + row * cellH;
            items.Add(new DesktopItem { Name = "App " + (i + 1), IconBmp = MakeFallbackIcon(palette[i % palette.Length]), OrigX = x, OrigY = y, CurX = x, CurY = y });
        }
    }

    Bitmap ExtractIconBitmap(string path)
    {
        try
        {
            var shfi = new SHFILEINFO();
            IntPtr res = SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf(shfi), SHGFI_ICON | SHGFI_LARGEICON);
            if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                using (var ico = Icon.FromHandle(shfi.hIcon))
                {
                    var bmp = new Bitmap(iconDrawSize, iconDrawSize, PixelFormat.Format32bppPArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawIcon(ico, new Rectangle(0, 0, iconDrawSize, iconDrawSize));
                    }
                    DestroyIcon(shfi.hIcon);
                    return bmp;
                }
            }
        }
        catch { }
        return MakeFallbackIcon(Color.FromArgb(72, 138, 224));
    }

    Bitmap MakeFallbackIcon(Color c)
    {
        var bmp = new Bitmap(iconDrawSize, iconDrawSize, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(c)) g.FillEllipse(br, 4, 4, iconDrawSize - 8, iconDrawSize - 8);
            using (var pen = new Pen(Color.FromArgb(140, Color.White), 2f)) g.DrawEllipse(pen, 5, 5, iconDrawSize - 10, iconDrawSize - 10);
        }
        return bmp;
    }

    void PrepareAnimation(int w, int h)
    {
        int n = items.Count;
        double minX = 480, maxX = 1265, minY = 95, maxY = 1045;
        sc = h * 0.86 / (maxY - minY);
        ox = w / 2.0 - (minX + maxX) / 2.0 * sc;
        oy = h * 0.08 - minY * sc;

        slots = MakeSlots(n);
        startShape = BuildLayout(PoseAt(0));

        var cost = new double[n, n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                cost[i, j] = Sq(items[i].OrigX - startShape[j].X) + Sq(items[i].OrigY - startShape[j].Y);
        assign = Hungarian(cost, n);

        double cx = 0, cy = 0; foreach (var p in startShape) { cx += p.X; cy += p.Y; } cx /= n; cy /= n;
        introDelay = new double[n]; double maxD = 1;
        for (int i = 0; i < n; i++) { introDelay[i] = Math.Sqrt(Sq(items[i].OrigX - cx) + Sq(items[i].OrigY - cy)); maxD = Math.Max(maxD, introDelay[i]); }
        for (int i = 0; i < n; i++) introDelay[i] /= maxD;
    }

    bool StepFrame(double t, bool headless)
    {
        int n = items.Count;
        bool changed = false;

        if (phase == Phase.IdleStart)
        {
            if (t >= 0.75)
            {
                phase = Phase.Intro;
                changed = true;
                if (!headless) sw.Restart();
            }
        }
        else if (phase == Phase.Intro)
        {
            double dur = 2.1, stagger = 0.55;
            bool done = true;
            for (int i = 0; i < n; i++)
            {
                double u = (t - introDelay[i] * stagger) / (dur - stagger);
                if (u < 1) done = false;
                double ea = EaseInOut(u);
                float ax = items[i].OrigX, ay = items[i].OrigY;
                var b = startShape[assign[i]];
                double dx = b.X - ax, dy = b.Y - ay, len = Math.Sqrt(dx * dx + dy * dy) + 1e-6;
                double arc = Math.Sin(Math.PI * ea) * Math.Min(24, len * 0.05);
                items[i].CurX = (float)(ax + dx * ea - dy / len * arc);
                items[i].CurY = (float)(ay + dy * ea + dx / len * arc);
            }
            labelAlpha = (float)Math.Max(0, 1.0 - t / 0.85);
            iconScale = (float)(1.0 - 0.22 * Smooth(t / dur));
            if (done) { iconScale = 0.78f; phase = Phase.Breathe; changed = true; if (!headless) sw.Restart(); }
        }
        else if (phase == Phase.Breathe)
        {
            double dur = 0.65;
            double k = 1.0 + 0.022 * Math.Sin(Math.Min(1, t / dur) * Math.PI);
            double cx = 0, cy = 0; foreach (var p in startShape) { cx += p.X; cy += p.Y; } cx /= n; cy /= n;
            for (int i = 0; i < n; i++)
            {
                var p = startShape[assign[i]];
                items[i].CurX = (float)(cx + (p.X - cx) * k);
                items[i].CurY = (float)(cy + (p.Y - cy) * k);
            }
            if (t >= dur) { phase = Phase.Dance; changed = true; if (!headless) sw.Restart(); }
        }
        else if (phase == Phase.Dance)
        {
            double end = KT[KT.Length - 1] * DanceSpeed;
            var shape = BuildLayout(PoseAt(Math.Min(t, end) / DanceSpeed));
            for (int i = 0; i < n; i++) { items[i].CurX = shape[assign[i]].X; items[i].CurY = shape[assign[i]].Y; }
            if (t >= end) { phase = Phase.Freeze; changed = true; if (!headless) sw.Restart(); }
        }
        else if (phase == Phase.Freeze)
        {
            if (t >= (headless ? 2.6 : 3.2))
            {
                outroFrom = new PointF[n];
                outroCx = 0; outroCy = 0;
                for (int i = 0; i < n; i++) { outroFrom[i] = new PointF(items[i].CurX, items[i].CurY); outroCx += items[i].CurX; outroCy += items[i].CurY; }
                outroCx /= n; outroCy /= n;
                outroDelay = new double[n]; double md = 1;
                for (int i = 0; i < n; i++) { outroDelay[i] = Math.Sqrt(Sq(items[i].OrigX - outroCx) + Sq(items[i].OrigY - outroCy)); md = Math.Max(md, outroDelay[i]); }
                for (int i = 0; i < n; i++) outroDelay[i] = 1.0 - outroDelay[i] / md;
                phase = Phase.Outro;
                changed = true;
                if (!headless) sw.Restart();
            }
        }
        else if (phase == Phase.Outro)
        {
            double squeeze = 0.36, dur = 2.1, stagger = 0.55;
            bool done = true;
            for (int i = 0; i < n; i++)
            {
                var a = outroFrom[i];
                double sq = Smooth(Math.Min(1, t / squeeze));
                double ax = a.X + (outroCx - a.X) * 0.08 * sq;
                double ay = a.Y + (outroCy - a.Y) * 0.08 * sq;
                double u = (t - squeeze - outroDelay[i] * stagger) / (dur - stagger);
                if (u < 1) done = false;
                double ea = EaseInOut(u);
                double dx = items[i].OrigX - ax, dy = items[i].OrigY - ay, len = Math.Sqrt(dx * dx + dy * dy) + 1e-6;
                double arc = Math.Sin(Math.PI * ea) * Math.Min(24, len * 0.05);
                items[i].CurX = (float)(ax + dx * ea + dy / len * arc);
                items[i].CurY = (float)(ay + dy * ea - dx / len * arc);
            }
            iconScale = (float)(0.78 + 0.22 * Smooth((t - squeeze) / dur));
            labelAlpha = (float)Math.Max(0, Math.Min(1, (t - squeeze - 0.9) / 1.1));
            if (done)
            {
                for (int i = 0; i < n; i++) { items[i].CurX = items[i].OrigX; items[i].CurY = items[i].OrigY; }
                iconScale = 1f;
                labelAlpha = 1f;
                phase = Phase.Done;
                changed = true;
            }
        }
        return changed;
    }

    Font labelFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
    Font hudFont = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
    StringFormat labelFmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter };

    protected override void OnPaint(PaintEventArgs e)
    {
        RenderScene(e.Graphics);
    }

    void RenderScene(Graphics g)
    {
        g.DrawImageUnscaled(wallpaper, 0, 0);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        int alpha = (int)Math.Round(labelAlpha * 245);
        int shadowAlpha = (int)Math.Round(labelAlpha * 180);
        Brush textBr = alpha > 5 ? new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)) : null;
        Brush shdBr = alpha > 5 ? new SolidBrush(Color.FromArgb(shadowAlpha, 0, 0, 0)) : null;

        float baseSize = iconDrawSize * iconScale;
        float frogBlend = 1f - labelAlpha;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            int st = slots[assign[i]].stroke;
            // 五官（眼睛、嘴巴）略微精巧一些，并叠加极淡的眼眶/嘴角轮廓光环，让奶蛙脸部表情一目了然
            float s = (phase != Phase.IdleStart && phase != Phase.Done && (st == 5 || st == 6))
                ? baseSize * (st == 6 ? 0.92f : 0.68f)
                : baseSize;
            float half = s / 2f;
            if (frogBlend > 0.05f && (st == 5 || st == 6))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int ga = (int)(frogBlend * (st == 6 ? 210 : 175));
                Color ringCol = st == 6 ? Color.FromArgb(ga, 225, 255, 210) : Color.FromArgb(ga, 255, 220, 120);
                float pad = st == 6 ? 5f : 3f;
                using (var bg = new SolidBrush(Color.FromArgb(ga / 3, ringCol)))
                using (var pen = new Pen(ringCol, st == 6 ? 2.6f : 2.0f))
                {
                    g.FillEllipse(bg, it.CurX - half - pad, it.CurY - half - pad, s + pad * 2, s + pad * 2);
                    g.DrawEllipse(pen, it.CurX - half - pad, it.CurY - half - pad, s + pad * 2, s + pad * 2);
                }
            }
            g.DrawImage(it.IconBmp, it.CurX - half, it.CurY - half, s, s);
            if (textBr != null)
            {
                var rect = new RectangleF(it.CurX - 38, it.CurY + half + 3, 76, 32);
                var srect = new RectangleF(rect.X + 1, rect.Y + 1, rect.Width, rect.Height);
                g.DrawString(it.Name, labelFont, shdBr, srect, labelFmt);
                g.DrawString(it.Name, labelFont, textBr, rect, labelFmt);
            }
        }
        if (textBr != null) textBr.Dispose();
        if (shdBr != null) shdBr.Dispose();
    }

    static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, r * 2, r * 2, 180, 90);
        p.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
        p.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
        p.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---------------- 几何与曲线工具 ----------------
    static double Sq(double x) { return x * x; }
    static double Smooth(double u) { u = Math.Max(0, Math.Min(1, u)); return u * u * (3 - 2 * u); }
    static double EaseInOut(double u) { u = Math.Max(0, Math.Min(1, u)); return u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2; }

    static double StrokeLen(double[] s, bool closed)
    {
        int m = s.Length / 2; double L = 0;
        for (int i = 0; i < (closed ? m : m - 1); i++)
        { int j = (i + 1) % m; L += Math.Sqrt(Sq(s[2 * j] - s[2 * i]) + Sq(s[2 * j + 1] - s[2 * i + 1])); }
        return L;
    }

    static double[] SubdivideClosed(double[] s)
    {
        int m = s.Length / 2, sub = 4;
        var o = new double[m * sub * 2]; int k = 0;
        for (int i = 0; i < m; i++)
        {
            int i0 = (i + m - 1) % m, i1 = i, i2 = (i + 1) % m, i3 = (i + 2) % m;
            for (int j = 0; j < sub; j++)
            {
                double t = (double)j / sub, t2 = t * t, t3 = t2 * t;
                o[k++] = 0.5 * (2 * s[2 * i1] + (-s[2 * i0] + s[2 * i2]) * t + (2 * s[2 * i0] - 5 * s[2 * i1] + 4 * s[2 * i2] - s[2 * i3]) * t2 + (-s[2 * i0] + 3 * s[2 * i1] - 3 * s[2 * i2] + s[2 * i3]) * t3);
                o[k++] = 0.5 * (2 * s[2 * i1 + 1] + (-s[2 * i0 + 1] + s[2 * i2 + 1]) * t + (2 * s[2 * i0 + 1] - 5 * s[2 * i1 + 1] + 4 * s[2 * i2 + 1] - s[2 * i3 + 1]) * t2 + (-s[2 * i0 + 1] + 3 * s[2 * i1 + 1] - 3 * s[2 * i2 + 1] + s[2 * i3 + 1]) * t3);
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
            double d = Math.Sqrt(Sq(s[2 * j] - s[2 * i]) + Sq(s[2 * j + 1] - s[2 * i + 1]));
            if (acc + d >= target || i == segs - 1)
            {
                double u = d < 1e-9 ? 0 : Math.Min(1, Math.Max(0, (target - acc) / d));
                return new[] { s[2 * i] + (s[2 * j] - s[2 * i]) * u, s[2 * i + 1] + (s[2 * j + 1] - s[2 * i + 1]) * u };
            }
            acc += d;
        }
        return new[] { s[0], s[1] };
    }

    static List<Slot> MakeSlots(int n)
    {
        var list = new List<Slot>();
        var k0 = K[0];
        // 双眼固定 2 个点
        int eyes = n >= 20 ? 2 : 0;
        for (int e = 0; e < eyes; e++) list.Add(new Slot { stroke = 6, t = e });
        // 嘴巴固定 5 个点（清晰勾勒大笑 U 嘴与微笑）
        int mouth = n >= 30 ? 5 : 0;
        for (int m = 0; m < mouth; m++) list.Add(new Slot { stroke = 5, t = mouth == 1 ? 0.5 : (double)m / (mouth - 1) });

        int rest = n - eyes - mouth;
        double[] w = new double[5];
        for (int s = 0; s < 5; s++) w[s] = StrokeLen(k0[s], StrokeClosed[s]);
        w[1] *= 1.15; w[2] *= 1.15; w[3] *= 1.10; w[4] *= 1.10;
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
                double t = StrokeClosed[s] ? (double)i / cnt[s] : (cnt[s] == 1 ? 1.0 : (double)i / (cnt[s] - 1));
                if (!StrokeClosed[s] && cnt[s] > 1) t = 0.12 + t * 0.88;
                list.Add(new Slot { stroke = s, t = t });
            }
        return list;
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

    static double[][] PoseAt(double t)
    {
        if (t <= KT[0]) return K[KI[0]];
        for (int i = 0; i < KT.Length - 1; i++)
            if (t <= KT[i + 1]) return LerpPose(K[KI[i]], K[KI[i + 1]], Smooth((t - KT[i]) / (KT[i + 1] - KT[i])));
        return K[KI[KI.Length - 1]];
    }

    PointF[] BuildLayout(double[][] pose)
    {
        var pts = new PointF[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            var sl = slots[i]; double[] p;
            if (sl.stroke == 6) { int e = (int)sl.t; p = new[] { pose[6][2 * e], pose[6][2 * e + 1] }; }
            else p = PointOn(pose[sl.stroke], StrokeClosed[sl.stroke], sl.t);
            pts[i] = new PointF((float)(ox + p[0] * sc), (float)(oy + p[1] * sc));
        }
        return pts;
    }

    static void RenderPreview(string outPath, int n)
    {
        var sls = MakeSlots(n);
        int cellW = 480, cellH = 340;
        using (var bmp = new Bitmap(cellW * 5, cellH))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(20, 26, 38));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            string[] labels = { "0.00s 站立憨笑", "0.62s 弯腰笑", "1.45s 后仰大笑", "3.72s 回正", "4.15s 功夫定格" };
            for (int k = 0; k < 5; k++)
            {
                double scc = (cellH - 46) / 1000.0;
                double oxx = k * cellW + cellW / 2.0 - 915 * scc;
                double oyy = 30 - 95 * scc;
                using (var font = new Font("Microsoft YaHei", 11))
                using (var tb = new SolidBrush(Color.White))
                    g.DrawString(labels[k], font, tb, k * cellW + 14, 8);
                for (int i = 0; i < sls.Count; i++)
                {
                    var sl = sls[i]; double[] p;
                    if (sl.stroke == 6) { int e = (int)sl.t; p = new[] { K[k][6][2 * e], K[k][6][2 * e + 1] }; }
                    else p = PointOn(K[k][sl.stroke], StrokeClosed[sl.stroke], sl.t);
                    float x = (float)(oxx + p[0] * scc), y = (float)(oyy + p[1] * scc);
                    Color c = sl.stroke == 6 ? Color.Cyan :
                              sl.stroke == 5 ? Color.HotPink :
                              sl.stroke == 0 ? Color.Gold :
                              (sl.stroke <= 2 ? Color.OrangeRed : Color.LimeGreen);
                    float r = sl.stroke == 6 ? 5.5f : (sl.stroke == 5 ? 3.5f : 4.2f);
                    using (var b = new SolidBrush(c)) g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
                }
            }
            bmp.Save(outPath, ImageFormat.Png);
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

    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDPIAware();
        if (args.Length > 0 && args[0].ToLower().StartsWith("/preview"))
        {
            RenderPreview(args.Length > 1 ? args[1] : "preview.png", args.Length > 2 ? int.Parse(args[2]) : 94);
            return;
        }
        if (args.Length > 0 && args[0].ToLower().StartsWith("/record"))
        {
            string outDir = args.Length > 1 ? args[1] : "rec_frames";
            int fps = args.Length > 2 ? int.Parse(args[2]) : 30;
            int w = args.Length > 3 ? int.Parse(args[3]) : 1280;
            int h = args.Length > 4 ? int.Parse(args[4]) : 720;
            using (var f = new SimulatedDesktopForm(true, w, h)) f.RecordFrames(outDir, fps, w, h);
            return;
        }
        Application.EnableVisualStyles();
        Application.Run(new SimulatedDesktopForm(false, 0, 0));
    }
}
