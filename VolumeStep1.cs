// VolumeStep1 - 音量媒体键每次 1%，并自绘「猫雨雫」主题音量提示
// 用法: VolumeStep1.exe [--log <日志文件>] [--step <百分比，默认1>] [--noosd]
// 素材: 同目录 avatar.png（头像），缺省时退化为渐变色占位
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    private const int WH_KEYBOARD_LL = 13;
    private const int VK_VOLUME_DOWN = 0xAE;
    private const int VK_VOLUME_UP = 0xAF;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    // ---------- Core Audio (COM) ----------
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float level, ref Guid ctx);
        int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        int GetMasterVolumeLevel(out float level);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint channel, float level, ref Guid ctx);
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
        int GetChannelVolumeLevel(uint channel, out float level);
        int GetChannelVolumeLevelScalar(uint channel, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    // ---------- 素材 ----------
    internal static class Assets
    {
        internal static Image Avatar;
        internal static Image AvatarGray;

        internal static void Load(string dir)
        {
            Avatar = LoadImage(Path.Combine(dir, "avatar.png"));
            if (Avatar != null) AvatarGray = Desaturate(Avatar, 0.28f);
        }

        private static Image LoadImage(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (FileStream fs = File.OpenRead(path))
                using (Image src = Image.FromStream(fs))
                {
                    return new Bitmap(src);
                }
            }
            catch
            {
                return null;
            }
        }

        private static Image Desaturate(Image src, float keepColor)
        {
            Bitmap bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            using (ImageAttributes ia = new ImageAttributes())
            {
                float c = keepColor;
                float r = 0.299f * (1 - c);
                float gg = 0.587f * (1 - c);
                float b = 0.114f * (1 - c);
                ColorMatrix cm = new ColorMatrix(new float[][]
                {
                    new float[] { r + c, r, r, 0, 0 },
                    new float[] { gg, gg + c, gg, 0, 0 },
                    new float[] { b, b, b + c, 0, 0 },
                    new float[] { 0, 0, 0, 1, 0 },
                    new float[] { 0.02f, 0.02f, 0.02f, 0, 1 }
                });
                ia.SetColorMatrix(cm);
                g.DrawImage(src, new Rectangle(0, 0, bmp.Width, bmp.Height),
                    0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            return bmp;
        }
    }

    // ---------- 状态 ----------
    private static HookProc hookProc;
    private static IntPtr hookId = IntPtr.Zero;
    private static IAudioEndpointVolume endpoint;
    private static readonly object Gate = new object();
    private static string logPath;
    private static int stepPercent = 1;
    private static bool showOsd = true;
    private static readonly List<VolumeOsd> osds = new List<VolumeOsd>();

    internal static void Log(string text)
    {
        if (string.IsNullOrEmpty(logPath)) return;
        try
        {
            File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + text + Environment.NewLine);
        }
        catch
        {
        }
    }

    private static IAudioEndpointVolume GetEndpoint()
    {
        try
        {
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
            IMMDevice device;
            if (enumerator.GetDefaultAudioEndpoint(0, 0, out device) != 0 || device == null) return null;
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object obj;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) != 0 || obj == null) return null;
            return (IAudioEndpointVolume)obj;
        }
        catch
        {
            return null;
        }
    }

    private static bool Adjust(int direction)
    {
        lock (Gate)
        {
            if (endpoint == null)
            {
                endpoint = GetEndpoint();
                if (endpoint == null)
                {
                    Log("no audio endpoint, pass through");
                    return false;
                }
            }

            float current;
            if (endpoint.GetMasterVolumeLevelScalar(out current) != 0)
            {
                endpoint = null;
                return false;
            }

            int percent = (int)Math.Round(current * 100.0);
            int target = percent + direction * stepPercent;
            if (target < 0) target = 0;
            if (target > 100) target = 100;

            bool muted = false;
            try
            {
                endpoint.GetMute(out muted);
            }
            catch
            {
            }

            if (target == percent && !muted)
            {
                ShowOsd(percent);
                Log("clamp at " + percent + "%, key swallowed");
                return true;    // 到顶/到底也吞掉按键，不让系统再按 2% 调、也不弹系统音量条
            }

            Guid ctx = Guid.Empty;
            if (endpoint.SetMasterVolumeLevelScalar(target / 100f, ref ctx) != 0)
            {
                endpoint = null;
                return false;
            }
            if (muted && target > 0)
            {
                try
                {
                    endpoint.SetMute(false, ref ctx);
                }
                catch
                {
                }
            }

            ShowOsd(target);
            Log("volume " + percent + "% -> " + target + "%");
            return true;
        }
    }

    private static void ShowOsd(int percent)
    {
        if (!showOsd) return;
        try
        {
            Screen[] screens = Screen.AllScreens;
            if (osds.Count != screens.Length) RebuildOsds(screens);
            for (int i = 0; i < osds.Count; i++)
            {
                osds[i].ShowVolume(percent);
            }
        }
        catch
        {
        }
    }

    /// <summary>每块屏幕一个浮层，一起淡入淡出。</summary>
    private static void RebuildOsds(Screen[] screens)
    {
        for (int i = 0; i < osds.Count; i++)
        {
            try
            {
                osds[i].Hide();
                osds[i].Dispose();
            }
            catch
            {
            }
        }
        osds.Clear();
        for (int i = 0; i < screens.Length; i++)
        {
            osds.Add(new VolumeOsd(screens[i]));
        }
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int message = wParam.ToInt32();
                if (message == WM_KEYDOWN || message == WM_SYSKEYDOWN)
                {
                    KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    int vk = (int)info.vkCode;
                    if (vk == VK_VOLUME_UP && Adjust(1)) return (IntPtr)1;
                    if (vk == VK_VOLUME_DOWN && Adjust(-1)) return (IntPtr)1;
                }
            }
        }
        catch
        {
        }
        return CallNextHookEx(hookId, nCode, wParam, lParam);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--log" && i + 1 < args.Length) logPath = args[i + 1];
            if (args[i] == "--step" && i + 1 < args.Length) int.TryParse(args[i + 1], out stepPercent);
            if (args[i] == "--noosd") showOsd = false;
        }
        if (stepPercent < 1) stepPercent = 1;

        bool created;
        Mutex mutex = new Mutex(true, "Global\\VolumeStep1_SingleInstance", out created);
        if (!created) return 0;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        Assets.Load(exeDir);

        endpoint = GetEndpoint();

        if (showOsd) RebuildOsds(Screen.AllScreens);

        hookProc = HookCallback;
        using (Process current = Process.GetCurrentProcess())
        using (ProcessModule module = current.MainModule)
        {
            hookId = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(module.ModuleName), 0);
        }
        if (hookId == IntPtr.Zero)
        {
            Log("SetWindowsHookEx failed: " + Marshal.GetLastWin32Error());
            return 1;
        }

        Log("started, step=" + stepPercent + "%, osd=" + showOsd);

        Application.Run(new ApplicationContext());

        if (hookId != IntPtr.Zero) UnhookWindowsHookEx(hookId);
        GC.KeepAlive(mutex);
        return 0;
    }
}

