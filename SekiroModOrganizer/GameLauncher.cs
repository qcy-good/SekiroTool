using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 两个页签共用的「启动游戏」与游戏运行状态：
    //   - 统一每 1 秒看一次 sekiro 进程；两页的按钮状态、存档页的"游戏运行中"提醒与退出收档都从这里拿状态
    //   - 启动前检查（已在运行 / 找不到 .me3 清单 / 找不到 me3.exe）只写这一份
    //   - 点启动 → me3 launch 拉起并最小化主窗口；游戏退出、或 20 秒没见到进程（判定启动失败）→
    //     自动把主窗口还原回来、两页按钮恢复「启动游戏」
    public class GameLauncher : IDisposable
    {
        private readonly AppSettings _settings;
        private readonly Form _owner;
        private Timer _timer;
        private bool _running;         // 当前是否见到 sekiro 进程
        private bool _launchPending;   // 刚点了启动，等进程出现（20 秒超时）
        private DateTime _launchAt;
        private bool _minimizedByUs;   // 主窗口是我们在启动游戏时最小化的 → 游戏结束要还原回来
        private FormWindowState _prevWindowState = FormWindowState.Normal;
        private bool _lastLocked;      // 上一次通知给界面的"锁定"状态（运行中或正在拉起）

        public Action<string> StatusSink;

        // 按钮状态：true = 显示「游戏运行中」并置灰（在跑 / 正在拉起），false = 恢复「启动游戏」
        public event Action<bool> StateChanged;
        // 第一次见到 sekiro 进程（无论是本工具还是别处启动的）
        public event Action GameStarted;
        // 见过运行之后确认退出了（马上触发，不含等存档落盘的 2 秒）
        public event Action GameExited;
        // 点了启动但 20 秒没见到进程
        public event Action LaunchFailed;

        public GameLauncher(AppSettings settings, Form owner)
        {
            _settings = settings;
            _owner = owner;
            _running = SaveStore.GameRunning();
            _lastLocked = _running;
            _timer = new Timer();
            _timer.Interval = 1000;
            _timer.Tick += delegate { Tick(); };
            _timer.Start();
        }

        public bool IsRunning { get { return _running; } }

        // true = 游戏在跑，或刚点启动还在等进程（界面按钮应置灰）
        public bool Locked { get { return _running || _launchPending; } }

        // 两个页签的「启动游戏」按钮共用同一套置灰 / 文案切换
        public static void StyleLaunchButton(AccentButton b, bool locked)
        {
            if (b == null) return;
            bool wantEnabled = !locked;
            string wantText = locked ? "游戏运行中" : "启动游戏";
            if (b.Enabled != wantEnabled) b.Enabled = wantEnabled;
            if (b.Text != wantText) b.Text = wantText;
            b.Invalidate();
        }

        // ---------- 启动游戏 ----------

        public void Launch()
        {
            Tick();   // 先按当前进程刷新一次，别拿 1 秒前的旧状态做判断
            if (_running)
            {
                UiDialog.Info(_owner, "SekiroModOrganizer", "游戏已在运行，先关闭再启动。");
                return;
            }
            string profile = ProfileStore.FindProfile(_settings.ProfilePath);
            if (profile == null)
            {
                UiDialog.Error(_owner, "没找到 .me3 清单", "先把 exe 放进整合包根目录，或在设置的「清单路径=」填上清单的完整路径。");
                return;
            }
            string me3 = Me3Find.Find();
            if (me3 == null)
            {
                UiDialog.Error(_owner, "没找到 me3.exe",
                    "自动查找没找到 me3.exe。请把 me3 装到默认位置，或把 me3.exe 所在目录加进 PATH 后再试。");
                return;
            }
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = me3;
            psi.Arguments = "launch --auto-detect -p \"" + profile + "\"";
            psi.WorkingDirectory = Path.GetDirectoryName(me3);
            try
            {
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                UiDialog.Error(_owner, "SekiroModOrganizer", "启动 me3 失败：" + ex.Message + "\n" + me3);
                return;
            }

            _launchPending = true;
            _launchAt = DateTime.Now;
            NotifyState();   // 两页按钮立刻变「游戏运行中」
            Say("已交给 me3 启动，游戏退出后这个窗口会自己回来");
            if (_owner != null && !_owner.IsDisposed && _owner.WindowState != FormWindowState.Minimized)
            {
                _prevWindowState = _owner.WindowState;
                _minimizedByUs = true;
                _owner.WindowState = FormWindowState.Minimized;
            }
        }

        void Tick()
        {
            bool now = SaveStore.GameRunning();
            if (now)
            {
                if (_running)
                {
                    _launchPending = false;
                    NotifyState();
                    return;
                }
                _running = true;
                _launchPending = false;
                NotifyState();
                Action started = GameStarted;
                if (started != null) started();
                return;
            }

            if (_running)
            {
                // 见过它在跑，现在没了 → 刚退出
                _running = false;
                NotifyState();
                Action exited = GameExited;
                if (exited != null) exited();
                RestoreOwnerIfNeeded();
                return;
            }

            if (_launchPending && (DateTime.Now - _launchAt).TotalSeconds >= 20)
            {
                _launchPending = false;
                NotifyState();
                Say("没检测到游戏进程，启动可能失败");
                Action failed = LaunchFailed;
                if (failed != null) failed();
                RestoreOwnerIfNeeded();
            }
        }

        void NotifyState()
        {
            bool locked = _running || _launchPending;
            if (locked == _lastLocked) return;
            _lastLocked = locked;
            Action<bool> h = StateChanged;
            if (h != null) h(locked);
        }

        void RestoreOwnerIfNeeded()
        {
            if (!_minimizedByUs) return;
            _minimizedByUs = false;
            try
            {
                if (_owner != null && !_owner.IsDisposed && _owner.WindowState == FormWindowState.Minimized)
                    _owner.WindowState = (_prevWindowState == FormWindowState.Maximized)
                        ? FormWindowState.Maximized : FormWindowState.Normal;
            }
            catch { }
        }

        void Say(string s)
        {
            Action<string> h = StatusSink;
            if (h != null) h(s);
        }

        public void Dispose()
        {
            if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
        }
    }
}