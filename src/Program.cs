// Program.cs —— 入口。无参数=托盘常驻；带参数=命令行工具。
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AkRain
{
    internal static class Program
    {
        static AppConfig _cfg;
        static string _baseDir;
        static Mutex _single;

        [STAThread]
        static int Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }

            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            Log.Init(_baseDir);

            try
            {
                _cfg = AppConfig.Load(Path.Combine(_baseDir, "config.json"));
            }
            catch (Exception ex)
            {
                Log.Error("config load", ex);
                _cfg = AppConfig.CreateDefault();
            }

            bool cli = args.Length > 0;
            if (cli) AttachConsole();
            Capturer.AllowBackgroundPrintWindow = _cfg.AllowBackgroundPrintWindow;

            string mode = cli ? args[0].ToLowerInvariant() : "";

            try
            {
                if (mode == "--help" || mode == "-h") { Help(); return 0; }
                if (mode == "--selftest") return SelfTest.Run();
                if (mode == "--windows") return ListWindows();
                if (mode == "--probe") return Probe();
                if (mode == "--image") return AnalyzeImage(args);
                if (mode == "--profile") return Profile(args);
                if (mode == "--diag") return Diag(args);
                if (mode == "--capture") return CaptureToFile(args);
                if (mode == "--soak") return Soak(args);
                if (mode == "--record") return Record(args);
                if (mode == "--replay") return Replay(args);
                if (mode == "--snap") return Snap(args);
                if (mode == "--quit") return SendQuit();
                if (mode == "--play") return SendPlay(args);
                if (mode == "--playtest") return PlayTest(args);
                if (mode == "--run") return RunConsoleMonitor();

                // 无参数（或未知参数）：托盘常驻
                if (cli) Console.WriteLine("未知参数 " + mode + "，改用托盘模式。--help 看用法。");
                return RunTray();
            }
            catch (Exception ex)
            {
                Log.Error("main", ex);
                if (cli) Console.WriteLine("出错：" + ex.Message + "（详见 ak-rain.log）");
                return 1;
            }
        }

        /// <summary>winexe 没有控制台：从命令行启动时挂到父进程的控制台上，输出才看得见。</summary>
        static void AttachConsole()
        {
            try
            {
                if (!Native.AttachConsole(-1)) Native.AllocConsole();
                StreamWriter sw = new StreamWriter(Console.OpenStandardOutput(), System.Text.Encoding.UTF8);
                sw.AutoFlush = true;
                Console.SetOut(sw);
            }
            catch { }
        }

        static void Help()
        {
            Console.WriteLine("ak-rain —— 明日方舟「雨爱」外部视觉工具");
            Console.WriteLine("  双击 ak-rain.exe         托盘常驻（无控制台窗口），右键托盘图标退出");
            Console.WriteLine("  ak-rain --run            命令行监看（会占住这个终端）");
            Console.WriteLine("  ak-rain --selftest       离线自测，不需要游戏");
            Console.WriteLine("  ak-rain --windows        列出可抓取的窗口");
            Console.WriteLine("  ak-rain --probe          三种抓帧方式逐个试");
            Console.WriteLine("  ak-rain --diag [png]     抓一帧并打印每格特征值");
            Console.WriteLine("  ak-rain --image f        用已有截图跑识别（png/jpg/webp）");
            Console.WriteLine("  ak-rain --image f --dump 顺便裁出 4 格核对 ROI");
            Console.WriteLine("  ak-rain --profile N f    打印第 N 格的分带颜色分布");
            Console.WriteLine("  ak-rain --capture f      抓一帧存 PNG");
            Console.WriteLine("日志：ak-rain.log");
        }

        static int RunTray()
        {
            bool created;
            _single = new Mutex(true, "Local\\ak-rain-single-instance", out created);
            if (!created)
            {
                MessageBox.Show("ak-rain 已经在运行了。\n\n看屏幕右下角的托盘区（可能要展开 ^ 箭头），\n右键图标可以看状态或退出。",
                    "ak-rain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 全局兜底：以前任何后台线程抛未捕获异常都会让程序静默消失、日志里一个字都不留。
            // 现在至少把堆栈写进 ak-rain.log，便于定位。
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                Log.Error("UI线程未捕获异常", e.Exception);
            };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log.Error("未捕获异常（可能是后台线程）", e.ExceptionObject as Exception
                          ?? new Exception(Convert.ToString(e.ExceptionObject)));
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += delegate(object s, System.Threading.Tasks.UnobservedTaskExceptionEventArgs e)
            {
                Log.Error("未观察的任务异常", e.Exception);
                e.SetObserved();
            };

            Application.Run(new MainForm(_cfg, _baseDir));
            return 0;
        }

        /// <summary>通知正在运行的实例放一段音乐（试听），不经过条件机。</summary>
        static int SendPlay(string[] args)
        {
            string which = args.Length > 1 ? args[1].ToLowerInvariant() : "rain";
            string name = which == "stop" ? "Local\\ak-rain-play-stop"
                        : (which.StartsWith("g") ? "Local\\ak-rain-play-guanyu" : "Local\\ak-rain-play-rain");
            try
            {
                EventWaitHandle ev = EventWaitHandle.OpenExisting(name);
                ev.Set();
                Console.WriteLine("已通知正在运行的实例播放：" + which);
                return 0;
            }
            catch
            {
                Console.WriteLine("没有在运行的实例（或版本太旧没有这条通道）。请先双击 ak-rain.exe 打开窗口。");
                return 2;
            }
        }

        /// <summary>通知正在运行的实例优雅退出（托盘/窗口都关掉，音频释放）。</summary>
        static int SendQuit()
        {
            try
            {
                EventWaitHandle ev = EventWaitHandle.OpenExisting("Local\\ak-rain-quit");
                ev.Set();
                Console.WriteLine("已通知正在运行的 ak-rain 退出。");
                return 0;
            }
            catch
            {
                Console.WriteLine("没有正在运行的实例。");
                return 2;
            }
        }

        static int RunConsoleMonitor()
        {
            Monitor mon = new Monitor(_cfg, _baseDir);
            bool running = true;
            Console.CancelKeyPress += delegate(object s, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                running = false;
            };
            mon.Start();
            while (running)
            {
                Thread.Sleep(800);
                Console.WriteLine(mon.StatusText);
            }
            mon.Stop();
            Console.WriteLine("已退出");
            return 0;
        }

        static int ListWindows()
        {
            System.Collections.Generic.List<WindowInfo> all = WindowFinder.EnumAll();
            Console.WriteLine("可见窗口 " + all.Count + " 个（按面积从大到小）：");
            all.Sort(delegate(WindowInfo a, WindowInfo b)
            {
                return ((long)b.Width * b.Height).CompareTo((long)a.Width * a.Height);
            });
            for (int i = 0; i < all.Count; i++) Console.WriteLine("  " + all[i]);
            Console.WriteLine();
            Console.WriteLine("把 config.json 里的 WindowTitle 改成上面标题的一部分即可。");
            return 0;
        }

        static WindowInfo FindTarget()
        {
            WindowInfo w = WindowFinder.Find(_cfg.WindowTitle);
            return w != null ? w : WindowFinder.Find("");
        }

        static int Probe()
        {
            WindowInfo w = FindTarget();
            if (w == null) { Console.WriteLine("没找到窗口"); return 2; }
            Console.WriteLine("目标：" + w.Title + "  " + w.Width + "x" + w.Height);
            Console.WriteLine("前台就是它？" + (Capturer.Foreground == w.Hwnd));
            CaptureMethod[] all = new CaptureMethod[]
            {
                CaptureMethod.PrintWindowFull, CaptureMethod.BitBltWindow, CaptureMethod.ScreenCrop
            };
            int usable = 0;
            for (int i = 0; i < all.Length; i++)
            {
                bool black;
                Bitmap bmp = Capturer.GrabSingle(w.Hwnd, all[i], out black);
                double lum = Capturer.MeanLum(bmp);
                Console.WriteLine(string.Format("  {0,-16} 全黑={1,-5} 平均亮度={2,6:0.0}  尺寸={3}",
                    all[i], black, lum, bmp == null ? "null" : bmp.Width + "x" + bmp.Height));
                if (bmp != null) { bmp.Dispose(); if (!black) usable++; }
            }
            return usable > 0 ? 0 : 3;
        }

        /// <summary>把任意格式（含 webp）读成 System.Drawing.Bitmap：GDI+ 不认的走 WIC 再转。</summary>
        static Bitmap LoadAnyImage(string path)
        {
            try { return new Bitmap(path); }
            catch
            {
                System.Windows.Media.Imaging.BitmapDecoder dec =
                    System.Windows.Media.Imaging.BitmapDecoder.Create(
                        new Uri(Path.GetFullPath(path)),
                        System.Windows.Media.Imaging.BitmapCreateOptions.None,
                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                System.Windows.Media.Imaging.BitmapSource src = dec.Frames[0];
                System.Windows.Media.Imaging.FormatConvertedBitmap conv =
                    new System.Windows.Media.Imaging.FormatConvertedBitmap(
                        src, System.Windows.Media.PixelFormats.Bgr32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight;
                Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { conv.CopyPixels(new System.Windows.Int32Rect(0, 0, w, h), bd.Scan0, bd.Stride * h, bd.Stride); }
                finally { bmp.UnlockBits(bd); }
                return bmp;
            }
        }

        static int AnalyzeImage(string[] args)
        {
            if (args.Length < 2) { Console.WriteLine("用法：ak-rain --image <图片路径> [--geom offX offY fullW fullH]"); return 1; }
            if (!File.Exists(args[1])) { Console.WriteLine("文件不存在：" + args[1]); return 1; }
            Bitmap bmp;
            try { bmp = LoadAnyImage(args[1]); }
            catch (Exception ex) { Console.WriteLine("读图失败：" + ex.Message); return 1; }

            // 触发快照存的是「ROI 并集」那一块，不是整窗。要复现实机判定，
            // 必须知道它在整窗里的位置和整窗尺寸，否则 ROI 会全部错位。
            // 优先级：命令行 --geom > 从 captures/triggers.jsonl 里按文件名自动找 > 当作整窗
            int offX = 0, offY = 0, fullW = bmp.Width, fullH = bmp.Height;
            bool hasGeom = false;
            int gi = Array.IndexOf(args, "--geom");
            if (gi > 0 && args.Length >= gi + 5)
            {
                offX = int.Parse(args[gi + 1]); offY = int.Parse(args[gi + 2]);
                fullW = int.Parse(args[gi + 3]); fullH = int.Parse(args[gi + 4]);
                hasGeom = true;
            }
            else
            {
                if (TryLoadGeomFromTriggers(Path.GetFileName(args[1]), ref offX, ref offY, ref fullW, ref fullH))
                    hasGeom = true;
            }

            Console.WriteLine("图片：" + args[1] + "  " + bmp.Width + "x" + bmp.Height);
            if (hasGeom && (offX != 0 || offY != 0 || fullW != bmp.Width || fullH != bmp.Height))
                Console.WriteLine("几何：offset=(" + offX + "," + offY + ") 整窗=" + fullW + "x" + fullH
                                  + "  ← 按 ROI 并集还原，与实机一致");
            if (Array.IndexOf(args, "--dump") > 0)
            {
                for (int i = 0; i < _cfg.SlotBoxes.Count; i++)
                {
                    Rectangle r = _cfg.SlotBoxes[i].ToRect(bmp.Width, bmp.Height);
                    using (Bitmap crop = bmp.Clone(r, PixelFormat.Format32bppArgb))
                        crop.Save("slot" + (i + 1) + ".png", ImageFormat.Png);
                    Console.WriteLine("  裁出 slot" + (i + 1) + ".png  " + r);
                }
                Rectangle rr = _cfg.RoundRoi.ToRect(bmp.Width, bmp.Height);
                using (Bitmap crop = bmp.Clone(rr, PixelFormat.Format32bppArgb))
                    crop.Save("round.png", ImageFormat.Png);
                Console.WriteLine("  裁出 round.png  " + rr);
            }
            DumpHud(bmp, offX, offY, fullW, fullH);
            bmp.Dispose();
            return 0;
        }

        /// <summary>从 captures/triggers.jsonl 里按图片文件名找回当时的几何信息。</summary>
        static bool TryLoadGeomFromTriggers(string fileName, ref int offX, ref int offY, ref int fullW, ref int fullH)
        {
            try
            {
                string[] dirs = new string[] {
                    Path.Combine(_baseDir, "captures"),
                    Path.Combine(Directory.GetCurrentDirectory(), "captures")
                };
                for (int d = 0; d < dirs.Length; d++)
                {
                    string jl = Path.Combine(dirs[d], "triggers.jsonl");
                    if (!File.Exists(jl)) continue;
                    string[] lines = File.ReadAllLines(jl);
                    for (int i = lines.Length - 1; i >= 0; i--)   // 从新往旧找
                    {
                        string line = lines[i];
                        if (line.IndexOf(fileName, StringComparison.Ordinal) < 0) continue;
                        int g = line.IndexOf("\"geom\":");
                        if (g < 0) continue;
                        offX = ReadIntField(line, "\"offX\":", offX);
                        offY = ReadIntField(line, "\"offY\":", offY);
                        fullW = ReadIntField(line, "\"fullW\":", fullW);
                        fullH = ReadIntField(line, "\"fullH\":", fullH);
                        Console.WriteLine("（几何信息来自 " + jl + "）");
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        static int ReadIntField(string s, string key, int dflt)
        {
            int i = s.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return dflt;
            i += key.Length;
            int j = i;
            while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '-')) j++;
            int v;
            return int.TryParse(s.Substring(i, j - i), out v) ? v : dflt;
        }

        static int Profile(string[] args)
        {
            if (args.Length < 3) { Console.WriteLine("用法：ak-rain --profile <槽号 1-4> <图片>"); return 1; }
            int idx = int.Parse(args[1]) - 1;
            Bitmap bmp = LoadAnyImage(args[2]);
            Rectangle r = _cfg.SlotBoxes[idx].ToRect(bmp.Width, bmp.Height);
            Px px = Px.FromBitmap(bmp, r);
            Console.WriteLine("槽" + (idx + 1) + " " + r);
            Console.WriteLine("横向 5% 分带：");
            for (int b = 0; b < 20; b++)
            {
                Px band = px.Sub(b / 20.0, 0.0, (b + 1) / 20.0, 1.0);
                ColorStats s = ColorStats.Of(band);
                Console.WriteLine(string.Format("  x {0,4:0}%-{1,4:0}%  R={2,5:0.0} G={3,5:0.0} B={4,5:0.0} lum={5,5:0.0} sat={6:0.00} green={7:0.00}",
                    b * 5, (b + 1) * 5, s.MeanR, s.MeanG, s.MeanB, s.MeanLum, s.MeanSat, s.GreenRatio));
            }
            Console.WriteLine("纵向 5% 分带：");
            for (int b = 0; b < 20; b++)
            {
                Px band = px.Sub(0.0, b / 20.0, 1.0, (b + 1) / 20.0);
                ColorStats s = ColorStats.Of(band);
                Console.WriteLine(string.Format("  y {0,4:0}%-{1,4:0}%  lum={2,5:0.0} sat={3:0.00} bright={4:0.00}",
                    b * 5, (b + 1) * 5, s.MeanLum, s.MeanSat, s.BrightRatio));
            }
            bmp.Dispose();
            return 0;
        }

        static void DumpHud(Bitmap frame)
        {
            DumpHud(frame, 0, 0, frame.Width, frame.Height);
        }

        static void DumpHud(Bitmap frame, int offX, int offY, int fullW, int fullH)
        {
            HudAnalyzer an = new HudAnalyzer(_cfg);
            HudReading hr;
            if (offX == 0 && offY == 0 && fullW == frame.Width && fullH == frame.Height)
            {
                hr = an.Analyze(frame, 0);
            }
            else
            {
                // 区域截图：告诉分析器这块图在整窗里的位置，ROI 才能正确换算
                FrameView fv = new FrameView();
                fv.Bmp = frame; fv.OffX = offX; fv.OffY = offY;
                fv.FullW = fullW; fv.FullH = fullH;
                hr = an.Analyze(fv, 0);
            }
            for (int i = 0; i < hr.Slots.Length; i++)
            {
                SlotReading s = hr.Slots[i];
                Console.WriteLine(string.Format("槽{0}: state={1} kind={2} me={3} 省略号={4}({5}点/亮{6:0}) 框={7} 框线={8:0.00} conf={9:0.00} 白占={10:0.000}",
                    i + 1, s.State, s.Kind, s.IsMe, s.HasEllipsis, s.EllipsisDots, s.EllipsisMaxLum, s.FrameTone, s.FrameScore, s.Confidence, s.IconFrac));
                if (s.Stats != null)
                    Console.WriteLine(string.Format(
                        "      lum={0:0.0} sat={1:0.00} green={2:0.00} bright={3:0.00} dark={4:0.00} olive={5:0.00} gray={6:0.00}",
                        s.Stats.MeanLum, s.Stats.MeanSat, s.Stats.GreenRatio,
                        s.Stats.BrightRatio, s.Stats.DarkRatio, s.Stats.OliveRatio, s.Stats.GrayRatio));
            }
            Console.WriteLine("InBattle=" + hr.InBattle + " MyIndex=" + hr.MyIndex
                              + " 联防NCC=" + hr.CoopNcc.ToString("0.000")
                              + (hr.CoopSeen ? "（联防阶段）" : "")
                              + " 自己=" + hr.SelfLabelBright.ToString("0.000")
                              + " 箭头=" + hr.ArrowBright.ToString("0.000")
                              + (hr.SoloView ? "（单人视角）" : "")
                              + " 部署NCC=" + hr.DeployNcc.ToString("0.000")
                              + (hr.IsDeployScreen ? "（部署界面）" : "")
                              + " 暖色=" + hr.PhaseWarm.ToString("0.000")
                              + (hr.InBattlePhase ? "（P1战斗）" : "（P2休息）"));
        }

        static int PlayTest(string[] args)
        {
            if (args.Length > 1 && args[1].ToLowerInvariant() == "both") return PlayTestBoth();
            if (args.Length > 1 && args[1].ToLowerInvariant() == "engine") return PlayTestEngine();
            bool rain = !(args.Length > 1 && args[1].ToLowerInvariant().StartsWith("g"));
            string rel = rain ? _cfg.Audio.Rain : _cfg.Audio.Guanyu;
            string path = System.IO.Path.IsPathRooted(rel) ? rel : System.IO.Path.Combine(_baseDir, rel);
            Console.WriteLine("文件：" + path + " 存在=" + System.IO.File.Exists(path));
            if (!System.IO.File.Exists(path)) return 4;

            string alias = "aktest";
            Console.WriteLine("open -> [" + Mci.TryOpen(alias, path) + "]");
            int len = Mci.LengthMs(alias);
            Console.WriteLine("length -> " + len + "ms");
            Console.WriteLine("play -> [" + Mci.Send("play " + alias) + "]");
            Console.WriteLine("setaudio volume -> [" + Mci.Send("setaudio " + alias + " volume to 500") + "]");
            Thread.Sleep(900);
            string mode = Mci.Send("status " + alias + " mode");
            Console.WriteLine("mode -> [" + mode + "]");
            string pos = Mci.Send("status " + alias + " position");
            Console.WriteLine("position -> [" + pos + "]");
            Mci.Close(alias);
            bool ok = mode.IndexOf("playing", StringComparison.OrdinalIgnoreCase) >= 0;
            Console.WriteLine(ok ? "结论：能播放" : "结论：播不出来");
            return ok ? 0 : 4;
        }

        /// <summary>
        /// 长时间稳定性测试：拿一张静态图当输入，按配置帧率连续跑 N 秒，
        /// 观察托管堆有没有涨、GC 有没有失控、单帧耗时是否漂移。
        /// 抓帧那一段测不到（需要游戏在前台），但识别+状态机+分配的部分能测死。
        /// </summary>
        /// <summary>
        /// 录素材：打一局，把「左栏 + 回合区」在状态变化时（以及每 N 秒的心跳）存成 PNG，
        /// 同时把每格的识别特征值写进 JSONL。之后离线就能标定，不用再开游戏。
        /// 用法：ak-rain --record [输出目录] [心跳间隔秒]
        /// </summary>
        /// <summary>
        /// 单次抓拍：把「左栏 + 回合区」存一张 PNG，并把识别特征值写进 captures/readings.jsonl。
        /// 比赛中遇到关键状态时敲一下就行，不用另开长时间的录制。
        /// 用法：ak-rain --snap [标签]
        /// </summary>
        /// <summary>
        /// 把目录里的截图按文件名顺序喂给「识别 + 条件机」，打印事件。
        /// 用来回放录像抽出来的帧，验证整段逻辑（不需要开游戏）。
        /// 用法：ak-rain --replay 目录 [每帧毫秒数]
        /// </summary>
        static int Replay(string[] args)
        {
            if (args.Length < 2) { Console.WriteLine("用法：ak-rain --replay <目录> [每帧毫秒数]"); return 1; }
            string dir = args[1];
            long step = args.Length > 2 ? long.Parse(args[2]) : 100;
            int repeat = args.Length > 3 ? int.Parse(args[3]) : 5;   // 每帧重复喂几次（跨过去抖）
            if (repeat < 1) repeat = 1;
            string[] files = System.IO.Directory.GetFiles(dir);
            Array.Sort(files, StringComparer.Ordinal);
            if (files.Length == 0) { Console.WriteLine("目录里没有图片"); return 1; }

            HudAnalyzer an = new HudAnalyzer(_cfg);
            ConditionEngine eng = new ConditionEngine(_cfg);
            long t = 0;
            long sub = Math.Max(50, step / repeat);
            Console.WriteLine("回放 " + files.Length + " 帧，间隔 " + step + "ms（每帧喂 " + repeat + " 次）");
            for (int i = 0; i < files.Length; i++)
            {
                Bitmap bmp;
                try { bmp = LoadAnyImage(files[i]); } catch { continue; }
                HudReading hr = an.Analyze(bmp, t += sub);
                EngineEvents ev = null;
                for (int k = 0; k < repeat; k++)
                {
                    ev = eng.Update(hr, t);
                    if (ev.Any) break;
                    t += sub;
                }
                if (ev.Any)
                    Console.WriteLine(string.Format("  [{0,7}ms] {1,-12} {2}  原因={3}",
                        t, System.IO.Path.GetFileName(files[i]), ev, eng.LastReason));
                bmp.Dispose();
            }
            Console.WriteLine("回放结束，最终曲目=" + eng.Mode);
            return 0;
        }

        static int Snap(string[] args)
        {
            string label = args.Length > 1 ? args[1] : "snap";
            string dir = System.IO.Path.Combine(_baseDir, "captures");
            System.IO.Directory.CreateDirectory(dir);

            WindowInfo w = WindowFinder.Find(_cfg.WindowTitle);
            if (w == null) w = WindowFinder.Find("");
            if (w == null) { Console.WriteLine("没找到窗口"); return 2; }

            Native.RECT wr = Native.ClientScreenRect(w.Hwnd);
            System.Drawing.Rectangle union = System.Drawing.Rectangle.Empty;
            for (int i = 0; i < _cfg.SlotBoxes.Count; i++)
                union = System.Drawing.Rectangle.Union(union, _cfg.SlotBoxes[i].ToRect(wr.Width, wr.Height));
            union = System.Drawing.Rectangle.Union(union, _cfg.RoundRoi.ToRect(wr.Width, wr.Height));

            string why;
            Bitmap buffer = null;
            CaptureResult cr = Capturer.GrabRegionInto(w.Hwnd, union, null, ref buffer, out why);
            if (cr == null) { Console.WriteLine("抓帧失败：" + why); return 3; }

            FrameView fv = new FrameView();
            fv.Bmp = cr.Frame; fv.OffX = union.X; fv.OffY = union.Y;
            fv.FullW = wr.Width; fv.FullH = wr.Height;
            HudReading hr = new HudAnalyzer(_cfg).Analyze(fv, 0);

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            string safe = label.Replace(" ", "_");
            string png = System.IO.Path.Combine(dir, "snap_" + safe + "_" + stamp + ".png");
            using (Bitmap copy = new Bitmap(cr.Frame)) copy.Save(png, ImageFormat.Png);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "readings.jsonl"),
                DescribeJson(safe + "_" + stamp, true, hr) + "\n", System.Text.Encoding.UTF8);

            Console.WriteLine("已保存 " + png);
            for (int i = 0; i < hr.Slots.Length; i++)
            {
                SlotReading s = hr.Slots[i];
                Console.WriteLine(string.Format("  槽{0}: {1} {2} me={3} ell={4}", i + 1, s.State, s.Kind, s.IsMe, s.HasEllipsis));
            }
            Console.WriteLine("  MyIndex=" + hr.MyIndex + " InBattle=" + hr.InBattle);
            if (!cr.Reusable) cr.Frame.Dispose();
            if (buffer != null) buffer.Dispose();
            return 0;
        }

        static int Record(string[] args)
        {
            string dir = args.Length > 1 ? args[1] : System.IO.Path.Combine(_baseDir, "captures");
            int heartbeat = args.Length > 2 ? int.Parse(args[2]) : 15;
            System.IO.Directory.CreateDirectory(dir);
            string jsonl = System.IO.Path.Combine(dir, "readings.jsonl");

            Console.WriteLine("录素材到 " + dir);
            Console.WriteLine("状态一变就存，另外每 " + heartbeat + " 秒补一张心跳图。Ctrl+C 结束。");

            WindowInfo target = WindowFinder.Find(_cfg.WindowTitle);
            if (target == null) target = WindowFinder.Find("");
            if (target == null) { Console.WriteLine("没找到窗口"); return 2; }

            HudAnalyzer an = new HudAnalyzer(_cfg);
            System.Drawing.Bitmap buffer = null;
            bool running = true;
            Console.CancelKeyPress += delegate(object s, ConsoleCancelEventArgs e) { e.Cancel = true; running = false; };

            string lastSig = "";
            long lastSave = 0, saved = 0, skipped = 0;
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            int frameMs = Math.Max(50, 1000 / Math.Max(1, _cfg.Fps));

            while (running)
            {
                Native.RECT wr = Native.ClientScreenRect(target.Hwnd);
                System.Drawing.Rectangle union = System.Drawing.Rectangle.Empty;
                for (int i = 0; i < _cfg.SlotBoxes.Count; i++)
                    union = System.Drawing.Rectangle.Union(union, _cfg.SlotBoxes[i].ToRect(wr.Width, wr.Height));
                union = System.Drawing.Rectangle.Union(union, _cfg.RoundRoi.ToRect(wr.Width, wr.Height));

                System.Collections.Generic.List<System.Drawing.Rectangle> parts =
                    new System.Collections.Generic.List<System.Drawing.Rectangle>();
                for (int i = 0; i < _cfg.SlotBoxes.Count; i++) parts.Add(_cfg.SlotBoxes[i].ToRect(wr.Width, wr.Height));
                parts.Add(_cfg.RoundRoi.ToRect(wr.Width, wr.Height));

                string why;
                CaptureResult cr = Capturer.GrabRegionInto(target.Hwnd, union, parts.ToArray(), ref buffer, out why);
                if (cr == null)
                {
                    skipped++;
                    if (skipped % 40 == 1) Console.WriteLine("跳过：" + why);
                    Thread.Sleep(300);
                    continue;
                }

                FrameView fv = new FrameView();
                fv.Bmp = cr.Frame; fv.OffX = union.X; fv.OffY = union.Y;
                fv.FullW = wr.Width; fv.FullH = wr.Height;

                HudReading hr = an.Analyze(fv, clock.ElapsedMilliseconds);

                string sig = "";
                for (int i = 0; i < hr.Slots.Length; i++)
                    sig += hr.Slots[i].State + "/" + hr.Slots[i].Kind + "/" + (hr.Slots[i].IsMe ? "M" : "") + ";";

                bool changed = sig != lastSig;
                bool heartbeatDue = clock.ElapsedMilliseconds - lastSave >= heartbeat * 1000;
                if (changed || heartbeatDue)
                {
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                    string png = System.IO.Path.Combine(dir, (changed ? "chg_" : "hb_") + stamp + ".png");
                    try
                    {
                        if (!cr.Reusable) cr.Frame.Save(png, ImageFormat.Png);
                        else
                        {
                            using (Bitmap copy = new Bitmap(cr.Frame)) copy.Save(png, ImageFormat.Png);
                        }
                        System.IO.File.AppendAllText(jsonl, DescribeJson(stamp, changed, hr) + "\n", System.Text.Encoding.UTF8);
                        saved++;
                        Console.WriteLine((changed ? "状态变化 " : "心跳 ") + stamp + "  " + sig);
                    }
                    catch (Exception ex) { Console.WriteLine("存盘失败：" + ex.Message); }

                    if (changed) lastSig = sig;
                    lastSave = clock.ElapsedMilliseconds;
                }
                if (!cr.Reusable) cr.Frame.Dispose();
                Thread.Sleep(frameMs);
            }
            if (buffer != null) buffer.Dispose();
            Console.WriteLine("结束：存了 " + saved + " 张，跳过 " + skipped + " 帧。素材在 " + dir);
            return 0;
        }

        static string DescribeJson(string stamp, bool changed, HudReading hr)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("{\"stamp\":\"").Append(stamp).Append("\",\"changed\":").Append(changed ? "true" : "false");
            sb.Append(",\"my\":").Append(hr.MyIndex).Append(",\"slots\":[");
            for (int i = 0; i < hr.Slots.Length; i++)
            {
                SlotReading s = hr.Slots[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"state\":\"").Append(s.State).Append("\",\"kind\":\"").Append(s.Kind).Append("\"");
                sb.Append(",\"me\":").Append(s.IsMe ? "true" : "false");
                sb.Append(",\"ell\":").Append(s.HasEllipsis ? "true" : "false");
                sb.Append(",\"frame\":\"").Append(s.FrameTone).Append("\"");
                sb.Append(",\"conf\":").Append(s.Confidence.ToString("0.00"));
                if (s.Stats != null)
                {
                    sb.Append(",\"lum\":").Append(s.Stats.MeanLum.ToString("0.0"));
                    sb.Append(",\"sat\":").Append(s.Stats.MeanSat.ToString("0.00"));
                    sb.Append(",\"green\":").Append(s.Stats.GreenRatio.ToString("0.00"));
                    sb.Append(",\"bright\":").Append(s.Stats.BrightRatio.ToString("0.00"));
                    sb.Append(",\"olive\":").Append(s.Stats.OliveRatio.ToString("0.00"));
                    sb.Append(",\"gray\":").Append(s.Stats.GrayRatio.ToString("0.00"));
                }
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        static int Soak(string[] args)
        {
            int seconds = args.Length > 1 ? int.Parse(args[1]) : 60;
            string img = args.Length > 2 ? args[2] : System.IO.Path.Combine(_baseDir, "samples/round2.webp");
            Bitmap bmp;
            try { bmp = LoadAnyImage(img); }
            catch (Exception ex) { Console.WriteLine("读图失败：" + ex.Message); return 1; }

            FrameView fv = new FrameView();
            fv.Bmp = bmp; fv.OffX = 0; fv.OffY = 0;
            fv.FullW = bmp.Width; fv.FullH = bmp.Height;

            HudAnalyzer an = new HudAnalyzer(_cfg);
            ConditionEngine eng = new ConditionEngine(_cfg);
            int frameMs = Math.Max(16, 1000 / Math.Max(1, _cfg.Fps));

            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long heap0 = GC.GetTotalMemory(true);
            int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);

            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            long frames = 0, sumMs = 0, maxMs = 0;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                long t = clock.ElapsedMilliseconds;
                HudReading hr = an.Analyze(fv, t);
                eng.Update(hr, t);
                long spent = clock.ElapsedMilliseconds - t;
                sumMs += spent;
                if (spent > maxMs) maxMs = spent;
                frames++;
                int sleep = (int)(frameMs - spent);
                if (sleep > 0) Thread.Sleep(sleep);
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long heap1 = GC.GetTotalMemory(true);

            Console.WriteLine(string.Format(
                "跑 {0}s：{1} 帧，平均 {2:0.0}ms/帧（峰 {3}ms），实际 {4:0.0} fps",
                seconds, frames, sumMs / (double)Math.Max(1, frames), maxMs,
                frames / clock.Elapsed.TotalSeconds));
            Console.WriteLine(string.Format(
                "托管堆 {0:0.0}MB → {1:0.0}MB（增长 {2:+0.0;-0.0;0}MB）  GC0 {3} 次  GC2 {4} 次",
                heap0 / 1048576.0, heap1 / 1048576.0, (heap1 - heap0) / 1048576.0,
                GC.CollectionCount(0) - gc0, GC.CollectionCount(2) - gc2));
            long perHour = (long)((heap1 - heap0) / Math.Max(1.0, seconds) * 3600.0);
            Console.WriteLine("按此速度推算 1 小时堆增长约 " + (perHour / 1048576.0).ToString("0.0") + " MB");
            bmp.Dispose();
            return 0;
        }

        /// <summary>走完整的 AudioEngine（含 STA 宿主、淡入、循环），验证真实触发路径。</summary>
        static int PlayTestEngine()
        {
            AudioEngine a = new AudioEngine(_cfg.Audio, _baseDir);
            bool ok = a.Start();
            Console.WriteLine("打开：雨爱=" + a.RainOpened + "  关羽=" + a.GuanyuOpened);
            if (!ok) return 4;
            Console.WriteLine("触发 Play(Rain)…");
            a.Play(Track.Rain);
            Thread.Sleep(1500);
            string m1 = a.StatusOf(true);
            Console.WriteLine("  1.5s 后状态 = [" + m1 + "]");
            Console.WriteLine("切到 Play(Guanyu)…");
            a.Play(Track.Guanyu);
            Thread.Sleep(2500);
            string m2 = a.StatusOf(false);
            string m3 = a.StatusOf(true);
            Console.WriteLine("  关羽 = [" + m2 + "]  雨爱 = [" + m3 + "]（雨爱应为 stopped，说明淡出后收尾了）");
            a.StopAll();
            Thread.Sleep(1500);
            string m4 = a.StatusOf(false);
            Console.WriteLine("  停止后 关羽 = [" + m4 + "]");
            a.Dispose();
            bool pass = m1 == "playing" && m2 == "playing";
            Console.WriteLine(pass ? "结论：触发链路正常" : "结论：有问题");
            return pass ? 0 : 4;
        }

        /// <summary>同时打开两条音轨，验证 MCI 驱动能不能撑住两个实例。</summary>
        static int PlayTestBoth()
        {
            string r = ResolveAudio(_cfg.Audio.Rain);
            string g = ResolveAudio(_cfg.Audio.Guanyu);
            string[] lines = new string[6];
            Thread t = new Thread(delegate()
            {
                lines[0] = "雨爱 " + r;
                lines[1] = "  后台线程 第一次 open -> [" + Mci.TryOpen("t1", r) + "]";
                lines[2] = "关羽 " + g;
                lines[3] = "  后台线程 第二次 open -> [" + Mci.TryOpen("t2", g) + "]";
                lines[4] = "  t1 mode -> [" + Mci.Send("status t1 mode") + "]";
                lines[5] = "  t2 mode -> [" + Mci.Send("status t2 mode") + "]";
                Mci.Close("t1"); Mci.Close("t2");
            });
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            t.Join();
            for (int i = 0; i < lines.Length; i++) if (lines[i] != null) Console.WriteLine(lines[i]);
            return 0;
        }

        static string ResolveAudio(string rel)
        {
            string p = System.IO.Path.IsPathRooted(rel) ? rel : System.IO.Path.Combine(_baseDir, rel);
            return System.IO.File.Exists(p) ? System.IO.Path.GetFullPath(p) : rel + "(缺失)";
        }

        static int CaptureToFile(string[] args)
        {
            string outPath = args.Length > 1 ? args[1] : "frame.png";
            WindowInfo w = FindTarget();
            if (w == null) { Console.WriteLine("没找到窗口"); return 2; }
            string why;
            CaptureResult cr = Capturer.Grab(w.Hwnd, CaptureMethod.PrintWindowFull, out why);
            if (cr == null) { Console.WriteLine("抓帧失败：" + why); return 3; }
            cr.Frame.Save(outPath, ImageFormat.Png);
            Console.WriteLine("已保存 " + outPath + "  " + cr.Frame.Width + "x" + cr.Frame.Height
                              + "  方式=" + cr.Method + "  耗时=" + cr.ElapsedMs + "ms");
            cr.Frame.Dispose();
            return 0;
        }

        static int Diag(string[] args)
        {
            WindowInfo w = FindTarget();
            if (w == null) { Console.WriteLine("没找到窗口"); return 2; }
            string why;
            CaptureResult cr = Capturer.Grab(w.Hwnd, CaptureMethod.PrintWindowFull, out why);
            if (cr == null) { Console.WriteLine("抓帧失败：" + why); return 3; }
            Console.WriteLine("窗口：" + w.Title + "  " + w.Width + "x" + w.Height);
            Console.WriteLine("帧：" + cr.Frame.Width + "x" + cr.Frame.Height + "  方式=" + cr.Method);
            if (args.Length > 1) { cr.Frame.Save(args[1], ImageFormat.Png); Console.WriteLine("已存 " + args[1]); }
            DumpHud(cr.Frame);
            cr.Frame.Dispose();
            return 0;
        }
    }
}
