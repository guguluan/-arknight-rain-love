// Logic.cs —— 去抖、状态机、条件机。这一层不碰像素，纯逻辑，可离线自测。
using System;
using System.Collections.Generic;

namespace AkRain
{
    public class HudReading
    {
        public SlotReading[] Slots = new SlotReading[0];
        public int MyIndex = -1;
        public bool RoundChanged;
        public bool InBattle;
        /// <summary>本帧是否看到「协防阶段」横幅。</summary>
        public bool CoopSeen;
        /// <summary>底部「自己」标签的亮像素占比。</summary>
        public double SelfLabelBright;
        /// <summary>左右箭头的亮像素占比（取较大者）。</summary>
        public double ArrowBright;
        /// <summary>有「自己」标签 且 没有左右箭头 = 单人视角。</summary>
        public bool SoloView;
        /// <summary>中央区域与「联防阶段」文字模板的 NCC 相似度（-1~1）。</summary>
        public double CoopNcc;
        /// <summary>旧的颜色统计量，仅保留供日志参考。</summary>
        public double CoopDarkFrac;
        public double CoopOrangeFrac;
        public double CoopRowFrac;
        /// <summary>底部「LEVEL」区域与模板的 NCC 相似度（-1~1）。</summary>
        public double DeployNcc;
        /// <summary>命中「干员部署/选人界面」。这个界面下不判兜底。</summary>
        public bool IsDeployScreen;
        /// <summary>顶部计数块里的暖色（橙/黄）像素占比。</summary>
        public double PhaseWarm;
        /// <summary>处于 P1 战斗态（顶部有橙色计数框），而不是 P2 休息态。</summary>
        public bool InBattlePhase;
    }

    /// <summary>把一帧切成 4 个槽位并逐个识别。</summary>
    public class HudAnalyzer
    {
        readonly AppConfig _cfg;
        readonly RoundWatcher _round = new RoundWatcher();
        /// <summary>手动指定的「我」所在格（-1 = 自动判断）。</summary>
        public int ManualMe = -1;

        public HudAnalyzer(AppConfig cfg) { _cfg = cfg; }

