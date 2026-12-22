// ToastForm.cs —— 桌面浮层提示（游戏窗口不在前台时显示）
// 关键设计：
//   1. WS_EX_NOACTIVATE (0x08000000)：显示时不抢焦点，不会让游戏窗口失焦
//   2. WS_EX_TRANSPARENT (0x00000020)：鼠标点击穿透，不挡游戏操作
//   3. TopMost：浮在游戏画面之上
//   4. ShowWithoutActivation：Form.Show 也不激活
// 这三点缺一不可，否则浮层自己会导致游戏失焦，反而让程序抓不到帧。
using System;
using System.Drawing;
using System.Windows.Forms;

namespace AkRain
{
    public class ToastForm : Form
    {
        readonly Label _text;
        bool _shown;

        public ToastForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(40, 40, 40);
            Opacity = 0.88;
            // 不抢焦点：Form 层面也要关掉
            SetStyle(ControlStyles.Selectable, false);

            _text = new Label();
            _text.AutoSize = false;
            _text.Dock = DockStyle.Fill;
            _text.TextAlign = ContentAlignment.MiddleCenter;
            _text.ForeColor = Color.FromArgb(255, 210, 90);
            _text.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            _text.Text = "⚠ 游戏窗口不在前台，识别已暂停";
            Controls.Add(_text);

            Size = new Size(340, 44);
            Visible = false;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000020;   // WS_EX_TRANSPARENT
                return cp;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(b, ClientRectangle);
            using (Pen p = new Pen(Color.FromArgb(255, 170, 40), 2))
                e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        /// <summary>
        /// 显示在屏幕左上角。
        /// 注意：游戏左上角是「退出按钮 + ESC + 终极模拟」区域，浮层会压在上面，
        /// 所以横向从 x=8 起、纵向 y=8，宽度 340 —— 会盖住退出钮左半部分，但不影响点击
        /// （WS_EX_TRANSPARENT 已让鼠标穿透）。
        /// </summary>
        public void ShowAtCorner(string msg)
        {
            if (msg != null) _text.Text = msg;
            try
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Left + 8, wa.Top + 8);
            }
            catch
            {
                Location = new Point(8, 8);
            }
            if (!_shown)
            {
                _shown = true;
                Visible = true;
            }
        }

        public void HideToast()
        {
            if (_shown)
            {
                _shown = false;
                Visible = false;
            }
        }
    }
}