/// <summary>「猫雨雫」主题音量浮层：奶白半透明卡片 + 圆形头像 + 薄荷→粉渐变音量条。</summary>
internal sealed class VolumeOsd : Form
{
    // 设计尺寸（96 DPI 下的逻辑像素）
    private const float CardW = 340f;
    private const float CardH = 100f;
    private const float Shadow = 9f;

    private int percent;
    private bool muted;
    private int state;            // 1 淡入 2 停留 3 淡出
    private DateTime stamp;
    private readonly System.Windows.Forms.Timer timer;
    private readonly Screen screen;
    private float scale = 1f;

    private static readonly Color AccentPink = Color.FromArgb(226, 105, 154);
    private static readonly Color AccentMint = Color.FromArgb(150, 210, 226);
    private static readonly Color AccentPinkSoft = Color.FromArgb(246, 168, 196);
    private static readonly Color TextMain = Color.FromArgb(88, 102, 120);
    private static readonly Color TextSub = Color.FromArgb(160, 173, 190);
    private static readonly Color TrackColor = Color.FromArgb(228, 236, 244);

    private const double MaxOpacity = 0.97;
    private bool logged;

    public VolumeOsd(Screen target)
    {
        screen = target ?? Screen.PrimaryScreen;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(250, 252, 255);
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                 | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Opacity = 0;

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 16;
        timer.Tick += OnTick;

        UpdateScale();
        ApplySize();
    }

    private void UpdateScale()
    {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
        {
            scale = g.DpiX / 96f;
        }
        if (scale < 0.8f) scale = 0.8f;
        if (scale > 3f) scale = 3f;
    }

    private void ApplySize()
    {
        int w = (int)((CardW + Shadow * 2) * scale);
        int h = (int)((CardH + Shadow * 2) * scale);
        if (Size.Width != w || Size.Height != h)
        {
            Size = new Size(w, h);
            ApplyRoundRegion();
        }
    }

