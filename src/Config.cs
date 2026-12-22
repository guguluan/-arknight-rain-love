// Config.cs —— 配置文件（config.json）。缺文件时自动生成一份带注释含义的默认值。
using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace AkRain
{
    public class AudioConfig
    {
        public string Rain = "music/rain.mp3";
        public string Guanyu = "music/guanyu.mp3";
        public double Volume = 0.80;
        public int FadeMs = 900;
        public bool Loop = true;
    }

    public class AppConfig
    {
        /// <summary>配置版本。软件升级改动了默认阈值时，旧配置里的阈值会被重置成新默认值。</summary>
        public int ConfigVersion = 0;
        public string WindowTitle = "明日方舟";
        public int Fps = 10;
        public int DebounceMs = 400;
        public int OutOfBattleMs = 2500;
        /// <summary>最后一次「场上有活人」之后的多久内才允许判团灭。防止大厅/加载界面全灰被误判。</summary>
        public int AllDeadGraceMs = 120000;
        public bool StopRainOnRevive = false;
        public bool Verbose = false;
        /// <summary>
        /// 游戏窗口失焦时是否显示桌面浮层 / 托盘变色提示。
        /// false = 完全不提示（等价 v20 之前的行为，可用作回滚开关）。
        /// 浮层用 WS_EX_NOACTIVATE + WS_EX_TRANSPARENT 保证不抢焦点、鼠标点击穿透。
        /// </summary>
        public bool ShowFocusHint = true;
        /// <summary>窗口不在前台时是否仍尝试 PrintWindow。游戏窗口（D3D）通常拿不到，且每次分配 16MB，默认关。</summary>
        public bool AllowBackgroundPrintWindow = false;

        public List<Roi> SlotBoxes = new List<Roi>();
        public Roi RoundRoi = new Roi();
        /// <summary>屏幕中央「联防阶段」文字所在区域（与内置模板裁剪范围一致）。</summary>
        public Roi CoopRoi = new Roi();
        /// <summary>与「联防阶段」文字模板的 NCC 相似度门槛。实测真横幅 0.72~0.83，其他画面 ≤0.26。</summary>
        public double CoopNccMin = 0.60;
        /// <summary>旧的颜色统计量（保留参考，已不参与判定）。</summary>
        public double CoopDarkFrac = 0.45;
        public double CoopOrangeFrac = 0.09;
        public double CoopRowFrac = 0.50;
        /// <summary>
        /// 检测到【联防阶段】横幅后，只在这个窗口内判断「本人单人兜底」。
        /// 窗内满足短稳定即放雨爱；窗过期未满足则本轮不再触发，直到下一次横幅出现。
        /// </summary>
        public int CoopPhaseWindowMs = 240000;
        /// <summary>横幅从画面消失后，最多还能触发多久（毫秒）。防止横幅早没了还在放。</summary>
        public int CoopGraceAfterGoneMs = 999999;
        /// <summary>是否要求「先检测到协防阶段」才允许触发雨爱。</summary>
        public bool RequireCoopPhase = true;
        /// <summary>是否启用「四人团灭 → 关羽之歌」。</summary>
        public bool EnableGuanyu = true;
        /// <summary>关羽之歌固定播放时长（毫秒），播完自动停，不受回合/退出影响。</summary>
        public int GuanyuPlayMs = 15000;
        /// <summary>底部中央「自己」标签区域。</summary>
        public Roi SelfLabelRoi = new Roi(0.385, 0.848, 0.175, 0.052);
        /// <summary>底部左右翻页箭头区域（兜底时不存在）。</summary>
        public Roi ArrowLeftRoi = new Roi(0.308, 0.836, 0.055, 0.056);
        public Roi ArrowRightRoi = new Roi(0.648, 0.836, 0.055, 0.056);
        /// <summary>「自己」标签的亮像素占比门槛。</summary>
        public double SelfLabelMinBright = 0.02;
        /// <summary>箭头区域亮像素占比低于它 = 没有箭头。</summary>
        /// <remarks>
        /// 原值 0.05 会误判：frames/t 有 9 帧本应是队友视角，箭头读数 0.023~0.049 落在门槛以下，
        /// 被判成「无箭头」→ SoloView 误判为 true。
        ///
        /// 全量统计（700+ 帧）箭头分布：
        ///   0.000        319 帧（真兜底场景 gold/lm/dense 共 51 帧，全部严格 = 0.000，无一例外）
        ///   0.001~0.006   15 帧（接近零的噪声）
        ///   0.014~0.049   17 帧（灰区，含那 9 帧误判）
        ///   0.059 以上    明确有箭头
        ///
        /// 真兜底恒为 0.000，而误判帧最低也有 0.023，两者不重叠。
        /// 取 0.010：距误判下沿（0.023）留 2.3 倍余量，同时远高于噪声（0.006）且远高于真兜底的 0.000。
        /// </remarks>
        public double ArrowMaxBright = 0.010;
        /// <summary>
        /// 是否把「单人视角」（底部有「自己」标签 + 两侧无翻页箭头）并进兜底判据。
        /// 关掉 = 退回 11-11 21:39 老行为（只看省略号，队友兜底会误触发）。
        /// </summary>
        public bool RequireSoloView = true;
        /// <summary>
        /// 底部「LEVEL」文字区（干员部署/选人界面才有）。用于排除部署界面。
        /// 实机 2560x1600 实测：x=365 y=1300 150x40。
        /// </summary>
        public Roi DeployRoi = new Roi(365.0 / 2560.0, 1300.0 / 1600.0, 150.0 / 2560.0, 40.0 / 1600.0);
        /// <summary>与「LEVEL」模板的 NCC 门槛，达到即认为是部署界面。</summary>
        public double DeployNccMin = 0.55;
        /// <summary>
        /// 是否在部署/选人界面时禁止触发雨爱。
        /// 这个界面出现在战斗进行中（顶部还有「回合 N」），但左侧是干员头像不是队友血条，
        /// 省略号判据会被场景高光骗到 —— 11-22 19:11 两次误触发就是这么来的。
        /// </summary>
        public bool RequireNotDeploy = true;
        /// <summary>
        /// 顶部「回合计数块」区域。用来区分 P1(战斗) 和 P2(休息)。
        /// 实机 2560x1600 实测：x=1255 y=25 250x75。
        /// P1 战斗：橙色边框 + 白色「0/43」计数
        /// P2 休息：青绿色「休息一下」按钮或纯暗
        /// </summary>
        public Roi PhaseRoi = new Roi(1255.0 / 2560.0, 25.0 / 1600.0, 250.0 / 2560.0, 75.0 / 1600.0);
        /// <summary>
        /// 计数块里「暖色（橙/黄）」像素占比门槛。达到 = 处于 P1 战斗态。
        /// 实测：真战斗 0.044~0.053，P2 休息态两个误触发界面都是 0.000。
        /// </summary>
        public double PhaseWarmMin = 0.02;
        /// <summary>
        /// 是否要求「处于 P1 战斗态」才允许触发雨爱。
        /// 关键依据：真正的本人兜底（6 个正例金标准）全部发生在 P1 战斗态，
        /// 而 11-22 部署界面、12-01 队伍面板两次误触发都在 P2 休息态。
        /// 对比度：正例暖色 ≥0.044，误例严格 0.000，阈值 0.02 两边余量都充足。
        /// </summary>
        public bool RequireBattlePhase = true;
        /// <summary>
        /// 是否把「已阵亡格子」上的省略号标记排除掉。
        /// 人已死不该有「可操作」标记，同时有两者说明是误识别。
        /// 12-04 23:32 那次误触发：干员详情面板（「盐坨子炮」）的白字压进槽位 ROI，
        /// 槽1 同时被判 Dead 和 省略号=True（8248 点），导致误放雨爱。
        /// 已验证 3 个真兜底正例的触发格全是 Alive，排除死格不影响正例。
        /// </summary>
        public bool IgnoreEllipsisOnDead = true;
        /// <summary>
        /// 只承认「已确认存活(Alive)」格子上的省略号；Unknown 格上的不算。
        /// 12-12 21:44 误触发：干员详情面板（凛御银灰）压在槽位 ROI 上，
        /// 槽3 被判 Unknown（框线 0.35，识别失败）却又测出 10289 点的「省略号」（实为面板白字），
        /// 于是「省略号=1 且在我格」成立 → 队友兜底时误放雨爱。
        /// 已验证 3 个真兜底正例（f0126/f0099/a2）的触发格全是 Alive，只认 Alive 不误伤。
        /// </summary>
        public bool RequireAliveForEllipsis = true;
        /// <summary>
        /// 「我在哪一格」的平滑窗口帧数。0 = 不平滑（直接用单帧识别结果，老行为）。
        /// </summary>
        /// <remarks>
        /// 背景：兜底判据依赖 _meIndex 判断省略号归属，但 MyIndex 在帧间会跳变。
        /// 实测团灭过渡帧（frames/vtest/团灭 f0126/f0128/f0130/f0132）依次为 0 → 2 → 3 → 0，
        /// 每个值都是「稳定的错误」而不是噪声尖峰，所以延迟确认没用，必须投票。
        ///
        /// 规则：只把 MyIndex >= 0 的帧喂进窗口（-1 = 未识别，不参与投票，免得把结果拖偏）；
        /// 取窗口内众数；众数并列时沿用上一次的结论。
        /// 代价：真实换位（玩家真的从槽1 换到槽2）要等窗口填满才跟上，约 N 帧延迟。
        /// 默认 5（10fps 下约 0.5 秒），足够压住过渡帧抖动，又不至于跟不上真实换位。
        /// </remarks>
        public int MeIndexSmoothFrames = 5;
        public SlotThresholds Thresholds = new SlotThresholds();

        public int RoundCellDelta = 30;
        public int RoundMinChangedCells = 5;
        public int RoundStableMs = 600;
        /// <summary>联防窗口内，兜底条件连续成立这么久就放（毫秒）。缩短触发延迟。</summary>
        /// <remarks>
        /// 11-11 基线是 1500，实机观感晚约 1 秒，现下调到 400。
        ///
        /// 【回放口径说明，别再踩坑】
        /// frames/vtest 是 1fps 抽帧（已核对：本人兜底1 共 324 帧 / 视频 323.96 秒）。
        /// --replay 的 step 是人为施加的时间轴，不是视频真实时间，每帧推进约 step（repeat=1 时
        /// Analyze 与 Update 各加一次 step/2，合计 step）。
        /// 因此：
        ///   --replay 目录 1000 1  -> 1000ms/帧，任何 &lt;1000 的门槛都塌缩成「1 帧即触发」，分辨不出差异；
        ///   --replay 目录 50   1  -> 100ms/帧，但此时 1fps 画面被拉伸，1200 及以上反而攒不够时长、不触发；
        ///   --replay 目录 100  1  -> 200ms/帧，是既有分辨力又能全部触发的档，扫描用它。
        /// 在 200ms/帧口径下实测：300~1500 全部零误触发，触发时刻随门槛单调提前
        /// （兜底1：1500→28300ms，400→25900ms），据此定 400。
        /// 折算实机：真实帧率 10fps，(1500-400)ms 约提前 1.1 秒，与「晚约 1 秒」的症状吻合。
        /// 实机若仍有偏差，再用 --diag 记录实测耗时微调，不要只看回放。
        /// </remarks>
        public int EllipsisHoldMs = 400;
        /// <summary>触发后至少播放这么久，避免被一次误判的"回合切换"立刻掐掉。</summary>
        public int MinimumPlayMs = 4000;

        public AudioConfig Audio = new AudioConfig();

        public static AppConfig CreateDefault()
        {
            AppConfig c = new AppConfig();
            c.ConfigVersion = 19;
            // 左栏 4 格 = 团队 4 名玩家。实机 2560x1600 像素实测：
            // 首格 y=355，格高 141，间隔 168（355/523/691/859），左边 x=40，右边 x=190。
            // 坐标相对「游戏客户区」，窗口化也能用。
            for (int k = 0; k < 4; k++)
                c.SlotBoxes.Add(new Roi(0.0130, (355.0 + k * 168.0) / 1600.0, 0.0620, 0.0881));
            // 回合区只框「回合 N」文字本身：下面那条进度条每帧都在动，会把切换判据打成筛子。
            c.RoundRoi = new Roi(0.315, 0.022, 0.100, 0.030);
            // 「联防阶段」四个字所在区域（与内置模板裁剪范围 900x200 @ (830,650) 完全一致）
            c.CoopRoi = new Roi(830.0 / 2560.0, 650.0 / 1600.0, 900.0 / 2560.0, 200.0 / 1600.0);
            return c;
        }

        public static AppConfig Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = 4 * 1024 * 1024;
                    AppConfig c = js.Deserialize<AppConfig>(json);
                    if (c != null)
                    {
                        if (c.SlotBoxes == null || c.SlotBoxes.Count == 0) c.SlotBoxes = CreateDefault().SlotBoxes;
                        if (c.RoundRoi == null) c.RoundRoi = CreateDefault().RoundRoi;
                        // 旧配置里固化的阈值会盖掉代码里的新默认值，升级时直接重置
                        if (c.ConfigVersion < 5)
                        {
                            AppConfig d5 = CreateDefault();
                            c.Thresholds = new SlotThresholds();
                            c.RoundRoi = d5.RoundRoi;
                            c.RoundMinChangedCells = d5.RoundMinChangedCells;
                            c.RoundStableMs = d5.RoundStableMs;
                            c.MinimumPlayMs = d5.MinimumPlayMs;
                            c.CoopRoi = d5.CoopRoi;
                            c.CoopDarkFrac = d5.CoopDarkFrac;
                            c.CoopPhaseWindowMs = d5.CoopPhaseWindowMs;
                            c.RequireCoopPhase = d5.RequireCoopPhase;
                            c.EllipsisHoldMs = d5.EllipsisHoldMs;
                            c.ConfigVersion = 6;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v5（不再固化阈值）");
                        }
                        if (c.ConfigVersion < 6)
                        {
                            c.EnableGuanyu = true;   // v6 起默认启用「四人团灭 → 关羽」
                            c.ConfigVersion = 6;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v6（启用关羽之歌）");
                        }
                        // 回退到 11-11 21:39 版本：配置统一重建为默认值
                        if (c.ConfigVersion < 7)
                        {
                            AppConfig d = CreateDefault();
                            c.SlotBoxes = d.SlotBoxes;
                            c.EllipsisHoldMs = d.EllipsisHoldMs;
                            c.CoopPhaseWindowMs = d.CoopPhaseWindowMs;
                            c.ConfigVersion = 7;
                            c.Save(path);
                        }
                        // v8：联防横幅改成「认字」（模板 NCC），ROI/门槛全部重建
                        if (c.ConfigVersion < 8)
                        {
                            AppConfig d8 = CreateDefault();
                            c.CoopRoi = d8.CoopRoi;
                            c.CoopNccMin = d8.CoopNccMin;
                            c.CoopPhaseWindowMs = d8.CoopPhaseWindowMs;
                            c.EllipsisHoldMs = d8.EllipsisHoldMs;
                            c.ConfigVersion = 8;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v8（联防阶段改为文字模板识别）");
                        }
                        // v9：关羽之歌固定播 15 秒后结束
                        if (c.ConfigVersion < 9)
                        {
                            AppConfig d9 = CreateDefault();
                            c.GuanyuPlayMs = d9.GuanyuPlayMs;
                            c.ConfigVersion = 10;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v9（关羽之歌播 15 秒）");
                        }
                        // v11：兜底判据并入「单人视角」（有「自己」标签 + 两侧无箭头），
                        //      解决队友兜底误触发。旧配置读进来默认开启。
                        if (c.ConfigVersion < 11)
                        {
                            AppConfig d11 = CreateDefault();
                            c.SelfLabelRoi = d11.SelfLabelRoi;
                            c.ArrowLeftRoi = d11.ArrowLeftRoi;
                            c.ArrowRightRoi = d11.ArrowRightRoi;
                            c.SelfLabelMinBright = d11.SelfLabelMinBright;
                            c.ArrowMaxBright = d11.ArrowMaxBright;
                            c.RequireSoloView = d11.RequireSoloView;
                            c.ConfigVersion = 11;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v11（兜底判据并入单人视角）");
                        }
                        // v12：触发延迟 1500 → 400。
                        // 依据见 EllipsisHoldMs 的 remarks（200ms/帧口径下 300~1500 全零误触发，
                        // 触发时刻随门槛单调提前，折算实机约提前 1.1 秒）。
                        if (c.ConfigVersion < 12)
                        {
                            AppConfig d12 = CreateDefault();
                            c.EllipsisHoldMs = d12.EllipsisHoldMs;
                            c.ConfigVersion = 12;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v12（触发延迟 1500 → 400ms）");
                        }
                        // v13：ArrowMaxBright 0.05 → 0.01。
                        // 0.05 会把箭头读数 0.023~0.049 的队友视角帧误判成单人视角（frames/t 实测 9 帧）。
                        // 真兜底场景箭头恒为 0.000，压到 0.01 既排除误判又不动真兜底。
                        if (c.ConfigVersion < 13)
                        {
                            AppConfig d13 = CreateDefault();
                            c.ArrowMaxBright = d13.ArrowMaxBright;
                            c.ConfigVersion = 13;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v13（箭头门槛 0.05 → 0.01）");
                        }
                        // v14：MyIndex 平滑（投票），修团灭过渡帧 MyIndex 乱跳导致的误判。
                        if (c.ConfigVersion < 14)
                        {
                            AppConfig d14 = CreateDefault();
                            c.MeIndexSmoothFrames = d14.MeIndexSmoothFrames;
                            c.ConfigVersion = 14;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v14（MyIndex 平滑投票）");
                        }
                        // v15：排除「干员部署/选人界面」。
                        // 那个界面在战斗进行中也会出现（顶部仍有「回合 N」），左侧是干员头像、
                        // 底部有「LEVEL」部署栏；头像框外的场景高光会被省略号判据当成三个点，
                        // 导致 11-22 19:11 误触发雨爱。用「LEVEL」模板 NCC 识别并排除。
                        if (c.ConfigVersion < 15)
                        {
                            AppConfig d15 = CreateDefault();
                            c.DeployRoi = d15.DeployRoi;
                            c.DeployNccMin = d15.DeployNccMin;
                            c.RequireNotDeploy = d15.RequireNotDeploy;
                            c.ConfigVersion = 15;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v15（排除部署/选人界面）");
                        }
                        // v16：P1(战斗) / P2(休息) 判定。
                        // 顶部回合计数块：P1 是橙色「0/43」，P2 是青绿「休息一下」。
                        // 6 个金标准正例全在 P1（暖色 0.044~0.053），
                        // 11-22 部署界面、12-01 队伍面板两次误触发都在 P2（暖色 0.000）。
                        if (c.ConfigVersion < 16)
                        {
                            AppConfig d16 = CreateDefault();
                            c.PhaseRoi = d16.PhaseRoi;
                            c.PhaseWarmMin = d16.PhaseWarmMin;
                            c.RequireBattlePhase = d16.RequireBattlePhase;
                            c.ConfigVersion = 16;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v16（区分 P1战斗 / P2休息）");
                        }
                        // v17：死格上的省略号不再算数。
                        // 干员详情面板等 UI 压在槽位上时，会同时被判 Dead 和 省略号=True，
                        // 导致「只有我在战斗」误成立（12-04 23:32 误触发）。
                        if (c.ConfigVersion < 17)
                        {
                            AppConfig d17 = CreateDefault();
                            c.IgnoreEllipsisOnDead = d17.IgnoreEllipsisOnDead;
                            c.ConfigVersion = 17;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v17（死格不算省略号）");
                        }
                        // v19：只承认 Alive 格上的省略号（Unknown 格的不算）。
                        // 干员详情面板压在槽位 ROI 上时，格子会被判 Unknown 却测出大量
                        // 「省略号」点（实为面板白字），导致队友兜底时误放雨爱（12-12 21:44）。
                        if (c.ConfigVersion < 19)
                        {
                            AppConfig d19 = CreateDefault();
                            c.RequireAliveForEllipsis = d19.RequireAliveForEllipsis;
                            c.ConfigVersion = 19;
                            c.Save(path);
                            Console.WriteLine("[config] 配置已升级到 v19（只认 Alive 格的省略号）");
                        }
                        if (c.Thresholds == null) c.Thresholds = new SlotThresholds();
                        if (c.Audio == null) c.Audio = new AudioConfig();
                        if (c.Fps < 1 || c.Fps > 60) c.Fps = 10;
                        return c;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[config] 解析失败，使用默认值：" + ex.Message);
            }
            AppConfig def = CreateDefault();
            try { def.Save(path); } catch { }
            return def;
        }

        public void Save(string path)
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                // 阈值不写进配置文件：否则以后改了代码默认值会被旧配置冻结住（踩过好几次）。
                // 想手工覆盖的话，自己往 config.json 里加一段 "Thresholds": {...} 即可。
                SlotThresholds keep = this.Thresholds;
                this.Thresholds = null;
                string json = js.Serialize(this);
                this.Thresholds = keep;
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[config] 保存失败：" + ex.Message);
            }
        }
    }
}
