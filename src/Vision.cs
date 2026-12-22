// Vision.cs —— 帧归一化、像素统计、槽位识别、回合数字变化检测。
// 设计原则：只吃「相对坐标 ROI」，不锁分辨率；分类先用颜色/形状特征，模板匹配作为补强。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AkRain
{
    /// <summary>
    /// 一帧画面 + 它在整个窗口里的偏移。
    /// 为了省内存，抓帧时只截「所有 ROI 的并集」这一小块，ROI 坐标仍按整窗相对坐标写，
    /// 由这个对象负责换算。
    /// </summary>
    public class FrameView
    {
        public System.Drawing.Bitmap Bmp;
        public int OffX, OffY;     // 这块图在窗口坐标里的左上角
        public int FullW, FullH;   // 整个窗口的尺寸

        public Rectangle RectFor(Roi roi)
        {
            Rectangle r = roi.ToRect(FullW, FullH);
            return ClampAbs(r);
        }

        /// <summary>按整窗绝对坐标取一块像素（用于跨越槽框边界的区域，比如右侧的省略号）。</summary>
        public Px CropAbs(Rectangle absRect)
        {
            Rectangle r = ClampAbs(absRect);
            if (r.Width < 1 || r.Height < 1) return null;
            return Px.FromBitmap(Bmp, r);
        }

        Rectangle ClampAbs(Rectangle r)
        {
            r.X -= OffX;
            r.Y -= OffY;
            Rectangle bounds = new Rectangle(0, 0, Bmp.Width, Bmp.Height);
            r.Intersect(bounds);
            // 完全落在图外时 Intersect 会得到空矩形。以前这里强行补成 1x1，
            // 会造出「X 正好等于 Bmp.Width」这种越界 1 像素的矩形，LockBits 直接 AccessViolation。
            // 现在空就是空，调用方自己判断。
            if (r.Width <= 0 || r.Height <= 0) return Rectangle.Empty;
            return r;
        }
    }

    /// <summary>相对坐标矩形（0~1，相对整帧宽高）。</summary>
    public class Roi
    {
        public double X, Y, W, H;
        public Roi() { }
        public Roi(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
        public Rectangle ToRect(int frameW, int frameH)
        {
            int x = (int)Math.Round(X * frameW);
            int y = (int)Math.Round(Y * frameH);
            int w = (int)Math.Round(W * frameW);
            int h = (int)Math.Round(H * frameH);
            if (w < 1) w = 1;
            if (h < 1) h = 1;
            if (x < 0) x = 0;
            if (y < 0) y = 0;
            if (x + w > frameW) w = frameW - x;
            if (y + h > frameH) h = frameH - y;
            if (w < 1) w = 1;
            if (h < 1) h = 1;
            return new Rectangle(x, y, w, h);
        }
    }

    /// <summary>一块像素的平面拷贝，方便快速统计。</summary>
    public sealed class Px
    {
        public int W, H;
        public byte[] R, G, B;

        public static Px FromBitmap(Bitmap bmp, Rectangle rect)
        {
            Px p = new Px();

            // 关键：LockBits 传入越界矩形不会抛托管异常，而是直接 AccessViolation（不可捕获，进程秒退）。
            // 实机上 Bmp 是「所有 ROI 的并集」(约 1800x1440)，而 ROI 是整窗 (2560x1600) 的绝对坐标，
            // 两者尺寸不一致时 rect 就可能超出 Bmp 边界。这里统一裁剪到图像范围内。
            // 配合 Monitor.UnionOfRois 里给并集加的 2px padding，双保险。
            int bw = bmp.Width, bh = bmp.Height;
            Rectangle safe = Rectangle.Intersect(rect, new Rectangle(0, 0, bw, bh));
            if (safe.Width <= 0 || safe.Height <= 0 || safe.Width != rect.Width || safe.Height != rect.Height)
            {
                // 诊断：记录越界的具体数值，便于定位是哪个 ROI/换算出的问题
                Log.Write(string.Format("[Px] 矩形越界/裁边 rect={0} bmp={1}x{2} -> safe={3}",
                          rect, bw, bh, safe));
            }
            if (safe.Width <= 0 || safe.Height <= 0)
            {
                p.W = 0; p.H = 0;
                p.R = new byte[0]; p.G = new byte[0]; p.B = new byte[0];
                return p;
            }

            p.W = safe.Width; p.H = safe.Height;
            int n = p.W * p.H;
            p.R = new byte[n]; p.G = new byte[n]; p.B = new byte[n];

            BitmapData bd = bmp.LockBits(safe, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = bd.Stride;
                byte[] buf = new byte[stride * safe.Height];
                Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                for (int y = 0; y < p.H; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < p.W; x++)
                    {
                        int i = y * p.W + x;
                        int o = row + x * 4;
                        p.B[i] = buf[o];
                        p.G[i] = buf[o + 1];
                        p.R[i] = buf[o + 2];
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
            return p;
        }

        public Px Sub(double x0, double y0, double x1, double y1)
        {
            int ax = (int)Math.Round(x0 * W), ay = (int)Math.Round(y0 * H);
            int bx = (int)Math.Round(x1 * W), by = (int)Math.Round(y1 * H);
            ax = Clamp(ax, 0, W - 1); ay = Clamp(ay, 0, H - 1);
            bx = Clamp(bx, ax + 1, W); by = Clamp(by, ay + 1, H);
            Px p = new Px();
            p.W = bx - ax; p.H = by - ay;
            int n = p.W * p.H;
            p.R = new byte[n]; p.G = new byte[n]; p.B = new byte[n];
            for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                {
                    int src = (ay + y) * W + (ax + x);
                    int dst = y * p.W + x;
                    p.R[dst] = R[src]; p.G[dst] = G[src]; p.B[dst] = B[src];
                }
            return p;
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    /// <summary>一组颜色统计指标，全部归一化到 0~1（亮度 0~255 除外）。</summary>
    public class ColorStats
    {
        public double MeanR, MeanG, MeanB;
        public double MeanLum;      // 0~255
        public double MeanSat;      // 0~1
        public double GreenRatio;   // 满足「绿」判据的像素比例
        public double BrightRatio;  // 亮度 > 150 的比例
        public double DarkRatio;    // 亮度 < 45 的比例
        public double OliveRatio;   // 橄榄/土黄（WARNING 框）比例
        public double GrayRatio;    // 低饱和比例

        public static ColorStats Of(Px p)
        {
            ColorStats s = new ColorStats();
            int n = p.W * p.H;
            double sr = 0, sg = 0, sb = 0, sl = 0, ss = 0;
            int green = 0, bright = 0, dark = 0, olive = 0, gray = 0;
            for (int i = 0; i < n; i++)
            {
                int r = p.R[i], g = p.G[i], b = p.B[i];
                sr += r; sg += g; sb += b;
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                sl += lum;
                int mx = Math.Max(r, Math.Max(g, b));
                int mn = Math.Min(r, Math.Min(g, b));
                double sat = mx == 0 ? 0 : (mx - mn) / (double)mx;
                ss += sat;

                // 「绿」判据按实测放宽：这个 UI 的绿边是青绿(teal)，G 与 B 接近，
                // 早先要求 g > b+10 会把真绿边全部漏掉。
                if (g > r + 12 && g >= b - 6 && g > 55) green++;
                if (lum > 150) bright++;
                if (lum < 45) dark++;
                if (sat < 0.18) gray++;
                // WARNING 框：暗橄榄，色相约 50~65 度
                if (lum > 40 && lum < 120 && sat > 0.18 && sat < 0.70 && g >= b + 12 && r >= b + 8 && r <= g + 30 && b < 110)
                    olive++;
            }
            if (n == 0) n = 1;
            s.MeanR = sr / n; s.MeanG = sg / n; s.MeanB = sb / n;
            s.MeanLum = sl / n;
            s.MeanSat = ss / n;
            s.GreenRatio = green / (double)n;
            s.BrightRatio = bright / (double)n;
            s.DarkRatio = dark / (double)n;
            s.OliveRatio = olive / (double)n;
            s.GrayRatio = gray / (double)n;
            return s;
        }
    }

    public enum SlotState { Unknown = 0, Alive = 1, Dead = 2 }
    public enum DeathKind { None = 0, CrossEyes, Offline, Left, Unclear }

    public class SlotReading
    {
        public SlotState State = SlotState.Unknown;
        public DeathKind Kind = DeathKind.None;
        public bool IsMe;
        public bool HasEllipsis;
        /// <summary>箭头区 / 竖条上方区的绿色占比，调参用。</summary>
        public double ArrowMid, ArrowAbove;
        /// <summary>左边框竖条的连续度 0~1：低于阈值就认为这一格被面板挡住了。</summary>
        public double FrameScore;
        /// <summary>省略号区域检出的亮点个数 / 最高亮度，调参用。</summary>
        public int EllipsisDots;
        public double EllipsisMaxLum;
        public double EllipsisAspect;
        /// <summary>中央近白像素占比（判定阵亡图标用）。</summary>
        public double IconFrac;
        /// <summary>框色：Teal(青，可战斗/我)、White(白框活人)、Gray(灰框已死)、Dark、Unknown。</summary>
        public string FrameTone = "?";
        public double Confidence;
        public ColorStats Stats;
        public string[] Trace = new string[0];
    }

    /// <summary>单个槽位的判定阈值，全部可从配置覆盖。</summary>
    public class SlotThresholds
    {
        /// <summary>已废弃：青边只出现在「我」那格，不再需要箭头区分。保留字段兼容旧配置。</summary>
        public bool RequireArrowForMe = false;
        public double GreenEdgeMinRatio = 0.10;
        // 箭头是左侧留白里那个深绿小三角（不是白色高亮，这点实测纠正过）
        public double ArrowGreenMinRatio = 0.05;
        public double EllipsisBrightMin = 150;
        /// <summary>省略号圆点的亮度门槛。</summary>
        public double EllipsisDotLum = 110;
        public double EllipsisMaxBandLum = 90;
        public int EllipsisDotMin = 2;
        public double OfflineMaxLum = 55;
        public double OfflineMinBright = 0.04;
        public double OfflineMaxBright = 0.30;
        public double OfflineMaxSat = 0.12;
        public double WarningMinOlive = 0.55;
        /// <summary>阵亡图标（××眼）白色像素占比范围。</summary>
        public double DeathIconMinFrac = 0.05;
        public double DeathIconMaxFrac = 0.42;
        public int DebugIconFrac;
        /// <summary>中央白色图形（链条/小人）占比范围。</summary>
        public double GlyphMinFrac = 0.03;
        public double GlyphMaxFrac = 0.40;
        /// <summary>阵亡图标 NCC 匹配的最低分。</summary>
        public double IconNccMin = 0.55;
        /// <summary>诊断：打印压暗分支的图标匹配分数（环境变量 AKRAIN_DIM_DBG=1 打开）。</summary>
        public bool DbgSlot = Environment.GetEnvironmentVariable("AKRAIN_DIM_DBG") == "1";
        public double CrossEyesMinLum = 25;
        public double CrossEyesMaxLum = 120;
        /// <summary>阵亡格几乎没有高光；正常头像（哪怕灰白画风）高光占比高得多。</summary>
        public double CrossEyesMaxBright = 0.10;
        public double AliveMinSat = 0.18;
        /// <summary>
        /// 「已离开」图标格中央区的暗像素占比上限。超过即认为是大片深色（面板/遮挡），不是离开图标。
        /// 实测：真离开图标 0.117；干员详情面板压在槽位上时 0.437~0.670。
        /// 取 0.30，两边余量都充足。
        /// </summary>
        public double RunIconMaxDark = 0.30;
        /// <summary>框线连续度低于它 → 认为这一格被面板遮住，一律判未知，绝不判死。</summary>
        public double MinFrameScore = 0.35;
    }

    public static class SlotReader
    {
        /// <summary>诊断开关：设环境变量 AKRAIN_ELL_DBG=1 打开省略号分段诊断。</summary>
        public static bool Dbg = Environment.GetEnvironmentVariable("AKRAIN_ELL_DBG") == "1";
        /// <summary>最近一次 HasDeathIcon 算出的 NCC 最高分，仅供调试输出。</summary>
        public static double LastIconFrac;

        static double[] DeathTemplateArr;
        const int DeathTemplateW = 24, DeathTemplateH = 24;

        static double[] DeathTemplate
        {
            get
            {
                if (DeathTemplateArr == null)
                {
                    double[] src = AkRain.DeathTemplate.Pixels;
                    DeathTemplateArr = new double[src.Length];
                    for (int i = 0; i < src.Length; i++) DeathTemplateArr[i] = src[i];
                }
                return DeathTemplateArr;
            }
        }

        /// <summary>
        /// 绿边：槽框最左侧那条青色竖条。
        /// 关键是「竖条」而不是「绿色面积」——只看单列的青色连续性，
        /// 头像里的绿色是分散的，不会形成一列连续竖条。
        /// </summary>
        public static bool HasGreenEdge(Px slot, SlotThresholds th)
        {
            int x0 = 0, x1 = Math.Max(2, (int)(slot.W * 0.10));
            int y0 = (int)(slot.H * 0.05), y1 = (int)(slot.H * 0.98);
            if (y1 <= y0) return false;

            for (int x = x0; x < x1; x++)
            {
                int run = 0, best = 0;
                for (int y = y0; y < y1; y++)
                {
                    int i = y * slot.W + x;
                    int r = slot.R[i], g = slot.G[i], b = slot.B[i];
                    if (g > r + 25 && g > b + 4 && g > 85) { run++; if (run > best) best = run; }
                    else run = 0;
                }
                // 实测：真「我」那一格青色竖条是通高（133/133）；
                // 其他格子偶尔有零星青色（48/133 ≈ 36%），所以门槛定 70%。
                if (best >= (y1 - y0) * 0.70) return true;
            }
            return false;
        }

        /// <summary>
        /// 省略号判定：右中带里 2~4 个「小而方、横向排开、几乎同一行」的亮点。
        /// 刻意排斥长条（掉线图标的横线会被误认成省略号，这是踩过的坑）。
        /// </summary>
        public static bool HasEllipsis(Px slot, SlotThresholds th)
        {
            Px band = slot.Sub(0.55, 0.32, 0.98, 0.68);
            int w = band.W, h = band.H;
            if (w < 6 || h < 4) return false;

            // 省略号必须落在「暗背景」上。头像里的高光/眼睛也凑得出 3 个亮点，
            // 用背景亮度先筛一道，能干掉绝大部分误判（实测踩过：猫脸高光被当成省略号）。
            double bandLum = 0;
            for (int i = 0; i < w * h; i++)
                bandLum += 0.299 * band.R[i] + 0.587 * band.G[i] + 0.114 * band.B[i];
            bandLum /= (w * h);
            if (bandLum > th.EllipsisMaxBandLum) return false;

            bool[] mask = new bool[w * h];
            for (int i = 0; i < w * h; i++)
            {
                int r = band.R[i], g = band.G[i], b = band.B[i];
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                mask[i] = lum >= th.EllipsisBrightMin;
            }

            bool[] seen = new bool[w * h];
            int[] q = new int[w * h];
            List<int> bxs = new List<int>(), bys = new List<int>();
            List<int> bws = new List<int>(), bhs = new List<int>();

            for (int i = 0; i < w * h; i++)
            {
                if (!mask[i] || seen[i]) continue;
                int head = 0, tail = 0;
                q[tail++] = i; seen[i] = true;
                int minX = w, maxX = -1, minY = h, maxY = -1, size = 0;
                while (head < tail)
                {
                    int cur = q[head++]; size++;
                    int cx = cur % w, cy = cur / w;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = cx + (k == 0 ? -1 : (k == 1 ? 1 : 0));
                        int ny = cy + (k == 2 ? -1 : (k == 3 ? 1 : 0));
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int ni = ny * w + nx;
                        if (mask[ni] && !seen[ni]) { seen[ni] = true; q[tail++] = ni; }
                    }
                }
                if (size < 1 || size > 400) continue;
                bxs.Add((minX + maxX) / 2); bys.Add((minY + maxY) / 2);
                bws.Add(maxX - minX + 1); bhs.Add(maxY - minY + 1);
            }

            if (bxs.Count < th.EllipsisDotMin || bxs.Count > 4) return false;

            int maxDotW = Math.Max(2, (int)(w * 0.25));
            int maxDotH = Math.Max(2, (int)(h * 0.75));
            int rowMin = int.MaxValue, rowMax = int.MinValue;
            for (int i = 0; i < bxs.Count; i++)
            {
                if (bws[i] > maxDotW || bhs[i] > maxDotH) return false;          // 太长 → 是线，不是点
                double aspect = bws[i] / (double)Math.Max(1, bhs[i]);
                if (aspect < 0.30 || aspect > 3.0) return false;                  // 不像"点"
                if (bys[i] < rowMin) rowMin = bys[i];
                if (bys[i] > rowMax) rowMax = bys[i];
            }
            if (rowMax - rowMin > Math.Max(2, (int)(h * 0.35))) return false;     // 必须几乎在同一行
            return true;
        }

        /// <summary>
        /// 箭头：竖条左边、纵向居中的那一小块深绿三角（实测是深绿，不是白色高亮）。
        /// 只有「我」有。和绿边的区别：箭头只占中间一段，竖条是通高。
        /// </summary>
        public static bool HasArrow(Px slot, SlotThresholds th)
        {
            // 实测（full1.png）：箭头在槽框 x 5%~10%，竖条在 10%~15%。
            // 所以箭头区取 4.5%~10.5%，并且要求上方同一列没有绿色（竖条会通高）。
            Px arrowZone = slot.Sub(0.045, 0.30, 0.105, 0.70);
            Px above = slot.Sub(0.045, 0.02, 0.105, 0.26);
            return ColorStats.Of(arrowZone).GreenRatio >= th.ArrowGreenMinRatio
                   && ColorStats.Of(above).GreenRatio < th.ArrowGreenMinRatio * 0.5;
        }

        /// <summary>
        /// 判「头像框是什么颜色」。取上边框和左边框两条细带，综合判断。
        /// 白框=活人、灰框=已死、青框=我或当前可战斗者。
        /// </summary>
        public static string ReadFrameTone(Px slot, SlotThresholds th)
        {
            Px top = slot.Sub(0.25, 0.00, 0.80, 0.05);
            Px left = slot.Sub(0.09, 0.15, 0.20, 0.85);
            ColorStats a = ColorStats.Of(top);
            ColorStats b = ColorStats.Of(left);

            double green = Math.Max(a.GreenRatio, b.GreenRatio);
            if (green >= th.GreenEdgeMinRatio) return "Teal";

            double lum = Math.Max(a.MeanLum, b.MeanLum);
            double sat = Math.Min(a.MeanSat, b.MeanSat);
            if (lum >= 170 && sat <= 0.25) return "White";
            if (lum >= 55 && lum <= 165 && sat <= 0.25) return "Gray";
            if (lum < 55) return "Dark";
            return "Unknown";
        }

        /// <summary>
        /// 左边框竖条是否连续存在。返回 0~1 的连续度。
        /// 正常槽位：左侧有一条白/青边框，纵向贯穿 → 接近 1。
        /// 被面板盖住时：那一列是面板内容（文字、图标、纯黑）→ 很低。
        /// </summary>
        public static double FrameScore(Px slot)
        {
            int x0 = (int)(slot.W * 0.10), x1 = Math.Max(x0 + 1, (int)(slot.W * 0.17));
            int y0 = (int)(slot.H * 0.10), y1 = (int)(slot.H * 0.90);
            if (x1 > slot.W) x1 = slot.W;
            int rows = 0, hit = 0;
            for (int y = y0; y < y1; y++)
            {
                rows++;
                for (int x = x0; x < x1; x++)
                {
                    int i = y * slot.W + x;
                    int r = slot.R[i], g = slot.G[i], b = slot.B[i];
                    double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    bool teal = g > r + 12 && g >= b - 6 && g > 55;
                    if (lum > 110 || teal) { hit++; break; }
                }
            }
            return rows == 0 ? 0 : hit / (double)rows;
        }

        /// <summary>
        /// 省略号检测（用于兜底判定）。实测它跨在头像框右下角、框右边缘两侧：
        /// 横向 [-10%, +12%]（以槽宽为基准，0 点在框右边缘），纵向 64%~96%。
        /// </summary>
        public static bool HasEllipsisDots(Px region, SlotThresholds th)
        {
            int w = region.W, h = region.H;
            if (w < 6 || h < 4) return false;
            return HasEllipsisDots(region, th, null);
        }

        public static bool HasEllipsisDots(Px region, SlotThresholds th, SlotReading report)
        {
            int w = region.W, h = region.H;
            if (w < 6 || h < 4) return false;

            bool[] mask = new bool[w * h];
            double maxLum = 0, sum = 0;
            for (int i = 0; i < w * h; i++)
            {
                double lum = 0.299 * region.R[i] + 0.587 * region.G[i] + 0.114 * region.B[i];
                sum += lum;
                if (lum > maxLum) maxLum = lum;
            }
            // 区域背景明暗随地图变化，用「比本区域平均亮一截」做自适应阈值，
            // 否则沙地背景会整片点亮。
            double mean = sum / Math.Max(1, w * h);
            double thr = Math.Max(th.EllipsisDotLum, mean + 55);
            for (int i = 0; i < w * h; i++)
            {
                double lum = 0.299 * region.R[i] + 0.587 * region.G[i] + 0.114 * region.B[i];
                mask[i] = lum >= thr;
            }
            if (report != null) report.EllipsisMaxLum = maxLum;

            // 去掉"整列都亮"的竖线（头像框右边框会落进这个区域），否则竖线会把包围盒撑满
            for (int x = 0; x < w; x++)
            {
                int colCnt = 0;
                for (int y = 0; y < h; y++) if (mask[y * w + x]) colCnt++;
                if (colCnt > h * 0.6)
                    for (int y = 0; y < h; y++) mask[y * w + x] = false;
            }

            // 三个点常连成一片，所以不数"几个点"，而是看整团的形状：
            // 横向跨度明显大于纵向高度、面积适中 → 省略号。
            int cnt = 0, bx0 = w, bx1 = -1, by0 = h, by1 = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!mask[y * w + x]) continue;
                    cnt++;
                    if (x < bx0) bx0 = x;
                    if (x > bx1) bx1 = x;
                    if (y < by0) by0 = y;
                    if (y > by1) by1 = y;
                }
            if (report != null) report.EllipsisDots = cnt;
            if (cnt < 20 || cnt > 400) return false;
            int bw = bx1 - bx0 + 1, bh = by1 - by0 + 1;
            if (bh < 2) return false;
            double aspect = bw / (double)bh;
            if (report != null) { report.EllipsisAspect = aspect; report.EllipsisDots = cnt + (bw << 8); }
            // 不能贴边：贴边说明是背景（地图/沙地）而不是居中的三个点
            int edges = 0;
            if (bx0 <= 0) edges++;
            if (bx1 >= w - 1) edges++;
            if (by0 <= 0) edges++;
            if (by1 >= h - 1) edges++;
            if (edges >= 2) return false;
            if (bw < 6 || bw > 140) return false;

            // 注意：曾试过在这里按「包围盒形状」区分真省略号和场景高光，已撤回。
            // 原因：真省略号的包围盒尺寸并不固定——
            //   本人兜底1 f0126 = 13x13（宽高比 1.00）
            //   本人兜底2 f0099 = 37x13（宽高比 2.85）
            // 两者都是真省略号，形状差异极大；而误触发场景的高光是 13x8（1.63），
            // 落在两者之间，无法用宽高比或实心度把三方分开。
            // 加形状判据后回放 5 个场景错了 2 个（兜底2 不触发、没兜住反而触发），已回滚。
            return true;
        }

        /// <summary>
        /// 判断亮区是不是「省略号」。
        /// 实测包围盒（检测窗口本身约 79x39，随分辨率缩放）：
        ///   真省略号（本人兜底1 f0126/f0130）  = 13x13 / 10x11，宽高比 ≈ 1.0
        ///   合成图（自测用，放大过）           = 28x20，宽高比 1.40
        ///   选人界面的场景高光（实际误触发）   = 13x8，宽高比 1.63
        /// 要点：真省略号三个点排成「近似方阵」，包围盒接近正方形；散落高光偏扁。
        /// 尺寸用「相对检测窗口的比例」判，不写死像素，免受分辨率影响。
        /// </summary>
        static bool LooksLikeThreeDots(bool[] mask, int w, int h, Px region,
                                       int bx0, int bx1, int by0, int by1)
        {
            int spanW = bx1 - bx0 + 1, spanH = by1 - by0 + 1;
            if (Dbg) Console.WriteLine("  [ell] spanW=" + spanW + " spanH=" + spanH
                                       + " ar=" + (spanW / (double)spanH).ToString("0.00")
                                       + " relW=" + (spanW / (double)w).ToString("0.00")
                                       + " relH=" + (spanH / (double)h).ToString("0.00")
                                       + " win=" + w + "x" + h);
            if (spanH < 6 || spanW < 6) return false;
            // 相对尺寸：省略号只占检测窗口的一小块，太大会是整片背景。
            // 实测真机 relW≈0.13~0.16 / relH≈0.28~0.33；合成图（放大过）0.33/0.83。
            // 门槛放到 0.85/0.95，只用来挡「几乎铺满整个窗口」的背景亮区。
            double relW = spanW / (double)w, relH = spanH / (double)h;
            if (relW > 0.85 || relH > 0.95) return false;
            // 包围盒接近正方形（三点排成方阵）；散落高光偏扁。
            // 真机 0.91~1.00，合成图 0.80，误触发的场景高光 1.63。
            double ar = spanW / (double)spanH;
            if (ar < 0.62 || ar > 1.50) return false;
            // 亮块要集中在包围盒内（实心度），避免稀疏高光
            int on = 0;
            for (int y = by0; y <= by1; y++)
                for (int x = bx0; x <= bx1; x++)
                    if (mask[y * w + x]) on++;
            double fill = on / (double)(spanW * spanH);
            if (Dbg) Console.WriteLine("  [ell] fill=" + fill.ToString("0.00"));
            if (fill < 0.30) return false;                     // 太稀疏 = 散落亮点，不是省略号
            return true;
        }

        /// <summary>
        /// 已离开图标（奔跑小人）：中央一个深色圆角方块，里面有白色小人剪影。
        /// 特征：中央是「暗底 + 白色剪影」，而不是白色框线。
        /// </summary>
        public static bool HasRunIcon(Px slot, SlotThresholds th)
        {
            Px c = slot.Sub(0.24, 0.18, 0.76, 0.82);
            int w = c.W, h = c.H;
            if (w < 10 || h < 10) return false;

            // 中央小块的平均亮度应该偏暗（深色底框）
            double sum = 0; int n = 0;
            for (int i = 0; i < w * h; i++)
            {
                sum += 0.299 * c.R[i] + 0.587 * c.G[i] + 0.114 * c.B[i];
                n++;
            }
            double mean = sum / Math.Max(1, n);
            if (mean > 130) return false;      // 底色太亮 → 不像这个图标

            // 暗底里要有一团白色剪影
            int white = 0, dark = 0;
            for (int i = 0; i < w * h; i++)
            {
                int r = c.R[i], g = c.G[i], b = c.B[i];
                double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                if (lum < 60) dark++;
                int mx = Math.Max(r, Math.Max(g, b));
                int mn = Math.Min(r, Math.Min(g, b));
                if (mx >= 150 && (mx - mn) <= 45) white++;
            }
            double frac = white / (double)(w * h);
            if (frac < 0.05 || frac > 0.28) return false;
            // 排除「大片深色」：干员详情面板压住槽位时，中央区几乎全暗（暗占比 0.44~0.67），
            // 会被上面的白剪影条件误判成「已离开」，导致 4 格全 Dead、误放关羽（12-10 21:29）。
            // 真离开图标（奔跑小人浮在灰色头像上）暗占比只有 0.117。
            double darkFrac = dark / (double)(w * h);
            if (darkFrac > th.RunIconMaxDark) return false;
            return true;
        }

        /// <summary>
        /// 「我」的左侧标记：格子外左侧有一根青色竖条（可能带小箭头）。
        /// 传入的是「从格子左侧往外延伸的那一条」，所以青色一定在其右端。
        /// </summary>
        public static bool HasLeftMarker(Px strip, SlotThresholds th)
        {
            int W = strip.W, H = strip.H;
            if (W < 4 || H < 8) return false;
            int y0 = (int)(H * 0.05), y1 = (int)(H * 0.98);

            for (int x = 0; x < W; x++)
            {
                int run = 0, best = 0;
                for (int y = y0; y < y1; y++)
                {
                    int i = y * W + x;
                    int r = strip.R[i], g = strip.G[i], b = strip.B[i];
                    // 实测青色是 (18,138,161)：G 和 B 都远高于 R，B 甚至比 G 略高
                    if (g > r + 40 && b > r + 40 && g > 90) { run++; if (run > best) best = run; }
                    else run = 0;
                }
                if (best >= (y1 - y0) * 0.55) return true;
            }
            return false;
        }

        /// <summary>
        /// 阵亡图标（××眼）：用 NCC 模板匹配。
        /// 模板是「白色圆角框 + 两个× + 一个圆」，在格子中央附近滑窗比对，
        /// 相关性够高才判阵亡——与头像颜色完全无关。
        /// </summary>
        public static bool HasDeathIcon(Px slot, SlotThresholds th)
        {
            double best = MatchTemplateScore(slot, th);
            LastIconFrac = best;
            return best >= th.IconNccMin;
        }

        /// <summary>把图标模板缩放到目标尺寸后，在格子中央区域做归一化互相关。</summary>
        static double MatchTemplateScore(Px slot, SlotThresholds th)
        {
            if (DeathTemplate == null) return 0;

            int W = slot.W, H = slot.H;
            if (W < 30 || H < 30) return 0;

            double best = -1;
            // 图标大小随分辨率变化：在格子宽度的 40%~62% 之间试几种尺寸
            for (int pct = 40; pct <= 62; pct += 6)
            {
                int tw = W * pct / 100, thh = H * pct / 100;
                if (tw < 12 || thh < 12) continue;
                if (tw > W || thh > H) continue;
                double[] tpl = ResizeGray(DeathTemplate, DeathTemplateW, DeathTemplateH, tw, thh);

                // 只在中央区域滑窗（图标固定在中间）
                int mx = (int)(W * 0.12), my = (int)(H * 0.12);
                int step = Math.Max(2, tw / 12);
                for (int y = my; y + thh <= H - my; y += step)
                    for (int x = mx; x + tw <= W - mx; x += step)
                    {
                        double s = Ncc(slot, x, y, tpl, tw, thh);
                        if (s > best) best = s;
                    }
            }
            return best < 0 ? 0 : best;
        }

        /// <summary>归一化互相关（零均值），返回 -1~1。</summary>
        static double Ncc(Px img, int ox, int oy, double[] tpl, int tw, int th)
        {
            int n = tw * th;
            double sumT = 0;
            for (int i = 0; i < n; i++) sumT += tpl[i];
            double meanT = sumT / n;

            double sumI = 0;
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    int i = (oy + y) * img.W + (ox + x);
                    sumI += 0.299 * img.R[i] + 0.587 * img.G[i] + 0.114 * img.B[i];
                }
            double meanI = sumI / n;

            double num = 0, dt = 0, di = 0;
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    int i = (oy + y) * img.W + (ox + x);
                    double v = 0.299 * img.R[i] + 0.587 * img.G[i] + 0.114 * img.B[i];
                    double a = tpl[y * tw + x] - meanT;
                    double b = v - meanI;
                    num += a * b; dt += a * a; di += b * b;
                }
            double den = Math.Sqrt(dt * di);
            return den < 1e-6 ? 0 : num / den;
        }

        /// <summary>最近邻缩放灰度模板。</summary>
        static double[] ResizeGray(double[] src, int sw, int sh, int dw, int dh)
        {
            double[] dst = new double[dw * dh];
            for (int y = 0; y < dh; y++)
                for (int x = 0; x < dw; x++)
                {
                    int sx = x * sw / dw, sy = y * sh / dh;
                    dst[y * dw + x] = src[sy * sw + sx];
                }
            return dst;
        }

        /// <summary>旧实现（保留占位，避免误用）：中央白色圆角框 + ×× + 圆点。</summary>
        static bool HasDeathIconOld(Px slot, SlotThresholds th)
        {
            Px c = slot.Sub(0.22, 0.16, 0.78, 0.84);   // 图标大致所在
            int w = c.W, h = c.H;
            if (w < 10 || h < 10) return false;

            bool[] white = new bool[w * h];
            int cnt = 0;
            for (int i = 0; i < w * h; i++)
            {
                int r = c.R[i], g = c.G[i], b = c.B[i];
                int mx = Math.Max(r, Math.Max(g, b));
                int mn = Math.Min(r, Math.Min(g, b));
                bool nw = mx >= 165 && (mx - mn) <= 40;
                white[i] = nw;
                if (nw) cnt++;
            }
            double frac = cnt / (double)(w * h);
            LastIconFrac = frac;
            if (frac < 0.06 || frac > 0.30) return false;

            // 分成 3×3 宫格，图标必然在四角留有暗角（圆角框），中心有白
            int darkCorners = 0;
            for (int gy = 0; gy < 3; gy++)
                for (int gx = 0; gx < 3; gx++)
                {
                    if (gx == 1 && gy == 1) continue;      // 只看外圈 8 格
                    int x0 = gx * w / 3, x1 = (gx + 1) * w / 3;
                    int y0 = gy * h / 3, y1 = (gy + 1) * h / 3;
                    int n2 = 0, wc = 0;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++) { n2++; if (white[y * w + x]) wc++; }
                    // 外圈每一格都要有白（框线经过），否则不像图标
                    if (n2 > 0 && wc == 0) darkCorners++;
                    if (n2 > 0 && wc > n2 * 0.92) return false;  // 满白 → 白色头像，不是图标
                }
            if (darkCorners > 2) return false;

            // 中心必须有白（那个圆点），且中心不能全白
            int cx0 = w / 3, cx1 = w * 2 / 3, cy0 = h / 3, cy1 = h * 2 / 3;
            int cn = 0, cw = 0;
            for (int y = cy0; y < cy1; y++)
                for (int x = cx0; x < cx1; x++) { cn++; if (white[y * w + x]) cw++; }
            if (cn == 0) return false;
            double cfrac = cw / (double)cn;
            return cfrac >= 0.15 && cfrac <= 0.85;
        }

        /// <summary>中央是否有"白色粗线条图形"（掉线链条 / 奔跑小人 共用判据）。</summary>
        public static bool HasCenterGlyph(Px slot, SlotThresholds th)
        {
            Px center = slot.Sub(0.18, 0.18, 0.82, 0.82);
            int w = center.W, h = center.H;
            if (w < 8 || h < 8) return false;
            int cnt = 0;
            for (int i = 0; i < w * h; i++)
            {
                int r = center.R[i], g = center.G[i], b = center.B[i];
                int mx = Math.Max(r, Math.Max(g, b));
                int mn = Math.Min(r, Math.Min(g, b));
                if (mx >= 150 && (mx - mn) <= 45) cnt++;
            }
            double frac = cnt / (double)(w * h);
            return frac >= th.GlyphMinFrac && frac <= th.GlyphMaxFrac;
        }

        public static SlotReading Read(Px slot, SlotThresholds th)
        {
            SlotReading r = new SlotReading();
            Px inner = slot.Sub(0.06, 0.06, 0.94, 0.94);
            ColorStats s = ColorStats.Of(inner);
            r.Stats = s;

            bool green = HasGreenEdge(slot, th);
            // 箭头在槽框左侧 4.5%~10.5% 的窄带里，纵向位置会随缩放变化（实测有的居中、有的偏上），
            // 所以不高估固定 y，而是把这一列切成 10 段，取最绿的一段。
            double bestMid = 0;
            int bestBand = -1;
            for (int k = 0; k < 10; k++)
            {
                double y0 = 0.08 + k * 0.084;
                Px band = slot.Sub(0.045, y0, 0.105, y0 + 0.084);
                double gr = ColorStats.Of(band).GreenRatio;
                if (gr > bestMid) { bestMid = gr; bestBand = k; }
            }
            Px ab = slot.Sub(0.045, 0.45, 0.105, 0.70);
            r.ArrowMid = bestMid;
            r.ArrowAbove = bestBand >= 0 ? bestBand : 0;   // 借用字段记录命中段，便于调参
            // 箭头必须「局部存在」：某一小段很绿，而且竖条本身不能占满整列。
            // 只有青边没有箭头时，这一列是通高均匀的，10 段里会有很多段都绿。
            int greenBands = 0;
            for (int k = 0; k < 10; k++)
            {
                double y0 = 0.08 + k * 0.084;
                Px band = slot.Sub(0.045, y0, 0.105, y0 + 0.084);
                if (ColorStats.Of(band).GreenRatio >= 0.35) greenBands++;
            }
            bool arrow = green && bestMid >= 0.35 && greenBands <= 5;
            // 已确认：青边只出现在「我」那一格，不存在"带青边的队友"，
            // 所以有青边就判定为「我」，不需要再靠箭头区分。
            r.IsMe = green;
            r.HasEllipsis = HasEllipsis(slot, th);
            r.FrameTone = ReadFrameTone(slot, th);
            r.FrameScore = FrameScore(slot);

            // 遮挡守卫：只有「框线几乎完全消失」才认为被面板盖住。
            // 门槛不能太高——深色头像本来边框就暗，设高了会把正常头像吞成 Unknown。
            //
            // 但要先查死亡图标再拦：团灭后游戏会进「模拟中断」结算界面，
            // 整个画面压暗 + 叠红色遮罩，FrameScore 掉到 0.00（门槛 0.35），
            // 以前在这里直接 return Unknown，图标 NCC 根本没执行，导致漏判团灭。
            // 实测该帧图标 NCC=0.398（正常团灭帧 0.407，活人头像 0.334），
            // 说明压暗和红遮罩都不影响图标匹配，问题只是「没走到」。
            if (r.FrameScore < th.MinFrameScore)
            {
                bool deadInDim = HasDeathIcon(slot, th);
                r.IconFrac = LastIconFrac;
                // 压暗画面用略低的门槛：实测团灭结算帧四个槽的 iconNcc 分别是
                // 0.553 / 0.555 / 0.549 / 0.555，槽3 只差 0.001 就被 0.55 挡住。
                // 这种小数点后三位的差异是压缩噪声，不该决定判定结果。
                // 但不能降太多：活人头像实测只有 0.334，余量仍然充足。
                double dimMin = th.IconNccMin - 0.02;
                if (th.DbgSlot) Console.WriteLine("  [dim] FrameScore=" + r.FrameScore.ToString("0.00")
                                                 + " iconNcc=" + r.IconFrac.ToString("0.000")
                                                 + " 门槛=" + dimMin.ToString("0.00"));
                if (r.IconFrac >= dimMin)
                {
                    r.State = SlotState.Dead;
                    r.Kind = DeathKind.CrossEyes;
                    r.Confidence = 0.75;   // 比正常情况略低：画面压暗，可靠性稍差
                    return r;
                }
                // 同样要查「已离开」图标：真离开图标是灰底上的白色奔跑小人，
                // 中央均值本就偏低（实测 98.2），FrameScore 也常是 0.00（框线被小人盖住），
                // 以前在这里直接判 Unknown，导致「队友离开」从来识别不出来。
                if (HasRunIcon(slot, th))
                {
                    r.State = SlotState.Dead;
                    r.Kind = DeathKind.Left;
                    r.Confidence = 0.70;
                    return r;
                }
                r.State = SlotState.Unknown;
                r.Kind = DeathKind.Unclear;
                r.IsMe = false;
                r.Confidence = 0;
                return r;
            }

            if (green)
            {
                // 绿边 = 可出战的自己人；箭头 = 确实是本人
                r.State = SlotState.Alive;
                r.Confidence = r.IsMe ? 0.95 : 0.85;
                return r;
            }
            if (r.HasEllipsis)
            {
                r.State = SlotState.Alive;
                r.Confidence = 0.80;
                return r;
            }

            // 「返回战场」按钮格：几乎纯白/低饱和的面板，不是头像。
            // 实测按钮格 饱和≈0.006 白比≈0.625；头像格 饱和0.23~0.36 白比0.075~0.28。
            if (s.MeanSat <= 0.05 && s.BrightRatio >= 0.45)
            {
                r.State = SlotState.Unknown;
                r.Kind = DeathKind.Unclear;
                r.Confidence = 0;
                return r;
            }

            // ===== 以下三条全部改用「图标」判断，与头像颜色无关 =====
            // 三种阵亡图标都浮在格子中央，且是接近纯白的粗线条：
            //   ① ×× 眼（阵亡）② 链条+WiFi（掉线）③ 奔跑小人（已离开）

            // ① 阵亡图标：中央有一圈白色圆角方框 + 内部 ×× 和圆点
            bool deadIcon = HasDeathIcon(slot, th);
            r.IconFrac = LastIconFrac;
            if (deadIcon)
            {
                r.State = SlotState.Dead; r.Kind = DeathKind.CrossEyes;
                r.Confidence = 0.80;
                return r;
            }

            // ② 掉线图标：中央白色链条+信号弧，但格子底色发暗
            if (s.MeanLum <= 45 && HasCenterGlyph(slot, th))
            {
                r.State = SlotState.Dead; r.Kind = DeathKind.Offline;
                r.Confidence = 0.75;
                return r;
            }

            // ③ 已离开图标：中央奔跑小人
            if (HasRunIcon(slot, th))
            {
                r.State = SlotState.Dead; r.Kind = DeathKind.Left;
                r.Confidence = 0.70;
                return r;
            }

            // 其余一律按存活处理：框在、头像在，就先当人活着。
            // 宁可漏判死亡，也不要把正常头像误判成死——误判会导致音乐乱响。
            r.State = SlotState.Alive;
            r.Confidence = 0.60;
            return r;
        }
    }

    // ---------------- 回合数字变化检测 ----------------

    public class RoundWatcher
    {
        readonly int _gw = 24, _gh = 10;
        byte[] _last;
        byte[] _candidate;
        long _candidateSince;
        public bool Initialized { get; private set; }
        /// <summary>单个格子亮度差超过它才算「变了」。</summary>
        public int CellDelta = 30;
        /// <summary>至少这么多格子变了才算「数字变了」。</summary>
        public int MinChangedCells = 3;
        public int StableMs = 350;

        public byte[] Signature(Px roi)
        {
            byte[] sig = new byte[_gw * _gh];
            // 空 ROI（越界被裁掉的情况）直接返回全 0，避免下面的 x0/x1 算出下标去读空数组
            if (roi == null || roi.W <= 0 || roi.H <= 0 || roi.R == null || roi.R.Length == 0)
                return sig;
            for (int gy = 0; gy < _gh; gy++)
                for (int gx = 0; gx < _gw; gx++)
                {
                    int x0 = gx * roi.W / _gw, x1 = Math.Max(x0 + 1, (gx + 1) * roi.W / _gw);
                    int y0 = gy * roi.H / _gh, y1 = Math.Max(y0 + 1, (gy + 1) * roi.H / _gh);
                    long sum = 0; int n = 0;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            int i = y * roi.W + x;
                            sum += (int)(0.299 * roi.R[i] + 0.587 * roi.G[i] + 0.114 * roi.B[i]);
                            n++;
                        }
                    sig[gy * _gw + gx] = (byte)(n == 0 ? 0 : sum / n);
                }
            return sig;
        }

        int Diff(byte[] a, byte[] b)
        {
            int n = 0;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(a[i] - b[i]) > CellDelta) n++;
            return n;
        }

        /// <summary>返回 true 表示「回合数字变了且已稳定」。</summary>
        public bool Feed(byte[] sig, long nowMs)
        {
            if (!Initialized)
            {
                _last = sig; Initialized = true; return false;
            }
            if (Diff(sig, _last) < MinChangedCells)
            {
                _candidate = null; _candidateSince = 0;
                return false;
            }
            if (_candidate == null || Diff(sig, _candidate) >= MinChangedCells)
            {
                _candidate = sig; _candidateSince = nowMs;
                return false;
            }
            if (nowMs - _candidateSince < StableMs) return false;

            _last = _candidate;
            _candidate = null; _candidateSince = 0;
            return true;
        }
    }
}