        public HudReading Analyze(FrameView fv, long nowMs)
        {
            HudReading hr = new HudReading();
            int n = _cfg.SlotBoxes.Count;
            hr.Slots = new SlotReading[n];
            int known = 0;
            for (int i = 0; i < n; i++)
            {
                System.Drawing.Rectangle rect = fv.RectFor(_cfg.SlotBoxes[i]);
                Px px = Px.FromBitmap(fv.Bmp, rect);
                hr.Slots[i] = SlotReader.Read(px, _cfg.Thresholds);

                // 省略号在框外右侧，单独取一块跨边界区域再判一次
                // 实测：省略号中心在槽框右边缘往右约 8%~40% 槽宽处、纵向 82%~98%
                System.Drawing.Rectangle er = new System.Drawing.Rectangle(
                    rect.Right - (int)(rect.Width * 0.10),
                    rect.Y + (int)(rect.Height * 0.75),
                    Math.Max(8, (int)(rect.Width * 0.50)),
                    Math.Max(6, (int)(rect.Height * 0.28)));
                Px ep = fv.CropAbs(er);
                if (ep != null) hr.Slots[i].HasEllipsis = SlotReader.HasEllipsisDots(ep, _cfg.Thresholds, hr.Slots[i]);

                // 「我」的标志：青色竖条（实测在槽框左边缘内外 ±6% 处，通高 141/141）。
                // 队友格不会有这根通高青条，所以「框外一小段 + 框内左侧一小条」一起取。
                System.Drawing.Rectangle lr = new System.Drawing.Rectangle(
                    rect.Left - (int)(rect.Width * 0.22),
                    rect.Y,
                    (int)(rect.Width * 0.22) + Math.Max(2, (int)(rect.Width * 0.08)),
                    rect.Height);
                Px lp = fv.CropAbs(lr);
                if (lp != null && SlotReader.HasLeftMarker(lp, _cfg.Thresholds))
                {
                    // 只是标记「这一格是我」，不改变死活判定（我可能也阵亡了）
                    hr.Slots[i].IsMe = true;
                }

                if (hr.Slots[i].State != SlotState.Unknown && hr.Slots[i].Confidence >= 0.6) known++;
            }
            // 左栏固定 5 格，团队 4 人，通常有 1 格是空的（"返回战场"按钮/空位）。
            // 所以只要认出 2 格以上就算在战斗中，不能要求满格。
            hr.InBattle = known >= 2;
            // 手动指定优先：用户点了某一格，就以那一格为「我」
            if (ManualMe >= 0 && ManualMe < n)
            {
                hr.MyIndex = ManualMe;
                for (int i = 0; i < n; i++) hr.Slots[i].IsMe = (i == ManualMe);
            }
            else
            {
                for (int i = 0; i < n; i++)
                    if (hr.Slots[i].IsMe) { hr.MyIndex = i; break; }
            }

            // ===== 11-11 21:39 基线的横幅判定：暗行比 OR 橙比 =====
            if (_cfg.CoopRoi != null)
            {
                System.Drawing.Rectangle cr = fv.RectFor(_cfg.CoopRoi);
                Px cp = Px.FromBitmap(fv.Bmp, cr);
                int n2 = cp.W * cp.H, dark = 0, orange = 0, uniformRows = 0;
                for (int y = 0; y < cp.H; y++)
                {
                    int rowDark = 0;
                    for (int x = 0; x < cp.W; x++)
                    {
                        int k = y * cp.W + x;
                        int rr = cp.R[k], gg = cp.G[k], bb = cp.B[k];
                        double lum = 0.299 * rr + 0.587 * gg + 0.114 * bb;
                        if (lum < 80) { dark++; rowDark++; }
                        if (rr > 170 && gg > 90 && gg < 190 && bb < 90 && rr > gg + 40) orange++;
                    }
                    if (rowDark > cp.W * 0.80) uniformRows++;
                }
                hr.CoopDarkFrac = n2 == 0 ? 0 : dark / (double)n2;
                hr.CoopOrangeFrac = n2 == 0 ? 0 : orange / (double)n2;
                hr.CoopRowFrac = cp.H == 0 ? 0 : uniformRows / (double)cp.H;
                hr.CoopSeen = hr.CoopRowFrac >= _cfg.CoopRowFrac
                              || hr.CoopOrangeFrac >= _cfg.CoopOrangeFrac;
            }

            // 底部：「自己」标签 + 左右没有箭头 = 单人视角（兜底的静态标志）
            hr.SelfLabelBright = BrightRatio(fv, _cfg.SelfLabelRoi);
            double al = BrightRatio(fv, _cfg.ArrowLeftRoi);
            double ar = BrightRatio(fv, _cfg.ArrowRightRoi);
            hr.ArrowBright = Math.Max(al, ar);
            hr.SoloView = hr.SelfLabelBright >= _cfg.SelfLabelMinBright
                          && hr.ArrowBright <= _cfg.ArrowMaxBright;

            // 「LEVEL」文字模板匹配 → 干员部署/选人界面。
            // 这个界面在战斗进行中也能出现（顶部仍有「回合 N」），此时左侧 4 格是干员头像、
            // 底部是部署栏，省略号判据会被头像框外的场景高光骗到，必须单独排除。
            if (_cfg.DeployRoi != null)
            {
                System.Drawing.Rectangle dr = fv.RectFor(_cfg.DeployRoi);
                Px dp = Px.FromBitmap(fv.Bmp, dr);
                hr.DeployNcc = SignatureNcc(dp, DeployTemplate.W, DeployTemplate.H, DeployTemplate.Pixels);
                hr.IsDeployScreen = hr.DeployNcc >= _cfg.DeployNccMin;
            }

            // P1(战斗) / P2(休息) 判定：看顶部计数块的「暖色（橙/黄）」占比。
            // P1 战斗：橙色边框 + 白色「0/43」计数 → 暖色占比 0.044~0.053
            // P2 休息：青绿色「休息一下」按钮或纯暗 → 暖色严格 0.000
            // 这是目前分离度最干净的信号（正例全部 ≥0.044，两次误触发都是 0.000）。
            if (_cfg.PhaseRoi != null)
            {
                System.Drawing.Rectangle pr = fv.RectFor(_cfg.PhaseRoi);
                Px pp = Px.FromBitmap(fv.Bmp, pr);
                hr.PhaseWarm = WarmRatio(pp);
                hr.InBattlePhase = hr.PhaseWarm >= _cfg.PhaseWarmMin;
            }

            if (_cfg.RoundRoi != null)            {
                System.Drawing.Rectangle rr = fv.RectFor(_cfg.RoundRoi);
                Px rpx = Px.FromBitmap(fv.Bmp, rr);
                _round.CellDelta = _cfg.RoundCellDelta;
                _round.MinChangedCells = _cfg.RoundMinChangedCells;
                _round.StableMs = _cfg.RoundStableMs;
                hr.RoundChanged = _round.Feed(_round.Signature(rpx), nowMs);
            }
            return hr;
        }

