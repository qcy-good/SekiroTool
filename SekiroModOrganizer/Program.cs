using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // 诊断入口（正常双击不走）：--probe <输出文件> 把"发现了什么"写成文本，只读、不弹窗
            if (args != null && args.Length >= 2 && args[0] == "--probe")
            {
                Probe.Run(args[1]);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MUTEX_NAME, out createdNew))
            {
                if (!createdNew)
                {
                    ActivateExisting();
                    return;
                }
                Application.Run(new ShellForm());
                try { mutex.ReleaseMutex(); } catch { }
            }
        }

        const string MUTEX_NAME = "Global\\SekiroTool.SekiroModOrganizer.SingleInstance";

        static void ActivateExisting()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("SekiroModOrganizer"))
                {
                    IntPtr h = p.MainWindowHandle;
                    if (h == IntPtr.Zero) continue;
                    if (!Native.IsWindowVisible(h)) continue;
                    if (Native.IsIconic(h)) Native.ShowWindow(h, Native.SW_RESTORE);
                    Native.SetForegroundWindow(h);
                    return;
                }
            }
            catch { }
        }
    }

    // --probe：只读诊断，把发现结果写到文本里，不打开界面也能核对
    static class Probe
    {
        public static void Run(string outPath)
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                AppSettings s = AppSettings.Load();
                sb.AppendLine("version=" + AppSettings.Version);
                sb.AppendLine("exeDir=" + AppDomain.CurrentDomain.BaseDirectory);
                sb.AppendLine("settingsDir=" + AppSettings.SettingsDir());
                sb.AppendLine("settingsIni=" + AppSettings.IniPath());
                sb.AppendLine("settingsIniExists=" + File.Exists(AppSettings.IniPath()));
                sb.AppendLine("savedLibraryPath=" + s.LibraryPath);

                string profile = ProfileStore.FindProfile(s.ProfilePath);
                sb.AppendLine("profile=" + (profile == null ? "(not found)" : profile));
                if (profile != null)
                {
                    string[] lines = ProfileStore.ReadLinesSmart(profile);
                    List<ModEntry> entries = ProfileStore.Parse(lines, Path.GetDirectoryName(profile));
                    int nOn = 0, pOn = 0, nAll = 0, pAll = 0, missing = 0;
                    foreach (ModEntry e in entries)
                    {
                        if (e.Section == "natives") { nAll++; if (e.Enabled) nOn++; }
                        else { pAll++; if (e.Enabled) pOn++; }
                        if (!e.FileOk) missing++;
                    }
                    sb.AppendLine("natives=" + nOn + "/" + nAll);
                    sb.AppendLine("packages=" + pOn + "/" + pAll);
                    sb.AppendLine("missingPath=" + missing);
                    foreach (ModEntry e in entries)
                        sb.AppendLine("  [" + e.Section + "] " + (e.Enabled ? "ON " : "off") + " | " + e.Title + " | " + e.Path + (e.FileOk ? "" : " | MISSING"));
                }

                string lib = SaveStore.ResolveLibRoot(s);
                sb.AppendLine("library=" + lib);
                string accountDir = SaveStore.FindLiveAccountDir();
                sb.AppendLine("liveAccountDir=" + (accountDir == null ? "(not found)" : accountDir));
                HashCache cache = new HashCache(HashCache.DefaultPath());
                string sdir = AppSettings.SettingsDir();
                string ldir = SaveStore.LegacyStateDir();
                string lastRead = SaveStore.LoadLastRead(sdir, ldir);
                List<Snap> snaps = SaveStore.Scan(accountDir, lib, cache, lastRead, sdir, ldir);
                cache.Save();
                int cur = 0;
                foreach (Snap x in snaps) if (!x.IsLive && x.IsCurrent) cur++;
                sb.AppendLine("snapshots=" + (snaps.Count > 0 ? snaps.Count - 1 : 0) + " current=" + cur);
                foreach (Snap x in snaps)
                    sb.AppendLine("  " + (x.IsLive ? "[LIVE] " : "[SNAP] ") + x.Name + " | kind=" + x.Kind + " | scope=" + SaveStore.ScopeLabel(x.Scope) + " | note=" + x.Note + " | size=" + x.Size + (x.IsCurrent ? " | CURRENT" : ""));

                string me3 = Me3Find.Find();
                sb.AppendLine("me3=" + (me3 == null ? "(not found)" : me3));
            }
            catch (Exception ex)
            {
                sb.AppendLine("ERROR: " + ex);
            }
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
        }
    }
}