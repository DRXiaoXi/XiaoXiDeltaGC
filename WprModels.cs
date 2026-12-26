using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace XiaoXiDeltaGC
{
    internal sealed class WprDpcDriverStat
    {
        public string Driver;
        public int Count;
        public int CountGe05Ms;
        public int CountGe1Ms;
        public int CountGe2Ms;
        public double MaxMs;
        public double TotalMs;
        public List<string> TopEvents = new List<string>();
    }

    internal sealed class WprDpcSpikeEvent
    {
        public DateTime Timestamp;
        public double DurationMs;
        public string Type; // DPC / ISR
        public string Driver;
        public string Routine;
    }

    internal sealed class WprProcessCpuStat
    {
        public int Pid;
        public string ProcessName;
        public double CpuMs;
        public double CpuCorePercent;
        public int GpuDriverSamples;
        public bool UsesNvApiOrNvml;
        public string Note;
    }

    internal sealed class WprGpuLockEvent
    {
        public DateTime Timestamp;
        public double DurationMs;
        public string Driver;
        public string StackRoot;
        public bool IsNvpcf;
        public int ProcessId;
        public int ThreadId;
        public int WakerThreadId;
        public string Type; // NvpcfHold / RenderLockWait / ExternalNvCall
    }

    internal sealed class WprSuspendCluster
    {
        public DateTime Timestamp;
        public int ThreadCount;
        public double DurationMs;
        public string Waker;
        public string WakerModule;
        public bool StartupOrSecurity;
    }

    internal sealed class WprWindowSwitchEvent
    {
        public DateTime Timestamp;
        public double DurationMs;
        public int ThreadId;
        public string Module;
    }

    internal sealed class WprReadyDelayEvent
    {
        public DateTime Timestamp;
        public double ReadyDelayMs;
        public int GameThreadId;
        public string Preemptor;
    }

    internal sealed class WprSpikeCorrelation
    {
        public DateTime Timestamp;
        public double JankMs;
        public string Attribution;
        public string Detail = "";
    }

    internal sealed class WprFinding
    {
        public string Severity; // Severe / Warning / Good / Info
        public string Title;
        public string Summary;
        public string Recommendation = "";
    }

    internal sealed class WprReport
    {
        public DateTime TraceStartLocal;
        public DateTime TraceEndLocal;
        public DateTime AnalysisWindowStartLocal;
        public DateTime AnalysisWindowEndLocal;
        public double AnalysisDurationSec;
        public long EventCount;
        public int DxgEventCount;
        public int GamePid;
        public int LogicalCoreCount;

        // DPC / ISR
        public double GlobalMaxDpcMs;
        public int TotalCountGe05Ms;
        public int TotalCountGe1Ms;
        public int TotalCountGe2Ms;
        public int DpcRawEventCount;
        public int DpcDurationSamples;
        public long DpcCalibrationOffset;

        // GPU RM Lock / nvpcf.sys
        public bool NvpcfDetected;
        public int NvKernelHoldBurstCount;
        public double NvKernelHoldMaxMs;
        public int RenderLockWaitCount;
        public double RenderLockWaitMaxMs;
        public int ExternalNvCallerCount;
        public string TopExternalNvCaller = "";

        // CPU Affinity / Core distribution
        public int GameSwitchesFirstHalf;
        public int GameSwitchesSecondHalf;
        public int GameActiveCoreCount;
        public string GameCoreRangeText = "";
        public bool HalfCpuHardPinned;
        public bool SevereCoreStarvation;
        public bool ProcessLassoRunning;

        // Spawned child processes by game (informational)
        public int GameSpawnedPowershellCount;
        public int GameSpawnedNvidiaSmiCount;

        public string Status = "completed";
        public string SourcePath;
        public string Error = "";

        public List<WprDpcDriverStat> DpcDrivers = new List<WprDpcDriverStat>();
        public List<WprDpcSpikeEvent> TopDpcSpikes = new List<WprDpcSpikeEvent>();
        public List<WprProcessCpuStat> Processes = new List<WprProcessCpuStat>();
        public List<WprGpuLockEvent> GpuLocks = new List<WprGpuLockEvent>();
        public List<WprSuspendCluster> SuspendClusters = new List<WprSuspendCluster>();
        public List<WprWindowSwitchEvent> WindowSwitches = new List<WprWindowSwitchEvent>();
        public List<WprReadyDelayEvent> ReadyDelays = new List<WprReadyDelayEvent>();
        public List<WprSpikeCorrelation> Correlations = new List<WprSpikeCorrelation>();
        public List<WprFinding> Findings = new List<WprFinding>();

        public int MatchedJankCount;
        public int TotalJankCount;

        public string ToMarkdown()
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("# WPR 系统级 ETW 诊断报告");
            b.AppendLine();
            b.AppendLine(string.Format("- 采集区间：{0} — {1}（有效窗口 {2:F1} 秒）",
                TraceStartLocal.ToString("yyyy-MM-dd HH:mm:ss"),
                TraceEndLocal.ToString("yyyy-MM-dd HH:mm:ss"),
                AnalysisDurationSec));
            b.AppendLine(string.Format("- ETW 事件总数：{0:N0} | DxgKrnl 事件：{1:N0}", EventCount, DxgEventCount));
            b.AppendLine(string.Format("- 游戏进程：{0} | 逻辑核心数：{1} | 核心调度：{2}",
                GamePid == 0 ? "未检测到 DeltaForceClient" : "PID " + GamePid,
                LogicalCoreCount,
                string.IsNullOrEmpty(GameCoreRangeText) ? "无样本" : GameCoreRangeText));
            b.AppendLine(string.Format("- 显卡驱动抢锁：{0}（System 持锁爆发 {1} 次 / 最长 {2:F1} ms，阻塞游戏渲染线程 {3} 次 / 最长 {4:F1} ms）",
                NvpcfDetected ? "已实锤命中 nvpcf.sys (Dynamic Boost 2.0)" : (NvKernelHoldBurstCount > 0 ? "存在 nvlddmkm.sys 持锁爆发" : "未检出明显 RM 持锁"),
                NvKernelHoldBurstCount, NvKernelHoldMaxMs, RenderLockWaitCount, RenderLockWaitMaxMs));
            b.AppendLine(string.Format("- 最长校准 DPC/ISR：{0:F3} ms（≥0.5ms：{1} 次，≥1.0ms：{2} 次，≥2.0ms：{3} 次）",
                GlobalMaxDpcMs, TotalCountGe05Ms, TotalCountGe1Ms, TotalCountGe2Ms));
            b.AppendLine();
            b.AppendLine("## 核心诊断结论");
            for (int i = 0; i < Findings.Count; i++)
            {
                WprFinding f = Findings[i];
                b.AppendLine(string.Format("- [{0}] **{1}**：{2}", f.Severity, f.Title, f.Summary));
                if (!string.IsNullOrEmpty(f.Recommendation))
                    b.AppendLine("  - 建议：" + f.Recommendation);
            }
            if (DpcDrivers.Count > 0)
            {
                b.AppendLine();
                b.AppendLine("## DPC / ISR 驱动排行（Top 10）");
                foreach (WprDpcDriverStat d in DpcDrivers.Take(10))
                {
                    b.AppendLine(string.Format("- `{0}`：最长 **{1:F3} ms** | 总计 {2} 次（≥0.5ms: {3}，≥1ms: {4}，≥2ms: {5}）",
                        d.Driver, d.MaxMs, d.Count, d.CountGe05Ms, d.CountGe1Ms, d.CountGe2Ms));
                }
            }
            if (Processes.Count > 0)
            {
                b.AppendLine();
                b.AppendLine("## 后台进程 CPU & 显卡队列排行（Top 10）");
                foreach (WprProcessCpuStat p in Processes.Take(10))
                {
                    string gpuTag = p.GpuDriverSamples > 0 ? string.Format(" | 显卡驱动采样 {0} 次{1}", p.GpuDriverSamples, p.UsesNvApiOrNvml ? " (NVAPI/NVML)" : "") : "";
                    string noteTag = string.IsNullOrEmpty(p.Note) ? "" : " — " + p.Note;
                    b.AppendLine(string.Format("- `{0}` (PID {1})：{2:F1} ms（单核等效 **{3:F1}%**{4}）{5}",
                        p.ProcessName, p.Pid, p.CpuMs, p.CpuCorePercent, gpuTag, noteTag));
                }
            }
            if (Correlations.Count > 0)
            {
                b.AppendLine();
                b.AppendLine(string.Format("## 与游戏日志卡顿时间轴联动（已覆盖 {0} / {1} 次）", MatchedJankCount, TotalJankCount));
                foreach (WprSpikeCorrelation c in Correlations.Take(20))
                {
                    b.AppendLine(string.Format("- `{0}`（{1:F1} ms）：{2}",
                        c.Timestamp.ToString("HH:mm:ss.fff"), c.JankMs, c.Attribution));
                }
            }
            b.AppendLine();
            b.AppendLine("> 合规提示：本报告为 100% 纯只读 ETW 诊断结果；严禁删改/禁用/限核任何反作弊组件，NVIDIA 控制面板着色器缓存请保持「驱动程序默认值」。");
            return b.ToString();
        }
    }
}
