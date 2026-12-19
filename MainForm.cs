using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace XiaoXiDeltaGC
{
    internal static class ReportExporter
    {
        public static string BuildSessionMarkdown(SessionResult s)
        {
            var sb = new StringBuilder();
            var m = s.Meta;
            sb.AppendLine("## 晓夕洲GC检测工具 (XiaoXiDeltaGC v2.6) — 综合性能体检报告");
            sb.AppendLine();
            sb.AppendLine(string.Format("- **日志文件**: `{0}` ({1:F1} MB, {2})", s.DisplayName, m.RawBytes / 1048576.0, m.IsXorEncoded ? "XOR-0x5C加密" : "明文"));
            sb.AppendLine(string.Format("- **CPU / 内存 / 系统**: `{0}` | 内存 `{1}`{2}",
                string.IsNullOrEmpty(m.CpuBrand) ? "未知" : m.CpuBrand,
                string.IsNullOrEmpty(m.PhysicalMemory) ? "未知" : m.PhysicalMemory,
                !string.IsNullOrEmpty(m.OsVersion) ? (" | OS `" + m.OsVersion + "`") : ""));
            sb.AppendLine(string.Format("- **GPU / 显存**: `{0}`{1}{2}{3}",
                string.IsNullOrEmpty(m.RealGpu) ? "未知" : m.RealGpu,
                m.DedicatedVramMb.HasValue ? string.Format(" ({0} MB VRAM)", m.DedicatedVramMb.Value) : "",
                !string.IsNullOrEmpty(m.GpuDriverVersion) ? (" | 驱动: `" + m.GpuDriverVersion + "`") : "",
                m.IsGpuSpoofed ? (" | D3D12识别: `" + m.D3D12Adapter + "` [已改名]") : ""));
            string clText = m.CoreLimit.HasValue
                ? ("-corelimit=" + m.CoreLimit.Value.ToString())
                : (m.InvalidFullWidthFlags.Count > 0 ? ("无（⚠ 检测到无效全角参数 " + string.Join(", ", m.InvalidFullWidthFlags) + "）") : "无");
            sb.AppendLine(string.Format("- **核心与线程**: `{0}` | UE4 `Cores={1}` | TaskGraph 总线程 `{2}` | **GC 并发线程 `NT={3}`** | `-alllog={4}`",
                clText,
                m.ReportedCores.HasValue ? m.ReportedCores.Value.ToString() : "?",
                m.TaskGraphTotalThreads.HasValue ? m.TaskGraphTotalThreads.Value.ToString() : "?",
                m.EffectiveGcThreads.HasValue ? m.EffectiveGcThreads.Value.ToString() : "?",
                m.AllLogEnabled ? "开" : "关"));
            if (m.EffectiveStreamingPoolMb.HasValue || m.CheckVideoMemoryResult.HasValue || m.PeakGameVramCommittedMb.HasValue || !string.IsNullOrEmpty(m.EffectiveTextureQualityLabel))
            {
                string texSet = m.EffectiveTextureQualityLabel;
                string strSet; m.VideoSettings.TryGetValue("StreamingQuality", out strSet);
                if (string.IsNullOrEmpty(strSet) && m.PerfGearStreamingLevel.HasValue) strSet = "Level " + m.PerfGearStreamingLevel.Value;
                sb.AppendLine(string.Format("- **显存与纹理流送**: `r.Streaming.PoolSize={0}`{1}{2}{3}{4}",
                    m.EffectiveStreamingPoolMb.HasValue ? (m.EffectiveStreamingPoolMb.Value + " MB") : "未知",
                    (!string.IsNullOrEmpty(texSet) || !string.IsNullOrEmpty(strSet)) ? string.Format(" (纹理={0}, 流送={1})", string.IsNullOrEmpty(texSet) ? "?" : texSet, string.IsNullOrEmpty(strSet) ? "?" : strSet) : "",
                    m.MaxRenderTargetPoolMb > 0 ? string.Format(" | RT池峰 `{0} MB` (新建 {1} 次)", m.MaxRenderTargetPoolMb, m.RenderTargetCreateNewCount) : "",
                    m.PeakGameVramCommittedMb.HasValue ? string.Format(" | 实测专用显存: 游戏 `{0:F0} MB` / 整机 `{1:F0} MB`", m.PeakGameVramCommittedMb.Value, m.PeakSystemVramCommittedMb ?? 0) : "",
                    m.CheckVideoMemoryResult.HasValue ? string.Format(" | 显存自检: `{0}`", m.CheckVideoMemoryResult.Value == 1 ? "正常(1)" : ("告警(" + m.CheckVideoMemoryResult.Value + " " + (m.CheckVideoMemoryError ?? "") + ")")) : ""));
            }
            if (!string.IsNullOrEmpty(m.DlssPreset) || !string.IsNullOrEmpty(m.DlssVersion))
            {
                sb.AppendLine(string.Format("- **DLSS 状态**: 版本 `{0}` | 预设 `{1}`",
                    string.IsNullOrEmpty(m.DlssVersion) ? "日志未记录" : m.DlssVersion,
                    string.IsNullOrEmpty(m.DlssPreset) ? "默认/未覆盖" : ("Preset " + m.DlssPreset)));
            }

            sb.AppendLine();
            sb.AppendLine("### 一、GC 延迟统计汇总");
            sb.AppendLine("| 范围 | 样本数 (N) | Min (ms) | **P50 中位数** | Mean (ms) | P90 (ms) | P95 (ms) | Max (ms) |");
            sb.AppendLine("| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
            AppendStatsRow(sb, "实战 30s 周期 GC", s.Game30sStats);
            AppendStatsRow(sb, "全部实战 GC (不含强制)", s.GameCleanStats);
            AppendStatsRow(sb, "全部实战 GC (含强制)", s.GameAllStats);
            AppendStatsRow(sb, "大厅/特勤处 GC", s.LobbyStats);

            if (s.MarkStats != null || s.ReachStats != null)
            {
                sb.AppendLine();
                sb.AppendLine("#### GC 子阶段拆解 (`-alllog`)");
                sb.AppendLine("| 子阶段 | P50 (ms) | Mean (ms) | P90 (ms) | Max (ms) |");
                sb.AppendLine("| :--- | :---: | :---: | :---: | :---: |");
                AppendSubRow(sb, "Mark Phase", s.MarkStats);
                AppendSubRow(sb, "Reachability Analysis", s.ReachStats);
                AppendSubRow(sb, "Gather Unreachable", s.GatherStats);
                AppendSubRow(sb, "Other / PrePost", s.OtherStats);
                if (s.MedianMsPer100kAlive.HasValue && s.MedianAliveObjects.HasValue)
                {
                    sb.AppendLine(string.Format("\n- **归一化耗时**: `{0:F2} ms / 10万活跃对象`（中位活跃对象数 `{1:N0}`）", s.MedianMsPer100kAlive.Value, s.MedianAliveObjects.Value));
                }
            }

            if (s.GameFpsStats != null)
            {
                var f = s.GameFpsStats;
                sb.AppendLine();
                sb.AppendLine("### 二、局内估算帧率（基于日志帧号 ΔFrame / ΔTime）");
                sb.AppendLine(string.Format("- **估算均值**: **`{0:F1} FPS`** | **P50 中位数**: `{1:F1} FPS` | **P10 低帧**: `{2:F1} FPS` | **范围**: `{3:F1} – {4:F1} FPS`（覆盖 `{5:F0}s` / `{6}` 个 2s 采样桶）",
                    f.Mean, f.P50, f.P10Low, f.Min, f.Max, f.TotalTrackedSeconds, f.BucketCount));
            }

            sb.AppendLine();
            sb.AppendLine("### 三、大卡顿 (Found Jank)、逐帧微卡顿 (>=25ms)、周期性卡顿与非 GC 元凶");
            sb.AppendLine(string.Format("- **实战真实大卡顿 (Jank)**: `{0}` 次（全会话 `{1}` 次{5}）；**实战稳态逐帧微卡顿 (>=25ms)**: `{2}` 帧（其中非 GC `{3}` 帧，>=50ms `{4}` 帧）",
                s.CombatRealJankCount, s.JankEvents.Count, s.SteadyFrameSpikeCount, s.SteadyNonGcFrameSpikeCount, s.FrameSpike50MsCount,
                m.BackgroundAltTabJankCount > 0 ? string.Format("，已剔除切屏5FPS `{0}` 次", m.BackgroundAltTabJankCount) : ""));
            sb.AppendLine(string.Format("- **着色器与流送/外设**: 局内新 PSO 编译 `{0}` 次（全会话 `{1}` 次）| 流送节流 `{2:N0}` 次 | 音频/USB 断连 `{3}` / 重连 `{4}`{5}",
                m.PsoCompileGameCount, m.PsoCompileTotalCount + m.PsoComputeTotalCount, m.StreamThrottleCount, m.AudioDisconnectCount, m.AudioReconnectCount,
                m.AkAudioRemovalCount > 0 ? string.Format(" | Wwise音频移除 `{0}` 次", m.AkAudioRemovalCount) : ""));
            if (s.ShaderStutter != null)
            {
                var sh = s.ShaderStutter;
                string progExtra = sh.OverallProgressPct.HasValue ? string.Format("预热进度 `{0}%`", sh.OverallProgressPct.Value) : "预热进度未知";
                if (sh.MapLoadPsoPrecompileSec.HasValue && sh.MapLoadPsoPrecompileSec.Value >= 30.0)
                    progExtra += string.Format(" | 进图预编译 `{0:F1}s`", sh.MapLoadPsoPrecompileSec.Value);
                if (!string.IsNullOrEmpty(sh.NvDriverCacheState))
                    progExtra += string.Format(" | NV缓存 `{0}`", sh.NvDriverCacheState);

                if (sh.IsAllLogAvailable)
                {
                    sb.AppendLine(string.Format("- **着色器卡顿单独核算 & 重预热界限**: **`{0}`** | {10} | 稳态新 PSO `{1}` 个（{2:F1}/10分）| 着色器尖峰 `>=25ms`: `{3}` 次（累计 `{4:F0} ms`，峰值 `{5:F0} ms`）| 占全卡顿 **`{6:F1}%` 次数 / `{7:F1}%` 耗时**（占非 GC **`{8:F1}%` 次数 / `{9:F1}%` 耗时**）",
                        sh.BadgeText, sh.SteadyNewPsoCount, sh.SteadyPsoPer10Min, sh.PsoSpikeCount, sh.PsoSpikeTotalMs, sh.PsoSpikeMaxMs,
                        sh.SpikeCountShareOfAllPct, sh.SpikeMsShareOfAllPct, sh.SpikeCountShareOfNonGcPct, sh.SpikeMsShareOfNonGcPct, progExtra));
                    sb.AppendLine(string.Format("  - 判定依据: {0} {1}", sh.VerdictReason, sh.ActionSuggestion));
                }
                else if (sh.IsCacheIncomplete)
                {
                    sb.AppendLine(string.Format("- **着色器预热完整性与重预热判定**: **`{0}`** | {1}（标准日志直接实证）", sh.BadgeText, progExtra));
                    sb.AppendLine(string.Format("  - 判定依据: {0} {1}", sh.VerdictReason, sh.ActionSuggestion));
                }
                else
                {
                    sb.AppendLine(string.Format("- **着色器预热完整性与卡顿核算**: `{0}` | {1}（标准日志不含运行时表外 PSO 明细；如需量化占比，请临时加 `-alllog -LOCALLOGTIMES` 打 1 局后导入）", sh.BadgeText, progExtra));
                }
            }
            if (s.AcePbcStorm != null && s.AcePbcStorm.Detected)
            {
                var stStorm = s.AcePbcStorm;
                sb.AppendLine(string.Format("- **ACE-PBC 3–5 分钟冷启动风暴**: **`{0}`** | {1}", stStorm.BadgeText, stStorm.Summary));
            }
            if (s.PeriodicStutter != null)
            {
                var ps = s.PeriodicStutter;
                sb.AppendLine(string.Format("- **非 GC 周期性卡顿体检**: **`{0}`** | 稳态帧间纯等待 `PureWait`: `{1}` 次（`{2:F1} 次/分`，连续帧抽样占比 `{3:F2}%`，`df==1` N=`{4:N0}`）| 外部阻塞大卡顿: `{5}` 次{6}",
                    ps.BadgeText, ps.PureWaitCount, ps.PureWaitPerMin, ps.PureWaitRatioPct, ps.GameDf1TotalCount, ps.ExternalWaitJankCount,
                    ps.BurstClusterCount > 0 ? string.Format(" | 多帧连刺簇: `{0}` 组 (`{1:F0}%`)", ps.BurstClusterCount, ps.BurstRatio * 100.0) : ""));
                if (ps.Patterns.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("#### 周期性卡顿检测明细（已自动排除 30s GC 与切屏 5 FPS）");
                    sb.AppendLine("| 模式类别 | 主周期 T | 谐波命中 / Z值 | 次数 / 簇状比 | 详细特征与疑似元凶 |");
                    sb.AppendLine("| :--- | :---: | :---: | :---: | :--- |");
                    foreach (var p in ps.Patterns)
                    {
                        string tStr = p.PeriodSeconds.HasValue ? string.Format("~{0:F2}s", p.PeriodSeconds.Value) : "稀疏抽样";
                        string zStr = p.PeriodSeconds.HasValue ? string.Format("{0:F0}% / Z={1:F1}", p.HarmonicHitRatio * 100.0, p.ZScore) : string.Format("占比 {0:F2}%", p.SampleRatioPct);
                        string cStr = string.Format("{0}次 ({1:F0}%连刺)", p.RawEventCount, p.BurstRatio * 100.0);
                        sb.AppendLine(string.Format("| **{0}** | `{1}` | `{2}` | {3} | {4} |",
                            p.NameCn, tStr, zStr, cStr, p.Summary));
                    }
                }
            }
            if (s.GameFrameTotalCount > 0 && s.GameFrameP50Ms.HasValue)
            {
                sb.AppendLine(string.Format("- **实战逐帧耗时分位 (`df==1`, N={0:N0})**: `P50={1:F0}ms` | `P90={2:F0}ms` | `P99={3:F0}ms` | `P99.9={4:F0}ms` | `Max={5:F0}ms`",
                    s.GameFrameTotalCount, s.GameFrameP50Ms.Value, s.GameFrameP90Ms ?? 0, s.GameFrameP99Ms ?? 0, s.GameFrameP999Ms ?? 0, s.GameFrameMaxMs ?? 0));
            }
            var topJanks = s.JankEvents.Where(j => j.IsCombatRealJank).OrderByDescending(j => j.JankDurationMs).Take(8).ToList();
            if (topJanks.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("| 时间 | 阶段 | 卡顿总时长 (ms) | 最慢线程 (ms) | 自动关联疑似元凶 |");
                sb.AppendLine("| :--- | :--- | :---: | :---: | :--- |");
                foreach (var j in topJanks)
                {
                    sb.AppendLine(string.Format("| `{0}` | {1} | **{2:F1}** | {3:F1} | {4} |",
                        j.TimestampText, j.DisplayStage, j.JankDurationMs, j.MaxThreadMs, j.CorrelatedCulprit));
                }
            }

            var topSpikes = s.FrameSpikes.Where(fs => !fs.IsStartupWarmup).OrderByDescending(fs => fs.WallMs).Take(15).ToList();
            if (topSpikes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("#### 实战逐帧微卡顿 TOP 15 (`-alllog` 墙钟耗时 >=25ms，已剔除开局 25s 热身)");
                sb.AppendLine("| 时间 | 帧号 | 墙钟总长 (ms) | GT / Wait (ms) | 归因类别 | 详细证据 |");
                sb.AppendLine("| :--- | :---: | :---: | :---: | :--- | :--- |");
                foreach (var fs in topSpikes)
                {
                    sb.AppendLine(string.Format("| `{0}` | `{1}` | **{2:F0}** | {3:F0} / {4:F0} | {5} | {6} |",
                        fs.TimestampText, fs.Frame, fs.WallMs, fs.GameThreadMs, fs.WaitMs,
                        TaskLocalizer.TranslateTask(fs.CulpritKey), fs.CulpritSummary));
                }
            }

            if (s.HeavyTaskSummaries.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("#### 非 GC 卡顿元凶 TOP 10（主线程重任务 + PSO着色器 + UI/3D图标捕获 + 流送/RT池）");
                sb.AppendLine("| 卡顿模块 | 实战次数 | 总次数 | 实战累计 (ms) | P50 (ms) | 实战峰值 (ms) |");
                sb.AppendLine("| :--- | :---: | :---: | :---: | :---: | :---: |");
                foreach (var ht in s.HeavyTaskSummaries.Take(10))
                {
                    sb.AppendLine(string.Format("| {0} | {1} | {2} | {3:F1} | {4:F1} | **{5:F1}** |",
                        TaskLocalizer.TranslateTaskWithRaw(ht.TaskKey), ht.GameCount, ht.TotalCount, ht.GameTotalMs, ht.P50Ms, ht.GameMaxMs > 0 ? ht.GameMaxMs : ht.MaxMs));
                }
            }

            if (s.PeakUObjectCount.HasValue || s.PeakLuaMemoryMb.HasValue)
            {
                sb.AppendLine();
                sb.AppendLine("### 四、Lua 与 UObject 内存走势");
                sb.AppendLine(string.Format("- **活跃 UObject 峰值**: `{0}`{1}",
                    s.PeakUObjectCount.HasValue ? s.PeakUObjectCount.Value.ToString("N0") : "无",
                    s.UObjectSlopePer10Min.HasValue ? string.Format("（10 分钟趋势 `{0:+#,##0;-#,##0;0}`）", (int)s.UObjectSlopePer10Min.Value) : ""));
                sb.AppendLine(string.Format("- **Lua 内存峰值**: `{0}`{1} | `OnTrimMemory`: `{2}` 次",
                    s.PeakLuaMemoryMb.HasValue ? (s.PeakLuaMemoryMb.Value.ToString("F2") + " MB") : "无",
                    s.LuaMemSlopePer10Min.HasValue ? string.Format("（10 分钟趋势 `{0:+0.0;-0.0;0.0} MB`）", s.LuaMemSlopePer10Min.Value) : "",
                    m.TrimMemoryCount));
            }

            if (s.Diagnosis != null)
            {
                sb.AppendLine();
                sb.AppendLine("### 五、智能诊断与优化建议");
                sb.AppendLine(string.Format("- **评级**: **{0}** — {1}", s.Diagnosis.HealthBadgeText, s.Diagnosis.Headline));
                sb.AppendLine(string.Format("- **启动项建议**: {0}", s.Diagnosis.RecommendedLaunchFlag));
                foreach (var f in s.Diagnosis.Findings)
                {
                    sb.AppendLine(string.Format("- **{0}**: {1}", f.Title, f.Detail));
                }
            }
            return sb.ToString();
        }

        public static string BuildComparisonMarkdown(List<SessionResult> sessions)
        {
            var sb = new StringBuilder();
            sb.AppendLine("## 晓夕洲GC检测工具 (XiaoXiDeltaGC v2.6) — 多会话综合对比表");
            sb.AppendLine();
            sb.AppendLine("| 会话日志 | CPU | `-corelimit` | GC `NT` | `-alllog` | 统计口径 (N) | **GC P50 (ms)** | GC P90 | 估算FPS(均/P10) | Jank / 微卡顿 | 周期性卡顿 | 局内PSO / 流送池 |");
            sb.AppendLine("| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
            foreach (var s in sessions)
            {
                var m = s.Meta;
                var st = s.PrimaryInMatchStats;
                string scopeN = st != null ? string.Format("{0} ({1})", s.PrimaryStatsScopeTag, st.Count) : "-";
                string fpsStr = s.GameFpsStats != null ? string.Format("{0:F0}/{1:F0}", s.GameFpsStats.Mean, s.GameFpsStats.P10Low) : "-";
                string clCol = m.CoreLimit.HasValue ? m.CoreLimit.Value.ToString() : (m.InvalidFullWidthFlags.Count > 0 ? "全角无效" : "无");
                string jankCol = s.SteadyFrameSpikeCount > 0
                    ? string.Format("{0} / {1}帧", s.CombatRealJankCount, s.SteadyNonGcFrameSpikeCount)
                    : s.CombatRealJankCount.ToString();
                string periodicCol = FormatPeriodicCompact(s.PeriodicStutter);
                string psoPoolCol = string.Format("{0} / {1}",
                    m.PsoCompileGameCount > 0 ? (m.PsoCompileGameCount + "PSO") : "-",
                    m.EffectiveStreamingPoolMb.HasValue ? (m.EffectiveStreamingPoolMb.Value + "MB") : "-");
                sb.AppendLine(string.Format("| `{0}` | {1} | {2} | {3} | {4} | {5} | **{6}** | {7} | {8} | {9} | {10} | {11} |",
                    s.DisplayName,
                    ShortCpu(m.CpuBrand),
                    clCol,
                    m.EffectiveGcThreads.HasValue ? m.EffectiveGcThreads.Value.ToString() : "?",
                    m.AllLogEnabled ? "开" : "关",
                    scopeN,
                    st != null ? st.P50.ToString("F2") : "-",
                    st != null ? st.P90.ToString("F2") : "-",
                    fpsStr,
                    jankCol,
                    periodicCol,
                    psoPoolCol));
            }
            return sb.ToString();
        }

        public static string FormatPeriodicCompact(PeriodicStutterReport ps)
        {
            if (ps == null || ps.Severity == HealthLevel.Unknown) return "-";
            if (!ps.HasNonGcPeriodicStutter || ps.Patterns.Count == 0) return "正常";
            var top = ps.Patterns[0];
            if (top.Kind == "AudioUsbPeriodic")
                return top.PeriodSeconds.HasValue ? string.Format("⚠外设~{0:F0}s", top.PeriodSeconds.Value) : "⚠外设断连";
            if (top.Kind == "PureWaitPeriodic")
                return string.Format("⚠~{0:F2}s({1:F0}/分)", top.PeriodSeconds ?? 0, top.RatePerMin);
            if (top.Kind == "PureWaitHighRate")
                return top.SampleRatioPct >= 0.4 ? string.Format("⚠阻塞{0:F2}%", top.SampleRatioPct) : string.Format("⚠阻塞{0:F0}/分", top.RatePerMin);
            if (top.PeriodSeconds.HasValue)
                return string.Format("⚠~{0:F1}s", top.PeriodSeconds.Value);
            return "⚠异常";
        }

        public static void ExportCsv(SessionResult s, string filePath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Index,Timestamp,Frame,Stage,Map,StreamConfig,DeltaSeconds,IsPeriodic30s,IsForcedTrimMemory,TotalMs,MarkMs,ReachabilityMs,PerfReachMs,GatherMs,OtherMs,AliveObjects,MaxObjects,NumThreads,Note");
            foreach (var ev in s.GcEvents)
            {
                sb.AppendLine(string.Join(",", new string[]
                {
                    ev.Index.ToString(CultureInfo.InvariantCulture),
                    CsvEsc(ev.TimestampText),
                    ev.Frame.ToString(CultureInfo.InvariantCulture),
                    CsvEsc(ev.DisplayStage),
                    CsvEsc(ev.MapName),
                    CsvEsc(ev.StreamConfig),
                    ev.DeltaSeconds.HasValue ? ev.DeltaSeconds.Value.ToString("F3", CultureInfo.InvariantCulture) : "",
                    ev.IsPeriodic30s ? "1" : "0",
                    ev.IsForcedTrimMemory ? "1" : "0",
                    ev.TotalMs.ToString("F3", CultureInfo.InvariantCulture),
                    ev.MarkMs.HasValue ? ev.MarkMs.Value.ToString("F3", CultureInfo.InvariantCulture) : "",
                    ev.ReachOnlyMs.HasValue ? ev.ReachOnlyMs.Value.ToString("F3", CultureInfo.InvariantCulture) : "",
                    ev.PerfReachMs.HasValue ? ev.PerfReachMs.Value.ToString("F3", CultureInfo.InvariantCulture) : "",
                    ev.GatherMs.HasValue ? ev.GatherMs.Value.ToString("F3", CultureInfo.InvariantCulture) : "",
                    ev.OtherPrePostMs.HasValue ? ev.OtherPrePostMs.Value.ToString("F3", CultureInfo.InvariantCulture) : "",
                    ev.AliveObjects.HasValue ? ev.AliveObjects.Value.ToString(CultureInfo.InvariantCulture) : "",
                    ev.MaxObjects.HasValue ? ev.MaxObjects.Value.ToString(CultureInfo.InvariantCulture) : "",
                    ev.NumThreads.HasValue ? ev.NumThreads.Value.ToString(CultureInfo.InvariantCulture) : "",
                    CsvEsc(ev.Note)
                }));
            }
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
        }

        private static void AppendStatsRow(StringBuilder sb, string label, GcStats st)
        {
            if (st == null) return;
            sb.AppendLine(string.Format("| {0} | {1} | {2:F2} | **{3:F2}** | {4:F2} | {5:F2} | {6:F2} | {7:F2} |",
                label, st.Count, st.Min, st.P50, st.Mean, st.P90, st.P95, st.Max));
        }

        private static void AppendSubRow(StringBuilder sb, string label, GcStats st)
        {
            if (st == null) return;
            sb.AppendLine(string.Format("| {0} | {1:F2} | {2:F2} | {3:F2} | {4:F2} |", label, st.P50, st.Mean, st.P90, st.Max));
        }

        private static string CsvEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOfAny(new char[] { ',', '"', '\r', '\n' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        public static string ShortCpu(string cpu)
        {
            if (string.IsNullOrEmpty(cpu)) return "未知";
            return cpu.Replace("13th Gen Intel(R) Core(TM) ", "Intel ")
                      .Replace("12th Gen Intel(R) Core(TM) ", "Intel ")
                      .Replace("14th Gen Intel(R) Core(TM) ", "Intel ")
                      .Replace("Intel(R) Core(TM) ", "Intel ")
                      .Replace(" with Radeon Graphics", "")
                      .Replace(" 16-Core Processor", "")
                      .Replace(" 12-Core Processor", "")
                      .Replace(" 8-Core Processor", "")
                      .Replace(" 6-Core Processor", "")
                      .Trim();
        }
    }

    internal sealed class SessionCompareDialog : Form
    {
        private readonly List<SessionResult> _sessions;

        public SessionCompareDialog(List<SessionResult> sessions, float dpiScale, Icon appIcon)
        {
            _sessions = sessions;
            Func<int, int> S = px => (int)Math.Round(px * dpiScale);
            Text = string.Format("多会话性能横向对比（共 {0} 份日志）", sessions.Count);
            if (appIcon != null) Icon = appIcon;
            Size = new Size(S(1180), S(560));
            MinimumSize = new Size(S(900), S(420));
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.BgDark;
            ForeColor = Theme.TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9.0f);

            var card = new RoundedCardPanel
            {
                Location = new Point(S(14), S(14)),
                Size = new Size(ClientSize.Width - S(28), ClientSize.Height - S(72)),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Padding = new Padding(2)
            };

            var lv = new DarkListView
            {
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 8.6f)
            };
            lv.SetDpiRowHeight(dpiScale);
            lv.Columns.Add("日志会话", S(205));
            lv.Columns.Add("CPU", S(138));
            lv.Columns.Add("-corelimit", S(74));
            lv.Columns.Add("GC线程", S(58));
            lv.Columns.Add("日志", S(54));
            lv.Columns.Add("口径(N)", S(84));
            lv.Columns.Add("GC P50", S(66));
            lv.Columns.Add("GC P90", S(66));
            lv.Columns.Add("GC Max", S(66));
            lv.Columns.Add("估算FPS(均/P10)", S(96));
            lv.Columns.Add("Jank/微卡顿", S(84));
            lv.Columns.Add("周期/3-5分风暴", S(104));
            lv.Columns.Add("着色器重预热", S(108));
            lv.Columns.Add("流送池", S(66));

            foreach (var s in sessions)
            {
                var st = s.PrimaryInMatchStats;
                var item = new ListViewItem(s.DisplayName) { UseItemStyleForSubItems = false };
                item.SubItems.Add(ReportExporter.ShortCpu(s.Meta.CpuBrand));
                var clSub = item.SubItems.Add(s.Meta.CoreLimit.HasValue
                    ? s.Meta.CoreLimit.Value.ToString()
                    : (s.Meta.InvalidFullWidthFlags.Count > 0 ? "全角无效!" : "无"));
                if (s.Meta.InvalidFullWidthFlags.Count > 0) clSub.ForeColor = Theme.DangerRed;
                item.SubItems.Add(s.Meta.EffectiveGcThreads.HasValue ? s.Meta.EffectiveGcThreads.Value.ToString() : "?");
                item.SubItems.Add(s.Meta.AllLogEnabled ? "alllog" : "标准");
                var scopeSub = item.SubItems.Add(st != null ? string.Format("{0}({1})", s.PrimaryStatsScopeTag, st.Count) : "-");
                if (s.PrimaryStatsScopeTag == "仅大厅") scopeSub.ForeColor = Theme.TextSecondary;
                var p50Sub = item.SubItems.Add(st != null ? st.P50.ToString("F2") : "-");
                if (st != null) p50Sub.ForeColor = Theme.ColorForLatency(st.P50);
                item.SubItems.Add(st != null ? st.P90.ToString("F2") : "-");
                var maxSub = item.SubItems.Add(st != null ? st.Max.ToString("F2") : "-");
                if (st != null) maxSub.ForeColor = Theme.ColorForLatency(st.Max);
                var fpsSub = item.SubItems.Add(s.GameFpsStats != null ? string.Format("{0:F0} / {1:F0}", s.GameFpsStats.Mean, s.GameFpsStats.P10Low) : "-");
                if (s.GameFpsStats != null) fpsSub.ForeColor = Theme.AccentGreen;
                string jText = s.SteadyFrameSpikeCount > 0
                    ? string.Format("{0} / {1}帧", s.CombatRealJankCount, s.SteadyNonGcFrameSpikeCount)
                    : s.CombatRealJankCount.ToString();
                var jankSub = item.SubItems.Add(jText);
                if (s.CombatRealJankCount > 0 || s.SteadyNonGcFrameSpikeCount >= 5) jankSub.ForeColor = Theme.WarnAmber;
                var perSub = item.SubItems.Add(ReportExporter.FormatPeriodicCompact(s.PeriodicStutter));
                if (s.PeriodicStutter != null && s.PeriodicStutter.HasNonGcPeriodicStutter)
                    perSub.ForeColor = s.PeriodicStutter.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                else if (s.PeriodicStutter != null && s.PeriodicStutter.Severity == HealthLevel.Excellent)
                    perSub.ForeColor = Theme.AccentGreen;

                var sh = s.ShaderStutter;
                var shSub = item.SubItems.Add(sh != null ? sh.BadgeText : "-");
                if (sh != null)
                {
                    if (sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm) shSub.ForeColor = sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                    else if (sh.Verdict == ShaderPrewarmVerdict.DoNotPrewarm) shSub.ForeColor = Theme.AccentGreen;
                    else if (sh.Verdict == ShaderPrewarmVerdict.ObserveNextMatch) shSub.ForeColor = Theme.AccentCyan;
                    else shSub.ForeColor = Theme.TextMuted;
                }

                var poolSub = item.SubItems.Add(s.Meta.EffectiveStreamingPoolMb.HasValue ? (s.Meta.EffectiveStreamingPoolMb.Value + "M") : "-");
                if (s.Meta.HasTextureStreamingPoolMismatch) poolSub.ForeColor = Theme.WarnAmber;
                lv.Items.Add(item);
            }
            card.Controls.Add(lv);

            var btnCopy = new FlatButton
            {
                Text = "复制 Markdown 对比表",
                Size = new Size(S(180), S(34)),
                Location = new Point(S(14), ClientSize.Height - S(46)),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
                NormalColor = Theme.AccentCyan,
                HoverColor = Theme.AccentCyanHover,
                BorderColor = Color.Transparent,
                HoverBorderColor = Color.Transparent,
                ForeColor = Color.FromArgb(10, 15, 22),
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold)
            };
            btnCopy.Click += (s, e) =>
            {
                Clipboard.SetText(ReportExporter.BuildComparisonMarkdown(_sessions));
                btnCopy.Text = "已复制到剪贴板 ✓";
            };

            var btnClose = new FlatButton
            {
                Text = "关闭",
                Size = new Size(S(90), S(34)),
                Location = new Point(ClientSize.Width - S(104), ClientSize.Height - S(46)),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            btnClose.Click += (s, e) => Close();

            Controls.Add(card);
            Controls.Add(btnCopy);
            Controls.Add(btnClose);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UxThemeHelper.ApplyDarkTitleBar(this);
        }
    }

    internal sealed class MainForm : Form, IAgentHost
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr LoadImage(IntPtr hinst, IntPtr lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private static void SetCueBanner(TextBox tb, string placeholder)
        {
            if (tb == null) return;
            Action apply = () =>
            {
                try { if (tb.IsHandleCreated) SendMessage(tb.Handle, 0x1501, (IntPtr)1, placeholder ?? ""); } catch { }
            };
            if (tb.IsHandleCreated) apply();
            else tb.HandleCreated += (s, e) => apply();
        }

        private float _dpiScale = 1.0f;
        private int S(int px) { return (int)Math.Round(px * _dpiScale); }

        // Top controls
        private DarkComboBox _cboSource;
        private FlatButton _btnScan, _btnOpen, _btnLive, _btnHud, _btnUnclickHud, _btnGoAgent;

        // Session bar
        private Label _lblSession;
        private DarkComboBox _cboSessions;
        private StatusPillLabel _pillLogMode;
        private FlatButton _btnCompare;

        // 5 Top KPI Cards
        private RoundedCardPanel[] _kpiCards = new RoundedCardPanel[5];
        private Label _lblKpi1Title, _lblKpi1Val, _lblKpi1Sub;
        private StatusPillLabel _pillKpi1;
        private Label _lblKpi2Title, _lblKpi2Val, _lblKpi2Sub;
        private StatusPillLabel _pillKpi2;
        private Label _lblKpi3Title, _lblKpi3Val, _lblKpi3Sub;
        private StatusPillLabel _pillKpi3;
        private Label _lblKpi4Title, _lblKpi4Val, _lblKpi4Sub;
        private StatusPillLabel _pillKpi4;
        private Label _lblKpi5Title, _lblKpi5Val, _lblKpi5Sub;
        private StatusPillLabel _pillKpi5;

        // 6 Custom Tab Buttons & Panels
        private RoundedCardPanel _pnlTabBar;
        private TabPillButton[] _tabBtns = new TabPillButton[6];
        private Panel _pnlTabHost;
        private Panel[] _tabPanels = new Panel[6];
        private int _activeTab = 0;

        // Tab 0: GC
        private RoundedCardPanel _pnlDiag;
        private StatusPillLabel _pillDiagHealth;
        private Label _lblDiagTitle, _lblDiagRec;
        private FlatButton _btnCopyFlag, _btnDiagAskAi, _btnDiagToggle;
        private Panel _pnlDiagList;
        private bool _diagExpanded = false;
        private RadioButton _rbGame30s, _rbGameAll, _rbAll;
        private FlatButton _btnSaveGcPng;
        private SplitContainer _splitGc;
        private GcChartControl _chartGc;
        private RoundedCardPanel _pnlGcListWrap;
        private DarkListView _lvGcEvents;

        // Tab 1: FPS
        private Label _lblFpsSummary;
        private FlatButton _btnSaveFpsPng;
        private SplitContainer _splitFps;
        private FpsChartControl _chartFps;
        private RoundedCardPanel _pnlFpsListWrap;
        private DarkListView _lvFpsBuckets;

        // Tab 2: Jank & Heavy Tasks & Periodic Stutter & Shader Card
        private CheckBox _chkCombatJankOnly;
        private Label _lblJankBanner;
        private RoundedCardPanel _pnlPeriodicBar, _pnlShaderBar;
        private StatusPillLabel _pillPeriodic, _pillShader;
        private Label _lblPeriodicTitle, _lblPeriodicDetail;
        private Label _lblShaderTitle, _lblShaderDetail;
        private SplitContainer _splitJank;
        private Label _lblJankListTitle, _lblHeavyTopTitle;
        private RoundedCardPanel _pnlJankListWrap, _pnlHeavyListWrap;
        private DarkListView _lvJanks;
        private DarkListView _lvHeavyTop;

        // Tab 3: Memory & UObject
        private Label _lblMemSummary;
        private FlatButton _btnSaveMemPng;
        private SplitContainer _splitMem;
        private MemoryChartControl _chartMem;
        private RoundedCardPanel _pnlMemListWrap;
        private DarkListView _lvMemPoints;

        // Tab 4: Hardware & Render (Filterable + Detail Bar)
        private FlatButton[] _hwCatBtns = new FlatButton[5];
        private string _hwActiveCat = "全部";
        private TextBox _txtHwSearch;
        private RoundedCardPanel _pnlHwListWrap, _pnlHwDetail;
        private DarkListView _lvHardware;
        private Label _lblHwDetailTitle, _lblHwDetailText;
        private FlatButton _btnHwCopyItem;
        private readonly List<Tuple<string, string, string, string, Color>> _allHwRows = new List<Tuple<string, string, string, string, Color>>();

        // Tab 5: AI Agent Collaborative Troubleshooting Hub
        private RoundedCardPanel _pnlAgentTop, _pnlAgentScenariosWrap, _pnlAgentEditorWrap;
        private StatusPillLabel _pillAgentApi;
        private FlatButton _btnAgentModeLocal, _btnAgentModeWeb;
        private FlatButton _btnAgentCopy, _btnAgentExport, _btnAgentReset;
        private bool _agentUseLocalApi = true;
        private AgentPromptScenario _agentScenario = AgentPromptScenario.General;
        private RoundedCardPanel[] _agentScenarioCards = new RoundedCardPanel[6];
        private Label[] _agentScenarioTitles = new Label[6];
        private Label[] _agentScenarioSubs = new Label[6];
        private StatusPillLabel[] _agentScenarioBadges = new StatusPillLabel[6];
        private Label _lblAgentExtra;
        private TextBox _txtAgentExtraNote;
        private TextBox _txtAgentPrompt;

        // Bottom bar
        private FlatButton _btnCopyMd, _btnExportCsv, _btnOpenDir, _btnAbout, _btnApi, _btnUpdate, _btnCancel;
        private ContextMenuStrip _apiMenu;
        private DarkProgressBar _progress;
        private Label _lblStatus;
        private CancellationTokenSource _updateCts;
        private UpdateCheckResult _latestUpdateResult;

        // State
        private readonly List<SessionResult> _sessions = new List<SessionResult>();
        private SessionResult _currentSession;
        private GcViewFilter _viewFilter = GcViewFilter.GamePeriodic30s;
        private CancellationTokenSource _loadCts;
        private TaskCompletionSource<bool> _loadTcs;
        private bool _isBusy;
        private LiveLogTailer _liveTailer;
        private FloatingHudForm _hudForm;
        private AgentApiServer _apiServer;
        private readonly string _initialPath;
        private readonly bool _startHud;
        private readonly int _preferredApiPort;
        private readonly bool _enableApiOnStart;
        private readonly bool _strictApiPort;

        public MainForm(string initialPath, bool startHud, int apiPort, bool enableApi, bool strictApiPort)
        {
            _initialPath = initialPath;
            _startHud = startHud;
            _preferredApiPort = apiPort > 0 ? apiPort : AgentApiServer.DefaultPort;
            _enableApiOnStart = enableApi;
            _strictApiPort = strictApiPort;

            using (var g = CreateGraphics())
            {
                _dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
            }
            AutoScaleMode = AutoScaleMode.None;
            Text = "晓夕洲GC检测工具 (XiaoXiDeltaGC) v2.6.2";
            ClientSize = new Size(S(1200), S(840));
            MinimumSize = new Size(S(960), S(680));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgDark;
            ForeColor = Theme.TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9.0f);
            AllowDrop = true;
            Icon = CreateAppIcon();

            DragEnter += OnDragEnterHandler;
            DragDrop += OnDragDropHandler;
            Resize += (s, e) => LayoutControls();
            FormClosing += OnMainFormClosing;

            BuildUi();
            SwitchTab(0);
            LayoutControls();

            Shown += (s, e) =>
            {
                _apiServer = new AgentApiServer(this);
                if (_enableApiOnStart)
                {
                    StartAgentApi(false);
                }
                else
                {
                    UpdateApiButtonUi();
                }

                if (!string.IsNullOrEmpty(_initialPath))
                {
                    AddSourcePathToCombo(_initialPath, true);
                    StartLoadPathAsync(_initialPath);
                }
                else
                {
                    RunAutoScan();
                }
                if (_startHud) ToggleHud();
                StartSilentUpdateCheck();
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UxThemeHelper.ApplyDarkTitleBar(this);
        }

        private void BuildUi()
        {
            // Row 1: Top toolbar
            _cboSource = new DarkComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                Font = new Font("Consolas", 8.9f),
                ItemHeight = S(22)
            };
            _cboSource.SelectionChangeCommitted += (s, e) =>
            {
                string sel = _cboSource.SelectedItem as string;
                if (!string.IsNullOrEmpty(sel)) StartLoadPathAsync(sel);
            };
            _cboSource.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    string txt = _cboSource.Text.Trim().Trim('"');
                    if (!string.IsNullOrEmpty(txt)) StartLoadPathAsync(txt);
                }
            };

            _btnScan = new FlatButton { Text = "自动扫描", Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold) };
            _btnScan.Click += (s, e) => RunAutoScan();

            _btnOpen = new FlatButton { Text = "打开日志 / 压缩包", Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold) };
            _btnOpen.Click += OnOpenFileClick;

            _btnLive = new FlatButton
            {
                Text = "● 实时监听",
                NormalColor = Theme.AccentGreen,
                HoverColor = Theme.AccentGreenHover,
                BorderColor = Color.Transparent,
                HoverBorderColor = Color.Transparent,
                ForeColor = Color.FromArgb(10, 18, 14),
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold)
            };
            _btnLive.Click += (s, e) => ToggleLiveMonitor();

            _btnHud = new FlatButton
            {
                Text = "置顶浮窗",
                NormalColor = Theme.SoftCyanBg,
                HoverColor = Color.FromArgb(24, 58, 82),
                BorderColor = Color.FromArgb(120, Theme.AccentCyan.R, Theme.AccentCyan.G, Theme.AccentCyan.B),
                HoverBorderColor = Theme.AccentCyan,
                ForeColor = Theme.AccentCyan,
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold)
            };
            _btnHud.Click += (s, e) => ToggleHud();

            _btnGoAgent = new FlatButton
            {
                Text = "AI 联合排障",
                NormalColor = Theme.SoftPurpleBg,
                HoverColor = Color.FromArgb(55, 40, 88),
                BorderColor = Color.FromArgb(130, Theme.AccentPurple.R, Theme.AccentPurple.G, Theme.AccentPurple.B),
                HoverBorderColor = Theme.AccentPurple,
                ForeColor = Theme.AccentPurple,
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold)
            };
            _btnGoAgent.Click += (s, e) => OpenAgentCopilotTab(true);

            _btnUnclickHud = new FlatButton
            {
                Text = "解除穿透",
                NormalColor = Theme.WarnAmber,
                HoverColor = Color.FromArgb(217, 119, 6),
                BorderColor = Color.Transparent,
                HoverBorderColor = Color.Transparent,
                ForeColor = Color.FromArgb(18, 12, 5),
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
                Visible = false
            };
            _btnUnclickHud.Click += (s, e) =>
            {
                if (_hudForm != null && !_hudForm.IsDisposed) _hudForm.SetClickThrough(false);
                _btnUnclickHud.Visible = false;
                LayoutControls();
            };
            Controls.AddRange(new Control[] { _cboSource, _btnScan, _btnOpen, _btnLive, _btnHud, _btnGoAgent, _btnUnclickHud });

            // Row 2: Session bar
            _lblSession = new Label { Text = "会话选择:", ForeColor = Theme.TextSecondary, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Microsoft YaHei UI", 8.6f) };
            _cboSessions = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Consolas", 8.6f), ItemHeight = S(22) };
            _cboSessions.SelectedIndexChanged += (s, e) =>
            {
                if (_cboSessions.SelectedIndex >= 0 && _cboSessions.SelectedIndex < _sessions.Count)
                    DisplaySession(_sessions[_cboSessions.SelectedIndex]);
            };
            _pillLogMode = new StatusPillLabel();
            _pillLogMode.SetStatus("等待载入", Theme.TextSecondary);
            _btnCompare = new FlatButton { Text = "全会话对比", Enabled = false, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            _btnCompare.Click += (s, e) =>
            {
                if (_sessions.Count > 1)
                {
                    using (var dlg = new SessionCompareDialog(_sessions, _dpiScale, Icon))
                        dlg.ShowDialog(this);
                }
            };
            Controls.AddRange(new Control[] { _lblSession, _cboSessions, _pillLogMode, _btnCompare });

            // Row 3: 5 Rounded KPI Cards
            for (int i = 0; i < 5; i++)
            {
                _kpiCards[i] = new RoundedCardPanel { TopAccentColor = Theme.CardBorder };
                Controls.Add(_kpiCards[i]);
            }

            _lblKpi1Title = MakeCardTitle("实战 30s GC (P50)");
            _pillKpi1 = new StatusPillLabel(); _pillKpi1.SetStatus("等待载入", Theme.TextSecondary);
            _lblKpi1Val = new Label { Text = "-- ms", ForeColor = Theme.AccentGreen, Font = new Font("Consolas", 17.5f, FontStyle.Bold), AutoEllipsis = true };
            _lblKpi1Sub = MakeCardSub("自动扫描或拖入 .log / .zip");
            _kpiCards[0].Controls.AddRange(new Control[] { _lblKpi1Title, _pillKpi1, _lblKpi1Val, _lblKpi1Sub });

            _lblKpi2Title = MakeCardTitle("估算实战 FPS");
            _pillKpi2 = new StatusPillLabel(); _pillKpi2.SetStatus("Jank --", Theme.TextSecondary);
            _lblKpi2Val = new Label { Text = "-- FPS", ForeColor = Theme.AccentGreen, Font = new Font("Consolas", 16.5f, FontStyle.Bold), AutoEllipsis = true };
            _lblKpi2Sub = MakeCardSub("P10低帧: -- | 微卡顿: --");
            _kpiCards[1].Controls.AddRange(new Control[] { _lblKpi2Title, _pillKpi2, _lblKpi2Val, _lblKpi2Sub });

            _lblKpi3Title = MakeCardTitle("CPU 与 GC 线程");
            _pillKpi3 = new StatusPillLabel(); _pillKpi3.SetStatus("CL --", Theme.AccentCyan);
            _lblKpi3Val = new Label { Text = "NT: --", ForeColor = Theme.AccentCyan, Font = new Font("Consolas", 15.0f, FontStyle.Bold), AutoEllipsis = true };
            _lblKpi3Sub = MakeCardSub("等待读取硬件与启动参数...");
            _kpiCards[2].Controls.AddRange(new Control[] { _lblKpi3Title, _pillKpi3, _lblKpi3Val, _lblKpi3Sub });

            _lblKpi4Title = MakeCardTitle("非 GC / 周期卡顿");
            _pillKpi4 = new StatusPillLabel(); _pillKpi4.SetStatus("待检", Theme.TextSecondary);
            _lblKpi4Val = new Label { Text = "--", ForeColor = Theme.TextPrimary, Font = new Font("Microsoft YaHei UI", 11.2f, FontStyle.Bold), AutoEllipsis = true };
            _lblKpi4Sub = MakeCardSub("周期 / 外设 / 900MB流送池");
            _kpiCards[3].Controls.AddRange(new Control[] { _lblKpi4Title, _pillKpi4, _lblKpi4Val, _lblKpi4Sub });

            _lblKpi5Title = MakeCardTitle("着色器 (PSO) 核算");
            _pillKpi5 = new StatusPillLabel(); _pillKpi5.SetStatus("待检", Theme.TextSecondary);
            _lblKpi5Val = new Label { Text = "--", ForeColor = Theme.TextPrimary, Font = new Font("Consolas", 15.0f, FontStyle.Bold), AutoEllipsis = true };
            _lblKpi5Sub = MakeCardSub("稳态新PSO / 重预热界限");
            _kpiCards[4].Controls.AddRange(new Control[] { _lblKpi5Title, _pillKpi5, _lblKpi5Val, _lblKpi5Sub });

            // Row 4: 6 Modern Tab Pill Buttons inside subtle track container
            _pnlTabBar = new RoundedCardPanel { FillColor = Color.FromArgb(14, 19, 28), BorderColor = Theme.CardBorder, CornerRadius = 8 };
            Controls.Add(_pnlTabBar);
            string[] tabNames = { "GC 延迟分析", "估算 FPS 曲线", "卡顿元凶 / Jank", "内存与对象走势", "硬件与渲染体检", "AI 协同排障" };
            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                _tabBtns[i] = new TabPillButton { Text = tabNames[i] };
                if (i == 5) { _tabBtns[i].BadgeText = "AI"; _tabBtns[i].BadgeColor = Theme.AccentPurple; }
                _tabBtns[i].Click += (s, e) => SwitchTab(idx);
                _pnlTabBar.Controls.Add(_tabBtns[i]);
            }

            _pnlTabHost = new Panel { BackColor = Theme.BgDark };
            Controls.Add(_pnlTabHost);

            for (int i = 0; i < 6; i++)
            {
                _tabPanels[i] = new Panel { BackColor = Theme.BgDark, Dock = DockStyle.Fill, Visible = false };
                _pnlTabHost.Controls.Add(_tabPanels[i]);
            }

            BuildTab0Gc();
            BuildTab1Fps();
            BuildTab2JankAndCulprits();
            BuildTab3Memory();
            BuildTab4Hardware();
            BuildTab5AgentHub();

            // Bottom bar
            _btnCopyMd = new FlatButton { Text = "复制完整报告 (MD)", Font = new Font("Microsoft YaHei UI", 8.4f) };
            _btnCopyMd.Click += OnCopyMarkdownClick;

            _btnExportCsv = new FlatButton { Text = "导出 GC CSV", Font = new Font("Microsoft YaHei UI", 8.4f) };
            _btnExportCsv.Click += OnExportCsvClick;

            _btnOpenDir = new FlatButton { Text = "打开日志目录", Font = new Font("Microsoft YaHei UI", 8.4f) };
            _btnOpenDir.Click += OnOpenDirClick;

            _btnAbout = new FlatButton { Text = "安全声明与用法", Font = new Font("Microsoft YaHei UI", 8.4f) };
            _btnAbout.Click += OnAboutClick;

            _btnApi = new FlatButton { Text = "API: 启动中...", Font = new Font("Consolas", 8.3f, FontStyle.Bold) };
            _btnApi.Click += (s, e) => ToggleAgentApi();
            _apiMenu = DarkContextMenuFactory.Create();
            _apiMenu.Items.Add("复制 API 地址 (127.0.0.1)", null, (s, e) =>
            {
                if (_apiServer != null && _apiServer.IsRunning)
                {
                    Clipboard.SetText(_apiServer.BaseUrl);
                    _lblStatus.Text = "已复制 Agent API 地址: " + _apiServer.BaseUrl;
                }
            });
            _apiMenu.Items.Add("复制接口自检说明 (/api/v1/help)", null, (s, e) =>
            {
                if (_apiServer != null && _apiServer.IsRunning)
                {
                    string u = _apiServer.BaseUrl + "/api/v1/help";
                    Clipboard.SetText(u);
                    _lblStatus.Text = "已复制接口文档地址: " + u;
                }
            });
            _apiMenu.Items.Add("复制服务发现文件路径 (agent_api.json)", null, (s, e) =>
            {
                if (_apiServer != null)
                {
                    Clipboard.SetText(_apiServer.DiscoveryFilePath);
                    _lblStatus.Text = "已复制发现文件路径: " + _apiServer.DiscoveryFilePath;
                }
            });
            _apiMenu.Items.Add("打开 AGENT_API.md 文档", null, (s, e) => OpenAgentApiDoc());
            _apiMenu.Items.Add(new ToolStripSeparator());
            _apiMenu.Items.Add("开启 / 关闭本地 Agent API", null, (s, e) => ToggleAgentApi());
            _btnApi.ContextMenuStrip = _apiMenu;

            _btnUpdate = new FlatButton
            {
                Text = "检查更新",
                Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold)
            };
            _btnUpdate.Click += (s, e) => OnCheckUpdateClick();

            _progress = new DarkProgressBar { Visible = false };
            _btnCancel = new FlatButton
            {
                Text = "取消",
                NormalColor = Theme.DangerRed,
                HoverColor = Color.FromArgb(220, 38, 38),
                BorderColor = Color.Transparent,
                HoverBorderColor = Color.Transparent,
                Visible = false,
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold)
            };
            _btnCancel.Click += (s, e) => { if (_loadCts != null) _loadCts.Cancel(); };

            _lblStatus = new Label
            {
                Text = "就绪（100% 纯只读日志分析，零进程注入，不触碰 ACE 反作弊）",
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                AutoEllipsis = true,
                Font = new Font("Microsoft YaHei UI", 8.3f)
            };

            Controls.AddRange(new Control[] { _btnCopyMd, _btnExportCsv, _btnOpenDir, _btnAbout, _btnApi, _btnUpdate, _progress, _btnCancel, _lblStatus });
        }

        private SplitContainer CreateDarkSplit(int splitterDist, int panel1Min, int panel2Min)
        {
            var sc = new SplitContainer
            {
                Orientation = Orientation.Horizontal,
                BackColor = Theme.BgDark,
                SplitterWidth = S(6),
                Size = new Size(S(900), Math.Max(S(460), panel1Min + panel2Min + S(120))),
                Panel1MinSize = S(40),
                Panel2MinSize = S(40)
            };
            sc.Panel1.BackColor = Theme.BgDark;
            sc.Panel2.BackColor = Theme.BgDark;
            sc.Paint += (s, e) =>
            {
                var r = sc.SplitterRectangle;
                int cy = r.Y + r.Height / 2;
                int gripW = S(44);
                int gx = r.X + (r.Width - gripW) / 2;
                using (var pen = new Pen(Theme.CardBorder, 1f))
                    e.Graphics.DrawLine(pen, r.X + 4, cy, r.Right - 4, cy);
                using (var br = new SolidBrush(Theme.BorderStrong))
                    e.Graphics.FillRectangle(br, gx, cy - 1, gripW, 3);
            };
            return sc;
        }

        private void BuildTab0Gc()
        {
            var p = _tabPanels[0];
            _pnlDiag = new RoundedCardPanel { LeftAccentColor = Theme.AccentCyan };
            _pillDiagHealth = new StatusPillLabel();
            _pillDiagHealth.SetStatus("等待载入", Theme.AccentCyan);
            _lblDiagTitle = new Label { Text = "智能诊断：等待载入日志（支持直接拖放 .log / .zip / .7z / .rar / 文件夹 到窗口任意位置）", ForeColor = Theme.TextPrimary, Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold), AutoEllipsis = true };
            _lblDiagRec = new Label { Text = "推荐启动项：--", ForeColor = Theme.AccentCyan, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold), AutoEllipsis = true };

            _btnCopyFlag = new FlatButton
            {
                Text = "复制启动项",
                Font = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold),
                NormalColor = Theme.SoftCyanBg,
                HoverColor = Color.FromArgb(24, 58, 82),
                BorderColor = Color.FromArgb(110, Theme.AccentCyan.R, Theme.AccentCyan.G, Theme.AccentCyan.B),
                ForeColor = Theme.AccentCyan
            };
            _btnCopyFlag.Click += OnCopyRecommendedFlagClick;

            _btnDiagAskAi = new FlatButton
            {
                Text = "AI 排障",
                Font = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Bold),
                NormalColor = Theme.SoftPurpleBg,
                HoverColor = Color.FromArgb(55, 40, 88),
                BorderColor = Color.FromArgb(120, Theme.AccentPurple.R, Theme.AccentPurple.G, Theme.AccentPurple.B),
                ForeColor = Theme.AccentPurple
            };
            _btnDiagAskAi.Click += (s, e) => OpenAgentCopilotTab(true);

            _btnDiagToggle = new FlatButton { Text = "展开详情", Font = new Font("Microsoft YaHei UI", 8.0f) };
            _btnDiagToggle.Click += (s, e) =>
            {
                _diagExpanded = !_diagExpanded;
                _btnDiagToggle.Text = _diagExpanded ? "收起详情" : "展开详情";
                LayoutTabContents();
                RebuildDiagnosticCards();
            };

            _pnlDiagList = new Panel
            {
                BackColor = Theme.CardBg,
                AutoScroll = true
            };
            UxThemeHelper.ApplyDarkScrollbars(_pnlDiagList);
            _pnlDiag.Controls.AddRange(new Control[] { _pillDiagHealth, _lblDiagTitle, _btnCopyFlag, _btnDiagAskAi, _btnDiagToggle, _lblDiagRec, _pnlDiagList });

            _rbGame30s = MakeFilterRadio("仅实战 30s 周期 GC", true);
            _rbGameAll = MakeFilterRadio("全部实战 GC", false);
            _rbAll = MakeFilterRadio("全部事件 (含大厅/加载)", false);
            _rbGame30s.CheckedChanged += OnFilterChanged;
            _rbGameAll.CheckedChanged += OnFilterChanged;
            _rbAll.CheckedChanged += OnFilterChanged;

            _btnSaveGcPng = new FlatButton { Text = "保存图表 PNG", Font = new Font("Microsoft YaHei UI", 8.2f) };
            _btnSaveGcPng.Click += (s, e) => ExportChartPng("GC曲线", path => _chartGc.ExportToPng(path, 1400, 520));

            _splitGc = CreateDarkSplit(S(210), S(120), S(90));
            _chartGc = new GcChartControl { Dock = DockStyle.Fill };
            _splitGc.Panel1.Controls.Add(_chartGc);

            _pnlGcListWrap = new RoundedCardPanel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            _lvGcEvents = new DarkListView { Font = new Font("Consolas", 8.5f), Dock = DockStyle.Fill };
            _lvGcEvents.SetDpiRowHeight(_dpiScale);
            _lvGcEvents.Columns.Add("#", S(44));
            _lvGcEvents.Columns.Add("时间戳", S(156));
            _lvGcEvents.Columns.Add("阶段 / 地图", S(150));
            _lvGcEvents.Columns.Add("间隔(s)", S(78));
            _lvGcEvents.Columns.Add("总耗时(ms)", S(98));
            _lvGcEvents.Columns.Add("Mark", S(66));
            _lvGcEvents.Columns.Add("Reach", S(72));
            _lvGcEvents.Columns.Add("Gather", S(68));
            _lvGcEvents.Columns.Add("活跃对象", S(94));
            _lvGcEvents.Columns.Add("备注", S(220));
            _pnlGcListWrap.Controls.Add(_lvGcEvents);
            _splitGc.Panel2.Controls.Add(_pnlGcListWrap);

            p.Controls.AddRange(new Control[] { _pnlDiag, _rbGame30s, _rbGameAll, _rbAll, _btnSaveGcPng, _splitGc });
        }

        private void BuildTab1Fps()
        {
            var p = _tabPanels[1];
            _lblFpsSummary = new Label
            {
                Text = "局内帧率基于日志帧号 (ΔFrame / ΔTime) 每 2 秒分桶反算（自动过滤切图、静默断档与回绕），供趋势与均帧参考。",
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Font = new Font("Microsoft YaHei UI", 8.6f)
            };
            _btnSaveFpsPng = new FlatButton { Text = "保存 FPS 图 PNG", Font = new Font("Microsoft YaHei UI", 8.2f) };
            _btnSaveFpsPng.Click += (s, e) => ExportChartPng("FPS曲线", path => _chartFps.ExportToPng(path, 1400, 520));

            _splitFps = CreateDarkSplit(S(260), S(140), S(100));
            _chartFps = new FpsChartControl { Dock = DockStyle.Fill };
            _splitFps.Panel1.Controls.Add(_chartFps);

            _pnlFpsListWrap = new RoundedCardPanel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            _lvFpsBuckets = new DarkListView { Font = new Font("Consolas", 8.5f), Dock = DockStyle.Fill };
            _lvFpsBuckets.SetDpiRowHeight(_dpiScale);
            _lvFpsBuckets.Columns.Add("#", S(52));
            _lvFpsBuckets.Columns.Add("窗口起点时间", S(150));
            _lvFpsBuckets.Columns.Add("阶段 / 地图", S(260));
            _lvFpsBuckets.Columns.Add("估算 FPS", S(110));
            _lvFpsBuckets.Columns.Add("采样帧数", S(105));
            _lvFpsBuckets.Columns.Add("窗口时长(s)", S(120));
            _pnlFpsListWrap.Controls.Add(_lvFpsBuckets);
            _splitFps.Panel2.Controls.Add(_pnlFpsListWrap);

            p.Controls.AddRange(new Control[] { _lblFpsSummary, _btnSaveFpsPng, _splitFps });
        }

        private void BuildTab2JankAndCulprits()
        {
            var p = _tabPanels[2];
            _chkCombatJankOnly = new CheckBox
            {
                Text = "仅看实战真实卡顿（剔除开局/切屏/设置；含 -alllog 逐帧>=25ms 微卡顿）",
                Checked = true,
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                BackColor = Theme.BgDark,
                Font = new Font("Microsoft YaHei UI", 8.6f)
            };
            _chkCombatJankOnly.CheckedChanged += (s, e) => RefreshTab2JankAndCulprits();

            _lblJankBanner = new Label
            {
                Text = "",
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                AutoEllipsis = true,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold)
            };

            // Dual health cards: Left = Periodic / ACE-PBC Storm, Right = Shader PSO & Re-Prewarm Verdict
            _pnlPeriodicBar = new RoundedCardPanel { LeftAccentColor = Theme.AccentGreen };
            _pillPeriodic = new StatusPillLabel(); _pillPeriodic.SetStatus("周期体检", Theme.TextSecondary);
            _lblPeriodicTitle = new Label
            {
                Text = "非 GC 周期性卡顿 / 3-5分钟风暴体检",
                ForeColor = Theme.TextPrimary,
                Font = new Font("Microsoft YaHei UI", 8.7f, FontStyle.Bold),
                AutoEllipsis = true
            };
            _lblPeriodicDetail = new Label
            {
                Text = "自动扫描帧间纯等待谐波周期、游戏加加 481s 掉帧、ACE-PBC 3-5 分钟冷启动风暴及外设周期断连。",
                ForeColor = Theme.TextSecondary,
                Font = new Font("Microsoft YaHei UI", 8.0f),
                UseMnemonic = false
            };
            _pnlPeriodicBar.Controls.AddRange(new Control[] { _lblPeriodicTitle, _pillPeriodic, _lblPeriodicDetail });

            _pnlShaderBar = new RoundedCardPanel { LeftAccentColor = Theme.AccentCyan };
            _pillShader = new StatusPillLabel(); _pillShader.SetStatus("着色器体检", Theme.TextSecondary);
            _lblShaderTitle = new Label
            {
                Text = "着色器 (PSO) 卡顿占比 & 重预热界限",
                ForeColor = Theme.TextPrimary,
                Font = new Font("Microsoft YaHei UI", 8.7f, FontStyle.Bold),
                AutoEllipsis = true
            };
            _lblShaderDetail = new Label
            {
                Text = "开启 -alllog 后自动剔除开局热身期，单独核算稳态新 PSO 造成的 >=25ms 阻塞占比并判定红/黄/绿重预热界限。",
                ForeColor = Theme.TextSecondary,
                Font = new Font("Microsoft YaHei UI", 8.0f),
                UseMnemonic = false
            };
            _pnlShaderBar.Controls.AddRange(new Control[] { _lblShaderTitle, _pillShader, _lblShaderDetail });

            _splitJank = CreateDarkSplit(S(190), S(100), S(100));

            _lblJankListTitle = new Label { Text = "Found Jank 大卡顿 + 实战逐帧微卡顿 (>=25ms) 联合清单", ForeColor = Theme.TextPrimary, Font = new Font("Microsoft YaHei UI", 8.7f, FontStyle.Bold), Dock = DockStyle.Top, Height = S(22), TextAlign = ContentAlignment.BottomLeft };
            _pnlJankListWrap = new RoundedCardPanel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            _lvJanks = new DarkListView { Font = new Font("Consolas", 8.4f), Dock = DockStyle.Fill };
            _lvJanks.SetDpiRowHeight(_dpiScale);
            _lvJanks.Columns.Add("#", S(42));
            _lvJanks.Columns.Add("时间戳", S(156));
            _lvJanks.Columns.Add("阶段 / 地图", S(130));
            _lvJanks.Columns.Add("帧号", S(74));
            _lvJanks.Columns.Add("卡顿总长(ms)", S(108));
            _lvJanks.Columns.Add("线程拆解(ms)", S(118));
            _lvJanks.Columns.Add("自动关联疑似元凶", S(360));
            _lvJanks.Columns.Add("类型 / 标签", S(130));
            _pnlJankListWrap.Controls.Add(_lvJanks);
            _splitJank.Panel1.Controls.Add(_pnlJankListWrap);
            _splitJank.Panel1.Controls.Add(_lblJankListTitle);

            _lblHeavyTopTitle = new Label { Text = "非 GC 卡顿元凶 TOP 榜（主线程重任务 + PSO 编译 + 3D 图标捕获 + 流送节流）", ForeColor = Theme.TextPrimary, Font = new Font("Microsoft YaHei UI", 8.7f, FontStyle.Bold), Dock = DockStyle.Top, Height = S(22), TextAlign = ContentAlignment.BottomLeft };
            _pnlHeavyListWrap = new RoundedCardPanel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            _lvHeavyTop = new DarkListView { Font = new Font("Consolas", 8.5f), Dock = DockStyle.Fill };
            _lvHeavyTop.SetDpiRowHeight(_dpiScale);
            _lvHeavyTop.Columns.Add("卡顿模块（中文含义 / 原名）", S(280));
            _lvHeavyTop.Columns.Add("实战次数", S(84));
            _lvHeavyTop.Columns.Add("总次数", S(74));
            _lvHeavyTop.Columns.Add("实战累计(ms)", S(110));
            _lvHeavyTop.Columns.Add("P50(ms)", S(82));
            _lvHeavyTop.Columns.Add("实战峰值(ms)", S(106));
            _lvHeavyTop.Columns.Add("全局峰值(ms)", S(106));
            _lvHeavyTop.Columns.Add("示例资源/来源", S(260));
            _pnlHeavyListWrap.Controls.Add(_lvHeavyTop);
            _splitJank.Panel2.Controls.Add(_pnlHeavyListWrap);
            _splitJank.Panel2.Controls.Add(_lblHeavyTopTitle);

            p.Controls.AddRange(new Control[] { _chkCombatJankOnly, _lblJankBanner, _pnlPeriodicBar, _pnlShaderBar, _splitJank });
        }

        private void BuildTab3Memory()
        {
            var p = _tabPanels[3];
            _lblMemSummary = new Label
            {
                Text = "追踪每次 GC 后的活跃 UObject 数与切换 UI 时的 Lua 虚拟机内存（自动计算 10 分钟线性增长斜率排查泄漏）。",
                ForeColor = Theme.TextSecondary,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Font = new Font("Microsoft YaHei UI", 8.6f)
            };
            _btnSaveMemPng = new FlatButton { Text = "保存内存图 PNG", Font = new Font("Microsoft YaHei UI", 8.2f) };
            _btnSaveMemPng.Click += (s, e) => ExportChartPng("内存走势", path => _chartMem.ExportToPng(path, 1400, 520));

            _splitMem = CreateDarkSplit(S(260), S(140), S(100));
            _chartMem = new MemoryChartControl { Dock = DockStyle.Fill };
            _splitMem.Panel1.Controls.Add(_chartMem);

            _pnlMemListWrap = new RoundedCardPanel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            _lvMemPoints = new DarkListView { Font = new Font("Consolas", 8.5f), Dock = DockStyle.Fill };
            _lvMemPoints.SetDpiRowHeight(_dpiScale);
            _lvMemPoints.Columns.Add("时间戳", S(160));
            _lvMemPoints.Columns.Add("来源", S(120));
            _lvMemPoints.Columns.Add("阶段", S(120));
            _lvMemPoints.Columns.Add("活跃 UObject 数", S(140));
            _lvMemPoints.Columns.Add("Lua 内存 (MB)", S(130));
            _pnlMemListWrap.Controls.Add(_lvMemPoints);
            _splitMem.Panel2.Controls.Add(_pnlMemListWrap);

            p.Controls.AddRange(new Control[] { _lblMemSummary, _btnSaveMemPng, _splitMem });
        }

        private void BuildTab4Hardware()
        {
            var p = _tabPanels[4];
            string[] cats = { "全部", "核心硬件", "线程与GC", "显存与着色器", "画质与PerfGear" };
            for (int i = 0; i < cats.Length; i++)
            {
                string cName = cats[i];
                var btn = new FlatButton
                {
                    Text = cName,
                    Font = new Font("Microsoft YaHei UI", 8.3f, i == 0 ? FontStyle.Bold : FontStyle.Regular),
                    CornerRadius = 12,
                    IsSelected = (i == 0),
                    NormalColor = (i == 0) ? Theme.SoftCyanBg : Theme.BtnNeutral,
                    HoverColor = Theme.SoftCyanBg,
                    BorderColor = (i == 0) ? Theme.AccentCyan : Theme.CardBorder,
                    ForeColor = (i == 0) ? Theme.AccentCyan : Theme.TextSecondary
                };
                btn.Click += (s, e) => SelectHardwareCategory(cName);
                _hwCatBtns[i] = btn;
                p.Controls.Add(btn);
            }

            _txtHwSearch = new TextBox
            {
                BackColor = Theme.CardBg,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 8.6f)
            };
            _txtHwSearch.TextChanged += (s, e) => ApplyHardwareFilter();
            SetCueBanner(_txtHwSearch, "搜索体检项、画质或状态...");
            p.Controls.Add(_txtHwSearch);

            _pnlHwListWrap = new RoundedCardPanel { Padding = new Padding(2) };
            _lvHardware = new DarkListView { Font = new Font("Microsoft YaHei UI", 8.6f), Dock = DockStyle.Fill };
            _lvHardware.SetDpiRowHeight(_dpiScale);
            _lvHardware.Columns.Add("类别", S(124));
            _lvHardware.Columns.Add("体检项目", S(220));
            _lvHardware.Columns.Add("实测值", S(360));
            _lvHardware.Columns.Add("说明 / 状态", S(420));
            _lvHardware.SelectedIndexChanged += (s, e) => UpdateHardwareDetailBar();
            _pnlHwListWrap.Controls.Add(_lvHardware);
            p.Controls.Add(_pnlHwListWrap);

            _pnlHwDetail = new RoundedCardPanel { LeftAccentColor = Theme.AccentCyan };
            _lblHwDetailTitle = new Label { Text = "选中任意体检项可查看完整说明（告别长文本截断）", ForeColor = Theme.AccentCyan, Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold), AutoEllipsis = true };
            _lblHwDetailText = new Label { Text = "提示：支持点击列头排序、顶部快捷分类筛选、关键字搜索，或右键任意行复制内容。", ForeColor = Theme.TextSecondary, Font = new Font("Microsoft YaHei UI", 8.2f), UseMnemonic = false };
            _btnHwCopyItem = new FlatButton { Text = "复制选中项", Font = new Font("Microsoft YaHei UI", 8.1f) };
            _btnHwCopyItem.Click += (s, e) =>
            {
                if (_lvHardware.SelectedItems.Count > 0)
                {
                    var it = _lvHardware.SelectedItems[0];
                    string txt = string.Format("[{0}] {1}: {2} ({3})", it.SubItems[0].Text, it.SubItems[1].Text, it.SubItems[2].Text, it.SubItems[3].Text);
                    try { Clipboard.SetText(txt); _lblStatus.Text = "已复制体检项详情"; } catch { }
                }
            };
            _pnlHwDetail.Controls.AddRange(new Control[] { _lblHwDetailTitle, _lblHwDetailText, _btnHwCopyItem });
            p.Controls.Add(_pnlHwDetail);
        }

        private void BuildTab5AgentHub()
        {
            var p = _tabPanels[5];

            // Top bar inside Tab 5
            _pnlAgentTop = new RoundedCardPanel { LeftAccentColor = Theme.AccentPurple };
            _pillAgentApi = new StatusPillLabel();
            _pillAgentApi.SetStatus("API: 检测中", Theme.AccentCyan);

            _btnAgentModeLocal = new FlatButton
            {
                Text = "本机 AI Agent (直连 API)",
                Font = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Bold),
                CornerRadius = 6
            };
            _btnAgentModeLocal.Click += (s, e) => { _agentUseLocalApi = true; RefreshTab5AgentHub(false); };

            _btnAgentModeWeb = new FlatButton
            {
                Text = "网页端 AI (免 API 完整包)",
                Font = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Bold),
                CornerRadius = 6
            };
            _btnAgentModeWeb.Click += (s, e) => { _agentUseLocalApi = false; RefreshTab5AgentHub(false); };

            _btnAgentCopy = new FlatButton
            {
                Text = "一键复制提示词发给 AI",
                NormalColor = Theme.AccentGreen,
                HoverColor = Theme.AccentGreenHover,
                BorderColor = Color.Transparent,
                HoverBorderColor = Color.Transparent,
                ForeColor = Color.FromArgb(10, 18, 14),
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold)
            };
            _btnAgentCopy.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_txtAgentPrompt.Text))
                {
                    Clipboard.SetText(_txtAgentPrompt.Text);
                    _lblStatus.Text = "已复制 AI Agent 排障提示词到剪贴板！直接粘贴给你的 AI Agent 即可开始协同排障。";
                    _btnAgentCopy.Text = "已复制 ✓";
                    Task.Delay(1500).ContinueWith(_ => { if (!IsDisposed) BeginInvoke((Action)(() => _btnAgentCopy.Text = "一键复制提示词发给 AI")); });
                }
            };

            _btnAgentExport = new FlatButton { Text = "导出 .md", Font = new Font("Microsoft YaHei UI", 8.3f) };
            _btnAgentExport.Click += (s, e) =>
            {
                using (var dlg = new SaveFileDialog
                {
                    Filter = "Markdown 文件 (*.md)|*.md|文本文件 (*.txt)|*.txt",
                    FileName = string.Format("DeltaForce_AI排障提示词_{0}.md", AgentPromptBuilder.GetInfo(_agentScenario).Key)
                })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        System.IO.File.WriteAllText(dlg.FileName, _txtAgentPrompt.Text ?? "", new UTF8Encoding(false));
                        _lblStatus.Text = "已导出 AI 提示词: " + dlg.FileName;
                    }
                }
            };

            _btnAgentReset = new FlatButton { Text = "重新生成", Font = new Font("Microsoft YaHei UI", 8.3f) };
            _btnAgentReset.Click += (s, e) => RefreshTab5AgentHub(false);

            _pnlAgentTop.Controls.AddRange(new Control[] { _pillAgentApi, _btnAgentModeLocal, _btnAgentModeWeb, _btnAgentCopy, _btnAgentExport, _btnAgentReset });
            p.Controls.Add(_pnlAgentTop);

            // Left: 6 scenario cards container
            _pnlAgentScenariosWrap = new RoundedCardPanel { FillColor = Color.FromArgb(14, 19, 28) };
            var allSc = AgentPromptBuilder.AllScenarios;
            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                var scInfo = allSc[i];
                var card = new RoundedCardPanel { Cursor = Cursors.Hand, CornerRadius = 7 };
                var title = new Label { Text = scInfo.Title, ForeColor = Theme.TextPrimary, Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Bold), AutoEllipsis = true, Cursor = Cursors.Hand };
                var sub = new Label { Text = scInfo.Subtitle, ForeColor = Theme.TextSecondary, Font = new Font("Microsoft YaHei UI", 7.7f), UseMnemonic = false, Cursor = Cursors.Hand };
                var badge = new StatusPillLabel();
                badge.SetStatus(scInfo.Tag, Theme.TextSecondary);

                EventHandler onClick = (s, e) =>
                {
                    _agentScenario = scInfo.Scenario;
                    if (_agentScenario == AgentPromptScenario.WebChat) _agentUseLocalApi = false;
                    RefreshTab5AgentHub(false);
                };
                card.Click += onClick;
                title.Click += onClick;
                sub.Click += onClick;
                badge.Click += onClick;

                card.Controls.AddRange(new Control[] { title, badge, sub });
                _agentScenarioCards[i] = card;
                _agentScenarioTitles[i] = title;
                _agentScenarioSubs[i] = sub;
                _agentScenarioBadges[i] = badge;
                _pnlAgentScenariosWrap.Controls.Add(card);
            }
            p.Controls.Add(_pnlAgentScenariosWrap);

            // Right: extra note + full prompt editor
            _pnlAgentEditorWrap = new RoundedCardPanel();
            _lblAgentExtra = new Label
            {
                Text = "补充体感描述（可选，实时写入提示词）：",
                ForeColor = Theme.TextSecondary,
                Font = new Font("Microsoft YaHei UI", 8.2f),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _txtAgentExtraNote = new TextBox
            {
                BackColor = Theme.CardBgAlt,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            _txtAgentExtraNote.TextChanged += (s, e) => RegenerateAgentPromptText();
            SetCueBanner(_txtAgentExtraNote, "例：开局第 3–5 分钟或切背包时偶尔卡 1 秒...");

            _txtAgentPrompt = new TextBox
            {
                Multiline = true,
                ReadOnly = false,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.BgDark,
                ForeColor = Theme.TextPrimary,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                Font = new Font("Consolas", 8.8f)
            };
            UxThemeHelper.ApplyDarkScrollbars(_txtAgentPrompt);
            _pnlAgentEditorWrap.Controls.AddRange(new Control[] { _lblAgentExtra, _txtAgentExtraNote, _txtAgentPrompt });
            p.Controls.Add(_pnlAgentEditorWrap);
        }

        private void SwitchTab(int idx)
        {
            if (idx < 0 || idx >= 6) return;
            _activeTab = idx;
            for (int i = 0; i < 6; i++)
            {
                _tabBtns[i].IsActive = (i == idx);
                _tabBtns[i].Invalidate();
                _tabPanels[i].Visible = (i == idx);
            }
            LayoutTabContents();
            if (idx == 5) RefreshTab5AgentHub(false);
        }

        private void OpenAgentCopilotTab(bool autoSelectRecommended)
        {
            if (autoSelectRecommended)
            {
                _agentScenario = AgentPromptBuilder.RecommendScenario(_currentSession);
                if (_agentScenario != AgentPromptScenario.WebChat)
                    _agentUseLocalApi = (_apiServer != null && _apiServer.IsRunning);
            }
            SwitchTab(5);
            RefreshTab5AgentHub(false);
        }

        private Label MakeCardTitle(string text)
        {
            return new Label { Text = text, ForeColor = Theme.TextSecondary, Font = new Font("Microsoft YaHei UI", 8.1f, FontStyle.Bold), AutoEllipsis = true };
        }

        private Label MakeCardSub(string text)
        {
            return new Label { Text = text, ForeColor = Theme.TextSecondary, Font = new Font("Microsoft YaHei UI", 7.8f), AutoEllipsis = true };
        }

        private RadioButton MakeFilterRadio(string text, bool isChecked)
        {
            return new RadioButton { Text = text, Checked = isChecked, AutoSize = true, ForeColor = Theme.TextPrimary, BackColor = Theme.BgDark, Font = new Font("Microsoft YaHei UI", 8.5f) };
        }

        private void LayoutControls()
        {
            int pad = S(14);
            int gap = S(8);
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int innerW = Math.Max(S(680), w - pad * 2);

            // Row 1: Top bar
            int y = pad;
            int topH = S(30);
            int unclickW = _btnUnclickHud.Visible ? S(72) : 0;
            int aiW = S(96);
            int hudW = S(82);
            int liveW = S(98);
            int openW = S(116);
            int scanW = S(82);
            int rightCluster = scanW + openW + liveW + hudW + aiW + (unclickW > 0 ? unclickW + gap : 0) + gap * 5;
            int cboW = Math.Max(S(160), innerW - rightCluster);

            _cboSource.SetBounds(pad, y + S(1), cboW, S(28));
            int rx = pad + cboW + gap;
            _btnScan.SetBounds(rx, y, scanW, topH); rx += scanW + gap;
            _btnOpen.SetBounds(rx, y, openW, topH); rx += openW + gap;
            _btnLive.SetBounds(rx, y, liveW, topH); rx += liveW + gap;
            _btnHud.SetBounds(rx, y, hudW, topH); rx += hudW + gap;
            _btnGoAgent.SetBounds(rx, y, aiW, topH); rx += aiW + gap;
            if (_btnUnclickHud.Visible) _btnUnclickHud.SetBounds(rx, y, unclickW, topH);

            // Row 2: Session bar
            y += topH + gap;
            int sessH = S(28);
            int cmpW = S(96);
            int pillW = Math.Max(S(88), _pillLogMode.Width);
            int lblSW = S(66);
            _lblSession.SetBounds(pad, y, lblSW, sessH);
            int cboSessW = Math.Max(S(180), innerW - lblSW - pillW - cmpW - gap * 2);
            _cboSessions.SetBounds(pad + lblSW, y + S(1), cboSessW, S(26));
            _pillLogMode.Location = new Point(pad + lblSW + cboSessW + gap, y + (sessH - _pillLogMode.Height) / 2);
            _btnCompare.SetBounds(pad + innerW - cmpW, y, cmpW, sessH);

            // Row 3: 5 Rounded KPI Cards
            y += sessH + gap;
            int kpiH = S(94);
            int cardW = (innerW - gap * 4) / 5;
            for (int i = 0; i < 5; i++)
            {
                int cx = pad + i * (cardW + gap);
                int cw = (i == 4) ? (pad + innerW - cx) : cardW;
                _kpiCards[i].SetBounds(cx, y, cw, kpiH);
            }
            LayoutKpiCard(_kpiCards[0], _lblKpi1Title, _pillKpi1, _lblKpi1Val, _lblKpi1Sub);
            LayoutKpiCard(_kpiCards[1], _lblKpi2Title, _pillKpi2, _lblKpi2Val, _lblKpi2Sub);
            LayoutKpiCard(_kpiCards[2], _lblKpi3Title, _pillKpi3, _lblKpi3Val, _lblKpi3Sub);
            LayoutKpiCard(_kpiCards[3], _lblKpi4Title, _pillKpi4, _lblKpi4Val, _lblKpi4Sub);
            LayoutKpiCard(_kpiCards[4], _lblKpi5Title, _pillKpi5, _lblKpi5Val, _lblKpi5Sub);

            // Row 4: 6 Tab buttons inside track container
            y += kpiH + gap;
            int tabBarH = S(36);
            _pnlTabBar.SetBounds(pad, y, innerW, tabBarH);
            int innerTabW = Math.Max(S(300), innerW - S(6));
            int tabW = innerTabW / 6;
            for (int i = 0; i < 6; i++)
            {
                int tx = S(3) + i * tabW;
                int tw = (i == 5) ? (innerW - S(3) - tx) : tabW;
                _tabBtns[i].SetBounds(tx, S(3), tw, tabBarH - S(6));
            }

            // Tab host fills remaining space above bottom bar
            y += tabBarH + S(7);
            int bottomH = S(32);
            int hostH = Math.Max(S(240), h - y - bottomH - S(16));
            _pnlTabHost.SetBounds(pad, y, innerW, hostH);
            LayoutTabContents();

            // Bottom bar
            int by = h - bottomH - S(10);
            int bx = pad;
            _btnCopyMd.SetBounds(bx, by, S(148), bottomH); bx += S(148) + gap;
            _btnExportCsv.SetBounds(bx, by, S(94), bottomH); bx += S(94) + gap;
            _btnOpenDir.SetBounds(bx, by, S(98), bottomH); bx += S(98) + gap;
            _btnAbout.SetBounds(bx, by, S(104), bottomH); bx += S(104) + gap;
            _btnApi.SetBounds(bx, by, S(114), bottomH); bx += S(114) + gap;
            _btnUpdate.SetBounds(bx, by, S(92), bottomH); bx += S(92) + gap;

            int cancelW = _btnCancel.Visible ? S(60) : 0;
            int progW = _progress.Visible ? S(130) : 0;
            int rightEnd = pad + innerW;
            if (_btnCancel.Visible)
            {
                _btnCancel.SetBounds(rightEnd - cancelW, by + S(2), cancelW, bottomH - S(4));
                rightEnd -= cancelW + gap;
            }
            if (_progress.Visible)
            {
                _progress.SetBounds(rightEnd - progW, by + S(7), progW, bottomH - S(14));
                rightEnd -= progW + gap;
            }
            _lblStatus.SetBounds(bx, by, Math.Max(S(80), rightEnd - bx), bottomH);
        }

        private void LayoutTabContents()
        {
            int w = _pnlTabHost.Width;
            int h = _pnlTabHost.Height;
            int gap = S(7);
            if (w <= 0 || h <= 0) return;

            // Tab 0: GC
            int diagH = _diagExpanded ? Math.Min(S(230), Math.Max(S(155), (int)(h * 0.38))) : S(118);
            _pnlDiag.SetBounds(0, 0, w, diagH);
            int btnToggleW = S(74);
            int btnAiW = S(70);
            int btnCopyW = S(82);
            int btnY = S(7);
            int btnH = S(24);
            int rightX = w - S(10);
            _btnDiagToggle.SetBounds(rightX - btnToggleW, btnY, btnToggleW, btnH); rightX -= btnToggleW + S(6);
            _btnDiagAskAi.SetBounds(rightX - btnAiW, btnY, btnAiW, btnH); rightX -= btnAiW + S(6);
            _btnCopyFlag.SetBounds(rightX - btnCopyW, btnY, btnCopyW, btnH); rightX -= btnCopyW + S(8);

            _pillDiagHealth.Location = new Point(S(12), S(8));
            int titleX = _pillDiagHealth.Right + S(8);
            _lblDiagTitle.SetBounds(titleX, S(9), Math.Max(S(120), rightX - titleX), S(20));
            _lblDiagRec.SetBounds(S(12), S(33), Math.Max(S(180), w - S(24)), S(18));
            _pnlDiagList.SetBounds(S(10), S(54), Math.Max(S(180), w - S(20)), Math.Max(S(40), diagH - S(60)));
            LayoutDiagnosticCardWidths();

            int y0 = diagH + gap;
            int filtH = S(24);
            _rbGame30s.Location = new Point(2, y0 + S(2));
            _rbGameAll.Location = new Point(_rbGame30s.Right + S(12), y0 + S(2));
            _rbAll.Location = new Point(_rbGameAll.Right + S(12), y0 + S(2));
            _btnSaveGcPng.SetBounds(w - S(108), y0, S(108), filtH);

            y0 += filtH + S(6);
            int rem0 = Math.Max(S(160), h - y0);
            _splitGc.SetBounds(0, y0, w, rem0);
            ClampSplitter(_splitGc, 0.54);

            // Tab 1: FPS
            int hdrH = S(26);
            _lblFpsSummary.SetBounds(0, 0, w - S(128), hdrH);
            _btnSaveFpsPng.SetBounds(w - S(120), 0, S(120), hdrH);
            int y1 = hdrH + gap;
            _splitFps.SetBounds(0, y1, w, Math.Max(S(160), h - y1));
            ClampSplitter(_splitFps, 0.58);

            // Tab 2: Jank & Dual Health Cards (Periodic + Shader)
            _chkCombatJankOnly.Location = new Point(2, S(2));
            _lblJankBanner.SetBounds(_chkCombatJankOnly.Right + S(10), 0, Math.Max(S(100), w - _chkCombatJankOnly.Right - S(12)), S(24));
            int y2 = S(27);
            int dualH = S(78);
            int halfW = (w - gap) / 2;
            _pnlPeriodicBar.SetBounds(0, y2, halfW, dualH);
            LayoutHealthCard(_pnlPeriodicBar, _lblPeriodicTitle, _pillPeriodic, _lblPeriodicDetail);
            _pnlShaderBar.SetBounds(halfW + gap, y2, w - halfW - gap, dualH);
            LayoutHealthCard(_pnlShaderBar, _lblShaderTitle, _pillShader, _lblShaderDetail);
            y2 += dualH + S(7);
            _splitJank.SetBounds(0, y2, w, Math.Max(S(160), h - y2));
            ClampSplitter(_splitJank, 0.50);

            // Tab 3: Memory
            _lblMemSummary.SetBounds(0, 0, w - S(128), hdrH);
            _btnSaveMemPng.SetBounds(w - S(120), 0, S(120), hdrH);
            int y3 = hdrH + gap;
            _splitMem.SetBounds(0, y3, w, Math.Max(S(160), h - y3));
            ClampSplitter(_splitMem, 0.58);

            // Tab 4: Hardware & Render
            int hwBarH = S(28);
            int hx = 0;
            int[] catWs = { S(64), S(82), S(82), S(98), S(108) };
            for (int i = 0; i < _hwCatBtns.Length; i++)
            {
                _hwCatBtns[i].SetBounds(hx, 0, catWs[i], hwBarH);
                hx += catWs[i] + S(6);
            }
            int searchW = Math.Min(S(240), Math.Max(S(120), w - hx - S(6)));
            _txtHwSearch.SetBounds(w - searchW, S(2), searchW, S(24));
            int hwDetailH = S(64);
            int hwListY = hwBarH + gap;
            int hwListH = Math.Max(S(120), h - hwListY - hwDetailH - gap);
            _pnlHwListWrap.SetBounds(0, hwListY, w, hwListH);
            _pnlHwDetail.SetBounds(0, hwListY + hwListH + gap, w, hwDetailH);
            int copyHwW = S(86);
            _btnHwCopyItem.SetBounds(_pnlHwDetail.Width - copyHwW - S(10), S(18), copyHwW, S(28));
            int hwTxtW = Math.Max(S(160), _pnlHwDetail.Width - copyHwW - S(30));
            _lblHwDetailTitle.SetBounds(S(14), S(7), hwTxtW, S(19));
            _lblHwDetailText.SetBounds(S(14), S(27), hwTxtW, S(32));

            // Tab 5: AI Agent Hub
            int topBarH = S(42);
            _pnlAgentTop.SetBounds(0, 0, w, topBarH);
            int ax = S(12);
            _pillAgentApi.Location = new Point(ax, (topBarH - _pillAgentApi.Height) / 2);
            ax = _pillAgentApi.Right + S(10);
            int mLocW = S(162);
            int mWebW = S(162);
            _btnAgentModeLocal.SetBounds(ax, S(7), mLocW, S(28)); ax += mLocW + S(6);
            _btnAgentModeWeb.SetBounds(ax, S(7), mWebW, S(28));

            int arx = w - S(10);
            int rstW = S(74);
            int expW = S(76);
            int cpyW = S(158);
            _btnAgentReset.SetBounds(arx - rstW, S(7), rstW, S(28)); arx -= rstW + S(6);
            _btnAgentExport.SetBounds(arx - expW, S(7), expW, S(28)); arx -= expW + S(6);
            _btnAgentCopy.SetBounds(arx - cpyW, S(7), cpyW, S(28));

            int ay = topBarH + gap;
            int aBodyH = Math.Max(S(180), h - ay);
            int leftColW = Math.Min(S(310), Math.Max(S(240), (int)(w * 0.27)));
            _pnlAgentScenariosWrap.SetBounds(0, ay, leftColW, aBodyH);

            int scPad = S(8);
            int scGap = S(6);
            int scCardH = Math.Max(S(50), (aBodyH - scPad * 2 - scGap * 5) / 6);
            for (int i = 0; i < 6; i++)
            {
                int sy = scPad + i * (scCardH + scGap);
                var card = _agentScenarioCards[i];
                card.SetBounds(scPad, sy, leftColW - scPad * 2, scCardH);
                var bdg = _agentScenarioBadges[i];
                bdg.Location = new Point(Math.Max(S(10), card.Width - bdg.Width - S(8)), S(6));
                _agentScenarioTitles[i].SetBounds(S(10), S(7), Math.Max(S(80), bdg.Left - S(14)), S(18));
                _agentScenarioSubs[i].SetBounds(S(10), S(26), Math.Max(S(100), card.Width - S(18)), Math.Max(S(18), card.Height - S(30)));
            }

            int rightColX = leftColW + gap;
            int rightColW = Math.Max(S(260), w - rightColX);
            _pnlAgentEditorWrap.SetBounds(rightColX, ay, rightColW, aBodyH);
            int extraLblW = S(220);
            _lblAgentExtra.SetBounds(S(10), S(8), extraLblW, S(24));
            _txtAgentExtraNote.SetBounds(S(10) + extraLblW, S(8), Math.Max(S(120), rightColW - extraLblW - S(20)), S(24));
            _txtAgentPrompt.SetBounds(S(10), S(38), Math.Max(S(200), rightColW - S(20)), Math.Max(S(100), aBodyH - S(46)));
        }

        private void ClampSplitter(SplitContainer sc, double defaultRatio)
        {
            if (sc == null || sc.Height <= sc.Panel1MinSize + sc.Panel2MinSize + sc.SplitterWidth + 10) return;
            int minD = Math.Max(sc.Panel1MinSize, S(70));
            int maxD = sc.Height - Math.Max(sc.Panel2MinSize, S(70)) - sc.SplitterWidth;
            if (maxD <= minD) return;
            try
            {
                if (sc.Tag == null)
                {
                    int target = (int)Math.Round(sc.Height * defaultRatio);
                    sc.SplitterDistance = Math.Max(minD, Math.Min(maxD, target));
                    sc.Tag = true;
                }
                else if (sc.SplitterDistance < minD || sc.SplitterDistance > maxD)
                {
                    sc.SplitterDistance = Math.Max(minD, Math.Min(maxD, sc.SplitterDistance));
                }
            }
            catch { }
        }

        private void LayoutKpiCard(RoundedCardPanel c, Label title, StatusPillLabel pill, Label val, Label sub)
        {
            int padX = S(11);
            pill.Location = new Point(Math.Max(padX + S(60), c.Width - pill.Width - S(9)), S(8));
            title.SetBounds(padX, S(9), Math.Max(S(60), pill.Left - padX - S(4)), S(18));
            val.SetBounds(padX, S(31), Math.Max(S(60), c.Width - padX * 2), S(28));
            sub.SetBounds(padX, S(60), Math.Max(S(60), c.Width - padX * 2), S(28));
        }

        private void LayoutHealthCard(RoundedCardPanel c, Label title, StatusPillLabel pill, Label detail)
        {
            int padX = S(13);
            pill.Location = new Point(Math.Max(padX + S(60), c.Width - pill.Width - S(10)), S(7));
            title.SetBounds(padX, S(8), Math.Max(S(80), pill.Left - padX - S(6)), S(19));
            detail.SetBounds(padX, S(29), Math.Max(S(100), c.Width - padX - S(10)), Math.Max(S(24), c.Height - S(34)));
        }

        private void LayoutDiagnosticCardWidths()
        {
            if (_pnlDiagList == null) return;
            int cw = Math.Max(S(200), _pnlDiagList.ClientSize.Width - S(6));
            int y = S(2);
            foreach (Control c in _pnlDiagList.Controls)
            {
                c.SetBounds(S(2), y, cw, c.Height);
                if (c.Controls.Count >= 2)
                {
                    var lbl = c.Controls[1] as Label;
                    if (lbl != null)
                    {
                        lbl.Width = Math.Max(S(120), cw - S(22));
                        Size pref = TextRenderer.MeasureText(lbl.Text, lbl.Font, new Size(lbl.Width, int.MaxValue), TextFormatFlags.WordBreak);
                        int hNeeded = Math.Max(S(18), pref.Height + S(4));
                        lbl.Height = hNeeded;
                        c.Height = hNeeded + S(2);
                    }
                }
                y += c.Height + S(3);
            }
        }

        private void OnCopyRecommendedFlagClick(object sender, EventArgs e)
        {
            if (_currentSession == null || _currentSession.Diagnosis == null) return;
            string rec = _currentSession.Diagnosis.RecommendedLaunchFlag ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(rec, @"-corelimit=\d+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string toCopy = m.Success ? m.Value : rec;
            if (!string.IsNullOrEmpty(toCopy))
            {
                try
                {
                    Clipboard.SetText(toCopy);
                    _lblStatus.Text = "已复制推荐启动项: " + toCopy;
                }
                catch { }
            }
        }

        private void RebuildDiagnosticCards()
        {
            if (_pnlDiagList == null) return;
            _pnlDiagList.SuspendLayout();
            _pnlDiagList.Controls.Clear();
            if (_currentSession != null && _currentSession.Diagnosis != null)
            {
                int cw = Math.Max(S(200), _pnlDiagList.ClientSize.Width - S(18));
                int y = S(2);
                foreach (var f in _currentSession.Diagnosis.Findings)
                {
                    Color dotCol = Theme.ColorForHealth(f.Severity);
                    var row = new Panel { BackColor = Theme.CardBg, Location = new Point(S(2), y), Size = new Size(cw, S(22)) };
                    var dot = new Panel { BackColor = dotCol, Size = new Size(S(6), S(6)), Location = new Point(S(3), S(6)) };
                    var lbl = new Label
                    {
                        Text = string.Format("{0}：{1}", f.Title, f.Detail),
                        ForeColor = f.Severity == HealthLevel.Severe ? Color.FromArgb(254, 202, 202) : (f.Severity == HealthLevel.Elevated ? Color.FromArgb(254, 243, 199) : Theme.TextSecondary),
                        Font = new Font("Microsoft YaHei UI", 8.1f),
                        Location = new Point(S(15), S(1)),
                        Width = Math.Max(S(120), cw - S(20)),
                        UseMnemonic = false
                    };
                    Size pref = TextRenderer.MeasureText(lbl.Text, lbl.Font, new Size(lbl.Width, int.MaxValue), TextFormatFlags.WordBreak);
                    lbl.Height = Math.Max(S(18), pref.Height + S(4));
                    row.Height = lbl.Height + S(2);
                    row.Controls.Add(dot);
                    row.Controls.Add(lbl);
                    _pnlDiagList.Controls.Add(row);
                    y += row.Height + S(3);
                }
            }
            _pnlDiagList.ResumeLayout(true);
            LayoutDiagnosticCardWidths();
        }

        private void RunAutoScan()
        {
            RunAutoScanInternal(false);
        }

        private Task<bool> RunAutoScanInternal(bool suppressDialog)
        {
            StopLiveMonitor();
            var dirs = LogDiscovery.AutoDetectLogDirs();
            _cboSource.Items.Clear();
            foreach (var d in dirs) _cboSource.Items.Add(d);

            if (dirs.Count > 0)
            {
                _cboSource.SelectedIndex = 0;
                return StartLoadPathInternal(dirs[0], suppressDialog);
            }
            else
            {
                _lblStatus.Text = "未自动检测到《三角洲行动》日志目录，请点击「打开日志 / 压缩包」或直接拖入文件";
                return Task.FromResult(true);
            }
        }

        private void AddSourcePathToCombo(string path, bool select)
        {
            int idx = -1;
            for (int i = 0; i < _cboSource.Items.Count; i++)
            {
                if (string.Equals(Convert.ToString(_cboSource.Items[i]), path, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) idx = _cboSource.Items.Add(path);
            if (select) _cboSource.SelectedIndex = idx;
        }

        private void StartLoadPathAsync(string path)
        {
            StartLoadPathInternal(path, false);
        }

        private Task<bool> StartLoadPathInternal(string path, bool suppressDialog)
        {
            StopLiveMonitor();
            if (_loadCts != null) _loadCts.Cancel();
            if (_loadTcs != null) _loadTcs.TrySetResult(false);
            _loadCts = new CancellationTokenSource();
            var ct = _loadCts.Token;
            var tcs = new TaskCompletionSource<bool>();
            _loadTcs = tcs;

            SetBusy(true, "正在加载 " + Path.GetFileName(path) + " ...");
            Task.Run(() =>
            {
                try
                {
                    var loaded = GcLogLoader.LoadPath(path, (msg, pct) =>
                    {
                        if (!IsDisposed)
                        {
                            BeginInvoke((Action)(() =>
                            {
                                _lblStatus.Text = msg;
                                _progress.Value = Math.Max(0, Math.Min(100, pct));
                            }));
                        }
                    }, ct);

                    if (!IsDisposed)
                    {
                        BeginInvoke((Action)(() =>
                        {
                            OnLoadFinished(loaded, ct.IsCancellationRequested);
                            tcs.TrySetResult(!ct.IsCancellationRequested);
                        }));
                    }
                    else
                    {
                        tcs.TrySetResult(false);
                    }
                }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                    {
                        BeginInvoke((Action)(() =>
                        {
                            SetBusy(false, "加载失败: " + ex.Message);
                            tcs.TrySetResult(false);
                            if (!suppressDialog)
                            {
                                MessageBox.Show(this, "解析日志时出错：\n" + ex.Message, "解析失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }
                        }));
                    }
                    else
                    {
                        tcs.TrySetResult(false);
                    }
                }
            });
            return tcs.Task;
        }

        private void OnLoadFinished(List<SessionResult> loaded, bool cancelled)
        {
            SetBusy(false, cancelled ? "已取消加载" : string.Format("加载完成：共 {0} 份日志会话（耗时 {1:F2}s）",
                loaded.Count, loaded.Sum(x => x.Meta.ParseElapsedSeconds)));

            _sessions.Clear();
            _sessions.AddRange(loaded);
            _cboSessions.Items.Clear();
            foreach (var s in _sessions) _cboSessions.Items.Add(s.ToString());
            _btnCompare.Enabled = _sessions.Count > 1;

            if (_sessions.Count > 0)
            {
                int bestIdx = 0;
                for (int i = 0; i < _sessions.Count; i++)
                {
                    if (_sessions[i].Game30sStats != null && _sessions[i].Game30sStats.Count >= 3)
                    {
                        bestIdx = i;
                        break;
                    }
                    if (_sessions[i].GameAllStats != null && _sessions[i].GameAllStats.Count > 0 && bestIdx == 0)
                        bestIdx = i;
                }
                _cboSessions.SelectedIndex = bestIdx;
            }
            else
            {
                _currentSession = null;
                _chartGc.SetData(new List<GcEvent>(), null, "未找到有效 Delta Force 日志");
                _lvGcEvents.Items.Clear();
                if (_hudForm != null && !_hudForm.IsDisposed) _hudForm.UpdateData(null, false, false);
            }
        }

        private void DisplaySession(SessionResult s)
        {
            _currentSession = s;
            if (s == null) return;

            var m = s.Meta;
            var st = s.PrimaryInMatchStats;
            var diag = s.Diagnosis;
            var ps = s.PeriodicStutter;
            var sh = s.ShaderStutter;
            var storm = s.AcePbcStorm;

            // Session log mode pill
            if (m.AllLogEnabled)
                _pillLogMode.SetStatus("-alllog 完整日志", Theme.WarnAmber);
            else
                _pillLogMode.SetStatus("标准日志", Theme.AccentGreen);

            // KPI 1: GC P50
            if (st != null)
            {
                Color c1 = Theme.ColorForLatency(st.P50);
                _kpiCards[0].TopAccentColor = c1;
                _lblKpi1Val.Text = string.Format("{0:F2} ms", st.P50);
                _lblKpi1Val.ForeColor = c1;
                _pillKpi1.SetStatus(st.P50 < 15.0 ? "极佳" : (st.P50 < 20.0 ? "良好" : (st.P50 < 28.0 ? "偏高" : "严重")), c1);
                _lblKpi1Sub.Text = string.Format("{0} N={1}\r\nP90:{2:F1} | Max:{3:F1}ms", s.PrimaryStatsScopeTag, st.Count, st.P90, st.Max);
            }
            else
            {
                _kpiCards[0].TopAccentColor = Theme.TextMuted;
                _lblKpi1Val.Text = "-- ms";
                _lblKpi1Val.ForeColor = Theme.TextSecondary;
                _pillKpi1.SetStatus("无实战", Theme.TextSecondary);
                _lblKpi1Sub.Text = string.Format("总 GC {0} 次（仅启动/大厅）", s.GcEvents.Count);
            }

            // KPI 2: Est FPS & Combat Janks / Micro-Stutters
            if (s.GameFpsStats != null)
            {
                Color c2 = s.GameFpsStats.Mean >= 120 ? Theme.AccentGreen : (s.GameFpsStats.Mean >= 60 ? Theme.AccentCyan : Theme.DangerRed);
                _kpiCards[1].TopAccentColor = s.CombatRealJankCount >= 3 ? Theme.WarnAmber : c2;
                _lblKpi2Val.Text = string.Format("~{0:F0} FPS", s.GameFpsStats.Mean);
                _lblKpi2Val.ForeColor = c2;
                _pillKpi2.SetStatus(string.Format("Jank {0}", s.CombatRealJankCount), s.CombatRealJankCount > 0 ? Theme.WarnAmber : Theme.AccentGreen);
                string microPart = s.SteadyFrameSpikeCount > 0 ? string.Format(" | 微卡顿:{0}", s.SteadyNonGcFrameSpikeCount) : "";
                _lblKpi2Sub.Text = string.Format("P10低帧: {0:F0} | P50: {1:F0}\r\n全会话Jank:{2}{3}",
                    s.GameFpsStats.P10Low, s.GameFpsStats.P50, s.JankEvents.Count, microPart);
            }
            else
            {
                _kpiCards[1].TopAccentColor = Theme.TextMuted;
                _lblKpi2Val.Text = "-- FPS";
                _lblKpi2Val.ForeColor = Theme.TextSecondary;
                _pillKpi2.SetStatus(string.Format("Jank {0}", s.CombatRealJankCount), Theme.TextSecondary);
                _lblKpi2Sub.Text = string.Format("无足够实战帧号桶\r\n全会话 Jank: {0} 次", s.JankEvents.Count);
            }

            // KPI 3: CPU & Threads
            string clStr = m.CoreLimit.HasValue
                ? ("CL=" + m.CoreLimit.Value)
                : (m.InvalidFullWidthFlags.Count > 0 ? "⚠全角＝" : "默认无CL");
            string ntStr = m.EffectiveGcThreads.HasValue ? m.EffectiveGcThreads.Value.ToString() : "?";
            bool cpuBad = m.InvalidFullWidthFlags.Count > 0
                || m.AffinityError0057Count > 0
                || (m.EffectiveGcThreads.HasValue && (m.EffectiveGcThreads.Value <= 5 || m.EffectiveGcThreads.Value >= 20));
            Color c3 = cpuBad ? Theme.DangerRed : Theme.AccentCyan;
            _kpiCards[2].TopAccentColor = c3;
            _lblKpi3Val.Text = string.Format("NT={0}", ntStr);
            _lblKpi3Val.ForeColor = c3;
            _pillKpi3.SetStatus(clStr, m.InvalidFullWidthFlags.Count > 0 ? Theme.DangerRed : Theme.AccentCyan);
            _lblKpi3Sub.Text = string.Format("{0}\r\nCores={1} | TaskGraph={2}",
                ReportExporter.ShortCpu(m.CpuBrand),
                m.ReportedCores.HasValue ? m.ReportedCores.Value.ToString() : "?",
                m.TaskGraphTotalThreads.HasValue ? m.TaskGraphTotalThreads.Value.ToString() : "?");

            // KPI 4: Non-GC / Periodic / ACE-PBC Storm / 900MB Pool
            Color c4 = Theme.AccentGreen;
            string p4 = "正常";
            if (ps != null && ps.HasNonGcPeriodicStutter && ps.Patterns.Count > 0)
            {
                c4 = ps.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                p4 = ps.Severity == HealthLevel.Severe ? "高危周期" : "疑似周期";
                _lblKpi4Val.Text = ps.BadgeText;
            }
            else if (storm != null && storm.Detected)
            {
                c4 = storm.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                p4 = "3-5分风暴";
                _lblKpi4Val.Text = storm.BadgeText;
            }
            else if (m.AudioDisconnectCount >= 4)
            {
                c4 = Theme.DangerRed;
                p4 = "外设断连";
                _lblKpi4Val.Text = string.Format("断连 {0} 次", m.AudioDisconnectCount);
            }
            else if (m.HasTextureStreamingPoolMismatch)
            {
                c4 = Theme.WarnAmber;
                p4 = "900MB池满";
                _lblKpi4Val.Text = string.Format("流送池 {0}MB", m.EffectiveStreamingPoolMb.Value);
            }
            else if (m.HasLowTexture80MbTrap)
            {
                c4 = Theme.WarnAmber;
                p4 = "纹理池过窄";
                _lblKpi4Val.Text = string.Format("纹理低→池{0}MB", m.EffectiveStreamingPoolMb.Value);
            }
            else if (s.HeavyTaskSummaries.Count > 0)
            {
                var top = s.HeavyTaskSummaries[0];
                double pk = top.GameMaxMs > 0 ? top.GameMaxMs : top.MaxMs;
                c4 = pk >= 100 ? Theme.DangerRed : (pk >= 35 ? Theme.WarnAmber : Theme.TextPrimary);
                p4 = pk >= 35 ? "重任务" : "正常";
                _lblKpi4Val.Text = string.Format("{0} {1:F0}ms", ShortTaskKey(TaskLocalizer.TranslateTask(top.TaskKey)), pk);
            }
            else
            {
                _lblKpi4Val.Text = "无周期/外阻";
            }
            _kpiCards[3].TopAccentColor = c4;
            _lblKpi4Val.ForeColor = c4;
            _pillKpi4.SetStatus(p4, c4);
            string k4Line2 = (ps != null && ps.HasNonGcPeriodicStutter)
                ? string.Format("PureWait:{0}({1:F1}/分) 外阻:{2}", ps.PureWaitCount, ps.PureWaitPerMin, ps.ExternalWaitJankCount)
                : string.Format("流送池:{0} | UObj:{1}",
                    m.EffectiveStreamingPoolMb.HasValue ? (m.EffectiveStreamingPoolMb.Value + "MB") : "-",
                    s.PeakUObjectCount.HasValue ? (s.PeakUObjectCount.Value / 10000.0).ToString("F1") + "万" : "-");
            _lblKpi4Sub.Text = string.Format("纹理:{0} | Lua:{1}\r\n{2}",
                string.IsNullOrEmpty(m.EffectiveTextureQualityLabel) ? "-" : m.EffectiveTextureQualityLabel,
                s.PeakLuaMemoryMb.HasValue ? s.PeakLuaMemoryMb.Value.ToString("F0") + "MB" : "-",
                k4Line2);

            // KPI 5: Dedicated Shader (PSO) & Re-Prewarm Card
            if (sh != null && sh.IsCacheIncomplete)
            {
                Color c5 = sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                _kpiCards[4].TopAccentColor = c5;
                _lblKpi5Val.Text = (sh.OverallProgressPct.HasValue && sh.OverallProgressPct.Value < 80)
                    ? string.Format("预热仅 {0}%", sh.OverallProgressPct.Value)
                    : "缓存已失效";
                _lblKpi5Val.ForeColor = c5;
                _pillKpi5.SetStatus("建议重预热", c5);
                string loadStr = (sh.MapLoadPsoPrecompileSec.HasValue && sh.MapLoadPsoPrecompileSec.Value >= 30.0)
                    ? string.Format("进图预编:{0:F1}s", sh.MapLoadPsoPrecompileSec.Value)
                    : (sh.DxCacheSizeKb.HasValue ? string.Format("DXCache:{0:F1}MB", sh.DxCacheSizeKb.Value / 1024.0) : "官方表未预热完");
                string line2 = sh.IsAllLogAvailable
                    ? string.Format("表外新PSO:{0} | 尖峰:{1}次", sh.SteadyNewPsoCount, sh.PsoSpikeCount)
                    : "标准日志已实证缓存残缺";
                _lblKpi5Sub.Text = loadStr + "\r\n" + line2;
            }
            else if (sh != null && sh.IsAllLogAvailable)
            {
                Color c5 = sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm
                    ? (sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber)
                    : (sh.Verdict == ShaderPrewarmVerdict.ObserveNextMatch ? Theme.AccentCyan : Theme.AccentGreen);
                string p5 = sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm
                    ? "建议重预热"
                    : (sh.Verdict == ShaderPrewarmVerdict.ObserveNextMatch ? "观察下局" : "免重预热");
                _kpiCards[4].TopAccentColor = c5;
                _lblKpi5Val.Text = string.Format("{0:F1}% ({1}次)", sh.SpikeMsShareOfAllPct, sh.PsoSpikeCount);
                _lblKpi5Val.ForeColor = c5;
                _pillKpi5.SetStatus(p5, c5);
                string progStr = sh.OverallProgressPct.HasValue ? string.Format("预热:{0}% | ", sh.OverallProgressPct.Value) : "";
                _lblKpi5Sub.Text = string.Format("{0}稳态新PSO:{1}\r\n累计:{2:F0}ms | 峰:{3:F0}ms",
                    progStr, sh.SteadyNewPsoCount, sh.PsoSpikeTotalMs, sh.PsoSpikeMaxMs);
            }
            else if (sh != null && sh.OverallProgressPct.HasValue && sh.OverallProgressPct.Value >= 80)
            {
                bool isFull = sh.OverallProgressPct.Value >= 100;
                _kpiCards[4].TopAccentColor = Theme.AccentGreen;
                _lblKpi5Val.Text = string.Format("预热 {0}%", sh.OverallProgressPct.Value);
                _lblKpi5Val.ForeColor = Theme.AccentGreen;
                _pillKpi5.SetStatus(isFull ? "标准日志" : "接近完成", Theme.AccentCyan);
                _lblKpi5Sub.Text = isFull
                    ? "官方预编译表已完成 100%\r\n表外PSO明细需加 -alllog"
                    : "仅剩后台收尾，不影响游玩\r\n表外PSO明细需加 -alllog";
            }
            else
            {
                _kpiCards[4].TopAccentColor = Theme.TextMuted;
                _lblKpi5Val.Text = "需 -alllog";
                _lblKpi5Val.ForeColor = Theme.TextSecondary;
                _pillKpi5.SetStatus("标准日志", Theme.TextSecondary);
                _lblKpi5Sub.Text = "标准日志不含运行时 PSO\r\n加 -alllog 打1局可量化占比";
            }

            LayoutKpiCard(_kpiCards[0], _lblKpi1Title, _pillKpi1, _lblKpi1Val, _lblKpi1Sub);
            LayoutKpiCard(_kpiCards[1], _lblKpi2Title, _pillKpi2, _lblKpi2Val, _lblKpi2Sub);
            LayoutKpiCard(_kpiCards[2], _lblKpi3Title, _pillKpi3, _lblKpi3Val, _lblKpi3Sub);
            LayoutKpiCard(_kpiCards[3], _lblKpi4Title, _pillKpi4, _lblKpi4Val, _lblKpi4Sub);
            LayoutKpiCard(_kpiCards[4], _lblKpi5Title, _pillKpi5, _lblKpi5Val, _lblKpi5Sub);

            // Update tab badges cleanly
            int totalCombatAlert = s.CombatRealJankCount + s.SteadyNonGcFrameSpikeCount;
            bool hasPer = (ps != null && ps.HasNonGcPeriodicStutter) || (storm != null && storm.Detected);
            bool hasShaderRed = sh != null && sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm;
            _tabBtns[2].BadgeText = hasPer ? "⚠周期" : (hasShaderRed ? "PSO" : (totalCombatAlert > 0 ? totalCombatAlert.ToString() : ""));
            _tabBtns[2].BadgeColor = (hasPer || hasShaderRed) ? Theme.DangerRed : Theme.WarnAmber;
            _tabBtns[2].Invalidate();

            var recScenario = AgentPromptBuilder.RecommendScenario(s);
            _tabBtns[5].BadgeText = AgentPromptBuilder.GetInfo(recScenario).Tag;
            _tabBtns[5].BadgeColor = Theme.AccentPurple;
            _tabBtns[5].Invalidate();

            // Diagnostic panel (Tab 0)
            if (diag != null)
            {
                Color hc = Theme.ColorForHealth(diag.OverallHealth);
                _pnlDiag.LeftAccentColor = hc;
                _pillDiagHealth.SetStatus(diag.HealthBadgeText, hc);
                _lblDiagTitle.Text = diag.Headline;
                _lblDiagRec.Text = "推荐启动项：" + diag.RecommendedLaunchFlag;
                RebuildDiagnosticCards();
            }

            LayoutControls();
            RefreshTab0Gc();
            RefreshTab1Fps();
            RefreshTab2JankAndCulprits();
            RefreshTab3Memory();
            RefreshTab4Hardware();
            RefreshTab5AgentHub(true);

            if (_hudForm != null && !_hudForm.IsDisposed)
                _hudForm.UpdateData(_currentSession, _liveTailer != null && _liveTailer.IsRunning, LogDiscovery.IsGameRunning());
        }

        private void RefreshTab0Gc()
        {
            if (_currentSession == null) return;
            var filtered = _currentSession.GetFilteredEvents(_viewFilter);
            GcStats chartStats;
            string chartTitle;
            if (_viewFilter == GcViewFilter.GamePeriodic30s)
            {
                chartStats = _currentSession.Game30sStats;
                chartTitle = string.Format("{0} — 实战 30 秒周期 GC 延迟时间线 (N={1})", _currentSession.DisplayName, filtered.Count);
            }
            else if (_viewFilter == GcViewFilter.GameAll)
            {
                chartStats = _currentSession.GameAllStats;
                chartTitle = string.Format("{0} — 全部实战 GC 延迟时间线 (N={1})", _currentSession.DisplayName, filtered.Count);
            }
            else
            {
                chartStats = GcStats.Compute(filtered.Select(x => x.TotalMs));
                chartTitle = string.Format("{0} — 全会话 GC 事件时间线 (N={1})", _currentSession.DisplayName, filtered.Count);
            }

            _chartGc.SetData(filtered, chartStats, chartTitle);

            _lvGcEvents.BeginUpdate();
            _lvGcEvents.Items.Clear();
            bool reverse = (_liveTailer != null && _liveTailer.IsRunning);
            var listToRender = reverse ? filtered.AsEnumerable().Reverse().ToList() : filtered;
            foreach (var ev in listToRender)
            {
                var item = new ListViewItem(ev.Index.ToString()) { UseItemStyleForSubItems = false };
                item.SubItems.Add(ev.TimestampText ?? "");
                item.SubItems.Add(ev.DisplayStage);
                item.SubItems.Add(ev.DeltaSeconds.HasValue ? ev.DeltaSeconds.Value.ToString("F2") : "-");
                var totSub = item.SubItems.Add(ev.TotalMs.ToString("F2"));
                totSub.ForeColor = Theme.ColorForLatency(ev.TotalMs);
                item.SubItems.Add(ev.MarkMs.HasValue ? ev.MarkMs.Value.ToString("F2") : "-");
                item.SubItems.Add(ev.ReachOnlyMs.HasValue ? ev.ReachOnlyMs.Value.ToString("F2") : "-");
                item.SubItems.Add(ev.GatherMs.HasValue ? ev.GatherMs.Value.ToString("F2") : "-");
                item.SubItems.Add(ev.AliveObjects.HasValue ? ev.AliveObjects.Value.ToString("N0") : "-");
                var noteSub = item.SubItems.Add(ev.Note);
                if (ev.IsForcedTrimMemory) noteSub.ForeColor = Color.FromArgb(192, 132, 252);
                _lvGcEvents.Items.Add(item);
            }
            _lvGcEvents.EndUpdate();
        }

        private void RefreshTab1Fps()
        {
            if (_currentSession == null) return;
            var pts = _currentSession.FpsPoints.Where(p => p.Category == StageCategory.Game).ToList();
            var st = _currentSession.GameFpsStats;
            if (st != null)
            {
                _lblFpsSummary.Text = string.Format("估算实战均值: {0:F1} FPS | 中位数 P50: {1:F1} | P10 低帧: {2:F1} | 范围: {3:F1}–{4:F1} FPS | 覆盖 {5:F0}s（{6} 桶，基于 ΔFrame/ΔTime 反算）",
                    st.Mean, st.P50, st.P10Low, st.Min, st.Max, st.TotalTrackedSeconds, st.BucketCount);
                _lblFpsSummary.ForeColor = Theme.TextPrimary;
            }
            else
            {
                _lblFpsSummary.Text = "未捕获到足够连续的实战帧号采样窗口（仅大厅或日志过短）。";
                _lblFpsSummary.ForeColor = Theme.TextSecondary;
            }

            _chartFps.SetData(pts, st, string.Format("{0} — 局内估算 FPS 时间线（2s 桶，N={1}）", _currentSession.DisplayName, pts.Count));

            _lvFpsBuckets.BeginUpdate();
            _lvFpsBuckets.Items.Clear();
            int start = Math.Max(0, pts.Count - 400);
            for (int i = pts.Count - 1; i >= start; i--)
            {
                var p = pts[i];
                var item = new ListViewItem((i + 1).ToString()) { UseItemStyleForSubItems = false };
                item.SubItems.Add(p.Timestamp.ToString("HH:mm:ss"));
                item.SubItems.Add(p.MapLabel);
                var fpsSub = item.SubItems.Add(p.Fps.ToString("F1"));
                fpsSub.ForeColor = p.Fps >= 120 ? Theme.AccentGreen : (p.Fps >= 60 ? Theme.AccentCyan : Theme.DangerRed);
                item.SubItems.Add(p.Frames.ToString());
                item.SubItems.Add(p.WindowSeconds.ToString("F2"));
                _lvFpsBuckets.Items.Add(item);
            }
            _lvFpsBuckets.EndUpdate();
        }

        private void RefreshTab2JankAndCulprits()
        {
            if (_currentSession == null) return;
            var s = _currentSession;
            var m = s.Meta;

            // Left Health Card: Periodic Stutter / ACE-PBC 3-5 min Storm
            var ps = s.PeriodicStutter;
            var storm = s.AcePbcStorm;
            if (ps != null && ps.HasNonGcPeriodicStutter && ps.Patterns.Count > 0)
            {
                var top = ps.Patterns[0];
                Color col = ps.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                _pnlPeriodicBar.LeftAccentColor = col;
                _pillPeriodic.SetStatus(ps.Severity == HealthLevel.Severe ? "高危周期" : "疑似周期", col);
                _lblPeriodicTitle.ForeColor = col;
                _lblPeriodicTitle.Text = string.Format("⚠ {0}", top.NameCn);
                _lblPeriodicDetail.ForeColor = Theme.TextPrimary;
                _lblPeriodicDetail.Text = string.Format("{0} — {1}", top.Summary, top.Suggestion);
            }
            else if (storm != null && storm.Detected)
            {
                Color col = storm.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                _pnlPeriodicBar.LeftAccentColor = col;
                _pillPeriodic.SetStatus("3-5分风暴", col);
                _lblPeriodicTitle.ForeColor = col;
                _lblPeriodicTitle.Text = "⚠ " + storm.BadgeText;
                _lblPeriodicDetail.ForeColor = Theme.TextPrimary;
                _lblPeriodicDetail.Text = storm.Summary + " 建议进大厅静置 4–5 分钟或先打一局热身，切勿修改反作弊进程。";
            }
            else if (ps != null && ps.Severity == HealthLevel.Excellent)
            {
                _pnlPeriodicBar.LeftAccentColor = Theme.AccentGreen;
                _pillPeriodic.SetStatus("周期正常", Theme.AccentGreen);
                _lblPeriodicTitle.ForeColor = Theme.AccentGreen;
                _lblPeriodicTitle.Text = string.Format("✓ 非 GC 周期体检正常 (PureWait {0}次 / {1:F1}/分)", ps.PureWaitCount, ps.PureWaitPerMin);
                _lblPeriodicDetail.ForeColor = Theme.TextSecondary;
                _lblPeriodicDetail.Text = string.Format("已扫描 {0:N0} 稳态连续帧（{1:F1} 分钟），外部阻塞 Jank {2} 次，未检出游戏加加 481s 掉帧、周期谐波或 3-5 分钟风暴。",
                    ps.GameDf1TotalCount, ps.TrackedGameMinutes, ps.ExternalWaitJankCount);
            }
            else
            {
                _pnlPeriodicBar.LeftAccentColor = Theme.TextMuted;
                _pillPeriodic.SetStatus("样本不足", Theme.TextSecondary);
                _lblPeriodicTitle.ForeColor = Theme.TextSecondary;
                _lblPeriodicTitle.Text = "非 GC 周期性卡顿 / 3-5分钟风暴体检";
                _lblPeriodicDetail.ForeColor = Theme.TextSecondary;
                _lblPeriodicDetail.Text = "请载入包含至少 1–2 分钟实战对局的日志（标准日志与 -alllog 均支持）。";
            }
            LayoutHealthCard(_pnlPeriodicBar, _lblPeriodicTitle, _pillPeriodic, _lblPeriodicDetail);

            // Right Health Card: Dedicated Shader PSO & Re-Prewarm Verdict
            var sh = s.ShaderStutter;
            if (sh != null && sh.IsCacheIncomplete)
            {
                Color col = sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                _pnlShaderBar.LeftAccentColor = col;
                _pillShader.SetStatus("预热残缺", col);
                _lblShaderTitle.ForeColor = col;
                string mapLoadPart = (sh.MapLoadPsoPrecompileSec.HasValue && sh.MapLoadPsoPrecompileSec.Value >= 2.0)
                    ? string.Format(" | 进图预编译 {0:F1}s", sh.MapLoadPsoPrecompileSec.Value) : "";
                _lblShaderTitle.Text = (sh.OverallProgressPct.HasValue && sh.OverallProgressPct.Value < 100)
                    ? string.Format("⚠ 着色器预热残缺：总进度仅 {0}%{1}", sh.OverallProgressPct.Value, mapLoadPart)
                    : ("⚠ 检测到引擎上报着色器缓存失效" + mapLoadPart);
                _lblShaderDetail.ForeColor = Theme.TextPrimary;
                _lblShaderDetail.Text = sh.VerdictReason + " " + sh.ActionSuggestion;
            }
            else if (sh != null && sh.IsAllLogAvailable)
            {
                Color col = sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm
                    ? (sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber)
                    : (sh.Verdict == ShaderPrewarmVerdict.ObserveNextMatch ? Theme.AccentCyan : Theme.AccentGreen);
                string pTxt = sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm
                    ? "建议重预热"
                    : (sh.Verdict == ShaderPrewarmVerdict.ObserveNextMatch ? "观察下局" : "免重预热");
                _pnlShaderBar.LeftAccentColor = col;
                _pillShader.SetStatus(pTxt, col);
                _lblShaderTitle.ForeColor = col;
                _lblShaderTitle.Text = string.Format("着色器占比 {0:F1}% ({1}次 / 累计{2:F0}ms / 稳态PSO {3})",
                    sh.SpikeMsShareOfAllPct, sh.PsoSpikeCount, sh.PsoSpikeTotalMs, sh.SteadyNewPsoCount);
                _lblShaderDetail.ForeColor = Theme.TextSecondary;
                _lblShaderDetail.Text = sh.VerdictReason + " " + sh.ActionSuggestion;
            }
            else if (sh != null && sh.OverallProgressPct.HasValue && sh.OverallProgressPct.Value >= 100)
            {
                _pnlShaderBar.LeftAccentColor = Theme.AccentGreen;
                _pillShader.SetStatus("预热100%", Theme.AccentGreen);
                _lblShaderTitle.ForeColor = Theme.AccentGreen;
                _lblShaderTitle.Text = "✓ 着色器官方表预热进度 100%（表外新 PSO 需 -alllog）";
                _lblShaderDetail.ForeColor = Theme.TextSecondary;
                _lblShaderDetail.Text = sh.VerdictReason + " " + sh.ActionSuggestion;
            }
            else
            {
                _pnlShaderBar.LeftAccentColor = Theme.TextMuted;
                _pillShader.SetStatus("需 -alllog", Theme.TextSecondary);
                _lblShaderTitle.ForeColor = Theme.TextSecondary;
                _lblShaderTitle.Text = "着色器 (PSO) 卡顿占比：标准日志未记录";
                _lblShaderDetail.ForeColor = Theme.TextSecondary;
                _lblShaderDetail.Text = "标准日志不输出运行时 PSO 编译事件；如需精准核算着色器卡顿占比与重预热界限，请临时加 -alllog -LOCALLOGTIMES 打 1 局。";
            }
            LayoutHealthCard(_pnlShaderBar, _lblShaderTitle, _pillShader, _lblShaderDetail);

            if (m.AudioDisconnectCount > 0)
            {
                _lblJankBanner.Text = string.Format("⚠ 外设断连 {0} 次 / 重连 {1} 次（高危规律卡顿源）", m.AudioDisconnectCount, m.AudioReconnectCount);
                _lblJankBanner.ForeColor = Theme.DangerRed;
            }
            else
            {
                string poolWarn = m.HasTextureStreamingPoolMismatch
                    ? string.Format(" | ⚠900MB流送池上限(纹理:{0})", m.EffectiveTextureQualityLabel)
                    : (m.EffectiveStreamingPoolMb.HasValue ? string.Format(" | 流送池:{0}MB", m.EffectiveStreamingPoolMb.Value) : "");
                _lblJankBanner.Text = string.Format("实战Jank: {0} | 逐帧微卡顿>=25ms: {1} (非GC {2}){3}",
                    s.CombatRealJankCount, s.SteadyFrameSpikeCount, s.SteadyNonGcFrameSpikeCount, poolWarn);
                bool shaderAlert = sh != null && sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm;
                _lblJankBanner.ForeColor = shaderAlert && sh.Severity == HealthLevel.Severe
                    ? Theme.DangerRed
                    : ((s.CombatRealJankCount > 0 || s.SteadyNonGcFrameSpikeCount >= 5 || m.HasTextureStreamingPoolMismatch || shaderAlert)
                        ? Theme.WarnAmber : Theme.AccentGreen);
            }

            bool combatOnly = _chkCombatJankOnly.Checked;
            var janks = combatOnly
                ? s.JankEvents.Where(j => j.IsCombatRealJank).ToList()
                : s.JankEvents;
            var spikes = combatOnly
                ? s.FrameSpikes.Where(f => !f.IsStartupWarmup).ToList()
                : s.FrameSpikes;

            _lvJanks.BeginUpdate();
            _lvJanks.Items.Clear();
            int rowIdx = 1;
            foreach (var j in janks)
            {
                var item = new ListViewItem((rowIdx++).ToString()) { UseItemStyleForSubItems = false };
                item.SubItems.Add(j.TimestampText);
                item.SubItems.Add(j.DisplayStage);
                item.SubItems.Add(j.GFrameNumber.ToString());
                var dSub = item.SubItems.Add(j.JankDurationMs.ToString("F1"));
                dSub.ForeColor = j.JankDurationMs >= 200 ? Theme.DangerRed : Theme.WarnAmber;
                item.SubItems.Add(j.MaxThreadMs.ToString("F1"));
                var cSub = item.SubItems.Add(j.CorrelatedCulprit ?? "");
                if (j.CorrelatedCulprit != null && j.CorrelatedCulprit.IndexOf("外设断连") >= 0) cSub.ForeColor = Theme.DangerRed;
                else cSub.ForeColor = Theme.AccentCyan;
                string tagStr = j.IsBackgroundLowFps
                    ? "[切屏5FPS]"
                    : (!string.IsNullOrEmpty(j.ExcludeTag)
                        ? ("排除:" + TaskLocalizer.TranslateExcludeTag(j.ExcludeTag))
                        : (j.IsExternalWaitJank ? "[外部阻塞Jank]" : "[大卡顿 Jank]"));
                var tSub = item.SubItems.Add(tagStr);
                if (j.IsExternalWaitJank) tSub.ForeColor = Theme.DangerRed;
                else if (j.IsBackgroundLowFps) tSub.ForeColor = Theme.TextSecondary;
                _lvJanks.Items.Add(item);
            }
            foreach (var fs in spikes)
            {
                var item = new ListViewItem((rowIdx++).ToString()) { UseItemStyleForSubItems = false };
                item.SubItems.Add(fs.TimestampText);
                item.SubItems.Add(fs.DisplayStage);
                item.SubItems.Add(fs.Frame.ToString());
                var dSub = item.SubItems.Add(fs.WallMs.ToString("F1"));
                dSub.ForeColor = fs.WallMs >= 50 ? Theme.DangerRed : (fs.WallMs >= 30 ? Theme.WarnAmber : Theme.AccentCyan);
                item.SubItems.Add(string.Format("GT:{0:F0} / W:{1:F0}", fs.GameThreadMs, fs.WaitMs));
                var cSub = item.SubItems.Add(fs.CulpritSummary ?? "");
                if (string.Equals(fs.CulpritKey, "PsoCompileSpike", StringComparison.Ordinal)) cSub.ForeColor = Theme.WarnAmber;
                else if (string.Equals(fs.CulpritKey, "UiCaptureSpike", StringComparison.Ordinal)) cSub.ForeColor = Theme.AccentCyan;
                else if (string.Equals(fs.CulpritKey, "GcFrameSpike", StringComparison.Ordinal)) cSub.ForeColor = Theme.TextSecondary;
                else cSub.ForeColor = Theme.AccentCyan;
                item.SubItems.Add(fs.IsStartupWarmup ? "[开局热身帧]" : "[逐帧微卡顿]");
                _lvJanks.Items.Add(item);
            }
            _lvJanks.EndUpdate();

            _lvHeavyTop.BeginUpdate();
            _lvHeavyTop.Items.Clear();
            foreach (var ht in s.HeavyTaskSummaries)
            {
                var item = new ListViewItem(TaskLocalizer.TranslateTaskWithRaw(ht.TaskKey)) { UseItemStyleForSubItems = false };
                item.SubItems.Add(ht.GameCount.ToString());
                item.SubItems.Add(ht.TotalCount.ToString());
                item.SubItems.Add(ht.GameTotalMs.ToString("F1"));
                item.SubItems.Add(ht.P50Ms.ToString("F1"));
                var gMaxSub = item.SubItems.Add(ht.GameCount > 0 ? ht.GameMaxMs.ToString("F1") : "-");
                if (ht.GameMaxMs >= 100) gMaxSub.ForeColor = Theme.DangerRed;
                else if (ht.GameMaxMs >= 30) gMaxSub.ForeColor = Theme.WarnAmber;
                item.SubItems.Add(ht.MaxMs.ToString("F1"));
                item.SubItems.Add(ht.SamplePath);
                _lvHeavyTop.Items.Add(item);
            }
            _lvHeavyTop.EndUpdate();
        }

        private void RefreshTab3Memory()
        {
            if (_currentSession == null) return;
            var s = _currentSession;
            string uoSlope = s.UObjectSlopePer10Min.HasValue ? string.Format("{0:+#,##0;-#,##0;0}/10分", (int)s.UObjectSlopePer10Min.Value) : "时长<5分";
            string luaSlope = s.LuaMemSlopePer10Min.HasValue ? string.Format("{0:+0.0;-0.0;0.0}MB/10分", s.LuaMemSlopePer10Min.Value) : "时长<5分";
            string streamStr = s.Meta.AllLogEnabled
                ? string.Format(" | ResStreaming: {0:N0} | RT新建: {1:N0}", s.Meta.ResStreamingCount, s.Meta.RenderTargetCreateNewCount)
                : "";
            _lblMemSummary.Text = string.Format("UObject 峰: {0} ({1}) | Lua 内存峰: {2} ({3}) | OnTrimMemory: {4} 次{5}",
                s.PeakUObjectCount.HasValue ? s.PeakUObjectCount.Value.ToString("N0") : "-", uoSlope,
                s.PeakLuaMemoryMb.HasValue ? s.PeakLuaMemoryMb.Value.ToString("F1") + "MB" : "-", luaSlope,
                s.Meta.TrimMemoryCount, streamStr);

            _chartMem.SetData(s.MemoryPoints, string.Format("{0} — UObject 与 Lua 内存走势 (采样点 N={1})", s.DisplayName, s.MemoryPoints.Count));

            _lvMemPoints.BeginUpdate();
            _lvMemPoints.Items.Clear();
            var pts = s.MemoryPoints;
            int start = Math.Max(0, pts.Count - 300);
            for (int i = pts.Count - 1; i >= start; i--)
            {
                var mp = pts[i];
                var item = new ListViewItem(mp.TimestampText) { UseItemStyleForSubItems = false };
                item.SubItems.Add(mp.Source);
                item.SubItems.Add(StageHelper.FormatStage(mp.Category, null, null));
                var uSub = item.SubItems.Add(mp.UObjectCount.HasValue ? mp.UObjectCount.Value.ToString("N0") : "-");
                uSub.ForeColor = Theme.AccentCyan;
                var lSub = item.SubItems.Add(mp.LuaMemoryMb.HasValue ? mp.LuaMemoryMb.Value.ToString("F2") : "-");
                if (mp.LuaMemoryMb.HasValue) lSub.ForeColor = Theme.WarnAmber;
                _lvMemPoints.Items.Add(item);
            }
            _lvMemPoints.EndUpdate();
        }

        private void RefreshTab4Hardware()
        {
            if (_currentSession == null) return;
            var s = _currentSession;
            var m = s.Meta;

            _allHwRows.Clear();
            Action<string, string, string, string, Color> addRow = (cat, key, val, note, col) =>
            {
                _allHwRows.Add(Tuple.Create(cat, key, string.IsNullOrEmpty(val) ? "-" : val, note ?? "", col));
            };

            addRow("硬件基础", "CPU 型号", m.CpuBrand,
                "主机名: " + (m.Computer ?? "-")
                + (DiagnosticsEngine.IsLikelyIntelHybridCpu(m.CpuBrand) ? "（Intel 大小核混合架构）" : (DiagnosticsEngine.IsLikelyAmdDualCcd(m.CpuBrand) ? "（AMD 双 CCD 架构）" : "")),
                Theme.TextPrimary);
            if (!string.IsNullOrEmpty(m.OsVersion))
            {
                addRow("硬件基础", "Windows 系统版本", "Windows " + m.OsVersion, "Streamline 底层识别 OS Build", Theme.TextPrimary);
            }
            addRow("硬件基础", "物理内存", m.PhysicalMemory, "OnTrimMemory 触发 " + m.TrimMemoryCount + " 次", Theme.TextPrimary);
            addRow("硬件基础", "真实显卡 (OS)", m.RealGpu, m.DedicatedVramMb.HasValue ? ("专用显存: " + m.DedicatedVramMb.Value + " MB") : "", Theme.TextPrimary);
            addRow("硬件基础", "D3D12 识别显卡", m.D3D12Adapter,
                m.IsGpuSpoofed ? "D3D12 RHI 识别型号" : "与真实显卡一致",
                Theme.TextPrimary);
            if (!string.IsNullOrEmpty(m.GpuDriverVersion))
            {
                bool isNv621 = m.GpuDriverVersion.IndexOf("621.", StringComparison.OrdinalIgnoreCase) >= 0;
                addRow("硬件基础", "显卡驱动版本", m.GpuDriverVersion,
                    isNv621 ? "检测到 NVIDIA 621.x 分支驱动：如遇黑屏/闪屏，优先排查驱动层 DLSS 强制覆盖(如 K 模型)或着色器缓存损坏，并非必现故障" : "D3D12 RHI 报告版本",
                    isNv621 ? Theme.AccentCyan : Theme.TextPrimary);
            }

            string clVal = m.CoreLimit.HasValue
                ? ("-corelimit=" + m.CoreLimit.Value)
                : (m.InvalidFullWidthFlags.Count > 0 ? ("⚠ 无效全角参数: " + string.Join(", ", m.InvalidFullWidthFlags)) : "未设置");
            string clNote = m.InvalidFullWidthFlags.Count > 0
                ? "危险：使用了中文全角“＝”（U+FF1D），UE4 已完全忽略！请改用英文半角“=”"
                : (m.PhysicalCoreLimit.HasValue ? ("-physicalcorelimit=" + m.PhysicalCoreLimit.Value) : "");
            addRow("线程与GC", "启动项 -corelimit", clVal, clNote,
                m.InvalidFullWidthFlags.Count > 0 ? Theme.DangerRed : Theme.AccentCyan);
            addRow("线程与GC", "UE4 Cores / TaskGraph", string.Format("Cores={0} | TaskGraph总线程={1}", m.ReportedCores, m.TaskGraphTotalThreads),
                "5 个命名主线程 + 3 组工作线程", Theme.TextPrimary);

            bool ntHealthy = m.EffectiveGcThreads.HasValue && (
                (m.EffectiveGcThreads.Value >= 10 && m.EffectiveGcThreads.Value <= 18)
                || (m.ReportedCores.HasValue && m.ReportedCores.Value <= 6 && m.EffectiveGcThreads.Value >= 6 && m.EffectiveGcThreads.Value <= 9));
            string ntNote = !m.EffectiveGcThreads.HasValue
                ? "未捕获"
                : (m.ReportedCores.HasValue && m.ReportedCores.Value <= 6 && m.EffectiveGcThreads.Value >= 6 && m.EffectiveGcThreads.Value <= 9
                    ? "6核处理器默认合理区间（无需硬压到 6/8）"
                    : (m.EffectiveGcThreads.Value >= 10 && m.EffectiveGcThreads.Value <= 18 ? "处于 12–16 最佳甜蜜区" : "偏离最佳区间"));
            addRow("线程与GC", "实际 GC 并发线程 (NT)", m.EffectiveGcThreads.HasValue ? m.EffectiveGcThreads.Value.ToString() : "未知",
                ntNote, ntHealthy ? Theme.AccentGreen : Theme.WarnAmber);
            addRow("线程与GC", "引擎 GC 特性开关", string.Format("ParallelGC={0} | WorkSteal={1} | DedicatedPool={2}", m.AllowParallelGc, m.UseWorkSteal, m.UseDedicatedThreadPool),
                "天美工作室群旗下琳琅天上工作室（Team Jade）定制并行任务窃取 GC", Theme.TextPrimary);
            addRow("线程与GC", "硬锁核报错 (ErrorCode 0057)", m.AffinityError0057Count.ToString() + " 次",
                m.AffinityError0057Count > 0 ? "危险：请勿用 Process Lasso 硬亲和性锁核，请改用软 CPU 集合！" : "正常无冲突",
                m.AffinityError0057Count > 0 ? Theme.DangerRed : Theme.AccentGreen);

            // VRAM / Streaming Pool / PSO Section
            if (m.CheckVideoMemoryResult.HasValue)
            {
                bool vramWarn = m.CheckVideoMemoryResult.Value == 3;
                addRow("显存与流送", "启动显存自检 (CheckVideoMemory)",
                    vramWarn ? string.Format("Result: 3 ({0})", string.IsNullOrEmpty(m.CheckVideoMemoryError) ? "Memory Warning" : m.CheckVideoMemoryError) : "Result: 1 (正常)",
                    vramWarn ? "启动时可用显存偏紧，建议关闭浏览器硬解/录屏等吃显存后台" : "启动显存检查通过",
                    vramWarn ? Theme.WarnAmber : Theme.AccentGreen);
            }
            if (m.PeakGameVramCommittedMb.HasValue || m.PeakSystemVramCommittedMb.HasValue)
            {
                bool nearFull = m.DedicatedVramMb.HasValue && m.PeakSystemVramCommittedMb.HasValue && m.PeakSystemVramCommittedMb.Value >= m.DedicatedVramMb.Value * 0.90;
                addRow("显存与流送", "实测专用显存峰值 (DXGI)",
                    string.Format("游戏 {0:F0} MB | 整机 {1:F0} MB（总物理显存 {2} MB）", m.PeakGameVramCommittedMb ?? 0, m.PeakSystemVramCommittedMb ?? 0, m.DedicatedVramMb ?? 0),
                    nearFull ? "⚠ 物理显存占用超 90%，存在爆显存风险" : "物理显存余量充足，未爆物理显存",
                    nearFull ? Theme.DangerRed : Theme.AccentGreen);
            }
            if (m.EffectiveStreamingPoolMb.HasValue)
            {
                string meshStr = m.EffectiveMeshStreamingPoolMb.HasValue
                    ? (m.EffectiveMeshStreamingPoolMb.Value < 0 ? " | 网格池:不限(-1)" : string.Format(" | 网格池:{0}MB(受限)", m.EffectiveMeshStreamingPoolMb.Value))
                    : "";
                string poolNote;
                Color poolCol;
                if (m.HasTextureStreamingPoolMismatch)
                {
                    poolNote = "⚠ 错配：极致/极限纹理撞 900 MB 引擎封顶，反复进出池引发节流！8GB+ 显卡请将「纹理质量」设为「高」(680–1000MB 池且解除网格池限制，勿设低)；4–6GB 选「中」";
                    poolCol = Theme.DangerRed;
                }
                else if (m.HasLowTexture80MbTrap)
                {
                    poolNote = string.Format("⚠ 反直觉雷区：「纹理质量=低」会把纹理池砍至 {0} MB 并锁死网格池 150 MB！8GB+ 显卡建议调至「高」解锁 680–1000 MB 池与网格池不限", m.EffectiveStreamingPoolMb.Value);
                    poolCol = Theme.WarnAmber;
                }
                else if (m.EffectiveStreamingPoolMb.Value <= 1024)
                {
                    poolNote = "与当前纹理档位基本匹配（注：极高/极致/极限均封顶 900 MB，8GB+ 显卡设「高」最稳）";
                    poolCol = Theme.AccentGreen;
                }
                else
                {
                    poolNote = "流送池预算充裕";
                    poolCol = Theme.AccentGreen;
                }
                addRow("显存与流送", "实际纹理流送池 (r.Streaming.PoolSize)",
                    m.EffectiveStreamingPoolMb.Value + " MB" + (!string.IsNullOrEmpty(m.EffectiveTextureQualityLabel) ? (" | 纹理: " + m.EffectiveTextureQualityLabel) : "") + meshStr,
                    poolNote, poolCol);
            }
            if (m.EffectiveMaxAnisotropy.HasValue)
            {
                int af = m.EffectiveMaxAnisotropy.Value;
                addRow("显存与流送", "纹理过滤 (r.MaxAnisotropy)",
                    af + "x" + (af <= 1 ? " (低)" : (af == 4 ? " (高)" : (af == 8 ? " (极高)" : (af >= 16 ? " (极致/极限)" : "")))),
                    af <= 1
                        ? "当前为 1x，斜看地面/斜坡易发糊；调至「高(4x)/极高(8x)/极致(16x)」几乎零帧数损耗且不吃纹理流送池"
                        : "各向异性过滤不占用流送池，现代显卡几乎零性能损耗且斜视角更清晰",
                    af <= 1 ? Theme.AccentCyan : Theme.AccentGreen);
            }
            if (m.StreamingLevelIndex.HasValue || m.PerfGearStreamingLevel.HasValue || m.DecalParallelBuildVisible.HasValue)
            {
                string decalStr = m.DecalParallelBuildVisible.HasValue
                    ? (m.DecalParallelBuildVisible.Value == 0 ? "贴花多线程:关(单核!)" : (m.DecalInstanceBatch == 1 ? "贴花多线程+合批:开" : "贴花多线程:开"))
                    : "";
                string budStr = m.StreamingMinTotalBudgetMb.HasValue ? ("保底:" + m.StreamingMinTotalBudgetMb.Value + "MB") : "";
                string unlStr = m.MaxUnloadTexturesPerTick.HasValue ? ("卸载:" + m.MaxUnloadTexturesPerTick.Value + "张/帧") : "";
                string tlStr = m.StreamingActorsUpdateTimeLimitMs.HasValue ? string.Format("时间片:{0:0.0}ms", m.StreamingActorsUpdateTimeLimitMs.Value) : "";
                var parts = new List<string>();
                if (m.PerfGearStreamingLevel.HasValue) parts.Add("Level " + m.PerfGearStreamingLevel.Value);
                if (!string.IsNullOrEmpty(decalStr)) parts.Add(decalStr);
                if (!string.IsNullOrEmpty(budStr)) parts.Add(budStr);
                if (!string.IsNullOrEmpty(unlStr)) parts.Add(unlStr);
                if (!string.IsNullOrEmpty(tlStr)) parts.Add(tlStr);
                string sliVal = string.Join(" | ", parts);
                bool extremeSli = (m.StreamingLevelIndex.HasValue && m.StreamingLevelIndex.Value == 0) || (m.PerfGearStreamingLevel.HasValue && m.PerfGearStreamingLevel.Value >= 4);
                string note;
                Color col;
                if (m.HasLowStreamingReverseOpt)
                {
                    note = "⚠ 反向优化：设「低」会关闭贴花多线程并行(r.Decal.ParallelBuildVisible=0)、把保底预算砍到 230MB、每帧仅卸 15 张贴图！不遮挡视野，建议调至「高」或「极高」";
                    col = Theme.WarnAmber;
                }
                else if (extremeSli)
                {
                    note = "极致/极限保底预算依然封顶 900 MB，但区块常驻更激进；日常推荐「高」或「极高」即可";
                    col = Theme.AccentCyan;
                }
                else
                {
                    note = "配置健康：已开启贴花多线程并行与合理流送吞吐（极高档额外开启贴花实例化合批）";
                    col = Theme.AccentGreen;
                }
                addRow("显存与流送", "纹理流送调度 (StreamingQuality)", sliVal, note, col);
            }
            if (m.MaxRenderTargetPoolMb > 0 || m.StreamThrottleCount > 0)
            {
                addRow("显存与流送", "RT 池峰值 & 流送节流",
                    string.Format("RenderTargetPool 峰 {0} MB (新建 {1} 次) | 流送节流 {2:N0} 次", m.MaxRenderTargetPoolMb, m.RenderTargetCreateNewCount, m.StreamThrottleCount),
                    m.MaxRenderTargetPoolMb >= 1600 ? "背包/3D 武器图标实时捕获会短时推高 RT 池" : "常规渲染目标分配",
                    m.MaxRenderTargetPoolMb >= 1600 ? Theme.WarnAmber : Theme.TextPrimary);
            }
            if (s.ShaderStutter != null)
            {
                var sh = s.ShaderStutter;
                if (sh.OverallProgressPct.HasValue || sh.MapLoadPsoPrecompileSec.HasValue || !string.IsNullOrEmpty(sh.NvDriverCacheState))
                {
                    var pParts = new List<string>();
                    if (sh.OverallProgressPct.HasValue)
                        pParts.Add(sh.OverallProgressPct.Value < 100
                            ? string.Format("进度 {0}% (未完成!)", sh.OverallProgressPct.Value)
                            : string.Format("进度 {0}% (已完成)", sh.OverallProgressPct.Value));
                    if (sh.PrecompilePsoInLaunch.HasValue)
                        pParts.Add("启动预编译=" + (sh.PrecompilePsoInLaunch.Value ? "开" : "关"));
                    if (sh.MapLoadPsoPrecompileSec.HasValue)
                        pParts.Add(string.Format("进图读条预编译 {0:F1}s", sh.MapLoadPsoPrecompileSec.Value));
                    if (sh.DxCacheSizeKb.HasValue)
                        pParts.Add(string.Format("DXCache {0:F1}MB", sh.DxCacheSizeKb.Value / 1024.0));
                    if (sh.PsoLibrarySizeKb.HasValue)
                        pParts.Add(string.Format("PSOLib {0:F1}MB", sh.PsoLibrarySizeKb.Value / 1024.0));
                    if (!string.IsNullOrEmpty(sh.NvDriverCacheState))
                        pParts.Add("NV缓存:" + sh.NvDriverCacheState);
                    Color progCol = sh.IsCacheIncomplete
                        ? (sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber)
                        : Theme.AccentGreen;
                    string progNote = sh.IsCacheIncomplete
                        ? "⚠ 着色器缓存残缺或已失效！丢失后官方表内着色器会在进图和后台静默重编，建议重新编译着色器跑到 100%（N卡缓存保持驱动默认）"
                        : "引擎自检预编译表进度完整（标准日志与 -alllog 均可直接校验）";
                    addRow("着色器 (PSO)", "着色器预热总进度 (OverallProgress)", string.Join(" | ", pParts), progNote, progCol);
                }

                if (sh.IsAllLogAvailable)
                {
                    Color shCol = sh.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm
                        ? (sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber)
                        : (sh.Verdict == ShaderPrewarmVerdict.ObserveNextMatch ? Theme.AccentCyan : Theme.AccentGreen);
                    addRow("着色器 (PSO)", "运行时新 PSO 现场编译",
                        string.Format("稳态 {0} 个 ({1:F1}/10分) | 局内 {2} 个 | 全会话 {3} 个", sh.SteadyNewPsoCount, sh.SteadyPsoPer10Min, sh.GameNewPsoCount, sh.TotalNewPsoCount),
                        "已剔除进图前 25s 冷加载，仅以稳态表外新 PSO 衡量真实局内命中率",
                        sh.SteadyNewPsoCount >= 20 ? Theme.WarnAmber : Theme.TextPrimary);
                    addRow("着色器 (PSO)", "着色器卡顿单独核算 (>=25ms)",
                        string.Format("{0} 次 (累计 {1:F0} ms, 峰值 {2:F0} ms) | 占全卡顿 {3:F1}%次/{4:F1}%时 | 占非GC {5:F1}%次/{6:F1}%时",
                            sh.PsoSpikeCount, sh.PsoSpikeTotalMs, sh.PsoSpikeMaxMs,
                            sh.SpikeCountShareOfAllPct, sh.SpikeMsShareOfAllPct, sh.SpikeCountShareOfNonGcPct, sh.SpikeMsShareOfNonGcPct),
                        sh.PsoCorrelatedJankCount > 0
                            ? string.Format("⚠ 其中关联 {0} 次 >=80ms 实战大卡顿 (Found Jank)", sh.PsoCorrelatedJankCount)
                            : "仅统计与表外新 PSO 同帧且伴随渲染等待的卡顿（官方表内静默重编见上方预热总进度）",
                        sh.PsoSpikeCount >= 3 || sh.PsoSpikeMaxMs >= 60.0 ? Theme.WarnAmber : Theme.AccentGreen);
                    addRow("着色器 (PSO)", "重新预热着色器界限判定",
                        sh.BadgeText,
                        sh.VerdictReason + " " + sh.ActionSuggestion,
                        shCol);
                }
                else if (sh.IsCacheIncomplete)
                {
                    Color shCol = sh.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber;
                    addRow("着色器 (PSO)", "重新预热着色器界限判定",
                        sh.BadgeText,
                        sh.VerdictReason + " " + sh.ActionSuggestion,
                        shCol);
                }
                else
                {
                    addRow("着色器 (PSO)", "着色器卡顿与重预热判定",
                        sh.BadgeText,
                        sh.VerdictReason + " " + sh.ActionSuggestion,
                        Theme.TextMuted);
                }
            }

            addRow("日志与超分", "日志模式与编码", string.Format("{0} | {1}", m.AllLogEnabled ? "-alllog 完整日志" : "标准日志", m.IsXorEncoded ? "XOR-0x5C 加密" : "明文"),
                m.AllLogEnabled
                    ? (m.LogFullOverflowCount > 0
                        ? ("⚠ 日常游玩请移除 -alllog（已发生 " + m.LogFullOverflowCount + " 次 log full 溢出，额外耗时约 +2.3ms）")
                        : "⚠ 仅排查时临时开启，日常游玩请移除 -alllog（可省 ~2.3ms GC 耗时并减少磁盘写入）")
                    : "日常推荐保持关闭；深度排查 GC 子阶段/逐帧微卡顿/PSO 可临时加 -alllog -LOCALLOGTIMES，测完再删",
                m.AllLogEnabled ? Theme.WarnAmber : Theme.AccentGreen);
            if (!string.IsNullOrEmpty(m.DlssVersion) || !string.IsNullOrEmpty(m.DlssPreset))
            {
                addRow("日志与超分", "DLSS 版本与预设", string.Format("v{0} | Preset {1}", m.DlssVersion ?? "?", m.DlssPreset ?? "默认"), "不含 Reflex 状态", Theme.AccentCyan);
            }
            addRow("外设与稳定", "音频/USB 外设断连事件", string.Format("断开(33026): {0} 次 | 重连(33025): {1} 次 | Wwise移除: {2} 次", m.AudioDisconnectCount, m.AudioReconnectCount, m.AkAudioRemovalCount),
                (m.AudioDisconnectCount >= 4 || m.AkAudioRemovalCount >= 4) ? "高危：频繁断连/移除会造成规律性卡顿或瞬时阻塞" : "正常",
                (m.AudioDisconnectCount >= 4 || m.AkAudioRemovalCount >= 4) ? Theme.DangerRed : Theme.AccentGreen);
            if (s.AcePbcStorm != null && s.AcePbcStorm.Detected)
            {
                addRow("周期性卡顿", "ACE-PBC 3–5 分钟冷启动风暴", s.AcePbcStorm.BadgeText,
                    s.AcePbcStorm.Summary + " 建议开局前大厅静置 4–5 分钟，切勿篡改反作弊进程。",
                    s.AcePbcStorm.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber);
            }
            if (s.PeriodicStutter != null)
            {
                var ps = s.PeriodicStutter;
                addRow("周期性卡顿", "非 GC 周期性卡顿体检", ps.BadgeText,
                    string.Format("PureWait {0} 次 ({1:F1}/分, 抽样占比 {2:F2}%, 连刺簇 {3}) | 外部阻塞Jank {4} 次",
                        ps.PureWaitCount, ps.PureWaitPerMin, ps.PureWaitRatioPct, ps.BurstClusterCount, ps.ExternalWaitJankCount),
                    ps.HasNonGcPeriodicStutter ? (ps.Severity == HealthLevel.Severe ? Theme.DangerRed : Theme.WarnAmber) : Theme.AccentGreen);
            }

            if (m.ClampedVideoSettings.Count > 0)
            {
                addRow("游戏画质档位", "引擎画质保护钳位 (Clamped)", string.Join(", ", m.ClampedVideoSettings),
                    "高配显卡强设极低档位时被游戏自动向上钳位", Theme.WarnAmber);
            }
            if (m.PerfGearTextureLevel.HasValue && !m.VideoSettings.ContainsKey("TextureQuality"))
            {
                addRow("游戏画质档位", "TextureQuality (PerfGear)", m.EffectiveTextureQualityLabel,
                    m.HasTextureStreamingPoolMismatch ? "⚠ 极高/极限纹理叠加 900MB 封顶易引发流送卡顿，建议降至高/中" : "LogPerfGear 组别检测",
                    m.HasTextureStreamingPoolMismatch ? Theme.WarnAmber : Theme.TextPrimary);
            }
            foreach (var kv in m.VideoSettings.OrderBy(k => k.Key))
            {
                Color vCol = Theme.TextPrimary;
                if (kv.Key.Equals("TextureQuality", StringComparison.OrdinalIgnoreCase) && m.HasTextureStreamingPoolMismatch) vCol = Theme.DangerRed;
                else if (kv.Key.Equals("StreamingQuality", StringComparison.OrdinalIgnoreCase) && m.HasTextureStreamingPoolMismatch) vCol = Theme.WarnAmber;
                addRow("游戏画质档位", kv.Key, kv.Value, "LuaMSystemSetting 玩家设置", vCol);
            }

            foreach (var kv in m.PerfGearSettings.OrderBy(k => k.Key))
            {
                addRow("PerfGear画质", kv.Key, kv.Value, "引擎实际生效 CVar", Theme.TextPrimary);
            }
            ApplyHardwareFilter();
        }

        private void SelectHardwareCategory(string cat)
        {
            _hwActiveCat = cat;
            for (int i = 0; i < _hwCatBtns.Length; i++)
            {
                bool active = string.Equals(_hwCatBtns[i].Text, cat, StringComparison.Ordinal);
                _hwCatBtns[i].IsSelected = active;
                _hwCatBtns[i].NormalColor = active ? Theme.SoftCyanBg : Theme.BtnNeutral;
                _hwCatBtns[i].BorderColor = active ? Theme.AccentCyan : Theme.CardBorder;
                _hwCatBtns[i].ForeColor = active ? Theme.AccentCyan : Theme.TextSecondary;
                _hwCatBtns[i].Font = new Font("Microsoft YaHei UI", 8.3f, active ? FontStyle.Bold : FontStyle.Regular);
                _hwCatBtns[i].Invalidate();
            }
            ApplyHardwareFilter();
        }

        private bool MatchesHardwareCategory(string rowCat)
        {
            if (_hwActiveCat == "全部") return true;
            if (_hwActiveCat == "核心硬件") return rowCat == "硬件基础" || rowCat == "外设与稳定" || rowCat == "周期性卡顿";
            if (_hwActiveCat == "线程与GC") return rowCat == "线程与GC";
            if (_hwActiveCat == "显存与着色器") return rowCat == "显存与流送" || rowCat == "着色器 (PSO)" || rowCat == "日志与超分";
            if (_hwActiveCat == "画质与PerfGear") return rowCat == "游戏画质档位" || rowCat == "PerfGear画质";
            return true;
        }

        private void ApplyHardwareFilter()
        {
            string kw = (_txtHwSearch != null && _txtHwSearch.Text != null) ? _txtHwSearch.Text.Trim() : "";
            _lvHardware.BeginUpdate();
            _lvHardware.Items.Clear();
            foreach (var row in _allHwRows)
            {
                if (!MatchesHardwareCategory(row.Item1)) continue;
                if (!string.IsNullOrEmpty(kw))
                {
                    bool hit = (row.Item1.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (row.Item2.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (row.Item3.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (row.Item4.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;
                }
                var it = new ListViewItem(row.Item1) { UseItemStyleForSubItems = false };
                it.SubItems[0].ForeColor = Theme.TextSecondary;
                it.SubItems.Add(row.Item2);
                var vs = it.SubItems.Add(row.Item3);
                vs.ForeColor = row.Item5;
                it.SubItems.Add(row.Item4);
                _lvHardware.Items.Add(it);
            }
            _lvHardware.EndUpdate();
            UpdateHardwareDetailBar();
        }

        private void UpdateHardwareDetailBar()
        {
            if (_lvHardware.SelectedItems.Count > 0)
            {
                var it = _lvHardware.SelectedItems[0];
                _lblHwDetailTitle.Text = string.Format("[{0}] {1}  —  {2}", it.SubItems[0].Text, it.SubItems[1].Text, it.SubItems[2].Text);
                _lblHwDetailTitle.ForeColor = it.SubItems[2].ForeColor;
                _lblHwDetailText.Text = string.IsNullOrEmpty(it.SubItems[3].Text) ? "（无附加说明）" : it.SubItems[3].Text;
                _pnlHwDetail.LeftAccentColor = it.SubItems[2].ForeColor == Theme.TextPrimary ? Theme.AccentCyan : it.SubItems[2].ForeColor;
            }
            else
            {
                _lblHwDetailTitle.Text = string.Format("硬件与渲染体检（当前显示 {0} / {1} 项）— 点击任意行查看完整说明", _lvHardware.Items.Count, _allHwRows.Count);
                _lblHwDetailTitle.ForeColor = Theme.AccentCyan;
                _lblHwDetailText.Text = "提示：支持顶部 5 类快捷筛选、右侧关键字实时过滤、点击列头排序、右键单元格/整行复制。";
                _pnlHwDetail.LeftAccentColor = Theme.AccentCyan;
            }
        }

        private void RefreshTab5AgentHub(bool autoRecommend)
        {
            if (_pnlAgentTop == null) return;
            var rec = AgentPromptBuilder.RecommendScenario(_currentSession);
            if (autoRecommend)
            {
                _agentScenario = rec;
                if (_agentScenario != AgentPromptScenario.WebChat)
                    _agentUseLocalApi = (_apiServer != null && _apiServer.IsRunning);
            }

            bool apiUp = (_apiServer != null && _apiServer.IsRunning);
            if (apiUp)
                _pillAgentApi.SetStatus("API 在线 :" + _apiServer.Port, Theme.AccentGreen);
            else
                _pillAgentApi.SetStatus("API 未开启 (可底栏开启)", Theme.WarnAmber);

            _btnAgentModeLocal.IsSelected = _agentUseLocalApi;
            _btnAgentModeLocal.NormalColor = _agentUseLocalApi ? Theme.SoftCyanBg : Theme.BtnNeutral;
            _btnAgentModeLocal.BorderColor = _agentUseLocalApi ? Theme.AccentCyan : Theme.CardBorder;
            _btnAgentModeLocal.ForeColor = _agentUseLocalApi ? Theme.AccentCyan : Theme.TextSecondary;
            _btnAgentModeLocal.Invalidate();

            _btnAgentModeWeb.IsSelected = !_agentUseLocalApi;
            _btnAgentModeWeb.NormalColor = !_agentUseLocalApi ? Theme.SoftPurpleBg : Theme.BtnNeutral;
            _btnAgentModeWeb.BorderColor = !_agentUseLocalApi ? Theme.AccentPurple : Theme.CardBorder;
            _btnAgentModeWeb.ForeColor = !_agentUseLocalApi ? Theme.AccentPurple : Theme.TextSecondary;
            _btnAgentModeWeb.Invalidate();

            var allSc = AgentPromptBuilder.AllScenarios;
            for (int i = 0; i < 6; i++)
            {
                bool isSel = (allSc[i].Scenario == _agentScenario);
                bool isRec = (_currentSession != null && allSc[i].Scenario == rec);
                var card = _agentScenarioCards[i];
                card.FillColor = isSel ? Color.FromArgb(24, 34, 52) : Theme.CardBg;
                card.BorderColor = isSel ? Theme.AccentPurple : Theme.CardBorder;
                card.LeftAccentColor = isSel ? Theme.AccentPurple : (isRec ? Theme.AccentGreen : Color.Transparent);
                _agentScenarioTitles[i].ForeColor = isSel ? Color.White : Theme.TextPrimary;
                _agentScenarioBadges[i].SetStatus(isRec ? "推荐" : allSc[i].Tag, isRec ? Theme.AccentGreen : (isSel ? Theme.AccentPurple : Theme.TextSecondary));
                card.Invalidate();
            }

            LayoutTabContents();
            RegenerateAgentPromptText();
        }

        private void RegenerateAgentPromptText()
        {
            if (_txtAgentPrompt == null) return;
            bool apiUp = (_apiServer != null && _apiServer.IsRunning);
            string baseUrl = apiUp ? _apiServer.BaseUrl : ("http://127.0.0.1:" + AgentApiServer.DefaultPort);
            string extra = _txtAgentExtraNote != null ? _txtAgentExtraNote.Text : "";
            _txtAgentPrompt.Text = AgentPromptBuilder.BuildPrompt(_currentSession, _agentScenario, _agentUseLocalApi && apiUp, baseUrl, extra);
        }

        private static string ShortTaskKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "-";
            int pIdx = key.IndexOf('(');
            if (pIdx > 2) key = key.Substring(0, pIdx).Trim();
            if (key.Length <= 9) return key;
            return key.Substring(0, 8) + "..";
        }

        private void OnFilterChanged(object sender, EventArgs e)
        {
            if (_rbGame30s.Checked) _viewFilter = GcViewFilter.GamePeriodic30s;
            else if (_rbGameAll.Checked) _viewFilter = GcViewFilter.GameAll;
            else _viewFilter = GcViewFilter.AllEvents;
            RefreshTab0Gc();
        }

        private void ExportChartPng(string suffix, Action<string> exporter)
        {
            if (_currentSession == null) return;
            using (var dlg = new SaveFileDialog
            {
                Filter = "PNG 图片 (*.png)|*.png",
                FileName = Path.GetFileNameWithoutExtension(_currentSession.DisplayName) + "_" + suffix + ".png"
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    exporter(dlg.FileName);
                    _lblStatus.Text = "图表已保存至: " + dlg.FileName;
                }
            }
        }

        private void ToggleLiveMonitor()
        {
            if (_liveTailer != null && _liveTailer.IsRunning)
            {
                StopLiveMonitor();
                return;
            }

            string target = LogDiscovery.FindLiveLogFile(_cboSource.Text.Trim().Trim('"'));
            if (string.IsNullOrEmpty(target))
            {
                var dirs = LogDiscovery.AutoDetectLogDirs();
                if (dirs.Count > 0) target = LogDiscovery.FindLiveLogFile(dirs[0]);
            }
            if (string.IsNullOrEmpty(target))
            {
                using (var dlg = new OpenFileDialog { Filter = "三角洲日志 (DeltaForce.log)|*.log", Title = "选择要实时监听的 DeltaForce.log" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    target = dlg.FileName;
                }
            }

            if (_loadCts != null) _loadCts.Cancel();
            _liveTailer = new LiveLogTailer(target, SynchronizationContext.Current, OnLiveUpdate);
            _liveTailer.Start();

            _btnLive.Text = "■ 停止监听";
            _btnLive.NormalColor = Theme.DangerRed;
            _btnLive.HoverColor = Color.FromArgb(220, 38, 38);
            _btnLive.ForeColor = Color.White;
            _lblStatus.Text = "正在只读监听: " + target;
        }

        private void StopLiveMonitor()
        {
            if (_liveTailer != null)
            {
                _liveTailer.Dispose();
                _liveTailer = null;
            }
            _btnLive.Text = "● 实时监听";
            _btnLive.NormalColor = Theme.AccentGreen;
            _btnLive.HoverColor = Theme.AccentGreenHover;
            _btnLive.ForeColor = Color.FromArgb(10, 18, 14);
            if (_hudForm != null && !_hudForm.IsDisposed)
                _hudForm.UpdateData(_currentSession, false, LogDiscovery.IsGameRunning());
        }

        private void OnLiveUpdate(LiveTailSnapshot snap)
        {
            if (IsDisposed || snap == null) return;
            _lblStatus.Text = snap.StatusText;
            if (snap.Session != null && (snap.NewEventsDelta > 0 || _currentSession != snap.Session))
            {
                _sessions.Clear();
                _sessions.Add(snap.Session);
                _cboSessions.Items.Clear();
                _cboSessions.Items.Add(snap.Session.ToString());
                _btnCompare.Enabled = false;
                DisplaySession(snap.Session);
            }
            if (_hudForm != null && !_hudForm.IsDisposed)
                _hudForm.UpdateData(snap.Session, true, snap.GameRunning);
        }

        private void ToggleHud()
        {
            if (_hudForm == null || _hudForm.IsDisposed)
            {
                _hudForm = new FloatingHudForm(() =>
                {
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                    Activate();
                });
                _hudForm.VisibleChanged += (s, e) =>
                {
                    _btnUnclickHud.Visible = _hudForm.Visible && _hudForm.ClickThroughEnabled;
                    LayoutControls();
                };
                _hudForm.ClickThroughChanged += (ct) =>
                {
                    _btnUnclickHud.Visible = _hudForm.Visible && ct;
                    LayoutControls();
                };
            }

            if (_hudForm.Visible)
            {
                _hudForm.Hide();
                _btnUnclickHud.Visible = false;
                LayoutControls();
            }
            else
            {
                _hudForm.UpdateData(_currentSession, _liveTailer != null && _liveTailer.IsRunning, LogDiscovery.IsGameRunning());
                _hudForm.Show();
                _btnUnclickHud.Visible = _hudForm.ClickThroughEnabled;
                LayoutControls();
            }
        }

        private void SetBusy(bool busy, string msg)
        {
            _isBusy = busy;
            _progress.Visible = busy;
            _btnCancel.Visible = busy;
            _btnScan.Enabled = !busy;
            _btnOpen.Enabled = !busy;
            if (!busy) _progress.Value = 0;
            _lblStatus.Text = msg;
            LayoutControls();
        }

        private void OnOpenFileClick(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "选择《三角洲行动》日志文件 (.log) 或压缩包 (.zip / .7z / .rar)",
                Filter = "日志或压缩包 (*.log;*.zip;*.7z;*.rar)|*.log;*.zip;*.7z;*.rar|日志文件 (*.log)|*.log|压缩包 (*.zip;*.7z;*.rar;*.tar;*.gz;*.zst)|*.zip;*.7z;*.rar;*.tar;*.gz;*.zst|所有文件 (*.*)|*.*"
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    AddSourcePathToCombo(dlg.FileName, true);
                    StartLoadPathAsync(dlg.FileName);
                }
            }
        }

        private void OnCopyMarkdownClick(object sender, EventArgs e)
        {
            if (_currentSession == null) return;
            Clipboard.SetText(ReportExporter.BuildSessionMarkdown(_currentSession));
            _lblStatus.Text = "已将当前会话完整 Markdown 体检报告复制到剪贴板 ✓";
        }

        private void OnExportCsvClick(object sender, EventArgs e)
        {
            if (_currentSession == null) return;
            using (var dlg = new SaveFileDialog
            {
                Filter = "CSV 表格 (*.csv)|*.csv",
                FileName = Path.GetFileNameWithoutExtension(_currentSession.DisplayName) + "_GC明细.csv"
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    ReportExporter.ExportCsv(_currentSession, dlg.FileName);
                    _lblStatus.Text = "CSV 明细已导出: " + dlg.FileName;
                }
            }
        }

        private void OnOpenDirClick(object sender, EventArgs e)
        {
            string p = _currentSession != null ? _currentSession.Meta.SourcePath : _cboSource.Text.Trim().Trim('"');
            if (string.IsNullOrEmpty(p)) return;
            try
            {
                if (File.Exists(p)) Process.Start("explorer.exe", "/select,\"" + p + "\"");
                else if (Directory.Exists(p)) Process.Start("explorer.exe", "\"" + p + "\"");
            }
            catch { }
        }

        private void OnAboutClick(object sender, EventArgs e)
        {
            string msg =
                "晓夕洲GC检测工具 (XiaoXiDeltaGC) v2.6.2\n\n" +
                "【100% 安全与反作弊声明】\n" +
                "• 纯只读磁盘日志解析：仅以 FileShare.ReadWrite 共享只读方式读取 DeltaForce\\Saved\\Logs 下的 .log / .zip / .7z / .rar。\n" +
                "• 零进程注入、零 Hook、零内存读写、零驱动加载、零修改游戏文件，完全不触碰 ACE 反作弊。\n\n" +
                "【v2.6 六大体检、AI 协同与自动更新模块】\n" +
                "1. GC 延迟分析：30s 周期 GC、-alllog 子阶段拆解、Intel 大小核/8P8T 饥饿/AMD 双 CCD/全角等号/0057 硬锁核智能诊断；\n" +
                "2. 估算 FPS 曲线：基于日志帧号 (ΔFrame/ΔTime) 零开销反算局内 2s 分桶帧率曲线与 P10 低帧；\n" +
                "3. 卡顿元凶 / Jank / 周期性卡顿 / 着色器双体检卡：识别游戏加加 481s 掉帧、ACE-PBC 3–5 分钟冷启动风暴、外设断连，单独核算着色器 (PSO) 卡顿占比并给出红/黄/绿重预热界限；\n" +
                "4. 内存与对象走势：活跃 UObject 与 Lua 虚拟机内存双轴曲线 + 10 分钟线性增长斜率排查泄漏；\n" +
                "5. 硬件与渲染体检：支持分类筛选、关键词搜索与完整详情栏，精准识别 900 MB 纹理流送池引擎封顶与极高/极限纹理错配；\n" +
                "6. AI 协同排障中心：内置 6 大动态场景剧本，一键复制高上下文提示词驱动你的本机 AI Agent 或网页端 AI 联合排查。\n\n" +
                "【Agent 本地控制 API（仅限本机 127.0.0.1，免令牌）】\n" +
                "• 默认监听：http://127.0.0.1:19731（支持 /api/v1/help、/api/v1/prompt 等全套接口）\n" +
                "• 自动发现文件：%LOCALAPPDATA%\\XiaoXiDeltaGC\\agent_api.json\n" +
                "• 命令行支持：XiaoXiDeltaGC.exe [--api-port=N] [--no-api] [--hud] | --analyze <路径> [--compare] [--csv out.csv] [--md out.md]";
            MessageBox.Show(this, msg, "关于与安全声明", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnDragEnterHandler(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        private void OnDragDropHandler(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0 && !string.IsNullOrEmpty(files[0]))
            {
                AddSourcePathToCombo(files[0], true);
                StartLoadPathAsync(files[0]);
            }
        }

        private void OnMainFormClosing(object sender, FormClosingEventArgs e)
        {
            CleanupBeforeExit();
        }

        private void CleanupBeforeExit()
        {
            if (_updateCts != null) { try { _updateCts.Cancel(); } catch { } }
            if (_loadCts != null) { try { _loadCts.Cancel(); } catch { } }
            if (_loadTcs != null) { try { _loadTcs.TrySetResult(false); } catch { } }
            if (_apiServer != null) { try { _apiServer.Dispose(); } catch { } }
            StopLiveMonitor();
            if (_hudForm != null && !_hudForm.IsDisposed) { try { _hudForm.Close(); } catch { } }
        }

        private void StartSilentUpdateCheck()
        {
            var cfg = AppUpdater.LoadConfig();
            if (!cfg.AutoCheckOnStartup || !AppUpdater.IsConfigured(cfg)) return;

            if (_updateCts != null) { try { _updateCts.Cancel(); } catch { } }
            _updateCts = new CancellationTokenSource();
            var ct = _updateCts.Token;

            Task.Run(() =>
            {
                try
                {
                    Task.Delay(2500, ct).Wait(ct);
                    return AppUpdater.CheckForUpdate(cfg, ct);
                }
                catch
                {
                    return null;
                }
            }).ContinueWith(t =>
            {
                if (IsDisposed || t.IsFaulted || t.IsCanceled || t.Result == null) return;
                var res = t.Result;
                if (!res.Success || !res.HasUpdate || res.Release == null) return;

                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed) return;
                        _latestUpdateResult = res;
                        HighlightUpdateButton(res.Release.Version);
                        _lblStatus.Text = string.Format("发现新版本 v{0}，点击底栏按钮可一键校验并更新", res.Release.Version);
                        if (!string.Equals(cfg.SkippedVersion, res.Release.Version, StringComparison.OrdinalIgnoreCase))
                        {
                            using (var dlg = new UpdateDialog(res, _dpiScale, Icon, CleanupBeforeExit))
                            {
                                dlg.ShowDialog(this);
                            }
                        }
                    }));
                }
                catch { }
            });
        }

        private void HighlightUpdateButton(string newVersion)
        {
            if (_btnUpdate == null) return;
            _btnUpdate.Text = "↑ v" + newVersion;
            _btnUpdate.NormalColor = Color.FromArgb(46, 36, 14);
            _btnUpdate.HoverColor = Color.FromArgb(66, 52, 18);
            _btnUpdate.BorderColor = Theme.WarnAmber;
            _btnUpdate.ForeColor = Theme.WarnAmber;
            _btnUpdate.Invalidate();
        }

        private void OnCheckUpdateClick()
        {
            if (_latestUpdateResult != null && _latestUpdateResult.Success && _latestUpdateResult.HasUpdate)
            {
                using (var dlg = new UpdateDialog(_latestUpdateResult, _dpiScale, Icon, CleanupBeforeExit))
                {
                    dlg.ShowDialog(this);
                }
                return;
            }

            var cfg = AppUpdater.LoadConfig();
            if (!AppUpdater.IsConfigured(cfg))
            {
                var notCfg = new UpdateCheckResult { Success = false, NotConfigured = true, CurrentVersion = AppUpdater.CurrentVersion };
                using (var dlg = new UpdateDialog(notCfg, _dpiScale, Icon, CleanupBeforeExit))
                {
                    dlg.ShowDialog(this);
                }
                return;
            }

            _btnUpdate.Enabled = false;
            _btnUpdate.Text = "检查中...";
            _lblStatus.Text = "正在检查新版本（支持 GitHub 直连与国内镜像兜底）...";
            if (_updateCts != null) { try { _updateCts.Cancel(); } catch { } }
            _updateCts = new CancellationTokenSource();
            var ct = _updateCts.Token;

            Task.Run(() => AppUpdater.CheckForUpdate(cfg, ct)).ContinueWith(t =>
            {
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed) return;
                        _btnUpdate.Enabled = true;
                        var res = t.IsFaulted
                            ? new UpdateCheckResult { Success = false, CurrentVersion = AppUpdater.CurrentVersion, ErrorMessage = t.Exception != null ? t.Exception.GetBaseException().Message : "检查失败" }
                            : t.Result;
                        if (res != null && res.Success && res.HasUpdate && res.Release != null)
                        {
                            _latestUpdateResult = res;
                            HighlightUpdateButton(res.Release.Version);
                        }
                        else
                        {
                            _btnUpdate.Text = "检查更新";
                        }
                        using (var dlg = new UpdateDialog(res, _dpiScale, Icon, CleanupBeforeExit))
                        {
                            dlg.ShowDialog(this);
                        }
                    }));
                }
                catch { }
            });
        }

        // ==================== Local Loopback Agent API Control & IAgentHost ====================

        private void StartAgentApi(bool announceStatus)
        {
            if (_apiServer == null) _apiServer = new AgentApiServer(this);
            string err;
            bool ok = _apiServer.Start(_preferredApiPort, _strictApiPort, out err);
            UpdateApiButtonUi();
            if (announceStatus)
            {
                _lblStatus.Text = ok
                    ? ("本地 Agent API 已开启: " + _apiServer.BaseUrl + "（右键按钮可复制地址）")
                    : ("本地 Agent API 启动失败: " + err);
            }
        }

        private void ToggleAgentApi()
        {
            if (_apiServer != null && _apiServer.IsRunning)
            {
                _apiServer.Stop();
                UpdateApiButtonUi();
                _lblStatus.Text = "本地 Agent API 已关闭";
            }
            else
            {
                StartAgentApi(true);
            }
        }

        private void UpdateApiButtonUi()
        {
            if (_btnApi == null) return;
            if (_apiServer != null && _apiServer.IsRunning)
            {
                _btnApi.Text = "API:" + _apiServer.Port + " ●";
                _btnApi.NormalColor = Color.FromArgb(18, 36, 32);
                _btnApi.HoverColor = Color.FromArgb(24, 52, 46);
                _btnApi.BorderColor = Color.FromArgb(34, 120, 90);
                _btnApi.ForeColor = Theme.AccentGreen;
            }
            else
            {
                _btnApi.Text = "API: 已关闭";
                _btnApi.NormalColor = Theme.CardBgAlt;
                _btnApi.HoverColor = Color.FromArgb(32, 43, 58);
                _btnApi.BorderColor = Theme.CardBorder;
                _btnApi.ForeColor = Theme.TextSecondary;
            }
            _btnApi.Invalidate();
            if (_pnlAgentTop != null) RefreshTab5AgentHub(false);
        }

        private void OpenAgentApiDoc()
        {
            try
            {
                string docPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AGENT_API.md");
                if (File.Exists(docPath))
                {
                    Process.Start(new ProcessStartInfo(docPath) { UseShellExecute = true });
                }
                else if (_apiServer != null && _apiServer.IsRunning)
                {
                    Process.Start(new ProcessStartInfo(_apiServer.BaseUrl + "/api/v1/help") { UseShellExecute = true });
                }
            }
            catch { }
        }

        public T InvokeOnUi<T>(Func<T> func)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return default(T);
            if (!InvokeRequired) return func();
            return (T)Invoke(func);
        }

        public void InvokeOnUi(Action action)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            if (!InvokeRequired) { action(); return; }
            Invoke(action);
        }

        public Dictionary<string, object> GetUiStatusSnapshot()
        {
            string[] tabKeys = { "gc", "fps", "jank", "memory", "hardware", "agent" };
            string tabKey = (_activeTab >= 0 && _activeTab < tabKeys.Length) ? tabKeys[_activeTab] : "gc";
            string gcFilterKey = _viewFilter == GcViewFilter.GameAll ? "gameAll" : (_viewFilter == GcViewFilter.AllEvents ? "all" : "game30s");
            bool hudVisible = _hudForm != null && !_hudForm.IsDisposed && _hudForm.Visible;
            bool hudCt = _hudForm != null && !_hudForm.IsDisposed && _hudForm.ClickThroughEnabled;
            double hudOpacity = (_hudForm != null && !_hudForm.IsDisposed) ? Math.Round(_hudForm.Opacity, 2) : 0.88;
            bool isLive = _liveTailer != null && _liveTailer.IsRunning;

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "app", "XiaoXiDeltaGC" },
                { "nameCn", "晓夕洲GC检测工具" },
                { "version", "2.6.2" },
                { "pid", Process.GetCurrentProcess().Id },
                { "busy", _isBusy },
                { "statusText", _lblStatus.Text },
                { "isLiveMonitoring", isLive },
                { "liveLogPath", isLive ? _liveTailer.LogPath : "" },
                { "gameRunning", LogDiscovery.IsGameRunning() },
                { "activeTab", tabKey },
                { "activeTabIndex", _activeTab },
                { "gcFilter", gcFilterKey },
                { "combatJankOnly", _chkCombatJankOnly.Checked },
                { "hudVisible", hudVisible },
                { "hudClickThrough", hudCt },
                { "hudOpacity", hudOpacity },
                { "sourcePath", _cboSource.Text },
                { "sessionCount", _sessions.Count },
                { "selectedSessionIndex", _cboSessions.SelectedIndex },
                { "selectedSessionName", _currentSession != null ? _currentSession.DisplayName : null }
            };
        }

        public List<SessionResult> GetSessionsSnapshot()
        {
            return new List<SessionResult>(_sessions);
        }

        public SessionResult GetSessionSnapshot(int? index)
        {
            if (index.HasValue)
            {
                if (index.Value >= 0 && index.Value < _sessions.Count) return _sessions[index.Value];
                return null;
            }
            return _currentSession;
        }

        public async Task<bool> TriggerAutoScanAsync(int timeoutMs)
        {
            Task<bool> scanTask = InvokeOnUi(() => RunAutoScanInternal(true));
            if (scanTask == null) return false;
            Task done = await Task.WhenAny(scanTask, Task.Delay(Math.Max(1000, timeoutMs))).ConfigureAwait(false);
            return done == scanTask && scanTask.Result;
        }

        public async Task<bool> TriggerLoadPathAsync(string path, int timeoutMs)
        {
            Task<bool> loadTask = InvokeOnUi(() =>
            {
                AddSourcePathToCombo(path, true);
                return StartLoadPathInternal(path, true);
            });
            if (loadTask == null) return false;
            Task done = await Task.WhenAny(loadTask, Task.Delay(Math.Max(1000, timeoutMs))).ConfigureAwait(false);
            return done == loadTask && loadTask.Result;
        }

        public bool SelectSessionByIndexOrName(int? index, string name)
        {
            if (_sessions.Count == 0) return false;
            if (index.HasValue)
            {
                if (index.Value < 0 || index.Value >= _sessions.Count) return false;
                _cboSessions.SelectedIndex = index.Value;
                return true;
            }
            if (!string.IsNullOrWhiteSpace(name))
            {
                for (int i = 0; i < _sessions.Count; i++)
                {
                    if (string.Equals(_sessions[i].DisplayName, name, StringComparison.OrdinalIgnoreCase))
                    {
                        _cboSessions.SelectedIndex = i;
                        return true;
                    }
                }
                for (int i = 0; i < _sessions.Count; i++)
                {
                    if (_sessions[i].DisplayName != null && _sessions[i].DisplayName.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _cboSessions.SelectedIndex = i;
                        return true;
                    }
                }
            }
            return false;
        }

        public bool SwitchTabByNameOrIndex(string tabName, int? index)
        {
            int target = -1;
            if (index.HasValue && index.Value >= 0 && index.Value < 6)
            {
                target = index.Value;
            }
            else if (!string.IsNullOrWhiteSpace(tabName))
            {
                string t = tabName.Trim().ToLowerInvariant();
                if (t == "gc" || t == "0") target = 0;
                else if (t == "fps" || t == "1") target = 1;
                else if (t == "jank" || t == "culprits" || t == "spikes" || t == "2") target = 2;
                else if (t == "memory" || t == "mem" || t == "uobject" || t == "3") target = 3;
                else if (t == "hardware" || t == "hw" || t == "render" || t == "4") target = 4;
                else if (t == "agent" || t == "ai" || t == "prompt" || t == "copilot" || t == "5") target = 5;
            }
            if (target < 0 || target >= 6) return false;
            SwitchTab(target);
            return true;
        }

        public void SetFilters(string gcFilter, bool? combatJankOnly)
        {
            if (!string.IsNullOrWhiteSpace(gcFilter))
            {
                string f = gcFilter.Trim().ToLowerInvariant();
                if (f == "game30s" || f == "periodic30s") _rbGame30s.Checked = true;
                else if (f == "gameall" || f == "game") _rbGameAll.Checked = true;
                else if (f == "all") _rbAll.Checked = true;
            }
            if (combatJankOnly.HasValue)
            {
                _chkCombatJankOnly.Checked = combatJankOnly.Value;
            }
        }

        public Dictionary<string, object> ControlLiveMonitor(string action, string path)
        {
            string act = (action ?? "start").Trim().ToLowerInvariant();
            if (act == "stop")
            {
                StopLiveMonitor();
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "isLiveMonitoring", false },
                    { "liveLogPath", "" }
                };
            }

            string target = null;
            if (!string.IsNullOrWhiteSpace(path))
            {
                if (File.Exists(path)) target = path;
                else if (Directory.Exists(path)) target = LogDiscovery.FindLiveLogFile(path);
            }
            if (string.IsNullOrEmpty(target))
            {
                target = LogDiscovery.FindLiveLogFile(_cboSource.Text.Trim().Trim('"'));
            }
            if (string.IsNullOrEmpty(target))
            {
                var dirs = LogDiscovery.AutoDetectLogDirs();
                if (dirs.Count > 0) target = LogDiscovery.FindLiveLogFile(dirs[0]);
            }
            if (string.IsNullOrEmpty(target))
            {
                return new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", "未自动找到可实时监听的 DeltaForce.log，请传入 path 参数指定日志路径" },
                    { "isLiveMonitoring", false },
                    { "liveLogPath", "" }
                };
            }

            StopLiveMonitor();
            if (_loadCts != null) _loadCts.Cancel();
            _liveTailer = new LiveLogTailer(target, SynchronizationContext.Current, OnLiveUpdate);
            _liveTailer.Start();

            _btnLive.Text = "■ 停止监听";
            _btnLive.NormalColor = Theme.DangerRed;
            _btnLive.HoverColor = Color.FromArgb(220, 38, 38);
            _btnLive.ForeColor = Color.White;
            _lblStatus.Text = "正在只读监听: " + target;

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "isLiveMonitoring", true },
                { "liveLogPath", target }
            };
        }

        private void EnsureHudCreated()
        {
            if (_hudForm == null || _hudForm.IsDisposed)
            {
                _hudForm = new FloatingHudForm(() =>
                {
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                    Activate();
                });
                _hudForm.VisibleChanged += (s, e) =>
                {
                    _btnUnclickHud.Visible = _hudForm.Visible && _hudForm.ClickThroughEnabled;
                    LayoutControls();
                };
                _hudForm.ClickThroughChanged += (ct) =>
                {
                    _btnUnclickHud.Visible = _hudForm.Visible && ct;
                    LayoutControls();
                };
            }
        }

        public Dictionary<string, object> ControlHud(bool? visible, bool? clickThrough, double? opacity)
        {
            if ((visible.HasValue && visible.Value) || clickThrough.HasValue || opacity.HasValue)
            {
                EnsureHudCreated();
            }

            if (_hudForm != null && !_hudForm.IsDisposed)
            {
                if (opacity.HasValue)
                {
                    double op = Math.Max(0.35, Math.Min(1.0, opacity.Value));
                    _hudForm.Opacity = op;
                }
                if (clickThrough.HasValue)
                {
                    _hudForm.SetClickThrough(clickThrough.Value);
                }
                if (visible.HasValue)
                {
                    if (visible.Value)
                    {
                        _hudForm.UpdateData(_currentSession, _liveTailer != null && _liveTailer.IsRunning, LogDiscovery.IsGameRunning());
                        if (!_hudForm.Visible) _hudForm.Show();
                    }
                    else
                    {
                        _hudForm.Hide();
                    }
                }
                _btnUnclickHud.Visible = _hudForm.Visible && _hudForm.ClickThroughEnabled;
                LayoutControls();
            }

            bool isVis = _hudForm != null && !_hudForm.IsDisposed && _hudForm.Visible;
            bool isCt = _hudForm != null && !_hudForm.IsDisposed && _hudForm.ClickThroughEnabled;
            double curOp = (_hudForm != null && !_hudForm.IsDisposed) ? Math.Round(_hudForm.Opacity, 2) : 0.88;
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "visible", isVis },
                { "clickThrough", isCt },
                { "opacity", curOp }
            };
        }

        public string ExportArtifact(string kind, string outputPath)
        {
            string fullPath = Path.GetFullPath(outputPath);
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            string k = (kind ?? "md").Trim().ToLowerInvariant();
            if (k == "md")
            {
                if (_currentSession == null) throw new InvalidOperationException("当前没有已加载的日志会话");
                File.WriteAllText(fullPath, ReportExporter.BuildSessionMarkdown(_currentSession), new UTF8Encoding(true));
            }
            else if (k == "compare_md")
            {
                if (_sessions.Count == 0) throw new InvalidOperationException("当前没有已加载的日志会话");
                File.WriteAllText(fullPath, ReportExporter.BuildComparisonMarkdown(_sessions), new UTF8Encoding(true));
            }
            else if (k == "csv")
            {
                if (_currentSession == null) throw new InvalidOperationException("当前没有已加载的日志会话");
                ReportExporter.ExportCsv(_currentSession, fullPath);
            }
            else if (k == "png_gc")
            {
                if (_currentSession == null) throw new InvalidOperationException("当前没有已加载的日志会话");
                _chartGc.ExportToPng(fullPath, 1400, 520);
            }
            else if (k == "png_fps")
            {
                if (_currentSession == null) throw new InvalidOperationException("当前没有已加载的日志会话");
                _chartFps.ExportToPng(fullPath, 1400, 520);
            }
            else if (k == "png_mem")
            {
                if (_currentSession == null) throw new InvalidOperationException("当前没有已加载的日志会话");
                _chartMem.ExportToPng(fullPath, 1400, 520);
            }
            else if (k == "png_hud" || k == "png_main")
            {
                byte[] png = CaptureScreenshotPng(k == "png_hud" ? "hud" : "main");
                if (png == null || png.Length == 0) throw new InvalidOperationException("目标窗口未显示，无法导出截图: " + k);
                File.WriteAllBytes(fullPath, png);
            }
            else
            {
                throw new ArgumentException("不支持的导出类型 kind: " + kind + "（支持 md / compare_md / csv / png_gc / png_fps / png_mem / png_hud / png_main）");
            }
            _lblStatus.Text = "API 已导出: " + fullPath;
            return fullPath;
        }

        public byte[] CaptureScreenshotPng(string target)
        {
            string t = (target ?? "main").Trim().ToLowerInvariant();
            Form frm = (t == "hud") ? (Form)_hudForm : (Form)this;
            if (frm == null || frm.IsDisposed || !frm.Visible || frm.Width <= 0 || frm.Height <= 0)
                return null;

            using (var bmp = new Bitmap(frm.Width, frm.Height))
            {
                frm.DrawToBitmap(bmp, new Rectangle(0, 0, frm.Width, frm.Height));
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }

        public void ControlWindow(string action)
        {
            string act = (action ?? "focus").Trim().ToLowerInvariant();
            if (act == "minimize")
            {
                WindowState = FormWindowState.Minimized;
            }
            else if (act == "close")
            {
                Task.Delay(120).ContinueWith(_ =>
                {
                    if (!IsDisposed)
                    {
                        try { BeginInvoke((Action)(() => Close())); } catch { }
                    }
                });
            }
            else
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Show();
                Activate();
                BringToFront();
            }
        }

        private static Icon CreateAppIcon()
        {
            try
            {
                IntPtr hMod = GetModuleHandle(null);
                IntPtr hIcon = LoadImage(hMod, (IntPtr)32512, 1, 0, 0, 0x00000040);
                if (hIcon != IntPtr.Zero) return Icon.FromHandle(hIcon);
            }
            catch { }
            try
            {
                var assoc = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (assoc != null) return assoc;
            }
            catch { }
            using (var bmp = new Bitmap(32, 32))
                return Icon.FromHandle(bmp.GetHicon());
        }
    }
}
