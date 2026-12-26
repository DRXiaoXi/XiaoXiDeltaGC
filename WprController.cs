using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace XiaoXiDeltaGC
{
    internal sealed class WprController : IDisposable
    {
        private const string Instance = "XiaoXiWPR";
        private readonly object _sync = new object();
        private readonly string _root;
        private string _customCaptureDir;
        private bool _autoDeleteAfterParse = true;
        private Process _agent;
        private NamedPipeClientStream _pipe;
        private StreamReader _reader;
        private StreamWriter _writer;
        private CancellationTokenSource _timerCts;
        private bool _disposed;

        public event Action<string> StatusChanged;
        public event Action<string> CaptureReady;

        public string Status { get; private set; }
        public string HotkeyText { get; private set; }
        public string LastSavedEtlPath { get; private set; }
        public bool AutoDeleteAfterParse { get { return _autoDeleteAfterParse; } }
        public void SetHotkeyText(string value) { HotkeyText = value; }
        public bool IsRecording { get { return Status == "recording_memory" || Status == "recording_file"; } }
        public string CaptureDirectory { get { return !string.IsNullOrEmpty(_customCaptureDir) ? _customCaptureDir : Path.Combine(_root, "wpr_captures"); } }
        public string ReportsDirectory { get { return Path.Combine(_root, "wpr_reports"); } }
        private string SettingsPath { get { return Path.Combine(_root, "wpr_settings.json"); } }

        public WprController()
        {
            _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XiaoXiDeltaGC");
            HotkeyText = "Ctrl+Alt+F9";
            LoadSettings();
            SetStatus("idle");
        }

        public void SetCaptureDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            string full = Path.GetFullPath(dir.Trim());
            Directory.CreateDirectory(full);
            lock (_sync) { _customCaptureDir = full; }
            SaveSettings();
        }

        public void SetAutoDeleteAfterParse(bool autoDelete)
        {
            lock (_sync) { _autoDeleteAfterParse = autoDelete; }
            SaveSettings();
        }

        public void OpenCaptureLocation(string preferredFile)
        {
            string targetFile = !string.IsNullOrEmpty(preferredFile) && File.Exists(preferredFile)
                ? preferredFile
                : (!string.IsNullOrEmpty(LastSavedEtlPath) && File.Exists(LastSavedEtlPath) ? LastSavedEtlPath : null);
            if (!string.IsNullOrEmpty(targetFile))
            {
                Process.Start("explorer.exe", "/select,\"" + targetFile + "\"");
                return;
            }
            Directory.CreateDirectory(CaptureDirectory);
            Process.Start("explorer.exe", "\"" + CaptureDirectory + "\"");
        }

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                string txt = File.ReadAllText(SettingsPath, Encoding.UTF8);
                var obj = new JavaScriptSerializer().DeserializeObject(txt) as System.Collections.Generic.Dictionary<string, object>;
                if (obj == null) return;
                object dirObj;
                if (obj.TryGetValue("captureDir", out dirObj) && dirObj != null)
                {
                    string d = dirObj.ToString().Trim();
                    if (!string.IsNullOrEmpty(d)) _customCaptureDir = d;
                }
                object delObj;
                if (obj.TryGetValue("autoDeleteAfterParse", out delObj) && delObj is bool)
                    _autoDeleteAfterParse = (bool)delObj;
            }
            catch { }
        }

        private void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(_root);
                var obj = new System.Collections.Generic.Dictionary<string, object>
                {
                    { "captureDir", _customCaptureDir ?? "" },
                    { "autoDeleteAfterParse", _autoDeleteAfterParse }
                };
                File.WriteAllText(SettingsPath, new JavaScriptSerializer().Serialize(obj), new UTF8Encoding(false));
            }
            catch { }
        }

        private static long GetMinAvailableBytesForFileMode(string captureDir)
        {
            long minBytes = long.MaxValue;
            try
            {
                string root1 = Path.GetPathRoot(Path.GetFullPath(captureDir));
                if (!string.IsNullOrEmpty(root1))
                    minBytes = Math.Min(minBytes, new DriveInfo(root1).AvailableFreeSpace);
            }
            catch { }
            try
            {
                string root2 = Path.GetPathRoot(Path.GetTempPath());
                if (!string.IsNullOrEmpty(root2))
                    minBytes = Math.Min(minBytes, new DriveInfo(root2).AvailableFreeSpace);
            }
            catch { }
            return minBytes == long.MaxValue ? 0L : minBytes;
        }

        public bool IsManagedCapture(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                string full = Path.GetFullPath(path);
                string capDir = Path.GetFullPath(CaptureDirectory).TrimEnd('\\') + "\\";
                return full.StartsWith(capDir, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public string EnsureProfile()
        {
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "XiaoXiDeltaGC.wprp");
            if (File.Exists(local)) return local;
            Directory.CreateDirectory(_root);
            string target = Path.Combine(_root, "XiaoXiDeltaGC.wprp");
            if (!File.Exists(target))
            {
                using (Stream s = typeof(WprController).Assembly.GetManifestResourceStream("XiaoXiDeltaGC.wprp"))
                {
                    if (s == null) throw new FileNotFoundException("未找到内嵌 WPR Profile 资源");
                    using (FileStream f = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read))
                        s.CopyTo(f);
                }
            }
            return target;
        }

        public void Start(bool fileMode, int seconds)
        {
            lock (_sync)
            {
                if (IsRecording) throw new InvalidOperationException("WPR 正在录制中");
                Directory.CreateDirectory(CaptureDirectory);
                if (fileMode)
                {
                    long minFree = GetMinAvailableBytesForFileMode(CaptureDirectory);
                    long needBytes = (seconds <= 0 || seconds > 180) ? (10L * 1024L * 1024L * 1024L) : (8L * 1024L * 1024L * 1024L);
                    if (minFree < needBytes)
                        throw new IOException(string.Format("文件录制模式要求保存盘与系统临时盘至少有 {0} GB 可用空间（当前最低仅剩 {1:F1} GB），请改存其他盘或改用「不限时回溯（0写盘）」模式。", needBytes / (1024L * 1024L * 1024L), minFree / 1073741824.0));
                }
                string profile = EnsureProfile();
                EnsureAgentLocked();
                // Clean any stale session before starting
                try { SendLocked("CANCEL"); } catch { }
                string reply = SendLocked((fileMode ? "START_FILE " : "START_MEM ") + profile);
                if (reply.IndexOf("\"ok\":true", StringComparison.OrdinalIgnoreCase) < 0)
                    throw new IOException("WPR 启动失败：" + reply);

                SetStatus(fileMode ? "recording_file" : "recording_memory");
                if (fileMode)
                {
                    CancelTimerLocked();
                    _timerCts = new CancellationTokenSource();
                    CancellationToken ct = _timerCts.Token;
                    bool unlimited = (seconds <= 0);
                    int totalSec = unlimited ? 0 : Math.Max(15, seconds);
                    string capDirSnap = CaptureDirectory;
                    const long GuardBytes = 5L * 1024L * 1024L * 1024L;
                    Task.Run(async delegate
                    {
                        int elapsed = 0;
                        while (!ct.IsCancellationRequested)
                        {
                            if (!unlimited && elapsed >= totalSec) break;
                            if (elapsed > 0 && elapsed % 5 == 0)
                            {
                                long free = GetMinAvailableBytesForFileMode(capDirSnap);
                                if (free > 0 && free < GuardBytes)
                                {
                                    RaiseStatus("磁盘剩余空间不足 5 GB，已触发防爆盘保护并自动保存…");
                                    break;
                                }
                            }
                            if (unlimited)
                                RaiseStatus(string.Format("文件模式不限时录制中 · 已录 {0:00}:{1:00}（剩余 <5GB 将自动保护停止，可随时按热键或点保存）", elapsed / 60, elapsed % 60));
                            else
                            {
                                int left = totalSec - elapsed;
                                RaiseStatus(string.Format("文件模式定时录制中 · 剩余 {0:00}:{1:00}（可随时提前按热键保存）", left / 60, left % 60));
                            }
                            try { await Task.Delay(1000, ct); } catch { return; }
                            elapsed++;
                        }
                        if (!ct.IsCancellationRequested)
                        {
                            try { StopAndAnalyze(); }
                            catch (Exception ex) { RaiseStatus("自动保存失败：" + ex.Message); }
                        }
                    });
                }
            }
        }

        public void StopAndAnalyze()
        {
            string savedPath = null;
            lock (_sync)
            {
                if (!IsRecording) return;
                CancelTimerLocked();
                Directory.CreateDirectory(CaptureDirectory);
                savedPath = Path.Combine(CaptureDirectory, "wpr_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".etl");
                SetStatus("saving");
                string response = SendLocked("STOP " + savedPath);
                if (response.IndexOf("\"ok\":true", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    SetStatus("idle");
                    throw new IOException("保存 ETL 失败：" + response);
                }
                LastSavedEtlPath = savedPath;
                SetStatus("parsing");
            }
            if (!string.IsNullOrEmpty(savedPath) && CaptureReady != null)
                CaptureReady(savedPath);
        }

        public void Cancel()
        {
            lock (_sync)
            {
                CancelTimerLocked();
                try
                {
                    if (IsAdministrator()) RunWpr("CANCEL");
                    else if (_pipe != null && _pipe.IsConnected) SendLocked("CANCEL");
                }
                catch { }
                SetStatus("idle");
            }
        }

        public long CaptureBytes()
        {
            if (!Directory.Exists(CaptureDirectory)) return 0;
            long n = 0;
            foreach (string f in Directory.GetFiles(CaptureDirectory, "*.etl"))
                try { n += new FileInfo(f).Length; } catch { }
            return n;
        }

        public int CleanCaptures()
        {
            if (!Directory.Exists(CaptureDirectory)) return 0;
            int removed = 0;
            foreach (string f in Directory.GetFiles(CaptureDirectory, "*.etl"))
            {
                try { File.Delete(f); removed++; } catch { }
            }
            return removed;
        }

        public void SaveReportCache(WprReport report)
        {
            if (report == null) return;
            try
            {
                Directory.CreateDirectory(ReportsDirectory);
                string file = Path.Combine(ReportsDirectory, "wpr_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json");
                string json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 }.Serialize(report);
                File.WriteAllText(file, json, new UTF8Encoding(false));
                // Keep only the latest 10 cached JSON reports
                var oldFiles = Directory.GetFiles(ReportsDirectory, "wpr_*.json")
                    .OrderByDescending(f => f)
                    .Skip(10)
                    .ToList();
                foreach (string f in oldFiles) try { File.Delete(f); } catch { }
            }
            catch { }
        }

        public void MarkComplete()
        {
            lock (_sync) { SetStatus("idle"); }
        }

        private void CancelTimerLocked()
        {
            if (_timerCts != null)
            {
                try { _timerCts.Cancel(); } catch { }
                try { _timerCts.Dispose(); } catch { }
                _timerCts = null;
            }
        }

        private void EnsureAgentLocked()
        {
            if (IsAdministrator()) return;
            if (_pipe != null && _pipe.IsConnected && _agent != null && !_agent.HasExited) return;

            CleanupPipeLocked();
            string pipeName = "XiaoXiDeltaGC_Wpr_" + Process.GetCurrentProcess().Id + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string exe = Application.ExecutablePath;
            ProcessStartInfo psi = new ProcessStartInfo(exe, "--wpr-agent --pipe=" + pipeName + " --parent-pid=" + Process.GetCurrentProcess().Id);
            psi.Verb = "runas";
            psi.UseShellExecute = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;

            try { _agent = Process.Start(psi); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                    throw new OperationCanceledException("已取消管理员授权，未开启 WPR 监测。");
                throw;
            }

            _pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None);
            _pipe.Connect(15000);
            _reader = new StreamReader(_pipe, new UTF8Encoding(false));
            _writer = new StreamWriter(_pipe, new UTF8Encoding(false)) { AutoFlush = true };
            SendLocked("PING");
        }

        private void CleanupPipeLocked()
        {
            try { if (_writer != null) _writer.Dispose(); } catch { }
            try { if (_reader != null) _reader.Dispose(); } catch { }
            try { if (_pipe != null) _pipe.Dispose(); } catch { }
            _writer = null; _reader = null; _pipe = null;
        }

        private string SendLocked(string line)
        {
            if (IsAdministrator()) return RunWpr(line);
            if (_writer == null || _pipe == null || !_pipe.IsConnected)
                throw new IOException("WPR 提权助手未连接，请重新点击开始监测。");
            _writer.WriteLine(line);
            string resp = _reader.ReadLine();
            return resp ?? "{\"ok\":false,\"code\":-1,\"msg\":\"WPR 提权助手连接已断开\"}";
        }

        private static bool IsAdministrator()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static string RunWpr(string command)
        {
            string args = "";
            string[] a = command.Split(new char[] { ' ' }, 2);
            if (a[0] == "CANCEL") args = "-cancel -instancename " + Instance;
            else if (a[0] == "START_MEM" || a[0] == "START_FILE")
            {
                string path = a.Length > 1 ? a[1] : "";
                args = "-start " + Quote(path + "!DeltaForceStutter.Light") + (a[0] == "START_FILE" ? " -filemode" : "") + " -instancename " + Instance;
            }
            else if (a[0] == "STOP")
            {
                args = "-stop " + Quote(a.Length > 1 ? a[1] : "") + " -instancename " + Instance;
            }
            else
            {
                return "{\"ok\":true,\"code\":0,\"msg\":\"pong\"}";
            }

            ProcessStartInfo psi = new ProcessStartInfo(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wpr.exe"), args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            using (Process p = Process.Start(psi))
            {
                // Read stderr asynchronously to prevent stdout/stderr buffer deadlock!
                Task<string> errTask = Task.Run(delegate { return p.StandardError.ReadToEnd(); });
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                string error = "";
                try { error = errTask.Result; } catch { }
                string msg = (output + " " + error).Replace("\\", "\\\\").Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Trim();
                return "{\"ok\":" + (p.ExitCode == 0 ? "true" : "false") + ",\"code\":" + p.ExitCode + ",\"msg\":\"" + msg + "\"}";
            }
        }

        private static string Quote(string s) { return "\"" + s.Replace("\"", "") + "\""; }

        private void SetStatus(string s)
        {
            Status = s;
            RaiseStatus(s);
        }

        private void RaiseStatus(string s)
        {
            Action<string> h = StatusChanged;
            if (h != null) h(s);
        }

        public static int RunElevatedAgent(string pipeName, int parentPid)
        {
            try
            {
                PipeSecurity security = new PipeSecurity();
                security.SetAccessRuleProtection(true, false);
                SecurityIdentifier userSid = WindowsIdentity.GetCurrent().User;
                security.AddAccessRule(new PipeAccessRule(userSid, PipeAccessRights.FullControl, AccessControlType.Allow));
                security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
                security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));

                // Guardian thread: guarantees zero orphaned WPR sessions if GUI exits or crashes
                Thread guardian = new Thread(delegate()
                {
                    try { Process.GetProcessById(parentPid).WaitForExit(); } catch { }
                    try { RunWpr("CANCEL"); } catch { }
                    Environment.Exit(0);
                });
                guardian.IsBackground = true;
                guardian.Start();

                using (NamedPipeServerStream server = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 4096, 4096, security))
                {
                    server.WaitForConnection();
                    using (StreamReader rd = new StreamReader(server, new UTF8Encoding(false), false, 1024, true))
                    using (StreamWriter wr = new StreamWriter(server, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
                    {
                        string line;
                        while ((line = rd.ReadLine()) != null)
                        {
                            if (line == "QUIT")
                            {
                                try { RunWpr("CANCEL"); } catch { }
                                wr.WriteLine("{\"ok\":true,\"code\":0,\"msg\":\"bye\"}");
                                break;
                            }
                            wr.WriteLine(RunWpr(line));
                        }
                    }
                }
                return 0;
            }
            catch { return 1; }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                CancelTimerLocked();
                try
                {
                    if (IsRecording)
                    {
                        if (IsAdministrator()) RunWpr("CANCEL");
                        else if (_pipe != null && _pipe.IsConnected) SendLocked("CANCEL");
                    }
                }
                catch { }
                try { if (_writer != null && _pipe != null && _pipe.IsConnected) SendLocked("QUIT"); } catch { }
                CleanupPipeLocked();
                try { if (_agent != null && !_agent.HasExited) _agent.WaitForExit(1000); } catch { }
            }
        }
    }
}
