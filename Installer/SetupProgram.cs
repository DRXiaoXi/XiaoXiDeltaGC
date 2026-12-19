using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("XiaoXiDeltaGC Setup")]
[assembly: AssemblyDescription("晓夕洲GC检测工具 v3.0.0 安装程序")]
[assembly: AssemblyProduct("XiaoXiDeltaGC")]
[assembly: AssemblyVersion("3.0.0.0")]
[assembly: AssemblyFileVersion("3.0.0.0")]

namespace XiaoXiDeltaGCSetup
{
    internal static class SetupConstants
    {
        public const string AppId = "XiaoXiDeltaGC";
        public const string AppNameCn = "晓夕洲GC检测工具";
        public const string AppVersion = "3.0.0";
        public const string DisplayName = "晓夕洲GC检测工具 (XiaoXiDeltaGC) v3.0.0";
        public const string Publisher = "XiaoXi";
        public const string MainExeName = "XiaoXiDeltaGC.exe";
        public const string UninstallerName = "Uninstall.exe";
        public const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId;

        public static string DefaultInstallDir
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(local, "Programs"), AppId);
            }
        }
    }

    internal static class SetupTheme
    {
        public static readonly Color BgDark = Color.FromArgb(11, 15, 23);
        public static readonly Color CardBg = Color.FromArgb(19, 26, 38);
        public static readonly Color CardBgAlt = Color.FromArgb(24, 33, 48);
        public static readonly Color CardBorder = Color.FromArgb(39, 51, 71);
        public static readonly Color BorderStrong = Color.FromArgb(58, 76, 104);
        public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
        public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
        public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);
        public static readonly Color AccentCyan = Color.FromArgb(56, 189, 248);
        public static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        public static readonly Color AccentGreenHover = Color.FromArgb(5, 150, 105);
        public static readonly Color DangerRed = Color.FromArgb(239, 68, 68);
        public static readonly Color BtnNeutral = Color.FromArgb(30, 41, 59);
        public static readonly Color BtnNeutralHover = Color.FromArgb(45, 59, 82);

        public static GraphicsPath CreateRoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Max(2, radius * 2);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class SetupCard : Panel
    {
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }
        public Color TopAccentColor { get; set; }
        public int CornerRadius { get; set; }

        public SetupCard()
        {
            FillColor = SetupTheme.CardBg;
            BorderColor = SetupTheme.CardBorder;
            TopAccentColor = Color.Transparent;
            CornerRadius = 9;
            BackColor = SetupTheme.CardBg;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : SetupTheme.BgDark);
            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var path = SetupTheme.CreateRoundRect(rect, CornerRadius))
            using (var br = new SolidBrush(FillColor))
            {
                g.FillPath(br, path);
                if (TopAccentColor != Color.Transparent)
                {
                    var old = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    using (var abr = new SolidBrush(TopAccentColor))
                        g.FillRectangle(abr, 0, 0, Width, 3);
                    g.Clip = old;
                }
                using (var pen = new Pen(BorderColor, 1f))
                    g.DrawPath(pen, path);
            }
        }
    }

    internal sealed class SetupButton : Button
    {
        private bool _hover;
        public Color NormalColor { get; set; }
        public Color HoverColor { get; set; }
        public Color BorderColor { get; set; }
        public int CornerRadius { get; set; }

        public SetupButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            CornerRadius = 7;
            NormalColor = SetupTheme.BtnNeutral;
            HoverColor = SetupTheme.BtnNeutralHover;
            BorderColor = SetupTheme.CardBorder;
            ForeColor = SetupTheme.TextPrimary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            var g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : SetupTheme.BgDark);
            var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Color bg = !Enabled ? Color.FromArgb(26, 34, 46) : (_hover ? HoverColor : NormalColor);
            using (var path = SetupTheme.CreateRoundRect(rect, CornerRadius))
            using (var br = new SolidBrush(bg))
            {
                g.FillPath(br, path);
                if (BorderColor != Color.Transparent)
                {
                    using (var pen = new Pen(_hover && Enabled ? SetupTheme.BorderStrong : BorderColor, 1f))
                        g.DrawPath(pen, path);
                }
            }
            TextRenderer.DrawText(g, Text, Font, rect, Enabled ? ForeColor : SetupTheme.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class SetupProgress : Control
    {
        private int _val;
        public int Value
        {
            get { return _val; }
            set { _val = Math.Max(0, Math.Min(100, value)); Invalidate(); }
        }

        public SetupProgress()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : SetupTheme.BgDark);
            var rect = new Rectangle(0, 0, Math.Max(2, Width - 1), Math.Max(4, Height - 1));
            int r = rect.Height / 2;
            using (var path = SetupTheme.CreateRoundRect(rect, r))
            using (var br = new SolidBrush(SetupTheme.CardBgAlt))
            using (var pen = new Pen(SetupTheme.CardBorder, 1f))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }
            int fw = (int)Math.Round(rect.Width * (_val / 100.0));
            if (fw >= 4)
            {
                var fr = new Rectangle(rect.X, rect.Y, fw, rect.Height);
                using (var fp = SetupTheme.CreateRoundRect(fr, r))
                using (var fbr = new LinearGradientBrush(fr, SetupTheme.AccentCyan, SetupTheme.AccentGreen, LinearGradientMode.Horizontal))
                    g.FillPath(fbr, fp);
            }
        }
    }

    internal sealed class InstallOptions
    {
        public string InstallDir;
        public bool CreateDesktopShortcut = true;
        public bool CreateStartMenu = true;
        public bool RegisterUninstall = true;
        public bool LaunchAfterInstall = true;
    }

    internal static class InstallEngine
    {
        public static void StopRunningMainApp(string onlyInDir)
        {
            string normDir = string.IsNullOrWhiteSpace(onlyInDir) ? null : (Path.GetFullPath(onlyInDir).TrimEnd('\\') + "\\");
            try
            {
                var procs = Process.GetProcessesByName("XiaoXiDeltaGC");
                foreach (var p in procs)
                {
                    try
                    {
                        if (p.HasExited) continue;
                        if (normDir != null)
                        {
                            string procPath = null;
                            try { procPath = p.MainModule != null ? p.MainModule.FileName : null; } catch { }
                            if (!string.IsNullOrEmpty(procPath) && !procPath.StartsWith(normDir, StringComparison.OrdinalIgnoreCase))
                                continue;
                        }
                        p.CloseMainWindow();
                        if (!p.WaitForExit(1200)) p.Kill();
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
        }

        public static void PerformInstall(InstallOptions opts, Action<int, string> onProgress)
        {
            if (opts == null || string.IsNullOrWhiteSpace(opts.InstallDir))
                throw new ArgumentException("安装路径不能为空");

            string targetDir = Path.GetFullPath(opts.InstallDir.Trim());
            if (onProgress != null) onProgress(10, "正在检查运行中的旧版进程...");
            StopRunningMainApp(targetDir);
            Thread.Sleep(250);

            if (onProgress != null) onProgress(22, "正在创建安装目录...");
            Directory.CreateDirectory(targetDir);

            if (onProgress != null) onProgress(35, "正在解压主程序与文档...");
            long totalBytes = 0;
            using (Stream res = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (res == null)
                    throw new InvalidOperationException("安装包内嵌资源 payload.zip 缺失，请重新打包。");

                using (var zip = new ZipArchive(res, ZipArchiveMode.Read))
                {
                    int totalEntries = Math.Max(1, zip.Entries.Count);
                    int idx = 0;
                    foreach (var entry in zip.Entries)
                    {
                        idx++;
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string destPath = Path.Combine(targetDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        string destParent = Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(destParent)) Directory.CreateDirectory(destParent);
                        using (var src = entry.Open())
                        using (var dst = File.Create(destPath))
                        {
                            src.CopyTo(dst);
                            totalBytes += dst.Length;
                        }
                        int pct = 35 + (int)Math.Round(35.0 * idx / totalEntries);
                        if (onProgress != null) onProgress(pct, "正在释放: " + entry.Name);
                    }
                }
            }

            // Copy self as Uninstall.exe inside install directory
            string uninstPath = Path.Combine(targetDir, SetupConstants.UninstallerName);
            string selfPath = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstPath), StringComparison.OrdinalIgnoreCase))
            {
                if (onProgress != null) onProgress(76, "正在写入卸载程序...");
                File.Copy(selfPath, uninstPath, true);
                totalBytes += new FileInfo(uninstPath).Length;
            }

            string mainExePath = Path.Combine(targetDir, SetupConstants.MainExeName);
            string icoPath = Path.Combine(targetDir, "app.ico");
            string iconLoc = File.Exists(icoPath) ? icoPath : (mainExePath + ",0");

            if (opts.CreateDesktopShortcut)
            {
                if (onProgress != null) onProgress(84, "正在创建桌面快捷方式...");
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(
                    Path.Combine(desktop, SetupConstants.AppNameCn + ".lnk"),
                    mainExePath, "", targetDir,
                    "晓夕洲GC检测工具 v3.0.0 — 《三角洲行动》性能体检与 AI 协同排障",
                    iconLoc);
            }

            if (opts.CreateStartMenu)
            {
                if (onProgress != null) onProgress(90, "正在创建开始菜单快捷方式...");
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string smDir = Path.Combine(programs, SetupConstants.AppNameCn);
                Directory.CreateDirectory(smDir);
                CreateShortcut(
                    Path.Combine(smDir, SetupConstants.AppNameCn + ".lnk"),
                    mainExePath, "", targetDir,
                    "晓夕洲GC检测工具 v3.0.0",
                    iconLoc);
                CreateShortcut(
                    Path.Combine(smDir, "卸载 " + SetupConstants.AppNameCn + ".lnk"),
                    uninstPath, "--uninstall", targetDir,
                    "卸载 晓夕洲GC检测工具",
                    iconLoc);
            }

            if (opts.RegisterUninstall)
            {
                if (onProgress != null) onProgress(95, "正在注册 Windows 应用卸载入口...");
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SetupConstants.UninstallRegPath))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", SetupConstants.DisplayName, RegistryValueKind.String);
                        key.SetValue("DisplayVersion", SetupConstants.AppVersion, RegistryValueKind.String);
                        key.SetValue("Publisher", SetupConstants.Publisher, RegistryValueKind.String);
                        key.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
                        key.SetValue("DisplayIcon", mainExePath, RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + uninstPath + "\" --uninstall", RegistryValueKind.String);
                        key.SetValue("QuietUninstallString", "\"" + uninstPath + "\" --uninstall --silent", RegistryValueKind.String);
                        key.SetValue("EstimatedSize", (int)Math.Max(1, totalBytes / 1024), RegistryValueKind.DWord);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }
            }

            if (onProgress != null) onProgress(100, "安装完成！");
        }

        public static string ResolveInstalledDir(string explicitDir)
        {
            if (!string.IsNullOrWhiteSpace(explicitDir)) return Path.GetFullPath(explicitDir.Trim());
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SetupConstants.UninstallRegPath))
                {
                    if (key != null)
                    {
                        string loc = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(loc) && Directory.Exists(loc))
                            return Path.GetFullPath(loc);
                    }
                }
            }
            catch { }

            string selfDir = Path.GetDirectoryName(Application.ExecutablePath);
            if (!string.IsNullOrEmpty(selfDir) && File.Exists(Path.Combine(selfDir, SetupConstants.MainExeName)))
                return Path.GetFullPath(selfDir);

            return SetupConstants.DefaultInstallDir;
        }

        public static void PerformUninstall(string installDir, bool removeShortcutsAndReg, Action<int, string> onProgress)
        {
            string targetDir = ResolveInstalledDir(installDir);
            if (onProgress != null) onProgress(15, "正在关闭运行中的主程序...");
            StopRunningMainApp(targetDir);
            Thread.Sleep(250);

            if (removeShortcutsAndReg)
            {
                if (onProgress != null) onProgress(35, "正在清理桌面与开始菜单快捷方式...");
                try
                {
                    string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), SetupConstants.AppNameCn + ".lnk");
                    if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
                }
                catch { }

                try
                {
                    string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), SetupConstants.AppNameCn);
                    if (Directory.Exists(smDir)) Directory.Delete(smDir, true);
                }
                catch { }

                if (onProgress != null) onProgress(55, "正在移除注册表卸载信息...");
                try { Registry.CurrentUser.DeleteSubKeyTree(SetupConstants.UninstallRegPath, false); } catch { }

                // Clean API discovery file
                try
                {
                    string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), SetupConstants.AppId);
                    string disc = Path.Combine(appDataDir, "agent_api.json");
                    if (File.Exists(disc)) File.Delete(disc);
                    if (Directory.Exists(appDataDir) && Directory.GetFileSystemEntries(appDataDir).Length == 0)
                        Directory.Delete(appDataDir, false);
                }
                catch { }
            }

            if (onProgress != null) onProgress(75, "正在删除已安装程序文件...");
            bool selfInsideTarget = false;
            string selfPath = Path.GetFullPath(Application.ExecutablePath);
            if (Directory.Exists(targetDir))
            {
                selfInsideTarget = selfPath.StartsWith(targetDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
                string[] knownFiles = { SetupConstants.MainExeName, "README.md", "AGENT_API.md", "app.ico" };
                foreach (var name in knownFiles)
                {
                    string p = Path.Combine(targetDir, name);
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                }

                if (!selfInsideTarget)
                {
                    string u = Path.Combine(targetDir, SetupConstants.UninstallerName);
                    try { if (File.Exists(u)) File.Delete(u); } catch { }
                    try
                    {
                        if (Directory.GetFileSystemEntries(targetDir).Length == 0)
                            Directory.Delete(targetDir, false);
                    }
                    catch { }
                }
                else
                {
                    ScheduleSelfCleanup(targetDir);
                }
            }

            if (onProgress != null) onProgress(100, "卸载已完成！");
        }

        private static void ScheduleSelfCleanup(string targetDir)
        {
            try
            {
                string cmd = string.Format("/c ping 127.0.0.1 -n 2 >nul & del /f /q \"{0}\" >nul 2>&1 & rmdir \"{1}\" >nul 2>&1",
                    Path.Combine(targetDir, SetupConstants.UninstallerName), targetDir);
                var psi = new ProcessStartInfo("cmd.exe", cmd)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
            }
            catch { }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string arguments, string workingDir, string description, string iconLocation)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                try
                {
                    Type scType = shortcut.GetType();
                    scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments ?? "" });
                    scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir ?? "" });
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description ?? "" });
                    if (!string.IsNullOrEmpty(iconLocation))
                        scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation });
                    scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                }
                finally { Marshal.FinalReleaseComObject(shortcut); }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
    }

    internal sealed class SetupForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly bool _uninstallMode;
        private readonly string _screenshotOut;
        private float _dpi = 1.0f;
        private int S(int px) { return (int)Math.Round(px * _dpi); }

        private TextBox _txtDir;
        private SetupButton _btnBrowse, _btnPrimary, _btnCancel;
        private CheckBox _chkDesktop, _chkStartMenu, _chkReg, _chkLaunch;
        private SetupProgress _progress;
        private Label _lblStatus;
        private bool _completed;
        private string _installedExePath;

        public SetupForm(bool uninstallMode, string initialDir, string screenshotOut)
        {
            _uninstallMode = uninstallMode;
            _screenshotOut = screenshotOut;
            using (var g = CreateGraphics()) _dpi = Math.Max(1.0f, g.DpiX / 96.0f);

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = SetupTheme.BgDark;
            ForeColor = SetupTheme.TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9.0f);
            Text = uninstallMode ? "卸载 — 晓夕洲GC检测工具 v3.0.0" : "安装向导 — 晓夕洲GC检测工具 (XiaoXiDeltaGC) v3.0.0";
            ClientSize = new Size(S(600), uninstallMode ? S(300) : S(420));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi(initialDir);

            Shown += (s, e) =>
            {
                try
                {
                    int dark = 1;
                    DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                    DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
                }
                catch { }

                if (!string.IsNullOrEmpty(_screenshotOut))
                {
                    Task.Delay(250).ContinueWith(_ =>
                    {
                        if (!IsDisposed)
                        {
                            BeginInvoke((Action)(() =>
                            {
                                try
                                {
                                    using (var bmp = new Bitmap(Width, Height))
                                    {
                                        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                                        string d = Path.GetDirectoryName(_screenshotOut);
                                        if (!string.IsNullOrEmpty(d) && !Directory.Exists(d)) Directory.CreateDirectory(d);
                                        bmp.Save(_screenshotOut, System.Drawing.Imaging.ImageFormat.Png);
                                    }
                                }
                                catch { }
                                Close();
                            }));
                        }
                    });
                }
            };
        }

        private void BuildUi(string initialDir)
        {
            int pad = S(18);
            int innerW = ClientSize.Width - pad * 2;

            // Header Card
            var hdr = new SetupCard
            {
                TopAccentColor = _uninstallMode ? SetupTheme.DangerRed : SetupTheme.AccentCyan,
                Bounds = new Rectangle(pad, pad, innerW, S(86))
            };
            var pic = new PictureBox
            {
                Bounds = new Rectangle(S(16), S(19), S(48), S(48)),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = SetupTheme.CardBg
            };
            if (Icon != null) pic.Image = Icon.ToBitmap();

            var lblTitle = new Label
            {
                Text = _uninstallMode ? "卸载 晓夕洲GC检测工具 v3.0.0" : "晓夕洲GC检测工具 (XiaoXiDeltaGC) v3.0.0",
                ForeColor = SetupTheme.TextPrimary,
                Font = new Font("Microsoft YaHei UI", 12.2f, FontStyle.Bold),
                Bounds = new Rectangle(S(76), S(16), innerW - S(90), S(26))
            };
            var lblSub = new Label
            {
                Text = _uninstallMode
                    ? "将清理已安装程序、桌面与开始菜单快捷方式及应用卸载记录（不会删除你的游戏日志）"
                    : "《三角洲行动》全科性能体检 · 9 大卡顿元凶检测 · 内置 AI Agent 协同排障中心",
                ForeColor = SetupTheme.TextSecondary,
                Font = new Font("Microsoft YaHei UI", 8.4f),
                Bounds = new Rectangle(S(76), S(44), innerW - S(90), S(18))
            };
            var lblSafe = new Label
            {
                Text = "✓ 100% 纯只读日志分析 · 零进程注入 · 免管理员权限安装 · 不触碰 ACE 反作弊",
                ForeColor = SetupTheme.AccentGreen,
                Font = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold),
                Bounds = new Rectangle(S(76), S(63), innerW - S(90), S(16))
            };
            hdr.Controls.AddRange(new Control[] { pic, lblTitle, lblSub, lblSafe });
            Controls.Add(hdr);

            int y = hdr.Bottom + S(14);

            if (!_uninstallMode)
            {
                var body = new SetupCard { Bounds = new Rectangle(pad, y, innerW, S(196)) };

                var lblPath = new Label
                {
                    Text = "安装目录（默认安装在当前用户目录，无需 UAC 管理员弹窗）：",
                    ForeColor = SetupTheme.TextSecondary,
                    Font = new Font("Microsoft YaHei UI", 8.6f),
                    Bounds = new Rectangle(S(16), S(14), innerW - S(32), S(20))
                };

                int browseW = S(84);
                _txtDir = new TextBox
                {
                    Text = string.IsNullOrWhiteSpace(initialDir) ? SetupConstants.DefaultInstallDir : initialDir,
                    BackColor = SetupTheme.BgDark,
                    ForeColor = SetupTheme.TextPrimary,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Consolas", 9.0f),
                    Bounds = new Rectangle(S(16), S(38), innerW - S(32) - browseW - S(8), S(26))
                };
                _btnBrowse = new SetupButton
                {
                    Text = "浏览...",
                    Font = new Font("Microsoft YaHei UI", 8.6f),
                    Bounds = new Rectangle(_txtDir.Right + S(8), S(36), browseW, S(28))
                };
                _btnBrowse.Click += (s, e) =>
                {
                    using (var dlg = new FolderBrowserDialog { Description = "选择 晓夕洲GC检测工具 的安装目录", SelectedPath = _txtDir.Text })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                        {
                            string sel = dlg.SelectedPath;
                            if (!sel.EndsWith(SetupConstants.AppId, StringComparison.OrdinalIgnoreCase))
                                sel = Path.Combine(sel, SetupConstants.AppId);
                            _txtDir.Text = sel;
                        }
                    }
                };

                _chkDesktop = MakeCheck("创建桌面快捷方式（晓夕洲GC检测工具）", true, S(16), S(78), innerW - S(32));
                _chkStartMenu = MakeCheck("创建开始菜单快捷方式与卸载入口", true, S(16), S(104), innerW - S(32));
                _chkReg = MakeCheck("注册到 Windows「设置 → 已安装的应用」标准卸载列表", true, S(16), S(130), innerW - S(32));
                _chkLaunch = MakeCheck("安装完成后立即启动 晓夕洲GC检测工具", true, S(16), S(156), innerW - S(32));

                body.Controls.AddRange(new Control[] { lblPath, _txtDir, _btnBrowse, _chkDesktop, _chkStartMenu, _chkReg, _chkLaunch });
                Controls.Add(body);
                y = body.Bottom + S(14);
            }
            else
            {
                string resolved = InstallEngine.ResolveInstalledDir(initialDir);
                var body = new SetupCard { Bounds = new Rectangle(pad, y, innerW, S(78)) };
                var lblInfo = new Label
                {
                    Text = "待卸载目录：" + resolved + "\r\n卸载过程仅移除本工具及其快捷方式，绝不影响游戏本体或你的任何日志文件。",
                    ForeColor = SetupTheme.TextPrimary,
                    Font = new Font("Microsoft YaHei UI", 8.8f),
                    Bounds = new Rectangle(S(16), S(16), innerW - S(32), S(48))
                };
                _txtDir = new TextBox { Text = resolved, Visible = false };
                body.Controls.AddRange(new Control[] { lblInfo, _txtDir });
                Controls.Add(body);
                y = body.Bottom + S(14);
            }

            _lblStatus = new Label
            {
                Text = _uninstallMode ? "确认后点击「立即卸载」即可干净移除。" : "预计占用磁盘空间约 1.2 MB（含主程序、文档与卸载器），点击「立即安装」开始。",
                ForeColor = SetupTheme.TextSecondary,
                Font = new Font("Microsoft YaHei UI", 8.4f),
                Bounds = new Rectangle(pad, y, innerW, S(20))
            };
            y += S(24);

            _progress = new SetupProgress { Bounds = new Rectangle(pad, y, innerW, S(10)), Value = 0 };
            y += S(20);

            int btnW = S(132);
            int cancelW = S(92);
            _btnCancel = new SetupButton
            {
                Text = "取消",
                Font = new Font("Microsoft YaHei UI", 8.8f),
                Bounds = new Rectangle(pad + innerW - cancelW, y, cancelW, S(34))
            };
            _btnCancel.Click += (s, e) => Close();

            _btnPrimary = new SetupButton
            {
                Text = _uninstallMode ? "立即卸载" : "立即安装",
                NormalColor = _uninstallMode ? SetupTheme.DangerRed : SetupTheme.AccentGreen,
                HoverColor = _uninstallMode ? Color.FromArgb(220, 38, 38) : SetupTheme.AccentGreenHover,
                BorderColor = Color.Transparent,
                ForeColor = _uninstallMode ? Color.White : Color.FromArgb(10, 18, 14),
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                Bounds = new Rectangle(_btnCancel.Left - btnW - S(10), y, btnW, S(34))
            };
            _btnPrimary.Click += OnPrimaryClick;

            Controls.AddRange(new Control[] { _lblStatus, _progress, _btnPrimary, _btnCancel });
        }

        private CheckBox MakeCheck(string text, bool isChecked, int x, int y, int w)
        {
            return new CheckBox
            {
                Text = text,
                Checked = isChecked,
                ForeColor = SetupTheme.TextPrimary,
                BackColor = SetupTheme.CardBg,
                Font = new Font("Microsoft YaHei UI", 8.7f),
                Bounds = new Rectangle(x, y, w, S(22))
            };
        }

        private void OnPrimaryClick(object sender, EventArgs e)
        {
            if (_completed)
            {
                if (!_uninstallMode && _chkLaunch != null && _chkLaunch.Checked && !string.IsNullOrEmpty(_installedExePath) && File.Exists(_installedExePath))
                {
                    try { Process.Start(new ProcessStartInfo(_installedExePath) { WorkingDirectory = Path.GetDirectoryName(_installedExePath) }); } catch { }
                }
                Close();
                return;
            }

            _btnPrimary.Enabled = false;
            _btnCancel.Enabled = false;
            if (_btnBrowse != null) _btnBrowse.Enabled = false;
            if (_txtDir != null) _txtDir.Enabled = false;

            if (_uninstallMode)
            {
                string dir = _txtDir.Text;
                Task.Run(() =>
                {
                    try
                    {
                        InstallEngine.PerformUninstall(dir, true, (pct, msg) =>
                        {
                            if (!IsDisposed) BeginInvoke((Action)(() => { _progress.Value = pct; _lblStatus.Text = msg; }));
                        });
                        if (!IsDisposed) BeginInvoke((Action)(() =>
                        {
                            _completed = true;
                            _lblStatus.ForeColor = SetupTheme.AccentGreen;
                            _lblStatus.Text = "✓ 卸载完成，所有文件与快捷方式已清理！";
                            _btnPrimary.Text = "完成";
                            _btnPrimary.NormalColor = SetupTheme.AccentCyan;
                            _btnPrimary.HoverColor = Color.FromArgb(14, 165, 233);
                            _btnPrimary.ForeColor = Color.FromArgb(10, 18, 26);
                            _btnPrimary.Enabled = true;
                        }));
                    }
                    catch (Exception ex)
                    {
                        if (!IsDisposed) BeginInvoke((Action)(() =>
                        {
                            _lblStatus.ForeColor = SetupTheme.DangerRed;
                            _lblStatus.Text = "卸载失败: " + ex.Message;
                            _btnPrimary.Enabled = true;
                            _btnCancel.Enabled = true;
                        }));
                    }
                });
            }
            else
            {
                var opts = new InstallOptions
                {
                    InstallDir = _txtDir.Text,
                    CreateDesktopShortcut = _chkDesktop.Checked,
                    CreateStartMenu = _chkStartMenu.Checked,
                    RegisterUninstall = _chkReg.Checked,
                    LaunchAfterInstall = _chkLaunch.Checked
                };
                Task.Run(() =>
                {
                    try
                    {
                        InstallEngine.PerformInstall(opts, (pct, msg) =>
                        {
                            if (!IsDisposed) BeginInvoke((Action)(() => { _progress.Value = pct; _lblStatus.Text = msg; }));
                        });
                        _installedExePath = Path.Combine(Path.GetFullPath(opts.InstallDir.Trim()), SetupConstants.MainExeName);
                        if (!IsDisposed) BeginInvoke((Action)(() =>
                        {
                            _completed = true;
                            _lblStatus.ForeColor = SetupTheme.AccentGreen;
                            _lblStatus.Text = "✓ 安装成功！已安装至 " + Path.GetFullPath(opts.InstallDir.Trim());
                            _btnPrimary.Text = _chkLaunch.Checked ? "完成并启动" : "完成";
                            _btnPrimary.Enabled = true;
                            _btnCancel.Text = "关闭";
                            _btnCancel.Enabled = true;
                        }));
                    }
                    catch (Exception ex)
                    {
                        if (!IsDisposed) BeginInvoke((Action)(() =>
                        {
                            _lblStatus.ForeColor = SetupTheme.DangerRed;
                            _lblStatus.Text = "安装失败: " + ex.Message;
                            _btnPrimary.Enabled = true;
                            _btnCancel.Enabled = true;
                            if (_btnBrowse != null) _btnBrowse.Enabled = true;
                            if (_txtDir != null) _txtDir.Enabled = true;
                        }));
                    }
                });
            }
        }
    }

    internal static class SetupProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool silent = false;
            bool uninstall = false;
            bool noDesktop = false;
            bool noStartMenu = false;
            bool noReg = false;
            bool noLaunch = false;
            string dir = null;
            string screenshot = null;

            string exeName = Path.GetFileName(Application.ExecutablePath) ?? "";
            if (exeName.Equals(SetupConstants.UninstallerName, StringComparison.OrdinalIgnoreCase))
                uninstall = true;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("/S", StringComparison.OrdinalIgnoreCase)) silent = true;
                    else if (a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
                    else if (a.Equals("--no-desktop", StringComparison.OrdinalIgnoreCase)) noDesktop = true;
                    else if (a.Equals("--no-startmenu", StringComparison.OrdinalIgnoreCase)) noStartMenu = true;
                    else if (a.Equals("--no-reg", StringComparison.OrdinalIgnoreCase)) noReg = true;
                    else if (a.Equals("--no-launch", StringComparison.OrdinalIgnoreCase)) noLaunch = true;
                    else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)) dir = a.Substring("--dir=".Length).Trim('"');
                    else if (a.StartsWith("--screenshot=", StringComparison.OrdinalIgnoreCase)) screenshot = a.Substring("--screenshot=".Length).Trim('"');
                }
            }

            if (silent)
            {
                try
                {
                    if (uninstall)
                    {
                        InstallEngine.PerformUninstall(dir, !noReg, null);
                    }
                    else
                    {
                        var opts = new InstallOptions
                        {
                            InstallDir = string.IsNullOrWhiteSpace(dir) ? SetupConstants.DefaultInstallDir : dir,
                            CreateDesktopShortcut = !noDesktop,
                            CreateStartMenu = !noStartMenu,
                            RegisterUninstall = !noReg,
                            LaunchAfterInstall = !noLaunch
                        };
                        InstallEngine.PerformInstall(opts, null);
                    }
                    return 0;
                }
                catch
                {
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(uninstall, dir, screenshot));
            return 0;
        }
    }
}
