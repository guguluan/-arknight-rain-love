// MainForm.cs —— 主窗口。有任务栏图标、有状态面板，不是只躲在托盘里。
using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AkRain
{
    public class MainForm : Form
    {
        readonly Monitor _mon;
        readonly string _baseDir;
        NotifyIcon _icon;
        readonly System.Windows.Forms.Timer _tick;
        EventWaitHandle _quitEvent;

        Label _status;
        Label _track;
        Label _meta;
        Panel[] _slotBoxes;
        Label[] _slotName;
        Label[] _slotState;
        ListBox _log;
        bool _reallyQuit;
        ToastForm _toast;
        bool _wasOutOfFocus;
        readonly bool _focusHintOn;

        public MainForm(AppConfig cfg, string baseDir)
        {
            _baseDir = baseDir;
            _focusHintOn = cfg.ShowFocusHint;
            _mon = new Monitor(cfg, baseDir);

            // 标题里绝不能出现「明日方舟」——程序按标题关键字找游戏窗口，
            // 自己的窗口若含同样关键字，游戏不在前台时会有概率锁到自己（12-13 21:39 踩过）。
            // 虽然 WindowFinder.Find 已按进程 ID 排除自身，这里再从标题层面规避一次。
            Text = "ak-rain 雨爱播放器 v20";
            ClientSize = new Size(660, 470);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(560, 420);
            Font = new Font("Microsoft YaHei UI", 9F);

            // ---- 顶部状态 ----
            _status = new Label();
            _status.Text = "启动中…";
            _status.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
            _status.SetBounds(16, 12, 620, 40);
            Controls.Add(_status);

            _track = new Label();
            _track.Text = "当前曲目：静音";
            _track.Font = new Font("Microsoft YaHei UI", 10F);
            _track.SetBounds(18, 54, 300, 22);
            Controls.Add(_track);

            _meta = new Label();
            _meta.Text = "";
            _meta.ForeColor = Color.DimGray;
            _meta.SetBounds(330, 54, 200, 22);
            _meta.TextAlign = ContentAlignment.TopRight;
            Controls.Add(_meta);

            // ---- 四个槽位（团队 4 名玩家；点一下 = 手动指定我在这一格）----
            _slotBoxes = new Panel[4];
            _slotName = new Label[4];
            _slotState = new Label[4];
            for (int i = 0; i < 4; i++)
            {
                Panel box = new Panel();
                box.SetBounds(16 + i * 156, 86, 148, 84);
                box.BorderStyle = BorderStyle.FixedSingle;
                box.BackColor = Color.FromArgb(245, 245, 245);
                box.Cursor = Cursors.Hand;
                int idx = i;
                box.Click += delegate { OnSlotClicked(idx); };

                Label nm = new Label();
                nm.Text = "玩家" + (i + 1);
                nm.SetBounds(6, 4, 136, 20);
                nm.ForeColor = Color.DimGray;
                nm.Cursor = Cursors.Hand;
                nm.Click += delegate { OnSlotClicked(idx); };
                box.Controls.Add(nm);

                Label st = new Label();
                st.Text = "—";
                st.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
                st.SetBounds(6, 26, 136, 46);
                st.TextAlign = ContentAlignment.MiddleCenter;
                st.Cursor = Cursors.Hand;
                st.Click += delegate { OnSlotClicked(idx); };
                box.Controls.Add(st);

                Controls.Add(box);
                _slotBoxes[i] = box;
                _slotName[i] = nm;
                _slotState[i] = st;
            }

            // ---- 事件日志 ----
            Label logTitle = new Label();
            logTitle.Text = "事件";
            logTitle.ForeColor = Color.DimGray;
            logTitle.SetBounds(18, 180, 200, 20);
            Controls.Add(logTitle);

            _log = new ListBox();
            _log.SetBounds(16, 202, 628, 190);
            _log.HorizontalScrollbar = true;
            Controls.Add(_log);

            // ---- 底部按钮 ----
            Button bLog = MakeButton("打开日志", 16, 94);
            bLog.Click += delegate { OpenPath(Log.Path_); };
            Button bCfg = MakeButton("打开配置", 116, 94);
            bCfg.Click += delegate { OpenPath(System.IO.Path.Combine(baseDir, "config.json")); };
            Button bMusic = MakeButton("音乐文件夹", 216, 94);
            bMusic.Click += delegate { OpenPath(System.IO.Path.Combine(baseDir, "music")); };
            Button bTray = MakeButton("收进托盘", 316, 100);
            bTray.Click += delegate { HideToTray(); };
            Button bQuit = MakeButton("退出", 428, 94);
            bQuit.Click += delegate { Quit(); };

            // 托盘图标不在启动时创建 —— 只有「收进托盘」时才出现。
            // 这样：看得见窗口 = 没有托盘图标，不会让人以为"没启动"。

            // ---- 定时刷新界面 ----
            _tick = new System.Windows.Forms.Timer();
            _tick.Interval = 500;
            _tick.Tick += delegate { Refresh_(); };
            _tick.Start();

            // 桌面浮层（游戏窗口不在前台时提示）。延迟创建，避免影响启动。
            // ShowFocusHint=false 时完全不建，等于退回 v19 行为。
            if (_focusHintOn)
            {
                try { _toast = new ToastForm(); }
                catch (Exception ex) { Log.Error("toast init", ex); _toast = null; }
            }

            _mon.Start();
            _log.Items.Add(Label() + " 已启动，等待游戏窗口…");
            Log.Write("[ui] 窗口构建完成");

            // 让 `ak-rain --quit` 能优雅地关掉这个实例
            try
            {
                _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\ak-rain-quit");
                Thread th = new Thread(delegate()
                {
                    try
                    {
                        _quitEvent.WaitOne();
                        BeginInvoke(new Action(Quit));
                    }
                    catch { }
                });
                th.IsBackground = true;
                th.Start();

                WatchEvent("Local\\ak-rain-play-rain", delegate { _mon.ForcePlay(Track.Rain); });
                WatchEvent("Local\\ak-rain-play-guanyu", delegate { _mon.ForcePlay(Track.Guanyu); });
                WatchEvent("Local\\ak-rain-play-stop", delegate { _mon.ForceStop(); });
            }
            catch { }
        }

        /// <summary>监听一个命名事件，被 Set 时在 UI 线程执行 action。</summary>
        void WatchEvent(string name, Action action)
        {
            try
            {
                EventWaitHandle ev = new EventWaitHandle(false, EventResetMode.AutoReset, name);
                Thread t = new Thread(delegate()
                {
                    while (true)
                    {
                        try
                        {
                            ev.WaitOne();
                            BeginInvoke(action);
                        }
                        catch { return; }
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            catch { }
        }

        Button MakeButton(string text, int x, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, 402, w, 30);
            Controls.Add(b);
            return b;
        }

        static string Label() { return DateTime.Now.ToString("HH:mm:ss"); }

        void OpenPath(string path)
        {
            try
            {
                if (System.IO.File.Exists(path) || System.IO.Directory.Exists(path))
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
                else
                    _log.Items.Add(Label() + " 找不到：" + path);
            }
            catch (Exception ex) { _log.Items.Add(Label() + " 打开失败：" + ex.Message); }
        }

        void HideToTray()
        {
            if (_icon == null)
            {
                _icon = new NotifyIcon();
                _icon.Icon = SystemIcons.Application;
                _icon.Text = "ak-rain（右键退出）";
                ContextMenuStrip menu = new ContextMenuStrip();
                menu.Items.Add("显示窗口", null, delegate { ShowFromTray(); });
                menu.Items.Add("打开日志", null, delegate { OpenPath(Log.Path_); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("退出", null, delegate { Quit(); });
                _icon.ContextMenuStrip = menu;
                _icon.DoubleClick += delegate { ShowFromTray(); };
            }
            _icon.Visible = true;
            Hide();
            _icon.ShowBalloonTip(3000, "ak-rain",
                "已收进托盘。双击这里可以再打开窗口。", ToolTipIcon.Info);
        }

        void ShowFromTray()
        {
            if (_icon != null) _icon.Visible = false;   // 窗口回来了，图标就收起来
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        void Quit()
        {
            _reallyQuit = true;
            try { _tick.Stop(); } catch { }
            try { _mon.Stop(); } catch { }
            try { if (_toast != null) { _toast.HideToast(); _toast.Dispose(); _toast = null; } } catch { }
            try { if (_icon != null) { _icon.Visible = false; _icon.Dispose(); _icon = null; } } catch { }
            Log.Write("用户退出");
            Application.Exit();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Log.Write("[ui] 窗口已显示 handle=" + Handle.ToInt64().ToString("X"));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 点 X 就是真退出（用户会这么理解）；想留在后台请用「收进托盘」按钮
            if (!_reallyQuit && e.CloseReason == CloseReason.UserClosing)
            {
                _reallyQuit = true;
                try { _tick.Stop(); } catch { }
                try { _mon.Stop(); } catch { }
                try { if (_toast != null) { _toast.HideToast(); _toast.Dispose(); _toast = null; } } catch { }
                try { if (_icon != null) { _icon.Visible = false; _icon.Dispose(); _icon = null; } } catch { }
                Log.Write("用户关闭窗口，退出");
            }
            base.OnFormClosing(e);
        }

        void PushLog(string s)
        {
            _log.Items.Add(s);
            while (_log.Items.Count > 300) _log.Items.RemoveAt(0);
            _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
        }

        /// <summary>
        /// 游戏窗口失焦时给出醒目提示（桌面浮层 + 托盘图标变红 + 首次弹气泡）。
        /// 原因：程序只在游戏窗口位于前台时抓屏（实测后台抓帧不可行），
        /// 失焦期间完全无法判定，以前只在日志里记一行，实际玩的时候根本注意不到。
        /// </summary>
        void UpdateFocusHint(string statusText)
        {
            if (!_focusHintOn) return;
            bool outOfFocus = statusText != null && statusText.StartsWith("等待游戏回到前台");

            if (outOfFocus)
            {
                if (_toast != null)
                {
                    try { _toast.ShowAtCorner("⚠ 游戏窗口不在前台，识别已暂停"); } catch { }
                }
                // 托盘图标变红（仅当托盘图标存在时）
                if (_icon != null)
                {
                    try
                    {
                        _icon.Text = "ak-rain — 游戏窗口不在前台";
                        _icon.Icon = MakeDotIcon(Color.FromArgb(230, 60, 60));
                    }
                    catch { }
                }
                // 只在「刚失焦」时弹一次气泡，避免刷屏
                if (!_wasOutOfFocus && _icon != null)
                {
                    try
                    {
                        _icon.ShowBalloonTip(3000, "ak-rain",
                            "游戏窗口不在前台，识别已暂停。切回游戏即自动恢复。",
                            ToolTipIcon.Warning);
                    }
                    catch { }
                }
                _wasOutOfFocus = true;
            }
            else
            {
                if (_toast != null) { try { _toast.HideToast(); } catch { } }
                if (_icon != null)
                {
                    try
                    {
                        _icon.Text = "ak-rain（右键退出）";
                        _icon.Icon = MakeDotIcon(Color.FromArgb(60, 180, 90));
                    }
                    catch { }
                }
                _wasOutOfFocus = false;
            }
        }

        /// <summary>画一个纯色小圆点当托盘图标（绿=正常，红=失焦）。</summary>
        static Icon MakeDotIcon(Color c)
        {
            try
            {
                using (Bitmap bmp = new Bitmap(16, 16))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);
                        using (SolidBrush br = new SolidBrush(c))
                            g.FillEllipse(br, 1, 1, 13, 13);
                        using (Pen p = new Pen(Color.FromArgb(90, 0, 0, 0), 1))
                            g.DrawEllipse(p, 1, 1, 13, 13);
                    }
                    IntPtr hIcon = bmp.GetHicon();
                    return Icon.FromHandle(hIcon);
                }
            }
            catch { return SystemIcons.Application; }
        }

        void Refresh_()
        {
            string st = _mon.UiStatus;
            _status.Text = st;

            // ---- 失焦提示：桌面浮层 + 托盘图标变色 ----
            UpdateFocusHint(st);

            string ev = _mon.LastEvent;
            _track.Text = "当前曲目：" + (_mon.CurrentTrack == Track.None ? "静音" :
                          (_mon.CurrentTrack == Track.Rain ? "雨爱" : "关羽之歌"))
                          + (string.IsNullOrEmpty(ev) ? "" : "    " + ev);

            long ws = 0;
            try { ws = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576; } catch { }
            _meta.Text = string.Format("帧 {0}   内存 {1}MB", _mon.FramesTotal, ws);

            HudReading hr = _mon.LastReading;
            for (int i = 0; i < 4; i++)
            {
                if (hr == null || hr.Slots == null || i >= hr.Slots.Length)
                {
                    _slotState[i].Text = "—";
                    _slotBoxes[i].BackColor = Color.FromArgb(245, 245, 245);
                    _slotName[i].Text = "玩家" + (i + 1);
                    continue;
                }
                SlotReading s = hr.Slots[i];
                bool isMe = s.IsMe || (ManualMeSlot >= 0 && ManualMeSlot == i);
                _slotName[i].Text = isMe ? ("玩家" + (i + 1) + " ←我") : ("玩家" + (i + 1));
                if (s.State == SlotState.Alive)
                {
                    _slotState[i].Text = s.HasEllipsis ? "活·战斗" : "活";
                    _slotBoxes[i].BackColor = Color.FromArgb(220, 245, 225);
                }
                else if (s.State == SlotState.Dead)
                {
                    string k = s.Kind == DeathKind.Offline ? "掉线" :
                               (s.Kind == DeathKind.Left ? "已离开" :
                               (s.Kind == DeathKind.CrossEyes ? "阵亡" : "死"));
                    _slotState[i].Text = k;
                    _slotBoxes[i].BackColor = Color.FromArgb(250, 225, 225);
                }
                else
                {
                    _slotState[i].Text = "未知";
                    _slotBoxes[i].BackColor = Color.FromArgb(240, 240, 235);
                }
                // 手动指定「我」的格子加黄框提示
                _slotBoxes[i].BorderStyle = (ManualMeSlot == i) ? BorderStyle.Fixed3D : BorderStyle.FixedSingle;

                // 状态变化时记一条事件
                string key = i + ":" + s.State + ":" + s.Kind;
                if (_lastKey == null) _lastKey = new string[4];
                if (_lastKey[i] != key)
                {
                    _lastKey[i] = key;
                    if (s.State != SlotState.Unknown)
                        PushLog(Label() + "  玩家" + (i + 1) + " → " + _slotState[i].Text
                                + (isMe ? "（我）" : ""));
                }
            }
        }

        /// <summary>点某一格 = 手动指定「我」在这一格；再点一次取消。</summary>
        void OnSlotClicked(int idx)
        {
            if (ManualMeSlot == idx)
            {
                ManualMeSlot = -1;
                _mon.SetManualMe(-1);
                PushLog(Label() + "  取消手动指定");
            }
            else
            {
                ManualMeSlot = idx;
                _mon.SetManualMe(idx);
                PushLog(Label() + "  手动指定：玩家" + (idx + 1) + " 是我");
            }
        }

        int _lastKeyLen;

        string[] _lastKey;

        /// <summary>手动指定的「我」所在格（-1 = 由程序自动判断）。</summary>
        public static int ManualMeSlot = -1;
    }
}