        /// <summary>离线用（--image / 自测 / --soak）：整张图就是整窗。</summary>
        public HudReading Analyze(System.Drawing.Bitmap frame, long nowMs)
        {
            FrameView fv = new FrameView();
            fv.Bmp = frame;
            fv.OffX = 0; fv.OffY = 0;
            fv.FullW = frame.Width; fv.FullH = frame.Height;
            return Analyze(fv, nowMs);
        }

        /// <summary>
        /// 把 src 缩成 gw×gh 灰度签名，与给定模板算 NCC。返回 -1~1，越接近 1 越像。
        /// 「联防阶段」和「LEVEL」都用这一个函数。
        /// </summary>
        static double SignatureNcc(Px src, int gw, int gh, byte[] tpl)
        {
            if (src.W < gw || src.H < gh) return 0;

            double[] a = new double[gw * gh];
            for (int gy = 0; gy < gh; gy++)
                for (int gx = 0; gx < gw; gx++)
                {
                    int x0 = gx * src.W / gw, x1 = Math.Max(x0 + 1, (gx + 1) * src.W / gw);
                    int y0 = gy * src.H / gh, y1 = Math.Max(y0 + 1, (gy + 1) * src.H / gh);
                    double sum = 0; int cnt = 0;
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            int i = y * src.W + x;
                            sum += 0.299 * src.R[i] + 0.587 * src.G[i] + 0.114 * src.B[i];
                            cnt++;
                        }
                    a[gy * gw + gx] = cnt == 0 ? 0 : sum / cnt;
                }

            int n = gw * gh;
            double ma = 0, mt = 0;
            for (int i = 0; i < n; i++) { ma += a[i]; mt += tpl[i]; }
            ma /= n; mt /= n;

            double num = 0, da = 0, dt = 0;
            for (int i = 0; i < n; i++)
            {
                double x = a[i] - ma, y = tpl[i] - mt;
                num += x * y; da += x * x; dt += y * y;
            }
            double den = Math.Sqrt(da * dt);
            return den < 1e-6 ? 0 : num / den;
        }

        /// <summary>
        /// 把中央区域缩成 60x14 灰度签名，和内置「联防阶段」模板算 NCC。
        /// 返回 -1~1，越接近 1 越像那块横幅。
        /// </summary>
        static double CoopSignatureNcc(Px src)
        {
            return SignatureNcc(src, CoopTemplate.W, CoopTemplate.H, CoopTemplate.Pixels);
        }

        /// <summary>
        /// 「暖色」（橙/黄）像素占比。用于识别顶部回合计数块的橙色边框。
        /// 判据：R 明显高于 B，且 R 有一定亮度，G 介于中间（橙色不需要 G 很高）。
        /// </summary>
        static double WarmRatio(Px p)
        {
            if (p == null || p.W <= 0 || p.H <= 0) return 0;
            int n = p.W * p.H, warm = 0;
            for (int i = 0; i < n; i++)
            {
                int r = p.R[i], g = p.G[i], b = p.B[i];
                if (r > 140 && r > b + 60 && g > 60) warm++;
            }
            return warm / (double)n;
        }

