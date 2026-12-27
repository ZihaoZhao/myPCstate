// ============================================================================
//  FloatMonitor — 桌面悬浮式硬件监控窗（CPU / GPU / 内存 / 磁盘 / 网络）
//  单文件 C#（.NET Framework 4.8 + WinForms），零第三方依赖。
//  编译：csc /target:winexe /out:FloatMonitor.exe FloatMonitor.cs
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("FloatMonitor")]
[assembly: System.Reflection.AssemblyDescription("DESKTOP HARDWARE AND AI SERVICE MONITOR")]
[assembly: System.Reflection.AssemblyVersion("1.0.10.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.10.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.10")]

namespace FloatMonitor
{
    // =====================================================================
    // =====================================================================
    //  简易日志（仅排查用，写在 exe 同目录）
    // =====================================================================
    internal static class Log
    {
        private static readonly object Sync = new object();
        public static string Path_ = null;

        public static void Write(string msg)
        {
            try
            {
                if (Path_ == null)
                {
                    // 跟统计数据同目录（程序可能因 %APPDATA% 不可写回退到 exe 同目录）
                    string dir = AppPaths.DataDir;
                    Path_ = System.IO.Path.Combine(dir, "FloatMonitor.log");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                }
                lock (Sync)
                    File.AppendAllText(Path_, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }

    // =====================================================================
    //  入口
    // =====================================================================    //  入口
    // =====================================================================
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string dumpPath = null;
            bool forceCompact = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--dump", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    dumpPath = args[++i];
                else if (string.Equals(args[i], "--compact", StringComparison.OrdinalIgnoreCase))
                    forceCompact = true;
            }

            Native.EnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs ev)
            { Log.Write("ThreadException: " + ev.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs ev)
            { Log.Write("Unhandled: " + ev.ExceptionObject); };
            Theme.Init();
            try { CostLedger.Init(); } catch { }
            try { ActivityHistory.Init(); } catch { }

            if (dumpPath != null)
            {
                // 离屏渲染自检模式：不显示窗口，直接输出 PNG
                using (Sampler s = new Sampler(false))
                using (WidgetForm f = new WidgetForm(s, forceCompact))
                {
                    s.Start(1000);
                    Thread.Sleep(2200);
                    f.DumpTo(dumpPath);
                }
                return 0;
            }

            bool createdNew;
            Mutex mutex = new Mutex(true, "Local\\FloatMonitor_SingleInstance", out createdNew);
            if (!createdNew)
            {
                // 已有实例在跑：静默退出，不弹对话框（避免重复启动时打断用户）
                return 0;
            }

            try
            {
                string marker = Path.Combine(Path.GetTempPath(), "FloatMonitor.gpu");
                bool previousCrash = File.Exists(marker);
                try { File.WriteAllText(marker, DateTime.Now.ToString("o")); } catch { }

                try
                {
                    using (Sampler sampler = new Sampler(previousCrash))
                    using (WidgetForm form = new WidgetForm(sampler, forceCompact))
                    {
                        sampler.Start(1000);
                        Application.Run(form);
                    }
                }
                finally { try { File.Delete(marker); } catch { } }
            }
            finally
            {
                try { mutex.ReleaseMutex(); } catch { }
                mutex.Dispose();
            }
            return 0;
        }
    }

    // =====================================================================
    //  原生互操作
    // =====================================================================
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int CX, CY; public SIZE(int cx, int cy) { CX = cx; CY = cy; } }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
            public BLENDFUNCTION(byte op, byte flags, byte alpha, byte fmt)
            { BlendOp = op; BlendFlags = flags; SourceConstantAlpha = alpha; AlphaFormat = fmt; }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize; public int biWidth, biHeight;
            public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors0;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc,
            int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("user32.dll")] public static extern IntPtr GetDesktopWindow();

        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi,
            uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        public static extern void CopyMemory(IntPtr dest, IntPtr src, IntPtr count);

        public const int ULW_ALPHA = 2;

        // ---- 内存 ----
        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
                         ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        // ---- CPU 时间 ----
        [DllImport("ntdll.dll")]
        public static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer,
            int length, out int returnLength);

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION
        {
            public long IdleTime, KernelTime, UserTime, DpcTime, InterruptTime;
            public uint InterruptCount;
        }

        public const int SystemProcessorPerformanceInformation = 8;

        // ---- DPI ----
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y,
            int cx, int cy, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("shcore.dll")]
        public static extern int SetProcessDpiAwareness(int value);

        public static void EnableDpiAwareness()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch { }
            try { if (SetProcessDpiAwareness(2) == 0) return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        // ---- 物理内存 ----
        public static bool TryGetMemory(out ulong total, out ulong avail,
            out ulong pageTotal, out ulong pageAvail, out uint load)
        {
            MEMORYSTATUSEX ms = new MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(ref ms))
            {
                total = ms.ullTotalPhys; avail = ms.ullAvailPhys;
                pageTotal = ms.ullTotalPageFile; pageAvail = ms.ullAvailPageFile;
                load = ms.dwMemoryLoad;
                return true;
            }
            total = avail = pageTotal = pageAvail = 0; load = 0;
            return false;
        }
    }

    // =====================================================================
    //  分层窗口表面（每像素 alpha 合成，圆角/阴影/半透明）
    // =====================================================================
    internal sealed class LayeredSurface : IDisposable
    {
        private IntPtr _screenDc, _memDc, _dib, _old, _bits;
        private int _w, _h;

        public void Present(IntPtr hwnd, Bitmap bmp, int left, int top)
        {
            if (_screenDc == IntPtr.Zero) _screenDc = Native.GetDC(IntPtr.Zero);
            if (_memDc == IntPtr.Zero) _memDc = Native.CreateCompatibleDC(_screenDc);

            if (_dib == IntPtr.Zero || bmp.Width != _w || bmp.Height != _h)
            {
                if (_old != IntPtr.Zero) { Native.SelectObject(_memDc, _old); _old = IntPtr.Zero; }
                if (_dib != IntPtr.Zero) { Native.DeleteObject(_dib); _dib = IntPtr.Zero; }

                Native.BITMAPINFO bi = new Native.BITMAPINFO();
                bi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
                bi.bmiHeader.biWidth = bmp.Width;
                bi.bmiHeader.biHeight = -bmp.Height;   // 自上而下
                bi.bmiHeader.biPlanes = 1;
                bi.bmiHeader.biBitCount = 32;
                bi.bmiHeader.biCompression = 0;        // BI_RGB

                _dib = Native.CreateDIBSection(_memDc, ref bi, 0, out _bits, IntPtr.Zero, 0);
                _old = Native.SelectObject(_memDc, _dib);
                _w = bmp.Width; _h = bmp.Height;
            }

            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int rowBytes = bmp.Width * 4;
                IntPtr rowPtr = bd.Scan0;
                for (int y = 0; y < bmp.Height; y++)
                {
                    Native.CopyMemory(IntPtr.Add(_bits, y * rowBytes),
                                      IntPtr.Add(rowPtr, y * bd.Stride), (IntPtr)rowBytes);
                }
            }
            finally { bmp.UnlockBits(bd); }

            Native.POINT dst = new Native.POINT(left, top);
            Native.SIZE size = new Native.SIZE(bmp.Width, bmp.Height);
            Native.POINT src = new Native.POINT(0, 0);
            Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION(0, 0, 255, 1); // AC_SRC_ALPHA
            bool ok = Native.UpdateLayeredWindow(hwnd, _screenDc, ref dst, ref size, _memDc, ref src,
                                       0, ref blend, Native.ULW_ALPHA);
            if (!ok)
                Log.Write("UpdateLayeredWindow failed err=" + Marshal.GetLastWin32Error()
                    + " size=" + bmp.Width + "x" + bmp.Height + " dib=" + _dib + " hwnd=" + hwnd);
        }

        public void Dispose()
        {
            if (_old != IntPtr.Zero) { Native.SelectObject(_memDc, _old); _old = IntPtr.Zero; }
            if (_dib != IntPtr.Zero) { Native.DeleteObject(_dib); _dib = IntPtr.Zero; }
            if (_memDc != IntPtr.Zero) { Native.DeleteDC(_memDc); _memDc = IntPtr.Zero; }
            if (_screenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, _screenDc); _screenDc = IntPtr.Zero; }
        }
    }

    // =====================================================================
    //  数据模型
    // =====================================================================
    internal sealed class GpuData
    {
        public int Index;
        public string Name = "GPU";
        public float Util;          // 0-100
        public float MemUtil;       // 0-100
        public ulong MemUsed, MemTotal;
        public int Temp;            // ℃
        public float Power;         // W
        public int Fan = -1;        // %  (-1 = 无风扇读数)
        public int Clock;           // MHz
        public int PState = -1;     // 0=P0 最高性能 … 15=P15 最低
    }

    internal sealed class DriveData
    {
        public string Name;         // "C:"
        public string Label;        // 卷标
        public ulong Total, Free;
        public float UsedPct;
    }

    // 本地模型已完成请求（/metrics.requests）与会话泳道数据
    internal sealed class MayaRequest
    {
        public double Time;          // 请求开始时刻（epoch 秒，服务端 requests[].time）
        public double Duration;
        public double PromptMs, DecodeMs;
        public long PromptTokens, Reused, OutputTokens, PromptTotal, PromptRead;
        public double DecodeTokS, HitRate;
        public double FirstTokenS, WrapupMs, EngineGenerated, DraftsOffered, DraftsAccepted;
        public string Finish = "";
        public double End { get { return Time + Duration; } }
    }

    internal sealed class SessionSeg
    {
        public string Phase = "";    // prefill / decode / queued
        public double Start, End;
        public SessionSeg Clone()
        {
            SessionSeg s = new SessionSeg();
            s.Phase = Phase; s.Start = Start; s.End = End;
            return s;
        }
    }

    internal sealed class SessionLane
    {
        public string Title = "";
        public string Source = "maya";  // local / lan / maya
        public string Phase = "done";   // prefill / decode / done / queued / stuck
        public string StateText = "";
        public string DetailText = "";
        public double Start, End;
        public double Progress;
        public bool Active;
        public List<SessionSeg> Segs = new List<SessionSeg>();
    }

    internal sealed class SessionBackend
    {
        public string Name = "";
        public string Model = "";
        public string Source = "";
        public bool Up, Busy, Reading;
        public string State = "";
        public double Elapsed, TokPerS, TokPerSMean, PrefillTokPerS, ReadingEta, Occupancy;
        public double ReadEstPct, ReadSpeed, ReadEstTokens;   // 读取提示的预估进度(0..1)、读取速度(tok/s)、预估已读 token
        public double RecentDecodeMean, LastDecodeTokS, LastTtftS;   // 近期已完成请求的纯解码速度与首字延迟
        public int RecentCount;
        public long PromptTokens, ReadDone, ReadTotal, Generated, MaxTokens, Queued;
        public List<SessionSeg> Merged = new List<SessionSeg>();
        // 备机 GPU 当前实际任务不是 Strata 时的展示字段（TaskKind 为空表示标准服务）
        public string TaskKind = "";
        public string CustomState = "";
        public double CustomPct;
        public string CustomProgress = "";
        public string CustomDetail = "";
        public string CustomLine1 = "";
        public string CustomLine2 = "";
    }

    internal sealed class SessionQueueItem
    {
        public string Title = "";
        public string Label = "";
        public string First = "";
        public string Conv = "";
        public string Sid = "";
        public double Waited;
        public long Tokens;
        public int N = 1;
    }

    internal static class SessionMath
    {
        // 会话进度图/忙碌占比的时间窗档位
        public static readonly int[] SpanPresets = new int[] { 600, 3600, 10800, 43200, 86400 };

        public static bool IsSpanPreset(int sec)
        {
            for (int i = 0; i < SpanPresets.Length; i++)
                if (SpanPresets[i] == sec) return true;
            return false;
        }

        public static int NormalizeSpan(int sec)
        {
            return IsSpanPreset(sec) ? sec : 3600;
        }

        public static int NextSpan(int sec)
        {
            int cur = NormalizeSpan(sec);
            for (int i = 0; i < SpanPresets.Length; i++)
            {
                if (SpanPresets[i] == cur) return SpanPresets[(i + 1) % SpanPresets.Length];
            }
            return SpanPresets[1];
        }

        public static string SpanShort(int sec)
        {
            if (sec >= 3600)
            {
                double h = sec / 3600.0;
                return h == Math.Floor(h) ? ((int)h) + "小时" : h.ToString("0.#") + "小时";
            }
            if (sec >= 60)
            {
                double m = sec / 60.0;
                return m == Math.Floor(m) ? ((int)m) + "分钟" : m.ToString("0.#") + "分钟";
            }
            return sec + "秒";
        }

        public static string SpanAgo(double sec)
        {
            return SpanShort((int)Math.Round(sec)) + "前";
        }

        private static long NewTokens(MayaRequest r)
        {
            if (r == null) return 0;
            long pt = r.PromptTotal > 0 ? r.PromptTotal : r.PromptTokens;
            if (r.PromptRead > 0) return r.PromptRead;
            long reused = Math.Max(0, r.Reused);
            return Math.Max(0, pt - reused);
        }

        /// <summary>
        /// 服务没有暴露实时读词进度/预填充速度时，用最近完成请求估算读提示剩余时间。
        /// 注意多轮聊天 prompt_total 包含大量缓存前缀，不能拿 prompt_ms/prompt_total 去线性乘总长度；
        /// 这里优先用「上一轮 prompt + 上一轮输出」还原本轮真正新增的 token 数，再按历史 prompt_ms 插值。
        /// </summary>
        public static double EstimateReadingEta(List<MayaRequest> reqs, long promptTokens, double elapsed)
        {
            if (reqs == null || reqs.Count == 0 || promptTokens <= 0) return 0;
            List<MayaRequest> recent = new List<MayaRequest>();
            for (int i = reqs.Count - 1; i >= 0 && recent.Count < 24; i--)
                if (reqs[i] != null) recent.Add(reqs[i]);
            recent.Sort(delegate(MayaRequest a, MayaRequest b) { return a.Time.CompareTo(b.Time); });

            double estMs = 0;
            bool got = false;

            // 1) 多轮续聊：本轮新增 ≈ 当前 prompt - 上一轮 prompt - 上一轮输出
            MayaRequest latest = null;
            for (int i = recent.Count - 1; i >= 0; i--)
            {
                MayaRequest r = recent[i];
                long pt = r.PromptTotal > 0 ? r.PromptTotal : r.PromptTokens;
                if (pt > 0 && r.PromptMs > 0) { latest = r; break; }
            }
            if (latest != null)
            {
                long latestTotal = latest.PromptTotal > 0 ? latest.PromptTotal : latest.PromptTokens;
                long prevOut = Math.Max(0, latest.OutputTokens);
                long deltaNew = promptTokens - latestTotal - prevOut;
                if (deltaNew > 0 && deltaNew <= 30000)
                {
                    List<MayaRequest> hist = new List<MayaRequest>();
                    for (int i = 0; i < recent.Count; i++)
                    {
                        MayaRequest r = recent[i];
                        if (r.PromptMs > 0 && NewTokens(r) > 0) hist.Add(r);
                    }
                    if (hist.Count > 0)
                    {
                        hist.Sort(delegate(MayaRequest a, MayaRequest b)
                        {
                            int c = NewTokens(a).CompareTo(NewTokens(b));
                            if (c != 0) return c;
                            return a.Time.CompareTo(b.Time);
                        });
                        if (deltaNew <= NewTokens(hist[0]))
                        {
                            estMs = hist[0].PromptMs;
                            got = true;
                        }
                        else if (deltaNew >= NewTokens(hist[hist.Count - 1]))
                        {
                            int n = hist.Count;
                            if (n >= 2)
                            {
                                long x0 = NewTokens(hist[n - 2]), x1 = NewTokens(hist[n - 1]);
                                double y0 = hist[n - 2].PromptMs, y1 = hist[n - 1].PromptMs;
                                double est = y1;
                                if (x1 > x0) est = y1 + (y1 - y0) * (double)(deltaNew - x1) / (x1 - x0);
                                if (est < y1) est = y1;
                                estMs = est;
                            }
                            else estMs = hist[hist.Count - 1].PromptMs;
                            got = true;
                        }
                        else
                        {
                            for (int i = 0; i < hist.Count - 1; i++)
                            {
                                long x0 = NewTokens(hist[i]), x1 = NewTokens(hist[i + 1]);
                                if (deltaNew >= x0 && deltaNew <= x1)
                                {
                                    double y0 = hist[i].PromptMs, y1 = hist[i + 1].PromptMs;
                                    double t = x1 > x0 ? (double)(deltaNew - x0) / (x1 - x0) : 0.0;
                                    estMs = y0 + (y1 - y0) * t;
                                    got = true;
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            // 2) 无法还原新增 token：用同量级上下文的中位数，只做轻微缩放
            if (!got)
            {
                List<double> same = new List<double>();
                double sumPt = 0;
                for (int i = 0; i < recent.Count; i++)
                {
                    MayaRequest r = recent[i];
                    long pt = r.PromptTotal > 0 ? r.PromptTotal : r.PromptTokens;
                    if (pt <= 0 || r.PromptMs <= 0) continue;
                    double ratio = (double)pt / promptTokens;
                    if (ratio >= 0.5 && ratio <= 1.6)
                    {
                        same.Add(r.PromptMs);
                        sumPt += pt;
                    }
                }
                if (same.Count > 0)
                {
                    same.Sort();
                    double med = same[same.Count / 2];
                    double avgPt = sumPt / same.Count;
                    double scale = promptTokens / avgPt;
                    if (scale < 0.8) scale = 0.8;
                    if (scale > 1.25) scale = 1.25;
                    estMs = med * scale;
                    got = true;
                }
            }

            // 3) 没有相近上下文：只取历史中位数，绝不按上下文长度放大
            if (!got)
            {
                List<double> all = new List<double>();
                for (int i = 0; i < recent.Count; i++)
                    if (recent[i].PromptMs > 0) all.Add(recent[i].PromptMs);
                if (all.Count > 0)
                {
                    all.Sort();
                    estMs = all[all.Count / 2];
                    got = true;
                }
            }

            if (!got || estMs <= 0) return 0;
            double eta = estMs / 1000.0 - (elapsed > 0 ? elapsed : 0);
            if (eta < 0.6) eta = 0.6;
            if (eta > 120) eta = 120;
            return eta;
        }
    }

    internal sealed class Snapshot
    {
        public DateTime Time = DateTime.Now;
        public float CpuTotal;
        public float[] Cores;
        public int CoreCount;
        public int BaseMhz;
        public GpuData[] Gpus = new GpuData[0];
        public ulong MemTotal, MemAvail, PageTotal, PageAvail;
        public DriveData[] Drives = new DriveData[0];
        public double DiskReadBps = double.NaN, DiskWriteBps = double.NaN;
        public double NetDownBps = double.NaN, NetUpBps = double.NaN;

        // Strata 大模型用量
        public long TokGenToday, TokPromptToday, TokGenTotal, TokPromptTotal;
        public long TokReqToday;
        public float TokRate;
        public bool TokFound;
        public int TokState;            // 0=空闲 1=读取提示 2=生成中

        // ComfyUI
        // 局域网 Strata
        public bool LanEnabled;
        public bool LanUp;
        public string LanModel = "";
        public long TokHitToday, TokMissToday, TokHitTotal, TokMissTotal;
        public double TokCostToday, TokCostTotal;
        public long TokUnsplitToday, TokUnsplitTotal;
        public double TokHitRatio;
        public int TokReqLastMin;

        // 视频（ComfyUI 产出）
        public int VidTodayCount, VidTotalCount;
        public int VidTodayVideos, VidTotalVideos, VidTodayImages, VidTotalImages;
        public double VidTodaySec, VidTotalSec, VidTodayCost, VidTotalCost;

        public bool LanHasTotals;
        public long LanOutToday, LanPromptToday, LanOutTotal, LanPromptTotal, LanReqToday;
        public long LanInTokens, LanHitTokens;
        public double LanCostToday, LanCostTotal;
        public bool LanBusy;
        public double LanTokPerS;
        public string LanPhase = "";

        // 备机硬件状态（来自备机 /metrics.hardware / hardware_static）
        public bool LanHwOk;
        public float LanCpu, LanGpuUtil, LanGpuTemp, LanGpuPower;
        public ulong LanGpuMemUsed, LanGpuMemTotal, LanRamUsed, LanRamTotal;
        public double LanDiskReadMBs, LanDiskWriteMBs;
        public string LanGpuName = "";
        public int LanCores, LanThreads;

        public bool ComfyUp;
        public int ComfyRunning, ComfyPending;
        public bool ComfyExecuting;
        public double ComfyElapsed, ComfyAvgJob;
        public int ComfyStepCur, ComfyStepTot;
        public string ComfyStepPct = "", ComfyStepRemain = "";
        public bool ComfyStepFresh;
        public bool LocalBusy;
        public double LocalElapsed, LocalTokPerS;
        public long LocalQueued, LocalGen, LocalMaxTok;
        public double LanElapsed;
        public long LanGen, LanMaxTok, LanQueued;
        public int ComfyProgVal, ComfyProgMax;
        public double TokIdleSec = 99999;

        // 本地 DeepSeek 模型（Delta serve_ds41，默认 127.0.0.1:8180）
        public bool MayaEnabled;
        public bool MayaUp;
        public bool MayaBusy;
        public string MayaModel = "";
        public string MayaState = "";      // idle / reading / generating / unloaded
        public string MayaPhase = "";      // thinking / answering / writing a tool call: xxx / reading the prompt
        public double MayaTokPerS, MayaTokPerSMean, MayaPrefillTokPerS;
        public long MayaPromptTokens, MayaGenerated, MayaMaxTokens, MayaQueued, MayaPromptReused;
        public double MayaElapsed;
        public double MayaVramHit;
        public long MayaReadPrompt, MayaReadTotal;     // 读取提示阶段已读/总 token
        public double MayaReadingEta;                  // 读取提示预计还需秒数（0=未知）
        public double MayaReadEstPct, MayaReadSpeed, MayaReadEstTokens;   // 读取提示预估进度(0..1)、读取速度(tok/s)、预估已读 token
        public bool MayaIsStrata;                      // 8180 当前是否为 Strata 引擎（字段更丰富）
        public string MayaEngineLabel = "本机 DeepSeek";
        public string MayaShortLabel = "DeepSeek";
        // 最近已完成请求的真实速度：decode_tok_s 为纯解码速度（不含读词/收尾），TTFT 为首字延迟
        public double MayaLastDecodeTokS, MayaLastTtftS, MayaLastPromptMs, MayaLastDurationS;
        public double MayaRecentDecodeMean, MayaRecentTtftMean, MayaDraftAcceptPct;
        public long MayaLastOutputTokens;
        public int MayaRecentCount;

        // 本地 DeepSeek 模型费用统计（与 Strata 同一价目表：按请求时刻峰谷单价增量入账）
        public long MayaPromptToday, MayaOutToday, MayaPromptTotal, MayaOutTotal, MayaReqToday;
        public long MayaReusedToday, MayaReusedTotal;
        public double MayaCostToday, MayaCostTotal;

        // 会话状态（融合隔壁 Strata 模型状态监控窗）
        public bool SessEnabled;
        public bool SessUp;
        public int SessActive;
        public int SessQueueCount;
        public double SessPhasePrefill, SessPhaseDecode, SessPhaseIdle;
        public double SessPfRate, SessDcRate;
        public bool SessPenaltyValid;
        public double SessPenaltyPct, SessSoloMean, SessConcMean;
        public int SessSoloN, SessConcN;
        public List<SessionLane> SessLanes = new List<SessionLane>();
        public List<SessionQueueItem> SessQueue = new List<SessionQueueItem>();
        public SessionBackend SessMayaB = new SessionBackend();
        public SessionBackend SessLocalB = new SessionBackend();
        public SessionBackend SessLanB = new SessionBackend();

        public static Snapshot Empty()
        {
            Snapshot s = new Snapshot();
            s.Cores = new float[0];
            int n = Environment.ProcessorCount;
            s.CoreCount = n;
            return s;
        }
    }

    internal static class Fmt
    {
        public static string Pct(float v)
        {
            string n = PctNum(v);
            return n == "--" ? "--" : n + "%";
        }

        /// <summary>只要数字部分（用于“大数字 + 小单位”排版）</summary>
        public static string PctNum(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "--";
            if (v < 0) v = 0; if (v > 100) v = 100;
            return (v < 10f ? v.ToString("0.0") : ((int)Math.Round(v)).ToString());
        }

        public static void BytesParts(double b, out string num, out string unit)
        {
            num = "--"; unit = "";
            if (double.IsNaN(b) || b < 0) return;
            if (b >= 1099511627776.0) { num = (b / 1099511627776.0).ToString("0.00"); unit = " TB"; }
            else if (b >= 1073741824.0) { num = (b / 1073741824.0).ToString("0.0"); unit = " GB"; }
            else if (b >= 1048576.0) { num = (b / 1048576.0).ToString("0.0"); unit = " MB"; }
            else if (b >= 1024.0) { num = (b / 1024.0).ToString("0"); unit = " KB"; }
            else { num = b.ToString("0"); unit = " B"; }
        }

        public static string Bytes(double b)
        {
            string n, u;
            BytesParts(b, out n, out u);
            return n + u;
        }

        public static void RateParts(double bps, out string num, out string unit)
        {
            string n, u;
            BytesParts(bps, out n, out u);
            num = n;
            unit = n == "--" ? "" : u + "/s";
        }

        public static string Rate(double bps)
        {
            string n, u;
            RateParts(bps, out n, out u);
            return n + u;
        }

        public static string GhzNum(int mhz) { return (mhz / 1000.0).ToString("0.00"); }

        public static string Duration(double sec)
        {
            if (sec < 90) return ((int)Math.Round(sec)) + " 秒";
            if (sec < 5400) return ((int)Math.Round(sec / 60)) + " 分钟";
            return (sec / 3600).ToString("0.0") + " 小时";
        }

        /// <summary>预计剩余时间：比 Duration 更细，保留分钟下的秒数，便于观察 ETA 是否在稳定减少。</summary>
        public static string Eta(double sec)
        {
            if (double.IsNaN(sec) || double.IsInfinity(sec) || sec < 0) sec = 0;
            if (sec < 90) return ((int)Math.Round(sec)) + "秒";
            if (sec < 3600)
            {
                int total = (int)Math.Round(sec);
                int m = total / 60, s = total % 60;
                if (s == 0) return m + "分钟";
                return m + "分" + s + "秒";
            }
            int tm = (int)Math.Round(sec / 60.0);
            int hh = tm / 60, mm = tm % 60;
            return mm > 0 ? hh + "小时" + mm + "分" : hh + "小时";
        }

        /// <summary>大数缩写（中文）：12345 → 1.2万，123456789 → 1.23亿</summary>
        public static void CountParts(long n, out string num, out string unit)
        {
            num = "0"; unit = "";
            if (n < 0) n = 0;
            if (n < 10000) { num = n.ToString("N0"); return; }
            if (n < 100000000) { num = (n / 10000.0).ToString("0.0"); unit = "万"; return; }
            num = (n / 100000000.0).ToString(n < 1000000000 ? "0.00" : "0.0"); unit = "亿";
        }

        public static string Count(long n)
        {
            string a, b;
            CountParts(n, out a, out b);
            return a + b;
        }

        public static string Gb(ulong bytes) { return (bytes / 1073741824.0).ToString("0.0"); }

        public static string Ghz(int mhz) { return (mhz / 1000.0).ToString("0.00") + " GHz"; }
    }

    // =====================================================================
    //  CPU 采样（NtQuerySystemInformation，无需性能计数器）
    // =====================================================================
    internal sealed class CpuMeter
    {
        private long[] _prevIdle = new long[0];
        private long[] _prevTotal = new long[0];
        private IntPtr _buf = IntPtr.Zero;
        private int _bufSize;

        public void Prime()
        {
            float t; float[] c; int n;
            Sample(out t, out c, out n);
        }

        public void Sample(out float total, out float[] cores, out int count)
        {
            total = 0; cores = null; count = Environment.ProcessorCount;

            int stride = Marshal.SizeOf(typeof(Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION));
            int need = stride * count;
            // 注意：该 API 要求缓冲区大小恰好等于所需字节数，多给会返回 STATUS_INFO_LENGTH_MISMATCH
            if (_buf == IntPtr.Zero || _bufSize != need)
            {
                if (_buf != IntPtr.Zero) Marshal.FreeHGlobal(_buf);
                _bufSize = need;
                _buf = Marshal.AllocHGlobal(need);
            }

            int len;
            int status = Native.NtQuerySystemInformation(
                Native.SystemProcessorPerformanceInformation, _buf, _bufSize, out len);
            if (status != 0)
            {
                FallbackTotal(out total);
                return;
            }

            if (_prevIdle.Length != count)
            {
                _prevIdle = new long[count];
                _prevTotal = new long[count];
            }

            cores = new float[count];
            long sumIdle = 0, sumTotal = 0;

            for (int i = 0; i < count; i++)
            {
                Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION info =
                    (Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION)
                    Marshal.PtrToStructure(IntPtr.Add(_buf, i * stride),
                        typeof(Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION));

                long idle = info.IdleTime;
                long totalTime = info.KernelTime + info.UserTime;   // Kernel 已含 Idle

                long dIdle = idle - _prevIdle[i];
                long dTotal = totalTime - _prevTotal[i];
                _prevIdle[i] = idle; _prevTotal[i] = totalTime;

                float pct = 0f;
                if (dTotal > 0) pct = (float)(100.0 * (1.0 - (double)dIdle / dTotal));
                if (pct < 0f) pct = 0f; if (pct > 100f) pct = 100f;
                cores[i] = pct;

                sumIdle += dIdle;
                sumTotal += dTotal;
            }

            if (sumTotal > 0)
                total = (float)(100.0 * (1.0 - (double)sumIdle / sumTotal));
            if (total < 0f) total = 0f; if (total > 100f) total = 100f;
        }

        /// <summary>整体 CPU 兜底：GetSystemTimes（无逐核数据）</summary>
        private void FallbackTotal(out float total)
        {
            total = 0f;
            ulong idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return;
            if (_prevSysTotal == 0) { _prevSysTotal = kernel + user; _prevSysIdle = idle; return; }
            ulong dTotal = (kernel + user) - _prevSysTotal;
            ulong dIdle = idle - _prevSysIdle;
            _prevSysTotal = kernel + user; _prevSysIdle = idle;
            if (dTotal > 0) total = (float)(100.0 * (1.0 - (double)dIdle / dTotal));
            if (total < 0f) total = 0f; if (total > 100f) total = 100f;
        }

        private ulong _prevSysTotal, _prevSysIdle;

        public void Dispose()
        {
            if (_buf != IntPtr.Zero) { Marshal.FreeHGlobal(_buf); _buf = IntPtr.Zero; }
        }
    }

    // =====================================================================
    //  GPU 采样（NVML 直读，失败时回退 nvidia-smi）
    // =====================================================================
    internal sealed class GpuMeter
    {
        // ---- NVML ----
        [StructLayout(LayoutKind.Sequential)]
        private struct nvmlUtilization_t { public uint gpu, memory; }

        [StructLayout(LayoutKind.Sequential)]
        private struct nvmlMemory_t { public ulong total, free, used; }

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlInit_v2();
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlShutdown();
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out nvmlUtilization_t u);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out nvmlMemory_t mem);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint temp);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint percent);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetClockInfo(IntPtr device, uint type, out uint mhz);
        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int nvmlDeviceGetPerformanceState(IntPtr device, out uint pstate);

        private bool _nvmlReady;
        private IntPtr[] _devices = new IntPtr[0];
        private string[] _names = new string[0];
        private bool _smiChecked;
        private bool _smiOk;
        private string _smiError;

        private readonly bool _preferSmi;

        public GpuMeter(bool preferSmi)
        {
            _preferSmi = preferSmi;
            if (preferSmi) { Log.Write("GPU: 上次运行异常退出，本次改用 nvidia-smi 采集"); return; }
            try
            {
                if (nvmlInit_v2() == 0)
                {
                    uint count;
                    if (nvmlDeviceGetCount_v2(out count) == 0 && count > 0)
                    {
                        _devices = new IntPtr[count];
                        _names = new string[count];
                        int ok = 0;
                        for (uint i = 0; i < count; i++)
                        {
                            IntPtr dev;
                            if (nvmlDeviceGetHandleByIndex_v2(i, out dev) == 0)
                            {
                                _devices[i] = dev;
                                StringBuilder sb = new StringBuilder(128);
                                nvmlDeviceGetName(dev, sb, 128);
                                _names[i] = sb.ToString();
                                ok++;
                            }
                        }
                        _nvmlReady = ok > 0;
                        if (!_nvmlReady) nvmlShutdown();
                    }
                }
            }
            catch { _nvmlReady = false; }
        }

        public bool Available { get { return _nvmlReady || ProbeSmi(); } }

        public GpuData[] Sample()
        {
            if (_nvmlReady) return SampleNvml();
            return SampleSmi();
        }

        private GpuData[] SampleNvml()
        {
            List<GpuData> list = new List<GpuData>(_devices.Length);
            for (int i = 0; i < _devices.Length; i++)
            {
                IntPtr d = _devices[i];
                if (d == IntPtr.Zero) continue;
                GpuData g = new GpuData();
                g.Index = i;
                g.Name = _names[i] ?? "GPU";
                try
                {
                    nvmlUtilization_t u;
                    if (nvmlDeviceGetUtilizationRates(d, out u) == 0)
                    { g.Util = u.gpu; g.MemUtil = u.memory; }

                    nvmlMemory_t m;
                    if (nvmlDeviceGetMemoryInfo(d, out m) == 0)
                    {
                        g.MemTotal = m.total; g.MemUsed = m.used;
                        if (m.total > 0) g.MemUtil = (float)(100.0 * m.used / m.total);
                    }

                    uint t;
                    if (nvmlDeviceGetTemperature(d, 0, out t) == 0) g.Temp = (int)t;

                    uint p;
                    if (nvmlDeviceGetPowerUsage(d, out p) == 0) g.Power = p / 1000f;

                    uint fan;
                    if (nvmlDeviceGetFanSpeed(d, out fan) == 0) g.Fan = (int)fan;

                    uint clk;
                    if (nvmlDeviceGetClockInfo(d, 0, out clk) == 0) g.Clock = (int)clk;

                    uint pst;
                    if (nvmlDeviceGetPerformanceState(d, out pst) == 0) g.PState = (int)pst;
                }
                catch { }
                list.Add(g);
            }
            return list.ToArray();
        }

        // ---- nvidia-smi 回退 ----
        private bool ProbeSmi()
        {
            if (_smiChecked) return _smiOk;
            _smiChecked = true;
            try
            {
                string outp = RunSmi();
                _smiOk = !string.IsNullOrEmpty(outp);
            }
            catch (Exception ex) { _smiOk = false; _smiError = ex.Message; }
            return _smiOk;
        }

        private static string RunSmi()
        {
            ProcessStartInfo psi = new ProcessStartInfo("nvidia-smi.exe",
                "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw,fan.speed,clocks.current.graphics,pstate --format=csv,noheader,nounits");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string s = p.StandardOutput.ReadToEnd();
                p.WaitForExit(4000);
                return s;
            }
        }

        private GpuData[] _smiCache;
        private DateTime _smiAt = DateTime.MinValue;

        private GpuData[] SampleSmi()
        {
            if (_smiCache != null && (DateTime.Now - _smiAt).TotalSeconds < 2) return _smiCache;
            _smiAt = DateTime.Now;
            List<GpuData> list = new List<GpuData>();
            if (!ProbeSmi()) return list.ToArray();
            try
            {
                string outp = RunSmi();
                string[] lines = outp.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                int idx = 0;
                foreach (string line in lines)
                {
                    string[] parts = line.Split(',');
                    if (parts.Length < 4) continue;
                    GpuData g = new GpuData();
                    g.Index = idx++;
                    g.Name = parts[0].Trim();
                    g.Util = (float)ParseNum(parts[1]);
                    // nvidia-smi 的显存单位是 MiB，换算成字节
                    g.MemUsed = (ulong)Math.Max(0, ParseNum(parts[2])) * 1024UL * 1024UL;
                    g.MemTotal = (ulong)Math.Max(0, ParseNum(parts[3])) * 1024UL * 1024UL;
                    if (g.MemTotal > 0) g.MemUsed = Math.Min(g.MemUsed, g.MemTotal);
                    if (g.MemTotal > 0) g.MemUtil = (float)(100.0 * g.MemUsed / g.MemTotal);
                    if (parts.Length > 4) g.Temp = (int)ParseNum(parts[4]);
                    if (parts.Length > 5) g.Power = (float)ParseNum(parts[5]);
                    if (parts.Length > 6) { double f = ParseNum(parts[6]); g.Fan = f < 0 ? -1 : (int)f; }
                    if (parts.Length > 7) g.Clock = (int)ParseNum(parts[7]);
                    if (parts.Length > 8)
                    {
                        string ps = parts[8].Trim().TrimStart('P', 'p');
                        double pv;
                        if (double.TryParse(ps, NumberStyles.Float, CultureInfo.InvariantCulture, out pv))
                            g.PState = (int)pv;
                    }
                    list.Add(g);
                }
            }
            catch { }
            _smiCache = list.ToArray();
            return _smiCache;
        }

        private static double ParseNum(string s)
        {
            s = s.Trim().Replace("[N/A]", "-1").Replace("N/A", "-1");
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return -1;
        }

        public void Dispose()
        {
            if (_nvmlReady) { try { nvmlShutdown(); } catch { } _nvmlReady = false; }
        }
    }

    // =====================================================================
    //  磁盘 & 网络（性能计数器，失败则优雅降级）
    // =====================================================================
    internal sealed class IoMeter
    {
        private PerformanceCounter _diskRead, _diskWrite;
        private List<PerformanceCounter> _netRx = new List<PerformanceCounter>();
        private List<PerformanceCounter> _netTx = new List<PerformanceCounter>();
        private bool _diskTried, _netTried;

        public void InitDisk()
        {
            if (_diskTried) return;
            _diskTried = true;
            string[] cats = new string[] { "LogicalDisk", "PhysicalDisk" };
            foreach (string cat in cats)
            {
                foreach (string inst in new string[] { "_Total", "0 C:" })
                {
                    try
                    {
                        PerformanceCounter r = new PerformanceCounter(cat, "Disk Read Bytes/sec", inst, true);
                        PerformanceCounter w = new PerformanceCounter(cat, "Disk Write Bytes/sec", inst, true);
                        r.NextValue(); w.NextValue();     // 预热
                        _diskRead = r; _diskWrite = w;
                        return;
                    }
                    catch { }
                }
            }
        }

        public void InitNet()
        {
            if (_netTried) return;
            _netTried = true;
            try
            {
                PerformanceCounterCategory cat = new PerformanceCounterCategory("Network Interface");
                string[] insts = cat.GetInstanceNames();
                foreach (string inst in insts)
                {
                    string low = inst.ToLowerInvariant();
                    if (low.Contains("loopback") || low.Contains("isatap") || low.Contains("teredo")
                        || low.Contains("pseudo")) continue;
                    try
                    {
                        PerformanceCounter rx = new PerformanceCounter("Network Interface", "Bytes Received/sec", inst, true);
                        PerformanceCounter tx = new PerformanceCounter("Network Interface", "Bytes Sent/sec", inst, true);
                        rx.NextValue(); tx.NextValue();
                        _netRx.Add(rx); _netTx.Add(tx);
                    }
                    catch { }
                }
            }
            catch { }
        }

        public void ReadDisk(out double read, out double write)
        {
            read = double.NaN; write = double.NaN;
            if (_diskRead == null) return;
            try
            {
                read = _diskRead.NextValue();
                write = _diskWrite.NextValue();
                if (read < 0) read = 0;
                if (write < 0) write = 0;
            }
            catch { _diskRead = null; }
        }

        public void ReadNet(out double down, out double up)
        {
            down = double.NaN; up = double.NaN;
            if (_netRx.Count == 0) return;
            try
            {
                double d = 0, u = 0;
                for (int i = 0; i < _netRx.Count; i++) { d += _netRx[i].NextValue(); u += _netTx[i].NextValue(); }
                down = Math.Max(0, d); up = Math.Max(0, u);
            }
            catch { }
        }

        public void Dispose()
        {
            try { if (_diskRead != null) _diskRead.Dispose(); } catch { }
            try { if (_diskWrite != null) _diskWrite.Dispose(); } catch { }
            foreach (PerformanceCounter c in _netRx) { try { c.Dispose(); } catch { } }
            foreach (PerformanceCounter c in _netTx) { try { c.Dispose(); } catch { } }
            _netRx.Clear(); _netTx.Clear();
        }
    }

    // =====================================================================
    //  数据目录（%APPDATA% 不可写时退回 exe 同目录）
    // =====================================================================
    internal static class AppPaths
    {
        private static string _dir;

        public static string DataDir
        {
            get
            {
                if (_dir != null) return _dir;
                string app = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FloatMonitor");
                if (CanWrite(app)) { _dir = app; return _dir; }
                _dir = Application.StartupPath;
                return _dir;
            }
        }

        public static bool CanWrite(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".probe");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }
    }

    // =====================================================================
    //  本地规范费用账本（只追加，不改历史）
    //  首次启动把各计费状态文件里的历史累计固化成 base 行；
    //  之后只把各组件新增费用作为 delta 追加，界面总费用只读账本。
    //  这样备机离线、任务切换、程序重启或界面改版都不会再让总费用忽大忽小。
    // =====================================================================
    internal static class CostLedger
    {
        private static readonly object Sync = new object();
        private static readonly string[] Names = new string[] { "local", "lan", "maya", "video" };
        private static readonly Dictionary<string, double> _total = new Dictionary<string, double>();
        private static readonly Dictionary<string, double> _today = new Dictionary<string, double>();
        private static readonly Dictionary<string, double> _pending = new Dictionary<string, double>();
        private static readonly Dictionary<string, double> _pendingHist = new Dictionary<string, double>();
        private static readonly HashSet<string> _base = new HashSet<string>();
        private static string _path;
        private static string _day = DateTime.Now.ToString("yyyy-MM-dd");
        private static DateTime _lastFlush = DateTime.MinValue;
        private static bool _inited;
        private const double Eps = 0.000001;

        private const string Header =
            "# FloatMonitor cost ledger v1 — append-only\r\n" +
            "# base: time|base|component|total|today|day\r\n" +
            "# delta: time|delta|component|amount|day\r\n" +
            "# hist: time|hist|component|amount|day  (historical backfill; total only, not today)\r\n";

        public static void Init()
        {
            lock (Sync) { InitLocked(); }
        }

        private static void InitLocked()
        {
            if (_inited) return;
            _inited = true;
            if (_path == null) _path = Path.Combine(AppPaths.DataDir, "cost-ledger.log");
            _day = DateTime.Now.ToString("yyyy-MM-dd");
            for (int i = 0; i < Names.Length; i++)
            {
                string n = Names[i];
                if (!_total.ContainsKey(n)) _total[n] = 0;
                if (!_today.ContainsKey(n)) _today[n] = 0;
                if (!_pending.ContainsKey(n)) _pending[n] = 0;
                if (!_pendingHist.ContainsKey(n)) _pendingHist[n] = 0;
            }
            try
            {
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (!File.Exists(_path)) File.WriteAllText(_path, Header, Encoding.UTF8);
            }
            catch { }
            try
            {
                if (File.Exists(_path)) LoadLocked();
            }
            catch { }
            for (int i = 0; i < Names.Length; i++)
            {
                string n = Names[i];
                if (_base.Contains(n)) continue;
                double total, today;
                string stateDay;
                ReadStateLocked(n, out total, out today, out stateDay);
                if (stateDay != _day) today = 0;
                TryAppendBaseLocked(n, total, today, _day);
                _base.Add(n);
                _total[n] = total;
                _today[n] = today;
            }
        }

        private static void LoadLocked()
        {
            foreach (string raw in File.ReadAllLines(_path, Encoding.UTF8))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] p = raw.Split('|');
                if (p.Length < 5) continue;
                string kind = p[1];
                string comp = p[2];
                if (Array.IndexOf(Names, comp) < 0) continue;
                if (kind == "base" && p.Length >= 6)
                {
                    double total, today;
                    if (!Dbl(p[3], out total) || !Dbl(p[4], out today)) continue;
                    string day = p[5];
                    if (_base.Contains(comp)) continue;
                    _base.Add(comp);
                    _total[comp] = total;
                    if (day == _day) _today[comp] += today;
                }
                else if (kind == "delta")
                {
                    double amt;
                    if (!Dbl(p[3], out amt) || amt < 0) continue;
                    _total[comp] += amt;
                    if (p[4] == _day) _today[comp] += amt;
                }
                else if (kind == "hist")
                {
                    double amt;
                    if (!Dbl(p[3], out amt) || amt < 0) continue;
                    _total[comp] += amt;
                }
            }
        }

        private static bool Dbl(string s, out double v)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        private static void ReadStateLocked(string name, out double total, out double today, out string stateDay)
        {
            total = 0; today = 0; stateDay = "";
            string file, kTotal, kToday;
            if (name == "local") { file = "strata-tokens.txt"; kTotal = "cost_total"; kToday = "cost_today"; }
            else if (name == "lan") { file = "lan-tokens.txt"; kTotal = "cost_total"; kToday = "cost_today"; }
            else if (name == "maya") { file = "maya-tokens.txt"; kTotal = "cost_total"; kToday = "cost_today"; }
            else { file = "video-tokens.txt"; kTotal = "total_cost"; kToday = "today_cost"; }
            try
            {
                string path = Path.Combine(AppPaths.DataDir, file);
                if (!File.Exists(path)) return;
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq);
                    string v = raw.Substring(eq + 1);
                    if (k == "day") stateDay = v;
                    else if (k == kTotal) Dbl(v, out total);
                    else if (k == kToday) Dbl(v, out today);
                }
            }
            catch { }
        }

        private static bool TryAppendBaseLocked(string comp, double total, double today, string day)
        {
            string line = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) +
                "|base|" + comp + "|" + total.ToString("0.000000", CultureInfo.InvariantCulture) +
                "|" + today.ToString("0.000000", CultureInfo.InvariantCulture) + "|" + day;
            return AppendLineLocked(line);
        }

        private static bool AppendLineLocked(string line)
        {
            try
            {
                if (_path == null) _path = Path.Combine(AppPaths.DataDir, "cost-ledger.log");
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (!File.Exists(_path)) File.WriteAllText(_path, Header, Encoding.UTF8);
                File.AppendAllText(_path, line + "\r\n", Encoding.UTF8);
                return true;
            }
            catch { return false; }
        }

        private static void FlushLocked(DateTime now, string day)
        {
            bool any = false;
            for (int i = 0; i < Names.Length; i++)
            {
                string n = Names[i];
                double amt = _pending[n];
                if (amt > Eps)
                {
                    string line = now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) +
                        "|delta|" + n + "|" + amt.ToString("0.000000", CultureInfo.InvariantCulture) + "|" + day;
                    if (AppendLineLocked(line))
                    {
                        _pending[n] = 0;
                        any = true;
                    }
                }
                double hamt = _pendingHist[n];
                if (hamt > Eps)
                {
                    string hline = now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) +
                        "|hist|" + n + "|" + hamt.ToString("0.000000", CultureInfo.InvariantCulture) + "|" + day;
                    if (AppendLineLocked(hline))
                    {
                        _pendingHist[n] = 0;
                        any = true;
                    }
                }
            }
            if (any) _lastFlush = now;
        }

        public static void Flush()
        {
            lock (Sync)
            {
                InitLocked();
                FlushLocked(DateTime.Now, _day);
            }
        }

        // 把各跟踪器当前累计值与账本对齐：只接受真正的增量，下降/离线/启动未加载都不影响总账。
        // videoToday 是 ComfyUI 媒体今天的新增费用（按产出文件日期归属），用于区分历史补录，避免旧产出推高今日费用。
        public static void SyncCosts(double local, double lan, double maya, double video, double videoToday)
        {
            lock (Sync)
            {
                InitLocked();
                DateTime now = DateTime.Now;
                string day = now.ToString("yyyy-MM-dd");
                if (day != _day)
                {
                    FlushLocked(now, _day);
                    _day = day;
                    for (int i = 0; i < Names.Length; i++) _today[Names[i]] = 0;
                }
                double[] vals = new double[] { local, lan, maya, video };
                for (int i = 0; i < Names.Length; i++)
                {
                    double v = vals[i];
                    if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) continue;
                    double cur = _total[Names[i]];
                    if (v > cur + Eps)
                    {
                        double d = v - cur;
                        _total[Names[i]] = v;
                        if (Names[i] == "video")
                        {
                            double vToday = 0;
                            if (!double.IsNaN(videoToday) && !double.IsInfinity(videoToday) && videoToday > 0)
                                vToday = Math.Min(d, Math.Max(0.0, videoToday - _today["video"]));
                            double hist = d - vToday;
                            _today["video"] += vToday;
                            _pending["video"] += vToday;
                            _pendingHist["video"] += hist;
                        }
                        else
                        {
                            _today[Names[i]] += d;
                            _pending[Names[i]] += d;
                        }
                    }
                }
                double pend = 0;
                for (int i = 0; i < Names.Length; i++) pend += _pending[Names[i]] + _pendingHist[Names[i]];
                if (pend > Eps && (now - _lastFlush).TotalSeconds >= 120.0)
                    FlushLocked(now, _day);
            }
        }

        private static double Get(string name)
        {
            lock (Sync)
            {
                InitLocked();
                double v;
                return _total.TryGetValue(name, out v) ? v : 0;
            }
        }

        private static double GetToday(string name)
        {
            lock (Sync)
            {
                InitLocked();
                if (DateTime.Now.ToString("yyyy-MM-dd") != _day) return 0;
                double v;
                return _today.TryGetValue(name, out v) ? v : 0;
            }
        }

        public static double LocalTotal { get { return Get("local"); } }
        public static double LocalToday { get { return GetToday("local"); } }
        public static double LanTotal { get { return Get("lan"); } }
        public static double LanToday { get { return GetToday("lan"); } }
        public static double MayaTotal { get { return Get("maya"); } }
        public static double MayaToday { get { return GetToday("maya"); } }
        public static double VideoTotal { get { return Get("video"); } }
        public static double VideoToday { get { return GetToday("video"); } }
    }

    // =====================================================================
    //  本地忙闲历史（只存已完成忙碌区间，供 12h/24h 占用轨与忙碌% 使用）
    //  服务端 /metrics 默认只回最近 12 条、最多保留 500 条请求，单靠它无法覆盖 24 小时；
    //  这里把历史区间持久化到 activity-history.log，并从已有硬件关键日志 / DSH 代理日志回填。
    // =====================================================================
    internal static class ActivityHistory
    {
        private sealed class ActInterval
        {
            public string Source;
            public double Start, End;
            public string Phase;
        }

        private static readonly object Sync = new object();
        private static readonly List<ActInterval> _items = new List<ActInterval>();
        private static readonly Dictionary<string, bool> _live = new Dictionary<string, bool>();
        private static readonly Dictionary<string, double> _liveStart = new Dictionary<string, double>();
        private static readonly Dictionary<string, double> _bootStart = new Dictionary<string, double>();
        private static readonly DateTime EpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static string _path;
        private static bool _inited;
        private static bool _needRewrite;
        private const double KeepSeconds = 168.0 * 3600.0;   // 保留 7 天
        private const string Header =
            "# FloatMonitor activity history v1 — completed busy intervals\r\n" +
            "# source|start_epoch|end_epoch|phase\r\n";

        private static double EpochOf(DateTime local)
        {
            return (local.ToUniversalTime() - EpochUtc).TotalSeconds;
        }

        public static void Init()
        {
            lock (Sync) { InitLocked(); }
        }

        private static void InitLocked()
        {
            if (_inited) return;
            _inited = true;
            _path = Path.Combine(AppPaths.DataDir, "activity-history.log");
            _live["maya"] = false; _live["lan"] = false;
            _liveStart["maya"] = 0; _liveStart["lan"] = 0;
            _bootStart["maya"] = 0; _bootStart["lan"] = 0;
            LoadLocked();
            try { ImportHardwareLogsLocked(); } catch { }
            try { ImportProxyLogsLocked(); } catch { }
            try { PruneAndRewriteLocked(); } catch { }
        }

        private static string[] ReadLinesShared(string path)
        {
            List<string> list = new List<string>();
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                string line;
                while ((line = sr.ReadLine()) != null) list.Add(line);
            }
            return list.ToArray();
        }

        private static void LoadLocked()
        {
            try
            {
                if (!File.Exists(_path)) return;
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string raw in File.ReadAllLines(_path, Encoding.UTF8))
                {
                    if (raw.Length == 0 || raw[0] == '#') continue;
                    string[] p = raw.Split('|');
                    if (p.Length < 4) continue;
                    // 文件格式：source|start_epoch|end_epoch|phase
                    string src = p[0];
                    if (src != "maya" && src != "lan") continue;
                    double a, b;
                    if (!double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out a)) continue;
                    if (!double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out b)) continue;
                    if (b <= a) continue;
                    if (!seen.Add(raw)) { _needRewrite = true; continue; }
                    ActInterval it = new ActInterval();
                    it.Source = src; it.Start = a; it.End = b; it.Phase = p[3] == "prefill" ? "prefill" : "busy";
                    _items.Add(it);
                }
            }
            catch { }
        }

        private static void PruneAndRewriteLocked()
        {
            double cut = DateTime.UtcNow.Subtract(EpochUtc).TotalSeconds - KeepSeconds;
            int removed = _items.RemoveAll(delegate(ActInterval x) { return x.End < cut; });
            if (removed == 0 && !_needRewrite) return;
            _needRewrite = false;
            StringBuilder sb = new StringBuilder(Header.Length + _items.Count * 48);
            sb.Append(Header);
            for (int i = 0; i < _items.Count; i++)
            {
                ActInterval x = _items[i];
                sb.Append(x.Source).Append('|')
                  .Append(x.Start.ToString("0.000", CultureInfo.InvariantCulture)).Append('|')
                  .Append(x.End.ToString("0.000", CultureInfo.InvariantCulture)).Append('|')
                  .Append(x.Phase).Append("\r\n");
            }
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            try { if (File.Exists(_path)) File.Delete(_path); } catch { }
            try { File.Move(tmp, _path); } catch { }
        }

        private static void AppendLocked(ActInterval it)
        {
            try
            {
                if (_path == null) _path = Path.Combine(AppPaths.DataDir, "activity-history.log");
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (!File.Exists(_path)) File.WriteAllText(_path, Header, new UTF8Encoding(false));
                string line = it.Source + "|" + it.Start.ToString("0.000", CultureInfo.InvariantCulture) +
                    "|" + it.End.ToString("0.000", CultureInfo.InvariantCulture) + "|" + it.Phase;
                File.AppendAllText(_path, line + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        // 只追加已有区间没有覆盖到的部分。旧逻辑在新区间已有 70% 被覆盖时整段跳过，
        // 导致“重启截断的区间”只补回一部分后，完整硬件区间因覆盖率 90%+ 被丢弃，前几十分钟仍是空白。
        // 硬件/代理日志同一请求边界约有 1 秒差，已有区间两侧各容忍 0.75 秒，避免生成大量碎片。
        private static void AddIfNewLocked(string src, double start, double end, string phase)
        {
            if (end - start < 0.35 || start <= 0 || end <= start) return;
            List<double[]> rem = new List<double[]>();
            rem.Add(new double[] { start, end });
            for (int i = 0; i < _items.Count && rem.Count > 0; i++)
            {
                ActInterval x = _items[i];
                if (x.Source != src) continue;
                double xs = x.Start - 0.75, xe = x.End + 0.75;
                if (xe <= start || xs >= end) continue;
                List<double[]> next = new List<double[]>();
                for (int r = 0; r < rem.Count; r++)
                {
                    double a = rem[r][0], b = rem[r][1];
                    if (xe <= a || xs >= b) { next.Add(rem[r]); continue; }
                    if (xs > a) next.Add(new double[] { a, Math.Min(xs, b) });
                    if (xe < b) next.Add(new double[] { Math.Max(xe, a), b });
                }
                rem = next;
            }
            for (int r = 0; r < rem.Count; r++)
            {
                double a = rem[r][0], b = rem[r][1];
                if (b - a < 0.35) continue;
                ActInterval it = new ActInterval();
                it.Source = src; it.Start = a; it.End = b; it.Phase = phase;
                _items.Add(it);
                AppendLocked(it);
            }
        }

        private static bool TryParseTimestamp(string line, out double epoch, out string rest)
        {
            epoch = 0; rest = "";
            if (line == null || line.Length < 20) return false;
            DateTime dt;
            if (!DateTime.TryParseExact(line.Substring(0, 19), "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt)) return false;
            epoch = EpochOf(dt);
            rest = line.Substring(19).TrimStart();
            return true;
        }

        private static void ImportHardwareLogsLocked()
        {
            string dir = AppPaths.DataDir;
            string[] files = new string[] { Path.Combine(dir, "hardware.log.1"), Path.Combine(dir, "hardware.log") };
            bool localOpen = false, lanOpen = false;
            double localStart = 0, lanStart = 0;
            string lanBusyKey = "";
            for (int fi = 0; fi < files.Length; fi++)
            {
                if (!File.Exists(files[fi])) continue;
                string[] lines = ReadLinesShared(files[fi]);
                for (int li = 0; li < lines.Length; li++)
                {
                    string line = lines[li];
                    double t; string rest;
                    if (!TryParseTimestamp(line, out t, out rest)) continue;
                    if (rest.StartsWith("LOCAL ", StringComparison.Ordinal))
                    {
                        string tail = rest.Substring(6);
                        int k = tail.IndexOf(" -> ", StringComparison.Ordinal);
                        if (k < 0) continue;
                        string oldT = tail.Substring(0, k).Trim();
                        string np = tail.Substring(k + 4);
                        int sp = np.IndexOf(' ');
                        string newT = sp >= 0 ? np.Substring(0, sp) : np;
                        if (newT == "DeepSeek")
                        {
                            if (!localOpen) { localOpen = true; localStart = t; }
                        }
                        else if (oldT == "DeepSeek" && localOpen)
                        {
                            if (t > localStart) AddIfNewLocked("maya", localStart, t, "busy");
                            localOpen = false;
                        }
                    }
                    else if (rest.StartsWith("LAN ", StringComparison.Ordinal))
                    {
                        string tail = rest.Substring(4);
                        if (tail.StartsWith("init ", StringComparison.Ordinal) || tail.StartsWith("HOT ", StringComparison.Ordinal)) continue;
                        int k = tail.IndexOf(" -> ", StringComparison.Ordinal);
                        if (k < 0) continue;
                        string oldKey = tail.Substring(0, k).Trim();
                        string np = tail.Substring(k + 4);
                        int sp = np.IndexOf(' ');
                        string newKey = sp >= 0 ? np.Substring(0, sp) : np;
                        bool newStrataBusy = newKey.StartsWith("strata:", StringComparison.Ordinal) && newKey.EndsWith(":busy", StringComparison.Ordinal);
                        bool oldStrataBusy = oldKey.StartsWith("strata:", StringComparison.Ordinal) && oldKey.EndsWith(":busy", StringComparison.Ordinal);
                        if (newStrataBusy)
                        {
                            if (lanOpen && newKey != lanBusyKey)
                            {
                                if (t > lanStart) AddIfNewLocked("lan", lanStart, t, "busy");
                                lanStart = t;
                            }
                            else if (!lanOpen) { lanOpen = true; lanStart = t; }
                            lanBusyKey = newKey;
                        }
                        else if (oldStrataBusy && lanOpen)
                        {
                            if (t > lanStart) AddIfNewLocked("lan", lanStart, t, "busy");
                            lanOpen = false;
                        }
                    }
                }
            }
            // 启动时若日志显示模型仍在忙碌：记住真实开始时刻，等本进程第一次拿到有效状态后用它作为本轮起点，
            // 避免强制重启（升级/部署）把忙碌区间的前半段永久丢掉。
            if (localOpen && localStart > 0) _bootStart["maya"] = localStart;
            if (lanOpen && lanStart > 0) _bootStart["lan"] = lanStart;
        }

        private static void ImportProxyLogsLocked()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "strata-router");
            string[] files = new string[] { Path.Combine(dir, "delta-priority-proxy.log.1"), Path.Combine(dir, "delta-priority-proxy.log") };
            double openStart = 0;
            for (int fi = 0; fi < files.Length; fi++)
            {
                if (!File.Exists(files[fi])) continue;
                string[] lines = ReadLinesShared(files[fi]);
                for (int li = 0; li < lines.Length; li++)
                {
                    string line = lines[li];
                    double t; string rest;
                    if (!TryParseTimestamp(line, out t, out rest)) continue;
                    if (rest.StartsWith("start /", StringComparison.Ordinal))
                    {
                        if (openStart > 0 && t > openStart)
                        {
                            AddIfNewLocked("maya", openStart, t, "busy");
                        }
                        openStart = t;
                    }
                    else if (rest.StartsWith("done priority=", StringComparison.Ordinal) || rest.StartsWith("done ", StringComparison.Ordinal))
                    {
                        if (openStart > 0 && t >= openStart)
                        {
                            AddIfNewLocked("maya", openStart, t, "busy");
                            openStart = 0;
                        }
                    }
                    else if (rest.StartsWith("error:", StringComparison.Ordinal) || rest.IndexOf("upstream error", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (openStart > 0 && t >= openStart)
                        {
                            AddIfNewLocked("maya", openStart, t, "busy");
                            openStart = 0;
                        }
                    }
                }
            }
        }

        public static void Observe(string source, bool busy, double nowEpoch, bool serviceKnown)
        {
            if (source != "maya" && source != "lan") return;
            if (!serviceKnown) return;   // 启动后尚未拿到第一份有效状态：不能当作空闲把区间截断
            lock (Sync)
            {
                if (!_inited) InitLocked();
                double boot = _bootStart.ContainsKey(source) ? _bootStart[source] : 0;
                if (boot > 0)
                {
                    _bootStart[source] = 0;
                    if (busy && boot < nowEpoch)
                    {
                        _live[source] = true;
                        _liveStart[source] = boot;   // 补回重启前已经忙碌的部分
                        return;
                    }
                    // 第一次有效状态已是空闲：模型在探活完成前就结束了；补到当前（误差最多一次启动延迟）。
                    if (boot < nowEpoch && nowEpoch - boot < 1800) AddIfNewLocked(source, boot, nowEpoch, "busy");
                }
                bool active = _live.ContainsKey(source) && _live[source];
                if (busy)
                {
                    if (!active) { _live[source] = true; _liveStart[source] = nowEpoch; }
                }
                else if (active)
                {
                    double st = _liveStart[source];
                    _live[source] = false; _liveStart[source] = 0;
                    if (nowEpoch - st >= 0.35) AddIfNewLocked(source, st, nowEpoch, "busy");
                }
            }
        }

        public static void CloseAll(double nowEpoch)
        {
            lock (Sync)
            {
                if (!_inited) return;
                string[] srcs = new string[] { "maya", "lan" };
                for (int i = 0; i < srcs.Length; i++)
                {
                    string s = srcs[i];
                    if (_live.ContainsKey(s) && _live[s])
                    {
                        double st = _liveStart[s];
                        _live[s] = false; _liveStart[s] = 0;
                        if (nowEpoch - st >= 0.35) AddIfNewLocked(s, st, nowEpoch, "busy");
                    }
                }
            }
        }

        public static List<SessionSeg> GetSegments(string source, double fromEpoch, double toEpoch)
        {
            lock (Sync)
            {
                if (!_inited) InitLocked();
                List<SessionSeg> list = new List<SessionSeg>();
                for (int i = 0; i < _items.Count; i++)
                {
                    ActInterval x = _items[i];
                    if (x.Source != source || x.End <= fromEpoch || x.Start >= toEpoch) continue;
                    SessionSeg seg = new SessionSeg();
                    seg.Phase = x.Phase == "prefill" ? "prefill" : "busy";
                    seg.Start = Math.Max(x.Start, fromEpoch);
                    seg.End = Math.Min(x.End, toEpoch);
                    if (seg.End > seg.Start) list.Add(seg);
                }
                // 正在进行中的区间也立即参与轨道显示，不能等空闲落盘后才出现（否则重启后的前几分钟仍是一段空白）。
                if (_live.ContainsKey(source) && _live[source] && _liveStart.ContainsKey(source) && _liveStart[source] > 0)
                {
                    double a = Math.Max(_liveStart[source], fromEpoch), b = toEpoch;
                    if (b > a && a < toEpoch)
                    {
                        SessionSeg seg = new SessionSeg();
                        seg.Phase = "busy"; seg.Start = a; seg.End = b;
                        list.Add(seg);
                    }
                }
                return list;
            }
        }

        // 用历史忙碌区间补齐详细请求区间没有覆盖的部分；重叠处保留详细请求的 prefill/decode 颜色。
        public static List<SessionSeg> MergeWithDetailed(List<SessionSeg> detailed, List<SessionSeg> history, double w0, double w1)
        {
            List<SessionSeg> res = new List<SessionSeg>();
            if (detailed != null) res.AddRange(detailed);
            if (history != null)
            {
                for (int i = 0; i < history.Count; i++)
                {
                    double a = Math.Max(history[i].Start, w0), b = Math.Min(history[i].End, w1);
                    if (b <= a) continue;
                    List<double[]> rem = new List<double[]>();
                    rem.Add(new double[] { a, b });
                    if (detailed != null)
                    {
                        for (int d = 0; d < detailed.Count && rem.Count > 0; d++)
                        {
                            double ds = detailed[d].Start, de = detailed[d].End;
                            if (de <= a || ds >= b) continue;
                            List<double[]> next = new List<double[]>();
                            for (int r = 0; r < rem.Count; r++)
                            {
                                double ra = rem[r][0], rb = rem[r][1];
                                if (de <= ra || ds >= rb) { next.Add(rem[r]); continue; }
                                if (ds > ra) next.Add(new double[] { ra, Math.Min(ds, rb) });
                                if (de < rb) next.Add(new double[] { Math.Max(de, ra), rb });
                            }
                            rem = next;
                        }
                    }
                    for (int r = 0; r < rem.Count; r++)
                    {
                        if (rem[r][1] - rem[r][0] < 0.12) continue;
                        SessionSeg seg = new SessionSeg();
                        seg.Phase = "busy";
                        seg.Start = rem[r][0];
                        seg.End = rem[r][1];
                        res.Add(seg);
                    }
                }
            }
            res.Sort(delegate(SessionSeg a, SessionSeg b) { return a.Start.CompareTo(b.Start); });
            return res;
        }

        public static double UnionFraction(List<SessionSeg> segs, double span)
        {
            if (span <= 0 || segs == null || segs.Count == 0) return 0;
            double union = 0, curA = 0, curB = 0;
            bool has = false;
            for (int i = 0; i < segs.Count; i++)
            {
                SessionSeg s = segs[i];
                if (s.End <= s.Start) continue;
                if (!has) { curA = s.Start; curB = s.End; has = true; }
                else if (s.Start <= curB + 0.05) { if (s.End > curB) curB = s.End; }
                else { union += curB - curA; curA = s.Start; curB = s.End; }
            }
            if (has) union += curB - curA;
            return Math.Max(0.0, Math.Min(1.0, union / span));
        }
    }

    // =====================================================================
    //  Strata 大模型 token 统计：增量跟读运行日志 + 本地持久化
    // =====================================================================
    internal sealed class StrataMeter
    {
        // engine.log 每完成一次请求写一行：
        // strata serve: prompt 83914 tokens = 83880 reused + 34 read in 129 ms (263.8 tok/s), 149 generated in 672 ms (221.7 tok/s), ...
        private static readonly Regex ServeRx = new Regex(
            @"strata serve: prompt ([\d,]+) tokens(?: = ([\d,]+) reused \+ ([\d,]+) read)?.*?, (\d+) generated in (\d+) ms \(([\d.]+) tok/s\)",
            RegexOptions.Compiled);
        // server.log 的进度行带实时速度：thinking/answering/writing/done
        private static readonly Regex RateRx = new Regex(@"([\d.]+) tok/s", RegexOptions.Compiled);
        private static readonly Regex PrefillRx = new Regex(@"reading the prompt: ([\d,]+) of ([\d,]+) tokens, ([\d.]+) s so far", RegexOptions.Compiled);
        private static readonly Regex GenRx = new Regex(@"([\d,]+) of max (\d+) tokens, ([\d.]+) tok/s", RegexOptions.Compiled);

        private readonly Dictionary<string, long> _offsets = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long[]> _daily = new Dictionary<string, long[]>(StringComparer.Ordinal);
        private readonly List<string> _engineLogs = new List<string>();
        private readonly List<string> _rateLogs = new List<string>();

        private long _genToday, _promptToday, _genTotal, _promptTotal;
        private long _hitToday, _missToday, _hitTotal, _missTotal;
        private double _logRatio = -1;
        private double _costToday, _costTotal;
        private readonly Queue<DateTime> _reqTimes = new Queue<DateTime>(64);
        private long _reqToday;
        private string _day = DateTime.Now.ToString("yyyy-MM-dd");
        private DateTime _lastRateAt = DateTime.MinValue;
        private DateTime _lastActivity = DateTime.MinValue;
        private int _state;   // 0=空闲 1=读取提示 2=生成中 3=服务已停止
        private bool _serverUp;
        private DateTime _lastProbe = DateTime.MinValue;
        private DateTime _lastStatusProbe = DateTime.MinValue;
        private bool _localBusy;
        private double _localElapsed;
        private double _localTokPerS;
        private long _localQueued, _localGen, _localMaxTok;
        private DateTime _lastScan = DateTime.MinValue;
        private DateTime _lastSave = DateTime.MinValue;
        private float _rate;
        private bool _found;
        private bool _dirty;
        private bool _loaded;
        private bool _seeding;
        private bool _started;
        private bool _ratioDone;
        private readonly object _reqLock = new object();

        public long GenToday { get { return _genToday; } }
        public long PromptToday { get { return _promptToday; } }
        public long GenTotal { get { return _genTotal; } }
        public long PromptTotal { get { return _promptTotal; } }
        public long ReqToday { get { return _reqToday; } }
        public long HitToday { get { return _hitToday; } }
        public long MissToday { get { return _missToday; } }
        public long HitTotal { get { return _hitTotal; } }
        public long UnsplitToday { get { return Math.Max(0, _promptToday - _hitToday - _missToday); } }
        public long UnsplitTotal { get { return Math.Max(0, _promptTotal - _hitTotal - _missTotal); } }
        // 扫一遍引擎日志，用全部 serve 行估算缓存命中率（用于没有拆分数据的历史 token）
        private void ComputeLogRatio()
        {
            try
            {
                long hit = 0, total = 0;
                foreach (string path in _engineLogs)
                {
                    if (!File.Exists(path)) continue;
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            if (line.IndexOf("strata serve: prompt", StringComparison.Ordinal) < 0) continue;
                            Match m = ServeRx.Match(line);
                            if (!m.Success || !m.Groups[2].Success) continue;
                            long p = ToLong(m.Groups[1].Value);
                            long h = ToLong(m.Groups[2].Value);
                            total += p; hit += h;
                        }
                    }
                }
                _logRatio = total > 0 ? (double)hit / total : -1;
            }
            catch { _logRatio = -1; }
        }
        public int RequestsLastMinute
        {
            get { lock (_reqLock) { PruneReqTimes(); return _reqTimes.Count; } }
        }

        private void PruneReqTimes()
        {
            DateTime cut = DateTime.Now.AddSeconds(-60);
            while (_reqTimes.Count > 0 && _reqTimes.Peek() < cut) _reqTimes.Dequeue();
        }

        public double CostToday { get { return _costToday; } }
        public double CostTotal { get { return _costTotal; } }

        public double HitRatio
        {
            get
            {
                if (_logRatio >= 0) return _logRatio;
                long split = _hitTotal + _missTotal;
                return split > 0 ? (double)_hitTotal / split : -1;
            }
        }
        public long MissTotal { get { return _missTotal; } }
        public float Rate { get { return _rate; } }
        public int State { get { return _state; } }
        public bool ServerUp { get { return _serverUp; } }
        public bool LocalBusy { get { return _localBusy; } }
        public double LocalElapsed { get { return _localElapsed; } }
        public double LocalTokPerS { get { return _localTokPerS; } }
        public long LocalQueued { get { return _localQueued; } }
        public long LocalGen { get { return _localGen; } }
        public long LocalMaxTok { get { return _localMaxTok; } }

        // 本机 /status：当前请求已跑多久、生成进度、队列
        private void PollStatus(DateTime now)
        {
            if ((now - _lastStatusProbe).TotalSeconds < 2) return;
            _lastStatusProbe = now;

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:8080/status");
                req.Timeout = 1500;
                req.ReadWriteTimeout = 1500;
                req.Proxy = null;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> d =
                        new JavaScriptSerializer().DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                    if (d == null) { _localBusy = false; return; }

                    object v;
                    _localBusy = d.TryGetValue("busy", out v) && Convert.ToString(v).Equals("True", StringComparison.OrdinalIgnoreCase);
                    _localElapsed = Dbl(d, "elapsed_s");
                    _localTokPerS = Dbl(d, "tokens_per_s");
                    _localQueued = Lng(d, "queued");
                    _localGen = Lng(d, "generated");
                    _localMaxTok = Lng(d, "max_tokens");
                    if (!_localBusy) { _localElapsed = 0; _localTokPerS = 0; }
                }
            }
            catch { _localBusy = false; _localElapsed = 0; _localTokPerS = 0; }
        }

        private static double Dbl(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private static long Lng(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            long r;
            return long.TryParse(Convert.ToString(v), NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : 0;
        }
        public double IdleSec { get { return _lastActivity == DateTime.MinValue ? 99999 : (DateTime.Now - _lastActivity).TotalSeconds; } }
        public bool Found { get { return _found; } }

        private static string StrataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Strata"); }
        }

        private static string DataDir { get { return AppPaths.DataDir; } }

        private static string StatePath { get { return Path.Combine(DataDir, "strata-tokens.txt"); } }
        private static string CsvPath { get { return Path.Combine(DataDir, "strata-daily.csv"); } }

        public void Start()
        {
            _started = true;
            Load();
            Scan();

            // 首轮把已有日志读进来（只计数、不算“正在生成”），
            // 活跃时间取引擎日志的最后写入时间，这样“已空闲 X 分钟”一开始就是准的
            _seeding = true;
            for (int i = 0; i < _engineLogs.Count; i++) Pump(_engineLogs[i], true);
            for (int i = 0; i < _rateLogs.Count; i++) Pump(_rateLogs[i], false);
            _seeding = false;

            DateTime newest = DateTime.MinValue;
            for (int i = 0; i < _engineLogs.Count; i++)
            {
                try
                {
                    DateTime w = File.GetLastWriteTime(_engineLogs[i]);
                    if (w > newest) newest = w;
                }
                catch { }
            }
            _lastActivity = newest == DateTime.MinValue ? DateTime.Now : newest;
            _state = 0;
            _rate = 0f;
        }

        public void Poll()
        {
            if (!_started) { _started = true; Start(); }
            DateTime now = DateTime.Now;
            ProbeServer(now);
            RollDay(now);

            if ((now - _lastScan).TotalSeconds >= 20) Scan();

            for (int i = 0; i < _engineLogs.Count; i++) Pump(_engineLogs[i], true);
            for (int i = 0; i < _rateLogs.Count; i++) Pump(_rateLogs[i], false);

            // 引擎日志本身在写 = 正在干活（覆盖没有速度行的阶段，如读取提示）
            for (int i = 0; i < _engineLogs.Count; i++)
            {
                try
                {
                    DateTime w = File.GetLastWriteTime(_engineLogs[i]);
                    if (w > _lastActivity && (now - w).TotalSeconds < 15) _lastActivity = w;
                }
                catch { }
            }

            // 服务端口不通 = 已停止；否则 10 秒无活动 = 空闲
            if (!_serverUp) { _state = 3; _rate = 0f; }
            else if ((now - _lastActivity).TotalSeconds > 10) { _state = 0; _rate = 0f; }

            if (_dirty && (now - _lastSave).TotalSeconds >= 10) Save();
        }

        public void Flush()
        {
            if (_loaded) Save();
        }

        private void ProbeServer(DateTime now)
        {
            if ((now - _lastProbe).TotalSeconds < 4) return;
            _lastProbe = now;
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect("127.0.0.1", 8080, null, null);
                    bool done = ar.AsyncWaitHandle.WaitOne(150);
                    if (done)
                    {
                        c.EndConnect(ar);
                        _serverUp = c.Connected;
                    }
                    else _serverUp = false;
                }
            }
            catch { _serverUp = false; }

            if (_serverUp) PollStatus(now);
        }

        private void Scan()
        {
            _lastScan = DateTime.Now;
            List<string> engines = new List<string>();
            List<string> rates = new List<string>();
            try
            {
                string launch = Path.Combine(StrataDir, "launch");
                if (Directory.Exists(launch)) engines.AddRange(Directory.GetFiles(launch, "*.engine.log"));

                string runtime = Path.Combine(StrataDir, "runtime");
                if (Directory.Exists(runtime)) rates.AddRange(Directory.GetFiles(runtime, "*.server.log"));
            }
            catch { }

            bool engineSetChanged = engines.Count != _engineLogs.Count;
            if (!engineSetChanged)
            {
                for (int i = 0; i < engines.Count; i++)
                    if (!string.Equals(engines[i], _engineLogs[i], StringComparison.OrdinalIgnoreCase)) { engineSetChanged = true; break; }
            }
            if (engineSetChanged) _ratioDone = false;
            _engineLogs.Clear(); _engineLogs.AddRange(engines);
            // 旧引擎日志可达几十 MB，只在首次/日志集合变化时统计一次，绝不每 20 秒全量重扫
            if (!_ratioDone) { _ratioDone = true; ComputeLogRatio(); }
            _rateLogs.Clear(); _rateLogs.AddRange(rates);
            _found = _engineLogs.Count > 0 || _rateLogs.Count > 0;
        }

        private void Pump(string path, bool countTokens)
        {
            long off;
            if (!_offsets.TryGetValue(path, out off)) off = 0;

            long len;
            try { len = new FileInfo(path).Length; } catch { return; }

            if (len < off) { _offsets[path] = 0; off = 0; }   // 日志被截断/重写（新会话）
            if (len == off) return;

            string text;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    long n = len - off;
                    if (n > 4 * 1024 * 1024) n = 4 * 1024 * 1024;    // 单次读取上限
                    byte[] buf = new byte[n];
                    fs.Seek(off, SeekOrigin.Begin);
                    int read = fs.Read(buf, 0, (int)n);
                    text = Encoding.UTF8.GetString(buf, 0, read);
                }
            }
            catch { return; }

            int lastNl = text.LastIndexOf('\n');
            if (lastNl < 0) return;                                  // 还没有完整行，下次再读

            string complete = text.Substring(0, lastNl + 1);
            _offsets[path] = off + Encoding.UTF8.GetByteCount(complete);

            string[] lines = complete.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Length == 0) continue;
                if (countTokens) ParseServe(line); else ParseRate(line);
            }
        }

        private void ParseServe(string line)
        {
            if (line.IndexOf("strata serve: prompt", StringComparison.Ordinal) < 0) return;
            Match m = ServeRx.Match(line);
            if (!m.Success) return;

            long prompt = ToLong(m.Groups[1].Value);
            long gen = ToLong(m.Groups[4].Value);
            long hit = m.Groups[2].Success ? ToLong(m.Groups[2].Value) : 0;
            long miss = m.Groups[3].Success ? ToLong(m.Groups[3].Value) : prompt - hit;
            if (miss < 0) miss = 0;
            double rate = ToDouble(m.Groups[6].Value);

            _promptToday += prompt; _genToday += gen; _reqToday++;
            _promptTotal += prompt; _genTotal += gen;
            _hitToday += hit; _missToday += miss;
            if (!_seeding) { lock (_reqLock) { _reqTimes.Enqueue(DateTime.Now); PruneReqTimes(); } }
            _hitTotal += hit; _missTotal += miss;

            // 按本次请求发生的时刻计价（高峰/空闲不同价）
            bool peakNow = Price.IsPeak(DateTime.Now);
            double addCost = (hit * Price.InHit(peakNow) + miss * Price.InMiss(peakNow)
                             + gen * Price.OutTok(peakNow)) / 1e6;
            _costToday += addCost; _costTotal += addCost;
            _dirty = true;

            if (rate > 0 && !_seeding) { _rate = (float)rate; _lastRateAt = DateTime.Now; }
        }

        private void ParseRate(string line)
        {
            if (line.IndexOf("[strata]", StringComparison.Ordinal) < 0) return;
            if (_seeding) return;
            DateTime now = DateTime.Now;

            // 读取提示（prefill）：reading the prompt: 22,180 of 44,365 tokens, 4 s so far
            Match m = PrefillRx.Match(line);
            if (m.Success)
            {
                _lastActivity = now;
                _state = 1;
                double readTok = ToLong(m.Groups[1].Value);
                double secs = ToDouble(m.Groups[3].Value);
                if (secs > 0.4 && readTok > 0)
                    _rate = (float)Math.Min(60000, readTok / secs);
                return;
            }

            // 生成进度：thinking / answering / writing a tool call: N of max M tokens, R tok/s
            m = GenRx.Match(line);
            if (m.Success)
            {
                _lastActivity = now;
                _state = 2;
                double r = ToDouble(m.Groups[3].Value);
                if (r > 0) _rate = (float)r;
                return;
            }

            // 完成行：done: N tokens in T s (R tok/s)
            if (line.IndexOf("done:", StringComparison.Ordinal) >= 0)
            {
                _lastActivity = now;
                _state = 2;
                Match rm = RateRx.Match(line);
                if (rm.Success)
                {
                    double r = ToDouble(rm.Groups[1].Value);
                    if (r > 0) _rate = (float)r;
                }
                return;
            }

            // 其它 [strata] 行：至少更新活跃时间
            _lastActivity = now;
        }

        private void RollDay(DateTime now)
        {
            string d = now.ToString("yyyy-MM-dd");
            if (d == _day) return;

            _daily[_day] = new long[] { _genToday, _promptToday, _genTotal, _promptTotal };
            _day = d;
            _genToday = 0; _promptToday = 0; _reqToday = 0;
            _hitToday = 0; _missToday = 0;
            _costToday = 0;
            _dirty = true;
        }

        private void Load()
        {
            _loaded = true;
            try
            {
                if (File.Exists(StatePath))
                {
                    foreach (string raw in File.ReadAllLines(StatePath, Encoding.UTF8))
                    {
                        if (raw.Length == 0) continue;
                        if (raw.StartsWith("off\t", StringComparison.Ordinal))
                        {
                            string[] p = raw.Split('\t');
                            if (p.Length == 3)
                            {
                                long v;
                                if (long.TryParse(p[2], out v)) _offsets[p[1]] = v;
                            }
                            continue;
                        }
                        int eq = raw.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = raw.Substring(0, eq);
                        string v2 = raw.Substring(eq + 1);
                        switch (k)
                        {
                            case "day": if (v2.Length == 10) _day = v2; break;
                            case "gen_today": long.TryParse(v2, out _genToday); break;
                            case "prompt_today": long.TryParse(v2, out _promptToday); break;
                            case "gen_total": long.TryParse(v2, out _genTotal); break;
                            case "prompt_total": long.TryParse(v2, out _promptTotal); break;
                            case "req_today": long.TryParse(v2, out _reqToday); break;
                            case "hit_today": long.TryParse(v2, out _hitToday); break;
                            case "miss_today": long.TryParse(v2, out _missToday); break;
                            case "hit_total": long.TryParse(v2, out _hitTotal); break;
                            case "miss_total": long.TryParse(v2, out _missTotal); break;
                            case "cost_today": double.TryParse(v2, NumberStyles.Float, CultureInfo.InvariantCulture, out _costToday); break;
                            case "cost_total": double.TryParse(v2, NumberStyles.Float, CultureInfo.InvariantCulture, out _costTotal); break;
                        }
                    }
                }


                // 老状态里没有费用字段：用空闲时段价给历史 token 估一个初始值
                if (_costTotal <= 0 && _promptTotal > 0)
                {
                    long split0 = _hitTotal + _missTotal;
                    long unsplit = Math.Max(0, _promptTotal - split0);
                    double ratio0 = split0 > 0 ? (double)_hitTotal / split0 : 0.95;
                    _costTotal = Price.LlmMixed(_hitTotal, _missTotal, unsplit, ratio0, _genTotal, false);
                }

                // 只回填一次：写标记文件，避免每次启动都重新估算
                string seedFlag = StatePath + ".seeded";
                if (_costToday <= 0 && _promptToday > 0 && !File.Exists(seedFlag))
                {
                    long splitT2 = _hitToday + _missToday;
                    long unsplitT2 = Math.Max(0, _promptToday - splitT2);
                    double ratioT2 = splitT2 > 0 ? (double)_hitToday / splitT2 : 0.95;
                    _costToday = Price.LlmMixed(_hitToday, _missToday, unsplitT2, ratioT2, _genToday, Price.IsPeak(DateTime.Now));
                }
                try { File.WriteAllText(seedFlag, DateTime.Now.ToString("s")); } catch { }

                if (File.Exists(CsvPath))
                {
                    string[] rows = File.ReadAllLines(CsvPath, Encoding.UTF8);
                    for (int i = 1; i < rows.Length; i++)
                    {
                        string[] c = rows[i].Split(',');
                        if (c.Length < 5) continue;
                        long g1, p1, g2, p2;
                        if (!long.TryParse(c[1], out g1)) continue;
                        if (!long.TryParse(c[2], out p1)) continue;
                        if (!long.TryParse(c[3], out g2)) continue;
                        if (!long.TryParse(c[4], out p2)) continue;
                        _daily[c[0]] = new long[] { g1, p1, g2, p2 };
                    }
                }
            }
            catch { }
        }

        private void Save()
        {
            _lastSave = DateTime.Now;
            _dirty = false;
            try
            {
                if (!Directory.Exists(DataDir)) Directory.CreateDirectory(DataDir);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("day=" + _day);
                sb.AppendLine("gen_today=" + _genToday);
                sb.AppendLine("prompt_today=" + _promptToday);
                sb.AppendLine("gen_total=" + _genTotal);
                sb.AppendLine("prompt_total=" + _promptTotal);
                sb.AppendLine("req_today=" + _reqToday);
                sb.AppendLine("cost_today=" + _costToday.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("cost_total=" + _costTotal.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("hit_today=" + _hitToday);
                sb.AppendLine("miss_today=" + _missToday);
                sb.AppendLine("hit_total=" + _hitTotal);
                sb.AppendLine("miss_total=" + _missTotal);
                foreach (KeyValuePair<string, long> kv in _offsets)
                    sb.AppendLine("off\t" + kv.Key + "\t" + kv.Value);
                File.WriteAllText(StatePath, sb.ToString(), Encoding.UTF8);

                WriteDailyCsv();
            }
            catch { }
        }

        private void WriteDailyCsv()
        {
            try
            {
                _daily[_day] = new long[] { _genToday, _promptToday, _genTotal, _promptTotal };

                List<string> days = new List<string>(_daily.Keys);
                days.Sort(StringComparer.Ordinal);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("date,generated_today,prompt_today,generated_total,prompt_total");
                for (int i = 0; i < days.Count; i++)
                {
                    long[] v = _daily[days[i]];
                    sb.AppendLine(days[i] + "," + v[0] + "," + v[1] + "," + v[2] + "," + v[3]);
                }
                File.WriteAllText(CsvPath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private static long ToLong(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            long v = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '0' && c <= '9') v = v * 10 + (c - '0');
            }
            return v;
        }

        private static double ToDouble(string s)
        {
            double v;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }
    }

    // =====================================================================
    //  ComfyUI 监控：HTTP 队列轮询 + WebSocket 实时进度
    // =====================================================================
    internal sealed class ComfyMeter
    {
        private const string HttpBase = "http://127.0.0.1:8188";
        private const string WsUrl = "ws://127.0.0.1:8188/ws?clientId=floatmonitor";

        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        private readonly object _sync = new object();
        private Thread _wsThread;
        private volatile bool _run;

        private bool _up;
        private int _running, _pending;
        private bool _executing;
        private int _progVal, _progMax;
        private DateTime _lastWs = DateTime.MinValue;
        private DateTime _lastPoll = DateTime.MinValue;
        private DateTime _jobStart = DateTime.MinValue;
        private double _avgJobSec;
        private int _doneCount;

        public bool Up { get { lock (_sync) { return _up; } } }
        public int Running { get { lock (_sync) { return _running; } } }
        public int Pending { get { lock (_sync) { return _pending; } } }
        public bool Executing { get { lock (_sync) { return _executing; } } }
        public int ProgressValue { get { lock (_sync) { return _progVal; } } }
        public int ProgressMax { get { lock (_sync) { return _progMax; } } }

        public double ElapsedSec
        {
            get { lock (_sync) { return (_executing || _running > 0) && _jobStart != DateTime.MinValue ? (DateTime.Now - _jobStart).TotalSeconds : 0; } }
        }

        // ---- 从 ComfyUI 运行日志的 tqdm 进度条读 step 进度 ----
        public string LogPath = "";
        private DateTime _lastLogPoll = DateTime.MinValue;
        private DateTime _stepAt = DateTime.MinValue;
        private int _stepCur, _stepTot;
        private string _stepPct = "";
        private string _stepRemain = "";

        private static readonly Regex StepRx = new Regex(
            @"(\d+)%\|[^|]*\|\s*(\d+)/(\d+) \[([0-9:]+)<([0-9:]+), ([^\]]+)\]",
            RegexOptions.Compiled);

        public int StepCur { get { lock (_sync) { return _stepCur; } } }
        public int StepTot { get { lock (_sync) { return _stepTot; } } }
        public string StepPct { get { lock (_sync) { return _stepPct; } } }
        public string StepRemain { get { lock (_sync) { return _stepRemain; } } }
        public bool StepFresh
        {
            get { lock (_sync) { return _stepTot > 0 && (DateTime.Now - _stepAt).TotalSeconds < 15; } }
        }

        private void PollLog()
        {
            if (string.IsNullOrEmpty(LogPath)) return;
            DateTime now = DateTime.Now;
            if ((now - _lastLogPoll).TotalSeconds < 1) return;
            _lastLogPoll = now;

            try
            {
                if (!File.Exists(LogPath)) return;
                if ((now - File.GetLastWriteTime(LogPath)).TotalSeconds > 120) { lock (_sync) { _stepTot = 0; } return; }

                using (FileStream fs = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    int take = (int)Math.Min(16384, len);
                    long start = len - take;
                    if ((start & 1) != 0) start++;       // UTF-16 按偶数字节对齐
                    take = (int)(len - start);
                    fs.Seek(start, SeekOrigin.Begin);
                    byte[] buf = new byte[take];
                    fs.Read(buf, 0, take);

                    // ComfyUI 的日志是 UTF-16LE（每字符带一个空字节），需要先判断编码
                    Encoding enc = Encoding.UTF8;
                    if (take >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) enc = Encoding.Unicode;
                    else if (take >= 4 && buf[1] == 0 && buf[3] == 0) enc = Encoding.Unicode;

                    string txt = enc.GetString(buf);

                    string[] parts = txt.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = parts.Length - 1; i >= 0; i--)
                    {
                        Match m = StepRx.Match(parts[i]);
                        if (!m.Success) continue;

                        lock (_sync)
                        {
                            _stepPct = m.Groups[1].Value + "%";
                            _stepCur = int.Parse(m.Groups[2].Value);
                            _stepTot = int.Parse(m.Groups[3].Value);
                            _stepRemain = m.Groups[5].Value;
                            _stepAt = now;
                        }
                        break;
                    }
                }
            }
            catch { }
        }

        public double AvgJobSec { get { lock (_sync) { return _avgJobSec; } } }

        public void Start()
        {
            _run = true;
            _wsThread = new Thread(WsLoop);
            _wsThread.IsBackground = true;
            _wsThread.Name = "FloatMonitor.ComfyWS";
            _wsThread.Start();
            SeedAvgFromHistory();
        }

        // 用 ComfyUI /history 里已完成任务的起止时间戳，估算平均任务时长
        private void SeedAvgFromHistory()
        {
            try
            {
                string body = HttpGet("/history?max_items=8");
                Dictionary<string, object> root =
                    Json.DeserializeObject(body) as Dictionary<string, object>;
                if (root == null || root.Count == 0) return;

                List<double> durs = new List<double>();
                foreach (KeyValuePair<string, object> kv in root)
                {
                    Dictionary<string, object> item = kv.Value as Dictionary<string, object>;
                    if (item == null) continue;
                    Dictionary<string, object> st = null;
                    object stObj;
                    if (item.TryGetValue("status", out stObj)) st = stObj as Dictionary<string, object>;
                    if (st == null) continue;

                    object msgsObj;
                    if (!st.TryGetValue("messages", out msgsObj)) continue;
                    object[] msgs = msgsObj as object[];
                    if (msgs == null) continue;

                    double start = 0, end = 0;
                    foreach (object m in msgs)
                    {
                        object[] pair = m as object[];
                        if (pair == null || pair.Length < 2) continue;
                        string name = Convert.ToString(pair[0]);
                        Dictionary<string, object> data = pair[1] as Dictionary<string, object>;
                        if (data == null) continue;

                        object tsObj; double ts = 0;
                        if (data.TryGetValue("timestamp", out tsObj) && tsObj != null)
                            double.TryParse(Convert.ToString(tsObj), NumberStyles.Float, CultureInfo.InvariantCulture, out ts);
                        if (ts <= 0) continue;

                        if (name == "execution_start") start = ts;
                        else if (name == "execution_success" || name == "execution_error") end = ts;
                    }

                    if (start > 0 && end > start)
                    {
                        double dur = (end - start) / 1000.0;
                        if (dur > 1 && dur < 36000) durs.Add(dur);
                    }
                }

                if (durs.Count > 0)
                {
                    durs.Sort();
                    double med = durs[durs.Count / 2];
                    lock (_sync) { _avgJobSec = med; _doneCount = durs.Count; }
                }
            }
            catch { }
        }

        public void Poll()
        {
            DateTime now = DateTime.Now;
            PollLog();
            if ((now - _lastPoll).TotalMilliseconds < 800) return;
            _lastPoll = now;

            try
            {
                string body = HttpGet("/queue");
                Dictionary<string, object> root = Json.DeserializeObject(body) as Dictionary<string, object>;
                if (root == null) throw new InvalidOperationException("bad json");

                object[] run = root.ContainsKey("queue_running") ? root["queue_running"] as object[] : null;
                object[] pend = root.ContainsKey("queue_pending") ? root["queue_pending"] as object[] : null;

                lock (_sync)
                {
                    _running = run == null ? 0 : run.Length;
                    _pending = pend == null ? 0 : pend.Length;
                    _up = true;
                    if (_running > 0 && _jobStart == DateTime.MinValue) _jobStart = DateTime.Now;
                    if (_running == 0 && !_executing) _jobStart = DateTime.MinValue;
                }
            }
            catch
            {
                lock (_sync) { _up = false; _running = 0; _pending = 0; }
            }

            // WebSocket 长时间没有消息时，用队列长度推断是否在跑
            if ((now - _lastWs).TotalSeconds > 15)
            {
                lock (_sync) { _executing = _up && _running > 0; }
            }
        }

        private static string HttpGet(string path)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(HttpBase + path);
            req.Timeout = 1500;
            req.ReadWriteTimeout = 1500;
            req.Proxy = null;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        // ---- WebSocket 进度 ----
        private void WsLoop()
        {
            byte[] buf = new byte[32 * 1024];
            while (_run)
            {
                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    ws.ConnectAsync(new Uri(WsUrl), CancellationToken.None).Wait(3000);
                    StringBuilder sb = new StringBuilder();

                    while (_run && ws.State == WebSocketState.Open)
                    {
                        WebSocketReceiveResult res = ws
                            .ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None)
                            .Result;

                        if (res.MessageType == WebSocketMessageType.Close) break;
                        if (res.Count > 0) sb.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
                        if (res.EndOfMessage)
                        {
                            HandleWs(sb.ToString());
                            sb.Clear();
                        }
                    }
                }
                catch { }
                finally
                {
                    if (ws != null) { try { ws.Dispose(); } catch { } }
                }

                lock (_sync) { _executing = false; _progVal = 0; _progMax = 0; }
                if (!_run) return;
                Thread.Sleep(3000);
            }
        }

        private void HandleWs(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            _lastWs = DateTime.Now;

            try
            {
                Dictionary<string, object> msg = Json.DeserializeObject(text) as Dictionary<string, object>;
                if (msg == null) return;

                string type = msg.ContainsKey("type") ? Convert.ToString(msg["type"]) : "";
                Dictionary<string, object> data = msg.ContainsKey("data")
                    ? msg["data"] as Dictionary<string, object> : null;
                if (data == null) return;

                if (type == "progress")
                {
                    lock (_sync)
                    {
                        _progVal = ToInt(data, "value");
                        _progMax = ToInt(data, "max");
                        _executing = true;
                    }
                }
                else if (type == "execution_start")
                {
                    lock (_sync) { _executing = true; _progVal = 0; _progMax = 0; _jobStart = DateTime.Now; }
                }
                else if (type == "execution_cached")
                {
                    // 全部缓存命中时不会执行节点
                }
                else if (type == "executing")
                {
                    bool idle = !data.ContainsKey("node") || data["node"] == null;
                    lock (_sync)
                    {
                        _executing = !idle;
                        if (idle) { _progVal = 0; _progMax = 0; }
                    }
                }
                else if (type == "execution_error" || type == "execution_interrupted")
                {
                    lock (_sync) { _executing = false; _progVal = 0; _progMax = 0; _jobStart = DateTime.MinValue; }
                }
                else if (type == "execution_end" || type == "execution_success")
                {
                    lock (_sync)
                    {
                        if (_jobStart != DateTime.MinValue)
                        {
                            double dur = (DateTime.Now - _jobStart).TotalSeconds;
                            if (dur > 0.5 && dur < 36000)
                            {
                                _avgJobSec = _doneCount == 0 ? dur : (_avgJobSec * 0.7 + dur * 0.3);
                                _doneCount++;
                            }
                        }
                        _executing = false; _progVal = 0; _progMax = 0; _jobStart = DateTime.MinValue;
                    }
                }
            }
            catch { }
        }

        private static int ToInt(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            int i;
            if (int.TryParse(Convert.ToString(v), out i)) return i;
            return 0;
        }

        public void Dispose()
        {
            _run = false;
            try { if (_wsThread != null) _wsThread.Join(1200); } catch { }
        }
    }

    // =====================================================================
    //  局域网 Strata 探活（/health 免鉴权）
    // =====================================================================
    internal sealed class LanProbe
    {
        private readonly string _url;
        private string _key = "";

        private DateTime _last = DateTime.MinValue;
        private bool _up;
        private string _model = "";

        // 累计值（来自远端 /metrics）
        private bool _hasTotals;
        private long _apiOut, _apiPrompt, _apiReq = -1;
        private long _apiReused;
        private bool _busy;
        private double _tokPerS;
        private string _phase = "";
        private double _elapsed;
        private long _gen, _maxTok, _queued;
        private double _costToday, _costTotal;
        // 费用按请求时刻的峰谷单价增量入账（与本地 StrataMeter 一致）：
        // 若显示时按"当前累计 token × 现价"现算，高峰/空闲切换会让总费瞬间翻倍或缩回，
        // 引擎重启令 /metrics 累计归零还会让费用整段蒸发——即用户看到的"忽多忽少"。
        private long _costHit, _costMiss;   // 已入账的输入 token（命中/未命中），供播种与对账
        private DateTime _lastStatus = DateTime.MinValue;
        private long _baseOut = -1, _basePrompt = -1, _baseReused = -1;
        private DateTime _lastLog = DateTime.MinValue;

        private string _day = DateTime.Now.ToString("yyyy-MM-dd");
        private long _outToday, _promptToday, _outTotal, _promptTotal, _reqToday;
        private bool _dirty;
        private DateTime _lastSave = DateTime.MinValue;
        private bool _loadedState;

        public LanProbe(string url, string key) { _url = url == null ? "" : url.TrimEnd('/'); _key = key ?? ""; }

        public bool Up { get { return _up; } }
        public string Model { get { return _model; } }
        public bool HasTotals { get { return _hasTotals; } }
        public long ApiOut { get { return _apiOut; } }
        public long ApiPrompt { get { return _apiPrompt; } }
        public long ApiReused { get { return _apiReused; } }
        public double CostToday { get { return _costToday; } }
        public double CostTotal { get { return _costTotal; } }
        public bool Busy { get { return _busy; } }
        public double TokPerS { get { return _tokPerS; } }
        public string Phase { get { return _phase; } }
        public double Elapsed { get { return _elapsed; } }
        public long Gen { get { return _gen; } }
        public long MaxTok { get { return _maxTok; } }
        public long Queued { get { return _queued; } }
        public long OutToday { get { return _outToday; } }
        public long OutTotal { get { return _outTotal; } }
        public long PromptToday { get { return _promptToday; } }
        public long PromptTotal { get { return _promptTotal; } }
        public long ReqToday { get { return _reqToday; } }
        public long CostHit { get { return _costHit; } }

        private static string StatePath
        {
            get { return Path.Combine(AppPaths.DataDir, "lan-tokens.txt"); }
        }

        public void Poll()
        {
            if (_url.Length == 0) return;
            DateTime now = DateTime.Now;
            if (!_loadedState) { LoadState(); _loadedState = true; }
            RollDay(now);
            if ((now - _last).TotalSeconds < 10) return;
            _last = now;

            // 1) 存活 + 模型名（/health 免鉴权）
            try
            {
                Dictionary<string, object> d = GetJson("/health", null);
                _up = d != null && Str(d, "status") == "ok";
                string m = Str(d, "model");
                if (m.Length > 0) _model = m;
            }
            catch { _up = false; }

            if (!_up) return;

            PollStatus(now);

            // 2) 累计 token（/metrics 需要 API key）
            if (_key.Length == 0) { _hasTotals = false; return; }

            try
            {
                Dictionary<string, object> d = GetJson("/metrics", _key, 3000);
                object tot;
                if (d == null || !d.TryGetValue("totals", out tot) || !(tot is Dictionary<string, object>))
                {
                    Log.Write("LAN metrics: 响应缺少 totals（" + (d == null ? "null" : "无字段") + "）");
                    return;
                }

                Dictionary<string, object> tt = (Dictionary<string, object>)tot;
                long outTok = LongOf(tt, "output_tokens");
                long promptTok = LongOf(tt, "prompt_tokens");
                long reqs = LongOf(tt, "requests");
                long reused = LongOf(tt, "reused");
                double since = DblOf(tt, "since");
                _apiReused = reused;

                // 首次读取（本次运行第一次拿到 totals）
                if (_baseOut < 0)
                {
                    bool allToday = (since > 0 && SameDay(since)) || RecentTotalsAreToday(d, outTok, promptTok);
                    bool hasTodayLedger = _outToday > 0 || _promptToday > 0;

                    if (allToday && !hasTodayLedger)
                    {
                        // 引擎自今天启动（或累计量基本都发生在今天）：累计量即今日量，直接播种
                        _outToday = outTok;
                        _promptToday = promptTok;
                        _reqToday = reqs;
                        if (_costToday <= 0 && (_promptToday > 0 || _outToday > 0))
                        {
                            long hit0 = Math.Min(Math.Max(0, reused), _promptToday);
                            _costToday = Price.LlmMixed(hit0, Math.Max(0, _promptToday - hit0), 0,
                                HitRatio(), _outToday, Price.IsPeak(now));
                        }
                    }
                    // 无论是否播种今日，基线都落到"当前累计"，避免下一轮把同一批量再算一次
                    _baseOut = outTok;
                    _basePrompt = promptTok;
                    _baseReused = Math.Max(0, reused);
                    _apiReq = reqs;

                    // 累计 token 跟随引擎里程（同日重启时保留更大的历史累计）
                    _outTotal = Math.Max(_outTotal, outTok);
                    _promptTotal = Math.Max(_promptTotal, promptTok);

                    SeedCostFromTotals();
                    _dirty = true;
                    _hasTotals = true;
                    _apiOut = outTok;
                    _apiPrompt = promptTok;
                    Log.Write(string.Format("LAN init since={0} allToday={1} ledger={2} totals(out={3} prompt={4} reused={5} req={6}) -> today(out={7} prompt={8}) costToday={9:F4} costTotal={10:F4}",
                        FmtEpoch(since), allToday, hasTodayLedger, outTok, promptTok, reused, reqs, _outToday, _promptToday, _costToday, _costTotal));
                    if (_dirty && (now - _lastSave).TotalSeconds >= 15) SaveState(now);
                    return;
                }

                bool peakNow = Price.IsPeak(now);
                double costAdd = 0;
                bool rezeroed = false;

                // 引擎重启：/metrics 累计归零。账本（按请求时刻单价入账）保留不动，
                // 基线按"新实例起点"重置——今天启动的新实例基线归 0，其累计量由本轮增量补记进今日。
                if ((outTok < _baseOut || promptTok < _basePrompt) && (_baseOut > 0 || _basePrompt > 0))
                {
                    RezeroBaselineAfterEngineRestart(outTok, promptTok, reused, since, d);
                    rezeroed = true;
                    _dirty = true;
                }

                if (outTok > _baseOut)
                {
                    long dOut = outTok - _baseOut;
                    _outToday += dOut; _outTotal += dOut;
                    costAdd += dOut * Price.OutTok(peakNow);
                    _baseOut = outTok; _dirty = true;
                }

                if (promptTok > _basePrompt)
                {
                    long dPrompt = promptTok - _basePrompt;
                    _promptToday += dPrompt; _promptTotal += dPrompt;
                    // 按请求时刻单价入账：reused 增量按命中价，其余按未命中价；
                    // reused 不可用时按历史比例拆分（与旧版显示公式一致）
                    long dHit = 0;
                    if (reused >= 0 && _baseReused >= 0)
                    {
                        dHit = Math.Min(dPrompt, Math.Max(0, reused - _baseReused));
                    }
                    else
                    {
                        double r = HitRatio();
                        dHit = (long)(dPrompt * r);
                    }
                    long dMiss = dPrompt - dHit;
                    costAdd += dHit * Price.InHit(peakNow) + dMiss * Price.InMiss(peakNow);
                    _costHit += dHit; _costMiss += dMiss;
                    // 关键：基线必须推进，否则每轮 Poll 都会把整个远端累计量重复入账
                    _basePrompt = promptTok;
                    if (reused >= 0) _baseReused = reused;
                    _dirty = true;
                }

                if (costAdd > 0) { _costToday += costAdd / 1e6; _costTotal += costAdd / 1e6; }

                if (_apiReq < 0) _apiReq = reqs;
                else if (reqs > _apiReq) { _reqToday += reqs - _apiReq; _dirty = true; }
                _apiReq = reqs;

                _apiOut = outTok;
                _apiPrompt = promptTok;
                _hasTotals = true;

                // 累计量跟随引擎里程（单调不减，引擎重启归零时保留旧值）
                if (_outTotal < outTok) { _outTotal = outTok; _dirty = true; }
                if (_promptTotal < promptTok) { _promptTotal = promptTok; _dirty = true; }

                // 诊断日志：入账、引擎重启或每 5 分钟落一行，便于核对"今日费用"口径
                if (rezeroed || costAdd > 0 || (now - _lastLog).TotalSeconds >= 300)
                {
                    _lastLog = now;
                    Log.Write(string.Format("LAN cost since={0} totals(out={1} prompt={2} reused={3}) base=({4},{5},{6}) today(out={7} prompt={8}) costToday={9:F4} costTotal={10:F4} add={11:F6} peak={12}{13}",
                        FmtEpoch(since), outTok, promptTok, reused, _baseOut, _basePrompt, _baseReused,
                        _outToday, _promptToday, _costToday, _costTotal, costAdd / 1e6, peakNow,
                        rezeroed ? " REZERO" : ""));
                }
            }
            catch (Exception ex) { Log.Write("LAN metrics: " + ex.Message); }

            if (_dirty && (now - _lastSave).TotalSeconds >= 15) SaveState(now);
        }

        private void PollStatus(DateTime now)
        {
            if (_key.Length == 0) return;
            if ((now - _lastStatus).TotalSeconds < 2) return;
            _lastStatus = now;

            try
            {
                Dictionary<string, object> d = GetJson("/status", _key);
                if (d == null) { _busy = false; return; }

                object busy, tps, ph;
                _busy = d.TryGetValue("busy", out busy) && Convert.ToString(busy).Equals("True", StringComparison.OrdinalIgnoreCase);
                _tokPerS = d.TryGetValue("tokens_per_s", out tps) && tps != null
                    ? DblOf(d, "tokens_per_s") : 0;
                _phase = d.TryGetValue("phase", out ph) ? Convert.ToString(ph) : "";
                _elapsed = DblOf(d, "elapsed_s");
                _gen = (long)DblOf(d, "generated");
                _maxTok = (long)DblOf(d, "max_tokens");
                _queued = (long)DblOf(d, "queued");
                if (!_busy) { _tokPerS = 0; _elapsed = 0; }
            }
            catch { _busy = false; _tokPerS = 0; }
        }

        private Dictionary<string, object> GetJson(string path, string key)
        {
            return GetJson(path, key, 2000);
        }

        private Dictionary<string, object> GetJson(string path, string key, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_url + path);
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;
            if (!string.IsNullOrEmpty(key)) req.Headers["Authorization"] = "Bearer " + key;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return new JavaScriptSerializer().DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
        }

        private static string FmtEpoch(double epochSec)
        {
            if (epochSec <= 0) return "-";
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                .AddSeconds(epochSec).ToLocalTime().ToString("MM-dd HH:mm");
        }

        private static double DblOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private static bool SameDay(double epochSec)
        {
            DateTime t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(epochSec).ToLocalTime();
            return t.Date == DateTime.Now.Date;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }
        private void RollDay(DateTime now)
        {
            string d = now.ToString("yyyy-MM-dd");
            if (d == _day) return;
            _day = d;
            _outToday = 0; _promptToday = 0; _reqToday = 0;
            _costToday = 0;
            _dirty = true;
        }

        // 对账播种：老版本没有增量账，只在首次启动时按"某个引擎实例的累计量 × 当时单价"估一次入账；
        // 之后费用只随增量单调增加，不再随峰谷时段或引擎重启摆动。
        private void SeedCostFromTotals()
        {
            SeedCostFromTotals(_baseOut, _basePrompt, _baseReused);
        }

        private void SeedCostFromTotals(long outTok, long promptTok, long reused)
        {
            if (_costTotal > 0) return;
            long prompt = Math.Max(0, promptTok), hit = Math.Max(0, reused), outv = Math.Max(0, outTok);
            double ratio = HitRatio();
            _costTotal = Price.LlmMixed(hit, Math.Max(0, prompt - hit), 0, ratio, outv, Price.IsPeak(DateTime.Now));
            _costHit = hit; _costMiss = Math.Max(0, prompt - hit);
            _dirty = true;
        }

        // 引擎重启后 /metrics 累计归零：账本保留。基线按"新实例起点"重置——
        // 若新实例的量基本都发生在今天，基线归 0，其累计量由本轮增量补记进今日；
        // 否则（跨天运行、无法区分归属）只把它的累计补进总账，今日不动。
        private void RezeroBaselineAfterEngineRestart(long outTok, long promptTok, long reused, double since,
            Dictionary<string, object> root)
        {
            bool allToday = (since > 0 && SameDay(since)) || RecentTotalsAreToday(root, outTok, promptTok);
            if (_costTotal <= 0) SeedCostFromTotals(outTok, promptTok, reused);
            if (allToday)
            {
                _baseOut = 0; _basePrompt = 0; _baseReused = 0;
            }
            else
            {
                _outTotal += Math.Max(0, outTok);
                _promptTotal += Math.Max(0, promptTok);
                _baseOut = Math.Max(0, outTok);
                _basePrompt = Math.Max(0, promptTok);
                _baseReused = Math.Max(0, reused);
            }
        }

        // 用 /metrics 的 requests 最近列表判断：新实例的累计量是否基本都发生在今天。
        // 引擎可能昨天启动、今天才开始干活（since 不是今天，但量全是今天的），
        // 只看 since 会把这类今日量错判成跨天而丢掉。
        private static bool RecentTotalsAreToday(Dictionary<string, object> root, long outTok, long promptTok)
        {
            if (outTok <= 0 && promptTok <= 0) return false;
            object arrObj;
            if (root == null || !root.TryGetValue("requests", out arrObj)) return false;
            System.Collections.IList arr = arrObj as System.Collections.IList;
            if (arr == null) return false;

            DateTime today = DateTime.Now.Date;
            long sumOut = 0, sumPrompt = 0;
            foreach (object o in arr)
            {
                Dictionary<string, object> r = o as Dictionary<string, object>;
                if (r == null) continue;
                double t = DblOf(r, "time");
                if (t <= 0) continue;
                DateTime when = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t).ToLocalTime();
                if (when.Date != today) continue;
                sumOut += LongOf(r, "output_tokens");
                sumPrompt += LongOf(r, "prompt_tokens");
            }
            // 列表只保留最近若干条：今天请求已覆盖累计量的九成即视为"基本全是今天的"
            return sumOut >= outTok * 0.9 && sumPrompt >= promptTok * 0.9;
        }

        // 输入 token 命中比例：优先用本次增量里的 reused/prompt 拆分，没有就用历史比例
        private double HitRatio()
        {
            if (_apiPrompt > 0 && _apiReused >= 0) return (double)_apiReused / _apiPrompt;
            if (_promptTotal > 0 && _costHit + _costMiss > 0) return (double)_costHit / (_costHit + _costMiss);
            return 0.95;
        }

        private static long LongOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            long l;
            if (long.TryParse(Convert.ToString(v), out l)) return l;
            double dd;
            if (double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out dd)) return (long)dd;
            return 0;
        }

        private void LoadState()
        {
            try
            {
                if (!File.Exists(StatePath)) return;
                foreach (string raw in File.ReadAllLines(StatePath, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq), v = raw.Substring(eq + 1);
                    long n;
                    switch (k)
                    {
                        case "day": if (v.Length == 10) _day = v; break;
                        case "out_today": long.TryParse(v, out _outToday); break;
                        case "prompt_today": long.TryParse(v, out _promptToday); break;
                        case "out_total": long.TryParse(v, out _outTotal); break;
                        case "prompt_total": long.TryParse(v, out _promptTotal); break;
                        case "req_today": long.TryParse(v, out _reqToday); break;
                        case "cost_today": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _costToday); break;
                        case "cost_total": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _costTotal); break;
                        case "cost_hit": long.TryParse(v, out _costHit); break;
                        case "cost_miss": long.TryParse(v, out _costMiss); break;
                        case "base_out": if (long.TryParse(v, out n)) _baseOut = n; break;
                        case "base_prompt": if (long.TryParse(v, out n)) _basePrompt = n; break;
                        case "base_reused": if (long.TryParse(v, out n)) _baseReused = n; break;
                    }
                }
            }
            catch { }
        }

        private void SaveState(DateTime now)
        {
            _lastSave = now;
            _dirty = false;
            try
            {
                string path = StatePath;
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("day=" + _day);
                sb.AppendLine("out_today=" + _outToday);
                sb.AppendLine("prompt_today=" + _promptToday);
                sb.AppendLine("out_total=" + _outTotal);
                sb.AppendLine("prompt_total=" + _promptTotal);
                sb.AppendLine("req_today=" + _reqToday);
                sb.AppendLine("cost_today=" + _costToday.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("cost_total=" + _costTotal.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("cost_hit=" + _costHit);
                sb.AppendLine("cost_miss=" + _costMiss);
                sb.AppendLine("base_out=" + _baseOut);
                sb.AppendLine("base_prompt=" + _basePrompt);
                sb.AppendLine("base_reused=" + _baseReused);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public void Flush()
        {
            if (_loadedState) SaveState(DateTime.Now);
        }
    }
    // =====================================================================
    //  本地 DeepSeek 模型探活（Delta serve_ds41，默认 127.0.0.1:8180）
    //  /status：状态/速度/进度；/metrics：模型名/预填充速度/上下文复用/分层显存命中
    // =====================================================================
    internal sealed class MayaMeter
    {
        private readonly string _url;
        private DateTime _lastStatus = DateTime.MinValue;
        private DateTime _lastMetrics = DateTime.MinValue;
        private DateTime _lastHealth = DateTime.MinValue;

        private bool _up;
        private bool _busy;
        private bool _unloaded;
        private string _model = "";
        private string _state = "";
        private string _phase = "";
        private long _promptTokens, _generated, _maxTokens, _queued, _promptReused;
        private double _elapsed, _tokPerS, _tokPerSMean, _prefillTokPerS, _vramHit;
        private long _readDone, _readTotal;
        private double _readingEta;
        private bool _hasReadProgress;   // 本轮 live 是否真的带回了 prompt_read/prompt_total
        private double _readEstPct;      // 读取提示预估进度 0..1
        private double _readSpeedTokS;   // 读取提示显示速度（近期分块窗口速率；无真实进度时用估算）
        private double _readEstTokens;   // 读取提示预估已读 token（块间按窗口速率外推）
        private long _readLastActualDone;
        private double _readLastActualElapsed;
        private bool _readTracking;
        private readonly List<double> _readSamplesDone = new List<double>();
        private readonly List<double> _readSamplesElapsed = new List<double>();
        private bool _isStrata;          // /metrics.engine 带 engine_kind/engine 字段：新版 Strata 引擎
        private bool _hasStatus;         // 是否至少成功拿到过一次 /status（用于重启后补回忙碌区间起点）
        private int _failCount;          // 连续 /status 失败次数，短暂失败不清空活跃段
        private readonly object _metricsLock = new object();
        private bool _metricsFetching;   // 后台线程正在取 /metrics
        private Dictionary<string, object> _pendingMetrics;
        private DateTime _pendingMetricsAt = DateTime.MinValue;

        // 费用统计（照搬 LanProbe/StrataMeter 的增量账本口径：按请求时刻峰谷单价入账）
        private bool _loadedState;
        private bool _dirty;
        private long _baseOut = -1, _basePrompt = -1, _baseReused = -1;
        private long _apiReq = -1;
        private string _day = DateTime.Now.ToString("yyyy-MM-dd");
        private long _promptToday, _outToday, _reusedToday, _reqToday;
        private long _promptTotal, _outTotal, _reusedTotal;
        private long _costHit, _costMiss;
        private double _costToday, _costTotal;
        private DateTime _lastSave = DateTime.MinValue;
        private DateTime _lastLog = DateTime.MinValue;

        // 已完成请求历史（会话泳道/并发损耗用）与 KV 会话缓存
        private readonly object _reqLock = new object();
        private readonly List<MayaRequest> _requests = new List<MayaRequest>();
        private readonly HashSet<string> _reqKeys = new HashSet<string>();
        private long _cacheParked, _cacheSlots = -1, _cacheEvictions;

        public MayaMeter(string url) { _url = (url ?? "").Trim().TrimEnd('/'); }

        public bool Up { get { return _up; } }
        public bool Busy { get { return _busy; } }
        public string Model { get { return _model; } }
        public string State { get { return _state; } }
        public string Phase { get { return _phase; } }
        public double TokPerS { get { return _tokPerS; } }
        public double TokPerSMean { get { return _tokPerSMean; } }
        public double PrefillTokPerS { get { return _prefillTokPerS; } }
        public long PromptTokens { get { return _promptTokens; } }
        public long Generated { get { return _generated; } }
        public long MaxTokens { get { return _maxTokens; } }
        public long Queued { get { return _queued; } }
        public long PromptReused { get { return _promptReused; } }
        public double Elapsed { get { return _elapsed; } }
        public double VramHit { get { return _vramHit; } }
        public bool IsStrata { get { return _isStrata; } }
        public bool HasStatus { get { return _hasStatus; } }
        public string EngineLabel { get { return _isStrata ? "本机 Strata" : "本机 DeepSeek"; } }
        public string EngineShortLabel { get { return _isStrata ? "Strata" : "DeepSeek"; } }
        public long PromptRead { get { return _readDone; } }
        public long PromptReadTotal { get { return _readTotal; } }
        public double ReadingEta { get { return _readingEta; } }
        public double ReadEstPct { get { return _readEstPct; } }
        public double ReadSpeed { get { return _readSpeedTokS; } }
        public double ReadEstTokens { get { return _readEstTokens; } }
        public long PromptToday { get { return _promptToday; } }
        public long OutToday { get { return _outToday; } }
        public long ReusedToday { get { return _reusedToday; } }
        public long ReqToday { get { return _reqToday; } }
        public long PromptTotal { get { return _promptTotal; } }
        public long OutTotal { get { return _outTotal; } }
        public long ReusedTotal { get { return _reusedTotal; } }
        public double CostToday { get { return _costToday; } }
        public double CostTotal { get { return _costTotal; } }
        public List<MayaRequest> Requests { get { lock (_reqLock) { return new List<MayaRequest>(_requests); } } }
        public long CacheParked { get { return _cacheParked; } }
        public long CacheSlots { get { return _cacheSlots; } }

        private static string StatePath { get { return Path.Combine(AppPaths.DataDir, "maya-tokens.txt"); } }

        public void Poll()
        {
            if (_url.Length == 0) return;
            DateTime now = DateTime.Now;
            if (!_loadedState) { LoadState(); _loadedState = true; }
            RollDay(now);

            // 后台线程取回的 /metrics 在这里应用，采样线程本身永远不等慢请求
            Dictionary<string, object> ready = null;
            DateTime readyAt = DateTime.MinValue;
            lock (_metricsLock)
            {
                if (_pendingMetrics != null)
                {
                    ready = _pendingMetrics;
                    readyAt = _pendingMetricsAt;
                    _pendingMetrics = null;
                }
            }
            if (ready != null && (now - readyAt).TotalSeconds <= 20.0)
                ApplyMetrics(ready, now);

            // 服务不在时放慢重试，避免采样线程每轮都被连接/超时拖住
            double gap = _up ? 0.8 : 2.0;
            if ((now - _lastStatus).TotalSeconds < gap) { SaveIfDirty(now); return; }
            _lastStatus = now;

            bool ok = false;
            try
            {
                Dictionary<string, object> d = GetJson("/status", 700);
                if (d != null)
                {
                    ok = true;
                    object v;
                    _busy = d.TryGetValue("busy", out v) && Convert.ToString(v).Equals("True", StringComparison.OrdinalIgnoreCase);
                    _phase = d.TryGetValue("phase", out v) && v != null ? Convert.ToString(v) : "";
                    _promptTokens = Lng(d, "prompt_tokens");
                    _generated = Lng(d, "generated");
                    _maxTokens = Lng(d, "max_tokens");
                    _queued = Lng(d, "queued");
                    _elapsed = Dbl(d, "elapsed_s");
                    _tokPerS = Dbl(d, "tokens_per_s");
                    _tokPerSMean = Dbl(d, "tokens_per_s_mean");
                    if (!_busy)
                    {
                        _elapsed = 0; _tokPerS = 0; _tokPerSMean = 0; _prefillTokPerS = 0;
                        // 请求已到但尚未开始生成（例如刚重启后懒加载视觉编码器、模型就绪中）：
                        // /status 会返回 busy=false, queued>0，不能显示成「空闲/待命中」。
                        _state = _queued > 0 ? "queued" : (_unloaded ? "unloaded" : "idle");
                    }
                    else if (_phase == "reading the prompt") _state = "reading";
                    else _state = "generating";
                }
            }
            catch { ok = false; }

            if (ok)
            {
                _failCount = 0;
                _up = true;
                _hasStatus = true;
            }
            else
            {
                _failCount++;
                // 单次 /status 超时或抖动不应让整个快照变成离线/清空活跃段；
                // 约 2 秒都探不到才认定服务离线。
                if (_failCount < 3)
                {
                    SaveIfDirty(now);
                    return;
                }
                _up = false;
                _busy = false;
                _state = "";
                _phase = "";
                _tokPerS = 0; _tokPerSMean = 0;
                _elapsed = 0;
                SaveIfDirty(now);
                return;
            }

            // /metrics 每 3 秒：模型名、预填充速度、上下文复用、显存命中率
            if ((now - _lastMetrics).TotalSeconds >= 3)
            {
                bool startFetch = false;
                lock (_metricsLock)
                {
                    if (!_metricsFetching)
                    {
                        _metricsFetching = true;
                        startFetch = true;
                    }
                }
                if (startFetch)
                {
                    _lastMetrics = now;
                    ThreadPool.QueueUserWorkItem(delegate { FetchMetrics(); });
                }
            }

            // 读取提示阶段：始终给出总 token、已读 token（块间为预估）、读取速度与预计剩余。
            // Strata 的 prompt_read 按块上报（每块约 3.2 万 token），上报瞬间 engine 的 prefill_tok_s_mean 会跳到高位，
            // 之后因分子不变、耗时增加而逐秒衰减；直接拿它外推会一会快一会慢、ETA 来回跳。
            // 这里记录最近至多 8 个真实进度样本，用最近 4 个样本的窗口速率（约覆盖 3 个上报间隔）外推块间进度，
            // 新块到达时以真实已读数为准重新校准，速率保持稳定；没有真实进度时才退回历史 prompt_ms 估算。
            if (!_busy || _state != "reading")
            {
                _readDone = 0; _readTotal = 0; _readingEta = 0; _hasReadProgress = false;
                _readEstPct = 0; _readSpeedTokS = 0; _readEstTokens = 0;
                _readLastActualDone = 0; _readLastActualElapsed = 0; _readTracking = false;
                _readSamplesDone.Clear(); _readSamplesElapsed.Clear();
            }
            else
            {
                long total = _readTotal > 0 ? _readTotal : _promptTokens;
                bool actual = _hasReadProgress && _readDone > 0 && total > 0;
                double elapsed = _elapsed > 0 ? _elapsed : 0;
                double engineAvg = _prefillTokPerS > 0 ? _prefillTokPerS : 0;

                if (actual)
                {
                    long done = _readDone > total ? total : _readDone;
                    bool reset = !_readTracking || elapsed + 0.5 < _readLastActualElapsed || done < _readLastActualDone;
                    if (reset)
                    {
                        _readTracking = true;
                        _readSamplesDone.Clear();
                        _readSamplesElapsed.Clear();
                    }
                    if (_readSamplesDone.Count == 0 || done > _readSamplesDone[_readSamplesDone.Count - 1] + 0.5)
                    {
                        _readSamplesDone.Add((double)done);
                        _readSamplesElapsed.Add(elapsed);
                        if (_readSamplesDone.Count > 8)
                        {
                            _readSamplesDone.RemoveAt(0);
                            _readSamplesElapsed.RemoveAt(0);
                        }
                        _readLastActualDone = done;
                        _readLastActualElapsed = elapsed;
                    }
                    int ns = _readSamplesDone.Count;
                    double speed = 0;
                    if (ns >= 2)
                    {
                        int first = ns - 4;
                        if (first < 0) first = 0;
                        double dd = _readSamplesDone[ns - 1] - _readSamplesDone[first];
                        double de = _readSamplesElapsed[ns - 1] - _readSamplesElapsed[first];
                        if (de >= 1.0 && dd > 0) speed = dd / de;
                    }
                    // 只有 1 个样本（首个块）时采用当时引擎上报的平均速度；之后不再随空闲秒数衰减，直到下一块到达。
                    if (speed <= 0 && engineAvg > 0) speed = engineAvg;
                    if (speed <= 0 && elapsed > 0.2) speed = (double)done / elapsed;
                    if (speed < 0) speed = 0;
                    _readSpeedTokS = speed;
                    double since = elapsed - (_readSamplesElapsed.Count > 0 ? _readSamplesElapsed[_readSamplesElapsed.Count - 1] : elapsed);
                    if (since < 0) since = 0;
                    double estTokens = _readLastActualDone + speed * since;
                    // 引擎还在 reading 时最多显示到 99%，防止分块延迟期间提前 100%/ETA 归零。
                    double cap = total > 0 ? Math.Max(1.0, total * 0.99) : 0;
                    if (estTokens > cap) estTokens = cap;
                    if (estTokens < _readLastActualDone) estTokens = _readLastActualDone;
                    _readEstTokens = estTokens;
                    _readEstPct = total > 0 ? estTokens / total : 0;
                    _readingEta = speed >= 1 ? Math.Max(0.0, ((double)total - estTokens) / speed) : 0;
                    if (_readTotal <= 0) _readTotal = total;
                }
                else
                {
                    _readSamplesDone.Clear(); _readSamplesElapsed.Clear();
                    double eta = SessionMath.EstimateReadingEta(_requests, total, elapsed);
                    double estTokens2 = 0;
                    if (eta > 0)
                    {
                        _readingEta = eta;
                        double estTotal = elapsed + eta;
                        double pct = estTotal > 0 ? elapsed / estTotal : 0;
                        if (pct < _readEstPct) pct = _readEstPct;
                        if (pct > 0.99) pct = 0.99;
                        _readEstPct = pct;
                        estTokens2 = total > 0 ? pct * total : 0;
                    }
                    else if (engineAvg >= 1 && elapsed > 0 && total > 0)
                    {
                        estTokens2 = Math.Min((double)total, engineAvg * elapsed);
                        double pct = estTokens2 / total;
                        if (pct < _readEstPct) { pct = _readEstPct; estTokens2 = pct * total; }
                        _readEstPct = pct;
                        _readingEta = Math.Max(0.0, ((double)total - estTokens2) / engineAvg);
                    }
                    else
                    {
                        _readingEta = 0;
                    }
                    _readEstTokens = estTokens2;
                    // 无真实进度时只采用引擎实际预填充速度；不要拿“总上下文占比 × 上下文”反推速度（会把缓存前缀算成读取量而虚高）。
                    _readSpeedTokS = engineAvg;
                    if (_readTotal <= 0) _readTotal = total;
                }
                if (_readEstPct < 0) _readEstPct = 0;
                if (_readEstPct > 1) _readEstPct = 1;
                if (_readingEta < 0) _readingEta = 0;
                if (_readingEta > 3600) _readingEta = 3600;
            }

            // /health 每 20 秒（或还没拿到模型名时）：模型名 + 是否卸载
            if (_model.Length == 0 || (now - _lastHealth).TotalSeconds >= 20)
            {
                _lastHealth = now;
                try
                {
                    Dictionary<string, object> h = GetJson("/health", 800);
                    if (h != null)
                    {
                        string mm = Str(h, "model");
                        if (mm.Length > 0) _model = mm;
                        object o;
                        bool unloadedField = h.TryGetValue("unloaded", out o) && o != null
                            && Convert.ToString(o).Equals("True", StringComparison.OrdinalIgnoreCase);
                        bool loadedField = true;
                        if (h.TryGetValue("loaded", out o) && o != null)
                            loadedField = !Convert.ToString(o).Equals("False", StringComparison.OrdinalIgnoreCase);
                        _unloaded = unloadedField || !loadedField;
                        if (_unloaded && !_busy && _queued == 0) _state = "unloaded";
                    }
                }
                catch { }
            }

            SaveIfDirty(now);
        }

        // 后台线程里取 /metrics；服务端生成时 /metrics 偶尔会慢几秒，不能阻塞状态采样
        private void FetchMetrics()
        {
            Dictionary<string, object> m = null;
            // requests=all 才会返回服务端保留的全部完成请求（默认只回最近 12 条，24h 忙闲会严重失真）
            try { m = GetJson("/metrics?requests=all", 6000); } catch { }
            lock (_metricsLock)
            {
                if (m != null)
                {
                    _pendingMetrics = m;
                    _pendingMetricsAt = DateTime.Now;
                }
                _metricsFetching = false;
            }
        }

        private void ApplyMetrics(Dictionary<string, object> m, DateTime now)
        {
            if (m == null) return;
            try
            {
                object o;
                Dictionary<string, object> engine = Sub(m, "engine");
                if (engine != null)
                {
                    string mm = Str(engine, "model"); if (mm.Length > 0) _model = mm;
                    // 旧 Delta 的 engine 是 display_name/mode/version…；新版 Strata 额外给出 engine_kind / engine。
                    _isStrata = engine.ContainsKey("engine_kind") || engine.ContainsKey("engine");
                }
                Dictionary<string, object> live = Sub(m, "live");
                if (live != null)
                {
                    string st = Str(live, "state");
                    // 排队中（尤其重启后懒加载尚未开始生成）不能被 /metrics 的 idle 覆盖
                    if (st.Length > 0 && !_busy && _queued == 0) _state = st;
                    if (live.TryGetValue("prefill_tok_s_mean", out o) && o != null) _prefillTokPerS = Dbl(live, "prefill_tok_s_mean");
                    else _prefillTokPerS = 0;
                    if (live.TryGetValue("prompt_reused", out o) && o != null) _promptReused = Lng(live, "prompt_reused");
                    // 新部署（Delta serve_ds41）在 /metrics.live 里给出读取提示进度与总长度
                    bool gotRead = false, gotTotal = false;
                    if (live.TryGetValue("prompt_read", out o) && o != null) { _readDone = Lng(live, "prompt_read"); gotRead = true; }
                    if (live.TryGetValue("prompt_total", out o) && o != null) { _readTotal = Lng(live, "prompt_total"); gotTotal = true; }
                    if (gotRead && gotTotal && _readTotal > 0)
                        _hasReadProgress = true;
                    else
                    {
                        _hasReadProgress = false;
                        _readDone = 0; _readTotal = 0;
                    }
                    if (_busy && _state == "generating" && _tokPerS <= 0)
                    {
                        _tokPerS = Dbl(live, "tok_s");
                        _tokPerSMean = Dbl(live, "tok_s_mean");
                    }
                }
                else
                {
                    _hasReadProgress = false;
                }
                Dictionary<string, object> tiers = Sub(m, "tiers");
                Dictionary<string, object> tnow = tiers != null ? Sub(tiers, "now") : null;
                if (tnow != null) _vramHit = Dbl(tnow, "vram_hit");

                // 费用统计：totals 的增量按请求时刻的峰谷单价入账
                ApplyTotals(Sub(m, "totals"), m, now);
                ParseRequests(m);
                ParseCache(m);
            }
            catch { }
        }

        private void SaveIfDirty(DateTime now)
        {
            if (_dirty && (now - _lastSave).TotalSeconds >= 15) SaveState(now);
        }

        // ---- 费用账本（与 LanProbe 同一套增量口径） ----
        private void RollDay(DateTime now)
        {
            string d = now.ToString("yyyy-MM-dd");
            if (d == _day) return;
            _day = d;
            _promptToday = 0; _outToday = 0; _reusedToday = 0; _reqToday = 0;
            _costToday = 0;
            _dirty = true;
        }

        // /metrics.requests → 已完成请求历史（用于会话泳道与并发损耗统计）
        private void ParseRequests(Dictionary<string, object> m)
        {
            object arrObj;
            if (m == null || !m.TryGetValue("requests", out arrObj)) return;
            System.Collections.IList arr = arrObj as System.Collections.IList;
            if (arr == null) return;
            lock (_reqLock)
            {
            for (int i = 0; i < arr.Count; i++)
            {
                Dictionary<string, object> r = arr[i] as Dictionary<string, object>;
                if (r == null) continue;
                double t = DblOf(r, "time");
                if (t <= 0) continue;
                long pt = LngOf(r, "prompt_tokens");
                long ot = LngOf(r, "output_tokens");
                string key = t.ToString("F3", CultureInfo.InvariantCulture) + "|" + pt.ToString() + "|" + ot.ToString();
                if (_reqKeys.Contains(key)) continue;
                _reqKeys.Add(key);
                MayaRequest mr = new MayaRequest();
                mr.Time = t;
                mr.Duration = DblOf(r, "duration_s");
                mr.PromptMs = DblOf(r, "prompt_ms");
                mr.DecodeMs = DblOf(r, "decode_ms");
                mr.PromptTokens = pt;
                mr.Reused = LngOf(r, "reused");
                mr.OutputTokens = ot;
                mr.PromptTotal = LngOf(r, "prompt_total");
                mr.PromptRead = LngOf(r, "prompt_read");
                mr.DecodeTokS = DblOf(r, "decode_tok_s");
                mr.HitRate = DblOf(r, "hit_rate");
                mr.FirstTokenS = DblOf(r, "first_engine_token_s");
                mr.WrapupMs = DblOf(r, "wrapup_ms");
                mr.EngineGenerated = DblOf(r, "engine_generated");
                mr.DraftsOffered = DblOf(r, "drafts_offered");
                mr.DraftsAccepted = DblOf(r, "drafts_accepted");
                mr.Finish = Str(r, "finish");
                _requests.Add(mr);
            }
            if (_requests.Count > 1500)
            {
                _requests.Sort(delegate(MayaRequest a, MayaRequest b) { return a.Time.CompareTo(b.Time); });
                _requests.RemoveRange(0, _requests.Count - 1500);
                _reqKeys.Clear();
                for (int i = 0; i < _requests.Count; i++)
                {
                    MayaRequest r = _requests[i];
                    _reqKeys.Add(r.Time.ToString("F3", CultureInfo.InvariantCulture) + "|" +
                        r.PromptTokens.ToString() + "|" + r.OutputTokens.ToString());
                }
            }
            }
        }

        private void ParseCache(Dictionary<string, object> m)
        {
            Dictionary<string, object> cc = Sub(m, "conversation_cache");
            if (cc == null) return;
            _cacheParked = LngOf(cc, "parked");
            object v;
            if (cc.TryGetValue("slots", out v) && v != null) _cacheSlots = LngOf(cc, "slots");
            _cacheEvictions = LngOf(cc, "evictions");
        }

        private void ApplyTotals(Dictionary<string, object> tt, Dictionary<string, object> root, DateTime now)
        {
            if (tt == null) return;
            long outTok = LngOf(tt, "output_tokens");
            long promptTok = LngOf(tt, "prompt_tokens");
            long reqs = LngOf(tt, "requests");
            long reused = LngOf(tt, "reused");
            double since = Dbl(tt, "since");

            // 首次读取（本次运行第一次拿到 totals）
            if (_baseOut < 0)
            {
                bool allToday = (since > 0 && SameDay(since)) || RecentTotalsAreToday(root, outTok, promptTok);
                bool hasTodayLedger = _outToday > 0 || _promptToday > 0;

                if (allToday && !hasTodayLedger)
                {
                    _outToday = outTok;
                    _promptToday = promptTok;
                    _reusedToday = Math.Min(Math.Max(0, reused), promptTok);
                    _reqToday = reqs;
                    if (_costToday <= 0 && (_promptToday > 0 || _outToday > 0))
                    {
                        long hit0 = Math.Min(Math.Max(0, reused), _promptToday);
                        double ratio0 = _promptToday > 0 ? (double)hit0 / _promptToday : 0.95;
                        _costToday = Price.LlmMixed(hit0, Math.Max(0, _promptToday - hit0), 0,
                            ratio0, _outToday, Price.IsPeak(now));
                    }
                }
                _baseOut = outTok;
                _basePrompt = promptTok;
                _baseReused = Math.Max(0, reused);
                _apiReq = reqs;
                _outTotal = Math.Max(_outTotal, outTok);
                _promptTotal = Math.Max(_promptTotal, promptTok);
                _reusedTotal = Math.Max(_reusedTotal, reused);
                if (_costTotal <= 0)
                {
                    long prompt = Math.Max(0, promptTok), hit = Math.Max(0, reused), outv = Math.Max(0, outTok);
                    double ratio = prompt > 0 ? (double)hit / prompt : 0.95;
                    _costTotal = Price.LlmMixed(hit, Math.Max(0, prompt - hit), 0, ratio, outv, Price.IsPeak(now));
                    _costHit = hit;
                    _costMiss = Math.Max(0, prompt - hit);
                }
                _dirty = true;
                Log.Write(string.Format("MAYA init since={0} allToday={1} ledger={2} totals(out={3} prompt={4} reused={5} req={6}) -> today(out={7} prompt={8}) costToday={9:F4} costTotal={10:F4}",
                    FmtEpoch(since), allToday, hasTodayLedger, outTok, promptTok, reused, reqs, _outToday, _promptToday, _costToday, _costTotal));
                return;
            }

            bool peakNow = Price.IsPeak(now);
            double costAdd = 0;
            bool rezeroed = false;
            if ((outTok < _baseOut || promptTok < _basePrompt) && (_baseOut > 0 || _basePrompt > 0))
            {
                RezeroBaselineAfterEngineRestart(outTok, promptTok, reused, since, root);
                rezeroed = true;
                _dirty = true;
            }

            if (outTok > _baseOut)
            {
                long dOut = outTok - _baseOut;
                _outToday += dOut; _outTotal += dOut;
                costAdd += dOut * Price.OutTok(peakNow);
                _baseOut = outTok; _dirty = true;
            }

            if (promptTok > _basePrompt)
            {
                long dPrompt = promptTok - _basePrompt;
                _promptToday += dPrompt; _promptTotal += dPrompt;
                long dHit;
                if (reused >= 0 && _baseReused >= 0)
                    dHit = Math.Min(dPrompt, Math.Max(0, reused - _baseReused));
                else
                {
                    double r = HitRatio();
                    dHit = (long)(dPrompt * r);
                }
                long dMiss = dPrompt - dHit;
                costAdd += dHit * Price.InHit(peakNow) + dMiss * Price.InMiss(peakNow);
                _costHit += dHit; _costMiss += dMiss;
                _reusedToday += dHit; _reusedTotal += dHit;
                _basePrompt = promptTok;
                if (reused >= 0) _baseReused = reused;
                _dirty = true;
            }

            if (costAdd > 0) { _costToday += costAdd / 1e6; _costTotal += costAdd / 1e6; }

            if (_apiReq < 0) _apiReq = reqs;
            else if (reqs > _apiReq) { _reqToday += reqs - _apiReq; _dirty = true; }
            _apiReq = reqs;

            if (_outTotal < outTok) { _outTotal = outTok; _dirty = true; }
            if (_promptTotal < promptTok) { _promptTotal = promptTok; _dirty = true; }

            if (rezeroed || costAdd > 0 || (now - _lastLog).TotalSeconds >= 300)
            {
                _lastLog = now;
                Log.Write(string.Format("MAYA cost since={0} totals(out={1} prompt={2} reused={3}) base=({4},{5},{6}) today(out={7} prompt={8}) costToday={9:F4} costTotal={10:F4} add={11:F6} peak={12}{13}",
                    FmtEpoch(since), outTok, promptTok, reused, _baseOut, _basePrompt, _baseReused,
                    _outToday, _promptToday, _costToday, _costTotal, costAdd / 1e6, peakNow,
                    rezeroed ? " REZERO" : ""));
            }
        }

        private void RezeroBaselineAfterEngineRestart(long outTok, long promptTok, long reused, double since,
            Dictionary<string, object> root)
        {
            bool allToday = (since > 0 && SameDay(since)) || RecentTotalsAreToday(root, outTok, promptTok);
            if (_costTotal <= 0)
            {
                long prompt = Math.Max(0, promptTok), hit = Math.Max(0, reused), outv = Math.Max(0, outTok);
                double ratio = prompt > 0 ? (double)hit / prompt : 0.95;
                _costTotal = Price.LlmMixed(hit, Math.Max(0, prompt - hit), 0, ratio, outv, Price.IsPeak(DateTime.Now));
                _costHit = hit;
                _costMiss = Math.Max(0, prompt - hit);
            }
            if (allToday)
            {
                _baseOut = 0; _basePrompt = 0; _baseReused = 0;
            }
            else
            {
                _outTotal += Math.Max(0, outTok);
                _promptTotal += Math.Max(0, promptTok);
                _reusedTotal += Math.Max(0, reused);
                _baseOut = Math.Max(0, outTok);
                _basePrompt = Math.Max(0, promptTok);
                _baseReused = Math.Max(0, reused);
            }
        }

        private static bool RecentTotalsAreToday(Dictionary<string, object> root, long outTok, long promptTok)
        {
            if (outTok <= 0 && promptTok <= 0) return false;
            object arrObj;
            if (root == null || !root.TryGetValue("requests", out arrObj)) return false;
            System.Collections.IList arr = arrObj as System.Collections.IList;
            if (arr == null) return false;

            DateTime today = DateTime.Now.Date;
            long sumOut = 0, sumPrompt = 0;
            foreach (object o in arr)
            {
                Dictionary<string, object> r = o as Dictionary<string, object>;
                if (r == null) continue;
                double t = DblOf(r, "time");
                if (t <= 0) continue;
                DateTime when = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t).ToLocalTime();
                if (when.Date != today) continue;
                sumOut += LngOf(r, "output_tokens");
                sumPrompt += LngOf(r, "prompt_tokens");
            }
            return sumOut >= outTok * 0.9 && sumPrompt >= promptTok * 0.9;
        }

        private double HitRatio()
        {
            if (_promptTotal > 0 && _costHit + _costMiss > 0) return (double)_costHit / (_costHit + _costMiss);
            return 0.95;
        }

        private static bool SameDay(double epochSec)
        {
            DateTime t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(epochSec).ToLocalTime();
            return t.Date == DateTime.Now.Date;
        }

        private static string FmtEpoch(double epochSec)
        {
            if (epochSec <= 0) return "-";
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                .AddSeconds(epochSec).ToLocalTime().ToString("MM-dd HH:mm");
        }

        private static double DblOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private static long LngOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            long l;
            if (long.TryParse(Convert.ToString(v), out l)) return l;
            double dd;
            if (double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out dd)) return (long)dd;
            return 0;
        }

        private void LoadState()
        {
            try
            {
                if (!File.Exists(StatePath)) return;
                foreach (string raw in File.ReadAllLines(StatePath, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq), v = raw.Substring(eq + 1);
                    long n;
                    switch (k)
                    {
                        case "day": if (v.Length == 10) _day = v; break;
                        case "out_today": long.TryParse(v, out _outToday); break;
                        case "prompt_today": long.TryParse(v, out _promptToday); break;
                        case "reused_today": long.TryParse(v, out _reusedToday); break;
                        case "out_total": long.TryParse(v, out _outTotal); break;
                        case "prompt_total": long.TryParse(v, out _promptTotal); break;
                        case "reused_total": long.TryParse(v, out _reusedTotal); break;
                        case "req_today": long.TryParse(v, out _reqToday); break;
                        case "cost_today": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _costToday); break;
                        case "cost_total": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _costTotal); break;
                        case "cost_hit": long.TryParse(v, out _costHit); break;
                        case "cost_miss": long.TryParse(v, out _costMiss); break;
                        case "base_out": if (long.TryParse(v, out n)) _baseOut = n; break;
                        case "base_prompt": if (long.TryParse(v, out n)) _basePrompt = n; break;
                        case "base_reused": if (long.TryParse(v, out n)) _baseReused = n; break;
                    }
                }
            }
            catch { }
        }

        private void SaveState(DateTime now)
        {
            _lastSave = now;
            _dirty = false;
            try
            {
                string path = StatePath;
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("day=" + _day);
                sb.AppendLine("out_today=" + _outToday);
                sb.AppendLine("prompt_today=" + _promptToday);
                sb.AppendLine("reused_today=" + _reusedToday);
                sb.AppendLine("out_total=" + _outTotal);
                sb.AppendLine("prompt_total=" + _promptTotal);
                sb.AppendLine("reused_total=" + _reusedTotal);
                sb.AppendLine("req_today=" + _reqToday);
                sb.AppendLine("cost_today=" + _costToday.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("cost_total=" + _costTotal.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("cost_hit=" + _costHit);
                sb.AppendLine("cost_miss=" + _costMiss);
                sb.AppendLine("base_out=" + _baseOut);
                sb.AppendLine("base_prompt=" + _basePrompt);
                sb.AppendLine("base_reused=" + _baseReused);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public void Flush()
        {
            if (_loadedState) SaveState(DateTime.Now);
        }

        private Dictionary<string, object> GetJson(string path, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_url + path);
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;
            // HttpWebRequest 的 ReadWriteTimeout 是单次读取超时；服务端慢速分段返回时总耗时可能远超标称值。
            // 加一个硬截止的 Abort 看门狗，防止后台轮询线程被一次慢请求永久占住（导致监控停在旧状态）。
            int finished = 0;
            System.Threading.Timer wd = new System.Threading.Timer(delegate
            {
                if (Interlocked.CompareExchange(ref finished, 0, 0) == 0)
                {
                    try { req.Abort(); } catch { }
                }
            }, null, timeoutMs + 250, Timeout.Infinite);
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return new JavaScriptSerializer().DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
            }
            finally
            {
                Interlocked.Exchange(ref finished, 1);
                try { wd.Dispose(); } catch { }
            }
        }

        private static Dictionary<string, object> Sub(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v as Dictionary<string, object>;
            return null;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        private static double Dbl(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private static long Lng(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            long r;
            return long.TryParse(Convert.ToString(v), NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : 0;
        }
    }
    // =====================================================================
    //  计费单价（官方价，元 / 百万 token；视频为 元 / 秒）
    //  DeepSeek deepseek-flash：输入命中 0.02/0.04、未命中 1/2、输出 4/8（空闲/高峰）
    //  Seedance 2.0：纯视频生成 46 元/百万 token ≈ 0.95 元/秒 @720p
    // =====================================================================
    internal static class Price
    {
        // 高峰：周一至周五 9:00-12:00、14:00-18:00（北京时间，法定节假日除外）
        public static bool IsPeak(DateTime t)
        {
            if (t.DayOfWeek == DayOfWeek.Saturday || t.DayOfWeek == DayOfWeek.Sunday) return false;
            int m = t.Hour * 60 + t.Minute;
            return (m >= 540 && m < 720) || (m >= 840 && m < 1080);
        }

        public static double InHit(bool peak) { return peak ? 0.04 : 0.02; }
        public static double InMiss(bool peak) { return peak ? 2.0 : 1.0; }
        public static double OutTok(bool peak) { return peak ? 8.0 : 4.0; }

        public static double LlmMixed(long hit, long miss, long unsplit, double ratio, long outTok, bool peak)
        {
            if (ratio < 0) ratio = 0.95;
            if (ratio > 1) ratio = 1;
            double inCost = hit * InHit(peak) + miss * InMiss(peak)
                          + unsplit * (ratio * InHit(peak) + (1 - ratio) * InMiss(peak));
            return (inCost + outTok * OutTok(peak)) / 1e6;
        }

        public static double Llm(long hit, long miss, long outTok, bool peak)
        {
            return (hit * InHit(peak) + miss * InMiss(peak) + outTok * OutTok(peak)) / 1e6;
        }

        // Seedance 2.0：纯视频生成 46 元/百万 token，token 用量与 像素数×时长 成正比。
        // 以 720p（1280×720）0.95 元/秒 为基准，按实际像素折算，横竖屏一致。
        public const double VideoRate720 = 0.95;
        public static double VideoRate(int width, int height)
        {
            if (width <= 0 || height <= 0) return VideoRate720;
            double px = (double)width * height;
            return VideoRate720 * px / (1280.0 * 720.0);
        }

        // ComfyUI 图片产出按等价 API 约 0.2 元/张计入费用（与本机视频的等价 API 计费口径一致）。
        public const double ImageRate = 0.2;
    }

    // =====================================================================
    //  备机 ComfyUI 媒体扫描（SSH 只读）：列出输出目录里的视频/图片，
    //  视频用备机 ffprobe 读时长与分辨率，结果供 VideoMeter 计入费用。
    // =====================================================================
    internal sealed class RemoteComfyItem
    {
        public string Path = "";
        public bool Video;
        public long Size;
        public double Mtime, Sec;
        public int Width, Height;
    }

    internal sealed class RemoteComfyProbe
    {
        private readonly string _host = "";
        private readonly string _user = "Administrator";
        private readonly string _python = @"C:\Python314\python.exe";
        private readonly string _dirs;
        private readonly string _ffprobe;
        private readonly string _keyPath = "";
        private DateTime _nextPoll = DateTime.MinValue;
        private DateTime _lastFailLog = DateTime.MinValue;
        private int _fetching;
        private List<RemoteComfyItem> _pending;
        private readonly object _lock = new object();

        private const string ScanScript = @"import os,sys,json,base64,subprocess
sys.stdout.reconfigure(encoding='utf-8',errors='replace')
cfg=json.loads(base64.b64decode('__CONFIG_B64__').decode('utf-8'))
IMG=('.png','.jpg','.jpeg','.webp')
VID=('.mp4','.webm','.mkv','.mov','.m4v')
for d in cfg['dirs']:
    if not os.path.isdir(d): continue
    for root,dirs,files in os.walk(d):
        dirs[:]=[x for x in dirs if not x.startswith('.')]
        for fn in files:
            ext=os.path.splitext(fn.lower())[1]
            if ext not in IMG and ext not in VID: continue
            p=os.path.join(root,fn)
            try:
                st=os.stat(p); size=st.st_size; mtime=st.st_mtime
            except OSError: continue
            if ext in IMG:
                sys.stdout.write('I\t%s\t%d\t%.3f\n'%(p,size,mtime))
            else:
                sec=0.0; w=0; h=0
                try:
                    r=subprocess.run([cfg['ffprobe'],'-v','error','-select_streams','v:0','-show_entries','format=duration:stream=width,height','-of','json',p],stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,timeout=4)
                    j=json.loads((r.stdout or b'{}').decode('utf-8','replace'))
                    sec=float((j.get('format') or {}).get('duration') or 0)
                    for s in (j.get('streams') or []):
                        w=int(s.get('width') or 0); h=int(s.get('height') or 0)
                        if w>0 and h>0: break
                except Exception: pass
                sys.stdout.write('V\t%s\t%d\t%.3f\t%.3f\t%d\t%d\n'%(p,size,mtime,sec,w,h))
";

        public RemoteComfyProbe(string lanUrl, string dirs, string ffprobe)
        {
            _dirs = dirs == null ? "" : dirs.Trim();
            _ffprobe = ffprobe == null ? "" : ffprobe.Trim();
            try { Uri u = new Uri(lanUrl); _host = u.Host; } catch { _host = ""; }
            try
            {
                string kp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "id_ed25519");
                if (File.Exists(kp)) _keyPath = kp;
            }
            catch { }
        }

        public bool Wanted { get { return _host.Length > 0 && _dirs.Length > 0; } }

        public void Poll()
        {
            if (!Wanted) return;
            DateTime now = DateTime.Now;
            if (now < _nextPoll) return;
            if (Interlocked.CompareExchange(ref _fetching, 1, 0) != 0) return;
            _nextPoll = now.AddSeconds(180);
            ThreadPool.QueueUserWorkItem(delegate { Fetch(); });
        }

        public List<RemoteComfyItem> TakePending()
        {
            lock (_lock)
            {
                if (_pending == null) return null;
                List<RemoteComfyItem> x = _pending;
                _pending = null;
                return x;
            }
        }

        private void Fetch()
        {
            string output = "", err = "";
            int exitCode = -1;
            bool timedOut = false;
            List<RemoteComfyItem> items = null;
            try
            {
                List<string> dl = new List<string>();
                string[] rawDirs = _dirs.Split(';');
                for (int i = 0; i < rawDirs.Length; i++)
                {
                    string d = rawDirs[i].Trim().Trim('"');
                    if (d.Length > 0) dl.Add(d);
                }
                if (dl.Count == 0) return;
                Dictionary<string, object> cfg = new Dictionary<string, object>();
                cfg["dirs"] = dl;
                cfg["ffprobe"] = _ffprobe;
                string json = new JavaScriptSerializer().Serialize(cfg);
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
                string script = ScanScript.Replace("__CONFIG_B64__", b64);

                string ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
                if (!File.Exists(ssh)) ssh = "ssh";
                string args = "-o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new -o LogLevel=ERROR ";
                if (!string.IsNullOrEmpty(_keyPath)) args += "-i \"" + _keyPath + "\" ";
                args += "\"" + _user + "@" + _host + "\" \"" + _python + " -\"";
                ProcessStartInfo psi = new ProcessStartInfo(ssh, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.Start();
                    int finished = 0;
                    System.Threading.Timer wd = new System.Threading.Timer(delegate
                    {
                        if (Interlocked.CompareExchange(ref finished, 0, 0) == 0)
                        {
                            try { p.Kill(); } catch { }
                        }
                    }, null, 34000, Timeout.Infinite);
                    try
                    {
                        p.StandardInput.Write(script);
                        p.StandardInput.Close();
                    }
                    catch { }
                    Thread ro = new Thread(delegate() { try { output = p.StandardOutput.ReadToEnd(); } catch { } });
                    Thread re = new Thread(delegate() { try { err = p.StandardError.ReadToEnd(); } catch { } });
                    ro.IsBackground = true; re.IsBackground = true;
                    ro.Start(); re.Start();
                    if (!p.WaitForExit(30000))
                    {
                        timedOut = true;
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(1000); } catch { }
                    }
                    Interlocked.Exchange(ref finished, 1);
                    try { wd.Dispose(); } catch { }
                    ro.Join(500); re.Join(500);
                    try { exitCode = p.ExitCode; } catch { }
                }
                if (!timedOut && exitCode == 0)
                {
                    items = new List<RemoteComfyItem>();
                    string[] lines = output.Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string line = lines[i].TrimEnd('\r');
                        if (line.Length == 0) continue;
                        string[] parts = line.Split('\t');
                        RemoteComfyItem it = new RemoteComfyItem();
                        if (parts.Length >= 4 && parts[0] == "I")
                        {
                            it.Video = false;
                            it.Path = parts[1];
                            long.TryParse(parts[2], out it.Size);
                            double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out it.Mtime);
                            if (it.Path.Length > 0) items.Add(it);
                        }
                        else if (parts.Length >= 7 && parts[0] == "V")
                        {
                            it.Video = true;
                            it.Path = parts[1];
                            long.TryParse(parts[2], out it.Size);
                            double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out it.Mtime);
                            double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out it.Sec);
                            int.TryParse(parts[5], out it.Width);
                            int.TryParse(parts[6], out it.Height);
                            if (it.Path.Length > 0) items.Add(it);
                        }
                    }
                }
            }
            catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; items = null; }
            finally
            {
                lock (_lock)
                {
                    if (items != null) _pending = items;
                }
                Interlocked.Exchange(ref _fetching, 0);
            }
            if (items == null)
            {
                _nextPoll = DateTime.Now.AddSeconds(60);
                if ((DateTime.Now - _lastFailLog).TotalSeconds > 30.0)
                {
                    _lastFailLog = DateTime.Now;
                    string eh = err == null ? "" : err.Replace('\n', ' ').Replace('\r', ' ');
                    if (eh.Length > 160) eh = eh.Substring(0, 160);
                    Log.Write("LAN ComfyUI cost scan fail: host=" + _host + " timeout=" + timedOut + " exit=" + exitCode + " outLen=" + (output == null ? 0 : output.Length) + " err=" + eh);
                }
            }
        }
    }


    // =====================================================================
    //  ComfyUI 视频产出统计：扫输出目录 + ffprobe 读时长/分辨率
    // =====================================================================
    internal sealed class VideoMeter
    {
        private sealed class RemoteRec
        {
            public string Path = "";
            public long Size;
            public double Mtime, Sec, Cost;
            public int W, H;
            public string Day = "";
        }

        private readonly string _dir;
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _imageSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RemoteRec> _remoteVideos = new Dictionary<string, RemoteRec>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RemoteRec> _remoteImages = new Dictionary<string, RemoteRec>(StringComparer.OrdinalIgnoreCase);
        private readonly object _remoteLock = new object();
        private List<RemoteComfyItem> _remoteInbox = new List<RemoteComfyItem>();
        private DateTime _lastScan = DateTime.MinValue;
        private string _day = DateTime.Now.ToString("yyyy-MM-dd");
        // 旧字段只记本地视频（与已有 video-tokens.txt / cost-ledger base 兼容）
        private int _todayCount, _totalCount;
        private double _todaySec, _totalSec, _todayCost, _totalCost;
        // 本地图片
        private int _imgTodayCount, _imgTotalCount;
        private double _imgTodayCost, _imgTotalCost;
        // 备机视频 / 图片
        private int _rvTodayCount, _rvTotalCount, _riTodayCount, _riTotalCount;
        private double _rvTodaySec, _rvTotalSec, _rvTodayCost, _rvTotalCost;
        private double _riTodayCost, _riTotalCost;
        private bool _loaded, _dirty;
        private DateTime _lastSave = DateTime.MinValue;

        public VideoMeter(string dir) { _dir = dir == null ? "" : dir; }

        // 对外统一成"ComfyUI 媒体"口径：数量/费用含本地+备机、视频+图片；秒数只计视频。
        public int TodayCount { get { return _todayCount + _imgTodayCount + _rvTodayCount + _riTodayCount; } }
        public int TotalCount { get { return _totalCount + _imgTotalCount + _rvTotalCount + _riTotalCount; } }
        public int TodayVideoCount { get { return _todayCount + _rvTodayCount; } }
        public int TotalVideoCount { get { return _totalCount + _rvTotalCount; } }
        public int TodayImageCount { get { return _imgTodayCount + _riTodayCount; } }
        public int TotalImageCount { get { return _imgTotalCount + _riTotalCount; } }
        public double TodaySec { get { return _todaySec + _rvTodaySec; } }
        public double TotalSec { get { return _totalSec + _rvTotalSec; } }
        public double TodayCost { get { return _todayCost + _imgTodayCost + _rvTodayCost + _riTodayCost; } }
        public double TotalCost { get { return _totalCost + _imgTotalCost + _rvTotalCost + _riTotalCost; } }

        private static string StatePath { get { return Path.Combine(AppPaths.DataDir, "video-tokens.txt"); } }

        private static bool IsVideoExt(string ext)
        {
            return ext == ".mp4" || ext == ".webm" || ext == ".mkv" || ext == ".mov" || ext == ".m4v";
        }

        private static bool IsImageExt(string ext)
        {
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".webp";
        }

        public void EnqueueRemote(List<RemoteComfyItem> items)
        {
            if (items == null || items.Count == 0) return;
            lock (_remoteLock)
            {
                if (_remoteInbox.Count == 0) _remoteInbox = items;
                else _remoteInbox.AddRange(items);
            }
        }

        public void Poll()
        {
            DateTime now = DateTime.Now;
            if (!_loaded) { Load(); _loaded = true; }
            RollDay(now);
            DrainRemote();
            if (!string.IsNullOrEmpty(_dir) && (now - _lastScan).TotalSeconds >= 20)
            {
                _lastScan = now;
                try
                {
                    if (Directory.Exists(_dir))
                    {
                        foreach (string f in Directory.GetFiles(_dir, "*.*", SearchOption.AllDirectories))
                        {
                            string ext = Path.GetExtension(f).ToLowerInvariant();
                            if (IsVideoExt(ext))
                            {
                                if (_seen.Contains(f)) continue;
                                try
                                {
                                    FileInfo fi = new FileInfo(f);
                                    if ((now - fi.LastWriteTime).TotalSeconds < 2) continue; // 仍在写入，等下一轮
                                }
                                catch { continue; }
                                double sec = 0; int vw = 0; int h = 0;
                                Probe(f, out sec, out vw, out h);
                                if (sec <= 0.05) continue; // 探测失败不写 seen，下一轮重试，避免永久漏算
                                _seen.Add(f);
                                double cost = sec * Price.VideoRate(vw, h);
                                _todayCount++; _totalCount++;
                                _todaySec += sec; _totalSec += sec;
                                _todayCost += cost; _totalCost += cost;
                                _dirty = true;
                            }
                            else if (IsImageExt(ext))
                            {
                                if (_imageSeen.Contains(f)) continue;
                                string day;
                                try { day = File.GetLastWriteTime(f).ToString("yyyy-MM-dd"); } catch { day = _day; }
                                _imageSeen.Add(f);
                                double cost = Price.ImageRate;
                                _imgTotalCount++; _imgTotalCost += cost;
                                if (day == _day) { _imgTodayCount++; _imgTodayCost += cost; }
                                _dirty = true;
                            }
                        }
                    }
                }
                catch { }
            }
            if (_dirty && (now - _lastSave).TotalSeconds >= 10) Save();
        }

        private void DrainRemote()
        {
            List<RemoteComfyItem> incoming = null;
            lock (_remoteLock)
            {
                if (_remoteInbox.Count > 0) { incoming = _remoteInbox; _remoteInbox = new List<RemoteComfyItem>(); }
            }
            if (incoming != null) ApplyRemote(incoming);
        }

        private static string MediaDay(double mtime)
        {
            try
            {
                if (mtime > 0) return DateTimeOffset.FromUnixTimeSeconds((long)Math.Floor(mtime)).ToLocalTime().ToString("yyyy-MM-dd");
            }
            catch { }
            return DateTime.Now.ToString("yyyy-MM-dd");
        }

        private void Unrecord(RemoteRec r, bool video)
        {
            if (r == null) return;
            if (video)
            {
                _rvTotalCount = Math.Max(0, _rvTotalCount - 1);
                _rvTotalSec = Math.Max(0, _rvTotalSec - r.Sec);
                _rvTotalCost = Math.Max(0, _rvTotalCost - r.Cost);
                if (r.Day == _day)
                {
                    _rvTodayCount = Math.Max(0, _rvTodayCount - 1);
                    _rvTodaySec = Math.Max(0, _rvTodaySec - r.Sec);
                    _rvTodayCost = Math.Max(0, _rvTodayCost - r.Cost);
                }
            }
            else
            {
                _riTotalCount = Math.Max(0, _riTotalCount - 1);
                _riTotalCost = Math.Max(0, _riTotalCost - r.Cost);
                if (r.Day == _day)
                {
                    _riTodayCount = Math.Max(0, _riTodayCount - 1);
                    _riTodayCost = Math.Max(0, _riTodayCost - r.Cost);
                }
            }
        }

        private void ApplyRemote(List<RemoteComfyItem> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                RemoteComfyItem it = items[i];
                if (it == null || string.IsNullOrEmpty(it.Path)) continue;
                string day = MediaDay(it.Mtime);
                if (it.Video)
                {
                    if (it.Sec <= 0.05 || it.Width <= 0 || it.Height <= 0) continue; // 元数据未探到，下次扫描重试
                    double cost = it.Sec * Price.VideoRate(it.Width, it.Height);
                    RemoteRec old;
                    if (_remoteVideos.TryGetValue(it.Path, out old))
                    {
                        if (old.Size == it.Size && Math.Abs(old.Mtime - it.Mtime) < 0.5) continue;
                        Unrecord(old, true);
                    }
                    RemoteRec rec = new RemoteRec();
                    rec.Path = it.Path; rec.Size = it.Size; rec.Mtime = it.Mtime; rec.Sec = it.Sec;
                    rec.W = it.Width; rec.H = it.Height; rec.Cost = cost; rec.Day = day;
                    _remoteVideos[it.Path] = rec;
                    _rvTotalCount++; _rvTotalSec += it.Sec; _rvTotalCost += cost;
                    if (day == _day) { _rvTodayCount++; _rvTodaySec += it.Sec; _rvTodayCost += cost; }
                    _dirty = true;
                }
                else
                {
                    double cost = Price.ImageRate;
                    RemoteRec old;
                    if (_remoteImages.TryGetValue(it.Path, out old))
                    {
                        if (old.Size == it.Size && Math.Abs(old.Mtime - it.Mtime) < 0.5) continue;
                        Unrecord(old, false);
                    }
                    RemoteRec rec = new RemoteRec();
                    rec.Path = it.Path; rec.Size = it.Size; rec.Mtime = it.Mtime; rec.Cost = cost; rec.Day = day;
                    _remoteImages[it.Path] = rec;
                    _riTotalCount++; _riTotalCost += cost;
                    if (day == _day) { _riTodayCount++; _riTodayCost += cost; }
                    _dirty = true;
                }
            }
        }

        private static void Probe(string path, out double sec, out int width, out int height)
        {
            sec = 0; width = 0; height = 0;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("ffprobe.exe",
                    "-v error -select_streams v:0 -show_entries format=duration:stream=width,height -of json \"" + path + "\"");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    if (outp.Length == 0) return;

                    Dictionary<string, object> root = null;
                    try { root = new JavaScriptSerializer().DeserializeObject(outp) as Dictionary<string, object>; }
                    catch { }
                    if (root == null) return;

                    object fmt, streams;
                    if (root.TryGetValue("format", out fmt) && fmt is Dictionary<string, object>)
                    {
                        object dur;
                        if (((Dictionary<string, object>)fmt).TryGetValue("duration", out dur) && dur != null)
                            double.TryParse(Convert.ToString(dur), NumberStyles.Float, CultureInfo.InvariantCulture, out sec);
                    }
                    if (root.TryGetValue("streams", out streams) && streams is object[])
                    {
                        foreach (object s in (object[])streams)
                        {
                            Dictionary<string, object> st = s as Dictionary<string, object>;
                            object h, w;
                            if (st != null)
                            {
                                if (st.TryGetValue("height", out h) && h != null) int.TryParse(Convert.ToString(h), out height);
                                if (st.TryGetValue("width", out w) && w != null) int.TryParse(Convert.ToString(w), out width);
                                if (height > 0 && width > 0) break;
                            }
                        }
                    }
                }
            }
            catch { }
        }
        private void RollDay(DateTime now)
        {
            string d = now.ToString("yyyy-MM-dd");
            if (d == _day) return;
            _day = d;
            _todayCount = 0; _todaySec = 0; _todayCost = 0;
            _imgTodayCount = 0; _imgTodayCost = 0;
            _rvTodayCount = 0; _rvTodaySec = 0; _rvTodayCost = 0;
            _riTodayCount = 0; _riTodayCost = 0;
            _dirty = true;
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(StatePath)) return;
                foreach (string raw in File.ReadAllLines(StatePath, Encoding.UTF8))
                {
                    if (raw.StartsWith("file\t", StringComparison.Ordinal)) { _seen.Add(raw.Substring(5)); continue; }
                    if (raw.StartsWith("img\t", StringComparison.Ordinal)) { _imageSeen.Add(raw.Substring(4)); continue; }
                    if (raw.StartsWith("rv\t", StringComparison.Ordinal))
                    {
                        string[] p = raw.Split('\t');
                        if (p.Length >= 9)
                        {
                            RemoteRec r = new RemoteRec();
                            r.Path = p[1];
                            long.TryParse(p[2], out r.Size);
                            double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out r.Mtime);
                            double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out r.Sec);
                            int.TryParse(p[5], out r.W); int.TryParse(p[6], out r.H);
                            double.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out r.Cost);
                            r.Day = p[8];
                            if (r.Path.Length > 0) _remoteVideos[r.Path] = r;
                        }
                        continue;
                    }
                    if (raw.StartsWith("ri\t", StringComparison.Ordinal))
                    {
                        string[] p = raw.Split('\t');
                        if (p.Length >= 6)
                        {
                            RemoteRec r = new RemoteRec();
                            r.Path = p[1];
                            long.TryParse(p[2], out r.Size);
                            double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out r.Mtime);
                            double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out r.Cost);
                            r.Day = p[5];
                            if (r.Path.Length > 0) _remoteImages[r.Path] = r;
                        }
                        continue;
                    }
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq), v = raw.Substring(eq + 1);
                    switch (k)
                    {
                        case "day": if (v.Length == 10) _day = v; break;
                        case "today_count": int.TryParse(v, out _todayCount); break;
                        case "total_count": int.TryParse(v, out _totalCount); break;
                        case "today_sec": ParseD(v, out _todaySec); break;
                        case "total_sec": ParseD(v, out _totalSec); break;
                        case "today_cost": ParseD(v, out _todayCost); break;
                        case "total_cost": ParseD(v, out _totalCost); break;
                        case "img_today_count": int.TryParse(v, out _imgTodayCount); break;
                        case "img_total_count": int.TryParse(v, out _imgTotalCount); break;
                        case "img_today_cost": ParseD(v, out _imgTodayCost); break;
                        case "img_total_cost": ParseD(v, out _imgTotalCost); break;
                        case "rv_today_count": int.TryParse(v, out _rvTodayCount); break;
                        case "rv_total_count": int.TryParse(v, out _rvTotalCount); break;
                        case "rv_today_sec": ParseD(v, out _rvTodaySec); break;
                        case "rv_total_sec": ParseD(v, out _rvTotalSec); break;
                        case "rv_today_cost": ParseD(v, out _rvTodayCost); break;
                        case "rv_total_cost": ParseD(v, out _rvTotalCost); break;
                        case "ri_today_count": int.TryParse(v, out _riTodayCount); break;
                        case "ri_total_count": int.TryParse(v, out _riTotalCount); break;
                        case "ri_today_cost": ParseD(v, out _riTodayCost); break;
                        case "ri_total_cost": ParseD(v, out _riTotalCost); break;
                    }
                }
            }
            catch { }
        }

        private static void ParseD(string v, out double d)
        {
            d = 0;
            double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }

        private void Save()
        {
            _lastSave = DateTime.Now;
            _dirty = false;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("day=" + _day);
                sb.AppendLine("today_count=" + _todayCount);
                sb.AppendLine("total_count=" + _totalCount);
                sb.AppendLine("today_sec=" + _todaySec.ToString("0.0", CultureInfo.InvariantCulture));
                sb.AppendLine("total_sec=" + _totalSec.ToString("0.0", CultureInfo.InvariantCulture));
                sb.AppendLine("today_cost=" + _todayCost.ToString("0.0000", CultureInfo.InvariantCulture));
                sb.AppendLine("total_cost=" + _totalCost.ToString("0.0000", CultureInfo.InvariantCulture));
                sb.AppendLine("img_today_count=" + _imgTodayCount);
                sb.AppendLine("img_total_count=" + _imgTotalCount);
                sb.AppendLine("img_today_cost=" + _imgTodayCost.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("img_total_cost=" + _imgTotalCost.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("rv_today_count=" + _rvTodayCount);
                sb.AppendLine("rv_total_count=" + _rvTotalCount);
                sb.AppendLine("rv_today_sec=" + _rvTodaySec.ToString("0.000", CultureInfo.InvariantCulture));
                sb.AppendLine("rv_total_sec=" + _rvTotalSec.ToString("0.000", CultureInfo.InvariantCulture));
                sb.AppendLine("rv_today_cost=" + _rvTodayCost.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("rv_total_cost=" + _rvTotalCost.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("ri_today_count=" + _riTodayCount);
                sb.AppendLine("ri_total_count=" + _riTotalCount);
                sb.AppendLine("ri_today_cost=" + _riTodayCost.ToString("0.000000", CultureInfo.InvariantCulture));
                sb.AppendLine("ri_total_cost=" + _riTotalCost.ToString("0.000000", CultureInfo.InvariantCulture));
                foreach (string f in _seen) sb.AppendLine("file\t" + f);
                foreach (string f in _imageSeen) sb.AppendLine("img\t" + f);
                foreach (RemoteRec r in _remoteVideos.Values)
                {
                    sb.AppendLine("rv\t" + r.Path + "\t" + r.Size.ToString(CultureInfo.InvariantCulture) +
                        "\t" + r.Mtime.ToString("0.000", CultureInfo.InvariantCulture) +
                        "\t" + r.Sec.ToString("0.000", CultureInfo.InvariantCulture) +
                        "\t" + r.W + "\t" + r.H +
                        "\t" + r.Cost.ToString("0.000000", CultureInfo.InvariantCulture) + "\t" + r.Day);
                }
                foreach (RemoteRec r in _remoteImages.Values)
                {
                    sb.AppendLine("ri\t" + r.Path + "\t" + r.Size.ToString(CultureInfo.InvariantCulture) +
                        "\t" + r.Mtime.ToString("0.000", CultureInfo.InvariantCulture) +
                        "\t" + r.Cost.ToString("0.000000", CultureInfo.InvariantCulture) + "\t" + r.Day);
                }
                File.WriteAllText(StatePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    // =====================================================================
    //  Strata 类服务会话探针（/metrics）：本机 Strata 8080、备机 Strata
    // =====================================================================
    internal sealed class StrataSessionProbe
    {
        private readonly string _url;
        private readonly string _key;
        private DateTime _lastPoll = DateTime.MinValue;
        private bool _up;
        private bool _hasStatus;
        private string _state = "";
        private string _phase = "";
        private string _model = "";
        private long _promptTokens, _generated, _maxTokens, _queued, _readDone, _readTotal;
        private double _elapsed, _tokPerS, _tokPerSMean, _prefillTokPerS, _readingEta;
        private bool _hasReadProgress;
        private double _readEstPct, _readSpeedTokS, _readEstTokens;
        private long _readLastActualDone;
        private double _readLastActualElapsed;
        private bool _readTracking;
        private readonly List<double> _readSamplesDone = new List<double>();
        private readonly List<double> _readSamplesElapsed = new List<double>();
        private readonly object _reqLock = new object();
        private readonly List<MayaRequest> _requests = new List<MayaRequest>();
        private readonly HashSet<string> _reqKeys = new HashSet<string>();

        // 备机硬件（/metrics.hardware / hardware_static）
        private bool _hasHardware;
        private double _hwCpu, _hwGpuUtil, _hwGpuTemp, _hwGpuPower, _hwDiskRead, _hwDiskWrite;
        private long _hwGpuMemUsed, _hwGpuMemTotal, _hwRamUsed, _hwRamTotal;
        private string _hwGpuName = "";
        private int _hwCores, _hwThreads;

        public StrataSessionProbe(string url, string key)
        {
            _url = (url ?? "").Trim().TrimEnd('/');
            _key = key ?? "";
        }

        public bool Up { get { return _up; } }
        public bool HasStatus { get { return _hasStatus; } }
        public bool Busy
        {
            get
            {
                return _up && (_state == "reading" || _state == "generating" || _state == "prefill" || _state == "decode");
            }
        }
        public string State { get { return _state; } }
        public string Phase { get { return _phase; } }
        public string Model { get { return _model; } }
        public long PromptTokens { get { return _promptTokens; } }
        public long Generated { get { return _generated; } }
        public long MaxTokens { get { return _maxTokens; } }
        public long Queued { get { return _queued; } }
        public long ReadDone { get { return _readDone; } }
        public long ReadTotal { get { return _readTotal; } }
        public double Elapsed { get { return _elapsed; } }
        public double TokPerS { get { return _tokPerS; } }
        public double TokPerSMean { get { return _tokPerSMean; } }
        public double PrefillTokPerS { get { return _prefillTokPerS; } }
        public double ReadingEta { get { return _readingEta; } }
        public double ReadEstPct { get { return _readEstPct; } }
        public double ReadSpeed { get { return _readSpeedTokS; } }
        public double ReadEstTokens { get { return _readEstTokens; } }
        public List<MayaRequest> Requests { get { lock (_reqLock) { return new List<MayaRequest>(_requests); } } }
        public bool HasHardware { get { return _hasHardware; } }
        public double HwCpu { get { return _hwCpu; } }
        public double HwGpuUtil { get { return _hwGpuUtil; } }
        public double HwGpuTemp { get { return _hwGpuTemp; } }
        public double HwGpuPower { get { return _hwGpuPower; } }
        public double HwDiskReadMBs { get { return _hwDiskRead; } }
        public double HwDiskWriteMBs { get { return _hwDiskWrite; } }
        public ulong HwGpuMemUsed { get { return (ulong)Math.Max(0, _hwGpuMemUsed); } }
        public ulong HwGpuMemTotal { get { return (ulong)Math.Max(0, _hwGpuMemTotal); } }
        public ulong HwRamUsed { get { return (ulong)Math.Max(0, _hwRamUsed); } }
        public ulong HwRamTotal { get { return (ulong)Math.Max(0, _hwRamTotal); } }
        public string HwGpuName { get { return _hwGpuName; } }
        public int HwCores { get { return _hwCores; } }
        public int HwThreads { get { return _hwThreads; } }

        public void Poll()
        {
            if (_url.Length == 0) return;
            DateTime now = DateTime.Now;
            double gap = _up ? 1.5 : 5.0;
            if ((now - _lastPoll).TotalSeconds < gap) return;
            _lastPoll = now;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_url + "/metrics");
                req.Timeout = _up ? 1200 : 600;
                req.ReadWriteTimeout = req.Timeout;
                req.Proxy = null;
                if (_key.Length > 0) req.Headers["Authorization"] = "Bearer " + _key;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> m = new JavaScriptSerializer().DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                    if (m == null) { _up = false; return; }
                    Dictionary<string, object> eng = Sub(m, "engine");
                    if (eng != null)
                    {
                        string mm = Str(eng, "model");
                        if (mm.Length > 0) _model = mm;
                    }
                    Dictionary<string, object> live = Sub(m, "live");
                    if (live != null)
                    {
                        _state = Str(live, "state").ToLowerInvariant();
                        _phase = Str(live, "phase");
                        _promptTokens = LngOf(live, "prompt_tokens");
                        _generated = LngOf(live, "generated");
                        _maxTokens = LngOf(live, "max_tokens");
                        _queued = LngOf(live, "queued");
                        _elapsed = DblOf(live, "elapsed_s");
                        _tokPerS = DblOf(live, "tok_s");
                        _tokPerSMean = DblOf(live, "tok_s_mean");
                        _prefillTokPerS = DblOf(live, "prefill_tok_s_mean");
                        object o;
                        bool gotRead = false, gotTotal = false;
                        if (live.TryGetValue("prompt_read", out o) && o != null) { _readDone = LngOf(live, "prompt_read"); gotRead = true; }
                        if (live.TryGetValue("prompt_total", out o) && o != null) { _readTotal = LngOf(live, "prompt_total"); gotTotal = true; }
                        if (gotRead && gotTotal && _readTotal > 0)
                            _hasReadProgress = true;
                        else
                        {
                            _hasReadProgress = false;
                            _readDone = 0; _readTotal = 0;
                        }
                    }
                    else
                    {
                        _hasReadProgress = false;
                    }
                    ParseRequests(m);
                    Dictionary<string, object> hw = Sub(m, "hardware");
                    if (hw != null)
                    {
                        _hwCpu = DblOf(hw, "cpu");
                        _hwGpuUtil = DblOf(hw, "gpu_util");
                        _hwGpuTemp = DblOf(hw, "gpu_temp");
                        _hwGpuPower = DblOf(hw, "gpu_power");
                        _hwGpuMemUsed = LngOf(hw, "gpu_mem_used");
                        _hwGpuMemTotal = LngOf(hw, "gpu_mem_total");
                        _hwRamUsed = LngOf(hw, "ram_used");
                        _hwRamTotal = LngOf(hw, "ram_total");
                        _hwDiskRead = DblOf(hw, "disk_read_mb");
                        _hwDiskWrite = DblOf(hw, "disk_write_mb");
                        _hasHardware = true;
                        Dictionary<string, object> hws = Sub(m, "hardware_static");
                        if (hws != null)
                        {
                            _hwGpuName = Str(hws, "gpu_name");
                            _hwCores = (int)LngOf(hws, "cores");
                            _hwThreads = (int)LngOf(hws, "threads");
                        }
                    }
                    else
                    {
                        _hasHardware = false;
                    }
                    _up = true;
                    _hasStatus = true;
                    bool lanReading = Busy && (_state == "reading" || _state == "prefill");
                    if (lanReading)
                    {
                        // 与本地 Strata 同一套估算：prompt_read 按块上报期间用最近真实样本的窗口速率外推已读 token/ETA，
                        // 不再直接用会随空闲秒数衰减的 prefill_tok_s_mean，也不把缓存前缀当新增读取 tokens。
                        long total = _readTotal > 0 ? _readTotal : _promptTokens;
                        bool actual = _hasReadProgress && _readDone > 0 && total > 0;
                        double elapsed = _elapsed > 0 ? _elapsed : 0;
                        double engineAvg = _prefillTokPerS > 0 ? _prefillTokPerS : 0;
                        if (actual)
                        {
                            long done = _readDone > total ? total : _readDone;
                            bool reset = !_readTracking || elapsed + 0.5 < _readLastActualElapsed || done < _readLastActualDone;
                            if (reset)
                            {
                                _readTracking = true;
                                _readSamplesDone.Clear();
                                _readSamplesElapsed.Clear();
                            }
                            if (_readSamplesDone.Count == 0 || done > _readSamplesDone[_readSamplesDone.Count - 1] + 0.5)
                            {
                                _readSamplesDone.Add((double)done);
                                _readSamplesElapsed.Add(elapsed);
                                if (_readSamplesDone.Count > 8)
                                {
                                    _readSamplesDone.RemoveAt(0);
                                    _readSamplesElapsed.RemoveAt(0);
                                }
                                _readLastActualDone = done;
                                _readLastActualElapsed = elapsed;
                            }
                            int ns = _readSamplesDone.Count;
                            double speed = 0;
                            if (ns >= 2)
                            {
                                int first = ns - 4;
                                if (first < 0) first = 0;
                                double dd = _readSamplesDone[ns - 1] - _readSamplesDone[first];
                                double de = _readSamplesElapsed[ns - 1] - _readSamplesElapsed[first];
                                if (de >= 1.0 && dd > 0) speed = dd / de;
                            }
                            if (speed <= 0 && engineAvg > 0) speed = engineAvg;
                            if (speed <= 0 && elapsed > 0.2) speed = (double)done / elapsed;
                            if (speed < 0) speed = 0;
                            _readSpeedTokS = speed;
                            double since = elapsed - (_readSamplesElapsed.Count > 0 ? _readSamplesElapsed[_readSamplesElapsed.Count - 1] : elapsed);
                            if (since < 0) since = 0;
                            double estTokens = _readLastActualDone + speed * since;
                            double cap = total > 0 ? Math.Max(1.0, total * 0.99) : 0;
                            if (estTokens > cap) estTokens = cap;
                            if (estTokens < _readLastActualDone) estTokens = _readLastActualDone;
                            _readEstTokens = estTokens;
                            _readEstPct = total > 0 ? estTokens / total : 0;
                            _readingEta = speed >= 1 ? Math.Max(0.0, ((double)total - estTokens) / speed) : 0;
                        }
                        else
                        {
                            _readSamplesDone.Clear(); _readSamplesElapsed.Clear();
                            double eta = SessionMath.EstimateReadingEta(_requests, total, elapsed);
                            double estTokens2 = 0;
                            if (eta > 0)
                            {
                                _readingEta = eta;
                                double estTotal = elapsed + eta;
                                double pct = estTotal > 0 ? elapsed / estTotal : 0;
                                if (pct < _readEstPct) pct = _readEstPct;
                                if (pct > 0.99) pct = 0.99;
                                _readEstPct = pct;
                                estTokens2 = total > 0 ? pct * total : 0;
                            }
                            else if (engineAvg >= 1 && elapsed > 0 && total > 0)
                            {
                                estTokens2 = Math.Min((double)total, engineAvg * elapsed);
                                double pct = estTokens2 / total;
                                if (pct < _readEstPct) { pct = _readEstPct; estTokens2 = pct * total; }
                                _readEstPct = pct;
                                _readingEta = Math.Max(0.0, ((double)total - estTokens2) / engineAvg);
                            }
                            else _readingEta = 0;
                            _readEstTokens = estTokens2;
                            _readSpeedTokS = engineAvg;
                        }
                        if (_readTotal <= 0) _readTotal = total;
                        if (_readEstPct < 0) _readEstPct = 0;
                        if (_readEstPct > 1) _readEstPct = 1;
                        if (_readingEta < 0) _readingEta = 0;
                        if (_readingEta > 3600) _readingEta = 3600;
                    }
                    else
                    {
                        _readDone = 0; _readTotal = 0; _readingEta = 0; _hasReadProgress = false;
                        _readEstPct = 0; _readSpeedTokS = 0; _readEstTokens = 0;
                        _readLastActualDone = 0; _readLastActualElapsed = 0; _readTracking = false;
                        _readSamplesDone.Clear(); _readSamplesElapsed.Clear();
                        if (!Busy)
                        {
                            _elapsed = 0; _tokPerS = 0; _tokPerSMean = 0;
                        }
                    }
                }
            }
            catch
            {
                _up = false;
                _hasHardware = false;
                _hasReadProgress = false;
                _state = ""; _phase = "";
                _promptTokens = _generated = _maxTokens = _queued = 0;
                _readDone = _readTotal = 0;
                _elapsed = 0; _tokPerS = 0; _tokPerSMean = 0; _prefillTokPerS = 0; _readingEta = 0;
            }
        }

        private void ParseRequests(Dictionary<string, object> m)
        {
            object arrObj;
            if (m == null || !m.TryGetValue("requests", out arrObj)) return;
            System.Collections.IList arr = arrObj as System.Collections.IList;
            if (arr == null) return;
            lock (_reqLock)
            {
            for (int i = 0; i < arr.Count; i++)
            {
                Dictionary<string, object> r = arr[i] as Dictionary<string, object>;
                if (r == null) continue;
                double t = DblOf(r, "time");
                if (t <= 0) continue;
                long pt = LngOf(r, "prompt_tokens");
                long ot = LngOf(r, "output_tokens");
                string key = t.ToString("F3", CultureInfo.InvariantCulture) + "|" + pt.ToString() + "|" + ot.ToString();
                if (_reqKeys.Contains(key)) continue;
                _reqKeys.Add(key);
                MayaRequest mr = new MayaRequest();
                mr.Time = t;
                mr.Duration = DblOf(r, "duration_s");
                mr.PromptMs = DblOf(r, "prompt_ms");
                mr.DecodeMs = DblOf(r, "decode_ms");
                mr.PromptTokens = pt;
                mr.Reused = LngOf(r, "reused");
                mr.OutputTokens = ot;
                mr.PromptTotal = LngOf(r, "prompt_total");
                mr.PromptRead = LngOf(r, "prompt_read");
                mr.DecodeTokS = DblOf(r, "decode_tok_s");
                mr.HitRate = DblOf(r, "hit_rate");
                mr.FirstTokenS = DblOf(r, "first_engine_token_s");
                mr.WrapupMs = DblOf(r, "wrapup_ms");
                mr.EngineGenerated = DblOf(r, "engine_generated");
                mr.DraftsOffered = DblOf(r, "drafts_offered");
                mr.DraftsAccepted = DblOf(r, "drafts_accepted");
                mr.Finish = Str(r, "finish");
                _requests.Add(mr);
            }
            if (_requests.Count > 1500)
            {
                _requests.Sort(delegate(MayaRequest a, MayaRequest b) { return a.Time.CompareTo(b.Time); });
                _requests.RemoveRange(0, _requests.Count - 1500);
                _reqKeys.Clear();
                for (int i = 0; i < _requests.Count; i++)
                {
                    MayaRequest r = _requests[i];
                    _reqKeys.Add(r.Time.ToString("F3", CultureInfo.InvariantCulture) + "|" +
                        r.PromptTokens.ToString() + "|" + r.OutputTokens.ToString());
                }
            }
            }
        }

        private static Dictionary<string, object> Sub(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v as Dictionary<string, object>;
            return null;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        private static double DblOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private static long LngOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            long l;
            if (long.TryParse(Convert.ToString(v), out l)) return l;
            double dd;
            if (double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out dd)) return (long)dd;
            return 0;
        }
    }

    // =====================================================================
    //  DSH 会话标题索引（~/.dsh/storages/session_projcache/sessions）
    // =====================================================================
    internal sealed class DshSessionStore
    {
        private sealed class DshSession
        {
            public string Path = "";
            public string FileBase = "";
            public string Title = "";
            public string Provider = "";
            public long TotalTokens;
            public double LastPromptAtMs;
            public string FirstText = "";
            public double Mtime;
        }

        private readonly string _dir;
        private readonly Dictionary<string, DshSession> _sessions = new Dictionary<string, DshSession>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastScan = DateTime.MinValue;
        private const double StaleSec = 7200.0;
        private const double MatchStaleSec = 21600.0;

        public DshSessionStore()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _dir = Path.Combine(home, ".dsh", "storages", "session_projcache", "sessions");
        }

        public void Refresh(DateTime now, bool force)
        {
            if (!force && (now - _lastScan).TotalSeconds < 4.0) return;
            _lastScan = now;
            try
            {
                if (!Directory.Exists(_dir)) return;
                List<FileInfo> files = new List<FileInfo>();
                foreach (string path in Directory.GetFiles(_dir, "*.json"))
                {
                    try { files.Add(new FileInfo(path)); } catch { }
                }
                files.Sort(delegate(FileInfo a, FileInfo b)
                {
                    return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
                });
                int limit = Math.Min(files.Count, 300);
                for (int i = 0; i < limit; i++)
                {
                    FileInfo fi = files[i];
                    string stamp = fi.LastWriteTimeUtc.Ticks.ToString() + "|" + fi.Length.ToString();
                    string old;
                    if (_stamps.TryGetValue(fi.FullName, out old) && old == stamp) continue;
                    _stamps[fi.FullName] = stamp;
                    DshSession ses = Parse(fi);
                    if (ses != null) _sessions[fi.FullName] = ses;
                }
            }
            catch { }
        }

        private DshSession Parse(FileInfo fi)
        {
            try
            {
                string text = File.ReadAllText(fi.FullName, Encoding.UTF8);
                Dictionary<string, object> root = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                Dictionary<string, object> rec = Sub(root, "record");
                Dictionary<string, object> rows = Sub(rec, "rows");
                if (rows == null) return null;
                DshSession ses = new DshSession();
                ses.Path = fi.FullName;
                ses.FileBase = Path.GetFileNameWithoutExtension(fi.Name);
                ses.Title = Str(Sub(rows, "title"), "val").Trim();
                Dictionary<string, object> sel = Sub(Sub(rows, "modelSelection"), "val");
                ses.Provider = Str(Sub(sel, "lastUsed"), "provider");
                Dictionary<string, object> tm = Sub(Sub(rows, "tokenMeasurement"), "val");
                Dictionary<string, object> anchor = Sub(tm, "anchor");
                ses.TotalTokens = LngOf(Sub(anchor, "usage"), "totalTokens");
                ses.LastPromptAtMs = DblOf(Sub(Sub(rows, "sessionListMetadata"), "val"), "lastPromptAt");
                Dictionary<string, object> ti = Sub(Sub(rows, "titleInput"), "val");
                ses.FirstText = Str(Sub(ti, "first"), "text").Trim();
                ses.Mtime = ToEpoch(fi.LastWriteTimeUtc);
                return ses;
            }
            catch { return null; }
        }

        private static Dictionary<string, object> Sub(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v as Dictionary<string, object>;
            return null;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        private static double DblOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private static long LngOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            long l;
            if (long.TryParse(Convert.ToString(v), out l)) return l;
            double dd;
            if (double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out dd)) return (long)dd;
            return 0;
        }

        private static double ToEpoch(DateTime t)
        {
            return (t.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            bool pendingSpace = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0) pendingSpace = true;
                    continue;
                }
                if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>按上下文 token 数匹配会话（最准，与 DSH 的 totalTokens 同量）；找不到返回 ""</summary>
        public string MatchTokens(long tokens, string provider)
        {
            if (tokens <= 0) return "";
            double now = ToEpoch(DateTime.Now);
            List<KeyValuePair<double, string>> cands = new List<KeyValuePair<double, string>>();
            foreach (DshSession s in _sessions.Values)
            {
                if (s.Title.Length == 0 || s.TotalTokens <= 0) continue;
                if (provider.Length > 0 && s.Provider.Length > 0 && s.Provider != provider) continue;
                if (now - s.Mtime > StaleSec) continue;
                double denom = Math.Max((double)s.TotalTokens, (double)tokens);
                if (denom <= 0) continue;
                double diff = Math.Abs((double)s.TotalTokens - tokens) / denom;
                if (diff < 0.05) cands.Add(new KeyValuePair<double, string>(diff, s.Title));
            }
            if (cands.Count == 0) return "";
            cands.Sort(delegate(KeyValuePair<double, string> a, KeyValuePair<double, string> b)
            {
                return a.Key.CompareTo(b.Key);
            });
            double best = cands[0].Key;
            if (best <= 0.0)
                return (cands.Count == 1 || cands[1].Key > 0.005) ? cands[0].Value : "";
            bool tight = best <= 0.01;
            bool clear = cands.Count < 2 || cands[1].Key > best * 2.0;
            return (tight && clear) ? cands[0].Value : "";
        }

        public string MatchTime(double epochSec, string provider)
        {
            if (epochSec <= 0) return "";
            double bestDiff = double.MaxValue, secondDiff = double.MaxValue;
            string bestTitle = "";
            int wideCount = 0;
            string wideTitle = "";
            foreach (DshSession s in _sessions.Values)
            {
                if (s.Title.Length == 0 || s.LastPromptAtMs <= 0) continue;
                if (provider.Length > 0 && s.Provider.Length > 0 && s.Provider != provider) continue;
                double diff = Math.Abs(s.LastPromptAtMs / 1000.0 - epochSec);
                if (diff < bestDiff) { secondDiff = bestDiff; bestDiff = diff; bestTitle = s.Title; }
                else if (diff < secondDiff) secondDiff = diff;
                if (diff <= 1800.0) { wideCount++; wideTitle = s.Title; }
            }
            if (bestDiff <= 300.0) return bestTitle;
            if (wideCount == 1) return wideTitle;
            return "";
        }

        public string MatchConv(string conv)
        {
            if (string.IsNullOrEmpty(conv)) return "";
            string cid = conv.Trim();
            if (!cid.StartsWith("session-", StringComparison.OrdinalIgnoreCase)) cid = "session-" + cid;
            string path = Path.Combine(_dir, cid + ".json");
            DshSession s;
            if (_sessions.TryGetValue(path, out s) && s.Title.Length > 0) return s.Title;
            return "";
        }

        public string MatchFirst(string text, string provider)
        {
            string key = Normalize(text);
            if (key.Length < 12) return "";
            double now = ToEpoch(DateTime.Now);
            string hit = "";
            int hits = 0;
            foreach (DshSession s in _sessions.Values)
            {
                if (s.Title.Length == 0 || s.FirstText.Length == 0) continue;
                if (provider.Length > 0 && s.Provider.Length > 0 && s.Provider != provider) continue;
                if (now - s.Mtime > MatchStaleSec) continue;
                string ft = Normalize(s.FirstText);
                if (ft.Length < 10) continue;
                int n = Math.Min(Math.Min(key.Length, ft.Length), 24);
                if (n > 0 && ft.Substring(0, n) == key.Substring(0, n))
                {
                    hits++;
                    if (hits > 1) return "";
                    hit = s.Title;
                }
            }
            return hits == 1 ? hit : "";
        }
    }

    // =====================================================================
    //  路由器排队信息（/_router/queue）
    // =====================================================================
    internal sealed class RouterQueueProbe
    {
        private readonly string _url;
        private readonly object _lock = new object();
        private DateTime _last = DateTime.MinValue;
        private int _waiting;
        private int _active;
        private readonly List<SessionQueueItem> _items = new List<SessionQueueItem>();

        public RouterQueueProbe(string url) { _url = url; }
        public int Waiting { get { lock (_lock) { return _waiting; } } }
        public int Active { get { lock (_lock) { return _active; } } }
        public List<SessionQueueItem> Items { get { lock (_lock) { return new List<SessionQueueItem>(_items); } } }

        public void Poll()
        {
            DateTime now = DateTime.Now;
            if ((now - _last).TotalMilliseconds < 900) return;
            _last = now;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_url);
                req.Timeout = 800;
                req.ReadWriteTimeout = 800;
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> d = new JavaScriptSerializer().DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                    if (d == null) return;
                    int waiting = (int)LngOf(d, "waiting");
                    int active = (int)LngOf(d, "active");
                    List<SessionQueueItem> items = new List<SessionQueueItem>();
                    object qObj;
                    if (d.TryGetValue("queue", out qObj))
                    {
                        System.Collections.IList arr = qObj as System.Collections.IList;
                        if (arr != null)
                        {
                            for (int i = 0; i < arr.Count; i++)
                            {
                                Dictionary<string, object> q = arr[i] as Dictionary<string, object>;
                                if (q == null) continue;
                                SessionQueueItem it = new SessionQueueItem();
                                it.Waited = DblOf(q, "waited");
                                it.Tokens = LngOf(q, "tokens");
                                it.Label = StrOf(q, "label");
                                it.First = StrOf(q, "first");
                                it.Conv = StrOf(q, "conv");
                                it.Sid = StrOf(q, "sid");
                                it.N = (int)LngOf(q, "n");
                                items.Add(it);
                            }
                        }
                    }
                    lock (_lock)
                    {
                        _waiting = waiting;
                        _active = active;
                        _items.Clear();
                        _items.AddRange(items);
                    }
                }
            }
            catch
            {
                lock (_lock)
                {
                    _waiting = 0;
                    _active = 0;
                    _items.Clear();
                }
            }
        }

        private static string StrOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        private static double DblOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private static long LngOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            long l;
            if (long.TryParse(Convert.ToString(v), out l)) return l;
            double dd;
            if (double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out dd)) return (long)dd;
            return 0;
        }
    }

    // =====================================================================
    //  采样线程
    // =====================================================================
    // =====================================================================
    //  备机 GPU 实际任务探测（SSH 只读采样）
    //  通过 SSH 在备机运行只读 Python 脚本，读取 nvidia-smi、Ollama /api/ps、
    //  ComfyUI /queue；不发送请求、不重启任何服务，也不改备机状态。
    // =====================================================================
    internal sealed class LanGpuProbe
    {
        internal sealed class GpuProc
        {
            public int Pid;
            public string Name = "";
            public string Kind = "";
            public double Sm = -1;
        }

        private sealed class Result
        {
            public DateTime At;
            public double GpuUtil, MemUsed, MemTotal, Temp, Power;
            public double Cpu = -1, RamUsed, RamTotal;
            public string GpuName = "";
            public List<GpuProc> Procs = new List<GpuProc>();
            public bool OllamaLoaded;
            public string OllamaModel = "";
            public bool ComfyUp;
            public int ComfyRunning, ComfyPending, ComfyPort;
            public GpuProc TopProc;
        }

        private const string ProbeScript = @"
import json, subprocess, urllib.request
def run(cmd, t=2.0):
    try:
        p = subprocess.run(cmd, capture_output=True, text=True, timeout=t)
        return p.stdout.strip()
    except Exception:
        return ''
def getj(url):
    try:
        with urllib.request.urlopen(url, timeout=0.8) as r:
            return json.loads(r.read().decode('utf-8', 'replace'))
    except Exception:
        return None
def smi(args, t=2.0):
    out = run(['nvidia-smi'] + args, t)
    if not out:
        out = run([r'C:\Windows\System32\nvidia-smi.exe'] + args, t)
    return out
out = {'ok': False}
qs = smi(['--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw', '--format=csv,noheader,nounits'], 1.5)
if qs:
    p = qs.splitlines()[0].split(',', 5)
    if len(p) >= 6:
        try:
            out['gpu_name'] = p[0].strip()
            out['gpu_util'] = float(p[1]); out['mem_used'] = float(p[2]); out['mem_total'] = float(p[3]); out['temp'] = float(p[4]); out['power'] = float(p[5]); out['ok'] = True
        except Exception:
            pass
full = {}
apps = smi(['--query-compute-apps=pid,process_name', '--format=csv,noheader'], 1.0)
for line in apps.splitlines():
    q = line.split(',', 1)
    if len(q) == 2 and q[0].strip().isdigit():
        full[int(q[0].strip())] = q[1].strip()
procs = []
seen = set()
pm = smi(['pmon', '-c', '1'], 1.2)
for line in pm.splitlines():
    p = line.split()
    if len(p) >= 9 and p[0].isdigit() and p[1].isdigit() and p[2] == 'C':
        pid = int(p[1])
        seen.add(pid)
        procs.append({'pid': pid, 'name': full.get(pid, ' '.join(p[9:])), 'sm': p[3]})
# fallback for known compute processes when pmon is slow/unavailable
for pid, name in full.items():
    if pid in seen:
        continue
    ln = name.lower()
    if any(k in ln for k in ('strata', 'ollama', 'llama', 'comfy', 'python', 'ffmpeg', 'ffprobe')):
        procs.append({'pid': pid, 'name': name, 'sm': '-'})
out['procs'] = procs
ps = getj('http://127.0.0.1:11434/api/ps')
if isinstance(ps, dict):
    ms = ps.get('models') or []
    if ms:
        out['ollama_loaded'] = True
        out['ollama_model'] = (ms[0].get('name') or ms[0].get('model') or '')
for port in (8188, 8001, 8189):
    q = getj('http://127.0.0.1:%d/queue' % port)
    if isinstance(q, dict) and ('queue_running' in q or 'queue_pending' in q):
        out['comfy_up'] = True; out['comfy_port'] = port
        out['comfy_running'] = len(q.get('queue_running') or [])
        out['comfy_pending'] = len(q.get('queue_pending') or [])
        break
try:
    import ctypes, time
    from ctypes import wintypes
    class FT(ctypes.Structure):
        _fields_ = [('lo', wintypes.DWORD), ('hi', wintypes.DWORD)]
    def ftv(x):
        return (x.hi << 32) | x.lo
    def stimes():
        i = FT(); k = FT(); u = FT()
        ctypes.windll.kernel32.GetSystemTimes(ctypes.byref(i), ctypes.byref(k), ctypes.byref(u))
        return ftv(i), ftv(k), ftv(u)
    i0, k0, u0 = stimes(); time.sleep(0.25); i1, k1, u1 = stimes()
    tot = (k1 - k0) + (u1 - u0); idle = i1 - i0
    out['cpu'] = round(100.0 * (tot - idle) / tot, 1) if tot > 0 else 0
    class MS(ctypes.Structure):
        _fields_ = [('dwLength', wintypes.DWORD), ('dwMemoryLoad', wintypes.DWORD), ('ullTotalPhys', ctypes.c_ulonglong), ('ullAvailPhys', ctypes.c_ulonglong), ('ullTotalPageFile', ctypes.c_ulonglong), ('ullAvailPageFile', ctypes.c_ulonglong), ('ullTotalVirtual', ctypes.c_ulonglong), ('ullAvailVirtual', ctypes.c_ulonglong), ('ullAvailExtendedVirtual', ctypes.c_ulonglong)]
    ms = MS(); ms.dwLength = ctypes.sizeof(MS)
    ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(ms))
    out['ram_used'] = ms.ullTotalPhys - ms.ullAvailPhys; out['ram_total'] = ms.ullTotalPhys
except Exception:
    pass
print(json.dumps(out))
";

        private readonly string _host;
        private readonly string _user = "Administrator";
        private readonly string _python = @"C:\Python314\python.exe";
        private readonly string _keyPath;
        private readonly object _lock = new object();
        private bool _fetching;
        private Result _pending;
        private DateTime _lastPoll = DateTime.MinValue;
        private DateTime _lastOk = DateTime.MinValue;
        private string _lastLogSig = "";
        private DateTime _lastFailLog = DateTime.MinValue;
        private bool _loggedStart;

        public bool Valid { get; private set; }
        public DateTime At { get; private set; }
        public double GpuUtil { get; private set; }
        public double GpuMemUsed { get; private set; }
        public double GpuMemTotal { get; private set; }
        public double GpuTemp { get; private set; }
        public double GpuPower { get; private set; }
        public double Cpu { get; private set; }
        public double RamUsed { get; private set; }
        public double RamTotal { get; private set; }
        public string GpuName { get; private set; }
        public List<GpuProc> Procs = new List<GpuProc>();
        public GpuProc TopProc;
        public bool OllamaLoaded { get; private set; }
        public string OllamaModel { get; private set; }
        public bool ComfyUp { get; private set; }
        public int ComfyRunning { get; private set; }
        public int ComfyPending { get; private set; }
        public int ComfyPort { get; private set; }

        public LanGpuProbe(string lanUrl)
        {
            _host = "";
            OllamaModel = "";
            GpuName = "";
            Cpu = -1;
            try
            {
                Uri u = new Uri(lanUrl);
                _host = u.Host;
            }
            catch { }
            _keyPath = "";
            try
            {
                string kp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "id_ed25519");
                if (File.Exists(kp)) _keyPath = kp;
            }
            catch { }
        }

        public void Poll()
        {
            if (string.IsNullOrEmpty(_host)) return;
            DateTime now = DateTime.Now;
            Result r = null;
            lock (_lock)
            {
                if (_pending != null)
                {
                    r = _pending;
                    _pending = null;
                }
            }
            if (r != null && (now - r.At).TotalSeconds <= 60.0) Apply(r);
            if (Valid && (now - _lastOk).TotalSeconds > 90.0) Valid = false;

            if ((now - _lastPoll).TotalMilliseconds < 2500.0) return;
            bool start = false;
            lock (_lock)
            {
                if (!_fetching)
                {
                    _fetching = true;
                    start = true;
                }
            }
            if (!start) return;
            _lastPoll = now;
            ThreadPool.QueueUserWorkItem(delegate { Fetch(); });
        }

        private void Fetch()
        {
            Result r = null;
            string why = "";
            string output = "";
            string err = "";
            int exitCode = -1;
            bool timedOut = false;
            if (!_loggedStart)
            {
                _loggedStart = true;
                Log.Write("LAN GPU probe: first fetch host=" + _host + " key=" + (_keyPath.Length > 0 ? "yes" : "no"));
            }
            try
            {
                string ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
                if (!File.Exists(ssh)) ssh = "ssh";
                string args = "-o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new -o LogLevel=ERROR ";
                if (!string.IsNullOrEmpty(_keyPath)) args += "-i \"" + _keyPath + "\" ";
                args += "\"" + _user + "@" + _host + "\" \"" + _python + " -\"";
                ProcessStartInfo psi = new ProcessStartInfo(ssh, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.Start();
                    int finished = 0;
                    System.Threading.Timer wd = new System.Threading.Timer(delegate
                    {
                        if (Interlocked.CompareExchange(ref finished, 0, 0) == 0)
                        {
                            try { p.Kill(); } catch { }
                        }
                    }, null, 16000, Timeout.Infinite);
                    try
                    {
                        p.StandardInput.Write(ProbeScript);
                        p.StandardInput.Close();
                    }
                    catch { }
                    Thread ro = new Thread(delegate()
                    {
                        try { output = p.StandardOutput.ReadToEnd(); } catch { }
                    });
                    Thread re = new Thread(delegate()
                    {
                        try { err = p.StandardError.ReadToEnd(); } catch { }
                    });
                    ro.IsBackground = true; re.IsBackground = true;
                    ro.Start(); re.Start();
                    if (!p.WaitForExit(15000))
                    {
                        timedOut = true;
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(1000); } catch { }
                    }
                    Interlocked.Exchange(ref finished, 1);
                    try { wd.Dispose(); } catch { }
                    ro.Join(500); re.Join(500);
                    try { exitCode = p.ExitCode; } catch { }
                }
                r = Parse(output);
            }
            catch (Exception ex) { r = null; why = ex.GetType().Name + ": " + ex.Message; }
            if (r == null && (DateTime.Now - _lastFailLog).TotalSeconds > 30.0)
            {
                _lastFailLog = DateTime.Now;
                string head = output.Length > 120 ? output.Substring(0, 120) : output;
                string eh = err.Length > 160 ? err.Substring(0, 160) : err;
                Log.Write("LAN GPU probe fail: " + why + " timeout=" + timedOut + " exit=" + exitCode +
                    " outLen=" + output.Length + " err=" + eh.Replace('\n', ' ').Replace('\r', ' ') +
                    " head=" + head.Replace('\n', ' ').Replace('\r', ' '));
            }
            lock (_lock)
            {
                if (r != null) _pending = r;
                _fetching = false;
            }
        }

        private static string S(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        private static bool B(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null)
            {
                string s = Convert.ToString(v);
                return s.Equals("True", StringComparison.OrdinalIgnoreCase) || s == "1";
            }
            return false;
        }

        private static double N(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return 0;
            double r;
            return double.TryParse(Convert.ToString(v), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0;
        }

        private Result Parse(string output)
        {
            if (string.IsNullOrEmpty(output)) return null;
            Dictionary<string, object> root = null;
            try
            {
                int brace = output.IndexOf('{');
                string json = brace >= 0 ? output.Substring(brace).Trim() : output.Trim();
                root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            }
            catch { return null; }
            if (root == null || !B(root, "ok")) return null;
            Result r = new Result();
            r.At = DateTime.Now;
            r.GpuUtil = N(root, "gpu_util");
            r.MemUsed = N(root, "mem_used") * 1048576.0;
            r.MemTotal = N(root, "mem_total") * 1048576.0;
            r.Temp = N(root, "temp");
            r.Power = N(root, "power");
            r.GpuName = S(root, "gpu_name");
            r.Cpu = -1;
            object cv;
            if (root.TryGetValue("cpu", out cv) && cv != null) r.Cpu = N(root, "cpu");
            r.RamUsed = N(root, "ram_used");
            r.RamTotal = N(root, "ram_total");
            r.OllamaLoaded = B(root, "ollama_loaded");
            r.OllamaModel = S(root, "ollama_model");
            r.ComfyUp = B(root, "comfy_up");
            r.ComfyRunning = (int)Math.Round(N(root, "comfy_running"));
            r.ComfyPending = (int)Math.Round(N(root, "comfy_pending"));
            r.ComfyPort = (int)Math.Round(N(root, "comfy_port"));
            object arrObj;
            if (root.TryGetValue("procs", out arrObj))
            {
                object[] arr = arrObj as object[];
                if (arr != null)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> pd = arr[i] as Dictionary<string, object>;
                        if (pd == null) continue;
                        GpuProc p = new GpuProc();
                        p.Pid = (int)Math.Round(N(pd, "pid"));
                        p.Name = S(pd, "name");
                        if (p.Name.Length == 0) continue;
                        string sms = S(pd, "sm");
                        double sm;
                        p.Sm = double.TryParse(sms, NumberStyles.Float, CultureInfo.InvariantCulture, out sm) ? sm : -1;
                        string ln = p.Name.ToLowerInvariant();
                        if (ln.Contains("strata")) p.Kind = "strata";
                        else if (ln.Contains("ollama") || ln.Contains("llama")) p.Kind = "ollama";
                        else if (ln.Contains("comfy")) p.Kind = "comfy";
                        else if (ln.Contains("ffmpeg") || ln.Contains("ffprobe")) p.Kind = "ffmpeg";
                        else if (ln.Contains("python")) p.Kind = "python";
                        else p.Kind = "other";
                        r.Procs.Add(p);
                    }
                }
            }
            // pmon 能给出每进程利用率时取最高的；否则调用方结合整体 GPU 利用率判断
            GpuProc top = null;
            for (int i = 0; i < r.Procs.Count; i++)
            {
                GpuProc p = r.Procs[i];
                if (p.Sm >= 0.5 && (top == null || p.Sm > top.Sm)) top = p;
            }
            r.TopProc = top;
            return r;
        }

        private void Apply(Result r)
        {
            GpuUtil = r.GpuUtil;
            GpuMemUsed = r.MemUsed;
            GpuMemTotal = r.MemTotal;
            GpuTemp = r.Temp;
            GpuPower = r.Power;
            GpuName = r.GpuName;
            Cpu = r.Cpu;
            RamUsed = r.RamUsed;
            RamTotal = r.RamTotal;
            Procs = r.Procs;
            TopProc = r.TopProc;
            OllamaLoaded = r.OllamaLoaded;
            OllamaModel = r.OllamaModel;
            ComfyUp = r.ComfyUp;
            ComfyRunning = r.ComfyRunning;
            ComfyPending = r.ComfyPending;
            ComfyPort = r.ComfyPort;
            At = r.At;
            _lastOk = DateTime.Now;
            Valid = true;
            StringBuilder sig = new StringBuilder();
            sig.Append(OllamaLoaded ? ("ollama:" + OllamaModel) : "ollama:-");
            sig.Append(" comfy:").Append(ComfyUp ? (ComfyRunning + "/" + ComfyPending) : "-");
            sig.Append(" procs:");
            for (int i = 0; i < Procs.Count; i++)
                sig.Append(' ').Append(Procs[i].Kind).Append(':').Append(Procs[i].Name);
            string s = sig.ToString();
            if (s != _lastLogSig)
            {
                _lastLogSig = s;
                StringBuilder lg = new StringBuilder(120);
                lg.Append("LAN GPU probe: gpu=").Append(GpuUtil.ToString("0")).Append("% vram=")
                  .Append((GpuMemUsed / 1073741824.0).ToString("0.0")).Append('/')
                  .Append((GpuMemTotal / 1073741824.0).ToString("0.0")).Append("G");
                if (Cpu >= 0) lg.Append(" cpu=").Append(Cpu.ToString("0.0")).Append("%");
                if (OllamaLoaded)
                {
                    string on = OllamaModel ?? "";
                    int si = on.LastIndexOf('/');
                    if (si >= 0 && si + 1 < on.Length) on = on.Substring(si + 1);
                    lg.Append(" ollama=").Append(on);
                }
                if (ComfyUp) lg.Append(" comfy=").Append(ComfyRunning).Append('/').Append(ComfyPending);
                if (Procs.Count > 0)
                {
                    lg.Append(" procs=");
                    for (int i = 0; i < Procs.Count; i++)
                    {
                        if (i > 0) lg.Append(',');
                        string pn = Procs[i].Name ?? "";
                        int ps = pn.LastIndexOf('\\');
                        if (ps >= 0 && ps + 1 < pn.Length) pn = pn.Substring(ps + 1);
                        lg.Append(Procs[i].Kind).Append(':').Append(pn);
                    }
                }
                Log.Write(lg.ToString());
            }
        }

        public GpuProc FindProc(string kind)
        {
            for (int i = 0; i < Procs.Count; i++)
                if (Procs[i].Kind == kind) return Procs[i];
            return null;
        }

        /// <summary>GPU 正在跑的那个计算进程：优先用 pmon 的 sm 利用率，否则按进程类型兜底。</summary>
        public GpuProc ActiveProc()
        {
            if (TopProc != null) return TopProc;
            if (GpuUtil < 3.0) return null;
            for (int i = 0; i < Procs.Count; i++)
            {
                string k = Procs[i].Kind;
                if (k == "ollama" || k == "comfy" || k == "python" || k == "ffmpeg" || k == "other")
                    return Procs[i];
            }
            return null;
        }
    }

    // =====================================================================
    //  硬件使用关键日志：只记录任务切换、高负载阈值和低频摘要；
    //  独立文件 hardware.log，单文件 256KB、保留 1 个备份，避免日志膨胀。
    // =====================================================================
    internal static class HardwareUseLog
    {
        private const long MaxBytes = 256 * 1024;
        private static readonly object Sync = new object();
        private static string _path;
        private static string _lanKey, _localKey;
        private static DateTime _lanSummary = DateTime.MinValue, _localSummary = DateTime.MinValue;
        private static bool _lanTempHot, _lanCpuHot, _lanRamHot;
        private static bool _localTempHot, _localCpuHot, _localRamHot;
        private static DateTime _lanTempAt, _lanCpuAt, _lanRamAt;
        private static DateTime _localTempAt, _localCpuAt, _localRamAt;

        private static string N0(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }
        private static string N1(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }
        private static string Gb(ulong b) { return (b / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture); }

        private static string Short(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int slash = s.LastIndexOfAny(new char[] { '/', '\\' });
            if (slash >= 0 && slash + 1 < s.Length) s = s.Substring(slash + 1);
            if (s.Length > max) s = s.Substring(0, max) + "…";
            return s;
        }

        private static string LanHw(Snapshot s)
        {
            if (!s.LanHwOk) return " hw=offline";
            StringBuilder b = new StringBuilder(96);
            b.Append(" gpu=").Append(N0(s.LanGpuUtil)).Append("% vram=")
             .Append(Gb(s.LanGpuMemUsed)).Append('/').Append(Gb(s.LanGpuMemTotal)).Append("G temp=")
             .Append(N0(s.LanGpuTemp)).Append("C pwr=").Append(N0(s.LanGpuPower)).Append("W cpu=")
             .Append(N1(s.LanCpu)).Append("% ram=").Append(Gb(s.LanRamUsed)).Append('/').Append(Gb(s.LanRamTotal)).Append("G");
            return b.ToString();
        }

        private static string LocalHw(Snapshot s)
        {
            StringBuilder b = new StringBuilder(96);
            if (s.Gpus != null && s.Gpus.Length > 0)
            {
                GpuData g = s.Gpus[0];
                b.Append(" gpu=").Append(N0(g.Util)).Append("% vram=")
                 .Append(Gb(g.MemUsed)).Append('/').Append(Gb(g.MemTotal)).Append("G temp=")
                 .Append(g.Temp).Append("C pwr=").Append(N0(g.Power)).Append("W");
            }
            b.Append(" cpu=").Append(N1(s.CpuTotal)).Append("%");
            if (s.MemTotal > 0)
            {
                ulong used = s.MemTotal > s.MemAvail ? s.MemTotal - s.MemAvail : 0;
                double pct = 100.0 * used / s.MemTotal;
                b.Append(" ram=").Append(Gb(used)).Append('/').Append(Gb(s.MemTotal)).Append("G(").Append(N0(pct)).Append("%)");
            }
            return b.ToString();
        }

        public static void Update(Snapshot s)
        {
            if (s == null) return;
            DateTime now = DateTime.Now;
            lock (Sync)
            {
                // ---- 备机 ----
                SessionBackend lb = s.SessLanB;
                string lanKey, lanDetail = "";
                bool lanActive = false;
                if (lb == null)
                {
                    lanKey = "none";
                }
                else if (!lb.Up)
                {
                    lanKey = "offline";
                }
                else if (!string.IsNullOrEmpty(lb.TaskKind))
                {
                    string nm = lb.Name == null ? "" : lb.Name;
                    if (nm.StartsWith("备机 ")) nm = nm.Substring(3);
                    string modelPart = "";
                    if (lb.TaskKind == "ollama" || lb.TaskKind == "gpu")
                    {
                        string model = Short(lb.Model, 28);
                        if (model.Length > 0) modelPart = ":" + model;
                    }
                    lanKey = "x:" + lb.TaskKind + ":" + nm + modelPart + ":" + (lb.Busy ? "busy" : "idle");
                    lanActive = lb.Busy;
                    string extra = lb.CustomDetail.Length > 0 ? lb.CustomDetail : lb.CustomProgress;
                    lanDetail = (lb.CustomState == null ? "" : lb.CustomState) +
                                (extra.Length > 0 ? " " + extra : "");
                }
                else
                {
                    lanKey = "strata:" + Short(lb.Model, 28) + ":" + (lb.Busy ? "busy" : "idle");
                    lanActive = lb.Busy;
                    lanDetail = lb.Busy ? (lb.Reading ? "读词" : "生成") : "空闲";
                }
                if (_lanKey != lanKey)
                {
                    if (_lanKey == null) Write("LAN init " + lanKey + " " + lanDetail + LanHw(s));
                    else Write("LAN " + _lanKey + " -> " + lanKey + " " + lanDetail + LanHw(s));
                    _lanKey = lanKey;
                    _lanSummary = now;
                }
                else if (lanActive && (now - _lanSummary).TotalSeconds >= 120.0)
                {
                    Write("LAN " + lanKey + " " + lanDetail + LanHw(s));
                    _lanSummary = now;
                }
                if (s.LanHwOk)
                {
                    if (s.LanGpuTemp >= 80 && !_lanTempHot)
                    {
                        _lanTempHot = true;
                        if ((now - _lanTempAt).TotalSeconds >= 300.0)
                        {
                            _lanTempAt = now;
                            Write("LAN HOT temp=" + N0(s.LanGpuTemp) + "C task=" + lanKey + LanHw(s));
                        }
                    }
                    else if (s.LanGpuTemp < 76) _lanTempHot = false;
                    if (s.LanCpu >= 90 && !_lanCpuHot)
                    {
                        _lanCpuHot = true;
                        if ((now - _lanCpuAt).TotalSeconds >= 300.0)
                        {
                            _lanCpuAt = now;
                            Write("LAN HOT cpu=" + N1(s.LanCpu) + "% task=" + lanKey + LanHw(s));
                        }
                    }
                    else if (s.LanCpu < 85) _lanCpuHot = false;
                    double lanRamPct = s.LanRamTotal > 0 ? 100.0 * s.LanRamUsed / s.LanRamTotal : 0;
                    if (lanRamPct >= 90 && !_lanRamHot)
                    {
                        _lanRamHot = true;
                        if ((now - _lanRamAt).TotalSeconds >= 300.0)
                        {
                            _lanRamAt = now;
                            Write("LAN HOT ram=" + N0(lanRamPct) + "% task=" + lanKey + LanHw(s));
                        }
                    }
                    else if (lanRamPct < 85) _lanRamHot = false;
                }
                else
                {
                    _lanTempHot = _lanCpuHot = _lanRamHot = false;
                }

                // ---- 本机 ----
                string localTask = "空闲";
                if (s.ComfyExecuting || s.ComfyRunning > 0) localTask = "ComfyUI";
                else if (s.MayaBusy) localTask = "DeepSeek";
                else if (s.LocalBusy) localTask = "Strata";
                double localGpu = s.Gpus != null && s.Gpus.Length > 0 ? s.Gpus[0].Util : 0;
                bool localActive = localTask != "空闲" || localGpu >= 10;
                if (_localKey != localTask)
                {
                    string trans = _localKey == null ? ("init " + localTask) : (_localKey + " -> " + localTask);
                    Write("LOCAL " + trans + LocalHw(s));
                    _localKey = localTask;
                    _localSummary = now;
                }
                else if (localActive && (now - _localSummary).TotalSeconds >= 300.0)
                {
                    Write("LOCAL " + localTask + LocalHw(s));
                    _localSummary = now;
                }
                if (s.Gpus != null && s.Gpus.Length > 0)
                {
                    int temp = s.Gpus[0].Temp;
                    if (temp >= 80 && !_localTempHot)
                    {
                        _localTempHot = true;
                        if ((now - _localTempAt).TotalSeconds >= 300.0)
                        {
                            _localTempAt = now;
                            Write("LOCAL HOT temp=" + temp + "C task=" + localTask + LocalHw(s));
                        }
                    }
                    else if (temp < 75) _localTempHot = false;
                }
                else _localTempHot = false;
                if (s.CpuTotal >= 90 && !_localCpuHot)
                {
                    _localCpuHot = true;
                    if ((now - _localCpuAt).TotalSeconds >= 300.0)
                    {
                        _localCpuAt = now;
                        Write("LOCAL HOT cpu=" + N1(s.CpuTotal) + "% task=" + localTask + LocalHw(s));
                    }
                }
                else if (s.CpuTotal < 85) _localCpuHot = false;
                double localRamPct = s.MemTotal > 0 ? 100.0 * (s.MemTotal - s.MemAvail) / s.MemTotal : 0;
                if (localRamPct >= 90 && !_localRamHot)
                {
                    _localRamHot = true;
                    if ((now - _localRamAt).TotalSeconds >= 300.0)
                    {
                        _localRamAt = now;
                        Write("LOCAL HOT ram=" + N0(localRamPct) + "% task=" + localTask + LocalHw(s));
                    }
                }
                else if (localRamPct < 85) _localRamHot = false;
            }
        }

        private static void Write(string msg)
        {
            try
            {
                if (_path == null) _path = Path.Combine(AppPaths.DataDir, "hardware.log");
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                FileInfo fi = new FileInfo(_path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    string bak = _path + ".1";
                    try
                    {
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(_path, bak);
                    }
                    catch { }
                }
                File.AppendAllText(_path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }

    // =====================================================================
    //  可选 SSH 本地端口转发：备机新 Strata 终端只监听/放行备机 loopback 时，
    //  监控在本机拉起 ssh -N -L 127.0.0.1:<本地端口>:127.0.0.1:<远端端口>，
    //  HTTP 探针走本地隧道；GPU/ComfyUI 的 SSH 仍直连原 LanUrl 的备机地址。
    //  配置格式 lanforward=本地端口:备机IP:远端端口，例如 18083:192.168.50.213:8082。
    // =====================================================================
    internal sealed class SshForwarder
    {
        private readonly int _localPort, _remotePort;
        private readonly string _host = "";
        private Process _proc;
        private DateTime _nextStart = DateTime.MinValue;
        private DateTime _lastErrLog = DateTime.MinValue;

        public SshForwarder(string spec)
        {
            string s = spec == null ? "" : spec.Trim();
            string[] p = s.Split(':');
            if (p.Length == 3 && p[1].Trim().Length > 0)
            {
                int lp = 0, rp = 0;
                if (int.TryParse(p[0].Trim(), out lp) && int.TryParse(p[2].Trim(), out rp)
                    && lp > 0 && lp < 65536 && rp > 0 && rp < 65536)
                {
                    _localPort = lp; _remotePort = rp; _host = p[1].Trim();
                }
            }
        }

        public static bool TryParseLocalPort(string spec, out int port)
        {
            port = 0;
            string s = spec == null ? "" : spec.Trim();
            string[] p = s.Split(':');
            if (p.Length != 3 || p[1].Trim().Length == 0) return false;
            int lp = 0, rp = 0;
            if (!int.TryParse(p[0].Trim(), out lp) || !int.TryParse(p[2].Trim(), out rp)) return false;
            if (lp <= 0 || lp >= 65536 || rp <= 0 || rp >= 65536) return false;
            port = lp;
            return true;
        }

        public bool Wanted { get { return _host.Length > 0; } }
        public int LocalPort { get { return _localPort; } }

        private static bool PortOpen(int port)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect("127.0.0.1", port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(150)) return false;
                    c.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        public void Ensure()
        {
            if (!Wanted) return;
            try
            {
                if (_proc != null && !_proc.HasExited) return;
                if (_proc != null) { try { _proc.Dispose(); } catch { } _proc = null; _nextStart = DateTime.Now.AddSeconds(2); }
                // 端口已经有人监听（例如上次监控被强制结束时留下的同一转发）：直接复用，别重复拉起冲突另一个 ssh。
                if (PortOpen(_localPort)) return;
                DateTime now = DateTime.Now;
                if (now < _nextStart) return;
                _nextStart = now.AddSeconds(4);
                string ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
                if (!File.Exists(ssh)) ssh = "ssh";
                string key = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "id_ed25519");
                string args = "-N -L 127.0.0.1:" + _localPort + ":127.0.0.1:" + _remotePort +
                    " -o BatchMode=yes -o ExitOnForwardFailure=yes -o ServerAliveInterval=15 -o ServerAliveCountMax=3" +
                    " -o StrictHostKeyChecking=accept-new -o LogLevel=ERROR";
                if (File.Exists(key)) args += " -i \"" + key + "\"";
                args += " Administrator@" + _host;
                ProcessStartInfo psi = new ProcessStartInfo(ssh, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                _proc = Process.Start(psi);
                if (_proc != null) Log.Write("LAN HTTP forward started: 127.0.0.1:" + _localPort + " -> " + _host + ":" + _remotePort + " pid=" + _proc.Id);
            }
            catch (Exception ex)
            {
                if ((DateTime.Now - _lastErrLog).TotalSeconds > 30)
                {
                    _lastErrLog = DateTime.Now;
                    string msg = ex.Message ?? "";
                    if (msg.Length > 120) msg = msg.Substring(0, 120);
                    Log.Write("LAN HTTP forward start failed: " + msg);
                }
            }
        }

        public void Stop()
        {
            try
            {
                if (_proc != null && !_proc.HasExited)
                {
                    _proc.Kill();
                    try { _proc.WaitForExit(1000); } catch { }
                }
            }
            catch { }
            try { if (_proc != null) _proc.Dispose(); } catch { }
            _proc = null;
        }
    }

    internal sealed class Sampler : IDisposable
    {
        private volatile Snapshot _current = Snapshot.Empty();
        private Thread _thread;
        private volatile bool _running;
        private int _interval = 1000;

        private readonly CpuMeter _cpu = new CpuMeter();
        private readonly GpuMeter _gpu;

        public Sampler(bool preferSmi) { _gpu = new GpuMeter(preferSmi); }
        private readonly IoMeter _io = new IoMeter();
        private readonly StrataMeter _strata = new StrataMeter();
        private readonly ComfyMeter _comfy = new ComfyMeter();
        private LanProbe _lan;
        private MayaMeter _maya;
        private VideoMeter _video;
        private readonly DshSessionStore _titles = new DshSessionStore();
        private RouterQueueProbe _routerQueue;
        private StrataSessionProbe _lanSess;
        private LanGpuProbe _lanGpu;
        private int _lanPollBusy, _lanSessPollBusy, _mayaPollBusy, _comfyPollBusy, _strataPollBusy, _routerPollBusy, _videoPollBusy;
        private struct PhaseSample { public DateTime T; public int Phase; }
        private readonly List<PhaseSample> _phaseHist = new List<PhaseSample>();
        private DateTime _lastSlowLog = DateTime.MinValue;
        private DateTime _lastStageLog = DateTime.MinValue;

        private void StageCheck(Stopwatch sw, ref long lastMs, string name)
        {
            long now = sw.ElapsedMilliseconds;
            if (now - lastMs > 1200 && (DateTime.Now - _lastStageLog).TotalSeconds > 5.0)
            {
                _lastStageLog = DateTime.Now;
                Log.Write("Sampler stage " + name + " " + (now - lastMs) + "ms");
            }
            lastMs = now;
        }

        private sealed class LiveTracker
        {
            public readonly List<SessionSeg> Segs = new List<SessionSeg>();
            public string Phase = "";
            public DateTime SegStart = DateTime.MinValue;
            public string StallSig = "";
            public DateTime StallSince = DateTime.MinValue;
            public double LastElapsed = -1;   // 识别连续忙碌时切到了新请求
            public long LastGenerated = -1;
            public long LastPromptTokens = -1;
        }

        private sealed class BackendLive
        {
            public string Source = "";
            public string Label = "";
            public string Model = "";
            public string Provider = "";
            public string FallbackTitle = "";
            public bool Up, Busy;
            public string State = "", Phase = "";
            public double Elapsed, TokPerS, TokPerSMean, PrefillTokPerS, ReadingEta;
            public double ReadEstPct, ReadSpeed, ReadEstTokens;
            public double RecentDecodeMean, LastDecodeTokS, LastTtftS;
            public int RecentCount;
            public long PromptTokens, ReadDone, ReadTotal, Generated, MaxTokens, Queued;
            public List<MayaRequest> Requests;
        }

        private readonly LiveTracker _liveMaya = new LiveTracker();
        private readonly LiveTracker _liveLan = new LiveTracker();
        private const string MayaProvider = "deepseek-iq2-local";
        private const string StrataProvider = "strata-local";

        /// <summary>ComfyUI 视频输出目录</summary>
        public string VideoDir = "";
        public string ComfyLog = "";

        /// <summary>局域网 Strata 地址（形如 http://192.168.1.10:8080），空则不监控</summary>
        public string LanUrl = "";
        public string LanKey = "";
        public string LanComfyOut = "";
        public string LanFfprobe = "";
        public string LanForward = "";
        private SshForwarder _lanForwarder;
        private RemoteComfyProbe _remoteComfy;
        /// <summary>备机 HTTP 探针实际地址：配置了 lanforward 时走本地 SSH 转发端口，SSH/GPU 探针仍用原 LanUrl 主机。</summary>
        public string EffectiveLanHttpUrl
        {
            get
            {
                int lp;
                if (SshForwarder.TryParseLocalPort(LanForward, out lp)) return "http://127.0.0.1:" + lp;
                return LanUrl;
            }
        }
        /// <summary>本地 DeepSeek 模型（Delta serve_ds41）地址，空则不监控</summary>
        public string MayaUrl = "http://127.0.0.1:8180";
        /// <summary>路由器排队信息地址（/_router/queue）</summary>
        public string RouterQueueUrl = "http://127.0.0.1:18080/_router/queue";
        /// <summary>会话进度图时间窗（秒），默认 1 小时</summary>
        public double SessionWindowSec = 3600.0;
        /// <summary>备机模型时间窗（秒），与本地独立</summary>
        public double LanSessionWindowSec = 3600.0;
        public string ComfyOut = "";
        public string ComfyUrl = "http://127.0.0.1:8188";
        private int _baseMhz;

        public event Action<Snapshot> Sampled;

        public Snapshot Current { get { return _current; } }
        public bool GpuPresent { get { return _gpu.Available; } }

        public void Start(int intervalMs)
        {
            if (_running) return;
            _interval = Math.Max(200, intervalMs);
            _baseMhz = ReadBaseMhz();

            try { _io.InitDisk(); } catch { }
            try { _io.InitNet(); } catch { }
            try { _comfy.Start(); } catch { }
            if (!string.IsNullOrEmpty(LanForward)) { _lanForwarder = new SshForwarder(LanForward); _lanForwarder.Ensure(); }
            string lanHttpUrl = EffectiveLanHttpUrl;
            if (!string.IsNullOrEmpty(LanUrl)) _lan = new LanProbe(lanHttpUrl, LanKey);
            if (!string.IsNullOrEmpty(LanUrl)) _lanSess = new StrataSessionProbe(lanHttpUrl, LanKey);
            if (!string.IsNullOrEmpty(LanUrl)) _lanGpu = new LanGpuProbe(LanUrl);
            if (!string.IsNullOrEmpty(MayaUrl)) _maya = new MayaMeter(MayaUrl);
            if (!string.IsNullOrEmpty(VideoDir)) _video = new VideoMeter(VideoDir);
            _routerQueue = new RouterQueueProbe(string.IsNullOrEmpty(RouterQueueUrl) ? "http://127.0.0.1:18080/_router/queue" : RouterQueueUrl);
            _comfy.LogPath = ComfyLog;
            _cpu.Prime();

            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "FloatMonitor.Sampler";
            _thread.Priority = ThreadPriority.BelowNormal;
            _thread.Start();
        }

        public void SetInterval(int ms)
        {
            _interval = Math.Max(200, ms);
        }

        private void Loop()
        {
            while (_running)
            {
                Snapshot s;
                Stopwatch sw = Stopwatch.StartNew();
                try { s = Take(); }
                catch { s = _current; }
                sw.Stop();
                if (sw.ElapsedMilliseconds > 3000 && (DateTime.Now - _lastSlowLog).TotalSeconds > 15.0)
                {
                    _lastSlowLog = DateTime.Now;
                    Log.Write("Sampler slow: Take " + sw.ElapsedMilliseconds + "ms");
                }

                _current = s;
                try { HardwareUseLog.Update(s); } catch { }
                Action<Snapshot> h = Sampled;
                if (h != null)
                {
                    try { h(s); } catch { }
                }

                // 分段休眠，便于快速退出
                int left = _interval;
                while (left > 0 && _running)
                {
                    int step = Math.Min(100, left);
                    Thread.Sleep(step);
                    left -= step;
                }
            }
        }

        private Snapshot Take()
        {
            Snapshot s = new Snapshot();
            Stopwatch st = Stopwatch.StartNew();
            long sl = 0;
            s.Time = DateTime.Now;
            s.BaseMhz = _baseMhz;

            float total; float[] cores; int n;
            _cpu.Sample(out total, out cores, out n);
            s.CpuTotal = total;
            s.Cores = cores;
            s.CoreCount = n > 0 ? n : Environment.ProcessorCount;

            s.Gpus = _gpu.Sample();

            ulong mt, ma, pt, pa; uint load;
            if (Native.TryGetMemory(out mt, out ma, out pt, out pa, out load))
            {
                s.MemTotal = mt; s.MemAvail = ma; s.PageTotal = pt; s.PageAvail = pa;
            }

            s.Drives = ReadDrives();

            double r, w; _io.ReadDisk(out r, out w);
            s.DiskReadBps = r; s.DiskWriteBps = w;

            double d, u; _io.ReadNet(out d, out u);
            s.NetDownBps = d; s.NetUpBps = u;
            StageCheck(st, ref sl, "hardware");

            // 本机 Strata 不在界面显示，但其本地模型消耗的等效 API 费用仍要计入合计
            try
            {
                if (Interlocked.CompareExchange(ref _strataPollBusy, 1, 0) == 0)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { _strata.Poll(); } catch { }
                        finally { Interlocked.Exchange(ref _strataPollBusy, 0); }
                    });
                }
                s.TokGenToday = _strata.GenToday;
                s.TokPromptToday = _strata.PromptToday;
                s.TokGenTotal = _strata.GenTotal;
                s.TokPromptTotal = _strata.PromptTotal;
                s.TokReqToday = _strata.ReqToday;
                s.TokRate = _strata.Rate;
                s.TokState = _strata.State;
                s.TokIdleSec = _strata.IdleSec;
                s.TokHitToday = _strata.HitToday;
                s.TokMissToday = _strata.MissToday;
                s.TokHitTotal = _strata.HitTotal;
                s.TokUnsplitToday = _strata.UnsplitToday;
                s.TokUnsplitTotal = _strata.UnsplitTotal;
                s.TokHitRatio = _strata.HitRatio;
                s.TokReqLastMin = _strata.RequestsLastMinute;
                s.TokCostToday = _strata.CostToday;
                s.TokCostTotal = _strata.CostTotal;
                s.LocalBusy = _strata.LocalBusy;
                s.LocalElapsed = _strata.LocalElapsed;
                s.LocalTokPerS = _strata.LocalTokPerS;
                s.LocalQueued = _strata.LocalQueued;
                s.LocalGen = _strata.LocalGen;
                s.LocalMaxTok = _strata.LocalMaxTok;
                s.TokMissTotal = _strata.MissTotal;
                s.TokFound = _strata.Found;
            }
            catch { }
            StageCheck(st, ref sl, "strata");

            try
            {
                s.MayaEnabled = _maya != null;
                if (_maya != null)
                {
                    if (Interlocked.CompareExchange(ref _mayaPollBusy, 1, 0) == 0)
                    {
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try { _maya.Poll(); } catch { }
                            finally { Interlocked.Exchange(ref _mayaPollBusy, 0); }
                        });
                    }
                    s.MayaUp = _maya.Up;
                    s.MayaBusy = _maya.Busy;
                    s.MayaModel = _maya.Model;
                    s.MayaState = _maya.State;
                    s.MayaPhase = _maya.Phase;
                    s.MayaTokPerS = _maya.TokPerS;
                    s.MayaTokPerSMean = _maya.TokPerSMean;
                    s.MayaPrefillTokPerS = _maya.PrefillTokPerS;
                    s.MayaPromptTokens = _maya.PromptTokens;
                    s.MayaGenerated = _maya.Generated;
                    s.MayaMaxTokens = _maya.MaxTokens;
                    s.MayaQueued = _maya.Queued;
                    s.MayaPromptReused = _maya.PromptReused;
                    s.MayaElapsed = _maya.Elapsed;
                    s.MayaVramHit = _maya.VramHit;
                    s.MayaReadPrompt = _maya.PromptRead;
                    s.MayaReadTotal = _maya.PromptReadTotal;
                    s.MayaReadingEta = _maya.ReadingEta;
                    s.MayaReadEstPct = _maya.ReadEstPct;
                    s.MayaReadSpeed = _maya.ReadSpeed;
                    s.MayaReadEstTokens = _maya.ReadEstTokens;
                    s.MayaPromptToday = _maya.PromptToday;
                    s.MayaOutToday = _maya.OutToday;
                    s.MayaReusedToday = _maya.ReusedToday;
                    s.MayaReqToday = _maya.ReqToday;
                    s.MayaPromptTotal = _maya.PromptTotal;
                    s.MayaOutTotal = _maya.OutTotal;
                    s.MayaReusedTotal = _maya.ReusedTotal;
                    s.MayaCostToday = _maya.CostToday;
                    s.MayaCostTotal = _maya.CostTotal;
                    s.MayaIsStrata = _maya.IsStrata;
                    s.MayaEngineLabel = _maya.EngineLabel;
                    s.MayaShortLabel = _maya.EngineShortLabel;
                    // 已完成请求的真实速度（Strata/Delta 新版 /metrics.requests 带 decode_tok_s、first_engine_token_s）
                    try
                    {
                        List<MayaRequest> rq = _maya.Requests;
                        if (rq != null && rq.Count > 0)
                        {
                            List<MayaRequest> ordered = new List<MayaRequest>();
                            for (int i = 0; i < rq.Count; i++)
                            {
                                MayaRequest rr = rq[i];
                                if (rr.Time > 0 && rr.Duration > 0 && rr.Finish != "cancel") ordered.Add(rr);
                            }
                            ordered.Sort(delegate(MayaRequest a, MayaRequest b) { return b.End.CompareTo(a.End); });
                            int recentN = Math.Min(24, ordered.Count);
                            double decSum = 0, ttftSum = 0, draftsOff = 0, draftsAcc = 0;
                            int decN = 0, ttftN = 0;
                            MayaRequest lastWithDecode = null;
                            for (int i = 0; i < recentN; i++)
                            {
                                MayaRequest rr = ordered[i];
                                if (rr.DecodeTokS > 0)
                                {
                                    decSum += rr.DecodeTokS; decN++;
                                    if (lastWithDecode == null) lastWithDecode = rr;
                                }
                                if (rr.FirstTokenS > 0) { ttftSum += rr.FirstTokenS; ttftN++; }
                                draftsOff += rr.DraftsOffered; draftsAcc += rr.DraftsAccepted;
                            }
                            MayaRequest last = lastWithDecode != null ? lastWithDecode : (ordered.Count > 0 ? ordered[0] : null);
                            if (last != null)
                            {
                                s.MayaLastDecodeTokS = last.DecodeTokS;
                                s.MayaLastTtftS = last.FirstTokenS;
                                s.MayaLastPromptMs = last.PromptMs;
                                s.MayaLastDurationS = last.Duration;
                                s.MayaLastOutputTokens = last.OutputTokens;
                            }
                            s.MayaRecentCount = decN;
                            s.MayaRecentDecodeMean = decN > 0 ? decSum / decN : 0;
                            s.MayaRecentTtftMean = ttftN > 0 ? ttftSum / ttftN : 0;
                            s.MayaDraftAcceptPct = draftsOff > 0 ? 100.0 * draftsAcc / draftsOff : 0;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            StageCheck(st, ref sl, "maya");

            try { BuildSessions(s, s.Time); } catch { }
            StageCheck(st, ref sl, "build");

            try
            {
                if (Interlocked.CompareExchange(ref _comfyPollBusy, 1, 0) == 0)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { _comfy.Poll(); } catch { }
                        finally { Interlocked.Exchange(ref _comfyPollBusy, 0); }
                    });
                }
                s.ComfyUp = _comfy.Up;
                s.ComfyRunning = _comfy.Running;
                s.ComfyPending = _comfy.Pending;
                s.ComfyExecuting = _comfy.Executing || _comfy.Running > 0;
                s.ComfyProgVal = _comfy.ProgressValue;
                s.ComfyProgMax = _comfy.ProgressMax;
                s.ComfyElapsed = _comfy.ElapsedSec;
                s.ComfyAvgJob = _comfy.AvgJobSec;
                s.ComfyStepCur = _comfy.StepCur;
                s.ComfyStepTot = _comfy.StepTot;
                s.ComfyStepPct = _comfy.StepPct;
                s.ComfyStepRemain = _comfy.StepRemain;
                s.ComfyStepFresh = _comfy.StepFresh;
            }
            catch { }
            StageCheck(st, ref sl, "comfy");

            try
            {
                if (_video != null && _remoteComfy == null && !string.IsNullOrEmpty(LanUrl) && !string.IsNullOrEmpty(LanComfyOut))
                    _remoteComfy = new RemoteComfyProbe(LanUrl, LanComfyOut, LanFfprobe);
                if (_remoteComfy != null && _video != null)
                {
                    _remoteComfy.Poll();
                    List<RemoteComfyItem> rem = _remoteComfy.TakePending();
                    if (rem != null) _video.EnqueueRemote(rem);
                }
                s.VidTodayCount = _video != null ? _video.TodayCount : 0;
                s.VidTotalCount = _video != null ? _video.TotalCount : 0;
                s.VidTodayVideos = _video != null ? _video.TodayVideoCount : 0;
                s.VidTotalVideos = _video != null ? _video.TotalVideoCount : 0;
                s.VidTodayImages = _video != null ? _video.TodayImageCount : 0;
                s.VidTotalImages = _video != null ? _video.TotalImageCount : 0;
                s.VidTodaySec = _video != null ? _video.TodaySec : 0;
                s.VidTotalSec = _video != null ? _video.TotalSec : 0;
                s.VidTodayCost = _video != null ? _video.TodayCost : 0;
                s.VidTotalCost = _video != null ? _video.TotalCost : 0;
                if (_video != null && Interlocked.CompareExchange(ref _videoPollBusy, 1, 0) == 0)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { _video.Poll(); } catch { }
                        finally { Interlocked.Exchange(ref _videoPollBusy, 0); }
                    });
                }
                StageCheck(st, ref sl, "video");

                s.LanEnabled = _lan != null;
                if (_lan != null)
                {
                    if (Interlocked.CompareExchange(ref _lanPollBusy, 1, 0) == 0)
                    {
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try { _lan.Poll(); } catch { }
                            finally { Interlocked.Exchange(ref _lanPollBusy, 0); }
                        });
                    }
                    s.LanUp = _lan.Up;
                    s.LanModel = _lan.Model;
                    s.LanHasTotals = _lan.HasTotals;
                    s.LanOutToday = _lan.OutToday;
                    // 备机卡片“累计”用本地持久化的跨实例累计；ApiOut/ApiPrompt 只是服务端当前实例的里程，重启后会比“今日”还小。
                    s.LanOutTotal = _lan.OutTotal > 0 ? _lan.OutTotal : _lan.ApiOut;
                    s.LanInTokens = _lan.PromptTotal > 0 ? _lan.PromptTotal : _lan.ApiPrompt;
                    s.LanHitTokens = _lan.CostHit > 0 ? _lan.CostHit : _lan.ApiReused;
                    s.LanPromptToday = _lan.PromptToday;
                    // 费用必须在 Poll 之后再取，否则拿到的是上一轮的旧值（滞后一拍）
                    s.LanCostToday = _lan.CostToday;
                    s.LanCostTotal = _lan.CostTotal;
                    s.LanBusy = _lan.Busy;
                    s.LanTokPerS = _lan.TokPerS;
                    s.LanPhase = _lan.Phase;
                    s.LanElapsed = _lan.Elapsed;
                    s.LanGen = _lan.Gen;
                    s.LanMaxTok = _lan.MaxTok;
                    s.LanQueued = _lan.Queued;
                    s.LanPromptTotal = _lan.PromptTotal;
                    s.LanReqToday = _lan.ReqToday;
                }
            }
            catch { }
            StageCheck(st, ref sl, "lan");

            try
            {
                CostLedger.SyncCosts(s.TokCostTotal, s.LanCostTotal, s.MayaCostTotal, s.VidTotalCost, s.VidTodayCost);
                s.TokCostTotal = CostLedger.LocalTotal;
                s.TokCostToday = CostLedger.LocalToday;
                s.LanCostTotal = CostLedger.LanTotal;
                s.LanCostToday = CostLedger.LanToday;
                s.MayaCostTotal = CostLedger.MayaTotal;
                s.MayaCostToday = CostLedger.MayaToday;
                s.VidTotalCost = CostLedger.VideoTotal;
                s.VidTodayCost = CostLedger.VideoToday;
            }
            catch { }

            try
            {
                double epochNow = Epoch(s.Time);
                ActivityHistory.Observe("maya", s.MayaEnabled && s.MayaUp && s.MayaBusy, epochNow, _maya != null && _maya.HasStatus);
                ActivityHistory.Observe("lan", _lanSess != null && _lanSess.Up && _lanSess.Busy, epochNow, _lanSess != null && _lanSess.HasStatus);
            }
            catch { }

            return s;
        }

        private static DriveData[] ReadDrives()
        {
            List<DriveData> list = new List<DriveData>();
            try
            {
                DriveInfo[] all = DriveInfo.GetDrives();
                foreach (DriveInfo di in all)
                {
                    try
                    {
                        if (!di.IsReady) continue;
                        if (di.DriveType != DriveType.Fixed && di.DriveType != DriveType.Removable) continue;
                        if (di.TotalSize <= 0) continue;

                        DriveData d = new DriveData();
                        d.Name = di.Name.TrimEnd('\\');          // "C:"
                        try { d.Label = di.VolumeLabel; } catch { d.Label = ""; }
                        d.Total = (ulong)di.TotalSize;
                        d.Free = (ulong)di.AvailableFreeSpace;
                        d.UsedPct = d.Total > 0 ? (float)(100.0 * (d.Total - d.Free) / d.Total) : 0f;
                        list.Add(d);
                    }
                    catch { }
                }
            }
            catch { }

            list.Sort(delegate (DriveData a, DriveData b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list.ToArray();
        }

        // ---- 会话状态（融合隔壁 Strata 模型状态监控窗） ----
        private static double Epoch(DateTime t)
        {
            return (t.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        private static string RateNum(double v)
        {
            if (v >= 1000) return (v / 1000.0).ToString("0.0") + "K";
            if (v >= 100) return ((int)Math.Round(v)).ToString();
            return v.ToString("0.0");
        }

        private sealed class RecentSpeedStats
        {
            public double DecodeMean, LastDecodeTokS, LastTtftS;
            public int Count;
        }

        private static RecentSpeedStats CalcRecentSpeed(List<MayaRequest> rq)
        {
            RecentSpeedStats st = new RecentSpeedStats();
            if (rq == null || rq.Count == 0) return st;
            List<MayaRequest> ordered = new List<MayaRequest>();
            for (int i = 0; i < rq.Count; i++)
            {
                MayaRequest rr = rq[i];
                if (rr.Time > 0 && rr.Duration > 0 && rr.Finish != "cancel") ordered.Add(rr);
            }
            ordered.Sort(delegate(MayaRequest a, MayaRequest b) { return b.End.CompareTo(a.End); });
            int recentN = Math.Min(24, ordered.Count);
            double decSum = 0;
            int decN = 0;
            MayaRequest lastDec = null;
            for (int i = 0; i < recentN; i++)
            {
                MayaRequest rr = ordered[i];
                if (rr.DecodeTokS > 0)
                {
                    decSum += rr.DecodeTokS; decN++;
                    if (lastDec == null) lastDec = rr;
                }
            }
            if (lastDec != null)
            {
                st.LastDecodeTokS = lastDec.DecodeTokS;
                st.LastTtftS = lastDec.FirstTokenS;
            }
            st.DecodeMean = decN > 0 ? decSum / decN : 0;
            st.Count = decN;
            return st;
        }

        private static string FallbackReqTitle(MayaRequest r)
        {
            long pt = r.PromptTotal > 0 ? r.PromptTotal : r.PromptTokens;
            long rz = r.Reused;
            if (pt <= 0) return "本地会话";
            if (rz > 0 && rz * 10 >= pt * 9) return "续聊 · " + Fmt.Count(rz);
            return "新会话 · " + Fmt.Count(pt);
        }

        private static void AddCompletedSegs(SessionLane lane, MayaRequest r)
        {
            double start = r.Time;
            double end = r.Time + r.Duration;
            double promptEnd = start + r.PromptMs / 1000.0;
            if (r.PromptMs > 30)
            {
                SessionSeg seg = new SessionSeg();
                seg.Phase = "prefill";
                seg.Start = start;
                seg.End = Math.Min(promptEnd, end);
                if (seg.End > seg.Start) lane.Segs.Add(seg);
            }
            if (r.DecodeMs > 30)
            {
                SessionSeg seg = new SessionSeg();
                seg.Phase = "decode";
                seg.Start = Math.Max(start, end - r.DecodeMs / 1000.0);
                seg.End = end;
                if (seg.End > seg.Start) lane.Segs.Add(seg);
            }
            if (lane.Segs.Count == 0 && r.Duration > 0)
            {
                SessionSeg seg = new SessionSeg();
                seg.Phase = "decode";
                seg.Start = start;
                seg.End = end;
                lane.Segs.Add(seg);
            }
        }

        private static bool IsReading(string state, string phase)
        {
            return state == "reading" || state == "prefill" || state == "reading the prompt" || phase == "reading the prompt";
        }

        private void UpdateLiveSegments(LiveTracker tr, bool serviceUp, bool busy, bool reading, long promptTokens,
            long readPrompt, long generated, double elapsed, DateTime now)
        {
            // 探活短暂失败时保留已有片段，不能把刚跑完的 prefill 清掉
            if (!serviceUp) return;
            if (!busy)
            {
                tr.Segs.Clear();
                tr.Phase = "";
                tr.SegStart = DateTime.MinValue;
                tr.StallSig = "";
                tr.StallSince = DateTime.MinValue;
                tr.LastElapsed = -1;
                tr.LastGenerated = -1;
                tr.LastPromptTokens = -1;
                return;
            }
            // 采样间隔内可能从没看到 idle：用 prompt_tokens 变化 / generated 归零识别新请求，
            // 否则上一个请求的段会一直累积；没有 prompt_tokens 时才退回 elapsed 回退判断。
            bool newRequest = false;
            if (tr.Phase.Length > 0)
            {
                bool havePromptId = promptTokens > 0 && tr.LastPromptTokens > 0;
                if (havePromptId)
                {
                    if (promptTokens != tr.LastPromptTokens) newRequest = true;
                    else if (tr.LastGenerated > 0 && generated + 4 < tr.LastGenerated) newRequest = true;
                }
                else
                {
                    if (elapsed >= 0 && tr.LastElapsed >= 0 && elapsed + 0.5 < tr.LastElapsed) newRequest = true;
                    if (tr.LastGenerated > 0 && generated + 4 < tr.LastGenerated) newRequest = true;
                }
            }
            if (newRequest)
            {
                tr.Segs.Clear();
                tr.Phase = "";
                tr.SegStart = DateTime.MinValue;
                tr.StallSig = "";
                tr.StallSince = DateTime.MinValue;
            }
            if (elapsed >= 0) tr.LastElapsed = elapsed;
            tr.LastGenerated = generated;
            if (promptTokens > 0) tr.LastPromptTokens = promptTokens;
            string phase = reading ? "prefill" : "decode";
            if (tr.Phase.Length == 0 || tr.Phase != phase)
            {
                if (tr.Phase.Length > 0 && tr.SegStart != DateTime.MinValue)
                {
                    SessionSeg prev = new SessionSeg();
                    prev.Phase = tr.Phase;
                    prev.Start = Epoch(tr.SegStart);
                    prev.End = Epoch(now);
                    if (prev.End > prev.Start) tr.Segs.Add(prev);
                }
                tr.Phase = phase;
                // 只有处于读词阶段且第一次观察时，才可把整段 elapsed 补成 prefill；
                // 如果恢复时已经在生成，绝不能把前面的 prefill 时间整段涂成黄色 decode。
                if (tr.Segs.Count == 0 && elapsed > 0 && phase == "prefill")
                    tr.SegStart = now.AddSeconds(-elapsed);
                else
                    tr.SegStart = now;
                if (tr.Segs.Count > 20) tr.Segs.RemoveRange(0, tr.Segs.Count - 20);
            }
            string sig = readPrompt.ToString() + ":" + generated.ToString() + ":" + phase;
            if (sig != tr.StallSig) { tr.StallSig = sig; tr.StallSince = now; }
        }

        private void ComputeSessionStats(Snapshot s)
        {
            if (_maya == null)
            {
                s.SessPfRate = 0; s.SessDcRate = 0;
                s.SessPenaltyValid = false;
                return;
            }
            List<MayaRequest> reqs = _maya.Requests;
            double pfSum = 0, dcSum = 0;
            int pfN = 0, dcN = 0;
            int from = Math.Max(0, reqs.Count - 12);
            for (int i = from; i < reqs.Count; i++)
            {
                MayaRequest r = reqs[i];
                if (r.DecodeTokS > 0) { dcSum += r.DecodeTokS; dcN++; }
                long pt = r.PromptTotal > 0 ? r.PromptTotal : r.PromptTokens;
                long cold = Math.Max(0, pt - r.Reused);
                double sec = r.PromptMs / 1000.0;
                if (cold > 0 && sec > 0.03) { pfSum += cold / sec; pfN++; }
            }
            bool reading = s.MayaUp && s.MayaBusy && (s.MayaState == "reading" || s.MayaPhase == "reading the prompt");
            s.SessPfRate = reading && s.MayaPrefillTokPerS > 0 ? s.MayaPrefillTokPerS : (pfN > 0 ? pfSum / pfN : 0);
            s.SessDcRate = s.MayaUp && s.MayaBusy && s.MayaTokPerS > 0 ? s.MayaTokPerS : (dcN > 0 ? dcSum / dcN : 0);

            double[] soloB = new double[6], concB = new double[6];
            int[] soloBN = new int[6], concBN = new int[6];
            int soloN = 0, concN = 0;
            double soloSum = 0, concSum = 0;
            int startIdx = Math.Max(0, reqs.Count - 120);
            for (int i = startIdx; i < reqs.Count; i++)
            {
                MayaRequest r = reqs[i];
                if (r.DecodeTokS <= 0 || r.Time <= 0) continue;
                double dur = r.Duration > 0 ? r.Duration : 0;
                double rStart = r.Time, rEnd = r.Time + dur;
                double bestGap = double.MaxValue;
                for (int j = startIdx; j < reqs.Count; j++)
                {
                    if (j == i) continue;
                    MayaRequest o = reqs[j];
                    if (o.Time <= 0) continue;
                    if (o.Time == r.Time && o.Duration == r.Duration) continue;
                    double oDur = o.Duration > 0 ? o.Duration : 0;
                    double oStart = o.Time, oEnd = o.Time + oDur;
                    double gap = Math.Max(rStart - oEnd, oStart - rEnd);
                    if (gap < 0) gap = 0;
                    if (gap < bestGap) bestGap = gap;
                }
                bool conc = bestGap < 2.0;
                long pt = r.PromptTotal > 0 ? r.PromptTotal : r.PromptTokens;
                long cold = Math.Max(0, pt - r.Reused);
                int b = (int)Math.Min(5, Math.Max(0, cold < 256 ? 0 : cold < 1024 ? 1 : cold < 4096 ? 2 : cold < 16384 ? 3 : cold < 65536 ? 4 : 5));
                if (conc) { concN++; concSum += r.DecodeTokS; concB[b] += r.DecodeTokS; concBN[b]++; }
                else { soloN++; soloSum += r.DecodeTokS; soloB[b] += r.DecodeTokS; soloBN[b]++; }
            }
            int nb = 0;
            double ratioSum = 0;
            for (int b = 0; b < 6; b++)
            {
                if (soloBN[b] > 0 && concBN[b] > 0)
                {
                    double sm = soloB[b] / soloBN[b], cm = concB[b] / concBN[b];
                    if (sm > 0) { ratioSum += cm / sm; nb++; }
                }
            }
            if (nb == 0 && soloN > 0 && concN > 0 && soloSum > 0)
            {
                double sm = soloSum / soloN, cm = concSum / concN;
                if (sm > 0) { ratioSum = cm / sm; nb = 1; }
            }
            if (nb > 0)
            {
                double pen = (1.0 - ratioSum / nb) * 100.0;
                if (pen > 95) pen = 95; if (pen < -50) pen = -50;
                s.SessPenaltyValid = true;
                s.SessPenaltyPct = pen;
            }
            else
            {
                s.SessPenaltyValid = false;
                s.SessPenaltyPct = 0;
            }
            s.SessSoloN = soloN; s.SessConcN = concN;
            s.SessSoloMean = soloN > 0 ? soloSum / soloN : 0;
            s.SessConcMean = concN > 0 ? concSum / concN : 0;
        }

        private static double ComputeMerged(List<SessionLane> served, double nowEpoch, double span, out List<SessionSeg> merged)
        {
            merged = new List<SessionSeg>();
            double w0 = nowEpoch - span, w1 = nowEpoch;
            for (int i = 0; i < served.Count; i++)
            {
                List<SessionSeg> segs = served[i].Segs;
                for (int k = 0; k < segs.Count; k++)
                {
                    SessionSeg seg = segs[k];
                    double a = Math.Max(seg.Start, w0), b = Math.Min(seg.End, w1);
                    if (b <= a) continue;
                    SessionSeg c = new SessionSeg();
                    c.Phase = seg.Phase;
                    c.Start = a;
                    c.End = b;
                    merged.Add(c);
                }
            }
            merged.Sort(delegate(SessionSeg a, SessionSeg b) { return a.Start.CompareTo(b.Start); });
            double union = 0;
            bool hasSeg = false;
            double curA = 0, curB = 0;
            for (int i = 0; i < merged.Count; i++)
            {
                SessionSeg seg = merged[i];
                if (!hasSeg) { curA = seg.Start; curB = seg.End; hasSeg = true; }
                else if (seg.Start <= curB + 0.05)
                {
                    if (seg.End > curB) curB = seg.End;
                }
                else
                {
                    union += curB - curA;
                    curA = seg.Start; curB = seg.End;
                }
            }
            if (hasSeg) union += curB - curA;
            return span > 0 ? Math.Max(0.0, Math.Min(1.0, union / span)) : 0;
        }

        private void AddBackendLanes(BackendLive d, LiveTracker tr, SessionBackend b, List<SessionLane> all, DateTime now, double nowEpoch)
        {
            bool active = d.Up && d.Busy;
            bool reading = active && IsReading(d.State, d.Phase);
            b.Name = d.Label;
            b.Model = d.Model;
            b.Source = d.Source;
            b.TaskKind = "";
            b.CustomState = "";
            b.CustomPct = 0;
            b.CustomProgress = "";
            b.CustomDetail = "";
            b.CustomLine1 = "";
            b.CustomLine2 = "";
            b.Up = d.Up;
            b.Busy = active;
            b.Reading = reading;
            b.State = d.State;
            b.Elapsed = d.Elapsed;
            b.TokPerS = d.TokPerS;
            b.TokPerSMean = d.TokPerSMean;
            b.PrefillTokPerS = d.PrefillTokPerS;
            b.ReadingEta = d.ReadingEta;
            b.ReadEstPct = d.ReadEstPct;
            b.ReadSpeed = d.ReadSpeed;
            b.ReadEstTokens = d.ReadEstTokens;
            b.RecentDecodeMean = d.RecentDecodeMean;
            b.LastDecodeTokS = d.LastDecodeTokS;
            b.LastTtftS = d.LastTtftS;
            b.RecentCount = d.RecentCount;
            b.PromptTokens = d.PromptTokens;
            b.ReadDone = d.ReadDone;
            b.ReadTotal = d.ReadTotal;
            b.Generated = d.Generated;
            b.MaxTokens = d.MaxTokens;
            b.Queued = d.Queued;

            // 读词阶段引擎的 prompt_read 分块上报，期间数字长时间不变；停滞判定改用单调外推的预估进度，
            // 避免 GPU 明明在预填、界面却每 20 秒误报一次「停滞」。
            long readSig = reading ? (long)Math.Round(Math.Max(0.0, Math.Min(1.0, d.ReadEstPct)) * 1000000.0) : d.ReadDone;
            UpdateLiveSegments(tr, d.Up, active, reading, d.PromptTokens, readSig, d.Generated, d.Elapsed, now);
            List<SessionLane> served = new List<SessionLane>();
            List<SessionLane> occLanes = new List<SessionLane>();

            if (active)
            {
                SessionLane lane = new SessionLane();
                lane.Active = true;
                lane.Source = d.Source;
                lane.Phase = reading ? "prefill" : "decode";
                double elapsed = d.Elapsed > 0 ? d.Elapsed : 0;
                lane.Start = nowEpoch - elapsed;
                lane.End = nowEpoch;
                long tokT = d.ReadTotal > 0 ? d.ReadTotal : d.PromptTokens;
                lane.Title = _titles.MatchTokens(tokT, d.Provider);
                if (lane.Title.Length == 0) lane.Title = d.FallbackTitle;
                if (reading)
                {
                    double lp = d.ReadEstPct > 0 ? d.ReadEstPct : (d.ReadTotal > 0 ? (double)d.ReadDone / d.ReadTotal : 0);
                    if (lp < 0) lp = 0;
                    if (lp > 1) lp = 1;
                    lane.Progress = lp;
                    lane.StateText = lp > 0 ? "读词 " + ((int)Math.Round(lp * 100.0)) + "%" : "读词…";
                    double rspd = d.ReadSpeed > 0 ? d.ReadSpeed : d.PrefillTokPerS;
                    lane.DetailText = "已跑 " + Fmt.Duration(elapsed) + (rspd >= 1 ? " · 读取 " + Fmt.Count((long)Math.Round(rspd)) + " tok/s" : "") + (d.ReadingEta > 0 ? " · 还需≈" + Fmt.Eta(d.ReadingEta) : "");
                }
                else
                {
                    lane.Progress = d.MaxTokens > 0 ? (double)d.Generated / d.MaxTokens : 0;
                    if (lane.Progress < 0) lane.Progress = 0;
                    if (lane.Progress > 1) lane.Progress = 1;
                    lane.StateText = d.Generated > 0 ? "生成 " + Fmt.Count(d.Generated) : "生成…";
                    lane.DetailText = "已跑 " + Fmt.Duration(elapsed) + " · " + RateNum(d.TokPerS) + " tok/s";
                }
                double stall = tr.StallSince == DateTime.MinValue ? 0 : (now - tr.StallSince).TotalSeconds;
                if (stall >= 20)
                {
                    lane.Phase = "stuck";
                    lane.StateText = "⚠ " + ((int)stall) + "s";
                }
                double reqStart = lane.Start;
                for (int i = 0; i < tr.Segs.Count; i++)
                {
                    SessionSeg seg = tr.Segs[i].Clone();
                    if (seg.End <= reqStart + 0.02) continue;
                    if (seg.Start < reqStart) seg.Start = reqStart;
                    if (seg.End > nowEpoch) seg.End = nowEpoch;
                    if (seg.End > seg.Start) lane.Segs.Add(seg);
                }
                if (tr.Phase.Length > 0 && tr.SegStart != DateTime.MinValue)
                {
                    SessionSeg cur = new SessionSeg();
                    cur.Phase = tr.Phase;
                    cur.Start = Math.Max(reqStart, Epoch(tr.SegStart));
                    cur.End = nowEpoch;
                    if (cur.End > cur.Start) lane.Segs.Add(cur);
                }
                if (lane.Segs.Count == 0)
                {
                    SessionSeg cur = new SessionSeg();
                    cur.Phase = reading ? "prefill" : "decode";
                    cur.Start = lane.Start;
                    cur.End = nowEpoch;
                    lane.Segs.Add(cur);
                }
                served.Add(lane);
                occLanes.Add(lane);
            }

            int maxCompleted = active ? 3 : 4;
            if (d.Requests != null)
            {
                List<MayaRequest> ordered = new List<MayaRequest>(d.Requests);
                ordered.Sort(delegate(MayaRequest x, MayaRequest y) { return y.End.CompareTo(x.End); });
                int added = 0;
                for (int i = 0; i < ordered.Count; i++)
                {
                    MayaRequest r = ordered[i];
                    if (r.Time <= 0 || r.Duration <= 0) continue;
                    double rEnd = r.Time + r.Duration;
                    if (active && rEnd > nowEpoch - 2.0) continue;
                    SessionLane lane = new SessionLane();
                    lane.Active = false;
                    lane.Source = d.Source;
                    lane.Phase = "done";
                    lane.Start = r.Time;
                    lane.End = rEnd;
                    if (added < maxCompleted)
                    {
                        long tokT = r.PromptTotal > 0 ? r.PromptTotal : r.PromptTokens;
                        lane.Title = _titles.MatchTokens(tokT, d.Provider);
                        if (lane.Title.Length == 0) lane.Title = FallbackReqTitle(r);
                        lane.StateText = "✓ " + Fmt.Duration(r.Duration);
                        if (r.DecodeTokS >= 1)
                        {
                            string dsTxt = r.DecodeTokS >= 100
                                ? ((int)Math.Round(r.DecodeTokS)).ToString()
                                : r.DecodeTokS.ToString("0.0");
                            lane.StateText += " · " + dsTxt + " tok/s";
                        }
                        lane.Progress = 1.0;
                    }
                    AddCompletedSegs(lane, r);
                    occLanes.Add(lane);
                    if (added < maxCompleted)
                    {
                        served.Add(lane);
                        added++;
                    }
                    // 30 分钟窗口下需要覆盖窗口内所有历史请求，而不能只统计当前显示的 4 条
                }
            }

            double winSpan = SessionMath.NormalizeSpan((int)Math.Round(d.Source == "lan" ? LanSessionWindowSec : SessionWindowSec));
            List<SessionSeg> merged;
            double occ = ComputeMerged(occLanes, nowEpoch, winSpan, out merged);
            // 服务端请求历史有限，12h/24h 窗口用本地持久化忙闲区间补齐较早部分。
            if (d.Source == "maya" || d.Source == "lan")
            {
                List<SessionSeg> hist = ActivityHistory.GetSegments(d.Source, nowEpoch - winSpan, nowEpoch);
                if (hist.Count > 0)
                {
                    merged = ActivityHistory.MergeWithDetailed(merged, hist, nowEpoch - winSpan, nowEpoch);
                    occ = ActivityHistory.UnionFraction(merged, winSpan);
                }
            }
            b.Merged = merged;
            b.Occupancy = occ;
            all.AddRange(served);
        }

        private void BuildSessions(Snapshot s, DateTime now)
        {
            Stopwatch bst = Stopwatch.StartNew();
            long bsl = 0;
            _titles.Refresh(now, false);
            StageCheck(bst, ref bsl, "build:titles");
            if (_routerQueue == null) _routerQueue = new RouterQueueProbe(string.IsNullOrEmpty(RouterQueueUrl) ? "http://127.0.0.1:18080/_router/queue" : RouterQueueUrl);
            if (Interlocked.CompareExchange(ref _routerPollBusy, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { _routerQueue.Poll(); } catch { }
                    finally { Interlocked.Exchange(ref _routerPollBusy, 0); }
                });
            }
            StageCheck(bst, ref bsl, "build:router");

            if (!string.IsNullOrEmpty(LanUrl))
            {
                if (!string.IsNullOrEmpty(LanForward))
                {
                    if (_lanForwarder == null) _lanForwarder = new SshForwarder(LanForward);
                    _lanForwarder.Ensure();
                }
                string lanHttpUrl = EffectiveLanHttpUrl;
                if (_lanSess == null) _lanSess = new StrataSessionProbe(lanHttpUrl, LanKey);
                if (_lanGpu == null) _lanGpu = new LanGpuProbe(LanUrl);
                // 即使 Strata 离线，也通过 SSH 看备机 GPU 到底在跑什么
                _lanGpu.Poll();
                // 备机 HTTP 探针放到后台线程：备机在跑 ComfyUI/Ollama 时，
                // 慢 /metrics 请求不会卡住整个采样线程。
                if (_lanSess != null && Interlocked.CompareExchange(ref _lanSessPollBusy, 1, 0) == 0)
                {
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { _lanSess.Poll(); } catch { }
                        finally { Interlocked.Exchange(ref _lanSessPollBusy, 0); }
                    });
                }
                if (_lanSess != null && _lanSess.Up && _lanSess.HasHardware)
                {
                    s.LanHwOk = true;
                    s.LanCpu = (float)_lanSess.HwCpu;
                    s.LanGpuUtil = (float)_lanSess.HwGpuUtil;
                    s.LanGpuTemp = (float)_lanSess.HwGpuTemp;
                    s.LanGpuPower = (float)_lanSess.HwGpuPower;
                    s.LanGpuMemUsed = _lanSess.HwGpuMemUsed;
                    s.LanGpuMemTotal = _lanSess.HwGpuMemTotal;
                    s.LanRamUsed = _lanSess.HwRamUsed;
                    s.LanRamTotal = _lanSess.HwRamTotal;
                    s.LanDiskReadMBs = _lanSess.HwDiskReadMBs;
                    s.LanDiskWriteMBs = _lanSess.HwDiskWriteMBs;
                    s.LanGpuName = _lanSess.HwGpuName;
                    s.LanCores = _lanSess.HwCores;
                    s.LanThreads = _lanSess.HwThreads;
                }
            }
            else
            {
                _lanSess = null;
                _lanGpu = null;
            }

            // 备机硬件块优先使用 SSH 直读的 nvidia-smi / Windows 数据：
            // 比 Strata 遥测更贴近实际，且 Strata 停服时也能显示备机在线。
            if (_lanGpu != null && _lanGpu.Valid)
            {
                s.LanHwOk = true;
                s.LanGpuUtil = (float)_lanGpu.GpuUtil;
                s.LanGpuTemp = (float)_lanGpu.GpuTemp;
                s.LanGpuPower = (float)_lanGpu.GpuPower;
                s.LanGpuMemUsed = (ulong)Math.Max(0, _lanGpu.GpuMemUsed);
                s.LanGpuMemTotal = (ulong)Math.Max(0, _lanGpu.GpuMemTotal);
                if (_lanGpu.Cpu >= 0) s.LanCpu = (float)_lanGpu.Cpu;
                if (_lanGpu.RamTotal > 0)
                {
                    s.LanRamUsed = (ulong)Math.Max(0, _lanGpu.RamUsed);
                    s.LanRamTotal = (ulong)Math.Max(0, _lanGpu.RamTotal);
                }
                if (_lanGpu.GpuName.Length > 0) s.LanGpuName = _lanGpu.GpuName;
            }
            StageCheck(bst, ref bsl, "build:lan-poll");

            double nowEpoch = Epoch(now);

            BackendLive mayaD = new BackendLive();
            mayaD.Source = "maya";
            mayaD.Label = s.MayaEngineLabel;
            mayaD.Model = s.MayaModel;
            mayaD.Provider = MayaProvider;
            mayaD.FallbackTitle = "本地会话";
            mayaD.Up = s.MayaEnabled && s.MayaUp;
            mayaD.Busy = mayaD.Up && s.MayaBusy;
            mayaD.State = s.MayaState;
            mayaD.Phase = s.MayaPhase;
            mayaD.Elapsed = s.MayaElapsed;
            mayaD.TokPerS = s.MayaTokPerS;
            mayaD.TokPerSMean = s.MayaTokPerSMean;
            mayaD.PrefillTokPerS = s.MayaPrefillTokPerS;
            mayaD.ReadingEta = s.MayaReadingEta;
            mayaD.ReadEstPct = s.MayaReadEstPct;
            mayaD.ReadSpeed = s.MayaReadSpeed;
            mayaD.ReadEstTokens = s.MayaReadEstTokens;
            mayaD.PromptTokens = s.MayaPromptTokens;
            mayaD.ReadDone = s.MayaReadPrompt;
            mayaD.ReadTotal = s.MayaReadTotal;
            mayaD.Generated = s.MayaGenerated;
            mayaD.MaxTokens = s.MayaMaxTokens;
            mayaD.Queued = s.MayaQueued;
            mayaD.Requests = _maya != null ? _maya.Requests : null;
            mayaD.RecentDecodeMean = s.MayaRecentDecodeMean;
            mayaD.LastDecodeTokS = s.MayaLastDecodeTokS;
            mayaD.LastTtftS = s.MayaLastTtftS;
            mayaD.RecentCount = s.MayaRecentCount;

            // 备机 GPU 上实际在跑什么：Strata / Ollama / ComfyUI / 其他进程
            bool lanCustom = false;
            string lanTask = "strata";
            bool lanStrataUp = _lanSess != null && _lanSess.Up;
            bool lanStrataBusy = lanStrataUp && _lanSess.Busy;
            bool lanGpuValid = _lanGpu != null && _lanGpu.Valid;
            string activeKind = "";
            LanGpuProbe.GpuProc activeProc = null;
            if (lanGpuValid)
            {
                activeProc = _lanGpu.ActiveProc();
                if (activeProc != null)
                {
                    activeKind = activeProc.Kind;
                    if (activeKind == "python" && _lanGpu.ComfyUp) activeKind = "comfy";
                }
                if (lanStrataBusy) lanTask = "strata";
                else if (activeKind == "ollama") lanTask = "ollama";
                else if (activeKind == "comfy") lanTask = "comfy";
                else if (activeKind.Length > 0 && activeKind != "strata") lanTask = "gpu";
                else if (_lanGpu.ComfyUp && _lanGpu.ComfyRunning > 0) lanTask = "comfy";
                else if (_lanGpu.OllamaLoaded) lanTask = "ollama";
                else if (lanStrataUp) lanTask = "strata";
                else if (_lanGpu.ComfyUp) lanTask = "comfy";
                else lanTask = "gpu";
                lanCustom = lanTask != "strata";
            }

            BackendLive lanD = new BackendLive();
            lanD.Source = "lan";
            lanD.Label = "备机 Strata";
            lanD.Provider = StrataProvider;
            lanD.FallbackTitle = "备机会话";
            SessionBackend lb = null;
            if (lanCustom)
            {
                double util = _lanGpu.GpuUtil;
                double memUsedGb = _lanGpu.GpuMemUsed / 1073741824.0;
                double memTotalGb = _lanGpu.GpuMemTotal / 1073741824.0;
                double memPct = memTotalGb > 0.01 ? memUsedGb / memTotalGb : 0;
                if (memPct < 0) memPct = 0; if (memPct > 1) memPct = 1;
                double utilPct = util / 100.0; if (utilPct < 0) utilPct = 0; if (utilPct > 1) utilPct = 1;
                double tempC = _lanGpu.GpuTemp;
                double powerW = _lanGpu.GpuPower;
                string memStr = memTotalGb > 0.01 ? memUsedGb.ToString("0.0") + "/" + memTotalGb.ToString("0.0") + " GB" : "—";
                string gpuPct = ((int)Math.Round(util)) + "%";
                lb = new SessionBackend();
                lb.Source = "lan";
                lb.Up = true;
                lb.TaskKind = lanTask;
                bool active = false;
                if (lanTask == "ollama")
                {
                    active = activeKind == "ollama";
                    lb.Name = "备机 Ollama";
                    lb.Model = string.IsNullOrEmpty(_lanGpu.OllamaModel) ? "Ollama" : _lanGpu.OllamaModel;
                    lb.CustomState = active ? "推理中" : "已加载";
                    lb.CustomDetail = active
                        ? ("进程 " + (activeProc != null ? activeProc.Name : "Ollama") + " · 显存 " + memStr)
                        : ("模型已加载 · 显存 " + memStr);
                    lb.CustomPct = active ? utilPct : memPct;
                    lb.CustomProgress = active ? ("GPU 占用 " + gpuPct) : ("显存 " + memStr);
                }
                else if (lanTask == "comfy")
                {
                    active = activeKind == "comfy" || _lanGpu.ComfyRunning > 0;
                    lb.Name = "备机 ComfyUI";
                    lb.Model = _lanGpu.ComfyUp ? ("运行 " + _lanGpu.ComfyRunning + " · 等待 " + _lanGpu.ComfyPending) : "ComfyUI";
                    lb.CustomState = active ? "运行中" : "空闲";
                    lb.CustomDetail = _lanGpu.ComfyUp
                        ? ("队列运行 " + _lanGpu.ComfyRunning + " · 等待 " + _lanGpu.ComfyPending)
                        : "ComfyUI";
                    lb.CustomPct = active ? utilPct : memPct;
                    lb.CustomProgress = active ? ("GPU 占用 " + gpuPct) : ("显存 " + memStr);
                }
                else
                {
                    bool activeOther = activeKind.Length > 0 && (activeKind != "strata" || util >= 3.0);
                    active = activeOther;
                    lb.Name = "备机 GPU";
                    string pn = activeProc != null && activeProc.Name.Length > 0 ? activeProc.Name : "";
                    lb.Model = pn.Length > 0 ? pn : "GPU";
                    lb.CustomState = active ? "占用中" : "空闲";
                    lb.CustomDetail = active
                        ? ("进程 " + pn + " · GPU 占用 " + gpuPct)
                        : "GPU 空闲";
                    lb.CustomPct = active ? utilPct : memPct;
                    lb.CustomProgress = active ? ("GPU 占用 " + gpuPct) : ("显存 " + memStr);
                }
                lb.Busy = active;
                lb.CustomLine1 = "显存 " + memStr + " · GPU 占用 " + gpuPct;
                string l2 = "";
                if (tempC > 0) l2 += tempC.ToString("0") + "℃";
                if (powerW > 0)
                {
                    if (l2.Length > 0) l2 += " · ";
                    l2 += powerW.ToString("0") + "W";
                }
                lb.CustomLine2 = l2.Length > 0 ? l2 : "—";
                s.SessLanB = lb;
                lanD.Label = lb.Name;
                lanD.Up = true;
                lanD.Busy = active;
                lanD.Model = lb.Model;
            }
            else if (_lanSess != null)
            {
                lanD.Up = _lanSess.Up;
                // /metrics.engine.model 是内部引擎名（如 Qwen4-35B-A3B-Compact-abliterated.strata）；
                // 对外显示用 LanProbe 从 /health.model 取到的主模型 ID（例如 swift-1.5-iq3_s）。
                lanD.Model = _lan != null && !string.IsNullOrEmpty(_lan.Model) ? _lan.Model : _lanSess.Model;
                lanD.Busy = _lanSess.Busy;
                lanD.State = _lanSess.State;
                lanD.Phase = _lanSess.Phase;
                lanD.Elapsed = _lanSess.Elapsed;
                lanD.TokPerS = _lanSess.TokPerS;
                lanD.TokPerSMean = _lanSess.TokPerSMean;
                lanD.PrefillTokPerS = _lanSess.PrefillTokPerS;
                lanD.ReadingEta = _lanSess.ReadingEta;
                lanD.ReadEstPct = _lanSess.ReadEstPct;
                lanD.ReadSpeed = _lanSess.ReadSpeed;
                lanD.ReadEstTokens = _lanSess.ReadEstTokens;
                lanD.PromptTokens = _lanSess.PromptTokens;
                lanD.ReadDone = _lanSess.ReadDone;
                lanD.ReadTotal = _lanSess.ReadTotal;
                lanD.Generated = _lanSess.Generated;
                lanD.MaxTokens = _lanSess.MaxTokens;
                lanD.Queued = _lanSess.Queued;
                lanD.Requests = _lanSess.Requests;
                try
                {
                    RecentSpeedStats lss = CalcRecentSpeed(lanD.Requests);
                    lanD.RecentDecodeMean = lss.DecodeMean;
                    lanD.LastDecodeTokS = lss.LastDecodeTokS;
                    lanD.LastTtftS = lss.LastTtftS;
                    lanD.RecentCount = lss.Count;
                }
                catch { }
            }

            List<SessionLane> allLanes = new List<SessionLane>();
            AddBackendLanes(mayaD, _liveMaya, s.SessMayaB, allLanes, now, nowEpoch);
            if (!lanCustom)
                AddBackendLanes(lanD, _liveLan, s.SessLanB, allLanes, now, nowEpoch);

            allLanes.Sort(delegate(SessionLane a, SessionLane b)
            {
                if (a.Active != b.Active) return a.Active ? -1 : 1;
                return b.End.CompareTo(a.End);
            });
            if (allLanes.Count > 8) allLanes.RemoveRange(8, allLanes.Count - 8);
            s.SessLanes = allLanes;
            s.SessActive = (mayaD.Up && mayaD.Busy ? 1 : 0)
                         + (lanCustom ? (lb != null && lb.Busy ? 1 : 0) : (lanD.Up && lanD.Busy ? 1 : 0));
            StageCheck(bst, ref bsl, "build:lanes");

            List<SessionQueueItem> qitems = new List<SessionQueueItem>();
            if (_routerQueue != null)
            {
                s.SessQueueCount = Math.Max(_routerQueue.Waiting, _routerQueue.Items.Count);
                for (int i = 0; i < _routerQueue.Items.Count && i < 8; i++)
                {
                    SessionQueueItem qi = _routerQueue.Items[i];
                    string title = "";
                    if (qi.Conv.Length > 0) title = _titles.MatchConv(qi.Conv);
                    if (title.Length == 0 && qi.First.Length > 0) title = _titles.MatchFirst(qi.First, "");
                    if (title.Length == 0 && qi.Label.Length > 0) title = _titles.MatchFirst(qi.Label, "");
                    if (title.Length == 0) title = qi.Label.Length > 0 ? qi.Label : (qi.First.Length > 0 ? qi.First : "后台任务");
                    title = title.Trim();
                    bool merged = false;
                    for (int k = 0; k < qitems.Count; k++)
                    {
                        if (title.Length > 0 && qitems[k].Title == title)
                        {
                            qitems[k].N += 1;
                            qitems[k].Tokens += qi.Tokens;
                            if (qi.Waited > qitems[k].Waited) qitems[k].Waited = qi.Waited;
                            merged = true;
                            break;
                        }
                    }
                    if (!merged)
                    {
                        SessionQueueItem oi = new SessionQueueItem();
                        oi.Title = title;
                        oi.Waited = qi.Waited;
                        oi.Tokens = qi.Tokens;
                        oi.N = 1;
                        qitems.Add(oi);
                    }
                }
            }
            s.SessQueue = qitems;
            StageCheck(bst, ref bsl, "build:rest");
            s.SessUp = s.MayaUp || lanD.Up
                || (_routerQueue != null && (_routerQueue.Active > 0 || _routerQueue.Waiting > 0));
            s.SessEnabled = _maya != null || _lanSess != null || _routerQueue != null;
            ComputeSessionStats(s);
        }

        private static int ReadBaseMhz()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("~MHz");
                        if (v != null) return Convert.ToInt32(v);
                    }
                }
            }
            catch { }
            return 0;
        }

        public void Dispose()
        {
            _running = false;
            if (_thread != null)
            {
                try { _thread.Join(1500); } catch { }
                _thread = null;
            }
            _cpu.Dispose();
            _gpu.Dispose();
            _io.Dispose();
            try { _strata.Flush(); } catch { }
            try { _comfy.Dispose(); } catch { }
            try { if (_lanForwarder != null) _lanForwarder.Stop(); } catch { }
            try { if (_lan != null) _lan.Flush(); } catch { }
            try { if (_maya != null) _maya.Flush(); } catch { }
            try { ActivityHistory.CloseAll(Epoch(DateTime.Now)); } catch { }
            try { CostLedger.Flush(); } catch { }
        }
    }

    // =====================================================================
    //  设置持久化（%APPDATA%\FloatMonitor\settings.ini）
    // =====================================================================
    internal sealed class Settings
    {
        public int X = int.MinValue, Y = int.MinValue;
        public bool TopMost = true;
        public bool Compact = false;
        public float Opacity = 0.8f;
        public int Interval = 1000;
        public bool ShowNet = true;
        public bool ShowStrata = true;
        public bool ShowMaya = true;
        public bool ShowSess = true;
        public int SessSpanSec = 10800;  // 本机模型时间窗
        public int LanSpanSec = 0;       // 备机模型时间窗；旧配置没有该项时继承本机当前档位
        public bool ShowComfy = true;
        public string LanStrata = "";
        public string LanKey = "";
        public string LanComfyOut = "";
        public string LanFfprobe = "";
        public string LanForward = "";   // 可选：本地端口:备机IP:备机端口，经 SSH 本地转发访问仅 loopback 的备机模型
        public string MayaUrl = "http://127.0.0.1:8180";
        public string RouterQueueUrl = "http://127.0.0.1:18080/_router/queue";
        public string ComfyOut = "";
        public string ComfyLog = "";
        public string ComfyUrl = "http://127.0.0.1:8188";
        public int Ui = 80;             // 界面倍率（百分比），默认最小档

        public static string FilePath
        {
            get
            {
                // 与记账数据同目录（%APPDATA% 不可写时 AppPaths 会退回 exe 同目录，
                // 否则设置写到 A 处、读不到 → 位置等配置每次启动都丢失）
                return Path.Combine(AppPaths.DataDir, "settings.ini");
            }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string line in File.ReadAllLines(FilePath))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim();
                        string v = line.Substring(eq + 1).Trim();
                        switch (k)
                        {
                            case "x": s.X = ParseInt(v, s.X); break;
                            case "y": s.Y = ParseInt(v, s.Y); break;
                            case "topmost": s.TopMost = v == "1"; break;
                            case "compact": s.Compact = v == "1"; break;
                            case "opacity": s.Opacity = Clamp(ParseFloat(v, s.Opacity), 0.35f, 1f); break;
                            case "interval": s.Interval = Math.Max(200, ParseInt(v, s.Interval)); break;
                            case "net": s.ShowNet = v == "1"; break;
                            case "strata": s.ShowStrata = v == "1"; break;
                            case "maya": s.ShowMaya = v == "1"; break;
                            case "sess": s.ShowSess = v == "1"; break;
                            case "sessspan":
                                {
                                    int ss = ParseInt(v, s.SessSpanSec);
                                    if (SessionMath.IsSpanPreset(ss)) s.SessSpanSec = ss;
                                }
                                break;
                            case "lanspan":
                                {
                                    int ls = ParseInt(v, 0);
                                    if (SessionMath.IsSpanPreset(ls)) s.LanSpanSec = ls;
                                }
                                break;
                            case "comfy": s.ShowComfy = v == "1"; break;
                            case "lanstrata": s.LanStrata = v; break;
                            case "lankey": s.LanKey = v; break;
                            case "lancomfyout": s.LanComfyOut = v; break;
                            case "lanffprobe": s.LanFfprobe = v; break;
                            case "lanforward": s.LanForward = v; break;
                            case "mayaurl": s.MayaUrl = v; break;
                            case "routerqueue": s.RouterQueueUrl = v; break;
                            case "comfyout": s.ComfyOut = v; break;
                            case "comfylog": s.ComfyLog = v; break;
                            case "ui": s.Ui = (int)Clamp(ParseInt(v, s.Ui), 80, 200); break;
                        }
                    }
                }
            }
            catch { }
            // 旧配置没有 lanspan：备机先继承本机当前档位，之后两者独立调节。
            if (!SessionMath.IsSpanPreset(s.LanSpanSec)) s.LanSpanSec = SessionMath.NormalizeSpan(s.SessSpanSec);
            return s;
        }

        public void Save()
        {
            try
            {
                string path = FilePath;
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("x=" + X);
                sb.AppendLine("y=" + Y);
                sb.AppendLine("topmost=" + (TopMost ? "1" : "0"));
                sb.AppendLine("compact=" + (Compact ? "1" : "0"));
                sb.AppendLine("opacity=" + Opacity.ToString("0.00", CultureInfo.InvariantCulture));
                sb.AppendLine("interval=" + Interval);
                sb.AppendLine("net=" + (ShowNet ? "1" : "0"));
                sb.AppendLine("strata=" + (ShowStrata ? "1" : "0"));
                sb.AppendLine("maya=" + (ShowMaya ? "1" : "0"));
                sb.AppendLine("sess=" + (ShowSess ? "1" : "0"));
                sb.AppendLine("sessspan=" + SessSpanSec);
                sb.AppendLine("lanspan=" + (LanSpanSec > 0 ? LanSpanSec : SessSpanSec));
                sb.AppendLine("comfy=" + (ShowComfy ? "1" : "0"));
                sb.AppendLine("lanstrata=" + LanStrata);
                sb.AppendLine("lankey=" + LanKey);
                sb.AppendLine("lancomfyout=" + LanComfyOut);
                sb.AppendLine("lanffprobe=" + LanFfprobe);
                sb.AppendLine("lanforward=" + LanForward);
                sb.AppendLine("mayaurl=" + MayaUrl);
                sb.AppendLine("routerqueue=" + RouterQueueUrl);
                sb.AppendLine("comfyout=" + ComfyOut);
                sb.AppendLine("comfylog=" + ComfyLog);
                sb.AppendLine("ui=" + Ui);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private static int ParseInt(string s, int def)
        {
            int v; return int.TryParse(s, out v) ? v : def;
        }

        private static float ParseFloat(string s, float def)
        {
            float v; return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }

    // =====================================================================
    //  主题（字体、配色、绘制工具）
    // =====================================================================
    internal static class Theme
    {
        public static Font FTitle, FLabel, FValue, FUnit, FSub, FSubBold, FSmall, FCompact, FCompactValue, FCompactBig, FCompactDetail;

        public static readonly Color TextPrimary = Color.FromArgb(246, 250, 254);
        public static readonly Color TextLabel = Color.FromArgb(193, 205, 219);
        public static readonly Color TextSub = Color.FromArgb(158, 171, 186);
        public static readonly Color TextStrong = Color.FromArgb(240, 247, 253);
        public static readonly Color TextMuted = Color.FromArgb(136, 150, 166);

        public static readonly Color Cpu = Color.FromArgb(64, 196, 245);
        public static readonly Color Gpu = Color.FromArgb(74, 222, 140);
        public static readonly Color Ram = Color.FromArgb(167, 139, 250);
        public static readonly Color Disk = Color.FromArgb(245, 185, 74);
        public static readonly Color Net = Color.FromArgb(244, 114, 182);
        public static readonly Color Strata = Color.FromArgb(45, 212, 191);
        public static readonly Color Comfy = Color.FromArgb(255, 138, 101);
        public static readonly Color Warn = Color.FromArgb(255, 176, 71);
        public static readonly Color Danger = Color.FromArgb(255, 99, 99);

        public static void Init()
        {
            string ui = Pick("Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Segoe UI");
            string num = Pick("Segoe UI Semibold", "Segoe UI", ui);

            // 使用“像素”单位：字体大小与 DPI 解耦，由统一 ScaleTransform 负责缩放
            FTitle = new Font(ui, 16f, FontStyle.Bold, GraphicsUnit.Pixel);
            FLabel = new Font(ui, 14f, FontStyle.Regular, GraphicsUnit.Pixel);
            FValue = new Font(num, 27f, FontStyle.Bold, GraphicsUnit.Pixel);
            FUnit = new Font(num, 14f, FontStyle.Bold, GraphicsUnit.Pixel);
            FSub = new Font(ui, 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            FSubBold = new Font(num, 13f, FontStyle.Bold, GraphicsUnit.Pixel);
            FSmall = new Font(ui, 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
            FCompact = new Font(ui, 14f, FontStyle.Regular, GraphicsUnit.Pixel);
            FCompactValue = new Font(num, 16f, FontStyle.Bold, GraphicsUnit.Pixel);
            FCompactBig = new Font(num, 23f, FontStyle.Bold, GraphicsUnit.Pixel);
            FCompactDetail = new Font(num, 14.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        private static string Pick(params string[] names)
        {
            foreach (string n in names)
            {
                try
                {
                    using (FontFamily ff = new FontFamily(n))
                    {
                        if (ff.Name.Length > 0) return n;
                    }
                }
                catch { }
            }
            return SystemFonts.DefaultFont.FontFamily.Name;
        }

        public static Color ByLoad(Color baseColor, float pct)
        {
            if (pct >= 90f) return Danger;
            if (pct >= 75f) return Warn;
            return baseColor;
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.6f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            using (GraphicsPath p = RoundRect(r, radius))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        public static void StrokeRound(Graphics g, RectangleF r, float radius, Color c, float width)
        {
            using (GraphicsPath p = RoundRect(r, radius))
            using (Pen pen = new Pen(c, width))
                g.DrawPath(pen, p);
        }

        public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = Typographic())
                g.DrawString(s, f, b, x, y, sf);
        }

        public static float Measure(Graphics g, string s, Font f)
        {
            using (StringFormat sf = Typographic())
                return g.MeasureString(s, f, new PointF(0f, 0f), sf).Width;
        }

        public static void TextRight(Graphics g, string s, Font f, Color c, float right, float y)
        {
            using (StringFormat sf = Typographic())
            using (SolidBrush b = new SolidBrush(c))
            {
                SizeF sz = g.MeasureString(s, f, new PointF(0, 0), sf);
                g.DrawString(s, f, b, right - sz.Width, y, sf);
            }
        }

        public static void TextEllipsis(Graphics g, string s, Font f, Color c, float x, float y, float maxWidth)
        {
            using (StringFormat sf = Typographic())
            using (SolidBrush b = new SolidBrush(c))
            {
                SizeF sz = g.MeasureString(s, f, new PointF(0, 0), sf);
                if (sz.Width <= maxWidth) { g.DrawString(s, f, b, x, y, sf); return; }
                string cut = s;
                while (cut.Length > 1 && g.MeasureString(cut + "…", f, new PointF(0, 0), sf).Width > maxWidth)
                    cut = cut.Substring(0, cut.Length - 1);
                g.DrawString(cut + "…", f, b, x, y, sf);
            }
        }

        public static StringFormat Typographic()
        {
            StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            sf.Trimming = StringTrimming.None;
            return sf;
        }

        // ---- 富文本：数字用粗亮字体，标签/单位用弱色，突出重点 ----
        public struct Seg
        {
            public string Text;
            public bool Strong;
            public float Gap;       // 本片段之前的固定间距（px），避免依赖空格排版
            public Color Color;     // Color.Empty = 用默认配色
            public Seg(string text, bool strong, float gap) { Text = text; Strong = strong; Gap = gap; Color = Color.Empty; }
            public Seg(string text, bool strong, float gap, Color color) { Text = text; Strong = strong; Gap = gap; Color = color; }
        }

        /// <summary>弱化片段：标签、单位、分隔符</summary>
        public static Seg M(string t) { return new Seg(t, false, 0f); }

        /// <summary>强化片段：数字</summary>
        public static Seg S(string t) { return new Seg(t, true, 0f); }

        /// <summary>费用片段：金色</summary>
        public static readonly Color CostColor = Color.FromArgb(255, 199, 120);

        public static Seg C(string t) { return new Seg(t, true, 0f, CostColor); }

        /// <summary>空白间距（px）</summary>
        public static Seg G(float px) { return new Seg(null, false, px); }

        private static Font SegFont(Seg seg) { return seg.Strong ? FSubBold : FSub; }

        public static float MeasureRich(Graphics g, Seg[] segs)
        {
            float total = 0f;
            using (StringFormat sf = Typographic())
            {
                for (int i = 0; i < segs.Length; i++)
                {
                    total += segs[i].Gap;
                    if (segs[i].Text != null)
                        total += g.MeasureString(segs[i].Text, SegFont(segs[i]), new PointF(0f, 0f), sf).Width;
                }
            }
            return total;
        }

        public static void RichLeft(Graphics g, Seg[] segs, float x, float y)
        {
            using (StringFormat sf = Typographic())
            {
                float cursor = x;
                for (int i = 0; i < segs.Length; i++)
                {
                    cursor += segs[i].Gap;
                    if (segs[i].Text == null) continue;

                    Font f = SegFont(segs[i]);
                    Color c = segs[i].Color.IsEmpty ? (segs[i].Strong ? TextStrong : TextMuted) : segs[i].Color;
                    using (SolidBrush b = new SolidBrush(c))
                        g.DrawString(segs[i].Text, f, b, cursor, y, sf);
                    cursor += g.MeasureString(segs[i].Text, f, new PointF(0f, 0f), sf).Width;
                }
            }
        }

        public static void RichRight(Graphics g, Seg[] segs, float right, float y)
        {
            float total = MeasureRich(g, segs);
            RichLeft(g, segs, right - total, y);
        }

        // ---- 大号数值 + 小号单位（如 43.2 % / 1.6 GB）----
        public static void BigValue(Graphics g, string number, string unit, float right, float top)
        {
            float unitW = 0f;
            if (!string.IsNullOrEmpty(unit))
            {
                using (StringFormat sf = Typographic())
                    unitW = g.MeasureString(unit, FUnit, new PointF(0f, 0f), sf).Width + 2f;
                TextRight(g, unit, FUnit, TextSub, right, top + 10f);
            }
            TextRight(g, number, FValue, TextPrimary, right - unitW, top);
        }

        // 渐变进度条
        public static void Bar(Graphics g, RectangleF r, float pct, Color accent)
        {
            float radius = r.Height / 2f;
            FillRound(g, r, radius, Color.FromArgb(255, 40, 48, 61));

            pct = Math.Max(0f, Math.Min(1f, pct));
            if (pct <= 0.001f) return;

            float w = Math.Max(r.Height, r.Width * pct);
            RectangleF fill = new RectangleF(r.X, r.Y, w, r.Height);
            Color c = ByLoad(accent, pct * 100f);

            using (GraphicsPath path = RoundRect(fill, radius))
            using (LinearGradientBrush br = new LinearGradientBrush(
                new RectangleF(r.X, r.Y, Math.Max(w, 2f), r.Height),
                Color.FromArgb(210, c), c, LinearGradientMode.Horizontal))
            {
                ColorBlend cb = new ColorBlend(3);
                cb.Colors = new Color[] {
                    Color.FromArgb(170, Darken(c, 0.30f)),
                    Color.FromArgb(235, c),
                    Color.FromArgb(255, Lighten(c, 0.35f))
                };
                cb.Positions = new float[] { 0f, 0.55f, 1f };
                br.InterpolationColors = cb;
                g.FillPath(br, path);
            }

            // 顶部高光
            if (r.Height >= 5f)
            {
                using (GraphicsPath path = RoundRect(new RectangleF(fill.X, fill.Y, fill.Width, r.Height), radius))
                using (Pen p = new Pen(Color.FromArgb(70, 255, 255, 255), 1f))
                    g.DrawPath(p, path);
            }
        }

        private static Color Darken(Color c, float f)
        {
            return Color.FromArgb(c.A, (int)(c.R * (1 - f)), (int)(c.G * (1 - f)), (int)(c.B * (1 - f)));
        }

        private static Color Lighten(Color c, float f)
        {
            return Color.FromArgb(c.A,
                (int)(c.R + (255 - c.R) * f), (int)(c.G + (255 - c.G) * f), (int)(c.B + (255 - c.B) * f));
        }

        public static void Spark(Graphics g, RectangleF r, List<float> hist, Color c)
        {
            if (hist == null || hist.Count < 2) return;
            int n = hist.Count;
            float stepX = r.Width / (n - 1);

            PointF[] pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float v = Math.Max(0f, Math.Min(1f, hist[i]));
                pts[i] = new PointF(r.X + i * stepX, r.Bottom - v * r.Height);
            }

            // 面积
            using (GraphicsPath area = new GraphicsPath())
            {
                area.AddLines(pts);
                area.AddLine(new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom));
                area.CloseFigure();
                using (LinearGradientBrush b = new LinearGradientBrush(r,
                    Color.FromArgb(70, c), Color.FromArgb(0, c), LinearGradientMode.Vertical))
                    g.FillPath(b, area);
            }

            using (Pen pen = new Pen(Color.FromArgb(220, c), 1.2f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, pts);
            }
        }
    }

    // =====================================================================
    //  悬浮窗
    // =====================================================================
    internal sealed class WidgetForm : Form
    {
        // 逻辑尺寸（96dpi 基准）
        private const float Pad = 18f;
        private const float ShadowPad = 10f;
        private const float FullWidth = 386f;
        private const float CompactWidth = 256f;
        private const float CompactAiHeadH = 16f;
        private const float CompactTaskH = 30f;
        private const float CompactRowH = 34f;
        private const float CompactNetH = 24f;
        private const float CompactLanHwH = 46f;
        private const float CompactCostH = 44f;
        private const float Radius = 14f;

        private readonly Sampler _sampler;
        private readonly Settings _settings;
        private readonly LayeredSurface _surface = new LayeredSurface();
        private readonly List<float> _cpuHist = new List<float>();
        private readonly List<float> _gpuHist = new List<float>();
        private readonly List<float> _ramHist = new List<float>();

        private Snapshot _snap = Snapshot.Empty();
        private Snapshot _pending;
        private bool _compact;
        private bool _showNet;
        private bool _showStrata;
        private bool _showMaya;
        private bool _showSess;
        private int _sessSpan = 3600;
        private int _lanSessSpan = 10800;
        private int _lastUpperClickTick;
        private bool _showComfy;
        private string _lanUrl = "";
        private string _mayaUrl = "";
        private bool _topMost;
        private float _opacity = 0.8f;
        private int _interval;
        private float _scale = 1f;      // 显示器 DPI 系数
        private float _ui = 0.80f;      // 用户界面倍率（菜单可调）
        private System.Windows.Forms.Timer _keepTop;

        private float _zoom { get { return _scale * _ui; } }

        private float _dispCpu, _dispGpu, _dispVram, _dispRam;
        private System.Windows.Forms.Timer _anim;
        private System.Windows.Forms.Timer _saveDebounce;

        private bool _dragging;
        private bool _userMoved;   // 本次运行里用户是否真的拖动过窗口（只有拖过才更新保存的位置）
        private Point _dragCursorStart;
        private Point _dragWindowStart;
        private bool _moved;
        private int _hoverBtn = -1;   // 0 = 紧凑, 1 = 关闭

        private NotifyIcon _tray;
        private ContextMenuStrip _menu;
        private Icon _trayIcon;
        private int _busy;

        public WidgetForm(Sampler sampler, bool forceCompact)
        {
            _sampler = sampler;
            _settings = Settings.Load();
            _compact = forceCompact || _settings.Compact;
            _showNet = _settings.ShowNet;
            _showStrata = _settings.ShowStrata;
            _showMaya = _settings.ShowMaya;
            _showSess = _settings.ShowSess;
            _sessSpan = SessionMath.NormalizeSpan(_settings.SessSpanSec);
            _lanSessSpan = SessionMath.NormalizeSpan(_settings.LanSpanSec);
            _sampler.SessionWindowSec = _sessSpan;
            _sampler.LanSessionWindowSec = _lanSessSpan;
            _showComfy = _settings.ShowComfy;
            _lanUrl = _settings.LanStrata == null ? "" : _settings.LanStrata.Trim();
            _sampler.LanUrl = _lanUrl;
            _sampler.LanKey = _settings.LanKey == null ? "" : _settings.LanKey.Trim();
            _sampler.LanComfyOut = _settings.LanComfyOut == null ? "" : _settings.LanComfyOut.Trim();
            _sampler.LanFfprobe = _settings.LanFfprobe == null ? "" : _settings.LanFfprobe.Trim();
            _sampler.LanForward = _settings.LanForward == null ? "" : _settings.LanForward.Trim();
            _mayaUrl = _settings.MayaUrl == null ? "" : _settings.MayaUrl.Trim();
            _sampler.MayaUrl = _mayaUrl;
            _sampler.RouterQueueUrl = string.IsNullOrEmpty(_settings.RouterQueueUrl)
                ? "http://127.0.0.1:18080/_router/queue" : _settings.RouterQueueUrl.Trim();
            _sampler.VideoDir = _settings.ComfyOut;
            _sampler.ComfyLog = _settings.ComfyLog;
            _topMost = _settings.TopMost;
            if (_settings.Ui >= 80 && _settings.Ui <= 200) _ui = _settings.Ui / 100f;
            _opacity = _settings.Opacity;
            _interval = _settings.Interval;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = _topMost;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = false;
            Text = "系统监控";
            DoubleBuffered = true;

            _anim = new System.Windows.Forms.Timer();
            _anim.Interval = 33;
            _anim.Tick += OnAnimTick;

            _keepTop = new System.Windows.Forms.Timer();
            _keepTop.Interval = 3000;
            _keepTop.Tick += delegate
            {
                if (!_topMost || !IsHandleCreated) return;
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            };
            _keepTop.Start();

            _saveDebounce = new System.Windows.Forms.Timer();
            _saveDebounce.Interval = 600;
            _saveDebounce.Tick += delegate
            {
                _saveDebounce.Stop();
                // 立即写盘：防抖计时器只用来合并拖动，落盘本身不再延迟，
                // 避免进程被强杀时丢掉最后一次位置。
                PersistNow();
            };

            BuildMenu();
            ApplySize();
            PlaceWindow();
        }

        protected override bool ShowWithoutActivation { get { return false; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW（不占任务栏/Alt-Tab）
                if (_topMost) cp.ExStyle |= 0x00000008;  // WS_EX_TOPMOST
                return cp;
            }
        }

        // ------------------------------------------------------------------
        //  生命周期
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _scale = ProbeScale();
            ApplySize();
            PlaceWindow();

            _sampler.Sampled += OnSampled;
            _sampler.SetInterval(_interval);

            CreateTray();
            Render();

            _pending = _sampler.Current;
            if (_pending != null) OnSampled(_pending);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 显示完成后再按保存值对一次位：WinForms 首显时可能自行挪动窗口，
            // 之后 RememberPosition 才不会把"被 WinForms 挪歪的位置"存成用户的偏好。
            PlaceWindow();
            ApplyTopMost();
            Render();
        }

        private void OnSampled(Snapshot s)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    _pending = s;
                    PushHistory(s);

                    _anim.Start();
                });
            }
            catch { }
        }


        private void PushHistory(Snapshot s)
        {
            AddHist(_cpuHist, s.CpuTotal / 100f);
            AddHist(_ramHist, s.MemTotal > 0 ? (float)((double)(s.MemTotal - s.MemAvail) / s.MemTotal) : 0f);

            float g = s.Gpus.Length > 0 ? s.Gpus[0].Util / 100f : 0f;
            AddHist(_gpuHist, g);
        }


        private static void AddHist(List<float> list, float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
            list.Add(v);
            while (list.Count > 90) list.RemoveAt(0);
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            Snapshot s = _pending;
            if (s == null) { _anim.Stop(); return; }

            bool moving = false;
            moving |= Step(ref _dispCpu, s.CpuTotal / 100f);
            moving |= Step(ref _dispRam, s.MemTotal > 0 ? (float)((double)(s.MemTotal - s.MemAvail) / s.MemTotal) : 0f);
            if (s.Gpus.Length > 0)
            {
                moving |= Step(ref _dispGpu, s.Gpus[0].Util / 100f);
                moving |= Step(ref _dispVram, s.Gpus[0].MemUtil / 100f);
            }

            // 迷你版：动画定时器保持常开（moving=true），每个 tick 都整帧 Present。
            // 去重跳帧会让分层窗口长期停在空白/闪烁态，见 PaintCompact 注释。
            _snap = s;
            if (_compact) moving = true;
            ApplySize();
            if (!moving) _anim.Stop();
        }

        private static bool Step(ref float disp, float target)
        {
            if (float.IsNaN(disp)) { disp = target; return false; }
            float diff = target - disp;
            if (Math.Abs(diff) < 0.002f) { disp = target; return false; }
            disp += diff * 0.35f;
            return true;
        }

        // ------------------------------------------------------------------
        //  菜单 / 托盘
        // ------------------------------------------------------------------
        private void BuildMenu()
        {
            _menu = new ContextMenuStrip();
            _menu.Renderer = new DarkMenuRenderer();
            _menu.BackColor = Color.FromArgb(24, 28, 35);
            _menu.ForeColor = Color.FromArgb(226, 232, 240);
            _menu.ShowImageMargin = true;
            _menu.Font = Theme.FSub;
            _menu.Opening += delegate { SyncMenuState(); };

            ToolStripMenuItem top = new ToolStripMenuItem("窗口置顶");
            top.Click += delegate
            {
                _topMost = !_topMost;
                TopMost = _topMost;
                ApplyTopMost();
                Render();
                _settings.TopMost = _topMost;
                _settings.Save();
            };
            top.Name = "topmost";
            _menu.Items.Add(top);

            ToolStripMenuItem compact = new ToolStripMenuItem("紧凑模式");
            compact.Click += delegate
            {
                _compact = !_compact;
                _settings.Compact = _compact;
                ToggleLayout();
                _settings.Save();
            };
            compact.Name = "compact";
            _menu.Items.Add(compact);

            ToolStripMenuItem net = new ToolStripMenuItem("显示网络速率");
            net.Click += delegate
            {
                _showNet = !_showNet;
                _settings.ShowNet = _showNet;
                ApplySize();
                Render();
                _settings.Save();
            };
            net.Name = "net";
            _menu.Items.Add(net);

            ToolStripMenuItem strataItem = new ToolStripMenuItem("显示备机（Strata + 硬件）");
            strataItem.Click += delegate
            {
                _showStrata = !_showStrata;
                _settings.ShowStrata = _showStrata;
                ApplySize();
                Render();
                _settings.Save();
            };
            strataItem.Name = "strata";
            _menu.Items.Add(strataItem);

            ToolStripMenuItem mayaItem = new ToolStripMenuItem("显示 DeepSeek 本地模型");
            mayaItem.Click += delegate
            {
                _showMaya = !_showMaya;
                _settings.ShowMaya = _showMaya;
                ApplySize();
                Render();
                _settings.Save();
            };
            mayaItem.Name = "maya";
            _menu.Items.Add(mayaItem);

            ToolStripMenuItem sessItem = new ToolStripMenuItem("显示会话进度图");
            sessItem.Click += delegate
            {
                _showSess = !_showSess;
                _settings.ShowSess = _showSess;
                ApplySize();
                Render();
                _settings.Save();
            };
            sessItem.Name = "sess";
            _menu.Items.Add(sessItem);

            ToolStripMenuItem spanMenu = new ToolStripMenuItem("本机时间窗");
            foreach (int s in SessionMath.SpanPresets)
            {
                int sec = s;
                ToolStripMenuItem it = new ToolStripMenuItem(SessionMath.SpanShort(sec));
                it.Tag = sec;
                it.Click += delegate { SetModelSpan(false, sec); };
                spanMenu.DropDownItems.Add(it);
            }
            spanMenu.Name = "sessspan";
            _menu.Items.Add(spanMenu);

            ToolStripMenuItem lanSpanMenu = new ToolStripMenuItem("备机时间窗");
            foreach (int s in SessionMath.SpanPresets)
            {
                int sec = s;
                ToolStripMenuItem it = new ToolStripMenuItem(SessionMath.SpanShort(sec));
                it.Tag = sec;
                it.Click += delegate { SetModelSpan(true, sec); };
                lanSpanMenu.DropDownItems.Add(it);
            }
            lanSpanMenu.Name = "lanspan";
            _menu.Items.Add(lanSpanMenu);

            ToolStripMenuItem comfyItem = new ToolStripMenuItem("显示 ComfyUI");
            comfyItem.Click += delegate
            {
                _showComfy = !_showComfy;
                _settings.ShowComfy = _showComfy;
                ApplySize();
                Render();
                _settings.Save();
            };
            comfyItem.Name = "comfy";
            _menu.Items.Add(comfyItem);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem rate = new ToolStripMenuItem("刷新频率");
            int[] rates = new int[] { 500, 1000, 2000, 5000 };
            foreach (int r in rates)
            {
                int ms = r;
                ToolStripMenuItem it = new ToolStripMenuItem((r / 1000.0).ToString("0.#") + " 秒");
                it.Tag = ms;
                it.Click += delegate
                {
                    _interval = ms;
                    _sampler.SetInterval(ms);
                    _settings.Interval = ms;
                    _settings.Save();
                };
                rate.DropDownItems.Add(it);
            }
            rate.Name = "rate";
            rate.ForeColor = _menu.ForeColor;
            _menu.Items.Add(rate);

            ToolStripMenuItem opacity = new ToolStripMenuItem("不透明度");
            int[] ops = new int[] { 100, 95, 90, 80, 70, 60 };
            foreach (int o in ops)
            {
                int val = o;
                ToolStripMenuItem it = new ToolStripMenuItem(o + "%");
                it.Tag = val;
                it.ForeColor = _menu.ForeColor;
                it.Click += delegate
                {
                    _opacity = Math.Max(0.3f, val / 100f);
                    _settings.Opacity = _opacity;
                    Render();
                    _settings.Save();
                };
                opacity.DropDownItems.Add(it);
            }
            opacity.Name = "opacity";
            opacity.ForeColor = _menu.ForeColor;
            _menu.Items.Add(opacity);

            ToolStripMenuItem uiSize = new ToolStripMenuItem("界面大小");
            uiSize.Name = "uisize";
            uiSize.ForeColor = _menu.ForeColor;

            ToolStripMenuItem uiCur = new ToolStripMenuItem("当前 115%");
            uiCur.Name = "uicur";
            uiCur.Enabled = false;
            uiSize.DropDownItems.Add(uiCur);
            uiSize.DropDownItems.Add(new ToolStripSeparator());

            ToolStripMenuItem bigger = new ToolStripMenuItem("放大");
            bigger.Click += delegate { StepUi(0.10f); };
            uiSize.DropDownItems.Add(bigger);

            ToolStripMenuItem smaller = new ToolStripMenuItem("缩小");
            smaller.Click += delegate { StepUi(-0.10f); };
            uiSize.DropDownItems.Add(smaller);

            uiSize.DropDownItems.Add(new ToolStripSeparator());

            int[] uiOpts = new int[] { 80, 90, 100, 110, 120, 130, 140, 150, 160, 175, 200 };
            foreach (int sz in uiOpts)
            {
                int val = sz;
                ToolStripMenuItem it = new ToolStripMenuItem(sz + "%");
                it.Tag = val;
                it.ForeColor = _menu.ForeColor;
                it.Click += delegate { SetUi(val / 100f); };
                uiSize.DropDownItems.Add(it);
            }

            _menu.Items.Add(uiSize);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem reset = new ToolStripMenuItem("重置窗口位置");
            reset.Click += delegate
            {
                Rectangle wa = WorkArea();
                Location = new Point(wa.Right - Width - 12, wa.Top + 12);
                RememberPosition();
                _settings.Save();
            };
            _menu.Items.Add(reset);

            ToolStripMenuItem auto = new ToolStripMenuItem("开机自动启动");
            auto.Click += delegate { ToggleAutoStart(); };
            auto.Name = "autostart";
            _menu.Items.Add(auto);

            _menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exit = new ToolStripMenuItem("退出");
            exit.Click += delegate { Close(); };
            _menu.Items.Add(exit);

            StyleSubMenus(rate);
            StyleSubMenus(opacity);
            StyleSubMenus(uiSize);
        }

        private void StyleSubMenus(ToolStripMenuItem parent)
        {
            parent.DropDown.BackColor = Color.FromArgb(24, 28, 35);
            parent.DropDown.ForeColor = Color.FromArgb(226, 232, 240);
            parent.DropDown.Renderer = _menu.Renderer;
        }

        private void SyncMenuState()
        {
            SetChecked("topmost", _topMost);
            SetChecked("compact", _compact);
            SetChecked("net", _showNet);
            SetChecked("strata", _showStrata);
            SetChecked("maya", _showMaya);
            SetChecked("sess", _showSess);
            SetChecked("comfy", _showComfy);
            SetChecked("autostart", IsAutoStart());

            ToolStripMenuItem rate = _menu.Items["rate"] as ToolStripMenuItem;
            if (rate != null)
                foreach (ToolStripItem it in rate.DropDownItems)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null) mi.Checked = mi.Tag is int && (int)mi.Tag == _interval;
                }

            ToolStripMenuItem span = _menu.Items["sessspan"] as ToolStripMenuItem;
            if (span != null)
                foreach (ToolStripItem it in span.DropDownItems)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Tag is int) mi.Checked = (int)mi.Tag == _sessSpan;
                }
            ToolStripMenuItem lanSpan = _menu.Items["lanspan"] as ToolStripMenuItem;
            if (lanSpan != null)
                foreach (ToolStripItem it in lanSpan.DropDownItems)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Tag is int) mi.Checked = (int)mi.Tag == _lanSessSpan;
                }

            ToolStripMenuItem ui = _menu.Items["uisize"] as ToolStripMenuItem;
            if (ui != null)
            {
                ToolStripMenuItem cur = null;
                foreach (ToolStripItem it in ui.DropDownItems)
                    if (it.Name == "uicur") { cur = it as ToolStripMenuItem; break; }
                if (cur != null) cur.Text = "当前 " + (int)Math.Round(_ui * 100f) + "%　（Ctrl+滚轮可微调）";
                foreach (ToolStripItem it in ui.DropDownItems)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Tag is int)
                        mi.Checked = (int)mi.Tag == (int)Math.Round(_ui * 100f);
                }
            }

            ToolStripMenuItem op = _menu.Items["opacity"] as ToolStripMenuItem;
            if (op != null)
                foreach (ToolStripItem it in op.DropDownItems)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Tag is int)
                        mi.Checked = Math.Abs(_opacity * 100f - (int)mi.Tag) < 1f;
                }
        }

        private void SetChecked(string name, bool value)
        {
            ToolStripMenuItem mi = _menu.Items[name] as ToolStripMenuItem;
            if (mi != null) mi.Checked = value;
        }

        private void CreateTray()
        {
            _trayIcon = BuildTrayIcon();
            _tray = new NotifyIcon();
            _tray.Icon = _trayIcon;
            _tray.Text = "系统监控";
            _tray.Visible = true;
            _tray.ContextMenuStrip = _menu;
            _tray.DoubleClick += delegate
            {
                if (Visible) { Hide(); }
                else { Show(); ApplyTopMost(); Render(); }
            };
        }

        private static Icon BuildTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (GraphicsPath p = Theme.RoundRect(new RectangleF(1, 1, 30, 30), 8))
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new RectangleF(1, 1, 30, 30),
                        Color.FromArgb(38, 48, 62), Color.FromArgb(16, 20, 26), LinearGradientMode.Vertical))
                        g.FillPath(b, p);
                    using (Pen pen = new Pen(Color.FromArgb(90, 64, 196, 245), 1f))
                        g.DrawPath(pen, Theme.RoundRect(new RectangleF(1.5f, 1.5f, 29, 29), 8));

                    Theme.FillRound(g, new RectangleF(7, 17, 3.5f, 8), 1.5f, Theme.Cpu);
                    Theme.FillRound(g, new RectangleF(12.5f, 11, 3.5f, 14), 1.5f, Theme.Gpu);
                    Theme.FillRound(g, new RectangleF(18, 14, 3.5f, 11), 1.5f, Theme.Ram);
                    Theme.FillRound(g, new RectangleF(23.5f, 20, 3.5f, 5), 1.5f, Theme.Disk);
                }
                IntPtr h = bmp.GetHicon();
                return Icon.FromHandle(h);
            }
        }

        private bool IsAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return false;
                    return k.GetValue("FloatMonitor") != null;
                }
            }
            catch { return false; }
        }

        private void ToggleAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (k == null) return;
                    if (IsAutoStart()) k.DeleteValue("FloatMonitor", false);
                    else k.SetValue("FloatMonitor", "\"" + Application.ExecutablePath + "\"");
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法修改开机启动项：" + ex.Message, "系统监控",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ------------------------------------------------------------------
        //  尺寸 / 定位
        // ------------------------------------------------------------------
        private SizeF GetLogicalSize()
        {
            if (_compact) return new SizeF(CompactWidth, CompactHeight());
            return new SizeF(FullWidth, FullHeight());
        }

        private float CompactHeight()
        {
            // 迷你版与主界面的大块顺序一致：AI 服务 → ComfyUI → CPU/GPU/内存/磁盘/网络
            // → 备机硬件 → 费用合计；每块只保留一行主信息。
            Snapshot s = _snap;
            bool showLan = _showStrata && !string.IsNullOrEmpty(_lanUrl);
            bool showMaya = _showMaya;
            bool showAi = showLan || showMaya || _showSess;
            float content = 0f;
            if (showAi)
            {
                content += CompactAiHeadH;
                if (showLan) content += CompactTaskH;
                if (showMaya) content += CompactTaskH;
                content += 8f;
            }
            if (_showComfy) content += CompactTaskH;
            if (showAi || _showComfy) content += 8f;
            content += CompactRowH;                                  // CPU
            if (s != null && s.Gpus.Length > 0) content += CompactRowH; // GPU
            content += CompactRowH;                                  // 内存
            content += CompactRowH;                                  // 磁盘
            if (_showNet) content += CompactNetH;                    // 网络
            if (showLan)
            {
                content += 8f;
                content += CompactLanHwH;                            // 备机硬件
            }
            content += 10f;
            content += CompactCostH;                                 // 费用合计
            return Pad + 26f + 10f + content + Pad;
        }

        private float FullHeight()
        {
            Snapshot s = _snap;
            int drives = s != null ? Math.Max(1, s.Drives.Length) : 1;
            bool gpu = s != null && s.Gpus.Length > 0;

            float h = Pad + 26f + 10f;
            h += 58f + 8f;                        // CPU
            if (gpu) h += 64f + 8f;               // GPU
            h += 58f + 8f;                        // 内存
            h += 26f + 20f * drives + 8f;         // 磁盘
            if (_showNet) h += 24f + 8f;
            if (_showStrata && _lanUrl.Length > 0) h += 58f + 8f;   // 备机硬件
            // AI 服务（备机 Strata / 本机 DeepSeek）与会话进度合并区
            int aiBackends = ((_showStrata && _lanUrl.Length > 0) ? 1 : 0) + (_showMaya ? 1 : 0);
            if (aiBackends > 0 || _showSess)
                h += 52f + aiBackends * 128f + (_showSess ? 158f : 0f) + 12f;
            if (_showComfy) h += 56f + 8f;
            h += 58f + 8f;
            return h + Pad;
        }

        private float ProbeScale()
        {
            // Windows 10+：直接问窗口所在显示器的实际 DPI（最可靠）
            try
            {
                uint dpi = Native.GetDpiForWindow(Handle);
                if (dpi >= 48 && dpi <= 480) return dpi / 96f;
            }
            catch { }

            try
            {
                using (Graphics g = Graphics.FromHwnd(Handle))
                {
                    float s = g.DpiX / 96f;
                    if (s >= 0.5f && s <= 4f) return s;
                }
            }
            catch { }
            return 1f;
        }

        private Size RequiredSize()
        {
            SizeF logical = GetLogicalSize();
            int w = (int)Math.Ceiling((logical.Width + ShadowPad * 2) * _zoom);
            int h = (int)Math.Ceiling((logical.Height + ShadowPad * 2) * _zoom);
            if (w < 80 * _zoom) w = (int)(80 * _zoom);
            if (h < 60 * _zoom) h = (int)(60 * _zoom);
            return new Size(w, h);
        }

        private void ApplySize()
        {
            Size need = RequiredSize();
            if (Size != need)
            {
                Rectangle wa = WorkArea();
                int rightMargin = wa.Right - (Location.X + Width);
                int bottomMargin = wa.Bottom - (Location.Y + Height);
                bool anchorRight = rightMargin >= 0 && rightMargin <= 64;
                bool anchorBottom = bottomMargin >= 0 && bottomMargin <= 64;

                Size = need;

                // 贴边时保持右边距不变，视觉上窗口“朝右上角收缩/展开”
                int x = anchorRight ? wa.Right - Width - rightMargin : Location.X;
                int y = anchorBottom ? wa.Bottom - Height - bottomMargin : Location.Y;
                if (x != Location.X || y != Location.Y) Location = new Point(x, y);

                ClampToScreen();
            }
            Render();
        }

        private Rectangle WorkArea()
        {
            Screen sc = Screen.PrimaryScreen;
            if (IsHandleCreated)
            {
                try { sc = Screen.FromHandle(Handle); } catch { }
            }
            return sc.WorkingArea;
        }

        private void ClampToScreen()
        {
            Rectangle wa = WorkArea();
            int x = Location.X, y = Location.Y;
            if (x + Width > wa.Right) x = wa.Right - Width;
            if (y + Height > wa.Bottom) y = wa.Bottom - Height;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            if (x != Location.X || y != Location.Y) Location = new Point(x, y);
        }

        private void PlaceWindow()
        {
            // 必须在设置 Location 之前取工作区：WorkArea() 按当前句柄所在屏解析，
            // 先挪动会把"新屏的工作区"当成基准，导致右上角回退算错位置。
            Rectangle wa = WorkArea();
            if (_settings.X == int.MinValue)
            {
                Location = new Point(wa.Right - Width - 12, wa.Top + 12);
            }
            else
            {
                // 保存的位置必须整窗落在当前工作区内，否则（显示器拔掉/分辨率变了）回退右上角。
                // 之前只判"与虚拟桌面相交 40px"就接受，窗口会停在屏幕正中或只露一角，看起来像乱跳。
                Rectangle saved = new Rectangle(new Point(_settings.X, _settings.Y), Size);
                if (wa.Contains(saved))
                {
                    Location = new Point(_settings.X, _settings.Y);
                }
                else
                {
                    Location = new Point(wa.Right - Width - 12, wa.Top + 12);
                }
            }

            ClampToScreen();

            // 用 Win32 直接落位，绕开 WinForms 的"首显自动摆放"：
            // StartPosition=Manual 下，WinForms 首次显示仍会按 DesktopBounds 缓存/默认位置
            // 自行 MoveWindow 一次（本窗口实测被拽到 (686,171)），这就是"重启后跑到屏幕中间"的直接原因。
            // SetWindowPos 之后把 Location 读回来同步进 DesktopBounds，WinForms 再摆也是同一个点。
            if (IsHandleCreated)
            {
                Native.SetWindowPos(Handle, _topMost ? new IntPtr(-1) : IntPtr.Zero,
                    Location.X, Location.Y, Width, Height, 0x0010); // SWP_NOACTIVATE
            }
            DesktopBounds = new Rectangle(Location, Size);
        }

        private void RememberPosition()
        {
            _settings.X = Location.X;
            _settings.Y = Location.Y;
        }

        // 位置落盘：立即写（不用防抖），避免进程被强杀时丢掉最后一次拖动的位置
        private void PersistNow()
        {
            RememberPosition();
            try { _settings.Save(); } catch { }
        }

        private void ApplyTopMost()
        {
            TopMost = _topMost;
            if (IsHandleCreated)
            {
                if (_topMost) Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            }
            Render();
        }

        // ------------------------------------------------------------------
        //  渲染
        // ------------------------------------------------------------------
        public void Render()
        {
            if (!IsHandleCreated) return;
            if (_busy > 0) return;
            _busy++;
            try
            {
                SizeF logical = GetLogicalSize();
                int w = (int)Math.Ceiling((logical.Width + ShadowPad * 2) * _zoom);
                int h = (int)Math.Ceiling((logical.Height + ShadowPad * 2) * _zoom);
                if (w <= 0 || h <= 0) return;

                // 复用位图，避免每帧分配造成 GC 抖动
                if (_frame == null || _frame.Width != w || _frame.Height != h)
                {
                    if (_frame != null) _frame.Dispose();
                    _frame = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                }

                using (Graphics g = Graphics.FromImage(_frame))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.Clear(Color.Transparent);
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.ScaleTransform(_zoom, _zoom);
                    PaintContent(g);
                }

                Bitmap final = _frame;
                if (_opacity < 0.999f) final = ApplyOpacity(_frame, _opacity);
                _surface.Present(Handle, final, Left, Top);
            }
            catch (Exception ex) { Log.Write("render: " + ex); }
            finally { _busy--; }
        }

        private Bitmap _frame;
        private Bitmap _fade;

        private Bitmap ApplyOpacity(Bitmap src, float opacity)
        {
            if (_fade == null || _fade.Width != src.Width || _fade.Height != src.Height)
            {
                if (_fade != null) _fade.Dispose();
                _fade = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            }
            Bitmap dst = _fade;
            using (Graphics g = Graphics.FromImage(dst))
            using (ImageAttributes ia = new ImageAttributes())
            {
                ColorMatrix cm = new ColorMatrix();
                cm.Matrix33 = opacity;
                ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                g.Clear(Color.Transparent);
                g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height),
                    0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            return dst;
        }

        public void DumpTo(string path)
        {
            _snap = _sampler.Current != null ? _sampler.Current : Snapshot.Empty();
            SizeF logical = _compact ? new SizeF(CompactWidth, CompactHeight()) : new SizeF(FullWidth, FullHeight());
            _dispCpu = _snap.CpuTotal / 100f;
            _dispRam = _snap.MemTotal > 0 ? (float)((double)(_snap.MemTotal - _snap.MemAvail) / _snap.MemTotal) : 0;
            if (_snap.Gpus.Length > 0) { _dispGpu = _snap.Gpus[0].Util / 100f; _dispVram = _snap.Gpus[0].MemUtil / 100f; }

            AddHist(_cpuHist, _snap.CpuTotal / 100f);
            AddHist(_ramHist, _dispRam);
            AddHist(_gpuHist, _dispGpu);
            for (int i = 1; i < 40; i++)
            {
                AddHist(_cpuHist, Math.Max(0f, Math.Min(1f, (float)(_dispCpu + 0.10 * Math.Sin(i * 0.8)))));
                AddHist(_ramHist, Math.Max(0f, Math.Min(1f, (float)(_dispRam + 0.02 * Math.Sin(i * 0.4)))));
                AddHist(_gpuHist, Math.Max(0f, Math.Min(1f, (float)(_dispGpu + 0.15 * Math.Sin(i * 1.1 + 1)))));
            }

            float scale = _ui;
            int w = (int)Math.Ceiling((logical.Width + ShadowPad * 2) * scale);
            int h = (int)Math.Ceiling((logical.Height + ShadowPad * 2) * scale);
            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.Clear(Color.Transparent);
                    g.ScaleTransform(scale, scale);

                    PaintContent(g);
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        private void PaintContent(Graphics g)
        {
            Snapshot s = _snap ?? Snapshot.Empty();
            float w = _compact ? CompactWidth : FullWidth;
            float h = _compact ? CompactHeight() : FullHeight();

            PaintPanel(g, w, h);

            float x = ShadowPad + Pad;
            float cw = w - Pad * 2f;
            float y = ShadowPad + Pad;

            PaintHeader(g, x, y, cw);
            y += 26f + 10f;

            if (_compact) { PaintCompact(g, x, y, cw, s); return; }

            bool showAi = (_showStrata && !string.IsNullOrEmpty(_lanUrl)) || _showMaya || _showSess;
            if (showAi) y = PaintAi(g, x, y, cw, s);
            if (_showComfy) y = PaintComfy(g, x, y, cw, s);
            if (showAi || _showComfy)
            {
                using (Pen pen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                    g.DrawLine(pen, x, y - 10f, x + cw, y - 10f);
            }
            y = PaintCpu(g, x, y, cw, s);
            if (s.Gpus.Length > 0) y = PaintGpu(g, x, y, cw, s);
            y = PaintRam(g, x, y, cw, s);
            y = PaintDisk(g, x, y, cw, s);
            if (_showNet) y = PaintNet(g, x, y, cw, s);
            if (_showStrata && !string.IsNullOrEmpty(_lanUrl)) y = PaintLanHardware(g, x, y, cw, s);
            PaintTotal(g, x, y, cw, s);
        }

        private void PaintPanel(Graphics g, float w, float h)
        {
            // 外阴影
            for (int i = 5; i >= 1; i--)
            {
                float a = 5f + (5 - i) * 3f;
                RectangleF r = new RectangleF(ShadowPad - i, ShadowPad - i + 1, w + i * 2, h + i * 2 + 2);
                Theme.FillRound(g, r, Radius + i, Color.FromArgb((int)a, 0, 0, 0));
            }

            RectangleF rect = new RectangleF(ShadowPad, ShadowPad, w, h);
            using (GraphicsPath p = Theme.RoundRect(rect, Radius))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new RectangleF(rect.X, rect.Y, rect.Width, rect.Height),
                    Color.FromArgb(250, 22, 27, 34),
                    Color.FromArgb(247, 12, 15, 20),
                    LinearGradientMode.Vertical))
                    g.FillPath(b, p);
            }
            Theme.StrokeRound(g, rect, Radius, Color.FromArgb(210, 45, 55, 68), 1f);

            // 顶部高光
            using (Pen pen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                g.DrawLine(pen, rect.X + 14, rect.Y + 1, rect.Right - 14, rect.Y + 1);
        }

        private void PaintHeader(Graphics g, float x, float y, float w)
        {
            float dotY = y + 11f;

            Color state = Theme.Gpu;
            float load = Math.Max(_snap.CpuTotal, MaxGpu());
            state = Theme.ByLoad(Color.FromArgb(88, 214, 141), load);

            using (SolidBrush halo = new SolidBrush(Color.FromArgb(52, state)))
                g.FillEllipse(halo, x - 2.5f, dotY - 2.5f, 12f, 12f);
            using (SolidBrush b = new SolidBrush(state))
                g.FillEllipse(b, x + 1.5f, dotY + 1.5f, 7f, 7f);

            Theme.Text(g, _compact ? "迷你监控" : "系统监控", Theme.FTitle, Theme.TextPrimary, x + 18f, y - 1f);

            // 右侧按钮
            RectangleF closeR = new RectangleF(x + w - 20f, y + 2f, 20f, 20f);
            RectangleF compactR = new RectangleF(x + w - 52f, y + 2f, 20f, 20f);
            _closeRect = closeR; _compactRect = compactR;

            if (_hoverBtn == 1)
                Theme.FillRound(g, closeR, 6f, Color.FromArgb(80, 255, 120, 120));
            if (_hoverBtn == 0)
                Theme.FillRound(g, compactR, 6f, Color.FromArgb(56, 255, 255, 255));

            using (Pen pen = new Pen(Color.FromArgb(185, 226, 235, 245), 1.6f))
            {
                float cx = closeR.X + closeR.Width / 2f, cy = closeR.Y + closeR.Height / 2f;
                g.DrawLine(pen, cx - 4f, cy - 4f, cx + 4f, cy + 4f);
                g.DrawLine(pen, cx + 4f, cy - 4f, cx - 4f, cy + 4f);
            }

            using (Pen pen = new Pen(Color.FromArgb(185, 226, 235, 245), 1.6f))
            {
                float cx = compactR.X + compactR.Width / 2f, cy = compactR.Y + compactR.Height / 2f;
                if (_compact)
                {
                    // 展开：四角
                    g.DrawLine(pen, cx - 4.5f, cy - 4.5f, cx - 4.5f, cy - 1f);
                    g.DrawLine(pen, cx - 4.5f, cy - 4.5f, cx - 1f, cy - 4.5f);
                    g.DrawLine(pen, cx + 4.5f, cy + 4.5f, cx + 4.5f, cy + 1f);
                    g.DrawLine(pen, cx + 4.5f, cy + 4.5f, cx + 1f, cy + 4.5f);
                }
                else
                {
                    g.DrawLine(pen, cx - 4.5f, cy - 2.5f, cx + 4.5f, cy - 2.5f);
                    g.DrawLine(pen, cx - 4.5f, cy + 2.5f, cx + 2.5f, cy + 2.5f);
                }
            }

            // 分割线
            using (Pen pen = new Pen(Color.FromArgb(34, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y + 24f, x + w, y + 24f);
        }

        private RectangleF _closeRect, _compactRect;

        private float MaxGpu()
        {
            float m = 0;
            foreach (GpuData g in _snap.Gpus) m = Math.Max(m, g.Util);
            return m;
        }

        private float PaintCpu(Graphics g, float x, float y, float w, Snapshot s)
        {
            float pct = _dispCpu;

            Theme.Text(g, "CPU", Theme.FLabel, Theme.TextLabel, x, y + 1f);
            Theme.BigValue(g, Fmt.PctNum(s.CpuTotal), "%", x + w, y - 8f);

            Theme.Bar(g, new RectangleF(x, y + 28f, w, 7f), pct, Theme.Cpu);

            Theme.Seg[] sub;
            if (s.BaseMhz > 0)
            {
                sub = new Theme.Seg[] {
                    Theme.S(s.CoreCount.ToString()), Theme.G(5), Theme.M("核"),
                    Theme.G(11), Theme.M("·"), Theme.G(11),
                    Theme.S(Fmt.GhzNum(s.BaseMhz)), Theme.G(4), Theme.M("GHz")
                };
            }
            else
            {
                sub = new Theme.Seg[] { Theme.S(s.CoreCount.ToString()), Theme.G(5), Theme.M("核") };
            }
            Theme.RichLeft(g, sub, x, y + 40f);

            PaintCoreBars(g, x + w - 118f, y + 39f, 118f, 16f, s.Cores);
            return y + 58f + 8f;
        }

        private void PaintCoreBars(Graphics g, float x, float y, float w, float h, float[] cores)
        {
            if (cores == null || cores.Length == 0) return;
            int n = cores.Length;
            float slot = w / n;
            float barW = Math.Max(1.6f, Math.Min(4.2f, slot - 1.6f));

            for (int i = 0; i < n; i++)
            {
                float pct = cores[i] / 100f;
                RectangleF track = new RectangleF(x + i * slot, y, barW, h);
                Theme.FillRound(g, track, barW / 2f, Color.FromArgb(90, 66, 80, 100));

                float bh = Math.Max(1.6f, h * pct);
                if (pct > 0.01f)
                {
                    RectangleF fill = new RectangleF(x + i * slot, y + (h - bh), barW, bh);
                    Color c = Theme.ByLoad(Theme.Cpu, pct * 100f);
                    Theme.FillRound(g, fill, barW / 2f, Color.FromArgb(240, c));
                }
            }
        }

        private float PaintGpu(Graphics g, float x, float y, float w, Snapshot s)
        {
            GpuData gpu = s.Gpus[0];

            Theme.Text(g, "GPU", Theme.FLabel, Theme.TextLabel, x, y + 1f);
            Theme.TextEllipsis(g, CleanGpuName(gpu.Name), Theme.FSmall, Theme.TextSub,
                x + 45f, y + 4f, w - 195f);
            Theme.BigValue(g, Fmt.PctNum(gpu.Util), "%", x + w, y - 8f);

            Theme.Bar(g, new RectangleF(x, y + 28f, w, 7f), _dispGpu, Theme.Gpu);

            // 显存占用条
            float vram = gpu.MemTotal > 0 ? gpu.MemUtil / 100f : 0f;
            Theme.FillRound(g, new RectangleF(x, y + 39f, w, 4f), 2f, Color.FromArgb(255, 40, 48, 61));
            if (vram > 0.004f)
            {
                RectangleF vf = new RectangleF(x, y + 39f,
                    Math.Max(4f, w * Math.Max(0f, Math.Min(1f, _dispVram))), 4f);
                Theme.FillRound(g, vf, 2f, Color.FromArgb(220, Theme.Gpu));
            }

            // 左：显存用量（重点）  右：温度 / 功耗 / 风扇
            List<Theme.Seg> left = new List<Theme.Seg>(8);
            left.Add(Theme.M("显存"));
            left.Add(Theme.G(7));
            left.Add(Theme.S(Fmt.Gb(gpu.MemUsed)));
            left.Add(Theme.G(4));
            left.Add(Theme.M("/"));
            left.Add(Theme.G(4));
            left.Add(Theme.S(Fmt.Gb(gpu.MemTotal)));
            left.Add(Theme.G(5));
            left.Add(Theme.M("GB"));
            Theme.RichLeft(g, left.ToArray(), x, y + 47f);

            List<Theme.Seg> right = new List<Theme.Seg>(10);
            if (gpu.PState >= 0)
            {
                right.Add(Theme.M("P" + gpu.PState));
            }
            if (gpu.Temp > 0)
            {
                if (right.Count > 0) right.Add(Theme.G(12));
                right.Add(Theme.S(gpu.Temp.ToString()));
                right.Add(Theme.M("℃"));
            }
            if (gpu.Power > 0)
            {
                if (right.Count > 0) right.Add(Theme.G(12));
                right.Add(Theme.S(gpu.Power.ToString("0")));
                right.Add(Theme.G(4));
                right.Add(Theme.M("W"));
            }
            if (gpu.Fan > 0)
            {
                if (right.Count > 0) right.Add(Theme.G(12));
                right.Add(Theme.M("风扇"));
                right.Add(Theme.G(5));
                right.Add(Theme.S(gpu.Fan.ToString()));
                right.Add(Theme.M("%"));
            }
            if (right.Count > 0) Theme.RichRight(g, right.ToArray(), x + w, y + 47f);

            return y + 64f + 8f;
        }

        private static string CleanGpuName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "GPU";
            return name.Replace("NVIDIA GeForce ", "").Replace("NVIDIA ", "");
        }

        private float PaintRam(Graphics g, float x, float y, float w, Snapshot s)
        {
            ulong used = s.MemTotal > s.MemAvail ? s.MemTotal - s.MemAvail : 0;
            float pct = s.MemTotal > 0 ? (float)(100.0 * used / s.MemTotal) : 0f;

            Theme.Text(g, "内存", Theme.FLabel, Theme.TextLabel, x, y + 1f);
            Theme.BigValue(g, Fmt.PctNum(pct), "%", x + w, y - 8f);

            Theme.Bar(g, new RectangleF(x, y + 28f, w, 7f), _dispRam, Theme.Ram);

            // 左：物理内存  右：页面文件
            List<Theme.Seg> left = new List<Theme.Seg>(10);
            left.Add(Theme.M("已用"));
            left.Add(Theme.G(7));
            left.Add(Theme.S(Fmt.Gb(used)));
            left.Add(Theme.G(4));
            left.Add(Theme.M("/"));
            left.Add(Theme.G(4));
            left.Add(Theme.S(Fmt.Gb(s.MemTotal)));
            left.Add(Theme.G(5));
            left.Add(Theme.M("GB"));
            Theme.RichLeft(g, left.ToArray(), x, y + 40f);

            if (s.PageTotal > 0)
            {
                List<Theme.Seg> right = new List<Theme.Seg>(8);
                right.Add(Theme.M("页面"));
                right.Add(Theme.G(7));
                right.Add(Theme.S(Fmt.Gb(s.PageTotal - s.PageAvail)));
                right.Add(Theme.G(4));
                right.Add(Theme.M("/"));
                right.Add(Theme.G(4));
                right.Add(Theme.S(Fmt.Gb(s.PageTotal)));
                right.Add(Theme.G(5));
                right.Add(Theme.M("GB"));
                Theme.RichRight(g, right.ToArray(), x + w, y + 40f);
            }

            return y + 58f + 8f;
        }

        private float PaintDisk(Graphics g, float x, float y, float w, Snapshot s)
        {
            Theme.Text(g, "磁盘", Theme.FLabel, Theme.TextLabel, x, y + 1f);

            // 右侧：读写速度（数字加强）
            if (!double.IsNaN(s.DiskReadBps))
            {
                string rn, ru, wn, wu;
                Fmt.RateParts(s.DiskReadBps, out rn, out ru);
                Fmt.RateParts(s.DiskWriteBps, out wn, out wu);
                Theme.Seg[] io = new Theme.Seg[] {
                    Theme.M("读"), Theme.G(7), Theme.S(rn), Theme.G(4), Theme.M(ru.Trim()),
                    Theme.G(22), Theme.M("写"), Theme.G(7), Theme.S(wn), Theme.G(4), Theme.M(wu.Trim())
                };
                Theme.RichRight(g, io, x + w, y + 2f);
            }

            float ry = y + 22f;
            int shown = 0;
            foreach (DriveData d in s.Drives)
            {
                if (shown >= 3) break;
                float pct = d.UsedPct / 100f;
                Color c = Theme.ByLoad(Theme.Disk, d.UsedPct);

                Theme.Text(g, d.Name, Theme.FSmall, Color.FromArgb(198, 210, 224), x, ry + 1f);

                float bx = x + 30f;
                float bw = Math.Max(40f, w - 30f - 152f);
                Theme.FillRound(g, new RectangleF(bx, ry + 7f, bw, 5f), 2.5f, Color.FromArgb(255, 40, 48, 61));
                if (pct > 0.004f)
                    Theme.FillRound(g, new RectangleF(bx, ry + 7f, Math.Max(4f, bw * Math.Min(1f, pct)), 5f),
                        2.5f, Color.FromArgb(235, c));

                string bn, bu;
                Fmt.BytesParts((double)d.Free, out bn, out bu);
                Theme.Seg[] right = new Theme.Seg[] {
                    Theme.S(Fmt.Pct(d.UsedPct)), Theme.G(7), Theme.M("·"),
                    Theme.G(7), Theme.M("剩"), Theme.G(7), Theme.S(bn), Theme.G(4), Theme.M(bu.Trim())
                };
                Theme.RichRight(g, right, x + w, ry);

                ry += 20f;
                shown++;
            }

            return y + 26f + 20f * Math.Max(1, Math.Min(3, s.Drives.Length)) + 8f;
        }

        private float PaintNet(Graphics g, float x, float y, float w, Snapshot s)
        {
            Theme.Text(g, "网络", Theme.FLabel, Theme.TextLabel, x, y + 1f);

            if (double.IsNaN(s.NetDownBps))
            {
                Theme.TextRight(g, "不可用", Theme.FSub, Theme.TextMuted, x + w, y + 2f);
                return y + 24f + 8f;
            }

            string dn, du, un, uu;
            Fmt.RateParts(s.NetDownBps, out dn, out du);
            Fmt.RateParts(s.NetUpBps, out un, out uu);
            Theme.Seg[] segs = new Theme.Seg[] {
                Theme.M("↓"), Theme.G(7), Theme.S(dn), Theme.G(4), Theme.M(du.Trim()),
                Theme.G(24), Theme.M("↑"), Theme.G(7), Theme.S(un), Theme.G(4), Theme.M(uu.Trim())
            };
            Theme.RichRight(g, segs, x + w, y + 2f);
            return y + 24f + 8f;
        }

        private static void DrawMiniMeter(Graphics g, float x, float y, float w, string label,
            float pct, string value, Color accent)
        {
            float labelW = Theme.Measure(g, label, Theme.FSmall);
            float valW = value.Length > 0 ? Theme.Measure(g, value, Theme.FSmall) : 0f;
            Theme.Text(g, label, Theme.FSmall, Theme.TextSub, x, y);
            if (value.Length > 0) Theme.TextRight(g, value, Theme.FSmall, Theme.TextLabel, x + w, y);
            float bx = x + labelW + 5f;
            float bw = w - labelW - valW - 12f;
            if (bw < 14f) bw = 14f;
            Theme.FillRound(g, new RectangleF(bx, y + 5f, bw, 4f), 2f, Color.FromArgb(255, 40, 48, 61));
            float p = Math.Max(0f, Math.Min(1f, pct));
            if (p > 0.004f)
                Theme.FillRound(g, new RectangleF(bx, y + 5f, Math.Max(2f, bw * p), 4f), 2f,
                    Theme.ByLoad(accent, p * 100f));
        }

        private float PaintLanHardware(Graphics g, float x, float y, float w, Snapshot s)
        {
            using (Pen pen = new Pen(Color.FromArgb(18, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y - 4f, x + w, y - 4f);

            bool ok = s.LanHwOk;
            string host = _lanUrl == null ? "" : _lanUrl.Replace("http://", "").Replace("https://", "").TrimEnd('/');
            Theme.Text(g, "备机", Theme.FSubBold, Theme.TextLabel, x, y);
            float lw = Theme.Measure(g, "备机", Theme.FSubBold);

            string right = ok ? "在线" : "离线";
            if (ok)
            {
                if (s.LanGpuTemp > 0) right += " · " + s.LanGpuTemp.ToString("0") + "℃";
                if (s.LanGpuPower > 0) right += " · " + s.LanGpuPower.ToString("0") + "W";
            }
            float rw = Theme.Measure(g, right, Theme.FSmall);
            Theme.TextRight(g, right, Theme.FSmall,
                ok ? Color.FromArgb(120, 205, 165) : Color.FromArgb(150, 120, 120), x + w, y + 2f);
            float dotX = x + w - rw - 9f;
            using (SolidBrush dot = new SolidBrush(ok ? Color.FromArgb(120, 205, 165) : Color.FromArgb(150, 120, 120)))
                g.FillEllipse(dot, dotX, y + 7f, 5f, 5f);

            if (host.Length > 0)
            {
                float hx = x + lw + 8f;
                float avail = dotX - 6f - hx;
                if (avail > 20f)
                    Theme.TextEllipsis(g, host, Theme.FSmall, Theme.TextMuted, hx, y + 2f, avail);
            }

            float colW = (w - 16f) / 2f;
            float cpuPct = ok ? s.LanCpu / 100f : 0f;
            float gpuPct = ok ? s.LanGpuUtil / 100f : 0f;
            float vramPct = ok && s.LanGpuMemTotal > 0 ? (float)((double)s.LanGpuMemUsed / s.LanGpuMemTotal) : 0f;
            float ramPct = ok && s.LanRamTotal > 0 ? (float)((double)s.LanRamUsed / s.LanRamTotal) : 0f;
            DrawMiniMeter(g, x, y + 17f, colW, "CPU", cpuPct,
                ok ? s.LanCpu.ToString("0.0") + "%" : "—", Theme.Cpu);
            DrawMiniMeter(g, x + colW + 16f, y + 17f, colW, "GPU", gpuPct,
                ok ? s.LanGpuUtil.ToString("0") + "%" : "—", Theme.Gpu);
            DrawMiniMeter(g, x, y + 31f, colW, "显存", vramPct,
                ok && s.LanGpuMemTotal > 0 ? Fmt.Gb(s.LanGpuMemUsed) + "/" + Fmt.Gb(s.LanGpuMemTotal) + "G" : "—", Theme.Gpu);
            DrawMiniMeter(g, x + colW + 16f, y + 31f, colW, "内存", ramPct,
                ok && s.LanRamTotal > 0 ? Fmt.Gb(s.LanRamUsed) + "/" + Fmt.Gb(s.LanRamTotal) + "G" : "—", Theme.Ram);

            List<Theme.Seg> foot = new List<Theme.Seg>(12);
            if (ok)
            {
                if (s.LanGpuName.Length > 0)
                {
                    foot.Add(Theme.M("GPU"));
                    foot.Add(Theme.G(5));
                    foot.Add(Theme.S(CleanGpuName(s.LanGpuName)));
                }
                if (s.LanDiskReadMBs > 0 || s.LanDiskWriteMBs > 0 || s.LanGpuName.Length > 0)
                {
                    if (foot.Count > 0) foot.Add(Theme.G(12));
                    foot.Add(Theme.M("磁盘"));
                    foot.Add(Theme.G(5));
                    foot.Add(Theme.M("读 "));
                    foot.Add(Theme.S(s.LanDiskReadMBs.ToString("0.0")));
                    foot.Add(Theme.G(5));
                    foot.Add(Theme.M("写 "));
                    foot.Add(Theme.S(s.LanDiskWriteMBs.ToString("0.0")));
                    foot.Add(Theme.G(4));
                    foot.Add(Theme.M("MB/s"));
                }
                if (foot.Count == 0) foot.Add(Theme.M("—"));
            }
            else
            {
                foot.Add(Theme.M("备机离线"));
            }
            Theme.RichLeft(g, foot.ToArray(), x, y + 45f);
            return y + 58f + 8f;
        }

        // ------------------------------------------------------------------
        //  Strata 大模型用量：三栏统计 + 实时速度走势
        // ------------------------------------------------------------------
        private float PaintStrata(Graphics g, float x, float y, float w, Snapshot s)
        {
            // 与硬件区之间的细分隔线
            using (Pen pen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y - 10f, x + w, y - 10f);

            Theme.Text(g, "Strata", Theme.FLabel, Theme.TextLabel, x, y + 1f);

            // 计时信息：已跑多久 / 预计总时长 / 队列等待
            if (s.LocalBusy)
            {
                string timing = "已跑 " + Fmt.Duration(s.LocalElapsed);
                if (s.LocalTokPerS >= 1 && s.LocalMaxTok > s.LocalGen)
                {
                    double remain = (s.LocalMaxTok - s.LocalGen) / s.LocalTokPerS;
                    if (remain > 0 && remain < 36000)
                        timing += " · 总≈" + Fmt.Duration(s.LocalElapsed + remain);
                }
                if (s.LocalQueued > 0)
                    timing += " · 队列 " + s.LocalQueued;

                float lw2 = Theme.Measure(g, "Strata", Theme.FLabel) + 14f;
                Theme.Text(g, timing, Theme.FSmall, Theme.TextMuted, x + lw2, y + 4f);
            }
            else if (s.LocalQueued > 0)
            {
                float lw2 = Theme.Measure(g, "Strata", Theme.FLabel) + 14f;
                Theme.Text(g, "队列 " + s.LocalQueued, Theme.FSmall, Theme.TextMuted, x + lw2, y + 4f);
            }

            if (!s.TokFound)
            {
                Theme.TextRight(g, "未检测到日志", Theme.FSub, Theme.TextMuted, x + w, y + 3f);
                return y + 26f;
            }

            // 右上角：状态（空闲 / 读取提示 / 生成中）+ 速度
            int state = s.TokState;
            if (state == 3)
            {
                Theme.TextRight(g, "● 服务已停止", Theme.FSub, Color.FromArgb(190, 120, 120), x + w, y + 3f);
            }
            else if (state == 0)
            {
                string idleTxt;
                if (s.TokReqLastMin > 0) idleTxt = "空闲 · " + s.TokReqLastMin + " 次/分";
                else if (s.TokIdleSec > 60 && s.TokIdleSec < 86400) idleTxt = "已空闲 " + Fmt.Duration(s.TokIdleSec);
                else idleTxt = "空闲";
                Theme.TextRight(g, idleTxt, Theme.FSub, Theme.TextMuted, x + w, y + 3f);
            }
            else
            {
                bool prefill = state == 1;
                Color accent = prefill ? Theme.Cpu : Theme.Strata;
                string label = prefill ? "读取提示" : "生成中";

                string num = "";
                if (s.TokRate >= 0.5f)
                {
                    if (s.TokRate >= 1000f) num = (s.TokRate / 1000f).ToString("0.0") + "K";
                    else if (s.TokRate >= 100f) num = ((int)Math.Round(s.TokRate)).ToString();
                    else num = s.TokRate.ToString("0.0");
                }

                float labW = Theme.Measure(g, label, Theme.FSub);
                float numW = num.Length > 0 ? Theme.Measure(g, num, Theme.FSubBold) : 0f;
                float unitW = num.Length > 0 ? Theme.Measure(g, "tok/s", Theme.FSub) : 0f;
                float total = labW + (num.Length > 0 ? 10f + numW + 5f + unitW : 0f);
                float right = x + w;
                float startX = right - total;

                float dotX = startX - 13f;
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(56, accent)))
                    g.FillEllipse(halo, dotX - 3f, y + 2f, 12f, 12f);
                using (SolidBrush dot = new SolidBrush(accent))
                    g.FillEllipse(dot, dotX, y + 5f, 6f, 6f);

                Theme.Text(g, label, Theme.FSub, prefill ? Theme.Cpu : Theme.TextLabel, startX, y + 3f);
                if (num.Length > 0)
                {
                    Theme.Text(g, num, Theme.FSubBold, accent, startX + labW + 10f, y + 1f);
                    Theme.Text(g, "tok/s", Theme.FSub, Theme.TextMuted, startX + labW + 10f + numW + 5f, y + 3f);
                }
            }

            // 计费口径：今日 / 累计 的 输入、输出、费用
            bool peak = Price.IsPeak(DateTime.Now);
            double ratio = s.TokHitRatio;
            double costToday = s.TokCostToday;
            double costTotal = s.TokCostTotal;
            int hitPct = (int)Math.Round((ratio < 0 ? 0.95 : ratio) * 100);

            List<Theme.Seg> r1 = new List<Theme.Seg>(16);
            r1.Add(Theme.M("今日"));
            r1.Add(Theme.G(10));
            r1.Add(Theme.M("输入"));
            r1.Add(Theme.G(6));
            AddTok(r1, s.TokHitToday + s.TokMissToday + s.TokUnsplitToday);
            r1.Add(Theme.M("(" + hitPct + "%)"));
            r1.Add(Theme.G(14));
            r1.Add(Theme.M("输出"));
            r1.Add(Theme.G(6));
            AddTok(r1, s.TokGenToday);
            r1.Add(Theme.G(14));
            r1.Add(Theme.C("¥" + costToday.ToString("0.00")));
            Theme.RichLeft(g, r1.ToArray(), x, y + 26f);

            List<Theme.Seg> r2 = new List<Theme.Seg>(16);
            r2.Add(Theme.M("累计"));
            r2.Add(Theme.G(10));
            r2.Add(Theme.M("输入"));
            r2.Add(Theme.G(6));
            AddTok(r2, s.TokHitTotal + s.TokMissTotal + s.TokUnsplitTotal);
            r2.Add(Theme.M("(" + hitPct + "%)"));
            r2.Add(Theme.G(14));
            r2.Add(Theme.M("输出"));
            r2.Add(Theme.G(6));
            AddTok(r2, s.TokGenTotal);
            r2.Add(Theme.G(14));
            r2.Add(Theme.C("¥" + costTotal.ToString("0.00")));
            Theme.RichLeft(g, r2.ToArray(), x, y + 48f);

            // 局域网实例
            float blockH = 74f;
            if (s.LanEnabled)
            {
                blockH = s.LanHasTotals ? 150f : 132f;
                float ly = y + 76f;

                Theme.Text(g, "局域网", Theme.FSmall, Theme.TextMuted, x, ly);
                string host = _lanUrl.Replace("http://", "").Replace("https://", "").TrimEnd('/');
                float lw = Theme.Measure(g, "局域网", Theme.FSmall) + 8f;
                Theme.Text(g, host, Theme.FSmall, Theme.TextMuted, x + lw, ly);

                bool up = s.LanUp;
                if (up && s.LanBusy)
                {
                    float hostW = Theme.Measure(g, host, Theme.FSmall);
                    string lt = "· 已跑 " + Fmt.Duration(s.LanElapsed);
                    if (s.LanTokPerS >= 1 && s.LanMaxTok > s.LanGen)
                    {
                        double rem = (s.LanMaxTok - s.LanGen) / s.LanTokPerS;
                        if (rem > 0 && rem < 36000) lt += " · 总≈" + Fmt.Duration(s.LanElapsed + rem);
                    }
                    if (s.LanQueued > 0) lt += " · 队列 " + s.LanQueued;

                    // 右侧是状态+速率，位置不够就只留「已跑」
                    float avail = (x + w) - (x + lw + hostW + 6f) - 110f;
                    if (Theme.Measure(g, lt, Theme.FSmall) > avail)
                        lt = "· 已跑 " + Fmt.Duration(s.LanElapsed);
                    Theme.Text(g, lt, Theme.FSmall, Theme.TextMuted, x + lw + hostW + 6f, ly);
                }
                Color dotColor = up ? Color.FromArgb(90, 200, 150) : Color.FromArgb(120, 128, 138);
                string st = up ? (s.LanBusy ? "生成中" : "空闲") : "离线";
                Color stColor = up
                    ? (s.LanBusy ? Theme.Strata : Color.FromArgb(120, 205, 165))
                    : Theme.TextMuted;

                float right = x + w;
                float rateW = 0f;
                if (up && s.LanBusy && s.LanTokPerS >= 1)
                {
                    string rs = s.LanTokPerS >= 1000
                        ? (s.LanTokPerS / 1000.0).ToString("0.0") + "K"
                        : ((int)Math.Round(s.LanTokPerS)).ToString();
                    rateW = Theme.Measure(g, rs + " tok/s", Theme.FSmall) + 8f;
                    Theme.TextRight(g, rs + " tok/s", Theme.FSmall, Theme.TextSub, right, ly);
                    right -= rateW;
                }

                float sw = Theme.Measure(g, st, Theme.FSmall);
                Theme.TextRight(g, st, Theme.FSmall, stColor, right, ly);
                float dotX = right - sw - 11f;
                using (SolidBrush dot = new SolidBrush(dotColor))
                    g.FillEllipse(dot, dotX, ly + 5f, 5f, 5f);

                List<Theme.Seg> ts = new List<Theme.Seg>(16);
                if (s.LanHasTotals)
                {
                    double lanRatio = s.LanInTokens > 0 ? (double)s.LanHitTokens / s.LanInTokens : -1;
                    int lanPct = (int)Math.Round((lanRatio < 0 ? 0.95 : lanRatio) * 100);

                    // 今日：本进程观察窗口内的增量（引擎重启/跨日会归零）
                    List<Theme.Seg> lt = new List<Theme.Seg>(16);
                    lt.Add(Theme.M("今日"));
                    lt.Add(Theme.G(10));
                    lt.Add(Theme.M("输入"));
                    lt.Add(Theme.G(6));
                    AddTok(lt, s.LanPromptToday);
                    lt.Add(Theme.G(14));
                    lt.Add(Theme.M("输出"));
                    lt.Add(Theme.G(6));
                    AddTok(lt, s.LanOutToday);
                    lt.Add(Theme.G(14));
                    lt.Add(Theme.C("¥" + s.LanCostToday.ToString("0.00")));
                    Theme.RichLeft(g, lt.ToArray(), x, ly + 18f);

                    // 累计：引擎自启动以来的总量；费用是增量账本（按请求时刻单价入账）
                    ts.Add(Theme.M("累计"));
                    ts.Add(Theme.G(10));
                    ts.Add(Theme.M("输入"));
                    ts.Add(Theme.G(6));
                    AddTok(ts, s.LanInTokens);
                    ts.Add(Theme.M("(" + lanPct + "%)"));
                    ts.Add(Theme.G(14));
                    ts.Add(Theme.M("输出"));
                    ts.Add(Theme.G(6));
                    AddTok(ts, s.LanOutTotal);
                    ts.Add(Theme.G(14));
                    ts.Add(Theme.C("¥" + s.LanCostTotal.ToString("0.00")));
                }
                else
                {
                    ts.Add(Theme.M(s.LanUp ? "需要 API key" : "—"));
                }
                Theme.RichLeft(g, ts.ToArray(), x, ly + (s.LanHasTotals ? 40f : 18f));
            }

            return y + blockH + 12f;
        }

        // ------------------------------------------------------------------
        //  本地 DeepSeek 模型（Delta serve_ds41）：状态 / 输出速度 / 进度
        // ------------------------------------------------------------------
        private static string MayaStateLabel(Snapshot s)
        {
            if (!s.MayaUp) return "未运行";
            if (!s.MayaBusy)
            {
                if (s.MayaQueued > 0 || s.MayaState == "queued") return "排队中";
                return s.MayaState == "unloaded" ? "未加载" : "空闲";
            }
            if (s.MayaState == "reading" || s.MayaPhase == "reading the prompt") return "读取提示";
            if (!string.IsNullOrEmpty(s.MayaPhase))
            {
                if (s.MayaPhase.StartsWith("writing a tool call", StringComparison.Ordinal)) return "调用工具";
                // 旧 Delta 引擎在工具调用参数持续生成期间上报的是 tool call complete（日志里也是这个 phase），
                // 以前它被落到“生成中”；同样归入“调用工具”，切回 Delta 时也能直接看出来。
                if (s.MayaPhase.StartsWith("tool call", StringComparison.Ordinal)) return "调用工具";
                if (s.MayaPhase == "thinking") return "思考中";
                if (s.MayaPhase == "answering") return "回答中";
            }
            return "生成中";
        }

        private static string RateText(double v)
        {
            if (v >= 1000) return (v / 1000.0).ToString("0.0") + "K";
            if (v >= 100) return ((int)Math.Round(v)).ToString();
            return v.ToString("0.0");
        }

        private float PaintMaya(Graphics g, float x, float y, float w, Snapshot s)
        {
            using (Pen pen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y - 10f, x + w, y - 10f);

            Theme.Text(g, "本地模型", Theme.FLabel, Theme.TextLabel, x, y + 1f);
            float labelW = Theme.Measure(g, "本地模型", Theme.FLabel);

            bool reading = s.MayaUp && s.MayaBusy && (s.MayaState == "reading" || s.MayaPhase == "reading the prompt");
            bool generating = s.MayaUp && s.MayaBusy && !reading;
            bool queuedOnly = s.MayaUp && !s.MayaBusy && (s.MayaState == "queued" || s.MayaQueued > 0);
            double speed = generating ? s.MayaTokPerS : (reading ? s.MayaPrefillTokPerS : 0);

            // 右上角：状态点 + 状态 + 实时速度
            string stateTxt = MayaStateLabel(s);
            Color accent = !s.MayaUp ? Color.FromArgb(150, 120, 120)
                : (reading ? Theme.Cpu : (generating ? Theme.Strata : (queuedOnly ? Color.FromArgb(255, 209, 102) : Color.FromArgb(120, 205, 165))));
            string num = speed >= 0.5 ? RateText(speed) : "";
            string unit = num.Length > 0 ? "tok/s" : "";
            float stW = Theme.Measure(g, stateTxt, Theme.FSub);
            float numW = num.Length > 0 ? Theme.Measure(g, num, Theme.FSubBold) : 0f;
            float unitW = unit.Length > 0 ? Theme.Measure(g, unit, Theme.FSub) : 0f;
            float total = stW + (num.Length > 0 ? 10f + numW + 5f + unitW : 0f);
            float startX = x + w - total;

            float dotX = startX - 13f;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(s.MayaUp ? 56 : 30, accent)))
                g.FillEllipse(halo, dotX - 3f, y + 2f, 12f, 12f);
            using (SolidBrush dot = new SolidBrush(accent))
                g.FillEllipse(dot, dotX, y + 5f, 6f, 6f);

            Theme.Text(g, stateTxt, Theme.FSub, s.MayaUp ? ((s.MayaBusy || queuedOnly) ? accent : Theme.TextSub) : Color.FromArgb(170, 130, 130), startX, y + 3f);
            if (num.Length > 0)
            {
                Theme.Text(g, num, Theme.FSubBold, accent, startX + stW + 10f, y + 1f);
                Theme.Text(g, unit, Theme.FSub, Theme.TextMuted, startX + stW + 10f + numW + 5f, y + 3f);
            }

            // 模型名（标题与右侧状态之间的剩余空间，放不下就省略号）
            if (!string.IsNullOrEmpty(s.MayaModel))
            {
                float mx = x + labelW + 10f;
                float avail = dotX - 8f - mx;
                if (avail > 30f)
                    Theme.TextEllipsis(g, s.MayaModel, Theme.FSmall, Theme.TextMuted, mx, y + 3f, avail);
            }

            if (!s.MayaUp)
            {
                string host = _mayaUrl == null ? "" : _mayaUrl.Replace("http://", "").Replace("https://", "").TrimEnd('/');
                Theme.Text(g, "未检测到本地模型服务" + (host.Length > 0 ? "（" + host + "）" : ""), Theme.FSmall, Theme.TextMuted, x, y + 26f);
            }
            else
            {
                // 第二行：输出进度 / 读取进度 / 已跑时长 / 队列
                List<Theme.Seg> r1 = new List<Theme.Seg>(16);
                if (s.MayaBusy && reading)
                {
                    if (s.MayaReadTotal > 0)
                    {
                        r1.Add(Theme.M("读取"));
                        r1.Add(Theme.G(6));
                        AddTok(r1, s.MayaReadPrompt);
                        r1.Add(Theme.G(4));
                        r1.Add(Theme.M("/"));
                        r1.Add(Theme.G(4));
                        AddTok(r1, s.MayaReadTotal);
                    }
                    else
                    {
                        r1.Add(Theme.M("读取提示"));
                    }
                    r1.Add(Theme.G(14));
                    r1.Add(Theme.M("已跑"));
                    r1.Add(Theme.G(6));
                    r1.Add(Theme.S(Fmt.Duration(s.MayaElapsed)));
                    if (s.MayaReadingEta > 0)
                    {
                        r1.Add(Theme.G(14));
                        r1.Add(Theme.M("还需≈"));
                        r1.Add(Theme.G(6));
                        r1.Add(Theme.S(s.MayaReadingEta < 1 ? "<1 秒" : Fmt.Duration(s.MayaReadingEta)));
                    }
                    if (s.MayaQueued > 0)
                    {
                        r1.Add(Theme.G(14));
                        r1.Add(Theme.M("队列"));
                        r1.Add(Theme.G(6));
                        r1.Add(Theme.S(s.MayaQueued.ToString()));
                    }
                }
                else if (s.MayaBusy)
                {
                    r1.Add(Theme.M("输出"));
                    r1.Add(Theme.G(6));
                    AddTok(r1, s.MayaGenerated);
                    if (s.MayaMaxTokens > 0)
                    {
                        r1.Add(Theme.G(4));
                        r1.Add(Theme.M("/"));
                        r1.Add(Theme.G(4));
                        AddTok(r1, s.MayaMaxTokens);
                    }
                    r1.Add(Theme.G(14));
                    r1.Add(Theme.M("已跑"));
                    r1.Add(Theme.G(6));
                    r1.Add(Theme.S(Fmt.Duration(s.MayaElapsed)));
                    if (s.MayaQueued > 0)
                    {
                        r1.Add(Theme.G(14));
                        r1.Add(Theme.M("队列"));
                        r1.Add(Theme.G(6));
                        r1.Add(Theme.S(s.MayaQueued.ToString()));
                    }
                }
                else
                {
                    r1.Add(Theme.M(s.MayaQueued > 0 ? "队列" : (queuedOnly ? "准备中" : "待命中")));
                    if (s.MayaQueued > 0)
                    {
                        r1.Add(Theme.G(6));
                        r1.Add(Theme.S(s.MayaQueued.ToString()));
                    }
                }
                Theme.RichLeft(g, r1.ToArray(), x, y + 26f);

                // 第三行：输入 token / 上下文复用 / 平均速度
                List<Theme.Seg> r2 = new List<Theme.Seg>(16);
                if (s.MayaPromptTokens > 0)
                {
                    r2.Add(Theme.M("输入"));
                    r2.Add(Theme.G(6));
                    AddTok(r2, s.MayaPromptTokens);
                    if (s.MayaPromptReused > 0)
                    {
                        int pct = (int)Math.Round(100.0 * s.MayaPromptReused / s.MayaPromptTokens);
                        if (pct < 0) pct = 0; if (pct > 100) pct = 100;
                        r2.Add(Theme.G(14));
                        r2.Add(Theme.M("复用"));
                        r2.Add(Theme.G(6));
                        r2.Add(Theme.S(pct + "%"));
                    }
                }
                if (generating && s.MayaTokPerSMean > 0)
                {
                    r2.Add(Theme.G(14));
                    r2.Add(Theme.M("均值"));
                    r2.Add(Theme.G(6));
                    r2.Add(Theme.S(RateText(s.MayaTokPerSMean)));
                    r2.Add(Theme.M(" tok/s"));
                }
                else if (reading && s.MayaPrefillTokPerS > 0)
                {
                    r2.Add(Theme.G(14));
                    r2.Add(Theme.M("预填充"));
                    r2.Add(Theme.G(6));
                    r2.Add(Theme.S(RateText(s.MayaPrefillTokPerS)));
                    r2.Add(Theme.M(" tok/s"));
                }
                if (r2.Count > 0) Theme.RichLeft(g, r2.ToArray(), x, y + 48f);
            }

            // 今日 / 累计 用量与费用（与 Strata 同一口径）
            int pctT = s.MayaPromptToday > 0 ? (int)Math.Round(100.0 * s.MayaReusedToday / s.MayaPromptToday) : 0;
            if (pctT < 0) pctT = 0; if (pctT > 100) pctT = 100;
            List<Theme.Seg> r3 = new List<Theme.Seg>(16);
            r3.Add(Theme.M("今日"));
            r3.Add(Theme.G(10));
            r3.Add(Theme.M("输入"));
            r3.Add(Theme.G(6));
            AddTok(r3, s.MayaPromptToday);
            if (s.MayaPromptToday > 0) r3.Add(Theme.M("(" + pctT + "%)"));
            r3.Add(Theme.G(14));
            r3.Add(Theme.M("输出"));
            r3.Add(Theme.G(6));
            AddTok(r3, s.MayaOutToday);
            r3.Add(Theme.G(14));
            r3.Add(Theme.C("¥" + s.MayaCostToday.ToString("0.00")));
            Theme.RichLeft(g, r3.ToArray(), x, y + 70f);

            int pctA = s.MayaPromptTotal > 0 ? (int)Math.Round(100.0 * s.MayaReusedTotal / s.MayaPromptTotal) : 0;
            if (pctA < 0) pctA = 0; if (pctA > 100) pctA = 100;
            List<Theme.Seg> r4 = new List<Theme.Seg>(16);
            r4.Add(Theme.M("累计"));
            r4.Add(Theme.G(10));
            r4.Add(Theme.M("输入"));
            r4.Add(Theme.G(6));
            AddTok(r4, s.MayaPromptTotal);
            if (s.MayaPromptTotal > 0) r4.Add(Theme.M("(" + pctA + "%)"));
            r4.Add(Theme.G(14));
            r4.Add(Theme.M("输出"));
            r4.Add(Theme.G(6));
            AddTok(r4, s.MayaOutTotal);
            r4.Add(Theme.G(14));
            r4.Add(Theme.C("¥" + s.MayaCostTotal.ToString("0.00")));
            Theme.RichLeft(g, r4.ToArray(), x, y + 92f);

            return y + 116f + 12f;
        }

        private static void DrawLegend(Graphics g, ref float x, float y, string text, Color color)
        {
            Theme.FillRound(g, new RectangleF(x, y, 7f, 7f), 1.5f, color);
            x += 10f;
            Theme.Text(g, text, Theme.FSmall, Theme.TextSub, x, y - 4f);
            x += Theme.Measure(g, text, Theme.FSmall) + 14f;
        }

        private static void DrawSegTrack(Graphics g, List<SessionSeg> segs, double t0, double t1, double span,
            float x, float y, float w, float h, Color bg)
        {
            Theme.FillRound(g, new RectangleF(x, y, w, h), Math.Min(3f, h / 2f), bg);
            if (segs == null) return;
            for (int i = 0; i < segs.Count; i++)
            {
                SessionSeg seg = segs[i];
                double a = seg.Start < t0 ? t0 : seg.Start;
                double b = seg.End > t1 ? t1 : seg.End;
                if (b <= t0 || a >= t1 || b <= a) continue;
                float sx = x + (float)((a - t0) / span) * w;
                float sw = (float)((b - a) / span) * w;
                if (sw < 1.2f) sw = 1.2f;
                if (sx + sw > x + w) sw = x + w - sx;
                Color sc = (seg.Phase == "prefill" || seg.Phase == "reading") ? Theme.Cpu
                    : (seg.Phase == "decode" || seg.Phase == "generating" || seg.Phase == "busy") ? Color.FromArgb(255, 180, 84)
                    : Color.FromArgb(110, 120, 135);
                Theme.FillRound(g, new RectangleF(sx, y, sw, h), Math.Min(2f, h / 2f), sc);
            }
        }

        private static void DrawMergedRow(Graphics g, float x, float y, float w, SessionBackend b,
            double t0, double t1, double span)
        {
            Theme.Text(g, b.Name, Theme.FSmall, Theme.TextLabel, x, y);
            float labW = 82f;
            float valW = 42f;
            float trkX = x + labW;
            float trkW = w - labW - valW - 6f;
            if (trkW < 24f) trkW = 24f;
            DrawSegTrack(g, b.Merged, t0, t1, span, trkX, y + 3f, trkW, 7f, Color.FromArgb(22, 30, 42));
            string val;
            if (b.Up && (b.Busy || b.Occupancy > 0.001))
                val = "占用 " + ((int)Math.Round(b.Occupancy * 100.0)) + "%";
            else if (b.Up)
                val = "空闲";
            else
                val = "离线";
            Theme.TextRight(g, val, Theme.FSmall, b.Up ? Theme.TextSub : Color.FromArgb(150, 120, 120), x + w, y);
        }

        private static int PctOf(long part, long whole)
        {
            if (whole <= 0) return 0;
            int p = (int)Math.Round(100.0 * part / whole);
            if (p < 0) p = 0;
            if (p > 100) p = 100;
            return p;
        }

        private static void AddUsageRow(List<Theme.Seg> segs, string label, double cost, long input, int pct,
            bool showPct, long output)
        {
            segs.Add(Theme.M(label));
            segs.Add(Theme.G(8));
            segs.Add(Theme.C("¥" + cost.ToString("0.00")));
            segs.Add(Theme.G(12));
            segs.Add(Theme.M("输入"));
            segs.Add(Theme.G(6));
            AddTok(segs, input);
            if (showPct) segs.Add(Theme.M("(" + pct + "%)"));
            segs.Add(Theme.G(12));
            segs.Add(Theme.M("输出"));
            segs.Add(Theme.G(6));
            AddTok(segs, output);
        }

        private static void DrawServiceHead(Graphics g, float x, float y, float w, string label, string model,
            string stateTxt, double speed, Color accent, bool up)
        {
            Theme.Text(g, label, Theme.FLabel, Theme.TextLabel, x, y);
            float labelW = Theme.Measure(g, label, Theme.FLabel);
            string num = speed >= 0.5 ? RateText(speed) : "";
            string unit = num.Length > 0 ? "tok/s" : "";
            float stW = Theme.Measure(g, stateTxt, Theme.FSub);
            float numW = num.Length > 0 ? Theme.Measure(g, num, Theme.FSubBold) : 0f;
            float unitW = unit.Length > 0 ? Theme.Measure(g, unit, Theme.FSub) : 0f;
            float total = stW + (num.Length > 0 ? 8f + numW + 4f + unitW : 0f);
            float startX = x + w - total;
            float dotX = startX - 12f;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(up ? 56 : 30, accent)))
                g.FillEllipse(halo, dotX - 3f, y + 1f, 12f, 12f);
            using (SolidBrush dot = new SolidBrush(accent))
                g.FillEllipse(dot, dotX, y + 4f, 6f, 6f);
            Theme.Text(g, stateTxt, Theme.FSub, up ? (num.Length > 0 ? accent : Theme.TextSub) : Color.FromArgb(170, 130, 130), startX, y + 2f);
            if (num.Length > 0)
            {
                Theme.Text(g, num, Theme.FSubBold, accent, startX + stW + 8f, y);
                Theme.Text(g, unit, Theme.FSub, Theme.TextMuted, startX + stW + 8f + numW + 4f, y + 2f);
            }
            if (!string.IsNullOrEmpty(model))
            {
                float mx = x + labelW + 10f;
                float avail = dotX - 8f - mx;
                if (avail > 24f)
                    Theme.TextEllipsis(g, model, Theme.FSmall, Theme.TextMuted, mx, y + 2f, avail);
            }
        }

        private static void DrawServiceTrack(Graphics g, float x, float y, float w, SessionBackend b,
            double t0, double t1, double span, Color accent)
        {
            // 这个百分比是「时间窗内服务处于忙碌状态的时间占比」，
            // 不是显存/CPU 那种资源占用率；避免和卡片头部的「空闲」状态看起来矛盾。
            int spanSec = (int)Math.Round(span >= 1 ? span : 3600.0);
            string win = SessionMath.SpanShort(spanSec);
            string val;
            Color vc;
            if (!b.Up)
            {
                val = "—";
                vc = Color.FromArgb(150, 120, 120);
            }
            else
            {
                int pct = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, b.Occupancy)) * 100.0);
                val = "近" + win + "忙碌 " + pct + "%";
                vc = pct > 0 ? accent : Theme.TextMuted;
            }
            float valW = Theme.Measure(g, "近" + win + "忙碌 100%", Theme.FSmall) + 4f;
            float trkW = w - valW - 4f;
            if (trkW < 24f) trkW = 24f;
            DrawSegTrack(g, b.Merged, t0, t1, span, x, y, trkW, 8f, Color.FromArgb(22, 30, 42));
            Theme.TextRight(g, val, Theme.FSmall, vc, x + w, y - 4f);
        }

        private static void DrawCustomServiceBlock(Graphics g, float x, float y, float w, SessionBackend b)
        {
            Color accent = b.Busy ? Color.FromArgb(255, 180, 84) : Color.FromArgb(120, 205, 165);
            Theme.FillRound(g, new RectangleF(x, y, w, 120f), 11f, Color.FromArgb(14, 255, 255, 255));
            Theme.FillRound(g, new RectangleF(x + 7f, y + 14f, 2f, 92f), 1f, Color.FromArgb(170, accent));
            float ix = x + 16f;
            float iw = w - 30f;
            DrawServiceHead(g, ix, y + 10f, iw, b.Name, b.Model, b.CustomState, 0, accent, true);

            float pct = (float)Math.Max(0.0, Math.Min(1.0, b.CustomPct));
            string label = b.CustomProgress.Length > 0 ? b.CustomProgress : ((int)Math.Round(pct * 100)) + "%";
            float valW = Math.Max(56f, Theme.Measure(g, label, Theme.FSmall) + 4f);
            float trkW = iw - valW - 4f;
            if (trkW < 24f) trkW = 24f;
            Theme.FillRound(g, new RectangleF(ix, y + 36f, trkW, 8f), 3f, Color.FromArgb(22, 30, 42));
            if (pct > 0.001f)
                Theme.FillRound(g, new RectangleF(ix, y + 36f, Math.Max(1.2f, trkW * pct), 8f), 3f, accent);
            Theme.TextRight(g, label, Theme.FSmall, pct > 0.001f ? accent : Theme.TextMuted, ix + iw, y + 32f);

            Theme.TextEllipsis(g, b.CustomDetail, Theme.FSmall, Theme.TextLabel, ix, y + 51f, iw);
            Theme.TextEllipsis(g, b.CustomLine1, Theme.FSmall, Theme.TextMuted, ix, y + 72f, iw);
            Theme.TextEllipsis(g, b.CustomLine2, Theme.FSmall, Theme.TextMuted, ix, y + 91f, iw);
        }

        private void DrawServiceBlock(Graphics g, float x, float y, float w, SessionBackend b, Snapshot s,
            double t0, double t1, double span)
        {
            if (!string.IsNullOrEmpty(b.TaskKind))
            {
                DrawCustomServiceBlock(g, x, y, w, b);
                return;
            }
            bool mayaCard = object.ReferenceEquals(b, s.SessMayaB);
            string stateTxt;
            double speed = 0;
            Color accent;
            if (!b.Up)
            {
                stateTxt = b.Source == "maya" ? "未运行" : (b.Source == "local" ? "服务已停止" : "离线");
                accent = Color.FromArgb(150, 120, 120);
            }
            else if (b.Busy)
            {
                stateTxt = mayaCard ? MayaStateLabel(s) : (b.Reading ? "读取提示" : "生成中");
                double rdSpd = mayaCard && s.MayaReadSpeed > 0 ? s.MayaReadSpeed : b.ReadSpeed;
                speed = b.Reading ? (rdSpd > 0 ? rdSpd : b.PrefillTokPerS) : (mayaCard && s.MayaTokPerS > 0 ? s.MayaTokPerS : b.TokPerS);
                accent = b.Reading ? Theme.Cpu : Color.FromArgb(255, 180, 84);
            }
            else if (b.State == "queued" || b.Queued > 0)
            {
                // 请求已到但生成还没开始（例如重启后的懒加载准备阶段）：显示排队中，而不是空闲。
                stateTxt = "排队中";
                accent = Color.FromArgb(255, 209, 102);
            }
            else
            {
                stateTxt = b.State == "unloaded" ? "未加载" : "空闲";
                accent = Color.FromArgb(120, 205, 165);
            }
            // 卡片式分组：底色 + 左侧状态色条 + 内边距
            Theme.FillRound(g, new RectangleF(x, y, w, 120f), 11f, Color.FromArgb(14, 255, 255, 255));
            Theme.FillRound(g, new RectangleF(x + 7f, y + 14f, 2f, 92f), 1f, Color.FromArgb(170, accent));
            float ix = x + 16f;
            float iw = w - 30f;
            DrawServiceHead(g, ix, y + 10f, iw, b.Name, b.Model, stateTxt, speed, accent, b.Up);
            DrawServiceTrack(g, ix, y + 36f, iw, b, t0, t1, span, accent);

            // 实时明细：读词进度/预计剩余时间 或 输出进度/已跑/平均输出速度
            List<Theme.Seg> live = new List<Theme.Seg>(20);
            if (!b.Up)
            {
                live.Add(Theme.M("—"));
            }
            else if (b.Busy)
            {
                if (b.Reading)
                {
                    live.Add(new Theme.Seg("读词", true, 0f, Theme.Cpu));
                    double rSpeed = b.ReadSpeed > 0 ? b.ReadSpeed : b.PrefillTokPerS;
                    double rEst = b.ReadEstPct;
                    double rEstTokens = b.ReadEstTokens > 0 ? b.ReadEstTokens : b.ReadDone;
                    long rTotal = b.ReadTotal > 0 ? b.ReadTotal : b.PromptTokens;
                    if (mayaCard)
                    {
                        if (s.MayaReadSpeed > 0) { rSpeed = s.MayaReadSpeed; }
                        if (s.MayaReadEstPct > 0) { rEst = s.MayaReadEstPct; }
                        if (s.MayaReadEstTokens > 0) { rEstTokens = s.MayaReadEstTokens; }
                        if (s.MayaReadTotal > 0) { rTotal = s.MayaReadTotal; }
                        else if (s.MayaPromptTokens > 0) { rTotal = s.MayaPromptTokens; }
                    }
                    if ((mayaCard || object.ReferenceEquals(b, s.SessLanB)) && ((rTotal > 0 && rEstTokens > 0) || rEst > 0 || rSpeed > 0))
                    {
                        // 本机/备机模型统一显示「预估已读 / 总共需要」的 token、窗口读取速度与分段 ETA。
                        double rEta = mayaCard && s.MayaReadingEta > 0 ? s.MayaReadingEta : b.ReadingEta;
                        if (rTotal > 0 && rEstTokens > 0)
                        {
                            if (rEstTokens > rTotal) rEstTokens = rTotal;
                            live.Add(Theme.G(6));
                            live.Add(Theme.M("≈"));
                            live.Add(Theme.S(Fmt.Count((long)Math.Round(rEstTokens))));
                            live.Add(Theme.M("/"));
                            live.Add(Theme.S(Fmt.Count(rTotal)));
                        }
                        if (rSpeed >= 1)
                        {
                            live.Add(Theme.G(10));
                            live.Add(Theme.S(RateText(rSpeed)));
                            live.Add(Theme.M(" tok/s"));
                        }
                        if (b.Queued > 0)
                        {
                            live.Add(Theme.G(10));
                            live.Add(Theme.M("队列 " + b.Queued));
                        }
                        if (rEta > 0)
                        {
                            live.Add(Theme.G(10));
                            live.Add(new Theme.Seg("还需≈" + (rEta < 1 ? "<1 秒" : Fmt.Eta(rEta)), true, 0f, Theme.TextLabel));
                        }
                    }
                    else
                    {
                        long readTotal = b.ReadTotal > 0 ? b.ReadTotal : b.PromptTokens;
                        if (b.ReadDone > 0 && readTotal > 0)
                        {
                            live.Add(Theme.G(6));
                            AddTok(live, b.ReadDone);
                            live.Add(Theme.M("/"));
                            AddTok(live, readTotal);
                        }
                        else if (b.PrefillTokPerS >= 1)
                        {
                            live.Add(Theme.G(6));
                            live.Add(Theme.S(RateText(b.PrefillTokPerS)));
                            live.Add(Theme.M(" tok/s"));
                        }
                        else if (readTotal > 0)
                        {
                            live.Add(Theme.G(6));
                            AddTok(live, readTotal);
                            live.Add(Theme.M(" tok"));
                        }
                        live.Add(Theme.G(12));
                        live.Add(Theme.M("已跑 " + Fmt.Duration(b.Elapsed)));
                        if (b.ReadingEta > 0)
                        {
                            live.Add(Theme.G(12));
                            live.Add(new Theme.Seg("还需≈" + (b.ReadingEta < 1 ? "<1 秒" : Fmt.Duration(b.ReadingEta)), true, 0f, Theme.TextLabel));
                        }
                        if (b.Queued > 0)
                        {
                            live.Add(Theme.G(12));
                            live.Add(Theme.M("队列 " + b.Queued));
                        }
                    }
                }
                else
                {
                    live.Add(new Theme.Seg("输出", false, 0f, Color.FromArgb(255, 180, 84)));
                    live.Add(Theme.G(6));
                    AddTok(live, b.Generated);
                    if (b.MaxTokens > 0)
                    {
                        live.Add(Theme.M("/"));
                        AddTok(live, b.MaxTokens);
                    }
                    if (b.RecentDecodeMean > 0)
                    {
                        // 顶部 tok/s 是服务端 2 秒窗口瞬时解码速度；这里同时给出本单均值与近期已完成请求的纯解码均值。
                        live.Add(Theme.G(12));
                        if (b.TokPerSMean > 0)
                        {
                            live.Add(Theme.M("本单 "));
                            live.Add(Theme.S(RateText(b.TokPerSMean)));
                            live.Add(Theme.M(" · "));
                        }
                        live.Add(Theme.M("解码均 "));
                        live.Add(Theme.S(RateText(b.RecentDecodeMean)));
                        live.Add(Theme.M(" tok/s"));
                    }
                    else
                    {
                        live.Add(Theme.G(12));
                        live.Add(Theme.M("已跑 " + Fmt.Duration(b.Elapsed)));
                        if (b.TokPerSMean > 0)
                        {
                            live.Add(Theme.G(12));
                            live.Add(Theme.M("均值 "));
                            live.Add(Theme.S(RateText(b.TokPerSMean)));
                            live.Add(Theme.M(" tok/s"));
                        }
                    }
                    if (b.Queued > 0)
                    {
                        live.Add(Theme.G(12));
                        live.Add(Theme.M("队列 " + b.Queued));
                    }
                }
            }
            else if (b.State == "queued" || b.Queued > 0)
            {
                live.Add(Theme.M(b.Queued > 0 ? "队列 " + b.Queued : "等待开始"));
            }
            else
            {
                if (b.RecentCount > 0 && b.LastDecodeTokS > 0)
                {
                    // 请求完成后保留最近一次的真实解码速度与首字延迟，本机/备机一致，空闲时也看得出模型快慢。
                    live.Add(Theme.M("上次解码 "));
                    live.Add(Theme.S(RateText(b.LastDecodeTokS)));
                    live.Add(Theme.M(" tok/s"));
                    if (b.LastTtftS > 0)
                        live.Add(Theme.M(" · 首字 " + Fmt.Duration(b.LastTtftS)));
                    if (b.RecentDecodeMean > 0)
                    {
                        live.Add(Theme.M(" · 近期均值 "));
                        live.Add(Theme.S(RateText(b.RecentDecodeMean)));
                        live.Add(Theme.M(" tok/s"));
                    }
                }
                else
                {
                    live.Add(Theme.M("待命中"));
                }
            }
            Theme.RichLeft(g, live.ToArray(), ix, y + 51f);

            List<Theme.Seg> r1 = new List<Theme.Seg>(18);
            List<Theme.Seg> r2 = new List<Theme.Seg>(18);
            bool second = false;
            if (b.Source == "maya")
            {
                AddUsageRow(r1, "今日", s.MayaCostToday, s.MayaPromptToday, 0, false, s.MayaOutToday);
                int pctA = PctOf(s.MayaReusedTotal, s.MayaPromptTotal);
                AddUsageRow(r2, "累计", s.MayaCostTotal, s.MayaPromptTotal, pctA, s.MayaPromptTotal > 0, s.MayaOutTotal);
                second = true;
            }
            else if (b.Source == "local")
            {
                if (!s.TokFound)
                {
                    r1.Add(Theme.M("未检测到本地 Strata 日志"));
                }
                else
                {
                    double ratio = s.TokHitRatio;
                    int hitPct = (int)Math.Round((ratio < 0 ? 0.95 : ratio) * 100);
                    AddUsageRow(r1, "今日", s.TokCostToday, s.TokHitToday + s.TokMissToday + s.TokUnsplitToday,
                        0, false, s.TokGenToday);
                    AddUsageRow(r2, "累计", s.TokCostTotal, s.TokHitTotal + s.TokMissTotal + s.TokUnsplitTotal,
                        hitPct, true, s.TokGenTotal);
                    second = true;
                }
            }
            else
            {
                if (s.LanHasTotals)
                {
                    AddUsageRow(r1, "今日", s.LanCostToday, s.LanPromptToday, 0, false, s.LanOutToday);
                    double ratio = s.LanInTokens > 0 ? (double)s.LanHitTokens / s.LanInTokens : -1;
                    int lanPct = (int)Math.Round((ratio < 0 ? 0.95 : ratio) * 100);
                    AddUsageRow(r2, "累计", s.LanCostTotal, s.LanInTokens, lanPct, true, s.LanOutTotal);
                    second = true;
                }
                else
                {
                    r1.Add(Theme.M(s.LanUp ? "需要 API key" : "—"));
                }
            }
            Theme.RichLeft(g, r1.ToArray(), ix, y + 72f);
            if (second) Theme.RichLeft(g, r2.ToArray(), ix, y + 91f);
        }

        private float PaintAi(Graphics g, float x, float y, float w, Snapshot s)
        {
            bool showLan = _showStrata && !string.IsNullOrEmpty(_lanUrl);
            bool showMaya = _showMaya;

            using (Pen pen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y - 10f, x + w, y - 10f);
            Theme.Text(g, "AI 服务 · 会话", Theme.FLabel, Theme.TextLabel, x, y + 1f);

            bool anyUp = false, anyReading = false;
            int busyCount = 0;
            if (showLan && s.SessLanB.Up) { anyUp = true; if (s.SessLanB.Busy) { busyCount++; anyReading |= s.SessLanB.Reading; } }
            if (showMaya && s.SessMayaB.Up) { anyUp = true; if (s.SessMayaB.Busy) { busyCount++; anyReading |= s.SessMayaB.Reading; } }
            int q = _showSess ? s.SessQueueCount : 0;
            int qh = q;
            if (qh == 0 && showMaya && s.SessMayaB.Up && s.SessMayaB.Queued > 0)
                qh = (int)Math.Min(999, s.SessMayaB.Queued);

            string st;
            Color dotC;
            if (!anyUp && busyCount == 0 && qh == 0)
            {
                st = "离线";
                dotC = Color.FromArgb(150, 120, 120);
            }
            else if (busyCount > 0)
            {
                st = "运行 " + busyCount + (qh > 0 ? " · 排队 " + qh : "");
                dotC = anyReading ? Theme.Cpu : Color.FromArgb(255, 180, 84);
            }
            else if (qh > 0)
            {
                st = "排队 " + qh;
                dotC = Color.FromArgb(255, 209, 102);
            }
            else
            {
                st = "空闲";
                dotC = Color.FromArgb(120, 205, 165);
            }
            float stW = Theme.Measure(g, st, Theme.FSub);
            Theme.TextRight(g, st, Theme.FSub, busyCount > 0 ? Theme.TextLabel : Theme.TextSub, x + w, y + 3f);
            float dotX = x + w - stW - 13f;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(50, dotC)))
                g.FillEllipse(halo, dotX - 3f, y + 2f, 12f, 12f);
            using (SolidBrush dot = new SolidBrush(dotC))
                g.FillEllipse(dot, dotX, y + 5f, 6f, 6f);

            // 本机与备机各自维护时间窗；点击对应卡片可独立循环切换档位。
            double spanLocal = SessionMath.NormalizeSpan(_sessSpan);
            double spanLan = SessionMath.NormalizeSpan(_lanSessSpan);
            Theme.Text(g, "单击卡片切档", Theme.FSmall, Theme.TextMuted, x, y + 28f);
            float lx = x + w / 2f - 94f;
            DrawLegend(g, ref lx, y + 32f, "读词", Theme.Cpu);
            DrawLegend(g, ref lx, y + 32f, "生成", Color.FromArgb(255, 180, 84));
            DrawLegend(g, ref lx, y + 32f, "排队", Color.FromArgb(110, 120, 135));
            Theme.TextRight(g, "现在", Theme.FSmall, Theme.TextMuted, x + w, y + 28f);

            double nowEpoch = (DateTime.Now.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            double t1 = nowEpoch;
            double t0Local = nowEpoch - spanLocal;
            double t0Lan = nowEpoch - spanLan;

            float yy = y + 52f;
            if (showLan) { DrawServiceBlock(g, x, yy, w, s.SessLanB, s, t0Lan, t1, spanLan); yy += 128f; }
            if (showMaya) { DrawServiceBlock(g, x, yy, w, s.SessMayaB, s, t0Local, t1, spanLocal); yy += 128f; }

            if (_showSess)
            {
                float lanesTop = yy + 8f;
                List<SessionLane> vis = new List<SessionLane>();
                for (int i = 0; i < s.SessLanes.Count && vis.Count < 5; i++)
                {
                    SessionLane ln = s.SessLanes[i];
                    if (ln.Source == "maya" && !showMaya) continue;
                    if (ln.Source == "local") continue;
                    if (ln.Source == "lan" && !showLan) continue;
                    vis.Add(ln);
                }
                float rowH = 22f;
                for (int i = 0; i < 5; i++)
                {
                    float ry = lanesTop + i * rowH;
                    if (i >= vis.Count)
                    {
                        if (i == 0) Theme.Text(g, "暂无会话", Theme.FSmall, Theme.TextMuted, x, ry + 2f);
                        break;
                    }
                    SessionLane lane = vis[i];
                    Color col;
                    if (lane.Phase == "prefill") col = Theme.Cpu;
                    else if (lane.Phase == "decode") col = Color.FromArgb(255, 180, 84);
                    else if (lane.Phase == "stuck") col = Theme.Danger;
                    else col = Color.FromArgb(150, 170, 190);

                    string state = lane.StateText;
                    float sw = Theme.Measure(g, state, Theme.FSmall);
                    float nameW = 132f;
                    float trkX = x + nameW + 4f;
                    float trkR = x + w - sw - 6f;
                    float trkW = trkR - trkX;
                    if (trkW < 24f) trkW = 24f;
                    string shownTitle = lane.Source == "lan" ? "◈ " + lane.Title : lane.Title;
                    Theme.TextEllipsis(g, shownTitle, Theme.FSmall,
                        lane.Active ? Theme.TextStrong : Theme.TextSub, x, ry, nameW - 2f);
                    if (lane.Active)
                    {
                        // 活动会话行：显示真实任务进度填充（读词=预估已读比例，生成=Generated/MaxTokens）。
                        // 以前这里也画 3 小时占用时间轴，当前请求只在最右端留下一个几像素的小刻度，整条看起来像一大段空白。
                        Theme.FillRound(g, new RectangleF(trkX, ry + 4f, trkW, 8f), 4f, Color.FromArgb(22, 30, 42));
                        double prg = lane.Progress;
                        if (double.IsNaN(prg) || double.IsInfinity(prg)) prg = 0;
                        if (prg < 0) prg = 0;
                        if (prg > 1) prg = 1;
                        if (prg > 0.001)
                        {
                            float fillW = Math.Max(4f, (float)(trkW * prg));
                            if (fillW > trkW) fillW = trkW;
                            Theme.FillRound(g, new RectangleF(trkX, ry + 4f, fillW, 8f), 4f, col);
                        }
                    }
                    else
                    {
                        // 已完成会话行保留各自来源的时间轴刻度：备机会话按备机时间窗，本机会话按本机时间窗。
                        bool laneLan = lane.Source == "lan";
                        double laneSpan = laneLan ? spanLan : spanLocal;
                        double laneT0 = nowEpoch - laneSpan;
                        DrawSegTrack(g, lane.Segs, laneT0, t1, laneSpan, trkX, ry + 4f, trkW, 8f, Color.FromArgb(22, 30, 42));
                    }
                    Theme.TextRight(g, state, Theme.FSmall, col, x + w, ry);
                }

                if (vis.Count == 0) { /* 已显示暂无会话 */ }
                if (s.SessQueue.Count > 0)
                {
                    StringBuilder qb = new StringBuilder();
                    qb.Append("⏳ ");
                    qb.Append(s.SessQueueCount);
                    qb.Append(" ");
                    const string circled = "①②③④⑤⑥⑦⑧⑨";
                    for (int i = 0; i < s.SessQueue.Count && i < 4; i++)
                    {
                        if (i > 0) qb.Append(" ");
                        qb.Append(circled.Substring(Math.Min(i, circled.Length - 1), 1));
                        SessionQueueItem qi = s.SessQueue[i];
                        string title = qi.Title;
                        if (title.Length > 7) title = title.Substring(0, 7) + "…";
                        qb.Append(title);
                        if (qi.N > 1) qb.Append("×" + qi.N);
                        if (qi.Waited >= 1) qb.Append(" " + ((int)Math.Round(qi.Waited)) + "s");
                    }
                    Theme.TextEllipsis(g, qb.ToString(), Theme.FSmall, Color.FromArgb(229, 198, 110), x, lanesTop + 116f, w);
                }

                float fy = lanesTop + 134f;
                SessionBackend prim = null;
                string tag = "";
                if (showMaya && s.SessMayaB.Up && s.SessMayaB.Busy) { prim = s.SessMayaB; tag = s.MayaShortLabel + " "; }
                else if (showLan && s.SessLanB.Up && s.SessLanB.Busy) { prim = s.SessLanB; tag = "备机 "; }
                else if (showMaya && s.SessMayaB.Up) { prim = s.SessMayaB; tag = s.MayaShortLabel + " "; }
                else if (showLan && s.SessLanB.Up) { prim = s.SessLanB; tag = "备机 "; }

                List<Theme.Seg> ft = new List<Theme.Seg>(24);
                if (prim == null)
                {
                    ft.Add(new Theme.Seg("服务全部离线", false, 0f, Theme.TextMuted));
                }
                else if (!string.IsNullOrEmpty(prim.TaskKind))
                {
                    string nm = prim.Name;
                    if (nm.StartsWith("备机 ")) nm = nm.Substring(3);
                    ft.Add(new Theme.Seg(tag + nm + " " + prim.CustomState, true, 0f,
                        prim.Busy ? Color.FromArgb(255, 180, 84) : Color.FromArgb(120, 205, 165)));
                    if (prim.CustomProgress.Length > 0)
                    {
                        ft.Add(Theme.G(10));
                        ft.Add(Theme.M(prim.CustomProgress));
                    }
                }
                else if (prim.Reading)
                {
                    ft.Add(new Theme.Seg(tag + "读词", true, 0f, Theme.Cpu));
                    bool primMaya = object.ReferenceEquals(prim, s.SessMayaB);
                    bool primLan = object.ReferenceEquals(prim, s.SessLanB);
                    bool estRead = (primMaya && (s.MayaReadEstPct > 0 || s.MayaReadSpeed > 0 || s.MayaReadEstTokens > 0))
                        || (primLan && (prim.ReadEstPct > 0 || prim.ReadSpeed > 0 || prim.ReadEstTokens > 0));
                    if (estRead)
                    {
                        double esTokens = primMaya && s.MayaReadEstTokens > 0 ? s.MayaReadEstTokens : (prim.ReadEstTokens > 0 ? prim.ReadEstTokens : prim.ReadDone);
                        long eTotal = primMaya && s.MayaReadTotal > 0 ? s.MayaReadTotal : (prim.ReadTotal > 0 ? prim.ReadTotal : (primMaya ? s.MayaPromptTokens : prim.PromptTokens));
                        double rs = primMaya && s.MayaReadSpeed > 0 ? s.MayaReadSpeed : (prim.ReadSpeed > 0 ? prim.ReadSpeed : prim.PrefillTokPerS);
                        double eEta = primMaya && s.MayaReadingEta > 0 ? s.MayaReadingEta : prim.ReadingEta;
                        if (eTotal > 0 && esTokens > 0)
                        {
                            if (esTokens > eTotal) esTokens = eTotal;
                            ft.Add(Theme.G(6));
                            ft.Add(Theme.M("≈"));
                            ft.Add(Theme.S(Fmt.Count((long)Math.Round(esTokens))));
                            ft.Add(Theme.M("/"));
                            ft.Add(Theme.S(Fmt.Count(eTotal)));
                        }
                        if (rs >= 1)
                        {
                            ft.Add(Theme.G(10));
                            ft.Add(Theme.S(RateText(rs)));
                            ft.Add(Theme.M(" tok/s"));
                        }
                        if (eEta > 0)
                        {
                            ft.Add(Theme.G(10));
                            ft.Add(Theme.M("还需≈" + (eEta < 1 ? "<1 秒" : Fmt.Eta(eEta))));
                        }
                    }
                    else
                    {
                        long rt = prim.ReadTotal > 0 ? prim.ReadTotal : prim.PromptTokens;
                        ft.Add(Theme.G(6));
                        if (prim.ReadDone > 0 && rt > 0)
                        {
                            ft.Add(Theme.S(Fmt.Count(prim.ReadDone)));
                            ft.Add(Theme.M("/"));
                            ft.Add(Theme.S(Fmt.Count(rt)));
                        }
                        else if (rt > 0)
                        {
                            ft.Add(Theme.S(Fmt.Count(rt)));
                            ft.Add(Theme.M(" tok"));
                        }
                        if (prim.Elapsed > 0)
                        {
                            ft.Add(Theme.G(10));
                            ft.Add(Theme.M("已跑 " + Fmt.Duration(prim.Elapsed)));
                        }
                        if (prim.ReadingEta > 0)
                        {
                            ft.Add(Theme.G(10));
                            ft.Add(Theme.M("还需≈" + (prim.ReadingEta < 1 ? "<1 秒" : Fmt.Duration(prim.ReadingEta))));
                        }
                    }
                }
                else if (prim.Busy)
                {
                    ft.Add(new Theme.Seg(tag + "生成", true, 0f, Color.FromArgb(255, 180, 84)));
                    ft.Add(Theme.G(6));
                    ft.Add(Theme.S(Fmt.Count(prim.Generated)));
                    ft.Add(Theme.M(" tok"));
                    if (prim.TokPerS > 0.5)
                    {
                        ft.Add(Theme.G(10));
                        ft.Add(Theme.S(RateText(prim.TokPerS)));
                        ft.Add(Theme.M(" tok/s"));
                    }
                    if (prim.Elapsed > 0)
                    {
                        ft.Add(Theme.G(10));
                        ft.Add(Theme.M("已跑 " + Fmt.Duration(prim.Elapsed)));
                    }
                }
                else if (prim.Queued > 0 || prim.State == "queued")
                {
                    ft.Add(new Theme.Seg(tag + "排队中", true, 0f, Color.FromArgb(255, 209, 102)));
                    if (prim.Queued > 0)
                    {
                        ft.Add(Theme.G(6));
                        ft.Add(Theme.S("队列 " + prim.Queued));
                    }
                }
                else
                {
                    ft.Add(new Theme.Seg(tag + "空闲", false, 0f, Color.FromArgb(143, 224, 168)));
                }
                if (q > 0)
                {
                    ft.Add(Theme.G(10));
                    ft.Add(new Theme.Seg("排队 " + q, true, 0f, Color.FromArgb(255, 209, 102)));
                }
                if (vis.Count > 0 && vis[0].Phase == "stuck")
                {
                    ft.Add(Theme.G(10));
                    ft.Add(new Theme.Seg("停滞 " + vis[0].StateText.Replace("⚠ ", ""), true, 0f, Color.FromArgb(255, 107, 107)));
                }
                Theme.RichLeft(g, ft.ToArray(), x, fy);
            }

            float endY = yy + (_showSess ? 8f + 150f : 0f);
            return endY + 12f;
        }

        // ------------------------------------------------------------------
        //  旧版会话区（保留未调用）
        // ------------------------------------------------------------------
        private float PaintSessions(Graphics g, float x, float y, float w, Snapshot s)
        {
            using (Pen pen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y - 10f, x + w, y - 10f);

            Theme.Text(g, "会话", Theme.FLabel, Theme.TextLabel, x, y + 1f);

            int q = s.SessQueueCount;
            string st;
            Color dotC;
            if (!s.SessUp && s.SessActive == 0 && q == 0)
            {
                st = "离线";
                dotC = Color.FromArgb(150, 120, 120);
            }
            else if (s.SessActive > 0)
            {
                st = "运行 " + s.SessActive + (q > 0 ? " · 排队 " + q : "");
                bool reading = s.SessLocalB.Reading || s.SessMayaB.Reading || s.SessLanB.Reading;
                dotC = reading ? Theme.Cpu : Color.FromArgb(255, 180, 84);
            }
            else if (q > 0)
            {
                st = "排队 " + q;
                dotC = Color.FromArgb(255, 209, 102);
            }
            else
            {
                st = "空闲";
                dotC = Color.FromArgb(120, 205, 165);
            }
            float stW = Theme.Measure(g, st, Theme.FSub);
            Theme.TextRight(g, st, Theme.FSub, s.SessActive > 0 ? Theme.TextLabel : Theme.TextSub, x + w, y + 3f);
            float dotX = x + w - stW - 13f;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(50, dotC)))
                g.FillEllipse(halo, dotX - 3f, y + 2f, 12f, 12f);
            using (SolidBrush dot = new SolidBrush(dotC))
                g.FillEllipse(dot, dotX, y + 5f, 6f, 6f);

            // 迷你窗风格：时间轴图例行（左=60 秒前，中间图例，右=现在）
            Theme.Text(g, "60 秒前", Theme.FSmall, Theme.TextMuted, x, y + 24f);
            float lx = x + w / 2f - 94f;
            DrawLegend(g, ref lx, y + 28f, "读词", Theme.Cpu);
            DrawLegend(g, ref lx, y + 28f, "生成", Color.FromArgb(255, 180, 84));
            DrawLegend(g, ref lx, y + 28f, "排队", Color.FromArgb(110, 120, 135));
            Theme.TextRight(g, "现在", Theme.FSmall, Theme.TextMuted, x + w, y + 24f);

            double nowEpoch = (DateTime.Now.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            double span = 60.0;
            double t0 = nowEpoch - span, t1 = nowEpoch;

            // 三端合成占用轨：本机 Strata / 备机 Strata / 本机 DeepSeek
            float my = y + 40f;
            DrawMergedRow(g, x, my, w, s.SessLocalB, t0, t1, span);
            DrawMergedRow(g, x, my + 18f, w, s.SessLanB, t0, t1, span);
            DrawMergedRow(g, x, my + 36f, w, s.SessMayaB, t0, t1, span);

            // 各会话运行进度（最多 4 行，迷你窗样式：名字 | 色条 | 状态）
            float rowH = 19f;
            float ly = y + 96f;
            int rows = 4;
            for (int i = 0; i < rows; i++)
            {
                float ry = ly + i * rowH;
                if (i >= s.SessLanes.Count)
                {
                    if (i == 0) Theme.Text(g, "暂无会话", Theme.FSmall, Theme.TextMuted, x, ry + 2f);
                    break;
                }
                SessionLane lane = s.SessLanes[i];
                Color col;
                if (lane.Phase == "prefill") col = Theme.Cpu;
                else if (lane.Phase == "decode") col = Color.FromArgb(255, 180, 84);
                else if (lane.Phase == "stuck") col = Theme.Danger;
                else col = Color.FromArgb(150, 170, 190);

                string state = lane.StateText;
                float sw = Theme.Measure(g, state, Theme.FSmall);
                float nameW = 124f;
                float trkX = x + nameW + 4f;
                float trkR = x + w - sw - 6f;
                float trkW = trkR - trkX;
                if (trkW < 24f) trkW = 24f;
                string shownTitle = lane.Source == "lan" ? "◈ " + lane.Title : lane.Title;
                Theme.TextEllipsis(g, shownTitle, Theme.FSmall,
                    lane.Active ? Theme.TextStrong : Theme.TextSub, x, ry, nameW - 2f);
                DrawSegTrack(g, lane.Segs, t0, t1, span, trkX, ry + 4f, trkW, 8f, Color.FromArgb(22, 30, 42));
                Theme.TextRight(g, state, Theme.FSmall, col, x + w, ry);
            }

            // 排队行（迷你窗格式：⏳N ①会话 5s ②…）
            if (s.SessQueue.Count > 0)
            {
                StringBuilder qb = new StringBuilder();
                qb.Append("⏳ ");
                qb.Append(s.SessQueueCount);
                qb.Append(" ");
                const string circled = "①②③④⑤⑥⑦⑧⑨";
                for (int i = 0; i < s.SessQueue.Count && i < 4; i++)
                {
                    if (i > 0) qb.Append(" ");
                    qb.Append(circled.Substring(Math.Min(i, circled.Length - 1), 1));
                    SessionQueueItem qi = s.SessQueue[i];
                    string title = qi.Title;
                    if (title.Length > 7) title = title.Substring(0, 7) + "…";
                    qb.Append(title);
                    if (qi.N > 1) qb.Append("×" + qi.N);
                    if (qi.Waited >= 1) qb.Append(" " + ((int)Math.Round(qi.Waited)) + "s");
                }
                Theme.TextEllipsis(g, qb.ToString(), Theme.FSmall, Color.FromArgb(229, 198, 110), x, y + 174f, w);
            }

            // 底部 PD 摘要：优先本机 Strata → Maya(在跑) → 备机(在跑) → Maya → 备机 → 全部离线
            float fy = y + 190f;
            SessionBackend prim = null;
            string tag = "";
            if (s.SessLocalB.Up && s.SessLocalB.Busy) prim = s.SessLocalB;
            else if (s.SessMayaB.Up && s.SessMayaB.Busy) { prim = s.SessMayaB; tag = s.MayaShortLabel + " "; }
            else if (s.SessLanB.Up && s.SessLanB.Busy) { prim = s.SessLanB; tag = "备机 "; }
            else if (s.SessLocalB.Up) prim = s.SessLocalB;
            else if (s.SessMayaB.Up) { prim = s.SessMayaB; tag = s.MayaShortLabel + " "; }
            else if (s.SessLanB.Up) { prim = s.SessLanB; tag = "备机 "; }

            List<Theme.Seg> ft = new List<Theme.Seg>(24);
            if (prim == null)
            {
                ft.Add(new Theme.Seg("本机 / 备机 / DeepSeek", false, 0f, Theme.TextMuted));
                ft.Add(Theme.M(" 离线"));
            }
            else if (prim.Reading)
            {
                ft.Add(new Theme.Seg(tag + "读词", true, 0f, Theme.Cpu));
                ft.Add(Theme.G(6));
                ft.Add(Theme.S(Fmt.Count(prim.ReadDone)));
                ft.Add(Theme.M("/"));
                ft.Add(Theme.S(Fmt.Count(prim.ReadTotal > 0 ? prim.ReadTotal : prim.PromptTokens)));
                if (prim.Elapsed > 0)
                {
                    ft.Add(Theme.G(10));
                    ft.Add(Theme.M("已跑 " + Fmt.Duration(prim.Elapsed)));
                }
                if (prim.ReadingEta > 0)
                {
                    ft.Add(Theme.G(10));
                    ft.Add(Theme.M("还需≈" + (prim.ReadingEta < 1 ? "<1 秒" : Fmt.Duration(prim.ReadingEta))));
                }
            }
            else if (prim.Busy)
            {
                ft.Add(new Theme.Seg(tag + "生成", true, 0f, Color.FromArgb(255, 180, 84)));
                ft.Add(Theme.G(6));
                ft.Add(Theme.S(Fmt.Count(prim.Generated)));
                ft.Add(Theme.M(" tok"));
                if (prim.TokPerS > 0.5)
                {
                    ft.Add(Theme.G(10));
                    ft.Add(Theme.S(RateText(prim.TokPerS)));
                    ft.Add(Theme.M(" tok/s"));
                }
                if (prim.Elapsed > 0)
                {
                    ft.Add(Theme.G(10));
                    ft.Add(Theme.M("已跑 " + Fmt.Duration(prim.Elapsed)));
                }
            }
            else if (prim.Queued > 0 || prim.State == "queued")
            {
                ft.Add(new Theme.Seg(tag + "排队中", true, 0f, Color.FromArgb(255, 209, 102)));
                if (prim.Queued > 0)
                {
                    ft.Add(Theme.G(6));
                    ft.Add(Theme.S("队列 " + prim.Queued));
                }
            }
            else
            {
                ft.Add(new Theme.Seg(tag + "空闲", false, 0f, Color.FromArgb(143, 224, 168)));
            }
            if (s.SessQueueCount > 0)
            {
                ft.Add(Theme.G(10));
                ft.Add(new Theme.Seg("排队 " + s.SessQueueCount, true, 0f, Color.FromArgb(255, 209, 102)));
            }
            if (s.SessLanes.Count > 0 && s.SessLanes[0].Phase == "stuck")
            {
                ft.Add(Theme.G(10));
                ft.Add(new Theme.Seg("停滞 " + s.SessLanes[0].StateText.Replace("⚠ ", ""), true, 0f, Color.FromArgb(255, 107, 107)));
            }
            Theme.RichLeft(g, ft.ToArray(), x, fy);

            return y + 206f + 12f;
        }

        private static void AddTok(List<Theme.Seg> segs, long n)
        {
            string a, b;
            Fmt.CountParts(n, out a, out b);
            segs.Add(Theme.S(a));
            if (b.Length > 0) segs.Add(Theme.M(b));
        }

        private void StatCell(Graphics g, float x, float y, string caption, string num, string unit, Color color)
        {
            Theme.Text(g, caption, Theme.FSmall, Theme.TextMuted, x, y);
            float nw = Theme.Measure(g, num, Theme.FCompactBig);
            Theme.Text(g, num, Theme.FCompactBig, color, x, y + 14f);
            if (!string.IsNullOrEmpty(unit))
                Theme.Text(g, unit, Theme.FSmall, Theme.TextMuted, x + nw + 3f, y + 22f);
        }

        // ------------------------------------------------------------------
        //  ComfyUI：队列 + 生成进度
        // ------------------------------------------------------------------
        private float PaintComfy(Graphics g, float x, float y, float w, Snapshot s)
        {
            using (Pen pen = new Pen(Color.FromArgb(26, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y - 10f, x + w, y - 10f);

            Theme.Text(g, "ComfyUI", Theme.FLabel, Theme.TextLabel, x, y + 1f);

            if (!s.ComfyUp)
            {
                Theme.TextRight(g, "未启动", Theme.FSub, Theme.TextMuted, x + w, y + 3f);
                DrawVideoRow(g, x, y + 22f, s);
                return y + 56f + 8f;
            }

            bool busy = s.ComfyExecuting;
            Color accent = busy ? Theme.Comfy : Color.FromArgb(150, 190, 170);

            // 右上角：状态点 + 状态（生成中带进度）
            string right = busy ? "生成中" : "空闲";
            float rw = Theme.Measure(g, right, Theme.FSub);
            float pctW = 0f;
            string pct = "";
            if (busy && s.ComfyProgMax > 0)
            {
                int percent = (int)Math.Round(100.0 * s.ComfyProgVal / s.ComfyProgMax);
                if (percent < 0) percent = 0;
                if (percent > 100) percent = 100;
                pct = percent + "%";
                pctW = Theme.Measure(g, pct, Theme.FSubBold) + 8f;
            }

            float rightX = x + w;
            Color dotColor = busy ? Theme.Comfy : Color.FromArgb(110, 160, 145);

            if (pct.Length > 0)
            {
                Theme.TextRight(g, pct, Theme.FSubBold, Theme.Comfy, rightX, y + 1f);
                rightX -= pctW;
            }

            Theme.TextRight(g, right, Theme.FSub, busy ? Theme.Comfy : Theme.TextSub, rightX, y + 3f);
            rightX -= rw;

            float dotX = rightX - 13f;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(46, dotColor)))
                g.FillEllipse(halo, dotX - 3f, y + 2f, 12f, 12f);
            using (SolidBrush dot = new SolidBrush(dotColor))
                g.FillEllipse(dot, dotX, y + 5f, 6f, 6f);

            // 第二行：队列
            List<Theme.Seg> segs = new List<Theme.Seg>(8);
            segs.Add(Theme.M("运行"));
            segs.Add(Theme.G(7));
            segs.Add(Theme.S(s.ComfyRunning.ToString()));
            segs.Add(Theme.G(18));
            segs.Add(Theme.M("等待"));
            segs.Add(Theme.G(7));
            segs.Add(Theme.S(s.ComfyPending.ToString()));
            if (busy && s.ComfyProgMax > 0)
            {
                segs.Add(Theme.G(18));
                segs.Add(Theme.M("第"));
                segs.Add(Theme.G(6));
                segs.Add(Theme.S(s.ComfyProgVal.ToString()));
                segs.Add(Theme.G(4));
                segs.Add(Theme.M("/"));
                segs.Add(Theme.G(4));
                segs.Add(Theme.S(s.ComfyProgMax.ToString()));
                segs.Add(Theme.G(4));
                segs.Add(Theme.M("步"));
            }
            Theme.RichLeft(g, segs.ToArray(), x, y + 22f);

            if (busy && s.ComfyElapsed >= 1)
            {
                string ct;
                if (s.ComfyStepFresh && s.ComfyStepTot > 0)
                {
                    ct = "步骤 " + s.ComfyStepCur + "/" + s.ComfyStepTot + " (" + s.ComfyStepPct + ")";
                    if (!string.IsNullOrEmpty(s.ComfyStepRemain)) ct += " · 剩余 " + s.ComfyStepRemain;
                }
                else
                {
                    ct = "已跑 " + Fmt.Duration(s.ComfyElapsed);
                }
                // ComfyUI 的 progress 事件是按单个节点（采样器）计的，用它外推整个任务会越跑越大，
                // 所以预计总时长只用历史平均（稳定值），超出时标注
                if (!s.ComfyStepFresh && s.ComfyAvgJob >= 1)
                {
                    ct += " · 总≈" + Fmt.Duration(s.ComfyAvgJob);
                    if (s.ComfyElapsed > s.ComfyAvgJob * 1.1)
                        ct += "（已超出）";
                }
                if (s.ComfyPending > 0 && s.ComfyAvgJob >= 1)
                    ct += " · 队列 " + s.ComfyPending + " 约等 " + Fmt.Duration(s.ComfyPending * s.ComfyAvgJob);
                Theme.Text(g, ct, Theme.FSmall, Theme.TextMuted, x + 26f + Theme.Measure(g, "运行" + s.ComfyRunning + " 等待" + s.ComfyPending, Theme.FSub) + 10f, y + 22f);

            }

            DrawVideoRow(g, x, y + 38f, s);

            return y + 56f + 8f;
        }

        private void DrawVideoRow(Graphics g, float x, float y, Snapshot s)
        {
            List<Theme.Seg> vs = new List<Theme.Seg>(14);
            vs.Add(Theme.M("视频"));
            vs.Add(Theme.G(6));
            vs.Add(Theme.S(s.VidTotalVideos.ToString("N0")));
            vs.Add(Theme.M(" 个 · "));
            vs.Add(Theme.M("图片"));
            vs.Add(Theme.G(6));
            vs.Add(Theme.S(s.VidTotalImages.ToString("N0")));
            vs.Add(Theme.M(" 张 · "));
            vs.Add(Theme.C("¥" + s.VidTotalCost.ToString("0.00")));
            Theme.RichLeft(g, vs.ToArray(), x, y);
        }
        // ------------------------------------------------------------------
        //  费用合计：本地文本 + 局域网文本 + 视频生成
        // ------------------------------------------------------------------
        private void PaintTotal(Graphics g, float x, float y, float w, Snapshot s)
        {
            using (Pen pen = new Pen(Color.FromArgb(34, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y - 10f, x + w, y - 10f);

            bool peak = Price.IsPeak(DateTime.Now);
            // 费用合计只读本地规范费用账本（cost-ledger.log）；与瞬时在线状态/界面改版无关。
            double local = Math.Round(CostLedger.LocalTotal, 2);
            double lan = Math.Round(CostLedger.LanTotal, 2);
            double maya = Math.Round(CostLedger.MayaTotal, 2);
            double video = Math.Round(CostLedger.VideoTotal, 2);
            double all = local + lan + maya + video;

            Theme.Text(g, "费用合计", Theme.FLabel, Theme.TextLabel, x, y + 1f);
            Theme.TextRight(g, "¥" + all.ToString("0.00"), Theme.FValue, Theme.CostColor, x + w, y - 8f);

            List<Theme.Seg> segs = new List<Theme.Seg>(12);
            segs.Add(Theme.M("文本"));
            segs.Add(Theme.G(6));
            segs.Add(Theme.C("¥" + (local + lan + maya).ToString("0.00")));
            segs.Add(Theme.G(14));
            segs.Add(Theme.M("ComfyUI"));
            segs.Add(Theme.G(6));
            segs.Add(Theme.C("¥" + video.ToString("0.00")));
            segs.Add(Theme.G(14));
            segs.Add(Theme.M((peak ? "高峰" : "空闲") + "时段计价"));
            Theme.RichLeft(g, segs.ToArray(), x, y + 22f);

            // 文本费用构成（含不显示在界面上的本机 Strata）
            List<Theme.Seg> detail = new List<Theme.Seg>(16);
            detail.Add(Theme.M("文本明细"));
            detail.Add(Theme.G(10));
            detail.Add(Theme.M("本机"));
            detail.Add(Theme.G(5));
            detail.Add(Theme.C("¥" + local.ToString("0.00")));
            detail.Add(Theme.G(12));
            detail.Add(Theme.M("备机"));
            detail.Add(Theme.G(5));
            detail.Add(Theme.C("¥" + lan.ToString("0.00")));
            detail.Add(Theme.G(12));
            detail.Add(Theme.M("DeepSeek"));
            detail.Add(Theme.G(5));
            detail.Add(Theme.C("¥" + maya.ToString("0.00")));
            Theme.RichLeft(g, detail.ToArray(), x, y + 38f);
        }
        private void PaintCompact(Graphics g, float x, float y, float w, Snapshot s)
        {
            bool showLan = _showStrata && !string.IsNullOrEmpty(_lanUrl);
            bool showMaya = _showMaya;
            bool showAi = showLan || showMaya || _showSess;
            float cy = y;

            if (showAi)
            {
                SessionBackend lb = s.SessLanB;
                SessionBackend mb = s.SessMayaB;
                bool anyUp = false, anyReading = false;
                int busy = 0;
                if (showLan && lb != null && lb.Up) { anyUp = true; if (lb.Busy) { busy++; anyReading |= lb.Reading; } }
                if (showMaya && mb != null && mb.Up) { anyUp = true; if (mb.Busy) { busy++; anyReading |= mb.Reading; } }
                int q = _showSess ? s.SessQueueCount : 0;
                if (q == 0 && showMaya && mb != null && mb.Up && mb.Queued > 0)
                    q = (int)Math.Min(999, mb.Queued);
                string head;
                Color hc;
                if (busy > 0)
                {
                    head = "运行 " + busy + (q > 0 ? " · 排队 " + q : "");
                    hc = anyReading ? Theme.Cpu : Color.FromArgb(255, 180, 84);
                }
                else if (q > 0)
                {
                    head = "排队 " + q;
                    hc = Color.FromArgb(255, 209, 102);
                }
                else if (anyUp)
                {
                    head = "空闲";
                    hc = Color.FromArgb(120, 205, 165);
                }
                else
                {
                    head = "离线";
                    hc = Color.FromArgb(150, 120, 120);
                }
                Theme.Text(g, "AI 服务", Theme.FCompact, Theme.TextLabel, x, cy);
                Theme.TextRight(g, head, Theme.FCompactDetail, hc, x + w, cy);
                cy += CompactAiHeadH;
                if (showLan) { DrawCompactLanRow(g, x, cy, w, s); cy += CompactTaskH; }
                if (showMaya) { DrawCompactMayaRow(g, x, cy, w, s); cy += CompactTaskH; }
                cy += 8f;
            }

            if (_showComfy)
            {
                DrawCompactComfyRow(g, x, cy, w, s);
                cy += CompactTaskH;
            }
            if (showAi || _showComfy)
            {
                DrawCompactSeparator(g, x, cy + 2f, w);
                cy += 8f;
            }

            CompactRow(g, "CPU", s.CpuTotal, Theme.Cpu, x, x + w, cy,
                s.CoreCount + " 核", s.CpuTotal / 100f, w);
            cy += CompactRowH;

            if (s.Gpus != null && s.Gpus.Length > 0)
            {
                GpuData gpu0 = s.Gpus[0];
                string vram = Fmt.Bytes(gpu0.MemUsed) + "/" + Fmt.Bytes(gpu0.MemTotal);
                CompactRow(g, "GPU", gpu0.Util, Theme.Gpu, x, x + w, cy,
                    "显存 " + vram, gpu0.Util / 100f, w);
                cy += CompactRowH;
            }

            float ramUsed = s.MemTotal > 0 ? (float)(100.0 * (s.MemTotal - s.MemAvail) / s.MemTotal) : 0f;
            string ramDetail = Fmt.Bytes(s.MemTotal - s.MemAvail) + "/" + Fmt.Bytes(s.MemTotal);
            CompactRow(g, "内存", ramUsed, Theme.Ram, x, x + w, cy, ramDetail, ramUsed / 100f, w);
            cy += CompactRowH;

            string diskDetail = "—";
            float diskPct = 0f;
            if (s.Drives != null && s.Drives.Length > 0)
            {
                DriveData dr = s.Drives[0];
                diskDetail = dr.Name + " 剩 " + Fmt.Bytes((double)dr.Free);
                diskPct = dr.UsedPct;
            }
            CompactRow(g, "磁盘", diskPct, Color.FromArgb(255, 180, 84), x, x + w, cy,
                diskDetail, diskPct / 100f, w);
            cy += CompactRowH;

            if (_showNet)
            {
                string net = double.IsNaN(s.NetDownBps)
                    ? "不可用"
                    : ("↓ " + Fmt.Rate(s.NetDownBps) + "   ↑ " + Fmt.Rate(s.NetUpBps));
                CompactInfoLine(g, "网络", net, Theme.TextSub, x, cy, w);
                cy += CompactNetH;
            }

            if (showLan)
            {
                DrawCompactSeparator(g, x, cy + 2f, w);
                cy += 8f;
                DrawCompactLanHardware(g, x, cy, w, s);
                cy += CompactLanHwH;
            }

            DrawCompactSeparator(g, x, cy + 2f, w);
            cy += 10f;
            DrawCompactCost(g, x, cy, w, s);
        }

        private static void DrawCompactSeparator(Graphics g, float x, float y, float w)
        {
            using (Pen pen = new Pen(Color.FromArgb(18, 255, 255, 255), 1f))
                g.DrawLine(pen, x, y, x + w, y);
        }

        private static string CompactGb(ulong b)
        {
            return (b / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string FitText(Graphics g, string text, Font font, float maxW)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (maxW <= 8f) return "";
            if (Theme.Measure(g, text, font) <= maxW) return text;
            while (text.Length > 1 && Theme.Measure(g, text + "…", font) > maxW)
                text = text.Substring(0, text.Length - 1);
            return text + "…";
        }

        private void CompactInfoLine(Graphics g, string label, string detail, Color detailColor,
            float x, float y, float w)
        {
            Theme.Text(g, label, Theme.FCompact, Theme.TextLabel, x, y);
            float lw = Theme.Measure(g, label, Theme.FCompact);
            string fit = FitText(g, detail ?? "", Theme.FCompactDetail, w - lw - 8f);
            Theme.TextRight(g, fit, Theme.FCompactDetail, detailColor, x + w, y);
        }

        private void CompactTaskRow(Graphics g, string label, string detail, float pct, Color accent,
            Color detailColor, float x, float y, float w)
        {
            Theme.Text(g, label, Theme.FCompact, Theme.TextLabel, x, y);
            float lw = Theme.Measure(g, label, Theme.FCompact);
            string fit = FitText(g, detail ?? "", Theme.FCompactDetail, w - lw - 8f);
            Theme.TextRight(g, fit, Theme.FCompactDetail, detailColor, x + w, y);
            float p = Math.Max(0f, Math.Min(1f, pct));
            Theme.Bar(g, new RectangleF(x, y + 18f, w, 4f), p, accent);
        }

        private void DrawCompactLanRow(Graphics g, float x, float y, float w, Snapshot s)
        {
            SessionBackend lb = s.SessLanB;
            string detail = "离线";
            float pct = 0f;
            Color accent = Color.FromArgb(150, 120, 120);
            Color dc = Color.FromArgb(160, 130, 130);
            if (lb != null && lb.Up)
            {
                if (!string.IsNullOrEmpty(lb.TaskKind))
                {
                    string nm = lb.Name ?? "";
                    if (nm.StartsWith("备机 ")) nm = nm.Substring(3);
                    detail = nm;
                    if (!string.IsNullOrEmpty(lb.CustomState)) detail += " " + lb.CustomState;
                    pct = (float)Math.Max(0.0, Math.Min(1.0, lb.CustomPct));
                    if (lb.Busy && pct > 0.005f)
                        detail += " " + ((int)Math.Round(pct * 100.0)) + "%";
                    accent = lb.Busy ? Color.FromArgb(255, 180, 84) : Color.FromArgb(120, 205, 165);
                    dc = lb.Busy ? Theme.TextStrong : Theme.TextSub;
                }
                else if (lb.Busy)
                {
                    if (lb.Reading)
                    {
                        double epL = lb.ReadEstPct > 0 ? lb.ReadEstPct : (lb.ReadTotal > 0 ? (double)lb.ReadDone / lb.ReadTotal : 0);
                        pct = (float)epL;
                        detail = "Strata 读词";
                        if (epL > 0) detail += " " + ((int)Math.Round(Math.Min(1.0, epL) * 100.0)) + "%";
                        double rsL = lb.ReadSpeed > 0 ? lb.ReadSpeed : lb.PrefillTokPerS;
                        if (rsL >= 1) detail += " " + RateText(rsL) + " tok/s";
                        accent = Theme.Cpu;
                    }
                    else
                    {
                        pct = lb.MaxTokens > 0 ? (float)((double)lb.Generated / lb.MaxTokens) : 0f;
                        detail = "Strata 生成";
                        if (lb.TokPerS >= 0.5) detail += " " + RateText(lb.TokPerS) + " tok/s";
                        accent = Color.FromArgb(255, 180, 84);
                    }
                    dc = Theme.TextStrong;
                }
                else
                {
                    detail = "Strata 空闲";
                    pct = (float)lb.Occupancy;
                    accent = Color.FromArgb(120, 205, 165);
                    dc = Theme.TextSub;
                }
            }
            CompactTaskRow(g, "备机", detail, pct, accent, dc, x, y, w);
        }

        private void DrawCompactMayaRow(Graphics g, float x, float y, float w, Snapshot s)
        {
            SessionBackend mb = s.SessMayaB;
            string detail;
            float pct = 0f;
            Color accent;
            Color dc;
            if (!s.MayaUp)
            {
                detail = "未运行";
                accent = Color.FromArgb(150, 120, 120);
                dc = Color.FromArgb(160, 130, 130);
            }
            else if (s.MayaBusy && mb != null)
            {
                bool reading = mb.Reading || s.MayaState == "reading" || s.MayaPhase == "reading the prompt";
                if (reading)
                {
                    double ep = s.MayaReadEstPct > 0 ? s.MayaReadEstPct : (mb.ReadEstPct > 0 ? mb.ReadEstPct : (mb.ReadTotal > 0 ? (double)mb.ReadDone / mb.ReadTotal : 0));
                    pct = (float)ep;
                    detail = "读词";
                    if (ep > 0) detail += " " + ((int)Math.Round(Math.Min(1.0, ep) * 100.0)) + "%";
                    double rs = s.MayaReadSpeed > 0 ? s.MayaReadSpeed : (mb.ReadSpeed > 0 ? mb.ReadSpeed : mb.PrefillTokPerS);
                    if (rs >= 1) detail += " " + RateText(rs) + " tok/s";
                    accent = Theme.Cpu;
                }
                else
                {
                    pct = mb.MaxTokens > 0 ? (float)((double)mb.Generated / mb.MaxTokens) : 0f;
                    detail = "生成";
                    if (mb.TokPerS >= 0.5) detail += " " + RateText(mb.TokPerS) + " tok/s";
                    accent = Color.FromArgb(255, 180, 84);
                }
                dc = Theme.TextStrong;
            }
            else if (mb != null && (s.MayaState == "queued" || s.MayaQueued > 0))
            {
                detail = "排队中" + (s.MayaQueued > 0 ? " " + s.MayaQueued : "");
                pct = (float)mb.Occupancy;
                accent = Color.FromArgb(255, 209, 102);
                dc = Theme.TextStrong;
            }
            else
            {
                detail = s.MayaState == "unloaded" ? "未加载" : "空闲";
                pct = mb != null ? (float)mb.Occupancy : 0f;
                accent = Color.FromArgb(120, 205, 165);
                dc = Theme.TextSub;
            }
            CompactTaskRow(g, s.MayaShortLabel, detail, pct, accent, dc, x, y, w);
        }

        private void DrawCompactComfyRow(Graphics g, float x, float y, float w, Snapshot s)
        {
            string detail;
            float pct = 0f;
            Color accent;
            Color dc = Theme.TextSub;
            if (!s.ComfyUp)
            {
                detail = "未启动";
                accent = Color.FromArgb(110, 120, 135);
            }
            else if (s.ComfyExecuting || s.ComfyRunning > 0)
            {
                detail = "运行 " + s.ComfyRunning;
                if (s.ComfyPending > 0) detail += " · 等待 " + s.ComfyPending;
                if (s.ComfyStepFresh && s.ComfyStepTot > 0)
                {
                    pct = (float)s.ComfyStepCur / s.ComfyStepTot;
                    if (!string.IsNullOrEmpty(s.ComfyStepPct)) detail += " · " + s.ComfyStepPct;
                }
                else if (s.ComfyProgMax > 0) pct = (float)s.ComfyProgVal / s.ComfyProgMax;
                accent = Color.FromArgb(255, 180, 84);
                dc = Theme.TextStrong;
            }
            else if (s.ComfyPending > 0)
            {
                detail = "等待 " + s.ComfyPending;
                accent = Color.FromArgb(255, 209, 102);
            }
            else
            {
                detail = "空闲";
                accent = Color.FromArgb(120, 205, 165);
            }
            CompactTaskRow(g, "ComfyUI", detail, pct, accent, dc, x, y, w);
        }

        private void DrawCompactLanHardware(Graphics g, float x, float y, float w, Snapshot s)
        {
            bool ok = s.LanHwOk;
            string right;
            Color c;
            if (!ok)
            {
                right = "离线";
                c = Color.FromArgb(150, 120, 120);
            }
            else
            {
                right = "在线";
                c = Color.FromArgb(120, 205, 165);
            }
            CompactInfoLine(g, "备机", right, c, x, y, w);
            if (ok)
            {
                string l1 = "CPU " + s.LanCpu.ToString("0") + "%·GPU " + s.LanGpuUtil.ToString("0") + "%";
                if (s.LanGpuTemp > 0) l1 += "·" + s.LanGpuTemp.ToString("0") + "℃";
                if (s.LanGpuPower > 0) l1 += "·" + s.LanGpuPower.ToString("0") + "W";
                string l2 = "显存" + CompactGb(s.LanGpuMemUsed) + "/" + CompactGb(s.LanGpuMemTotal)
                    + "G·内存" + CompactGb(s.LanRamUsed) + "/" + CompactGb(s.LanRamTotal) + "G";
                Theme.TextEllipsis(g, l1, Theme.FCompactDetail, Theme.TextSub, x, y + 16f, w);
                Theme.TextEllipsis(g, l2, Theme.FCompactDetail, Theme.TextSub, x, y + 30f, w);
            }
            else
            {
                Theme.Text(g, "CPU —·GPU —·温度 —", Theme.FCompactDetail, Theme.TextMuted, x, y + 16f);
                Theme.Text(g, "显存—·内存—", Theme.FCompactDetail, Theme.TextMuted, x, y + 30f);
            }
        }

        private void DrawCompactCost(Graphics g, float x, float y, float w, Snapshot s)
        {
            double local = Math.Round(CostLedger.LocalTotal, 2);
            double lan = Math.Round(CostLedger.LanTotal, 2);
            double maya = Math.Round(CostLedger.MayaTotal, 2);
            double video = Math.Round(CostLedger.VideoTotal, 2);
            double all = local + lan + maya + video;
            double today = Math.Round(CostLedger.LocalToday + CostLedger.LanToday + CostLedger.MayaToday + CostLedger.VideoToday, 2);
            Theme.Text(g, "费用合计", Theme.FCompact, Theme.TextLabel, x, y + 8f);
            Theme.TextRight(g, "¥" + all.ToString("0.00"), Theme.FCompactBig, Theme.CostColor, x + w, y);
            string sub = "今日 ¥" + today.ToString("0.00") + " · ComfyUI ¥" + video.ToString("0.00");
            Theme.TextEllipsis(g, sub, Theme.FCompactDetail, Theme.TextMuted, x, y + 24f, w);
        }

        private void CompactRow(Graphics g, string label, float pct, Color accent,
            float labelX, float valRight, float y, string detail, float fillPct, float w)
        {
            // 上下两段式：第一行「标签 …… 已用/总量」，第二行整宽细进度条 + 百分比小字
            Theme.Text(g, label, Theme.FCompact, Theme.TextLabel, labelX, y);

            // 数字拆成「已用」亮色（随负载变色）+ 「/总量」弱化，右对齐在第一行
            int slash = detail.IndexOf('/');
            if (slash > 0)
            {
                string used = detail.Substring(0, slash);
                string total = detail.Substring(slash);   // 含 '/'
                float tw = Theme.Measure(g, total, Theme.FCompactDetail);
                Theme.TextRight(g, total, Theme.FCompactDetail, Theme.TextMuted, valRight, y);
                Theme.TextRight(g, used, Theme.FCompactDetail, Theme.ByLoad(accent, pct), valRight - tw, y);
            }
            else
            {
                Theme.TextRight(g, detail, Theme.FCompactDetail, Theme.TextStrong, valRight, y);
            }

            // 第二行：整宽进度条（更细），百分比描边小字放条右端
            float barX = labelX;
            float barW = w;
            float barH = 5f;
            float barY = y + 21f;
            Theme.Bar(g, new RectangleF(barX, barY, barW, barH), fillPct, accent);

            string pctStr = Fmt.Pct(pct);
            float px = barX + barW - Theme.Measure(g, pctStr, Theme.FSmall) - 4f;
            float py = barY - 3f;
            using (GraphicsPath gp = new GraphicsPath())
            {
                // 描边版文字：深色轮廓 + 亮色填充，压在渐变条上也清晰
                gp.AddString(pctStr, Theme.FSmall.FontFamily, (int)Theme.FSmall.Style,
                    Theme.FSmall.GetHeight(g), new PointF(px, py), Theme.Typographic());
                using (Pen outline = new Pen(Color.FromArgb(150, 6, 10, 16), 2.2f))
                using (SolidBrush fill = new SolidBrush(Theme.TextStrong))
                {
                    g.DrawPath(outline, gp);
                    g.FillPath(fill, gp);
                }
            }
        }

        // ------------------------------------------------------------------
        //  交互
        // ------------------------------------------------------------------
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _moved = false;
                _dragCursorStart = Cursor.Position;
                _dragWindowStart = Location;
            }
            else if (e.Button == MouseButtons.Right)
            {
                _menu.Show(this, e.Location);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_dragging)
            {
                // 只有左键真实按住时才移动，避免异常消息导致窗口乱跳
                if ((Control.MouseButtons & MouseButtons.Left) == 0) { _dragging = false; return; }

                Point now = Cursor.Position;
                int dx = now.X - _dragCursorStart.X;
                int dy = now.Y - _dragCursorStart.Y;
                if (Math.Abs(dx) > 2 || Math.Abs(dy) > 2) _moved = true;
                if (_moved)
                {
                    Location = new Point(_dragWindowStart.X + dx, _dragWindowStart.Y + dy);
                    Render();
                }
                return;
            }

            int hover = HitButton(e.Location);
            if (hover != _hoverBtn) { _hoverBtn = hover; Render(); }
            Cursor = (hover >= 0 || HitModelArea(e.Location) != 0) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                int btn = HitButton(e.Location);
                _dragging = false;
                if (_hoverBtn >= 0) { _hoverBtn = -1; }
                if (btn == 1) { Close(); return; }
                if (btn == 0) { _compact = !_compact; _settings.Compact = _compact; ToggleLayout(); return; }

                if (_moved) { _userMoved = true; RememberPosition(); _saveDebounce.Stop(); _saveDebounce.Start(); }
                else
                {
                    int area = HitModelArea(e.Location);
                    if (area != 0)
                    {
                        int tick = Environment.TickCount;
                        if (e.Clicks <= 1 && Math.Abs(tick - _lastUpperClickTick) > 350)
                        {
                            _lastUpperClickTick = tick;
                            CycleModelSpan(area == 1);
                        }
                    }
                }
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (HitButton(e.Location) >= 0) return;
            if (HitModelArea(e.Location) != 0) return;
            _compact = !_compact;
            _settings.Compact = _compact;
            ToggleLayout();
        }

        private int HitButton(Point p)
        {
            // 按钮矩形与绘制使用同一坐标系（已包含 ShadowPad）
            float lx = p.X / _zoom;
            float ly = p.Y / _zoom;
            if (_closeRect.Contains(lx, ly)) return 1;
            if (_compactRect.Contains(lx, ly)) return 0;
            return -1;
        }

        /// <summary>命中模型卡片：返回 1=备机模型，2=本机模型，0=其他。单击对应卡片独立切时间窗。</summary>
        private int HitModelArea(Point p)
        {
            if (_compact) return 0;
            float lx = p.X / _zoom;
            float ly = p.Y / _zoom;
            float x0 = ShadowPad + Pad;
            float cw = FullWidth - Pad * 2f;
            float top = ShadowPad + Pad + 26f + 10f;
            bool showLan = _showStrata && !string.IsNullOrEmpty(_lanUrl);
            bool showMaya = _showMaya;
            if (lx < x0 || lx > x0 + cw) return 0;
            float yy = top + 52f;
            if (showLan)
            {
                if (ly >= yy && ly <= yy + 120f) return 1;
                yy += 128f;
            }
            if (showMaya)
            {
                if (ly >= yy && ly <= yy + 120f) return 2;
            }
            return 0;
        }

        /// <summary>设置界面缩放（0.8–2.0，按 5% 吸附）</summary>
        private void SetUi(float ui)
        {
            if (ui < 0.8f) ui = 0.8f;
            if (ui > 2.0f) ui = 2.0f;
            ui = (float)Math.Round(ui * 20f) / 20f;
            if (Math.Abs(ui - _ui) < 0.001f) return;

            _ui = ui;
            _settings.Ui = (int)Math.Round(ui * 100f);
            ToggleLayout();     // 内部会 ApplySize + Render + 保存
        }

        private void StepUi(float delta) { SetUi(_ui + delta); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((ModifierKeys & Keys.Control) == Keys.Control && e.Delta != 0)
                StepUi(e.Delta > 0 ? 0.05f : -0.05f);
        }

        private void SetModelSpan(bool lan, int sec)
        {
            int span = SessionMath.NormalizeSpan(sec);
            if (!lan)
            {
                if (span == _sessSpan && Math.Abs(_sampler.SessionWindowSec - span) < 0.5) return;
                _sessSpan = span;
                _sampler.SessionWindowSec = span;
                _settings.SessSpanSec = span;
            }
            else
            {
                if (span == _lanSessSpan && Math.Abs(_sampler.LanSessionWindowSec - span) < 0.5) return;
                _lanSessSpan = span;
                _sampler.LanSessionWindowSec = span;
                _settings.LanSpanSec = span;
            }
            Render();
            _settings.Save();
        }

        private void CycleModelSpan(bool lan)
        {
            SetModelSpan(lan, SessionMath.NextSpan(lan ? _lanSessSpan : _sessSpan));
        }

        private void ToggleLayout()
        {
            ApplySize();
            Render();
            _settings.Save();
        }

        // ------------------------------------------------------------------
        protected override void WndProc(ref Message m)
        {
            const int WM_DPICHANGED = 0x02E0;
            const int WM_DISPLAYCHANGE = 0x007E;

            if (m.Msg == WM_DISPLAYCHANGE)
            {
                base.WndProc(ref m);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        try
                        {
                            _scale = Native.GetDpiForWindow(Handle) / 96f;
                            ApplySize();
                            Rectangle vs = SystemInformation.VirtualScreen;
                            Rectangle r = new Rectangle(Location, Size);
                            if (!vs.Contains(new Point(r.Left + 20, r.Top + 20)))
                            {
                                Rectangle wa = WorkArea();
                                Location = new Point(wa.Right - Width - 12, wa.Top + 12);
                            }
                            Render();
                        }
                        catch { }
                    });
                }
                catch { }
                return;
            }

            if (m.Msg == WM_DPICHANGED)
            {
                int dpi = m.WParam.ToInt32() & 0xFFFF;
                if (dpi > 0)
                {
                    _scale = dpi / 96f;
                    ApplySize();
                    Render();
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _anim.Stop();
            _saveDebounce.Stop();
            // 只记录"用户真正拖过"的位置：程序化挪动（SetWindowPos 测试、DPI/分辨率变化）
            // 不应覆盖用户的偏好位置。
            if (_userMoved) { RememberPosition(); }
            _settings.Save();

            try { _sampler.Sampled -= OnSampled; } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_frame != null) { _frame.Dispose(); _frame = null; }
                if (_fade != null) { _fade.Dispose(); _fade = null; }
                _surface.Dispose();
                _anim.Dispose();
                _saveDebounce.Dispose();
            try { if (_keepTop != null) { _keepTop.Stop(); _keepTop.Dispose(); } } catch { }
                if (_trayIcon != null) { _trayIcon.Dispose(); _trayIcon = null; }
            }
            base.Dispose(disposing);
        }
    }

    // =====================================================================
    //  深色右键菜单渲染
    // =====================================================================
    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected ? Color.White : Color.FromArgb(226, 232, 240);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = e.ImageRectangle;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(Color.FromArgb(80, 200, 250), 2f))
            {
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                g.DrawLines(p, new PointF[] {
                    new PointF(cx - 4.5f, cy),
                    new PointF(cx - 1f, cy + 3.5f),
                    new PointF(cx + 5f, cy - 4f)
                });
            }
        }

        private sealed class DarkColors : ProfessionalColorTable
        {
            private static readonly Color Bg = Color.FromArgb(24, 28, 35);
            private static readonly Color Sel = Color.FromArgb(38, 56, 74);

            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color MenuBorder { get { return Color.FromArgb(52, 62, 76); } }
            public override Color MenuItemBorder { get { return Sel; } }
            public override Color MenuItemSelected { get { return Sel; } }
            public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
            public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
            public override Color SeparatorDark { get { return Color.FromArgb(44, 52, 64); } }
            public override Color SeparatorLight { get { return Color.FromArgb(44, 52, 64); } }
            public override Color CheckBackground { get { return Sel; } }
            public override Color CheckSelectedBackground { get { return Sel; } }
        }
    }
}
