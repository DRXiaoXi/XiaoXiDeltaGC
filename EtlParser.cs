using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace XiaoXiDeltaGC
{
    internal static class EtlParser
    {
        private static readonly Guid ProcessGuid = new Guid("3d6fa8d0-fe05-11d0-9dda-00c04fd7ba7c");
        private static readonly Guid ThreadGuid = new Guid("3d6fa8d1-fe05-11d0-9dda-00c04fd7ba7c");
        private static readonly Guid ImageGuid = new Guid("2cb15d1d-5fc1-11d2-abe1-00a0c911f518");
        private static readonly Guid PerfGuid = new Guid("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
        private static readonly Guid DxgGuid = new Guid("802ec45a-1e99-4b83-9920-87c98277ba9d");
        private const string GameName = "DeltaForceClient-Win64-Shipping.exe";
        private const int MaxCpus = 128;

        private struct ImgRange : IComparable<ImgRange>
        {
            public ulong Base;
            public ulong End;
            public string Name;
            public int CompareTo(ImgRange other)
            {
                if (Base < other.Base) return -1;
                if (Base > other.Base) return 1;
                return 0;
            }
        }

        private sealed class ProcInfo
        {
            public int Pid;
            public int ParentPid;
            public string Name;
            public long FirstTs;
        }

        private sealed class WaitInfo
        {
            public long OutTs;
            public byte OutState;
            public byte WaitReason;
            public int OutCpu;
            public int WakerTid;
            public long ReadyTs;
        }

        private sealed class SysRunInfo
        {
            public long InTs;
            public int NvSamplesInSlice;
        }

        private sealed class GameRunInfo
        {
            public long InTs;
            public int Win32kSamplesInSlice;
        }

        private sealed class SuspendRaw
        {
            public long Ts;
            public double DurationMs;
            public int Tid;
            public int WakerTid;
            public string WakerName;
            public string WakerModule;
        }

        private static bool IsStackWalkGuid(Guid g)
        {
            byte[] b = g.ToByteArray();
            return b[0] == 0x46 && b[1] == 0xfe && b[2] == 0xf2 && b[3] == 0xde;
        }

        private static bool IsValidFileTime(long ft)
        {
            return ft > 116444736000000000L && ft < 2650467743999999999L;
        }

        public static WprReport Parse(string path, CancellationToken token, Action<int> progress)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                throw new FileNotFoundException("ETL 文件不存在", path);

            string fullPath = Path.GetFullPath(path);
            WprReport r = new WprReport();
            r.SourcePath = fullPath;

            // ============================================================
            // PASS 1 (0..35%): Metadata pre-scan (Memory-mode DCEnd safe!)
            // Collect ALL Process(1/3/4), Thread(1/3/4), Image(3/4/10),
            // DPC zero-point calibration offset, and trace time span BEFORE
            // analyzing a single CSwitch / SampledProfile / StackWalk.
            // ============================================================
            Dictionary<int, ProcInfo> procs = new Dictionary<int, ProcInfo>();
            Dictionary<int, int> tidPid = new Dictionary<int, int>();
            Dictionary<int, ulong> tidWin32Start = new Dictionary<int, ulong>();
            Dictionary<ulong, ImgRange> kernelImgMap = new Dictionary<ulong, ImgRange>();
            Dictionary<int, Dictionary<ulong, ImgRange>> procImgMaps = new Dictionary<int, Dictionary<ulong, ImgRange>>();
            Dictionary<int, long> gamePidSwitchCount = new Dictionary<int, long>();

            long minFt = long.MaxValue, maxFt = long.MinValue;
            long dpcMinBaseOffset = long.MaxValue;
            int dpcRawCount = 0;
            long pass1Events = 0;
            int maxCpuSeen = 0;
            Exception cbError = null;

            RunTracePass(fullPath, token, delegate(ref EtlNative.EVENT_RECORD ev)
            {
                try
                {
                    pass1Events++;
                    if ((pass1Events & 131071) == 0 && progress != null)
                        progress((int)Math.Min(35, pass1Events / 250000));

                    long ts = ev.EventHeader.TimeStamp;
                    if (IsValidFileTime(ts))
                    {
                        if (ts < minFt) minFt = ts;
                        if (ts > maxFt) maxFt = ts;
                    }

                    int cpuIdx = ev.BufferContext.ProcessorIndex;
                    if (cpuIdx < MaxCpus && cpuIdx > maxCpuSeen) maxCpuSeen = cpuIdx;

                    if (ev.UserData == IntPtr.Zero || ev.UserDataLength == 0) return;
                    Guid g = ev.EventHeader.ProviderId;
                    byte op = ev.EventHeader.Opcode;
                    int len = ev.UserDataLength;

                    if (g == ProcessGuid && (op == 1 || op == 3 || op == 4) && len >= 36)
                    {
                        int pid = Marshal.ReadInt32(ev.UserData, 8);
                        int ppid = Marshal.ReadInt32(ev.UserData, 12);
                        string name = ReadAsciiExeName(ev.UserData, len, 32);
                        if (pid == 4 && name.Length == 0) name = "System";
                        if (pid > 0 && name.Length > 0)
                        {
                            ProcInfo existing;
                            if (!procs.TryGetValue(pid, out existing) || op == 1 || op == 3)
                            {
                                procs[pid] = new ProcInfo { Pid = pid, ParentPid = ppid, Name = name, FirstTs = ts };
                            }
                            if (op == 1 && IsGameName(procs, ppid))
                            {
                                if (name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)) r.GameSpawnedPowershellCount++;
                                else if (name.Equals("nvidia-smi.exe", StringComparison.OrdinalIgnoreCase)) r.GameSpawnedNvidiaSmiCount++;
                            }
                        }
                        return;
                    }

                    if (g == ThreadGuid)
                    {
                        if ((op == 1 || op == 3 || op == 4) && len >= 8)
                        {
                            int pid = Marshal.ReadInt32(ev.UserData, 0);
                            int tid = Marshal.ReadInt32(ev.UserData, 4);
                            if (pid >= 0 && tid > 0)
                            {
                                int prevPid;
                                bool hasPrev = tidPid.TryGetValue(tid, out prevPid);
                                // Prefer game PID or initial DCStart/Start over later recycled TIDs
                                if (!hasPrev || IsGameName(procs, pid) || (op != 4 && !IsGameName(procs, prevPid)))
                                {
                                    tidPid[tid] = pid;
                                    if (len >= 56)
                                    {
                                        ulong wp = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 48));
                                        if (wp != 0) tidWin32Start[tid] = wp;
                                    }
                                }
                            }
                        }
                        else if (op == 36 && len >= 16)
                        {
                            int newTid = Marshal.ReadInt32(ev.UserData, 0);
                            int p;
                            if (tidPid.TryGetValue(newTid, out p) && IsGameName(procs, p))
                            {
                                long cnt; gamePidSwitchCount.TryGetValue(p, out cnt); gamePidSwitchCount[p] = cnt + 1;
                            }
                        }
                        return;
                    }

                    if (g == ImageGuid && (op == 3 || op == 4 || op == 10) && len >= 56)
                    {
                        ulong imgBase = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 0));
                        ulong imgSize = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 8));
                        int pid = Marshal.ReadInt32(ev.UserData, 16);
                        if (imgBase == 0 || imgSize == 0) return;
                        string name = ReadUtf16PathBase(ev.UserData, len, 40);
                        if (name.Length == 0) return;
                        ImgRange range = new ImgRange { Base = imgBase, End = imgBase + imgSize, Name = name };
                        if (imgBase >= 0xFFFF800000000000UL || pid == 0 || pid == 4)
                        {
                            kernelImgMap[imgBase] = range;
                        }
                        else
                        {
                            Dictionary<ulong, ImgRange> pm;
                            if (!procImgMaps.TryGetValue(pid, out pm))
                            {
                                pm = new Dictionary<ulong, ImgRange>();
                                procImgMaps[pid] = pm;
                            }
                            pm[imgBase] = range;
                        }
                        return;
                    }

                    if (g == PerfGuid && (op == 66 || op == 67 || op == 68) && len >= 16)
                    {
                        dpcRawCount++;
                        long initTime = Marshal.ReadInt64(ev.UserData, 0);
                        long diff = ts - initTime;
                        if (diff > 0 && diff < dpcMinBaseOffset) dpcMinBaseOffset = diff;
                    }
                }
                catch (Exception ex) { if (cbError == null) cbError = ex; }
            });

            if (cbError != null) throw new IOException("ETW Pass 1 元数据解析失败：" + cbError.Message, cbError);
            if (pass1Events == 0) throw new InvalidDataException("ETL 中没有可读取的 ETW 事件");

            // Build sorted binary-search image tables
            ImgRange[] kernelImgs = kernelImgMap.Values.ToArray();
            Array.Sort(kernelImgs);
            Dictionary<int, ImgRange[]> procImgs = new Dictionary<int, ImgRange[]>();
            foreach (KeyValuePair<int, Dictionary<ulong, ImgRange>> kv in procImgMaps)
            {
                ImgRange[] arr = kv.Value.Values.ToArray();
                Array.Sort(arr);
                procImgs[kv.Key] = arr;
            }

            // Pick primary Delta Force PID (highest switch count, fallback to any matching process)
            int gamePid = 0;
            long bestGameSw = -1;
            foreach (KeyValuePair<int, ProcInfo> kv in procs)
            {
                if (!kv.Value.Name.Equals(GameName, StringComparison.OrdinalIgnoreCase)) continue;
                long sw = 0; gamePidSwitchCount.TryGetValue(kv.Key, out sw);
                if (sw > bestGameSw) { bestGameSw = sw; gamePid = kv.Key; }
            }

            bool processLassoRunning = false;
            foreach (ProcInfo p in procs.Values)
            {
                if (p.Name.Equals("ProcessGovernor.exe", StringComparison.OrdinalIgnoreCase)
                    || p.Name.Equals("ProcessLasso.exe", StringComparison.OrdinalIgnoreCase))
                {
                    processLassoRunning = true;
                    break;
                }
            }

            // Determine trace logical core count (max of seen CPU+1 and local machine if same)
            int logicalCores = Math.Max(maxCpuSeen + 1, Environment.ProcessorCount);
            if (logicalCores > MaxCpus) logicalCores = MaxCpus;

            if (minFt == long.MaxValue) minFt = DateTime.Now.ToFileTimeUtc();
            if (maxFt < minFt) maxFt = minFt;

            r.EventCount = pass1Events;
            r.TraceStartLocal = DateTime.FromFileTime(minFt);
            r.TraceEndLocal = DateTime.FromFileTime(maxFt);
            r.GamePid = gamePid;
            r.LogicalCoreCount = logicalCores;
            r.ProcessLassoRunning = processLassoRunning;
            r.DpcRawEventCount = dpcRawCount;
            r.DpcCalibrationOffset = dpcMinBaseOffset == long.MaxValue ? 0 : dpcMinBaseOffset;

            if (token.IsCancellationRequested)
            {
                r.Status = "cancelled";
                return r;
            }
            if (progress != null) progress(38);

            // ============================================================
            // PASS 2 (38..98%): Full-precision forensics with pre-loaded
            // process/thread/image tables and exact DPC baseline!
            // ============================================================
            int[] curTidOnCpu = new int[MaxCpus];
            long[] lastSwTsOnCpu = new long[MaxCpus];
            int[] gameCoreSwitches = new int[MaxCpus];

            Dictionary<int, double> cpuMsByPid = new Dictionary<int, double>();
            Dictionary<int, WaitInfo> gameWaits = new Dictionary<int, WaitInfo>();
            Dictionary<int, SysRunInfo> sysRuns = new Dictionary<int, SysRunInfo>();
            Dictionary<int, GameRunInfo> gameRuns = new Dictionary<int, GameRunInfo>();

            HashSet<int> nvSysTids = new HashSet<int>();
            HashSet<int> nvpcfSysTids = new HashSet<int>();
            Dictionary<int, int> gpuSamplesByPid = new Dictionary<int, int>();
            HashSet<int> externalNvApiPids = new HashSet<int>();

            List<WprGpuLockEvent> nvHoldBursts = new List<WprGpuLockEvent>();
            List<WprGpuLockEvent> renderLockWaits = new List<WprGpuLockEvent>();
            List<SuspendRaw> suspendRaws = new List<SuspendRaw>();
            List<WprWindowSwitchEvent> winSwitches = new List<WprWindowSwitchEvent>();
            List<WprReadyDelayEvent> readyDelays = new List<WprReadyDelayEvent>();

            Dictionary<string, WprDpcDriverStat> dpcByDriver = new Dictionary<string, WprDpcDriverStat>(StringComparer.OrdinalIgnoreCase);
            List<WprDpcSpikeEvent> dpcSpikes = new List<WprDpcSpikeEvent>();

            long gameFirstFt = long.MaxValue, gameLastFt = long.MinValue;
            long pass2Events = 0;
            int dxgCount = 0;
            int sampleCount = 0;
            cbError = null;

            RunTracePass(fullPath, token, delegate(ref EtlNative.EVENT_RECORD ev)
            {
                try
                {
                    pass2Events++;
                    if ((pass2Events & 131071) == 0 && progress != null)
                        progress(38 + (int)Math.Min(58, (pass2Events * 58L) / Math.Max(1L, pass1Events)));

                    Guid g = ev.EventHeader.ProviderId;
                    if (g == DxgGuid) { dxgCount++; return; }
                    if (ev.UserData == IntPtr.Zero || ev.UserDataLength == 0) return;

                    long ts = ev.EventHeader.TimeStamp;
                    if (!IsValidFileTime(ts)) return;
                    byte op = ev.EventHeader.Opcode;
                    int len = ev.UserDataLength;
                    int cpu = ev.BufferContext.ProcessorIndex;

                    // 1. ReadyThread (op=50): capture TRUE waker from curTidOnCpu[cpu]
                    if (g == ThreadGuid && op == 50 && len >= 4)
                    {
                        if (cpu >= MaxCpus) return;
                        int wokeTid = Marshal.ReadInt32(ev.UserData, 0);
                        WaitInfo wi;
                        if (gameWaits.TryGetValue(wokeTid, out wi))
                        {
                            wi.WakerTid = curTidOnCpu[cpu];
                            wi.ReadyTs = ts;
                        }
                        return;
                    }

                    // 2. CSwitch (op=36): CPU accounting, core affinity, wr=5, wr=27, ReadyDelay, System NV bursts
                    if (g == ThreadGuid && op == 36 && len >= 16)
                    {
                        if (cpu >= MaxCpus) return;
                        int newTid = Marshal.ReadInt32(ev.UserData, 0);
                        int oldTid = Marshal.ReadInt32(ev.UserData, 4);
                        byte wr = Marshal.ReadByte(ev.UserData, 12);
                        byte st = Marshal.ReadByte(ev.UserData, 14);

                        long prevTs = lastSwTsOnCpu[cpu];
                        lastSwTsOnCpu[cpu] = ts;
                        curTidOnCpu[cpu] = newTid;

                        int oldPid = 0, newPid = 0;
                        tidPid.TryGetValue(oldTid, out oldPid);
                        tidPid.TryGetValue(newTid, out newPid);

                        // Attribute CPU time to oldPid
                        if (prevTs > 0 && ts > prevTs && oldTid != 0 && oldPid > 0)
                        {
                            double sliceMs = (ts - prevTs) / 10000.0;
                            if (sliceMs > 0.0 && sliceMs < 60000.0)
                                AddDouble(cpuMsByPid, oldPid, sliceMs);
                        }

                        // Track System(4) continuous on-CPU bursts in nvlddmkm.sys
                        if (oldPid == 4)
                        {
                            SysRunInfo sr;
                            if (sysRuns.TryGetValue(oldTid, out sr))
                            {
                                double runMs = (ts - sr.InTs) / 10000.0;
                                if (runMs >= 5.0 && runMs < 5000.0 && (sr.NvSamplesInSlice >= 3 || nvSysTids.Contains(oldTid)))
                                {
                                    if (sr.NvSamplesInSlice >= 2)
                                    {
                                        nvSysTids.Add(oldTid);
                                        if (nvHoldBursts.Count < 300)
                                        {
                                            nvHoldBursts.Add(new WprGpuLockEvent
                                            {
                                                Timestamp = DateTime.FromFileTime(sr.InTs),
                                                DurationMs = runMs,
                                                Driver = "nvlddmkm.sys",
                                                StackRoot = nvpcfSysTids.Contains(oldTid) ? "nvpcf.sys" : "nvlddmkm.sys",
                                                IsNvpcf = nvpcfSysTids.Contains(oldTid),
                                                ProcessId = 4,
                                                ThreadId = oldTid,
                                                Type = "NvpcfHold"
                                            });
                                        }
                                    }
                                }
                                sysRuns.Remove(oldTid);
                            }
                        }
                        if (newPid == 4)
                        {
                            sysRuns[newTid] = new SysRunInfo { InTs = ts, NvSamplesInSlice = 0 };
                        }

                        // Track Game thread OUT / IN
                        if (gamePid != 0 && oldPid == gamePid)
                        {
                            if (ts < gameFirstFt) gameFirstFt = ts;
                            if (ts > gameLastFt) gameLastFt = ts;

                            GameRunInfo gr;
                            if (gameRuns.TryGetValue(oldTid, out gr))
                            {
                                double onMs = (ts - gr.InTs) / 10000.0;
                                if (onMs >= 25.0 && onMs < 10000.0 && gr.Win32kSamplesInSlice >= 3 && winSwitches.Count < 60)
                                {
                                    winSwitches.Add(new WprWindowSwitchEvent
                                    {
                                        Timestamp = DateTime.FromFileTime(gr.InTs),
                                        DurationMs = onMs,
                                        ThreadId = oldTid,
                                        Module = "win32kfull.sys"
                                    });
                                }
                                gameRuns.Remove(oldTid);
                            }

                            gameWaits[oldTid] = new WaitInfo
                            {
                                OutTs = ts,
                                OutState = st,
                                WaitReason = wr,
                                OutCpu = cpu,
                                WakerTid = 0,
                                ReadyTs = 0
                            };
                        }

                        if (gamePid != 0 && newPid == gamePid)
                        {
                            if (ts < gameFirstFt) gameFirstFt = ts;
                            if (ts > gameLastFt) gameLastFt = ts;
                            gameCoreSwitches[cpu]++;
                            gameRuns[newTid] = new GameRunInfo { InTs = ts, Win32kSamplesInSlice = 0 };

                            WaitInfo wi;
                            if (gameWaits.TryGetValue(newTid, out wi))
                            {
                                gameWaits.Remove(newTid);
                                double offMs = (ts - wi.OutTs) / 10000.0;
                                if (offMs >= 5.0 && offMs < 60000.0)
                                {
                                    // ReadyDelay (CPU contention)
                                    if (wi.ReadyTs > wi.OutTs)
                                    {
                                        double rDelay = (ts - wi.ReadyTs) / 10000.0;
                                        if (rDelay >= 5.0 && rDelay < 5000.0 && readyDelays.Count < 100)
                                        {
                                            readyDelays.Add(new WprReadyDelayEvent
                                            {
                                                Timestamp = DateTime.FromFileTime(wi.ReadyTs),
                                                ReadyDelayMs = rDelay,
                                                GameThreadId = newTid,
                                                Preemptor = FormatPidName(procs, oldPid)
                                            });
                                        }
                                    }

                                    // wr=5 (Suspended)
                                    if (wi.OutState == 5 && wi.WaitReason == 5 && offMs >= 10.0 && suspendRaws.Count < 400)
                                    {
                                        int wp = 0; tidPid.TryGetValue(wi.WakerTid, out wp);
                                        ulong wStart = 0; tidWin32Start.TryGetValue(wi.WakerTid, out wStart);
                                        string wMod = wStart != 0 ? ResolveModule(wStart, wp, kernelImgs, procImgs) : "";
                                        string wName = FormatPidName(procs, wp);
                                        suspendRaws.Add(new SuspendRaw
                                        {
                                            Ts = wi.OutTs,
                                            DurationMs = offMs,
                                            Tid = newTid,
                                            WakerTid = wi.WakerTid,
                                            WakerName = wName,
                                            WakerModule = wMod
                                        });
                                    }

                                    // wr=27 (WrResource / GPU RM lock wait)
                                    if (wi.OutState == 5 && wi.WaitReason == 27 && offMs >= 8.0)
                                    {
                                        int wp = 0; tidPid.TryGetValue(wi.WakerTid, out wp);
                                        if (wp == 4 && renderLockWaits.Count < 300)
                                        {
                                            renderLockWaits.Add(new WprGpuLockEvent
                                            {
                                                Timestamp = DateTime.FromFileTime(wi.OutTs),
                                                DurationMs = offMs,
                                                Driver = "nvlddmkm.sys",
                                                StackRoot = nvpcfSysTids.Contains(wi.WakerTid) ? "nvpcf.sys" : "System",
                                                IsNvpcf = nvpcfSysTids.Contains(wi.WakerTid),
                                                ProcessId = gamePid,
                                                ThreadId = newTid,
                                                WakerThreadId = wi.WakerTid,
                                                Type = "RenderLockWait"
                                            });
                                        }
                                    }
                                }
                            }
                        }
                        return;
                    }

                    // 3. DPC / ISR (op=66/67/68) using Pass-1 zero-point baseline!
                    if (g == PerfGuid && (op == 66 || op == 67 || op == 68) && len >= 16)
                    {
                        if (dpcMinBaseOffset == long.MaxValue) return;
                        long initTime = Marshal.ReadInt64(ev.UserData, 0);
                        double durMs = (ts - initTime - dpcMinBaseOffset) / 10000.0;
                        if (durMs <= 0.001 || durMs >= 500.0) return;

                        r.DpcDurationSamples++;
                        ulong routine = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 8));
                        string drv = ResolveModule(routine, 4, kernelImgs, procImgs);
                        if (drv.Length == 0) drv = "未知驱动";

                        WprDpcDriverStat st;
                        if (!dpcByDriver.TryGetValue(drv, out st))
                        {
                            st = new WprDpcDriverStat { Driver = drv };
                            dpcByDriver[drv] = st;
                        }
                        st.Count++;
                        st.TotalMs += durMs;
                        if (durMs > st.MaxMs) st.MaxMs = durMs;
                        if (durMs >= 0.5) { st.CountGe05Ms++; r.TotalCountGe05Ms++; }
                        if (durMs >= 1.0) { st.CountGe1Ms++; r.TotalCountGe1Ms++; }
                        if (durMs >= 2.0) { st.CountGe2Ms++; r.TotalCountGe2Ms++; }

                        if (durMs >= 0.5 && dpcSpikes.Count < 400)
                        {
                            dpcSpikes.Add(new WprDpcSpikeEvent
                            {
                                Timestamp = DateTime.FromFileTime(ts),
                                DurationMs = durMs,
                                Type = op == 67 ? "ISR" : "DPC",
                                Driver = drv,
                                Routine = ResolveModuleOffset(routine, 4, kernelImgs, procImgs)
                            });
                        }
                        return;
                    }

                    // 4. SampledProfile (op=46): always resolve kernel IP (>= 0xFFFF8000...) against kernelImgs!
                    if (g == PerfGuid && op == 46 && len >= 12)
                    {
                        sampleCount++;
                        ulong ip = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 0));
                        int stid = Marshal.ReadInt32(ev.UserData, 8);
                        int spid = 0; tidPid.TryGetValue(stid, out spid);

                        string mod = ResolveModule(ip, spid, kernelImgs, procImgs);
                        if (mod.Length == 0) return;

                        if (mod.Equals("nvlddmkm.sys", StringComparison.OrdinalIgnoreCase))
                        {
                            if (spid == 4)
                            {
                                nvSysTids.Add(stid);
                                SysRunInfo sr;
                                if (sysRuns.TryGetValue(stid, out sr)) sr.NvSamplesInSlice++;
                            }
                            else if (spid > 0 && spid != gamePid)
                            {
                                int cnt; gpuSamplesByPid.TryGetValue(spid, out cnt); gpuSamplesByPid[spid] = cnt + 1;
                            }
                        }
                        else if (mod.Equals("nvwgf2umx.dll", StringComparison.OrdinalIgnoreCase) && spid > 0 && spid != 4 && spid != gamePid)
                        {
                            int cnt; gpuSamplesByPid.TryGetValue(spid, out cnt); gpuSamplesByPid[spid] = cnt + 1;
                        }
                        else if (gamePid != 0 && spid == gamePid && (mod.Equals("win32kfull.sys", StringComparison.OrdinalIgnoreCase) || mod.Equals("win32kbase.sys", StringComparison.OrdinalIgnoreCase)))
                        {
                            GameRunInfo gr;
                            if (gameRuns.TryGetValue(stid, out gr)) gr.Win32kSamplesInSlice++;
                        }
                        return;
                    }

                    // 5. StackWalk (def2fe46, op=32): ZERO-ALLOC fast filter BEFORE walking frames!
                    if (op == 32 && len >= 24 && IsStackWalkGuid(g))
                    {
                        int spid = Marshal.ReadInt32(ev.UserData, 8);
                        int stid = Marshal.ReadInt32(ev.UserData, 12);
                        if (spid == 0) return;

                        // Fast check top frame (offset 16) before walking full stack
                        ulong f0 = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 16));
                        string topMod = ResolveModule(f0, spid, kernelImgs, procImgs);

                        // Case A: System(4) thread running nvlddmkm.sys -> check full stack for nvpcf.sys!
                        if (spid == 4 && (topMod.Equals("nvlddmkm.sys", StringComparison.OrdinalIgnoreCase) || nvSysTids.Contains(stid)))
                        {
                            int frames = Math.Min(64, (len - 16) / 8);
                            bool hasNv = topMod.Equals("nvlddmkm.sys", StringComparison.OrdinalIgnoreCase);
                            bool hasNvpcf = false;
                            for (int fi = 1; fi < frames; fi++)
                            {
                                ulong addr = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 16 + fi * 8));
                                string m = ResolveModule(addr, 4, kernelImgs, procImgs);
                                if (!hasNv && m.Equals("nvlddmkm.sys", StringComparison.OrdinalIgnoreCase)) hasNv = true;
                                if (m.Equals("nvpcf.sys", StringComparison.OrdinalIgnoreCase)) { hasNvpcf = true; break; }
                            }
                            if (hasNv) nvSysTids.Add(stid);
                            if (hasNv && hasNvpcf)
                            {
                                nvpcfSysTids.Add(stid);
                                r.NvpcfDetected = true;
                            }
                            return;
                        }

                        // Case B: External user-mode process hitting nvlddmkm.sys -> check for nvapi64 / nvml.dll!
                        if (spid != 4 && spid != gamePid && topMod.Equals("nvlddmkm.sys", StringComparison.OrdinalIgnoreCase))
                        {
                            int cnt; gpuSamplesByPid.TryGetValue(spid, out cnt); gpuSamplesByPid[spid] = cnt + 1;
                            if (!externalNvApiPids.Contains(spid))
                            {
                                int frames = Math.Min(48, (len - 16) / 8);
                                for (int fi = 1; fi < frames; fi++)
                                {
                                    ulong addr = unchecked((ulong)Marshal.ReadInt64(ev.UserData, 16 + fi * 8));
                                    if (addr >= 0xFFFF800000000000UL) continue;
                                    string m = ResolveModule(addr, spid, kernelImgs, procImgs);
                                    if (m.IndexOf("nvapi", StringComparison.OrdinalIgnoreCase) >= 0
                                        || m.IndexOf("nvml", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        externalNvApiPids.Add(spid);
                                        break;
                                    }
                                }
                            }
                            return;
                        }
                    }
                }
                catch (Exception ex) { if (cbError == null) cbError = ex; }
            });

            if (cbError != null) throw new IOException("ETW Pass 2 分析失败：" + cbError.Message, cbError);
            if (token.IsCancellationRequested) { r.Status = "cancelled"; return r; }

            // ============================================================
            // Finalize & Aggregate Metrics
            // ============================================================
            r.DxgEventCount = dxgCount;
            if (gamePid != 0 && gameFirstFt != long.MaxValue && gameLastFt > gameFirstFt)
            {
                r.AnalysisWindowStartLocal = DateTime.FromFileTime(gameFirstFt);
                r.AnalysisWindowEndLocal = DateTime.FromFileTime(gameLastFt);
            }
            else
            {
                r.AnalysisWindowStartLocal = r.TraceStartLocal;
                r.AnalysisWindowEndLocal = r.TraceEndLocal;
            }
            double totalTraceSec = Math.Max(0.001, (r.TraceEndLocal - r.TraceStartLocal).TotalSeconds);
            r.AnalysisDurationSec = totalTraceSec;

            // Back-propagate nvpcfSysTids onto bursts & render lock waits
            for (int i = 0; i < nvHoldBursts.Count; i++)
            {
                if (nvpcfSysTids.Contains(nvHoldBursts[i].ThreadId))
                {
                    nvHoldBursts[i].IsNvpcf = true;
                    nvHoldBursts[i].StackRoot = "nvpcf.sys";
                }
            }
            for (int i = 0; i < renderLockWaits.Count; i++)
            {
                WprGpuLockEvent w = renderLockWaits[i];
                if (nvpcfSysTids.Contains(w.WakerThreadId))
                {
                    w.IsNvpcf = true;
                    w.StackRoot = "nvpcf.sys";
                }
                else
                {
                    // Check if any nvpcf hold burst overlaps within +-60ms
                    for (int j = 0; j < nvHoldBursts.Count; j++)
                    {
                        if (nvHoldBursts[j].IsNvpcf && Math.Abs((nvHoldBursts[j].Timestamp - w.Timestamp).TotalMilliseconds) <= 60.0)
                        {
                            w.IsNvpcf = true;
                            w.StackRoot = "nvpcf.sys";
                            break;
                        }
                    }
                }
                if (w.DurationMs > r.RenderLockWaitMaxMs) r.RenderLockWaitMaxMs = w.DurationMs;
            }

            r.NvKernelHoldBurstCount = nvHoldBursts.Count;
            r.NvKernelHoldMaxMs = nvHoldBursts.Count > 0 ? nvHoldBursts.Max(x => x.DurationMs) : 0.0;
            r.RenderLockWaitCount = renderLockWaits.Count;

            List<WprGpuLockEvent> combinedLocks = new List<WprGpuLockEvent>();
            combinedLocks.AddRange(renderLockWaits);
            combinedLocks.AddRange(nvHoldBursts);
            r.GpuLocks = combinedLocks.OrderByDescending(x => x.DurationMs).Take(120).ToList();

            // DPC / ISR stats
            dpcSpikes.Sort(delegate(WprDpcSpikeEvent a, WprDpcSpikeEvent b) { return b.DurationMs.CompareTo(a.DurationMs); });
            r.TopDpcSpikes = dpcSpikes.Take(40).ToList();
            foreach (WprDpcSpikeEvent sp in r.TopDpcSpikes)
            {
                WprDpcDriverStat ds;
                if (dpcByDriver.TryGetValue(sp.Driver, out ds) && ds.TopEvents.Count < 10)
                    ds.TopEvents.Add(string.Format("{0} {1} {2:F3}ms {3}", sp.Timestamp.ToString("HH:mm:ss.fff"), sp.Type, sp.DurationMs, sp.Routine));
            }
            r.DpcDrivers = dpcByDriver.Values.OrderByDescending(x => x.MaxMs).Take(20).ToList();
            r.GlobalMaxDpcMs = r.DpcDrivers.Count > 0 ? r.DpcDrivers[0].MaxMs : 0.0;

            // Background processes CPU & GPU polling
            List<WprProcessCpuStat> procStats = new List<WprProcessCpuStat>();
            foreach (KeyValuePair<int, double> kv in cpuMsByPid)
            {
                if (kv.Key == 0 || kv.Key == 4 || kv.Key == gamePid) continue;
                ProcInfo pi;
                string pname = procs.TryGetValue(kv.Key, out pi) ? pi.Name : ("PID_" + kv.Key);
                int gSamples = 0; gpuSamplesByPid.TryGetValue(kv.Key, out gSamples);
                bool usesNvApi = externalNvApiPids.Contains(kv.Key);
                procStats.Add(new WprProcessCpuStat
                {
                    Pid = kv.Key,
                    ProcessName = pname,
                    CpuMs = kv.Value,
                    CpuCorePercent = (kv.Value / (totalTraceSec * 1000.0)) * 100.0,
                    GpuDriverSamples = gSamples,
                    UsesNvApiOrNvml = usesNvApi,
                    Note = FriendlyProcessNote(pname, usesNvApi)
                });
            }
            r.Processes = procStats.OrderByDescending(x => x.CpuMs).Take(15).ToList();

            // Identify worst non-game GPU driver poller
            WprProcessCpuStat topExtNv = procStats
                .Where(p => p.GpuDriverSamples > 0 && !p.ProcessName.Equals("dwm.exe", StringComparison.OrdinalIgnoreCase) && !p.ProcessName.Equals("NVDisplay.Container.exe", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => p.GpuDriverSamples)
                .FirstOrDefault();
            if (topExtNv != null)
            {
                r.ExternalNvCallerCount = topExtNv.GpuDriverSamples;
                r.TopExternalNvCaller = topExtNv.ProcessName;
            }

            // Game CPU Core Affinity distribution
            if (gamePid != 0)
            {
                int half = logicalCores / 2;
                int firstCore = -1, lastCore = -1, activeCores = 0;
                for (int c = 0; c < logicalCores; c++)
                {
                    int hits = gameCoreSwitches[c];
                    if (hits > 0)
                    {
                        activeCores++;
                        if (firstCore < 0) firstCore = c;
                        lastCore = c;
                    }
                    if (c < half) r.GameSwitchesFirstHalf += hits;
                    else r.GameSwitchesSecondHalf += hits;
                }
                r.GameActiveCoreCount = activeCores;
                long totalGameSw = (long)r.GameSwitchesFirstHalf + (long)r.GameSwitchesSecondHalf;
                if (activeCores > 0)
                    r.GameCoreRangeText = string.Format("活跃 {0}/{1} 核（范围 {2}–{3}；前半核 {4:N0} 次 / 后半核 {5:N0} 次）",
                        activeCores, logicalCores, firstCore, lastCore, r.GameSwitchesFirstHalf, r.GameSwitchesSecondHalf);
                if (logicalCores >= 16 && totalGameSw >= 1000)
                {
                    double ratio1 = (double)r.GameSwitchesFirstHalf / totalGameSw;
                    double ratio2 = (double)r.GameSwitchesSecondHalf / totalGameSw;
                    r.HalfCpuHardPinned = (ratio1 < 0.005 || ratio2 < 0.005);
                }
                r.SevereCoreStarvation = (logicalCores >= 8 && totalGameSw >= 1000 && activeCores <= 4);
            }

            // Cluster wr=5 suspensions within 100ms buckets
            r.SuspendClusters = ClusterSuspends(suspendRaws, gameFirstFt == long.MaxValue ? minFt : gameFirstFt);
            r.WindowSwitches = winSwitches;
            r.ReadyDelays = readyDelays;

            BuildFindings(r, sampleCount);
            if (progress != null) progress(100);
            return r;
        }

        private static List<WprSuspendCluster> ClusterSuspends(List<SuspendRaw> raws, long gameStartFt)
        {
            List<WprSuspendCluster> clusters = new List<WprSuspendCluster>();
            if (raws.Count == 0) return clusters;
            raws.Sort(delegate(SuspendRaw a, SuspendRaw b) { return a.Ts.CompareTo(b.Ts); });

            int i = 0;
            while (i < raws.Count)
            {
                long baseTs = raws[i].Ts;
                double maxDur = raws[i].DurationMs;
                HashSet<int> tids = new HashSet<int>();
                tids.Add(raws[i].Tid);
                string waker = raws[i].WakerName;
                string wMod = raws[i].WakerModule;
                int j = i + 1;
                while (j < raws.Count && (raws[j].Ts - baseTs) <= 1000000L) // 100ms
                {
                    tids.Add(raws[j].Tid);
                    if (raws[j].DurationMs > maxDur) maxDur = raws[j].DurationMs;
                    if (string.IsNullOrEmpty(wMod) && !string.IsNullOrEmpty(raws[j].WakerModule))
                    {
                        wMod = raws[j].WakerModule;
                        waker = raws[j].WakerName;
                    }
                    j++;
                }
                bool isAce = (!string.IsNullOrEmpty(wMod) && wMod.IndexOf("ACE-", StringComparison.OrdinalIgnoreCase) >= 0);
                bool isEarly = (baseTs - gameStartFt) <= 200000000L; // first 20s
                clusters.Add(new WprSuspendCluster
                {
                    Timestamp = DateTime.FromFileTime(baseTs),
                    ThreadCount = tids.Count,
                    DurationMs = maxDur,
                    Waker = string.IsNullOrEmpty(wMod) ? waker : (waker + " (" + wMod + ")"),
                    WakerModule = wMod,
                    StartupOrSecurity = isAce || isEarly
                });
                i = j;
            }
            return clusters;
        }

        public static void Correlate(WprReport report, SessionResult session)
        {
            if (report == null || session == null) return;
            report.Correlations.Clear();

            List<Tuple<DateTime, double, JankEvent, FrameSpikeEvent>> points = new List<Tuple<DateTime, double, JankEvent, FrameSpikeEvent>>();
            if (session.JankEvents != null)
            {
                foreach (JankEvent j in session.JankEvents)
                    if (j.Timestamp.HasValue) points.Add(Tuple.Create(j.Timestamp.Value, j.JankDurationMs, j, (FrameSpikeEvent)null));
            }
            if (session.FrameSpikes != null)
            {
                foreach (FrameSpikeEvent f in session.FrameSpikes)
                    if (f.Timestamp.HasValue) points.Add(Tuple.Create(f.Timestamp.Value, f.WallMs, (JankEvent)null, f));
            }

            report.TotalJankCount = points.Count;
            DateTime winStart = report.TraceStartLocal.AddMilliseconds(-80);
            DateTime winEnd = report.TraceEndLocal.AddMilliseconds(80);

            foreach (Tuple<DateTime, double, JankEvent, FrameSpikeEvent> p in points)
            {
                DateTime t = p.Item1;
                if (t < winStart || t > winEnd) continue;

                string why = null;
                string detail = "";

                // Priority 1: nvpcf.sys / nvlddmkm.sys RM lock hold or RenderThread wr=27 wait
                WprGpuLockEvent hitLock = report.GpuLocks
                    .Where(x => Math.Abs((x.Timestamp - t).TotalMilliseconds) <= 75.0)
                    .OrderByDescending(x => x.IsNvpcf ? 1 : 0)
                    .ThenByDescending(x => x.DurationMs)
                    .FirstOrDefault();
                if (hitLock != null)
                {
                    if (hitLock.IsNvpcf)
                    {
                        why = string.Format("[WPR] nvpcf.sys 锁死显卡驱动 {0:F1}ms (Dynamic Boost 抢锁)", hitLock.DurationMs);
                        detail = string.Format("System:T{0} 经 nvpcf.sys 持 nvlddmkm.sys 全局锁 {1:F1}ms", hitLock.ThreadId, hitLock.DurationMs);
                    }
                    else
                    {
                        why = string.Format("[WPR] 显卡驱动 RM 锁阻塞 {0:F1}ms ({1})", hitLock.DurationMs, hitLock.Driver);
                        detail = string.Format("线程 T{0} 等待 {1} 耗时 {2:F1}ms", hitLock.ThreadId, hitLock.Driver, hitLock.DurationMs);
                    }
                }

                // Priority 2: Window Alt-Tab / Focus switch (win32kfull.sys)
                if (why == null)
                {
                    WprWindowSwitchEvent hitWin = report.WindowSwitches
                        .FirstOrDefault(x => Math.Abs((x.Timestamp - t).TotalMilliseconds) <= 100.0);
                    if (hitWin != null)
                    {
                        why = string.Format("[WPR] 窗口切屏/焦点切换 (win32kfull) {0:F1}ms", hitWin.DurationMs);
                        detail = string.Format("主线程 T{0} 在 win32kfull.sys 连续耗时 {1:F1}ms", hitWin.ThreadId, hitWin.DurationMs);
                    }
                }

                // Priority 3: wr=5 Thread Suspend cluster
                if (why == null)
                {
                    WprSuspendCluster hitSusp = report.SuspendClusters
                        .FirstOrDefault(x => Math.Abs((x.Timestamp - t).TotalMilliseconds) <= 75.0);
                    if (hitSusp != null)
                    {
                        why = hitSusp.StartupOrSecurity
                            ? string.Format("[WPR] 进图冷启动安全检查挂起 {0:F1}ms (正常，勿动反作弊)", hitSusp.DurationMs)
                            : string.Format("[WPR] 外部进程挂起游戏 {0:F1}ms ({1})", hitSusp.DurationMs, hitSusp.Waker);
                        detail = string.Format("同时挂起 {0} 条线程，唤醒者：{1}", hitSusp.ThreadCount, hitSusp.Waker);
                    }
                }

                // Priority 4: Single DPC / ISR spike >= 1.5ms
                if (why == null)
                {
                    WprDpcSpikeEvent hitDpc = report.TopDpcSpikes
                        .FirstOrDefault(x => x.DurationMs >= 1.5 && Math.Abs((x.Timestamp - t).TotalMilliseconds) <= 50.0);
                    if (hitDpc != null)
                    {
                        why = string.Format("[WPR] 驱动 {0} 尖刺 {1:F2}ms ({2})", hitDpc.Type, hitDpc.DurationMs, hitDpc.Driver);
                        detail = hitDpc.Routine;
                    }
                }

                // Priority 5: CPU ReadyDelay >= 5ms
                if (why == null)
                {
                    WprReadyDelayEvent hitRd = report.ReadyDelays
                        .FirstOrDefault(x => Math.Abs((x.Timestamp - t).TotalMilliseconds) <= 50.0);
                    if (hitRd != null)
                    {
                        why = string.Format("[WPR] CPU 核争抢排队 {0:F1}ms (抢占者: {1})", hitRd.ReadyDelayMs, hitRd.Preemptor);
                        detail = string.Format("游戏线程 T{0} 就绪等待 {1:F1}ms", hitRd.GameThreadId, hitRd.ReadyDelayMs);
                    }
                }

                if (why == null)
                {
                    why = "[WPR] 系统层无明显驱动锁/DPC/抢核，偏向游戏引擎内部计算";
                    detail = "WPR 覆盖该时间点，硬件与驱动未见同步阻塞";
                }

                if (p.Item3 != null) p.Item3.WprAttribution = why;
                if (p.Item4 != null) p.Item4.WprAttribution = why;
                report.Correlations.Add(new WprSpikeCorrelation
                {
                    Timestamp = t,
                    JankMs = p.Item2,
                    Attribution = why,
                    Detail = detail
                });
            }

            report.MatchedJankCount = report.Correlations.Count;
        }

        private static void BuildFindings(WprReport r, int sampleCount)
        {
            // 1. GPU RM Lock / nvpcf.sys
            if (r.NvpcfDetected && (r.RenderLockWaitCount > 0 || (r.NvKernelHoldMaxMs >= 15.0 && r.NvKernelHoldBurstCount >= 2)))
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Severe",
                    Title = "NVIDIA 动态功耗驱动 nvpcf.sys 高频锁死显卡驱动",
                    Summary = string.Format("实锤抓到 nvpcf.sys (Dynamic Boost 2.0) 抢占 nvlddmkm.sys 全局锁：爆发 {0} 次（最长持锁 {1:F1} ms），直接阻塞游戏渲染线程 {2} 次（最长 {3:F1} ms），是周期性抽帧与单次大卡的直接元凶。",
                        r.NvKernelHoldBurstCount, r.NvKernelHoldMaxMs, r.RenderLockWaitCount, r.RenderLockWaitMaxMs),
                    Recommendation = "打开「设备管理器 → 软件设备」，找到「NVIDIA Platform Controllers and Framework」，右键选择「禁用设备」（纯软件开关随时可恢复），再打一局复测对比。"
                });
            }
            else if (r.RenderLockWaitCount > 0 || r.NvKernelHoldBurstCount >= 3)
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Warning",
                    Title = "显卡驱动 nvlddmkm.sys 存在长耗时持锁",
                    Summary = string.Format("检测到 System 显卡工作线程长持锁 {0} 次（最长 {1:F1} ms），游戏渲染线程等待 {2} 次（最长 {3:F1} ms）。",
                        r.NvKernelHoldBurstCount, r.NvKernelHoldMaxMs, r.RenderLockWaitCount, r.RenderLockWaitMaxMs),
                    Recommendation = "建议检查是否开启了笔记本动态功耗（nvpcf.sys）或后台 GPU 传感器轮询软件，必要时复测不同版本显卡驱动（注意保持 N 卡着色器缓存为驱动程序默认值）。"
                });
            }
            else
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Good",
                    Title = "显卡驱动锁状态正常",
                    Summary = "本次采集未检出 nvpcf.sys / nvlddmkm.sys 全局锁阻塞游戏渲染线程的异常。",
                    Recommendation = ""
                });
            }

            // External NVAPI/NVML poller check
            double extNvPerMin = r.ExternalNvCallerCount * (60.0 / Math.Max(1.0, r.AnalysisDurationSec));
            if (r.ExternalNvCallerCount >= 15 && extNvPerMin >= 20.0 && !string.IsNullOrEmpty(r.TopExternalNvCaller))
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Warning",
                    Title = "第三方后台程序高频轮询显卡驱动：" + r.TopExternalNvCaller,
                    Summary = string.Format("{0} 在 {1:F0} 秒内命中显卡驱动 {2} 次（约 {3:F0} 次/分），会与游戏争夺同一把 nvlddmkm.sys 锁或显卡队列。",
                        r.TopExternalNvCaller, r.AnalysisDurationSec, r.ExternalNvCallerCount, extNvPerMin),
                    Recommendation = "打游戏时建议关闭该软件的 GPU 温度/帧率监控功能，或直接关闭其前端窗口/退出后台服务。"
                });
            }

            // 2. DPC / ISR latency
            if (r.DpcRawEventCount == 0)
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Info",
                    Title = "未采集到 DPC / ISR 事件",
                    Summary = "当前 ETL 未包含 DPC / ISR 内核事件（建议使用本工具内置 Profile 录制）。",
                    Recommendation = ""
                });
            }
            else
            {
                string topDrv = r.DpcDrivers.Count > 0 ? r.DpcDrivers[0].Driver : "未知驱动";
                if (r.GlobalMaxDpcMs >= 2.0 || r.TotalCountGe1Ms >= 10)
                {
                    r.Findings.Add(new WprFinding
                    {
                        Severity = "Severe",
                        Title = "硬件驱动 DPC / ISR 延迟过高：" + topDrv,
                        Summary = string.Format("全机最长单次 DPC/ISR 达到 {0:F3} ms（驱动 `{1}`），≥1.0 ms 共 {2} 次，≥2.0 ms 共 {3} 次。",
                            r.GlobalMaxDpcMs, topDrv, r.TotalCountGe1Ms, r.TotalCountGe2Ms),
                        Recommendation = string.Format("优先排查 `{0}` 对应的硬件驱动（更新/回退驱动、检查无线网卡/USB 外设节能设置或更换 USB 接口）。", topDrv)
                    });
                }
                else if (r.GlobalMaxDpcMs >= 1.0)
                {
                    r.Findings.Add(new WprFinding
                    {
                        Severity = "Warning",
                        Title = "硬件驱动 DPC / ISR 轻微偏高：" + topDrv,
                        Summary = string.Format("最长单次 DPC/ISR 为 {0:F3} ms（`{1}`），≥1.0 ms 共 {2} 次。", r.GlobalMaxDpcMs, topDrv, r.TotalCountGe1Ms),
                        Recommendation = "如伴随周期抽帧，可重点关注该驱动版本或外设连接状态。"
                    });
                }
                else
                {
                    r.Findings.Add(new WprFinding
                    {
                        Severity = "Good",
                        Title = "硬件驱动 DPC / ISR 延迟非常健康",
                        Summary = string.Format("全机最长单次 DPC/ISR 仅 {0:F3} ms（`{1}`），≥1.0 ms 为 0 次，已排除网卡/声卡/USB/硬盘驱动延迟风暴。",
                            r.GlobalMaxDpcMs, topDrv),
                        Recommendation = ""
                    });
                }
            }

            // 3. CPU Core Affinity / CCD hard pinning
            if (r.GamePid == 0)
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Info",
                    Title = "本份 WPR 未检测到《三角洲行动》运行",
                    Summary = string.Format("共解析 {0:N0} 条事件、{1:N0} 个 CPU 采样，当前仅展示全系统视角数据。", r.EventCount, sampleCount),
                    Recommendation = "如需精准归因游戏内卡顿，请在进入游戏对局/靶场后再按热键抓拍。"
                });
            }
            else if (r.HalfCpuHardPinned)
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Warning",
                    Title = "检测到游戏被硬锁在半数逻辑核心" + (r.ProcessLassoRunning ? "（检测到 Process Lasso 运行）" : ""),
                    Summary = string.Format("游戏进程 (PID {0}) 核心调度分布：{1}，另一半逻辑核心几乎为 0 次切换。", r.GamePid, r.GameCoreRangeText),
                    Recommendation = "双 CCD 隔离思路可行，但强烈建议在 Process Lasso 中将游戏的「CPU 亲和性（硬绑定）」改为「CPU 集（CPU Sets 软隔离）」或恢复系统默认，避免引擎 SetThreadAffinityMask 报错冲突；同时切勿将任何反作弊进程列入限制规则。"
                });
            }
            else if (r.SevereCoreStarvation)
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Severe",
                    Title = "游戏可用 CPU 核心严重不足",
                    Summary = string.Format("系统共 {0} 个逻辑核，但游戏仅在 {1} 个核心上调度（{2}）。", r.LogicalCoreCount, r.GameActiveCoreCount, r.GameCoreRangeText),
                    Recommendation = "请立即检查任务管理器或 Process Lasso 是否误将游戏锁在了极少数核心上。"
                });
            }
            else
            {
                r.Findings.Add(new WprFinding
                {
                    Severity = "Good",
                    Title = "游戏 CPU 核心调度分布正常",
                    Summary = string.Format("已识别游戏 PID {0}，{1}。", r.GamePid, r.GameCoreRangeText),
                    Recommendation = ""
                });
            }

            // 4. Background CPU Hogs
            if (r.Processes.Count > 0)
            {
                WprProcessCpuStat top = r.Processes[0];
                double top5Sum = r.Processes.Take(5).Sum(x => x.CpuCorePercent);
                bool hasGamePP = r.Processes.Any(x => x.ProcessName.Equals("GamePP.exe", StringComparison.OrdinalIgnoreCase) || x.ProcessName.Equals("GPPPlatform.exe", StringComparison.OrdinalIgnoreCase));
                if (hasGamePP)
                {
                    r.Findings.Add(new WprFinding
                    {
                        Severity = "Severe",
                        Title = "检测到高风险后台叠加层：游戏加加 (GamePP)",
                        Summary = "游戏加加在本次录制期间处于活跃状态，实测极易引发周期性外部阻塞与大卡顿。",
                        Recommendation = "打游戏前请彻底退出游戏加加主程序与后台服务。"
                    });
                }
                else if (top.CpuCorePercent >= 15.0 || top5Sum >= 40.0)
                {
                    string top3 = string.Join("、", r.Processes.Take(3).Select(x => string.Format("{0} ({1:F1}%)", x.ProcessName, x.CpuCorePercent)).ToArray());
                    r.Findings.Add(new WprFinding
                    {
                        Severity = "Warning",
                        Title = "后台进程持续占用较多 CPU 资源",
                        Summary = string.Format("游戏期间后台吃核 Top 3：{0}（前 5 合计占 {1:F1}% 单核）。", top3, top5Sum),
                        Recommendation = "游玩前建议把代理/浏览器/桌面前端窗口关到系统托盘，暂停不必要的后台渲染或外设监控程序。"
                    });
                }
                else
                {
                    r.Findings.Add(new WprFinding
                    {
                        Severity = "Good",
                        Title = "后台 CPU 占用较干净",
                        Summary = string.Format("最高后台进程为 `{0}`（单核等效 {1:F1}%），未见明显后台抢核。", top.ProcessName, top.CpuCorePercent),
                        Recommendation = ""
                    });
                }
            }

            // 5. wr=5 Thread Suspensions
            if (r.SuspendClusters.Count > 0)
            {
                int secCount = r.SuspendClusters.Count(x => x.StartupOrSecurity);
                int extCount = r.SuspendClusters.Count - secCount;
                double maxSusp = r.SuspendClusters.Max(x => x.DurationMs);
                if (extCount == 0)
                {
                    r.Findings.Add(new WprFinding
                    {
                        Severity = "Info",
                        Title = "进图冷启动例行安全线程检查（正常现象）",
                        Summary = string.Format("检测到进图初期 {0} 次约 {1:F1} ms 的短时线程挂起（唤醒来源：{2}），冷启动结束后即自动停止。",
                            secCount, maxSusp, r.SuspendClusters[0].Waker),
                        Recommendation = "属正常安全初始化，忍过进图前几秒即可；严禁删改、禁用、结束或限核任何反作弊进程与文件。"
                    });
                }
                else
                {
                    WprSuspendCluster worstExt = r.SuspendClusters.Where(x => !x.StartupOrSecurity).OrderByDescending(x => x.DurationMs).First();
                    r.Findings.Add(new WprFinding
                    {
                        Severity = worstExt.DurationMs >= 30.0 ? "Severe" : "Warning",
                        Title = "局内稳态检测到外部线程挂起 (wr=5)",
                        Summary = string.Format("检测到 {0} 次非冷启动期挂起，最长 {1:F1} ms，唤醒来源：{2}。", extCount, worstExt.DurationMs, worstExt.Waker),
                        Recommendation = "请排查第三方限流工具（如 Process Lasso CPU Limiter）或安全软件实时扫描（切勿动游戏自带反作弊）。"
                    });
                }
            }
        }

        private static void RunTracePass(string fullPath, CancellationToken token, EtlNative.EventRecordCallback callback)
        {
            EtlNative.BufferCallback bufCb = delegate(IntPtr unused) { return token.IsCancellationRequested ? 0U : 1U; };
            EtlNative.EVENT_TRACE_LOGFILEW lf = new EtlNative.EVENT_TRACE_LOGFILEW();
            lf.LogFileName = Marshal.StringToHGlobalUni(fullPath);
            lf.ProcessTraceMode = EtlNative.PROCESS_TRACE_MODE_EVENT_RECORD;
            lf.EventRecordCallback = Marshal.GetFunctionPointerForDelegate(callback);
            lf.BufferCallback = Marshal.GetFunctionPointerForDelegate(bufCb);

            ulong handle = EtlNative.INVALID_PROCESSTRACE_HANDLE;
            try
            {
                handle = EtlNative.OpenTraceW(ref lf);
                if (handle == EtlNative.INVALID_PROCESSTRACE_HANDLE)
                    throw new IOException("OpenTraceW 失败，Win32 错误码=" + Marshal.GetLastWin32Error());
                ulong[] handles = new ulong[] { handle };
                uint rc = EtlNative.ProcessTrace(handles, 1, IntPtr.Zero, IntPtr.Zero);
                if (rc != 0 && rc != 1223 && !token.IsCancellationRequested)
                    throw new IOException("ProcessTrace 失败，错误码=" + rc);
            }
            finally
            {
                if (handle != EtlNative.INVALID_PROCESSTRACE_HANDLE) EtlNative.CloseTrace(handle);
                GC.KeepAlive(callback);
                GC.KeepAlive(bufCb);
                if (lf.LogFileName != IntPtr.Zero) Marshal.FreeHGlobal(lf.LogFileName);
            }
        }

        private static string ResolveModule(ulong addr, int pid, ImgRange[] kernelImgs, Dictionary<int, ImgRange[]> procImgs)
        {
            if (addr >= 0xFFFF800000000000UL) return BinarySearchName(kernelImgs, addr);
            ImgRange[] arr;
            if (procImgs.TryGetValue(pid, out arr)) return BinarySearchName(arr, addr);
            return "";
        }

        private static string ResolveModuleOffset(ulong addr, int pid, ImgRange[] kernelImgs, Dictionary<int, ImgRange[]> procImgs)
        {
            ImgRange[] arr = null;
            if (addr >= 0xFFFF800000000000UL) arr = kernelImgs;
            else procImgs.TryGetValue(pid, out arr);
            if (arr == null || arr.Length == 0) return "0x" + addr.ToString("X");
            int idx = BinarySearchIndex(arr, addr);
            if (idx < 0) return "0x" + addr.ToString("X");
            return arr[idx].Name + "+0x" + (addr - arr[idx].Base).ToString("X");
        }

        private static string BinarySearchName(ImgRange[] arr, ulong addr)
        {
            int idx = BinarySearchIndex(arr, addr);
            return idx >= 0 ? arr[idx].Name : "";
        }

        private static int BinarySearchIndex(ImgRange[] arr, ulong addr)
        {
            if (arr == null || arr.Length == 0) return -1;
            int lo = 0, hi = arr.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (addr < arr[mid].Base) hi = mid - 1;
                else if (addr >= arr[mid].End) lo = mid + 1;
                else return mid;
            }
            return -1;
        }

        private static bool IsGameName(Dictionary<int, ProcInfo> procs, int pid)
        {
            ProcInfo pi;
            return procs.TryGetValue(pid, out pi) && pi.Name.Equals(GameName, StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatPidName(Dictionary<int, ProcInfo> procs, int pid)
        {
            if (pid == 0) return "Idle";
            if (pid == 4) return "System";
            ProcInfo pi;
            return procs.TryGetValue(pid, out pi) ? (pi.Name + " (PID " + pid + ")") : ("PID " + pid);
        }

        private static void AddDouble(Dictionary<int, double> d, int k, double v)
        {
            double cur; d.TryGetValue(k, out cur); d[k] = cur + v;
        }

        private static string ReadAsciiExeName(IntPtr p, int len, int start)
        {
            int end = Math.Min(len, start + 1024), found = -1;
            for (int i = start; i + 4 <= end; i++)
            {
                byte c0 = Marshal.ReadByte(p, i);
                if (c0 == (byte)'.')
                {
                    char c1 = char.ToLowerInvariant((char)Marshal.ReadByte(p, i + 1));
                    char c2 = char.ToLowerInvariant((char)Marshal.ReadByte(p, i + 2));
                    char c3 = char.ToLowerInvariant((char)Marshal.ReadByte(p, i + 3));
                    if (c1 == 'e' && c2 == 'x' && c3 == 'e') { found = i + 4; break; }
                }
            }
            if (found < 0) return "";
            int begin = found - 4;
            while (begin > start)
            {
                byte b = Marshal.ReadByte(p, begin - 1);
                if (b < 0x20 || b >= 0x7f) break;
                begin--;
            }
            int count = found - begin;
            if (count < 5 || count > 260) return "";
            byte[] buf = new byte[count];
            Marshal.Copy(IntPtr.Add(p, begin), buf, 0, count);
            return Encoding.ASCII.GetString(buf);
        }

        private static string ReadUtf16PathBase(IntPtr p, int len, int start)
        {
            int begin = -1;
            for (int i = start; i + 1 < len; i += 2)
            {
                if (Marshal.ReadInt16(p, i) == 92) { begin = i; break; }
            }
            if (begin < 0) return "";
            int end = begin;
            while (end + 1 < len && Marshal.ReadInt16(p, end) != 0) end += 2;
            int bytes = end - begin;
            if (bytes <= 0 || bytes > 2048) return "";
            byte[] buf = new byte[bytes];
            Marshal.Copy(IntPtr.Add(p, begin), buf, 0, bytes);
            string s = Encoding.Unicode.GetString(buf);
            int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            string leaf = slash >= 0 ? s.Substring(slash + 1) : s;
            StringBuilder safe = new StringBuilder(leaf.Length);
            for (int i = 0; i < leaf.Length; i++)
                if (!char.IsControl(leaf[i]) && leaf[i] != '\0') safe.Append(leaf[i]);
            return safe.ToString();
        }

        private static string FriendlyProcessNote(string name, bool usesNvApi)
        {
            string extra = usesNvApi ? " [检测到 NVAPI/NVML 轮询]" : "";
            if (name.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) return "WebView2 前端（如 Clash Verge 等，打游戏建议关窗至托盘）" + extra;
            if (name.Equals("SpaceStationService.exe", StringComparison.OrdinalIgnoreCase)) return "飞智空间站服务（若开硬件监控会高频撞显卡锁）" + extra;
            if (name.Equals("ProcessGovernor.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("ProcessLasso.exe", StringComparison.OrdinalIgnoreCase)) return "Process Lasso 进程调度服务" + extra;
            if (name.Equals("A HUB.exe", StringComparison.OrdinalIgnoreCase)) return "A HUB 外设管理软件" + extra;
            if (name.Equals("MaonoAiServices.exe", StringComparison.OrdinalIgnoreCase)) return "闪克麦克风 AI 降噪服务" + extra;
            if (name.Equals("WmiPrvSE.exe", StringComparison.OrdinalIgnoreCase)) return "Windows WMI 系统查询服务" + extra;
            if (name.Equals("GamePP.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("GPPPlatform.exe", StringComparison.OrdinalIgnoreCase)) return "游戏加加（高风险外部阻塞源）" + extra;
            if (name.Equals("obs64.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("livehime.exe", StringComparison.OrdinalIgnoreCase)) return "录屏/直播推流软件" + extra;
            if (name.Equals("MSIAfterburner.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("RTSS.exe", StringComparison.OrdinalIgnoreCase)) return "硬件监控/帧率叠加层" + extra;
            return extra.Trim();
        }
    }
}
