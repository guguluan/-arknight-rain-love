// Audio.cs —— 双轨播放（雨爱 / 关羽之歌）：淡入淡出、循环、交叉切换。
//
// 关键约束（实测踩出来的）：MCI 只能在 STA 线程且有消息循环的情况下打开音频设备，
// 在后台 MTA 线程上会报 ERR(266)「加载设备驱动时发生未知问题」。
// 所以这里起一个专用 STA 线程跑 Dispatcher，所有 MCI 调用都在它上面执行。
using System;
using System.Threading;
using System.Windows.Threading;

namespace AkRain
{
    /// <summary>专供 MCI 的 STA 线程 + 消息循环。</summary>
    sealed class MciHost
    {
        Dispatcher _disp;
        volatile bool _ok;

        public MciHost()
        {
            Thread t = new Thread(delegate()
            {
                _disp = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_disp));
                _ok = true;
                Dispatcher.Run();
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Name = "ak-rain-mci";
            t.Start();
            for (int i = 0; i < 200 && !_ok; i++) Thread.Sleep(10);
        }

        public void Invoke(Action a)
        {
            if (_disp == null) return;
            try { _disp.Invoke(a); } catch { }
        }

        public void BeginInvoke(Action a)
        {
            if (_disp == null) return;
            try { _disp.BeginInvoke(a); } catch { }
        }

        public DispatcherTimer NewTimer(TimeSpan interval, Action tick)
        {
            DispatcherTimer t = null;
            Invoke(delegate
            {
                t = new DispatcherTimer(DispatcherPriority.Render, _disp);
                t.Interval = interval;
                t.Tick += delegate { tick(); };
                t.Start();
            });
            return t;
        }
    }

    public class AudioEngine : IDisposable
    {
        public const string AL_R = "akrain_r";
        public const string AL_G = "akrain_g";

        readonly AudioConfig _cfg;
        readonly string _baseDir;
        readonly object _lock = new object();

        MciHost _host;
        DispatcherTimer _timer;
        bool _openedR, _openedG;
        bool _playingR, _playingG;
        double _volR, _volG;
        double _targetR, _targetG;
        Track _cur = Track.None;

        public Track Current { get { return _cur; } }
        public bool RainOpened { get { return _openedR; } }
        public bool GuanyuOpened { get { return _openedG; } }
        public int RainLengthMs { get; private set; }
        public int GuanyuLengthMs { get; private set; }

        public AudioEngine(AudioConfig cfg, string baseDir)
        {
            _cfg = cfg;
            _baseDir = baseDir;
        }

        public bool Start()
        {
            _host = new MciHost();
            _host.Invoke(delegate
            {
                string rain = Resolve(_cfg.Rain);
                string guanyu = Resolve(_cfg.Guanyu);

                if (rain == null) Log.Write("[audio] 找不到雨爱音频：" + _cfg.Rain);
                else
                {
                    string e = Mci.TryOpen(AL_R, rain);
                    if (e.StartsWith("ERR")) Log.Write("[audio] 雨爱打不开：" + e + "（MCI 只支持 wav/mp3，请转成 mp3）");
                    else { _openedR = true; RainLengthMs = Mci.LengthMs(AL_R); Mci.Volume(AL_R, 0); Log.Write("[audio] 雨爱已就绪 " + rain); }
                }

                if (guanyu == null) Log.Write("[audio] 找不到关羽之歌音频：" + _cfg.Guanyu);
                else
                {
                    string e = Mci.TryOpen(AL_G, guanyu);
                    if (e.StartsWith("ERR")) Log.Write("[audio] 关羽之歌打不开：" + e + "（MCI 只支持 wav/mp3，请转成 mp3）");
                    else { _openedG = true; GuanyuLengthMs = Mci.LengthMs(AL_G); Mci.Volume(AL_G, 0); Log.Write("[audio] 关羽之歌已就绪 " + guanyu); }
                }
            });

            _timer = _host.NewTimer(TimeSpan.FromMilliseconds(40), Tick);
            return _openedR || _openedG;
        }

