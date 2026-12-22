// Monitor.cs —— 抓帧 → 识别 → 条件机 → 音频 的主循环。
// 从 Program 里抽出来，好处是托盘模式和命令行模式共用同一套逻辑，且异常不会让进程静默退出。
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace AkRain
{
    public class Monitor
    {
        readonly AppConfig _cfg;
        readonly string _baseDir;
        AudioEngine _audio;
        ConditionEngine _eng;
        HudAnalyzer _analyzer;
        Thread _thread;
        volatile bool _running;

        public string StatusText = "未启动";
        public string LastEvent = "";
        public string LastCaptureIssue = "";
        public HudReading LastReading { get; private set; }
        /// <summary>给界面看的人话状态。</summary>
        public string UiStatus
        {
            get
            {
                if (!_running) return "未启动";
                if (!string.IsNullOrEmpty(LastCaptureIssue))
                    return LastCaptureIssue.StartsWith("窗口不在前台") ? "等待游戏回到前台" : "抓不到画面";
                if (LastReading == null) return "等待游戏窗口…";
                if (!LastReading.InBattle) return "不在战斗中";
                return "识别中";
            }
        }
        public long FramesTotal { get { return _framesTotal; } }
        long _framesTotal;
        long _frames, _capMsTotal, _anaMsTotal, _capMsMax, _anaMsMax, _lastHealth;
        System.Drawing.Bitmap _buffer;
        bool _loggedUnion;
        public Track CurrentTrack { get { return _eng == null ? Track.None : _eng.Mode; } }
        public bool Running { get { return _running; } }

        public Monitor(AppConfig cfg, string baseDir)
        {
            _cfg = cfg;
            _baseDir = baseDir;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "ak-rain-monitor";
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { if (_audio != null) _audio.StopAll(); } catch { }
        }

        /// <summary>无视条件机，直接放一段（试听/自检用）。</summary>
        public void ForcePlay(Track t)
        {
            try
            {
                if (_audio == null) { LastEvent = "音频还没加载"; Log.Write("[audio] 试听失败：音频未加载"); return; }
                _audio.Play(t);
                LastEvent = "试听：" + (t == Track.Rain ? "雨爱" : "关羽之歌");
                Log.Write("[audio] 试听触发 " + LastEvent);
            }
            catch (Exception ex) { Log.Error("force play", ex); }
        }

        public void ForceStop()
        {
            try { if (_audio != null) _audio.StopAll(); } catch { }
        }

        public bool AudioReady
        {
            get { return _audio != null && (_audio.RainOpened || _audio.GuanyuOpened); }
        }

        /// <summary>手动指定「我」在第几格（-1 = 自动判断）。</summary>
        public void SetManualMe(int slot)
        {
            _manualMe = slot;
            if (_eng != null) _eng.ManualMe = slot;
            if (_analyzer != null) _analyzer.ManualMe = slot;
            Log.Write("手动指定「我」= " + (slot < 0 ? "自动" : ("玩家" + (slot + 1))));
        }
        volatile int _manualMe = -1;

        void Loop()
        {
            Log.Write("监看线程启动。窗口关键字=" + _cfg.WindowTitle + " fps=" + _cfg.Fps);
            _eng = new ConditionEngine(_cfg);
            _eng.ManualMe = _manualMe;
            _analyzer = new HudAnalyzer(_cfg);
            _analyzer.ManualMe = _manualMe;
            try
            {
                _audio = new AudioEngine(_cfg.Audio, _baseDir);
                if (!_audio.Start()) Log.Write("[audio] 没有可用的音轨，检查 music/ 和 config.json");
            }
            catch (Exception ex) { Log.Error("audio init", ex); }

            WindowInfo target = null;
            CaptureMethod method = CaptureMethod.PrintWindowFull;
            long lastLog = 0;
            int failStreak = 0;
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            int frameMs = Math.Max(16, 1000 / Math.Max(1, _cfg.Fps));

            while (_running)
            {
                long loopStart = clock.ElapsedMilliseconds;
                try
                {
                    // 每 60 秒一行体检，抓不到画面时也要打（否则窗口不在前台的时段完全失明）
                    if (clock.ElapsedMilliseconds - _lastHealth > 60000)
                    {
                        _lastHealth = clock.ElapsedMilliseconds;
                        LogHealth();
                    }
                    if (target == null)
                    {
                        target = WindowFinder.Find(_cfg.WindowTitle);
                        if (target == null)
                        {
                            StatusText = "等待游戏窗口…";
                            if (clock.ElapsedMilliseconds - lastLog > 5000)
                            {
                                lastLog = clock.ElapsedMilliseconds;
                                Log.Write("等待窗口出现（关键字：" + _cfg.WindowTitle + "）");
                            }
                            Thread.Sleep(500);
                            continue;
                        }
                        Log.Write("已锁定窗口：" + target.Title + " " + target.Width + "x" + target.Height);
                    }

                    if (!Native.IsWindow(target.Hwnd) || !Native.IsWindowVisible(target.Hwnd))
                    {
                        Log.Write("窗口消失，重新寻找");
                        target = null;
                        _eng.ForceReset();
                        if (_audio != null) _audio.StopAll();
                        StatusText = "窗口已关闭";
                        continue;
                    }

                    string why;
                    Native.RECT wr = Native.ClientScreenRect(target.Hwnd);
                    System.Drawing.Rectangle union = UnionOfRois(wr.Width, wr.Height);
                    // 实测：分成 5 块拷并不快（每次 CopyFromScreen 的调用开销 > 省下的带宽），
                    // 单次拷整块 10.7ms vs 分块 21.7ms，所以这里传 null 走单次拷贝。
                    CaptureResult cr = Capturer.GrabRegionInto(target.Hwnd, union, null, ref _buffer, out why);
                    if (cr == null)
                    {
                        failStreak++;
                        LastCaptureIssue = why;
                        StatusText = "抓不到画面：" + why;
                        if (failStreak == 10 || failStreak % 60 == 0)
                            Log.Write("抓帧失败 x" + failStreak + "：" + why);
                        Thread.Sleep(300);
                        continue;
                    }
                    failStreak = 0;
                    LastCaptureIssue = "";
                    method = cr.Method;

                    // 防御：buffer 复用时，上一轮若因尺寸变化被 Capture 内部 Dispose 重建，
                    // 这里拿到的 cr.Frame 必须是有效对象，否则后面 LockBits 会 AccessViolation（进程秒退）。
                    // Bitmap 没有公开的 IsDisposed，访问 Width 会抛 ArgumentException。
                    bool frameOk = true;
                    try { int _w = cr.Frame.Width; int _h = cr.Frame.Height; if (_w <= 0 || _h <= 0) frameOk = false; }
                    catch (Exception ex)
                    {
                        frameOk = false;
                        Log.Write("[抓帧] 拿到已释放的位图，丢弃本帧：" + ex.GetType().Name);
                        _buffer = null;
                    }
                    if (!frameOk)
                    {
                        try { cr.Frame.Dispose(); } catch { }
                        Thread.Sleep(50);
                        continue;
                    }

                    FrameView fv = new FrameView();
                    fv.Bmp = cr.Frame;
                    fv.OffX = union.X; fv.OffY = union.Y;
                    fv.FullW = wr.Width; fv.FullH = wr.Height;

                    long tAna = clock.ElapsedMilliseconds;
                    HudReading hr = _analyzer.Analyze(fv, clock.ElapsedMilliseconds);
                    long anaMs = clock.ElapsedMilliseconds - tAna;

                    _frames++;
                    _capMsTotal += cr.ElapsedMs;
                    _anaMsTotal += anaMs;
                    if (cr.ElapsedMs > _capMsMax) _capMsMax = cr.ElapsedMs;
                    if (anaMs > _anaMsMax) _anaMsMax = anaMs;

                    EngineEvents ev = _eng.Update(hr, clock.ElapsedMilliseconds);
                    // 触发瞬间必须留下完整判据快照，否则事后完全没法定位为什么响了
                    if (ev.Any)
                    {
                        string snap = Describe(hr, _eng.Mode)
                                      + " 联防NCC=" + hr.CoopNcc.ToString("0.000")
                                      + (hr.CoopSeen ? "(联防阶段)" : "(无横幅)")
                                      + " InBattle=" + hr.InBattle
                                      + " 已确认的我在=" + _eng.MyIndex;
                        Log.Write("[触发快照] " + snap);
                        // 顺手把这一帧原图存下来：事后可以直接 --image 复现，不用手打一局
                        string saved = SaveTriggerFrame(cr.Frame, fv, hr, _eng, snap);
                        if (saved != null) Log.Write("[触发快照] 已存图 " + saved);
                    }
                    if (ev.RainOn) { _audio.Play(Track.Rain); LastEvent = "雨爱 ON（" + _eng.LastReason + "）"; Log.Write("事件：" + LastEvent); }
                    else if (ev.GuanyuOn) { _audio.Play(Track.Guanyu); LastEvent = "关羽之歌 ON（" + _eng.LastReason + "）"; Log.Write("事件：" + LastEvent); }
                    else if (ev.RainOff || ev.GuanyuOff) { _audio.StopAll(); LastEvent = "停止（" + _eng.LastReason + "）"; Log.Write("事件：" + LastEvent); }

                    StatusText = Describe(hr, _eng.Mode);
                    LastReading = hr;
                    _framesTotal++;
                    if (!cr.Reusable) cr.Frame.Dispose();
                }
                catch (Exception ex)
                {
                    Log.Error("loop", ex);
                    StatusText = "内部错误（见日志）";
                    Thread.Sleep(500);
                }

                long spent = clock.ElapsedMilliseconds - loopStart;
                // 自适应帧率：不在战斗里（或刚抓失败）就降频，别白烧 CPU
                int targetMs = (LastReading != null && !LastReading.InBattle) ? 400 : frameMs;
                int sleep = (int)(targetMs - spent);
                if (sleep > 0) Thread.Sleep(sleep);
            }
            Log.Write("监看线程结束");
        }

        /// <summary>所有 ROI 的并集 —— 抓帧只截这一块，省掉 99% 的像素拷贝。</summary>
        System.Drawing.Rectangle UnionOfRois(int w, int h)
        {
            System.Drawing.Rectangle u = System.Drawing.Rectangle.Empty;
            for (int i = 0; i < _cfg.SlotBoxes.Count; i++)
                u = System.Drawing.Rectangle.Union(u, _cfg.SlotBoxes[i].ToRect(w, h));
            if (_cfg.RoundRoi != null)
                u = System.Drawing.Rectangle.Union(u, _cfg.RoundRoi.ToRect(w, h));
            // 关键：凡是参与判定的 ROI，都必须并进来，否则实机读到的永远是 0。
            // 之前漏了联防区（中央）；这次连底部「自己」标签和左右箭头一起补上。
            if (_cfg.CoopRoi != null)
                u = System.Drawing.Rectangle.Union(u, _cfg.CoopRoi.ToRect(w, h));
            if (_cfg.SelfLabelRoi != null)
                u = System.Drawing.Rectangle.Union(u, _cfg.SelfLabelRoi.ToRect(w, h));
            if (_cfg.ArrowLeftRoi != null)
                u = System.Drawing.Rectangle.Union(u, _cfg.ArrowLeftRoi.ToRect(w, h));
            if (_cfg.ArrowRightRoi != null)
                u = System.Drawing.Rectangle.Union(u, _cfg.ArrowRightRoi.ToRect(w, h));
            // 部署界面的「LEVEL」区也要并进来，否则实机 NCC 恒 0（踩过的坑，见交接文档）
            if (_cfg.DeployRoi != null)
                u = System.Drawing.Rectangle.Union(u, _cfg.DeployRoi.ToRect(w, h));
            // 顶部回合计数块也要并进来，否则实机暖色比恒 0，会永远判成「非战斗态」
            if (_cfg.PhaseRoi != null)
                u = System.Drawing.Rectangle.Union(u, _cfg.PhaseRoi.ToRect(w, h));

            // 向外留 2 像素余量，并夹在窗口内。
            // 原因：ROI 换算出的矩形可能正好贴住抓取区右/下边缘（实测 ArrowRightRoi 右边界 = 并集宽度），
            // 这种「贴边」矩形传给 LockBits 时，部分驱动会算错 stride，Marshal.Copy 越界读
            // → AccessViolation（不可捕获，进程直接消失，日志什么都不留）。
            u.Inflate(2, 2);
            System.Drawing.Rectangle win = new System.Drawing.Rectangle(0, 0, w, h);
            u.Intersect(win);
            if (u.Width < 1 || u.Height < 1) u = win;

            // 启动时打一次实际抓取区域，用于验证各 ROI 是否都被覆盖
            if (!_loggedUnion)
            {
                _loggedUnion = true;
                Log.Write(string.Format(
                    "[抓帧] 实际区域 x={0} y={1} {2}x{3}",
                    u.X, u.Y, u.Width, u.Height));
                Log.Write(string.Format(
                    "[抓帧] 覆盖检查 联防={0} 自己={1} 左箭头={2} 右箭头={3} 部署栏={4} 回合计数={5}",
                    Covers(u, _cfg.CoopRoi, w, h), Covers(u, _cfg.SelfLabelRoi, w, h),
                    Covers(u, _cfg.ArrowLeftRoi, w, h), Covers(u, _cfg.ArrowRightRoi, w, h),
                    Covers(u, _cfg.DeployRoi, w, h), Covers(u, _cfg.PhaseRoi, w, h)));
            }
            return u;
        }

        /// <summary>检查某块 ROI 是否完整落在抓取区域内。</summary>
        static bool Covers(System.Drawing.Rectangle u, Roi roi, int w, int h)
        {
            if (roi == null) return true;
            System.Drawing.Rectangle r = roi.ToRect(w, h);
            return r.Width > 0 && u.Contains(r);
        }

        /// <summary>
        /// 触发瞬间把这一帧存成 PNG，供事后 --image 复现。
        /// 存的是「ROI 并集」那块图（约 1802x1442），不是整窗：
        /// 所有参与判定的区域都在里面，而且不用额外再抓一次屏。
        /// 同时往 triggers.jsonl 追加一行结构化读数，方便批量比对正例/误例。
        /// </summary>
        string SaveTriggerFrame(Bitmap frame, FrameView fv, HudReading hr, ConditionEngine eng, string snap)
        {
            try
            {
                string dir = Path.Combine(_baseDir, "captures");
                Directory.CreateDirectory(dir);

                // 只保留最近 N 张，避免长期挂机把磁盘写满
                TrimOldCaptures(dir, 60);

                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                bool rain = eng.Mode == Track.Rain;
                // 用 JPEG 不用 PNG：实测 1802x1442 存 PNG 要 36ms、JPEG 只要 6ms。
                // 主循环 10fps（100ms/帧），存 PNG 会造成明显卡顿甚至丢帧。
                string name = "trigger_" + stamp + "_" + (rain ? "rain" : "guanyu") + ".jpg";
                string img = Path.Combine(dir, name);
                using (Bitmap copy = new Bitmap(frame))
                {
                    ImageCodecInfo jpgCodec = FindJpegCodec();
                    if (jpgCodec != null)
                    {
                        using (EncoderParameters ep = new EncoderParameters(1))
                        using (EncoderParameter q = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L))
                        {
                            ep.Param[0] = q;
                            copy.Save(img, jpgCodec, ep);
                        }
                    }
                    else copy.Save(img, ImageFormat.Jpeg);
                }

                // 结构化读数：JSONL，一行一条，字段和 --image 输出对齐
                System.Text.StringBuilder js = new System.Text.StringBuilder();
                js.Append("{");
                js.Append("\"time\":\"").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("\",");
                js.Append("\"file\":\"").Append(name).Append("\",");
                js.Append("\"mode\":\"").Append(rain ? "rain" : "guanyu").Append("\",");
                js.Append("\"reason\":\"").Append(Esc(eng.LastReason)).Append("\",");
                js.Append("\"myIndex\":").Append(eng.MyIndex).Append(",");
                js.Append("\"selfLabel\":").Append(hr.SelfLabelBright.ToString("0.000")).Append(",");
                js.Append("\"arrow\":").Append(hr.ArrowBright.ToString("0.000")).Append(",");
                js.Append("\"soloView\":").Append(hr.SoloView ? "true" : "false").Append(",");
                js.Append("\"coopNcc\":").Append(hr.CoopNcc.ToString("0.000")).Append(",");
                js.Append("\"coopSeen\":").Append(hr.CoopSeen ? "true" : "false").Append(",");
                js.Append("\"inBattle\":").Append(hr.InBattle ? "true" : "false").Append(",");
                // 几何信息：这张图是「整窗里的哪一块」。没有它就没法离线复现——
                // --image 会把图当成整窗（OffX=OffY=0, FullW=Bmp.Width），ROI 全部错位，
                // 结果和实机判定完全对不上（实测过，差得离谱）。
                js.Append("\"geom\":{\"offX\":").Append(fv.OffX)
                  .Append(",\"offY\":").Append(fv.OffY)
                  .Append(",\"fullW\":").Append(fv.FullW)
                  .Append(",\"fullH\":").Append(fv.FullH)
                  .Append(",\"bmpW\":").Append(frame.Width)
                  .Append(",\"bmpH\":").Append(frame.Height).Append("},");
                js.Append("\"slots\":[");
                for (int i = 0; i < hr.Slots.Length; i++)
                {
                    if (i > 0) js.Append(",");
                    SlotReading s = hr.Slots[i];
                    js.Append("{\"state\":\"").Append(s.State).Append("\",");
                    js.Append("\"isMe\":").Append(s.IsMe ? "true" : "false").Append(",");
                    js.Append("\"ellipsis\":").Append(s.HasEllipsis ? "true" : "false").Append(",");
                    js.Append("\"conf\":").Append(s.Confidence.ToString("0.00")).Append("}");
                }
                js.Append("],");
                js.Append("\"desc\":\"").Append(Esc(snap)).Append("\"");
                js.Append("}");

                File.AppendAllText(Path.Combine(dir, "triggers.jsonl"), js.ToString() + "\n",
                                   System.Text.Encoding.UTF8);
                return img;
            }
            catch (Exception ex)
            {
                // 存图失败绝不能影响主循环
                Log.Error("save trigger frame", ex);
                return null;
            }
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");
        }

        static ImageCodecInfo FindJpegCodec()
        {
            ImageCodecInfo[] all = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < all.Length; i++)
                if (all[i].FormatID == ImageFormat.Jpeg.Guid) return all[i];
            return null;
        }

        /// <summary>只保留最近 keep 张 trigger_*.jpg，超出的按时间旧→新删掉。</summary>
        static void TrimOldCaptures(string dir, int keep)
        {
            try
            {
                string[] files = Directory.GetFiles(dir, "trigger_*.jpg");
                if (files.Length <= keep) return;
                Array.Sort(files, StringComparer.Ordinal);   // 文件名带时间戳，字典序=时间序
                int remove = files.Length - keep;
                for (int i = 0; i < remove; i++)
                {
                    try { File.Delete(files[i]); } catch { }
                }
            }
            catch { }
        }

        /// <summary>真正要拷的几块：4 个槽 + 回合区。并集里中间的空地不拷，省 6 倍带宽。</summary>
        System.Drawing.Rectangle[] PartsOfRois(int w, int h)
        {
            System.Collections.Generic.List<System.Drawing.Rectangle> parts =
                new System.Collections.Generic.List<System.Drawing.Rectangle>();
            for (int i = 0; i < _cfg.SlotBoxes.Count; i++)
                parts.Add(_cfg.SlotBoxes[i].ToRect(w, h));
            if (_cfg.RoundRoi != null)
                parts.Add(_cfg.RoundRoi.ToRect(w, h));
            return parts.ToArray();
        }

        /// <summary>每 60 秒一行体检：能不能连续跑一小时，看这个。</summary>
        void LogHealth()
        {
            double cap = _frames == 0 ? 0 : _capMsTotal / (double)_frames;
            double ana = _frames == 0 ? 0 : _anaMsTotal / (double)_frames;
            long heap = GC.GetTotalMemory(false) / 1048576;
            long ws = 0;
            try { ws = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576; } catch { }
            string coop = "";
            if (LastReading != null)
                coop = string.Format(" 联防NCC={0:0.000}{1}", LastReading.CoopNcc,
                                     LastReading.CoopSeen ? "(联防阶段)" : "");
            Log.Write(string.Format(
                "体检 帧={0} 抓帧均={1:0.0}ms(峰{2}) 识别均={3:0.0}ms(峰{4}) 托管堆={5}MB 工作集={6}MB GC={7}/{8}/{9}{10} 状态={11}",
                _frames, cap, _capMsMax, ana, _anaMsMax, heap, ws,
                GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), coop, StatusText));
            _frames = 0; _capMsTotal = 0; _anaMsTotal = 0; _capMsMax = 0; _anaMsMax = 0;
        }

        static string Describe(HudReading hr, Track mode)        {
            if (hr.Slots == null) return "无数据";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < hr.Slots.Length; i++)
            {
                SlotReading s = hr.Slots[i];
                string tag = s.IsMe ? "我" : "队";
                string st = s.State == SlotState.Alive ? "活" : (s.State == SlotState.Dead ? "死" : "?");
                sb.Append(tag).Append(i + 1).Append("=").Append(st);
                // 省略号是兜底判定的直接依据，必须打出来，否则误触发时无从排查
                if (s.HasEllipsis) sb.Append("…");
                sb.Append(' ');
            }
            // 判定用的三个关键信号：省略号总数、单人视角、自己/箭头亮度
            int ell = 0;
            for (int i = 0; i < hr.Slots.Length; i++) if (hr.Slots[i].HasEllipsis) ell++;
            sb.Append("| 省略号=").Append(ell);
            sb.Append(" 自己=").Append(hr.SelfLabelBright.ToString("0.000"));
            sb.Append(" 箭头=").Append(hr.ArrowBright.ToString("0.000"));
            sb.Append(hr.SoloView ? "(单人视角)" : "");
            sb.Append(" MyIndex=").Append(hr.MyIndex);
            sb.Append(" | ").Append(mode == Track.None ? "静音" : (mode == Track.Rain ? "雨爱" : "关羽"));
            return sb.ToString();
        }
    }
}