        /// <summary>某块区域的亮像素占比（亮 = 白色文字/图标）。</summary>
        static double BrightRatio(FrameView fv, Roi roi)        {
            if (roi == null) return 0;
            System.Drawing.Rectangle r = fv.RectFor(roi);
            if (r.Width < 2 || r.Height < 2) return 0;
            Px p = Px.FromBitmap(fv.Bmp, r);
            int n = p.W * p.H, bright = 0;
            for (int i = 0; i < n; i++)
            {
                double lum = 0.299 * p.R[i] + 0.587 * p.G[i] + 0.114 * p.B[i];
                if (lum > 170) bright++;
            }
            return n == 0 ? 0 : bright / (double)n;
        }

        public void Seed(long nowMs) { }
    }

    /// <summary>逐槽位的持续性去抖：状态要连续成立一段时间才认。</summary>
    public class SlotDebounce
    {
        SlotState _confirmed = SlotState.Unknown;
        SlotState _candidate = SlotState.Unknown;
        long _since;
        bool _hasCandidate;

        public SlotState Confirmed { get { return _confirmed; } }

        public SlotState Feed(SlotState s, long nowMs, int holdMs)
        {
            if (s == _candidate && _hasCandidate)
            {
                if (nowMs - _since >= holdMs)
                {
                    _confirmed = s;
                    return _confirmed;
                }
                return _confirmed;
            }
            _candidate = s;
            _since = nowMs;
            _hasCandidate = true;
            return _confirmed;
        }

        public void Reset() { _confirmed = SlotState.Unknown; _candidate = SlotState.Unknown; _hasCandidate = false; }
    }

    public enum Track { None, Rain, Guanyu }

    public class EngineEvents
    {
        public bool RainOn, RainOff, GuanyuOn, GuanyuOff;
        public bool Any { get { return RainOn || RainOff || GuanyuOn || GuanyuOff; } }
        public override string ToString()
        {
            List<string> parts = new List<string>();
            if (RainOn) parts.Add("RainOn");
            if (RainOff) parts.Add("RainOff");
            if (GuanyuOn) parts.Add("GuanyuOn");
            if (GuanyuOff) parts.Add("GuanyuOff");
            return string.Join(",", parts.ToArray());
        }
    }

    /// <summary>
    /// 条件机。规则：
    ///   兜底：3 名队友全部阵亡/掉线/离开，且我活着 → 雨爱（循环）
    ///   团灭：4 格全灭 → 雨爱停，改关羽之歌
    ///   回合切换 / 退出战斗 → 全部停止
    /// </summary>
    public class ConditionEngine
    {
        readonly AppConfig _cfg;
        readonly SlotDebounce[] _deb;
        int _meIndex = -1;
        long _outOfBattleSince = -1;
        long _lastAliveAt = -1;   // 最近一次「至少 2 人在场」的时刻
        long _modeSince;          // 当前曲目是什么时候开始的
        long _ellipsisSince = -1; // 兜底条件从什么时候开始成立
        long _coopAt = -1;        // 本轮联防观察窗开启时刻
        bool _coopWindowOpen;     // 观察窗是否开着
        bool _coopTriggered;      // 本轮观察窗内是否已触发过
        bool _windowLogged;       // 本轮观察窗是否已写过诊断日志
        long _lastCoopSeenAt = -1; // 最近一次看到联防横幅的时刻
        long _lastEllipsisAt = -1; // 最近一次看到省略号的时刻（闪烁动画用）
        long _stoppedAt = -1;      // 最近一次停止播放的时刻
        long _lastNowMs;           // 最近一帧的时间戳（StopAll 用）
        // 「我在哪一格」的投票窗口。只收 MyIndex >= 0 的帧，按众数定论。
        readonly int[] _meHist;
        int _meHistLen;
        int _meHistPos;
        public Track Mode { get; private set; }
        public int MyIndex { get { return _meIndex; } }
        /// <summary>手动指定的「我」所在格（-1 = 自动）。</summary>
        public int ManualMe = -1;
        public string LastReason { get; private set; }

        public ConditionEngine(AppConfig cfg)
        {
            _cfg = cfg;
            _deb = new SlotDebounce[cfg.SlotBoxes.Count];
            for (int i = 0; i < _deb.Length; i++) _deb[i] = new SlotDebounce();
            int cap = cfg.MeIndexSmoothFrames;
            _meHist = new int[cap > 0 ? cap : 0];
        }

        /// <summary>自测/诊断用：某槽当前确认状态。</summary>
        public SlotState ConfirmedOf(int i)
        {
            if (i < 0 || i >= _deb.Length) return SlotState.Unknown;
            return _deb[i].Confirmed;
        }

        public EngineEvents Update(HudReading r, long nowMs)
        {
            EngineEvents ev = new EngineEvents();
            _lastNowMs = nowMs;
            int n = r.Slots.Length;

            // 关羽之歌是「团灭后放 15 秒就结束」，不受回合切换/退出战斗影响。
            // 只要到点就停，其余判定全部跳过。
            if (Mode == Track.Guanyu)
            {
                if (nowMs - _modeSince >= _cfg.GuanyuPlayMs)
                {
                    ev.GuanyuOff = true;
                    Mode = Track.None;
                    _modeSince = nowMs;
                    LastReason = "关羽之歌播完（15 秒）";
                }
                return ev;
            }

            // 逐槽去抖。_deb 是构造时按配置槽位数建的，r.Slots 是当前帧的；
            // 两者理论上一致，但配置热改/换局时可能不同步，这里按小的那个走，宁可少算也不越界。
            int nn = Math.Min(n, _deb.Length);
            SlotState[] conf = new SlotState[n];
            for (int i = 0; i < nn; i++)
                conf[i] = _deb[i].Feed(r.Slots[i].State, nowMs, _cfg.DebounceMs);
            for (int i = nn; i < n; i++) conf[i] = SlotState.Unknown;

            // 「我在哪一格」用绿边识别。识别到就喂进投票窗口，用众数定论，避免过渡帧乱跳。
            // 只收 MyIndex >= 0：-1 表示这一帧没认出来，让它参与投票会把结果拖偏。
            // 认不出来时保留上一次的结论（不清空），这样短暂丢帧不会打断兜底判定。
            if (r.MyIndex >= 0) SmoothMeIndex(r.MyIndex, n);
            // 投票是跨帧保留的，槽位数变少时旧值可能越界，这里统一夹一次
            if (_meIndex >= n) _meIndex = -1;

            bool inBattle = r.InBattle;
            if (!inBattle)
            {
                if (_outOfBattleSince < 0) _outOfBattleSince = nowMs;
                if (nowMs - _outOfBattleSince >= _cfg.OutOfBattleMs && Mode != Track.None)
                {
                    StopAll(ev); LastReason = "退出战斗";
                }
                return ev;
            }
            _outOfBattleSince = -1;

            if (r.RoundChanged)
            {
                // 刚响就被一次误判的"回合切换"掐掉，是最烦人的体验。
                // 所以触发后的 MinimumPlayMs 内忽略回合切换。
                bool tooEarly = Mode != Track.None && (nowMs - _modeSince) < _cfg.MinimumPlayMs;
                if (Mode != Track.None && !tooEarly) { StopAll(ev); LastReason = "回合切换"; }
                return ev;
            }

            bool allDead = true, teammatesAllDead = true, meAlive = _meIndex >= 0;
            int aliveCount = 0;
            for (int i = 0; i < n; i++)
            {
                bool dead = conf[i] == SlotState.Dead;
                if (!dead) allDead = false;
                if (i != _meIndex && !dead) teammatesAllDead = false;
                if (conf[i] == SlotState.Alive) aliveCount++;
            }
            if (_meIndex >= 0 && _meIndex < n && conf[_meIndex] != SlotState.Alive) meAlive = false;

            // 只有「刚打过一局」才允许判团灭。
            // 否则大厅/加载界面里 4 格全灰，会被误判成四人团灭，一晚上响几十次。
            // 只要最近还有人在场就算处于战斗中（原来要求 ≥2 人，但「我独活」那一段只有 1 人，
            // 会让随后的团灭判定因为上下文过期而失效）。
            if (aliveCount >= 1) _lastAliveAt = nowMs;
            bool battleContext = _lastAliveAt >= 0 && (nowMs - _lastAliveAt) <= _cfg.AllDeadGraceMs;

            if (allDead && battleContext)
            {
                // 关羽之歌默认关闭（按需求只做「我兜底放雨爱」）。想启用把 config 里 EnableGuanyu 改 true。
                if (_cfg.EnableGuanyu && Mode != Track.Guanyu)
                {
                    if (Mode == Track.Rain) ev.RainOff = true;
                    ev.GuanyuOn = true;
                    Mode = Track.Guanyu;
                    _modeSince = nowMs;
                    LastReason = "四人团灭";
                    return ev;
                }
                if (Mode == Track.Rain) { ev.RainOff = true; Mode = Track.None; _modeSince = nowMs; LastReason = "全员阵亡"; }
                return ev;
            }

            // ===== 11-11 21:39 基线版本 =====
            // 兜底 = 联防阶段 + 只有我右侧有省略号（= 只有我在战斗）。
            // 团队可能是 2/3/4 人，也可能已阵亡 1~2 人——都不影响。
            int ellCount = 0;
            bool meEllipsis = false;
            for (int i = 0; i < n; i++)
            {
                if (!r.Slots[i].HasEllipsis) continue;
                // 死格不算省略号：人已阵亡不该有「可操作」标记。
                // 12-04 23:32 那次误触发就栽在这——干员详情面板（「盐坨子炮」）的
                // 攻击/防御/阻挡等白字压进槽位 ROI，槽1 被判 Dead 的同时又判出 8248 个
                // 省略号点，于是「省略号=1 且在我格」成立，就把雨爱放出来了。
                // 已验证：3 个真兜底正例（f0126/f0099/a2）的触发格全是 Alive，
                // 所以排除死格不会影响正例。
                if (r.Slots[i].State == SlotState.Dead && _cfg.IgnoreEllipsisOnDead) continue;
                // Unknown 也不算：状态没认出来，说明这一格被面板/UI 遮挡或识别失败，
                // 此时的「省略号」多半是面板白字（12-12 21:44 就是这种：槽3 Unknown + 10289 点，
                // 实际是「凛御银灰」详情面板的文字压进 ROI）。
                // 已验证 3 个真兜底正例的触发格全是 Alive，所以只认 Alive 不会误伤正例。
                if (r.Slots[i].State == SlotState.Unknown && _cfg.RequireAliveForEllipsis) continue;
                ellCount++;
                if (i == _meIndex) meEllipsis = true;
            }

            // 协防阶段闸门：最近一次看到横幅后 4 分钟内有效
            if (r.CoopSeen) _coopAt = nowMs;
            bool coopOk = _cfg.RequireCoopPhase
                          && _coopAt >= 0 && (nowMs - _coopAt) <= _cfg.CoopPhaseWindowMs;

            bool onlyMeFighting = meEllipsis && ellCount == 1 && _meIndex >= 0;

            // 注意：曾试过在这里加「队友必须都死了」的判据，结果证明是错的，已撤回。
            // 实测真实本人兜底帧（frames/vtest/本人兜底1 f0126/f0130/f0135）里，
            // 队友槽2/3/4 状态全是 Alive、只是没有省略号 —— 与 11-22 16:50 那次误触发
            // 的画面特征（队1=活 我2=活 队3=活 队4=死）完全一样。
            // 也就是说「队友死活 + 省略号」这两个信号在正例和误例上无法区分，
            // 加这条判据会把真兜底一起挡掉（实测回放 5 个场景掉了 2 个）。

            // 队友兜底时，省略号同样只出现在队友那一格——只看省略号分不清是谁兜底。
            // 单人视角（底部有「自己」标签 + 两侧无翻页箭头）由 Analyze 每帧算出（r.SoloView），
            // 这里并进判据，把「队友兜底」挡掉。RequireSoloView=false 可退回老行为。
            bool soloOk = !_cfg.RequireSoloView || r.SoloView;

            // 干员部署/选人界面：顶部仍有「回合 N」，但左侧是干员头像、底部是部署栏。
            // 这种界面的头像框外有场景高光，会被省略号判据当成三个点（11-22 19:11 两次误触发）。
            // 用「LEVEL」文字模板 NCC 识别，命中就整帧不判兜底。RequireNotDeploy=false 可关掉。
            bool deployOk = !_cfg.RequireNotDeploy || !r.IsDeployScreen;

            // 必须处于 P1 战斗态（顶部有橙色计数框），不能是 P2 休息态。
            // 实测依据：6 个金标准正例（真兜底/团灭）全部在 P1，暖色 0.044~0.053；
            // 11-22 部署界面、12-01 队伍面板两次误触发都在 P2，暖色严格 0.000。
            // RequireBattlePhase=false 可关掉。
            bool phaseOk = !_cfg.RequireBattlePhase || r.InBattlePhase;

            bool soloCond = coopOk && onlyMeFighting && soloOk && deployOk && phaseOk;
            if (soloCond)
            {
                if (_ellipsisSince < 0) _ellipsisSince = nowMs;
            }
            else
            {
                _ellipsisSince = -1;
            }
            // 连续成立 EllipsisHoldMs（1500ms）才触发
            bool soloHeld = _ellipsisSince >= 0 && (nowMs - _ellipsisSince) >= _cfg.EllipsisHoldMs;

            if (Mode == Track.None && soloHeld)
            {
                ev.RainOn = true;
                Mode = Track.Rain;
                _modeSince = nowMs;
                LastReason = "联防阶段 + 只有我在战斗（我兜底）";
                return ev;
            }

            // 说明：原来这里还有一条「三人死 + 我活 → 雨爱」的规则，实测会误触发
            // （槽位偶发判死就响），按需求已删——雨爱只在我兜底（省略号只在我在的那格）时放。

            if (Mode == Track.Rain && _cfg.StopRainOnRevive && !teammatesAllDead)
            {
                ev.RainOff = true; Mode = Track.None; LastReason = "队友回归";
            }
            return ev;
        }

        void StopAll(EngineEvents ev)
        {
            if (Mode == Track.Rain) ev.RainOff = true;
            if (Mode == Track.Guanyu) ev.GuanyuOff = true;
            Mode = Track.None;
        }

        /// <summary>
        /// 把这一帧的 MyIndex 放进投票窗口，用众数更新 _meIndex。
        /// 窗口未满时用已有的多数；众数并列时沿用上一次结论（不来回跳）。
        /// MeIndexSmoothFrames = 0 时退化成「直接用当前帧」。
        /// 注意：候选范围是「槽位编号」而不是「窗口长度」，两者数值上可能差很远。
        /// </summary>
        void SmoothMeIndex(int idx, int slotCount)
        {
            if (_meHist.Length == 0) { _meIndex = idx; return; }   // 平滑关掉

            _meHist[_meHistPos] = idx;
            _meHistPos = (_meHistPos + 1) % _meHist.Length;
            if (_meHistLen < _meHist.Length) _meHistLen++;

            // 统计窗口内各槽出现次数。上界用真实槽位数，别用窗口长度。
            int best = -1, bestCount = 0;
            for (int cand = 0; cand < slotCount; cand++)
            {
                int cnt = 0;
                for (int k = 0; k < _meHistLen; k++) if (_meHist[k] == cand) cnt++;
                if (cnt == 0) continue;
                if (cnt > bestCount) { best = cand; bestCount = cnt; }
            }
            if (best < 0) return;

            // 众数并列时沿用上一次的结论，避免来回跳
            if (_meIndex >= 0)
            {
                int oldCount = 0;
                for (int k = 0; k < _meHistLen; k++) if (_meHist[k] == _meIndex) oldCount++;
                if (oldCount == bestCount) return;
            }
            _meIndex = best;
        }

        public void ForceReset()
        {
            Mode = Track.None;
            for (int i = 0; i < _deb.Length; i++) _deb[i].Reset();
            // 换局/重连后「我」的位置可能变了，清空投票窗口重新积累
            _meHistLen = 0; _meHistPos = 0; _meIndex = -1;
        }
    }
}