        string Resolve(string rel)
        {
            if (string.IsNullOrEmpty(rel)) return null;
            string p = System.IO.Path.IsPathRooted(rel) ? rel : System.IO.Path.Combine(_baseDir, rel);
            return System.IO.File.Exists(p) ? System.IO.Path.GetFullPath(p) : null;
        }

        /// <summary>在 MCI 线程上跑：音量渐变 + 循环续播 + 到点停止。</summary>
        void Tick()
        {
            lock (_lock)
            {
                double step = 40.0 / Math.Max(80, _cfg.FadeMs);
                _volR = Approach(_volR, _targetR, step);
                _volG = Approach(_volG, _targetG, step);

                if (_openedR) Mci.Volume(AL_R, (int)Math.Round(_volR * 1000));
                if (_openedG) Mci.Volume(AL_G, (int)Math.Round(_volG * 1000));

                // 雨爱循环；关羽之歌只放一遍（由条件机 15 秒后停）
                if (_playingR && _openedR && Mci.Send("status " + AL_R + " mode") == "stopped")
                {
                    if (_targetR > 0) { Mci.SeekStart(AL_R); Mci.PlayOnce(AL_R); }
                    else _playingR = false;
                }
                if (_playingG && _openedG && Mci.Send("status " + AL_G + " mode") == "stopped")
                {
                    _playingG = false;   // 不续播
                }

                if (_playingR && _volR <= 0.001 && _targetR <= 0) { Mci.Stop(AL_R); _playingR = false; }
                if (_playingG && _volG <= 0.001 && _targetG <= 0) { Mci.Stop(AL_G); _playingG = false; }
            }
        }

        static double Approach(double v, double target, double step)
        {
            if (v < target) return Math.Min(target, v + step);
            if (v > target) return Math.Max(target, v - step);
            return v;
        }

        public void Play(Track t)
        {
            bool startR = false, startG = false;
            lock (_lock)
            {
                if (t == Track.Rain)
                {
                    if (!_openedR || _cur == Track.Rain) return;
                    _targetG = 0; _targetR = _cfg.Volume; _cur = Track.Rain;
                    startR = !_playingR;
                    if (startR) _playingR = true;
                    Log.Write("[audio] 雨爱 淡入");
                }
                else if (t == Track.Guanyu)
                {
                    if (!_openedG || _cur == Track.Guanyu) return;
                    _targetR = 0; _targetG = _cfg.Volume; _cur = Track.Guanyu;
                    startG = !_playingG;
                    if (startG) _playingG = true;
                    Log.Write("[audio] 关羽之歌 淡入");
                }
            }
            // MCI 必须在 STA 宿主线程上调用（后台线程会 ERR 266）
            if (startR) _host.BeginInvoke(delegate { Mci.SeekStart(AL_R); Mci.PlayOnce(AL_R); });
            if (startG) _host.BeginInvoke(delegate { Mci.SeekStart(AL_G); Mci.PlayOnce(AL_G); });
        }

        public void StopAll()
        {
            lock (_lock) { _targetR = 0; _targetG = 0; _cur = Track.None; }
        }

        /// <summary>查询某条轨道的 MCI 状态。别名是线程私有的，必须回到宿主线程去问。</summary>
        public string StatusOf(bool rain)
        {
            if (_host == null) return "no-host";
            string r = "";
            _host.Invoke(delegate { r = Mci.Send("status " + (rain ? AL_R : AL_G) + " mode"); });
            return r;
        }

        public void Dispose()
        {
            try { if (_host != null) _host.Invoke(delegate { Mci.Close(AL_R); Mci.Close(AL_G); }); } catch { }
            try { if (_timer != null) _timer.Stop(); } catch { }
        }
    }
}
