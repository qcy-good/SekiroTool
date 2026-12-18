using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 垫步/冲刺分离 AHK 脚本联动（照原启动器最终口径迁入）：
    //  · 启动器启动即拉起脚本；已经有实例在跑（run-event 存在）就不重复拉，退出时一样发信号关掉
    //  · 关闭时先向具名退出事件发信号，让支持该信号的脚本（A2 等）释放按键后自己退出；
    //    事件不存在（换了不处理信号的脚本）时 OpenExisting 直接抛异常 → 跳过等待，不拖慢关窗口
    //  · 兜底：直接结束本启动器拉起的那个 AHK 进程（毫秒级），换任意 .ahk 都不会残留在后台
    class DodgeHelper
    {
        const string ExitEventName = "Local\\SekiroTool.ExitDodgeHelper";
        const string RunEventName = "Local\\SekiroTool.DodgeHelperRunning";
        const string AhkExe = @"C:\Program Files\AutoHotkey\v2\AutoHotkey64.exe";

        private string _ahkPath;
        private Process _launched;   // 本启动器拉起的 ahk 进程

        public DodgeHelper(string ahkPath)
        {
            _ahkPath = ahkPath;
        }

        public static string DefaultAhkPath()
        {
            return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),
                "垫步Alt冲刺Shift分离_优化版A2.ahk");
        }

        static bool EventExists(string name)
        {
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting(name)) { }
                return true;
            }
            catch { return false; }
        }

        public void Start()
        {
            try
            {
                // 退出事件先复位：上次退出的 Set 状态不能让这次刚启动的脚本立刻自杀。
                // CreateEvent 保证事件存在（脚本随后 CreateEvent 会拿到同一个）。
                bool created0;
                using (EventWaitHandle ev0 = new EventWaitHandle(false, EventResetMode.ManualReset, ExitEventName, out created0))
                {
                    ev0.Reset();
                }

                string script = string.IsNullOrEmpty(_ahkPath) ? DefaultAhkPath() : _ahkPath;
                if (!File.Exists(script)) return;   // 没有脚本就算了，不影响启动器
                if (!File.Exists(AhkExe)) return;   // 没装 AutoHotkey v2 也不影响

                // 脚本若已在跑（持有 run-event），就不重复拉；退出时靠退出事件/进程兜底关掉
                if (EventExists(RunEventName)) return;

                ProcessStartInfo psi = new ProcessStartInfo(AhkExe, "\"" + script + "\"");
                psi.UseShellExecute = false;
                _launched = Process.Start(psi);
            }
            catch { }
        }

        public void Stop()
        {
            // 1) 具名事件联动：支持该信号的脚本（A2 等）会自己释放按键并退出
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ExitEventName))
                {
                    ev.Set();
                }
                // 最多等约 1.5 s（30×50ms）；脚本没创建退出事件时上面已经抛异常跳出，
                // 不会进这段轮询，关窗口不会被拖慢
                for (int i = 0; i < 30; i++)
                {
                    if (!EventExists(RunEventName)) break;
                    Thread.Sleep(50);
                }
            }
            catch { }

            // 2) 通用兜底：不管换的是哪个脚本、有没有实现退出事件，
            //    只要是本启动器拉起的那个 AHK 进程，直接结束它
            try
            {
                Process p = _launched;
                _launched = null;
                if (p != null)
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.Kill();
                            p.WaitForExit(500);
                        }
                    }
                    catch { }
                    try { p.Dispose(); } catch { }
                }
            }
            catch { }
        }
    }
}