    private void ApplyRoundRegion()
    {
        using (GraphicsPath path = RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), (int)(14 * scale)))
        {
            Region old = Region;
            if (old != null) old.Dispose();
            Region = new Region(path);
        }
    }

    private static GraphicsPath RoundRect(RectangleF rect, float radius)
    {
        GraphicsPath path = new GraphicsPath();
        float d = radius * 2f;
        if (d <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override bool ShowWithoutActivation
    {
        get { return true; }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000080;  // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x00000020;  // WS_EX_TRANSPARENT（鼠标穿透）
            return cp;
        }
    }

    public void ShowVolume(int value)
    {
        UpdateScale();
        ApplySize();

        Rectangle work = screen.WorkingArea;
        Location = new Point(work.Left + (int)(18 * scale), work.Top + (int)(18 * scale));

        percent = value;
        muted = false;
        Invalidate();

        stamp = DateTime.Now;
        if (!Visible)
        {
            state = 1;
            Opacity = 0.15;
            Show();
        }
        else
        {
            state = 2;
            if (Opacity < MaxOpacity) Opacity = MaxOpacity;
        }
        timer.Start();
    }

    private void OnTick(object sender, EventArgs e)
    {
        double ms = (DateTime.Now - stamp).TotalMilliseconds;
        if (state == 1)
        {
            Opacity = Math.Min(MaxOpacity, 0.15 + ms / 150.0 * (MaxOpacity - 0.15));
            if (ms >= 150)
            {
                state = 2;
                Opacity = Math.Min(MaxOpacity, 0.15 + ms / 150.0 * (MaxOpacity - 0.15));
                stamp = DateTime.Now;
            }
        }
        else if (state == 2)
        {
            if (!logged && ms >= 350)
            {
                logged = true;
                Program.Log("osd " + screen.DeviceName + " opacity=" + Opacity.ToString("0.00")
                    + " size=" + Width + "x" + Height + " pos=" + Location.X + "," + Location.Y);
            }
            if (ms >= 1200)
            {
                state = 3;
                stamp = DateTime.Now;
            }
        }
        else
        {
            double left = 1.0 - ms / 240.0;
            if (left <= 0.03)
            {
                timer.Stop();
                Hide();
                Opacity = 0;
                state = 0;
            }
            else
            {
                Opacity = MaxOpacity * left;
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float s = scale;
        float ox = Shadow * s;
        float oy = Shadow * s;
        RectangleF card = new RectangleF(ox, oy, CardW * s, CardH * s);
        float radius = 14f * s;

        // 卡片阴影
        for (int i = 2; i >= 1; i--)
        {
            RectangleF sh = card;
            sh.Inflate(i * 1.8f * s, i * 1.8f * s);
            sh.Offset(0, 1.6f * s);
            using (GraphicsPath p = RoundRect(sh, radius + i * 1.8f * s))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(i == 2 ? 10 : 14, 70, 100, 140)))
            {
                g.FillPath(b, p);
            }
        }

        // 卡片底：奶白 + 上白下粉的柔和渐变
        using (GraphicsPath p = RoundRect(card, radius))
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(251, 252, 254)))
            {
                g.FillPath(b, p);
            }

            Region clip = g.Clip;
            g.SetClip(p, CombineMode.Intersect);
            using (LinearGradientBrush b = new LinearGradientBrush(card,
                Color.FromArgb(255, 255, 255, 255), Color.FromArgb(120, 255, 235, 244), 90f))
            {
                g.FillRectangle(b, card);
            }
            using (LinearGradientBrush b = new LinearGradientBrush(card,
                Color.FromArgb(45, 224, 240, 250), Color.FromArgb(0, 224, 240, 250), 0f))
            {
                g.FillRectangle(b, card);
            }
            g.Clip = clip;

            using (Pen pen = new Pen(Color.FromArgb(120, 214, 224, 238), Math.Max(1f, 1f * s)))
            {
                g.DrawPath(pen, p);
            }
        }

        // 头像
        float avSize = 68f * s;
        float avX = card.X + 16f * s;
        float avY = card.Y + (card.Height - avSize) / 2f;
        RectangleF avRect = new RectangleF(avX, avY, avSize, avSize);
        using (GraphicsPath avPath = new GraphicsPath())
        {
            avPath.AddEllipse(avRect);
            // 白圈
            using (GraphicsPath ringPath = new GraphicsPath())
            {
                RectangleF ring = avRect;
                ring.Inflate(3f * s, 3f * s);
                ringPath.AddEllipse(ring);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 255, 255)))
                {
                    g.FillPath(b, ringPath);
                }
            }
            Region old = g.Clip;
            g.SetClip(avPath, CombineMode.Intersect);
            Image avatar = muted ? Program.Assets.AvatarGray : Program.Assets.Avatar;
            if (avatar != null)
            {
                g.DrawImage(avatar, avRect);
            }
            else
            {
                using (LinearGradientBrush b = new LinearGradientBrush(avRect,
                    Color.FromArgb(210, 228, 244), Color.FromArgb(246, 205, 224), 60f))
                {
                    g.FillRectangle(b, avRect);
                }
            }
            g.Clip = old;
            using (Pen pen = new Pen(Color.FromArgb(120, 205, 217, 232), Math.Max(1f, 1f * s)))
            {
                g.DrawEllipse(pen, avRect);
            }
        }

        // 文本区
        float bx = card.X + 100f * s;
        float bw = card.Right - 16f * s - bx;

        using (Font labelFont = new Font("Microsoft YaHei UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (Font numFont = new Font("Segoe UI", 23f * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (Font pctFont = new Font("Segoe UI", 10f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (Font capFont = new Font("Microsoft YaHei UI", 9.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            // 标签
            using (SolidBrush b = new SolidBrush(TextMain))
            {
                g.DrawString("音量", labelFont, b, bx, card.Y + 13f * s);
            }

            // 百分比
            string num = percent.ToString();
            float rightEdge = card.Right - 16f * s;
            SizeF numSize = g.MeasureString(num, numFont, PointF.Empty, StringFormat.GenericTypographic);
            SizeF pctSize = g.MeasureString("%", pctFont, PointF.Empty, StringFormat.GenericTypographic);
            float numRight = rightEdge - pctSize.Width - 1.5f * s;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(190, 120, 135, 155)))
            {
                g.DrawString("%", pctFont, b, numRight + 1.5f * s, card.Y + 17f * s, StringFormat.GenericTypographic);
            }
            using (SolidBrush b = new SolidBrush(AccentPink))
            {
                g.DrawString(num, numFont, b, numRight - numSize.Width, card.Y + 7f * s, StringFormat.GenericTypographic);
            }

            // 音量条
            float barH = 10f * s;
            RectangleF bar = new RectangleF(bx, card.Y + 51f * s, bw, barH);
            float barR = barH / 2f;
            using (GraphicsPath p = RoundRect(bar, barR))
            using (SolidBrush b = new SolidBrush(TrackColor))
            {
                g.FillPath(b, p);
            }

            float fill = bar.Width * (percent / 100f);
            if (fill > 0)
            {
                RectangleF fillRect = new RectangleF(bar.X, bar.Y, Math.Max(fill, barH), barH);
                using (GraphicsPath p = RoundRect(fillRect, barR))
                using (LinearGradientBrush b = new LinearGradientBrush(
                    fillRect, Color.FromArgb(118, 198, 220), Color.FromArgb(240, 138, 180), 0f))
                {
                    g.FillPath(b, p);
                }
                // 小圆点
                float dotD = 15f * s;
                RectangleF dot = new RectangleF(fillRect.Right - dotD / 2f, bar.Y + barH / 2f - dotD / 2f, dotD, dotD);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 255, 255)))
                {
                    g.FillEllipse(b, dot);
                }
                using (Pen pen = new Pen(Color.FromArgb(235, 236, 128, 172), Math.Max(1.8f, 2.2f * s)))
                {
                    g.DrawEllipse(pen, dot);
                }
            }

            // 底部小字：爪印 + 猫雨雫
            float capY = card.Y + 70f * s;
            float pawX = bx;
            DrawPaw(g, pawX, capY + 3.5f * s, 3.2f * s, Color.FromArgb(220, 246, 168, 196));
            using (SolidBrush b = new SolidBrush(Color.FromArgb(245, 118, 134, 160)))
            {
                g.DrawString("猫雨雫", capFont, b, pawX + 12f * s, capY);
            }
        }
    }

    private static void DrawPaw(Graphics g, float x, float y, float r, Color color)
    {
        using (SolidBrush b = new SolidBrush(color))
        {
            g.FillEllipse(b, x, y - r * 0.2f, r * 1.5f, r * 1.3f);
            g.FillEllipse(b, x - r * 0.1f, y - r * 1.5f, r * 0.75f, r * 0.85f);
            g.FillEllipse(b, x + r * 0.6f, y - r * 1.9f, r * 0.75f, r * 0.85f);
            g.FillEllipse(b, x + r * 1.3f, y - r * 1.5f, r * 0.75f, r * 0.85f);
        }
    }
}





