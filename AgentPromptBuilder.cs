using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace XiaoXiDeltaGC
{
    internal enum AgentPromptScenario
    {
        General = 0,
        ExternalWpr = 1,
        GcCpu = 2,
        ShaderVram = 3,
        WebChat = 4,
        RemoteForensic = 5
    }

    internal sealed class PromptScenarioInfo
    {
        public AgentPromptScenario Scenario;
        public string Key;
        public string Title;
        public string Subtitle;
        public string Tag;
    }

    internal static class AgentPromptBuilder
    {
        public static readonly PromptScenarioInfo[] AllScenarios = new PromptScenarioInfo[]
        {
            new PromptScenarioInfo
            {
                Scenario = AgentPromptScenario.General,
                Key = "general",
                Title = "综合大卡顿全科排障",
                Subtitle = "让本机 AI Agent 直连本软件 API，按 9 大已知卡顿源逐项定位并输出安全修复方案",
                Tag = "通用全科"
            },
            new PromptScenarioInfo
            {
                Scenario = AgentPromptScenario.ExternalWpr,
                Key = "external_wpr",
                Title = "外部阻塞 / 周期抽帧 / 3-5分钟风暴深度取证",
                Subtitle = "专治游戏加加 481s、无线外设、DPC 及 ACE-PBC 启动 3-5 分钟风暴（内置只读遥测 + WPR/ETW 抓栈规范）",
                Tag = "深度取证"
            },
            new PromptScenarioInfo
            {
                Scenario = AgentPromptScenario.GcCpu,
                Key = "gc_cpu",
                Title = "GC 延迟与 CPU 核心调度调优",
                Subtitle = "专治 30s 周期 GC、AMD 双 CCD、Intel 大小核、8P8T 缺核、-corelimit 过低与 0057 硬锁核",
                Tag = "CPU / GC"
            },
            new PromptScenarioInfo
            {
                Scenario = AgentPromptScenario.ShaderVram,
                Key = "shader_vram",
                Title = "着色器 (PSO) / 900MB 流送池 / 621.x 驱动排查",
                Subtitle = "专治局内新 PSO 编译尖刺、极限纹理 900MB 池封顶舔包卡顿与 621.x 闪屏排查",
                Tag = "渲染 / 显存"
            },
            new PromptScenarioInfo
            {
                Scenario = AgentPromptScenario.WebChat,
                Key = "web_chat",
                Title = "网页端 AI 专用包 (无本地 API)",
                Subtitle = "内嵌完整体检数据 + Top 卡顿事件，直接粘贴给网页版 Gemini / DeepSeek / ChatGPT",
                Tag = "网页免API"
            },
            new PromptScenarioInfo
            {
                Scenario = AgentPromptScenario.RemoteForensic,
                Key = "remote_forensic",
                Title = "远程协助：发给对方电脑 AI Agent 取证",
                Subtitle = "帮群友/粉丝定位偶发或机器专属大卡顿时，要求对方 AI 只读采集并回传标准化证据包",
                Tag = "远程取证"
            }
        };

        public static AgentPromptScenario ParseScenarioKey(string key, SessionResult session)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Equals("auto", StringComparison.OrdinalIgnoreCase))
                return RecommendScenario(session);

            string k = key.Trim().ToLowerInvariant();
            for (int i = 0; i < AllScenarios.Length; i++)
            {
                if (AllScenarios[i].Key == k) return AllScenarios[i].Scenario;
            }
            if (k == "wpr" || k == "etw" || k == "periodic" || k == "ace") return AgentPromptScenario.ExternalWpr;
            if (k == "gc" || k == "cpu") return AgentPromptScenario.GcCpu;
            if (k == "shader" || k == "pso" || k == "vram" || k == "texture") return AgentPromptScenario.ShaderVram;
            if (k == "web" || k == "chat") return AgentPromptScenario.WebChat;
            if (k == "remote") return AgentPromptScenario.RemoteForensic;
            return RecommendScenario(session);
        }

        public static PromptScenarioInfo GetInfo(AgentPromptScenario sc)
        {
            for (int i = 0; i < AllScenarios.Length; i++)
            {
                if (AllScenarios[i].Scenario == sc) return AllScenarios[i];
            }
            return AllScenarios[0];
        }

        public static AgentPromptScenario RecommendScenario(SessionResult s)
        {
            if (s == null) return AgentPromptScenario.General;
            var m = s.Meta;

            // 1. ACE-PBC 3-5 min storm or severe non-GC periodic / external blocking / audio hotplug
            if ((s.AcePbcStorm != null && s.AcePbcStorm.Detected)
                || (s.PeriodicStutter != null && s.PeriodicStutter.HasNonGcPeriodicStutter)
                || m.AudioDisconnectCount >= 4
                || m.AkAudioRemovalCount >= 4)
            {
                return AgentPromptScenario.ExternalWpr;
            }

            // 2. GC / CPU topology issues (0057 lock, full-width =, severe GC, NT too high/low, 8P8T)
            var st = s.PrimaryInMatchStats;
            double p50 = st != null ? (m.AllLogEnabled ? Math.Max(0.0, st.P50 - 2.3) : st.P50) : 0.0;
            if (m.AffinityError0057Count > 0
                || m.InvalidFullWidthFlags.Count > 0
                || p50 >= 22.0
                || (m.EffectiveGcThreads.HasValue && (m.EffectiveGcThreads.Value >= 20 || m.EffectiveGcThreads.Value <= 5)))
            {
                return AgentPromptScenario.GcCpu;
            }

            // 3. Shader PSO red line or 900MB texture pool mismatch or 80MB low-texture trap or VRAM warning
            if ((s.ShaderStutter != null && s.ShaderStutter.Verdict == ShaderPrewarmVerdict.RecommendRePrewarm)
                || m.HasTextureStreamingPoolMismatch
                || m.HasLowTexture80MbTrap
                || (m.CheckVideoMemoryResult.HasValue && m.CheckVideoMemoryResult.Value == 3))
            {
                return AgentPromptScenario.ShaderVram;
            }

            return AgentPromptScenario.General;
        }

        public static string BuildPrompt(SessionResult s, AgentPromptScenario scenario, bool useLocalApi, string apiBaseUrl, string userExtraNote)
        {
            if (scenario == AgentPromptScenario.WebChat) useLocalApi = false;

            var sb = new StringBuilder();
            string apiUrl = string.IsNullOrEmpty(apiBaseUrl) ? "http://127.0.0.1:19731" : apiBaseUrl;
            var info = GetInfo(scenario);

            sb.AppendLine(string.Format("# 《三角洲行动》卡顿联合排障任务单 — {0}", info.Title));
            sb.AppendLine();
            sb.AppendLine("你正在与本机的 **晓夕洲GC检测工具 (`XiaoXiDeltaGC` v3.0)** 协同排查《三角洲行动》(Unreal Engine 4 / DX12) 的卡顿与掉帧问题。");
            sb.AppendLine("请严格按以下事实数据、排查剧本与安全红线执行，不要凭经验猜谜。");
            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(userExtraNote))
            {
                sb.AppendLine("## 玩家补充的体感现象");
                sb.AppendLine(userExtraNote.Trim());
                sb.AppendLine();
            }

            AppendSafetyRedlines(sb);

            if (useLocalApi && scenario != AgentPromptScenario.RemoteForensic)
            {
                sb.AppendLine("## 一、先通过本机 XiaoXiDeltaGC API 读取完整体检数据");
                sb.AppendLine(string.Format("- 本机 API 地址：`{0}`（免令牌，仅限 `127.0.0.1`；也可读取 `%LOCALAPPDATA%\\XiaoXiDeltaGC\\agent_api.json` 获取当前端口）", apiUrl));
                sb.AppendLine("- 请先执行以下只读请求拉取全量结构化体检 JSON（不要手动去翻几百 MB 原始日志）：");
                sb.AppendLine("  1. `GET " + apiUrl + "/api/v1/session/current` — 获取硬件、`gc`、`fps`、`janks`、`periodicStutter`、`shaderStutter`、`acePbcStorm`、`heavyTasksTop`、`diagnosis`");
                sb.AppendLine("  2. `GET " + apiUrl + "/api/v1/events?type=jank&limit=100` 与 `type=spikes&limit=100` — 按需查看大卡顿与 `>=25ms` 逐帧微卡顿精确时间戳");
                sb.AppendLine("  3. 若需最新日志，可先调 `POST " + apiUrl + "/api/v1/scan` 自动重扫本机 `Saved\\Logs`");
                sb.AppendLine();
            }

            AppendSessionSnapshot(sb, s, !useLocalApi || scenario == AgentPromptScenario.WebChat);
            AppendScenarioPlaybook(sb, s, scenario, useLocalApi);
            AppendKnownStutterChecklist(sb);
            AppendOutputContract(sb, scenario);

            return sb.ToString();
        }

        private static void AppendSafetyRedlines(StringBuilder sb)
        {
            sb.AppendLine("## ⚠ 强制安全、表达与准确度红线（必须严格遵守）");
            sb.AppendLine("1. **100% 只读排查，严禁碰反作弊**：禁止删除、改名、修改、注入、挂起或通过 Process Lasso/脚本强行限核/降优任何反作弊文件或进程（包括 `ACE-PBC-Game64.dll`、`SGuard64.exe`、`SGuardSvc64.exe`、`ACE-BOOT.sys`、`ACE-CORE` 等），避免触发反作弊校验导致掉线或封号。");
            sb.AppendLine("2. **先说清楚、经玩家同意再改**：未获用户明确同意前，禁止擅自修改 Windows 注册表、系统服务、BIOS/电源计划、驱动或游戏 `.ini` 文件。");
            sb.AppendLine("3. **严禁推荐修改 N 卡「着色器缓存大小」默认值**：NVIDIA 控制面板的「着色器缓存大小」必须保持「驱动程序默认值」，**禁止建议改成 10GB、无限制或关闭**（实测改动默认值容易引起抽帧）。");
            sb.AppendLine("4. **严禁把“未采集”误判为“0 次 / 正常”**：如果下方标注当前是「标准日志（未开 `-alllog`）」，说明逐帧微卡顿（`>=25ms`）和局内着色器（PSO）编译**根本没有被记录**，绝不能说“着色器 0 次/绿线正常”或“微卡顿 0 次”！此外，RT 池（RenderTargetPool）与 900 MB 纹理流送池是两个独立概念，不要混为一谈。");
            sb.AppendLine("5. **说人话，别甩代码和黑话**：最终回复面向普通游戏玩家，**严禁直接堆砌 `Tier-1`/`Tier-2`、`r.Streaming.PoolSize`、`m.StreamingLevelIndex`、`PerfGear`、`PureWait`、`events?type=spikes`、`shaderStutter`、`[Elevated]`/`[Good]` 等内部字段或英文术语**；用「日志实测看到…」和「推测可能是…」自然区分事实与推断即可。");
            sb.AppendLine();
        }

        private static void AppendSessionSnapshot(StringBuilder sb, SessionResult s, bool includeVerboseDetails)
        {
            sb.AppendLine("## 二、当前日志会话实测摘要（来自 XiaoXiDeltaGC v3.0）");
            if (s == null)
            {
                sb.AppendLine("- 当前尚未加载日志会话。请先通过 `POST /api/v1/scan` 自动扫描本机三角洲日志目录，或让用户拖入 `.log / .zip / .7z / .rar` 后再读取 `/api/v1/session/current`。");
                sb.AppendLine();
                return;
            }

            var m = s.Meta;
            var st = s.PrimaryInMatchStats;
            sb.AppendLine(string.Format("- **会话文件**: `{0}`（{1:F1} MB | {2}）", s.DisplayName, m.RawBytes / 1048576.0, m.AllLogEnabled ? "-alllog 完整日志" : "标准日志"));
            sb.AppendLine(string.Format("- **硬件与系统**: CPU `{0}` | 内存 `{1}` | OS `{2}`",
                string.IsNullOrEmpty(m.CpuBrand) ? "未知" : m.CpuBrand,
                string.IsNullOrEmpty(m.PhysicalMemory) ? "未知" : m.PhysicalMemory,
                string.IsNullOrEmpty(m.OsVersion) ? "未知" : m.OsVersion));
            sb.AppendLine(string.Format("- **显卡与驱动**: `{0}` ({1} MB VRAM) | 驱动 `{2}`{3}{4}",
                string.IsNullOrEmpty(m.RealGpu) ? "未知" : m.RealGpu,
                m.DedicatedVramMb.HasValue ? m.DedicatedVramMb.Value.ToString() : "?",
                string.IsNullOrEmpty(m.GpuDriverVersion) ? "未知" : m.GpuDriverVersion,
                m.IsGpuSpoofed ? string.Format(" | D3D12识别名 `{0}`", m.D3D12Adapter) : "",
                !string.IsNullOrEmpty(m.DlssPreset) ? (" | DLSS Preset " + m.DlssPreset) : ""));
            sb.AppendLine(string.Format("- **核心与 GC 拓扑**: `-corelimit={0}` | UE4 `Cores={1}` | TaskGraph `{2}` | **GC 并发线程 `NT={3}`** | 硬锁核报错(0057): `{4}` 次{5}",
                m.CoreLimit.HasValue ? m.CoreLimit.Value.ToString() : "无",
                m.ReportedCores.HasValue ? m.ReportedCores.Value.ToString() : "?",
                m.TaskGraphTotalThreads.HasValue ? m.TaskGraphTotalThreads.Value.ToString() : "?",
                m.EffectiveGcThreads.HasValue ? m.EffectiveGcThreads.Value.ToString() : "?",
                m.AffinityError0057Count,
                m.InvalidFullWidthFlags.Count > 0 ? (" | ⚠全角等号失效: " + string.Join(",", m.InvalidFullWidthFlags)) : ""));

            if (st != null)
            {
                sb.AppendLine(string.Format("- **GC 停顿 ({0}, N={1})**: P50 **`{2:F2} ms`** | P90 `{3:F2} ms` | Max `{4:F2} ms`",
                    s.PrimaryStatsScopeTag, st.Count, st.P50, st.P90, st.Max));
            }
            if (s.GameFpsStats != null)
            {
                sb.AppendLine(string.Format("- **局内估算 FPS**: 均值 `{0:F1}` | P10 低帧 `{1:F1}` | 覆盖 `{2:F0}s`",
                    s.GameFpsStats.Mean, s.GameFpsStats.P10Low, s.GameFpsStats.TotalTrackedSeconds));
            }

            if (m.AllLogEnabled)
            {
                sb.AppendLine(string.Format("- **大卡顿与微卡顿**: 实战真实大卡顿 (Jank) `{0}` 次 | 稳态逐帧微卡顿 `>=25ms` `{1}` 次（非 GC `{2}` 次，`>=50ms` `{3}` 次）| 外设断连 `{4}` / Wwise移除 `{5}`",
                    s.CombatRealJankCount, s.SteadyFrameSpikeCount, s.SteadyNonGcFrameSpikeCount, s.FrameSpike50MsCount,
                    m.AudioDisconnectCount, m.AkAudioRemovalCount));
            }
            else
            {
                sb.AppendLine(string.Format("- **大卡顿与微卡顿**: 实战真实大卡顿 (Jank) `{0}` 次 | 逐帧微卡顿 `>=25ms`: **未采集（当前为标准日志，不包含逐帧耗时，严禁当成 0 次）** | 外设断连 `{1}` / Wwise移除 `{2}`",
                    s.CombatRealJankCount, m.AudioDisconnectCount, m.AkAudioRemovalCount));
            }

            if (m.EffectiveStreamingPoolMb.HasValue || !string.IsNullOrEmpty(m.EffectiveTextureQualityLabel))
            {
                string poolFlag = m.HasTextureStreamingPoolMismatch
                    ? " [⚠ 900MB封顶错配]"
                    : (m.HasLowTexture80MbTrap ? " [⚠ 低纹理80MB池过窄]" : "");
                string meshPart = m.EffectiveMeshStreamingPoolMb.HasValue
                    ? (m.EffectiveMeshStreamingPoolMb.Value < 0 ? " | 网格池不限" : string.Format(" | 网格池受限 {0}MB", m.EffectiveMeshStreamingPoolMb.Value))
                    : "";
                string afPart = m.EffectiveMaxAnisotropy.HasValue ? string.Format(" | 纹理过滤 {0}x", m.EffectiveMaxAnisotropy.Value) : "";
                string strFlag = m.HasLowStreamingReverseOpt
                    ? string.Format(" | ⚠流送设低反向优化(贴花多线程=关, 保底{0}MB, 卸载{1}张/帧)", m.StreamingMinTotalBudgetMb ?? 230, m.MaxUnloadTexturesPerTick ?? 15)
                    : "";
                sb.AppendLine(string.Format("- **纹理与流送池**: 纹理档位 `{0}` | 实际纹理流送池 `{1} MB`{2}{3}{4}{5} | 流送节流 `{6:N0}` 次 | RT 渲染目标池峰 `{7} MB` (独立于纹理流送池，新建 {8} 次)",
                    m.EffectiveTextureQualityLabel ?? "未知",
                    m.EffectiveStreamingPoolMb.HasValue ? m.EffectiveStreamingPoolMb.Value.ToString() : "?",
                    poolFlag, meshPart, afPart, strFlag,
                    m.StreamThrottleCount, m.MaxRenderTargetPoolMb, m.RenderTargetCreateNewCount));
            }

            if (s.ShaderStutter != null)
            {
                var sh = s.ShaderStutter;
                var cacheBits = new List<string>();
                if (sh.OverallProgressPct.HasValue)
                    cacheBits.Add(string.Format("引擎自检预热总进度 `{0}%`{1}", sh.OverallProgressPct.Value, sh.OverallProgressPct.Value < 80 ? " (**⚠ 预热严重残缺!**)" : (sh.OverallProgressPct.Value < 100 ? " (仅后台收尾)" : "")));
                if (sh.PsoLaunchPrecompileCompleted)
                    cacheBits.Add("本局已完成全量预编译");
                if (sh.PrecompilePsoInLaunch.HasValue)
                    cacheBits.Add("启动预编译 `" + (sh.PrecompilePsoInLaunch.Value ? "true" : "false") + "`");
                if (sh.MapLoadPsoPrecompileSec.HasValue && sh.MapLoadPsoPrecompileSec.Value >= 30.0)
                    cacheBits.Add(string.Format("进图读条现场预编译 `{0:F1}s`", sh.MapLoadPsoPrecompileSec.Value));
                if (sh.DxCacheSizeKb.HasValue)
                    cacheBits.Add(string.Format("DXCache `{0:F1} MB`", sh.DxCacheSizeKb.Value / 1024.0));
                if (!string.IsNullOrEmpty(sh.NvDriverCacheState))
                    cacheBits.Add("NV驱动缓存状态 `" + sh.NvDriverCacheState + "`");
                string cachePrefix = cacheBits.Count > 0 ? (string.Join(" | ", cacheBits) + " | ") : "";

                if (sh.IsAllLogAvailable)
                {
                    sb.AppendLine(string.Format("- **着色器 (PSO) 核算**: `{0}` | {8}表外稳态新 PSO `{1}` 个（{2:F1}/10分）| 着色器尖峰 `{3}` 次（累计 `{4:F0}ms` / 峰 `{5:F0}ms`，占全卡顿 `{6:F1}%` 耗时 / 非GC `{7:F1}%` 耗时）",
                        sh.BadgeText, sh.SteadyNewPsoCount, sh.SteadyPsoPer10Min, sh.PsoSpikeCount, sh.PsoSpikeTotalMs, sh.PsoSpikeMaxMs,
                        sh.SpikeMsShareOfAllPct, sh.SpikeMsShareOfNonGcPct, cachePrefix));
                    if (sh.IsCacheIncomplete)
                        sb.AppendLine("  - **⚠ 重点提醒 AI**：当前着色器缓存明显残缺（总进度 `< 80%` 或缓存文件失效且本局未完成重建），丢失缓存后官方预编译表内的着色器会在进图读条和局内后台静默重编，不会刷屏“表外新 PSO”，建议在游戏设置里重新编译着色器跑到 100%！");
                }
                else if (sh.IsCacheIncomplete)
                {
                    sb.AppendLine(string.Format("- **着色器 (PSO) 核算**: **`{0}`** | {1}标准日志已直接实证缓存残缺（表外 PSO 尖峰未采集）", sh.BadgeText, cachePrefix));
                    sb.AppendLine("  - **⚠ 重点提醒 AI**：虽然当前是标准日志，但引擎自检已直接实证预热进度 `< 80%` / 缓存文件失效且本局未完成重建，建议玩家在游戏设置里重新编译着色器跑到 100%！");
                }
                else
                {
                    sb.AppendLine(string.Format("- **着色器 (PSO) 核算**: {0}表外运行时新 PSO **未采集（当前为标准日志，不包含局内表外 PSO 编译记录，严禁将其误判为“0 次”或“绝对无着色器卡顿”！）**", cachePrefix));
                }
            }

            if (s.PeriodicStutter != null)
            {
                var ps = s.PeriodicStutter;
                sb.AppendLine(string.Format("- **非 GC 周期性卡顿**: `{0}` | PureWait `{1}` 次 ({2:F1}/分, 占比 {3:F2}%) | 外部阻塞 Jank `{4}` 次",
                    ps.BadgeText, ps.PureWaitCount, ps.PureWaitPerMin, ps.PureWaitRatioPct, ps.ExternalWaitJankCount));
            }

            if (s.AcePbcStorm != null && s.AcePbcStorm.Detected)
            {
                sb.AppendLine(string.Format("- **⚠ 启动 3–5 分钟冷启动风暴**: {0}", s.AcePbcStorm.Summary));
            }

            if (s.Diagnosis != null && s.Diagnosis.Findings.Count > 0)
            {
                sb.AppendLine("- **工具已命中诊断要点**:");
                int maxF = includeVerboseDetails ? 10 : 6;
                for (int i = 0; i < Math.Min(maxF, s.Diagnosis.Findings.Count); i++)
                {
                    var f = s.Diagnosis.Findings[i];
                    sb.AppendLine(string.Format("  - [{0}] {1}", f.Severity, f.Title));
                }
            }

            if (includeVerboseDetails)
            {
                var topJanks = s.JankEvents.Where(j => j.IsCombatRealJank).OrderByDescending(j => j.JankDurationMs).Take(8).ToList();
                if (topJanks.Count > 0)
                {
                    sb.AppendLine("- **Top 实战大卡顿 (Found Jank)**:");
                    foreach (var j in topJanks)
                    {
                        sb.AppendLine(string.Format("  - `{0}` [{1}] 总长 `{2:F0}ms` (最慢线程 `{3:F1}ms`) -> {4}",
                            j.TimestampText, j.DisplayStage, j.JankDurationMs, j.MaxThreadMs, j.CorrelatedCulprit));
                    }
                }
                var topHeavy = s.HeavyTaskSummaries.Where(h => h.GameCount > 0).Take(8).ToList();
                if (topHeavy.Count > 0)
                {
                    sb.AppendLine("- **Top 非 GC 实战阻塞模块**:");
                    foreach (var h in topHeavy)
                    {
                        sb.AppendLine(string.Format("  - `{0}` ({1}): 实战 `{2}` 次 | 累计 `{3:F0}ms` | 峰值 `{4:F1}ms`",
                            TaskLocalizer.TranslateTask(h.TaskKey), h.TaskKey, h.GameCount, h.GameTotalMs, h.GameMaxMs));
                    }
                }
            }
            sb.AppendLine();
        }

        private static void AppendScenarioPlaybook(StringBuilder sb, SessionResult s, AgentPromptScenario scenario, bool useLocalApi)
        {
            sb.AppendLine("## 三、本场景专项排查剧本");
            switch (scenario)
            {
                case AgentPromptScenario.ExternalWpr:
                    sb.AppendLine("当前高度疑似**非 GC 外部阻塞 / 周期性抽帧 / 启动第 3–5 分钟冷启动风暴**（游戏引擎主线程很快，但帧间被外部进程、硬件轮询、内核 DPC 或进程内隐藏线程卡死）。请按 **两轮取证法** 定位真凶：");
                    sb.AppendLine();
                    sb.AppendLine("### 第一轮（低开销只读环境排查，无需重启游戏）");
                    sb.AppendLine("1. **检查高危后台软件进程与叠加层**：核查本机是否运行 **游戏加加 (`GamePP` — 头号 481s / 高频抽帧元凶)**、WeGame 悬浮窗、NVIDIA App Overlay、动态壁纸、远控软件虚拟显卡驱动、RGB 灯控套件、MSI Afterburner（仅检查是否误勾 `GPU Power (W)` / 电压轮询；小飞机不勾功耗轮询一般不抽帧）。");
                    sb.AppendLine("2. **核查 USB / 音频热拔插与系统电源**：检查设备管理器/事件日志中的 USB/无线耳机断连、电源计划（是否平衡/核心停放）、内核隔离（内存完整性）。");
                    sb.AppendLine("3. **若日志未开 `-alllog`**：建议用户临时加 `-alllog -LOCALLOGTIMES` 打 1 局后通过工具复检，确认精确秒级周期或 `+170s~+310s` 启动风暴窗口。");
                    sb.AppendLine();
                    sb.AppendLine("### 第二轮（若第一轮未能直接定位，执行 WPR / ETW 内核与用户栈精准抓凶）");
                    sb.AppendLine("1. 以管理员权限运行只读 WPR 采样（**锁定卡顿爆发的 30 秒窗口**，例如启动后 `+175s ~ +205s`，或周期卡顿活跃期）：");
                    sb.AppendLine("   - `wpr -start CPU -filemode` → 等待 30 秒复现卡顿 → `wpr -stop DeltaForce_capture.etl`");
                    sb.AppendLine("2. 使用 `ETWAnalyzer` / `wpaexporter` / `xperf` 离线导出 `DeltaForceClient-Win64-Shipping.exe` 的 CPU Sampled 线程+叶模块归因与 `CSwitch` 调度统计，重点核查：");
                    sb.AppendLine("   - 进程内是否存在匿名高占用线程（如 `ACE-PBC-Game64.dll` `.qvm0` 热点、或 `D3D Background Thread 0-3` / `nvgpucomp64.dll` 并发编译）；");
                    sb.AppendLine("   - 注意 UE4 主线程 `GameThread` 在 ETW 中常被 CEF 改名为 `CrBrowserMain`，请结合 `RenderThread 1` / `RHIThread` / `D3D12SubmissionThread` 对比窗口前后单帧耗时变化；");
                    sb.AppendLine("   - 核查外部进程、杀软过滤驱动及 `nvlddmkm.sys / dxgkrnl.sys` DPC 占比，彻底洗清无辜组件。");
                    break;

                case AgentPromptScenario.GcCpu:
                    sb.AppendLine("当前重点排查 **30 秒周期 GC 延迟与 CPU 线程调度**：");
                    sb.AppendLine("1. **先查语法与锁核雷区**：确认启动项是否误用中文全角等号（`-corelimit＝`），确认是否运行了 Process Lasso 并对游戏主进程设置了**硬亲和性锁核（触发 `ErrorCode: 0057` 导致自旋锁车队效应）**——如有必须立刻解除硬锁核，改用软 CPU 集合或默认调度。");
                    sb.AppendLine("2. **按 CPU 架构核对 `-corelimit=` 黄金法则**：");
                    sb.AppendLine("   - **AMD 双 CCD（如 9950X3D / 9955HX / 7950X3D）**：避免 26–32 线程跨 CCD 争抢，优先对比 `-corelimit=8` / `11` / `16`（视模式与实测 P50/P95 选最优）；");
                    sb.AppendLine("   - **AMD 单 CCD（如 7800X3D / 5600X）**：一般无需硬压过低（切勿设 6/8 把 GC 砍到 3–4 线程）；");
                    sb.AppendLine("   - **Intel 大小核**：警惕 **Win10 下既关 E 核又关超线程（变成 `8P8T`）导致实战缺核掉 Low 帧**！Win10 推荐 `8P16T` 配 `-corelimit=10~12`；Win11 23H2/24H2 可测「开 E 核 + 关超线程」让 ITD 把游戏稳锁纯大核。");
                    sb.AppendLine("3. **检查硬件降频与内存换页**：核查 CPU 实时频率、温度、电源计划（卓越性能）与物理内存占用（16GB 机易触发 `OnTrimMemory` 强制长 GC）。");
                    break;

                case AgentPromptScenario.ShaderVram:
                    sb.AppendLine("当前重点排查 **着色器 (PSO) 编译尖刺、900 MB 纹理流送池封顶与显卡驱动/缓存问题**：");
                    sb.AppendLine("1. **核查纹理质量与流送池阶梯（实测底层规律，切勿盲目调低或拉满）**：");
                    sb.AppendLine("   - **极致/极限 (`Level 4/9`)**：纹理流送池硬封顶在 **900 MB**（即使 32GB 显卡也一样），大贴图挤小池易引发高频节流和舔包微卡；");
                    sb.AppendLine("   - **低 (`Level 0`) 也有反直觉雷区**：会把纹理池直接砍成 **80 MB** 且把模型网格流送池锁死 **150 MB**（仅适合 4GB 极小显存保底，8GB+ 显卡不要选「低」）；");
                    sb.AppendLine("   - **最佳甜点**：8GB+ 显卡推荐「纹理质量 = **高**」（给足 680–1000 MB 池且解除网格池限制），4–6GB 显存选「中」；「纹理过滤」只改各向异性过滤（1x/4x/8x/16x），不吃流送池且几乎零掉帧，建议高/极高/极致；**「纹理流送」切勿设「低」（低档会关闭贴花多线程 `r.Decal.ParallelBuildVisible=0`、把保底预算压到 230 MB、每帧仅卸 15 张旧贴图且时间片仅 0.3ms），推荐「高」或「极高」（极高档还额外开启贴花实例化合批且不遮挡视野）**。");
                    sb.AppendLine("2. **按两套红线界限决定是否重预热着色器**：");
                    sb.AppendLine("   - **红线 A（明显预热残缺，标准日志和 `-alllog` 都能直接实证）**：仅当引擎上报预热总进度 **`< 80%`**，或 `PSOCacheFileInvalid=true` 且本局未完成重建时，才建议在游戏设置里重新编译着色器并等跑到 100%（`80%–99%` 多为高画质后台收尾，只需提示挂机收尾，不必惊慌重编；若本局已完成全量预编译且达 `100%`，启动快照里的 `PSOVersionInvalid` 视为已自愈）；");
                    sb.AppendLine("   - **红线 B（表外运行时着色器真实造成卡顿，仅 `-alllog` 采集）**：**纯表外新 PSO 数量（哪怕首局 30–50 个）只要没造成卡顿就不要判红线！** 仅当稳态着色器尖峰 `>= 6` 次、或单次 `>= 100 ms`、或 `>= 4` 次且占非 GC 耗时 `>= 25%`、或关联 `>= 3` 次实战大卡顿（Jank）时，再建议老图第 2 局仍超标才清理重预热；");
                    sb.AppendLine("   - 未触及红线时**严禁乱清健康缓存**（清了反而会让接下来 2–3 局冷编译变卡）；若为标准日志且进度 `>= 80%`，如实告知“预热进度正常/接近完成，标准日志未记录表外新 PSO 明细”；");
                    sb.AppendLine("   - **N 卡控制面板「着色器缓存大小」务必保持「驱动程序默认值」（日志中应为 `DriverDefault`）**，切勿改成 10GB、无限制或关闭（实测改动默认值容易引起抽帧）。");
                    sb.AppendLine("3. **621.x 驱动与闪屏核查**：若驱动为 NVIDIA `621.x` 且存在 DLSS 覆盖，仅在玩家实际遇到闪屏/黑屏时核查驱动覆盖或着色器缓存，正常时不建议折腾换驱动。");
                    break;

                case AgentPromptScenario.WebChat:
                    sb.AppendLine("由于你当前处于**网页对话环境（无本机命令行执行权限）**，请直接基于上方已附带的 `XiaoXiDeltaGC v3.0` 完整体检数据与 Top 卡顿事件：");
                    sb.AppendLine("1. 用大白话排出 **前 1–3 个最可能的真实卡顿原因**（清楚说明哪些是日志实测看到的、哪些是推测，未采集的项目不要瞎猜）；");
                    sb.AppendLine("2. 逐条给出**玩家自己 3 分钟内就能完成的安全排查与验证步骤**（写清游戏里点哪里、怎么改）；");
                    sb.AppendLine("3. 若当前为标准日志且需要更深数据，简要说明可临时加 `-alllog -LOCALLOGTIMES` 打 1 局后导入复测（测完再删）。");
                    break;

                case AgentPromptScenario.RemoteForensic:
                    sb.AppendLine("你是对方玩家电脑上的本地 AI Agent，正在协助远程排查《三角洲行动》的偶发/机器专属大卡顿。请严格按以下只读清单执行，并将结果打包回传：");
                    sb.AppendLine("1. **先采集静态环境快照（100% 只读）**：OS 精确版本（Build）、CPU 型号与 BIOS 启用核心/超线程数、显卡与驱动版本、物理内存容量、电源计划、后台常驻监控/叠加层/杀软/录屏进程列表（重点核查是否有游戏加加 `GamePP`、远控虚拟显卡、微星小飞机功耗监控、WeGame/NV Overlay）。");
                    sb.AppendLine("2. **若本机已运行 XiaoXiDeltaGC**：直接请求 `GET http://127.0.0.1:19731/api/v1/session/current` 与 `/api/v1/report/markdown`，保存结构化体检 JSON 与 Markdown 报告。");
                    sb.AppendLine("3. **若存在日志无法解释的帧间纯等待/特定时间窗风暴**：以管理员只读执行 30 秒 `wpr -start CPU -filemode` 覆盖卡顿爆发窗口，离线导出 `DeltaForceClient-Win64-Shipping.exe` 的线程+叶模块 CPU 归因 JSON（`etw_thread_module_analysis.json`）与 `CSwitch` 调度 CSV（`thread_sched_stats.csv`），与同局游戏日志对齐时间戳后一起回传。");
                    break;

                default: // General
                    sb.AppendLine("请结合本软件体检数据与本机系统环境，执行 **全科大卡顿排查闭环**：");
                    if (useLocalApi)
                    {
                        sb.AppendLine("1. **拉取完整数据**：调用本机 API 读取当前会话全量 JSON，先分清当前是标准日志还是完整日志（`-alllog`），再确认哪一类卡顿占主导。");
                    }
                    else
                    {
                        sb.AppendLine("1. **先定性主凶**：根据上方实测摘要，先判定主凶属于「30s GC / 线程调度」「外部周期阻塞」「ACE-PBC 3-5 分钟风暴」「外设断连」「着色器 PSO」还是「900MB 纹理流送池」。");
                    }
                    sb.AppendLine("2. **只读核查本机系统环境**：检查电源计划、游戏加加 (`GamePP`) 等监控/叠加层、Process Lasso 硬锁核、USB 无线接收器供电及游戏内纹理/画质设置（注意：N 卡着色器缓存大小保持驱动默认即可，切勿改为 10GB/无限制）。");
                    sb.AppendLine("3. **若发现无法由日志解释的高占比外部阻塞**：引导用户做一次 30 秒只读 WPR (`CPU -filemode`) 抓包，锁死具体卡顿来源。");
                    sb.AppendLine("4. **给出可验证的调整方案**：每次只改 1 个最关键的设置，改完打一局再用工具对比是否真正变流畅。");
                    break;
            }
            sb.AppendLine();
        }

        private static void AppendKnownStutterChecklist(StringBuilder sb)
        {
            sb.AppendLine("## 四、已知 9 大卡顿源速查表（请勿遗漏或误判）");
            sb.AppendLine("1. **30s 周期 GC / 核心调度**：AMD 双 CCD 未限核、`-corelimit` 过低（≤8 把 GC 砍到 3-5 线程）、中文全角等号 `＝` 失效、Process Lasso 硬锁核 `ErrorCode: 0057`、Win10 下 `8P8T`（关 E 核又关超线程）缺核。");
            sb.AppendLine("2. **第三方监控 / 叠加层阻塞**：**游戏加加 (`GamePP`)** 是实证头号周期抽帧（含 ~481s 定时大掉帧）元凶；MSI Afterburner 本体一般不抽帧，仅需取消勾选 `GPU Power(W)/电压` 轮询。");
            sb.AppendLine("3. **ACE-PBC 启动 3–5 分钟冷启动风暴**：`ACE-PBC-Game64.dll`（`.qvm0`）启动后 `+170s~+310s` 单核满载并引发超线程同核干扰，第 5 分钟后自愈；**严禁篡改 ACE**，等过前 5 分钟即可。");
            sb.AppendLine("4. **音频 / USB 外设周期断连**：无线耳机 2.4GHz 接收器反复触发 `code:33026/33025` 或 Wwise 移除，同步卡死主线程 180–350 ms。");
            sb.AppendLine("5. **着色器 (PSO) 缓存残缺与现场编译**：① 仅当引擎上报预热总进度 **`< 80%`**（或缓存文件失效且本局未完成重建）时，才直接定性为“着色器缓存残缺”，建议重新编译跑到 100%（`80%–99%` 仅后台收尾，不必惊慌；启动快照 `PSOVersionInvalid/GPUDriverVersionInvalid=true` 若本局已跑到 100% 或已完成全量预编译则视为已自愈）；② `-alllog` 实测中**不要只看表外新 PSO 数量就让玩家清缓存**，仅在真实尖峰 `>= 6` 次、单次 `>= 100ms`、`>= 4` 次且占非GC耗时 `>= 25%`、或关联 `>= 3` 次 Jank 时才建议重预热，绿线/观察区严禁乱清；③ **N 卡控制面板「着色器缓存大小」务必保持「驱动程序默认值」，不要改为 10GB、无限制或关闭（易引发抽帧）**。");
            sb.AppendLine("6. **纹理池与画质底层规律（勿盲目全低或拉满）**：① 极致/极限纹理(`Level 4/9`)在 32GB 卡上也被封顶 900 MB 池，舔包易微卡；② 纹理设「低(`Level 0`)」反而把池子砍成 80–180 MB、网格池锁死 150 MB（8GB+卡勿选低）；**8GB+卡最稳设「高」(680–1000 MB+网格不限)，4–6GB卡设「中」**；③ **「纹理流送」千万别设「低」**（低档是反向优化：会关闭贴花多线程 `r.Decal.ParallelBuildVisible=0`、保底预算压成 230 MB、卸载压成 15 张/帧、时间片 0.3ms），推荐 **「高」或「极高」**（极高档额外开贴花合批且零视野遮挡，极致/极限预算仍封顶 900 MB）；④「纹理过滤」几乎零掉帧，可开高/极高/极致；⑤「场景视野/视距」开到极高/极限会把虚拟纹理池放大 **4x–5x** 且加剧 900 MB 纹理池占用（极限还锁 `LOD 0.2` 吃 CPU），建议「低」或最多「高」；⑥ 阴影+阴影分辨率、体积雾(极限64倍体素)、反射、光追AO、粒子极限均建议全「低」。");
            sb.AppendLine("7. **物理显存爆满 (>90%) / 内存换页**：后台浏览器硬解、录屏或 16GB 物理内存爆满触发 `OnTrimMemory` 强制长 GC。");
            sb.AppendLine("8. **DX12 全屏与 Reflex 误区**：三角洲是 DX12，无边框全屏默认走硬件独立翻转（禁用全屏优化对 DX12 无效；但录屏/叠加层会打断独立翻转）。");
            sb.AppendLine("9. **`-alllog` 未关**：排查结束后务必移除 `-alllog`（常开会增加 ~2.3 ms GC 开销并写出数 GB 日志拖累磁盘 I/O）。");
            sb.AppendLine();
        }

        private static void AppendOutputContract(StringBuilder sb, AgentPromptScenario scenario)
        {
            sb.AppendLine("## 五、输出风格与格式要求（务必让普通玩家一眼看懂！）");
            sb.AppendLine("- **语言风格**：面向普通玩家，全程使用**简洁大白话 + 短句列点**，结论先行；**不要输出 10 行以上的术语大表，不要把 API 路径、`Tier-1/Tier-2`、`r.Streaming.PoolSize`、`m.StreamingLevelIndex`、`PerfGear`、`PureWait`、`[Elevated]` 等程序内部词直接甩给玩家**（如确需提及，请翻译成中文白话）。");
            sb.AppendLine("- **请严格按以下 4 个简短小节回复**：");
            sb.AppendLine("  1. **一句话结论**：直接说清现在有没有大问题、最主要的原因是什么、哪些指标其实是正常的（未采集的项目直接说“当前标准日志没记录，不能下定论”）；");
            sb.AppendLine("  2. **建议怎么调（最多 1–3 步，按重要程度排）**：每步只写「去哪改 → 改成啥 → 预期改善什么手感」，改完怎么用工具确认有效；");
            if (scenario == AgentPromptScenario.ExternalWpr || scenario == AgentPromptScenario.RemoteForensic)
            {
                sb.AppendLine("  3. **若需深度抓包**：给出可直接复制执行的只读命令与回传清单；");
            }
            else
            {
                sb.AppendLine("  3. **这些别乱动（避坑，3–5 条短句）**：直接提醒哪些不要瞎折腾（例如：不要改 N 卡着色器缓存默认值、不要乱清缓存、不要删改反作弊、不要套用玄学优化）；");
            }
            sb.AppendLine("  4. **关键体检数据速览（仅 4–6 行人话版）**：只列出最核心的几项实测数字（平均帧率、30 秒周期卡顿耗时、大卡顿次数、纹理档位与流送状态等），并用「实测看到 / 推测」自然标明依据。");
        }
    }
}
