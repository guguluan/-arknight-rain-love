// Mci.cs —— 用 winmm 的 MCI 接口放音频。比 WPF MediaPlayer 土，但任何 Windows 都能用，
// 不依赖 Media Foundation（有些机器缺 Media Feature Pack，MediaPlayer 会直接 0xC00D11D2）。
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AkRain
{
    public static class Mci
    {
        [DllImport("winmm.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int mciSendStringW(string cmd, StringBuilder ret, int retLen, IntPtr hwnd);

        [DllImport("winmm.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool mciGetErrorStringW(int err, StringBuilder buf, int len);

        public static string Send(string cmd)
        {
            StringBuilder sb = new StringBuilder(512);
            int rc = mciSendStringW(cmd, sb, sb.Capacity, IntPtr.Zero);
            if (rc != 0)
            {
                StringBuilder err = new StringBuilder(256);
                mciGetErrorStringW(rc, err, err.Capacity);
                return "ERR(" + rc + "): " + err;
            }
            return sb.ToString().Trim();
        }

        public static string TryOpen(string alias, string path)
        {
            Close(alias);
            return Send("open \"" + path + "\" alias " + alias);
        }

        public static void Close(string alias)
        {
            Send("close " + alias);
        }

        /// <summary>返回毫秒；认不出来返回 -1。</summary>
        public static int LengthMs(string alias)
        {
            string r = Send("status " + alias + " length");
            int ms;
            if (r.StartsWith("ERR")) return -1;
            return int.TryParse(r, out ms) ? ms : -1;
        }

        public static void PlayLoop(string alias)
        {
            Send("play " + alias + " repeat");
        }

        public static void PlayOnce(string alias)
        {
            Send("play " + alias);
        }

        public static void Stop(string alias)
        {
            Send("stop " + alias);
        }

        /// <summary>0~1000。返回 false 表示这个驱动不支持软件音量（waveaudio 就不支持）。</summary>
        public static bool Volume(string alias, int v)
        {
            if (v < 0) v = 0;
            if (v > 1000) v = 1000;
            return !Send("setaudio " + alias + " volume to " + v).StartsWith("ERR");
        }

        public static void SeekStart(string alias)
        {
            Send("seek " + alias + " to start");
        }
    }
}
