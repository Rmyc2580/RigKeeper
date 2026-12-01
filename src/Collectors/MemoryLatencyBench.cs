using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;

namespace PulseGuard
{
    public class MemoryLatencyBench
    {
        private readonly object _sync = new object();
        private LatencyBenchResult _latestResult;
        private int _running;

        public bool IsRunning
        {
            get { return Interlocked.CompareExchange(ref _running, 0, 0) != 0; }
        }

        public LatencyBenchResult GetLatest()
        {
            lock (_sync)
            {
                return _latestResult;
            }
        }

        public string RunBenchmarkAsync()
        {
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            {
                return "缓存与内存延迟基准测试正在执行中，请稍候...";
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    LatencyBenchResult res = ExecuteLadder();
                    lock (_sync)
                    {
                        _latestResult = res;
                    }
                }
                catch (Exception ex)
                {
                    LatencyBenchResult fail = new LatencyBenchResult();
                    fail.Timestamp = DateTime.Now.ToString("HH:mm:ss");
                    fail.StatusNote = "测试中止: " + ex.GetType().Name;
                    fail.Steps = new List<LatencyLadderStep>();
                    lock (_sync)
                    {
                        _latestResult = fail;
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _running, 0);
                }
            });
            return "已启动缓存与主存指针追逐延迟实测 (约需 1.0 秒)...";
        }

        public static LatencyBenchResult ExecuteLadder()
        {
            LatencyBenchResult res = new LatencyBenchResult();
            res.Timestamp = DateTime.Now.ToString("HH:mm:ss");
            res.Steps = new List<LatencyLadderStep>();

            // Check free physical RAM budget before allocating the 64 MiB DRAM step
            bool allowDramStep = true;
            try
            {
                NativeInterop.MEMORYSTATUSEX mem = new NativeInterop.MEMORYSTATUSEX();
                if (NativeInterop.GlobalMemoryStatusEx(mem))
                {
                    allowDramStep = (mem.ullAvailPhys >= 512UL * 1048576UL);
                }
            }
            catch { }

            int[] sizesKB = allowDramStep
                ? new int[] { 16, 512, 8192, 65536 }
                : new int[] { 16, 512, 8192 };
            string[] labels = allowDramStep
                ? new string[] { "L1d 缓存区 (16 KB)", "L2 缓存区 (512 KB)", "L3 缓存区 (8 MB)", "主内存区 (64 MB)" }
                : new string[] { "L1d 缓存区 (16 KB)", "L2 缓存区 (512 KB)", "L3 缓存区 (8 MB)" };
            int[] iterations = allowDramStep
                ? new int[] { 3500000, 2000000, 1200000, 1100000 }
                : new int[] { 3500000, 2000000, 1200000 };

            try
            {
                for (int i = 0; i < sizesKB.Length; i++)
                {
                    double ns = MeasurePointerChaseNs(sizesKB[i] * 1024, iterations[i]);
                    LatencyLadderStep step = new LatencyLadderStep();
                    step.Label = labels[i];
                    step.SizeKB = sizesKB[i];
                    step.LatencyNs = Math.Round(ns, 2);
                    res.Steps.Add(step);
                    if (i == 0) res.L1Ns = step.LatencyNs;
                    else if (i == 1) res.L2Ns = step.LatencyNs;
                    else if (i == 2) res.L3Ns = step.LatencyNs;
                    else if (i == 3) res.DramNs = step.LatencyNs;
                }
            }
            finally
            {
                // Reclaim ephemeral 64 MiB + 8 MiB LOH VirtualAlloc segments immediately after timing ends
                ReclaimEphemeralBenchmarkLoh();
            }

            res.StatusNote = allowDramStep ? "指针追逐实测完成" : "可用内存偏低，已跳过大缓冲档";
            return res;
        }

        private static void ReclaimEphemeralBenchmarkLoh()
        {
            try
            {
                PropertyInfo lohProp = typeof(GCSettings).GetProperty("LargeObjectHeapCompactionMode", BindingFlags.Public | BindingFlags.Static);
                if (lohProp != null && lohProp.CanWrite)
                {
                    object compactOnce = Enum.ToObject(lohProp.PropertyType, 2); // GCLargeObjectHeapCompactionMode.CompactOnce = 2
                    lohProp.SetValue(null, compactOnce, null);
                }
            }
            catch { }

            GC.Collect(2, GCCollectionMode.Forced, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true);
        }

        private static void FillShuffledArena(int[] perm, int len, ref uint seed)
        {
            for (int i = 0; i < len; i++) perm[i] = i;
            for (int i = len - 1; i > 0; i--)
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                int j = (int)(seed % (uint)(i + 1));
                int tmp = perm[i];
                perm[i] = perm[j];
                perm[j] = tmp;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        private static double MeasurePointerChaseNs(int bytes, int steps)
        {
            int lineCount = Math.Max(64, bytes / 64);
            int totalInts = lineCount * 16;
            int[] ring = new int[totalInts];

            // Keep permutation scratch buffers <= 64 KB (< 85,000-byte LOH threshold) so zero small LOH blocks fragment segments!
            int arenaLines = Math.Min(lineCount, 16384);
            int arenaCount = Math.Max(1, lineCount / arenaLines);
            int usedLines = arenaCount * arenaLines;
            if (usedLines == 0) return 0;

            uint seed = 0x9E3779B9u ^ (uint)bytes;
            int[] curPerm = new int[arenaLines];
            FillShuffledArena(curPerm, arenaLines, ref seed);

            int arena0FirstIdx = curPerm[0] * 16;
            int prevTailRingPos = -1;

            for (int a = 0; a < arenaCount; a++)
            {
                if (a > 0)
                {
                    FillShuffledArena(curPerm, arenaLines, ref seed);
                }

                int baseLine = a * arenaLines;
                if (prevTailRingPos >= 0)
                {
                    ring[prevTailRingPos] = (baseLine + curPerm[0]) * 16;
                }

                for (int i = 0; i < arenaLines - 1; i++)
                {
                    ring[(baseLine + curPerm[i]) * 16] = (baseLine + curPerm[i + 1]) * 16;
                }
                prevTailRingPos = (baseLine + curPerm[arenaLines - 1]) * 16;
            }

            if (prevTailRingPos >= 0)
            {
                ring[prevTailRingPos] = arena0FirstIdx;
            }

            int idx = arena0FirstIdx;
            int warm = Math.Min(usedLines, 250000);
            for (int w = 0; w < warm; w++)
            {
                idx = ring[idx];
            }

            long t0 = Stopwatch.GetTimestamp();
            for (int s = 0; s < steps; s++)
            {
                idx = ring[idx];
            }
            long t1 = Stopwatch.GetTimestamp();

            if (idx == -999999) Console.WriteLine(idx);
            double elapsedNs = ((double)(t1 - t0) * 1000000000.0) / (double)Stopwatch.Frequency;
            return elapsedNs / steps;
        }
    }
}
