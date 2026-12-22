// Capture.cs —— 找窗口 + 抓窗口画面（三级回退），绝不抓桌面其他区域。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AkRain
{
    public class WindowInfo
    {
        public IntPtr Hwnd;
        public string Title;
        public string Class;
        public int Width;
        public int Height;
        /// <summary>窗口所属进程 ID。用来排除本程序自己的窗口。</summary>
        public int Pid;
        public override string ToString()
        {
            return string.Format("[{0}] {1}  ({2}x{3})  {4}",
                Hwnd.ToInt64().ToString("X"), Title, Width, Height, Class);
        }
    }

    public static class WindowFinder
    {
        public static List<WindowInfo> EnumAll()
        {
            List<WindowInfo> list = new List<WindowInfo>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h)) return true;
                Native.RECT r;
                if (!Native.GetClientRect(h, out r)) return true;
                if (r.Width < 320 || r.Height < 200) return true;
                WindowInfo wi = new WindowInfo();
                wi.Hwnd = h;
                wi.Title = Native.TitleOf(h);
                wi.Class = Native.ClassOf(h);
                wi.Width = r.Width;
                wi.Height = r.Height;
                uint pid = 0;
                try { Native.GetWindowThreadProcessId(h, out pid); } catch { }
                wi.Pid = (int)pid;
                if (wi.Title.Length == 0) return true;
                list.Add(wi);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        /// <summary>按标题关键字找最大的那个窗口；hint 为空时取面积最大的候选。</summary>
        /// <remarks>
        /// 必须排除本进程自己的窗口：程序主窗口标题里含「明日方舟」，
        /// 若不排除，游戏不在前台时会把自己的窗口当成游戏锁定，
        /// 之后就再也不会重新查找（target != null），表现为「切到窗口仍不识别」。
        /// 12-13 21:39 实机踩过：日志里出现「已锁定窗口：ak-rain —— 明日方舟「雨爱」 660x470」。
        /// </remarks>
        public static WindowInfo Find(string hint)
        {
            List<WindowInfo> all = EnumAll();
            WindowInfo best = null;
            long bestArea = 0;
            int selfPid = 0;
            try { selfPid = System.Diagnostics.Process.GetCurrentProcess().Id; } catch { }
            for (int i = 0; i < all.Count; i++)
            {
                WindowInfo w = all[i];
                // 跳过自己的窗口
                if (selfPid != 0 && w.Pid == selfPid) continue;
                bool ok = string.IsNullOrEmpty(hint)
                    || w.Title.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!ok) continue;
                long area = (long)w.Width * w.Height;
                if (area > bestArea) { bestArea = area; best = w; }
            }
            return best;
        }
    }

    public enum CaptureMethod { PrintWindowFull, BitBltWindow, ScreenCrop }

    public class CaptureResult
    {
        public Bitmap Frame;
        public CaptureMethod Method;
        public long ElapsedMs;
        /// <summary>true 表示 Frame 是复用缓冲，调用方不要 Dispose。</summary>
        public bool Reusable;
    }

    public static class Capturer
    {
        public static IntPtr Foreground { get { return Native.GetForegroundWindow(); } }

        /// <summary>后台窗口是否也试 PrintWindow。默认关（游戏窗口拿不到，还会每帧分配 16MB）。</summary>
        public static bool AllowBackgroundPrintWindow = false;

        /// <summary>
        /// 把窗口的某个区域抓到一块可复用的位图里（缓冲区按需创建，之后反复使用）。
        /// 长时间运行靠这个：每帧零分配，50 分钟也不会有 LOH 抖动。
        /// 返回 null 表示这帧没抓到；buffer 保持不变。
        /// </summary>
        public static CaptureResult GrabRegionInto(IntPtr hwnd, System.Drawing.Rectangle region,
                                                   ref Bitmap buffer, out string reason)
        {
            return GrabRegionInto(hwnd, region, null, ref buffer, out reason);
        }

        /// <summary>
        /// 同上，但只把 parts 这几块拷进缓冲区（union 仍然是整个缓冲区的大小和偏移）。
        /// 并集区域常常是「左边一列 + 顶部中间」，中间大片空地没必要每帧拷一遍。
        /// </summary>
        public static CaptureResult GrabRegionInto(IntPtr hwnd, System.Drawing.Rectangle region,
                                                   System.Drawing.Rectangle[] parts,
                                                   ref Bitmap buffer, out string reason)
        {
            reason = null;
            // 用客户区（游戏画面本体），不含标题栏/边框；窗口化时也不会把桌面算进来
            Native.RECT wr = Native.ClientScreenRect(hwnd);
            if (wr.Width <= 0 || wr.Height <= 0) { reason = "窗口尺寸为 0"; return null; }

            System.Drawing.Rectangle r = System.Drawing.Rectangle.Intersect(
                region, new System.Drawing.Rectangle(0, 0, wr.Width, wr.Height));
            if (r.Width < 1 || r.Height < 1) { reason = "抓取区域为空"; return null; }

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            bool fg = (Foreground == hwnd);

            if (fg)
            {
                try
                {
                    if (buffer == null || buffer.Width != r.Width || buffer.Height != r.Height)
                    {
                        if (buffer != null) buffer.Dispose();
                        buffer = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
                    }
                    using (Graphics g = Graphics.FromImage(buffer))
                    {
                        if (parts == null)
                        {
                            g.CopyFromScreen(wr.Left + r.X, wr.Top + r.Y, 0, 0,
                                             new Size(r.Width, r.Height), CopyPixelOperation.SourceCopy);
                        }
                        else
                        {
                            for (int i = 0; i < parts.Length; i++)
                            {
                                System.Drawing.Rectangle p = System.Drawing.Rectangle.Intersect(parts[i], r);
                                if (p.Width < 1 || p.Height < 1) continue;
                                g.CopyFromScreen(wr.Left + p.X, wr.Top + p.Y,
                                                 p.X - r.X, p.Y - r.Y,
                                                 new Size(p.Width, p.Height), CopyPixelOperation.SourceCopy);
                            }
                        }
                    }
                    if (!IsMostlyBlack(buffer))
                    {
                        CaptureResult ok = new CaptureResult();
                        ok.Frame = buffer;
                        ok.Method = CaptureMethod.ScreenCrop;
                        ok.ElapsedMs = sw.ElapsedMilliseconds;
                        ok.Reusable = true;
                        return ok;
                    }
                }
                catch { }
            }

            string whyFull;
            // 窗口不在前台时不要再去试 PrintWindow：
            // 这个 Unity 窗口的 PrintWindow 必然失败，而它每次都分配一整张窗口大小的位图
            // （2560x1600 = 16MB），10fps 就是 160MB/s 的垃圾 —— 实测能把内存吃到几个 GB。
            if (!fg && !AllowBackgroundPrintWindow)
            {
                reason = "窗口不在前台（只在游戏窗口位于前台时才抓屏）";
                return null;
            }

            CaptureResult full = Grab(hwnd, CaptureMethod.PrintWindowFull, out whyFull);
            if (full == null)
            {
                reason = whyFull;
                return null;
            }
            try
            {
                Bitmap crop = full.Frame.Clone(r, PixelFormat.Format32bppArgb);
                CaptureResult cr = new CaptureResult();
                cr.Frame = crop;
                cr.Method = full.Method;
                cr.ElapsedMs = sw.ElapsedMilliseconds;
                cr.Reusable = false;
                return cr;
            }
            catch
            {
                reason = "裁剪失败";
                return null;
            }
            finally
            {
                full.Frame.Dispose();
            }
        }

        /// <summary>
        /// 抓一帧，返回的 Bitmap 由调用方释放。
        /// 安全约束：PrintWindow 可以抓被遮挡的窗口；BitBlt/屏幕拷贝只能在窗口位于前台时用，
        /// 否则会把「盖在上面的别的窗口」的像素读进来 —— 那是隐私事故，不是识别问题。
        /// </summary>
        public static CaptureResult Grab(IntPtr hwnd, CaptureMethod firstTry, out string reason)
        {
            reason = null;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            Native.RECT wr = Native.ClientScreenRect(hwnd);
            if (wr.Width <= 0 || wr.Height <= 0) { reason = "窗口尺寸为 0"; return null; }

            bool foreground = (Foreground == hwnd);
            bool sawBlackPW = false;

            // 实测结论（明日方舟 PC 版，Unity/D3D）：
            //   PrintWindow 直接返回失败；BitBlt 拿到白块；只有屏幕拷贝是真实画面。
            // 所以前台时优先屏幕拷贝，不在前台时只敢用 PrintWindow。
            CaptureMethod[] order = foreground
                ? new CaptureMethod[] { CaptureMethod.ScreenCrop, CaptureMethod.PrintWindowFull, CaptureMethod.BitBltWindow }
                : new CaptureMethod[] { CaptureMethod.PrintWindowFull };

            for (int i = 0; i < order.Length; i++)
            {
                CaptureMethod m = order[i];
                if (m != CaptureMethod.PrintWindowFull && !foreground)
                {
                    reason = "窗口被遮挡（PrintWindow 抓不到，又不敢截屏）";
                    continue;
                }

                Bitmap bmp = null;
                try
                {
                    if (m == CaptureMethod.PrintWindowFull) bmp = ByPrintWindow(hwnd, wr);
                    else if (m == CaptureMethod.BitBltWindow) bmp = ByBitBltWindow(hwnd, wr);
                    else bmp = ByScreenCrop(wr);

                    if (bmp != null && !IsMostlyBlack(bmp))
                    {
                        CaptureResult cr = new CaptureResult();
                        cr.Frame = bmp;
                        cr.Method = m;
                        cr.ElapsedMs = sw.ElapsedMilliseconds;
                        return cr;
                    }
                    if (bmp != null) { bmp.Dispose(); if (m == CaptureMethod.PrintWindowFull) sawBlackPW = true; }
                }
                catch
                {
                    if (bmp != null) bmp.Dispose();
                }
            }
            if (sawBlackPW) reason = "PrintWindow 全黑（游戏可能最小化或用了独占全屏）";
            if (reason == null) reason = "三种方式都没拿到画面";
            return null;
        }

        public static CaptureResult Grab(IntPtr hwnd, CaptureMethod firstTry)
        {
            string reason;
            return Grab(hwnd, firstTry, out reason);
        }

        /// <summary>
        /// 只抓窗口里的某一块（region 相对窗口左上角）。
        /// 这是长时间运行的关键：整窗 2560x1600 = 16MB/帧，10fps 就是 160MB/s 的垃圾；
        /// 只截左栏+回合区大约 0.1MB/帧，能连续跑几小时。
        /// </summary>
        public static CaptureResult GrabRegion(IntPtr hwnd, System.Drawing.Rectangle region, out string reason)
        {
            reason = null;
            Native.RECT wr = Native.ClientScreenRect(hwnd);
            if (wr.Width <= 0 || wr.Height <= 0) { reason = "窗口尺寸为 0"; return null; }

            System.Drawing.Rectangle r = System.Drawing.Rectangle.Intersect(
                region, new System.Drawing.Rectangle(0, 0, wr.Width, wr.Height));
            if (r.Width < 1 || r.Height < 1) { reason = "抓取区域为空"; return null; }

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            bool fg = (Foreground == hwnd);

            if (fg)
            {
                try
                {
                    Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(wr.Left + r.X, wr.Top + r.Y, 0, 0,
                                         new Size(r.Width, r.Height), CopyPixelOperation.SourceCopy);
                    }
                    if (!IsMostlyBlack(bmp))
                    {
                        CaptureResult ok = new CaptureResult();
                        ok.Frame = bmp;
                        ok.Method = CaptureMethod.ScreenCrop;
                        ok.ElapsedMs = sw.ElapsedMilliseconds;
                        return ok;
                    }
                    bmp.Dispose();
                }
                catch { }
            }

            // 回退：整窗抓（PrintWindow）再裁
            string whyFull;
            // 窗口不在前台时不要再去试 PrintWindow：
            // 这个 Unity 窗口的 PrintWindow 必然失败，而它每次都分配一整张窗口大小的位图
            // （2560x1600 = 16MB），10fps 就是 160MB/s 的垃圾 —— 实测能把内存吃到几个 GB。
            if (!fg && !AllowBackgroundPrintWindow)
            {
                reason = "窗口不在前台（只在游戏窗口位于前台时才抓屏）";
                return null;
            }

            CaptureResult full = Grab(hwnd, CaptureMethod.PrintWindowFull, out whyFull);
            if (full == null)
            {
                reason = whyFull;
                return null;
            }
            try
            {
                Bitmap crop = full.Frame.Clone(r, PixelFormat.Format32bppArgb);
                CaptureResult cr = new CaptureResult();
                cr.Frame = crop;
                cr.Method = full.Method;
                cr.ElapsedMs = sw.ElapsedMilliseconds;
                return cr;
            }
            catch
            {
                reason = "裁剪失败";
                return null;
            }
            finally
            {
                full.Frame.Dispose();
            }
        }

        /// <summary>只用指定的一种方式抓一张，供 --probe 诊断用。</summary>
        public static Bitmap GrabSingle(IntPtr hwnd, CaptureMethod m, out bool black)
        {
            Native.RECT wr = Native.ClientScreenRect(hwnd);
            Bitmap bmp = null;
            try
            {
                if (m == CaptureMethod.PrintWindowFull) bmp = ByPrintWindow(hwnd, wr);
                else if (m == CaptureMethod.BitBltWindow) bmp = ByBitBltWindow(hwnd, wr);
                else bmp = ByScreenCrop(wr);
            }
            catch { bmp = null; }
            black = (bmp == null) || IsMostlyBlack(bmp);
            return bmp;
        }

        public static double MeanLum(Bitmap bmp)
        {
            if (bmp == null) return -1;
            int stepX = Math.Max(1, bmp.Width / 40);
            int stepY = Math.Max(1, bmp.Height / 24);
            long sum = 0; int n = 0;
            for (int y = 0; y < bmp.Height; y += stepY)
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    Color c = bmp.GetPixel(x, y);
                    sum += (c.R + c.G + c.B) / 3;
                    n++;
                }
            return n == 0 ? -1 : sum / (double)n;
        }

        static Bitmap ByPrintWindow(IntPtr hwnd, Native.RECT wr)
        {
            Bitmap bmp = new Bitmap(wr.Width, wr.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                bool ok = Native.PrintWindow(hwnd, hdc, (uint)Native.PW_RENDERFULLCONTENT);
                g.ReleaseHdc(hdc);
                if (!ok) return null;
            }
            return bmp;
        }

        static Bitmap ByBitBltWindow(IntPtr hwnd, Native.RECT wr)
        {
            IntPtr wdc = Native.GetWindowDC(hwnd);
            if (wdc == IntPtr.Zero) return null;
            Bitmap bmp = new Bitmap(wr.Width, wr.Height, PixelFormat.Format32bppArgb);
            try
            {
                IntPtr mdc = Native.CreateCompatibleDC(wdc);
                IntPtr hbmp = Native.CreateCompatibleBitmap(wdc, wr.Width, wr.Height);
                IntPtr old = Native.SelectObject(mdc, hbmp);
                bool ok = Native.BitBlt(mdc, 0, 0, wr.Width, wr.Height, wdc, 0, 0, Native.SRCCOPY | (int)Native.CAPTUREBLT);
                if (ok)
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr gdc = g.GetHdc();
                        Native.BitBlt(gdc, 0, 0, wr.Width, wr.Height, mdc, 0, 0, Native.SRCCOPY);
                        g.ReleaseHdc(gdc);
                    }
                }
                Native.SelectObject(mdc, old);
                Native.DeleteObject(hbmp);
                Native.DeleteDC(mdc);
                if (!ok) return null;
            }
            finally
            {
                Native.ReleaseDC(hwnd, wdc);
            }
            return bmp;
        }

        static Bitmap ByScreenCrop(Native.RECT wr)
        {
            int w = wr.Width, h = wr.Height;
            if (w <= 0 || h <= 0) return null;
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(wr.Left, wr.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        /// <summary>整帧几乎全黑说明抓取失败（Unity 常见），据此判断要不要换策略。</summary>
        public static bool IsMostlyBlack(Bitmap bmp)
        {
            int stepX = Math.Max(1, bmp.Width / 40);
            int stepY = Math.Max(1, bmp.Height / 24);
            long sum = 0; int n = 0;
            for (int y = 0; y < bmp.Height; y += stepY)
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    Color c = bmp.GetPixel(x, y);
                    sum += (c.R + c.G + c.B) / 3;
                    n++;
                }
            if (n == 0) return true;
            return (sum / (double)n) < 6.0;
        }
    }
}
