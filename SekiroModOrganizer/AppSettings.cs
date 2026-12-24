using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SekiroModOrganizer
{
    // 合并后的统一设置：窗口位置、当前页，以及原启动器 / 存档管理器各自的配置项都收在一份 ini 里。
    // 位置：%LOCALAPPDATA%\SekiroTool\SekiroModOrganizer\设置.ini（UTF-8 无 BOM，LF 行尾）。
    public class AppSettings
    {
        public const string Version = "1.6";

        // 统一窗口尺寸（默认 1000x640；最小 880x560 在 ShellForm 里管）
        public int Width = 1000;
        public int Height = 640;
        public int Left = int.MinValue;   // int.MinValue = 没记过位置
        public int Top = int.MinValue;
        public bool Maximized = false;
        public string Page = "mods";      // mods / saves

        public string ProfilePath = "";   // 清单路径=（空 = 自动查找）
        public string LibraryPath = "";   // 存档库路径=（空 = exe 同目录\存档库）
        public int AutoKeep = 10;         // 自动快照上限=
        public bool AutoBackup = false;   // 自动备份= 1 = 启动/退出游戏时各自动存一份
        public SaveScope BackupScope = SaveScope.Both; // 备份范围= 手动备份档型（双档/单人/联机）
        public bool NotePrefix = false;   // 备注前缀= 1 = 手动备份备注自动加档位前缀（默认关）
        public string AhkPath = "";       // ahk路径=（空 = exe 同目录 垫步Alt冲刺Shift分离_优化版A2.ahk）

        public static string SettingsDir()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SekiroTool", "SekiroModOrganizer");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch { }
            return dir;
        }

        public static string IniPath()
        {
            return Path.Combine(SettingsDir(), "设置.ini");
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            bool sawAhk = false;
            string p = IniPath();
            if (File.Exists(p))
            {
                try
                {
                    foreach (string raw in File.ReadAllLines(p, Encoding.UTF8))
                    {
                        string t = raw.Trim();
                        if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#")) continue;
                        int eq = t.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = t.Substring(0, eq).Trim();
                        string v = t.Substring(eq + 1).Trim();
                        int n;
                        if (k == "宽" && int.TryParse(v, out n)) s.Width = n;
                        else if (k == "高" && int.TryParse(v, out n)) s.Height = n;
                        else if (k == "左" && int.TryParse(v, out n)) s.Left = n;
                        else if (k == "上" && int.TryParse(v, out n)) s.Top = n;
                        else if (k == "最大化") s.Maximized = (v == "1");
                        else if (k == "页面") { if (v == "saves" || v == "mods") s.Page = v; }
                        else if (k == "清单路径") s.ProfilePath = v;
                        else if (k == "存档库路径") s.LibraryPath = v;
                        else if (k == "自动快照上限" && int.TryParse(v, out n)) s.AutoKeep = Math.Max(1, Math.Min(50, n));
                        else if (k == "自动备份") s.AutoBackup = (v == "1");
                        else if (k == "备份范围")
                        {
                            if (v == "单人" || v == "主线" || v == "main" || v == "sl2") s.BackupScope = SaveScope.Main;
                            else if (v == "联机" || v == "coop" || v == "co2") s.BackupScope = SaveScope.Coop;
                            else s.BackupScope = SaveScope.Both;
                        }
                        else if (k == "备注前缀") s.NotePrefix = (v == "1");
                        else if (k == "ahk路径") { s.AhkPath = v; sawAhk = true; }
                    }
                }
                catch { }
            }
            else
            {
                // 首次运行：只读沿用旧存档管理器里已配好的存档库路径（不搬旧文件、不改旧配置）
                string v;
                string oldSave = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SekiroTool", "存档管理", "界面.ini");
                if (TryReadIniValue(oldSave, "存档库路径", out v) && v.Length > 0) s.LibraryPath = v;
            }
            // ahk路径 还没写进新设置：只读沿用旧启动器的配置（旧目录不动）
            if (!sawAhk)
            {
                string oldLaunch = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SekiroTool", "模组启动", "启动器.ini");
                string v;
                if (TryReadIniValue(oldLaunch, "ahk路径", out v) && v.Length > 0) s.AhkPath = v;
            }
            return s;
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("; SekiroModOrganizer 设置（先行测试版）— 窗口、页面与各模块共用这一份\n");
                sb.Append("; 删掉本文件即恢复默认 1000x640、无存档库路径覆盖\n");
                sb.Append("宽=" + Width + "\n");
                sb.Append("高=" + Height + "\n");
                sb.Append("左=" + Left + "\n");
                sb.Append("上=" + Top + "\n");
                sb.Append("最大化=" + (Maximized ? "1" : "0") + "\n");
                sb.Append("页面=" + Page + "\n");
                sb.Append("; 清单路径= 留空 = 自动查找（exe 所在目录 / 各级上级目录的 mods\\*.me3）\n");
                sb.Append("清单路径=" + ProfilePath + "\n");
                sb.Append("; 存档库路径= 留空 = exe 同目录\\存档库；相对路径按 exe 所在目录解析\n");
                sb.Append("存档库路径=" + LibraryPath + "\n");
                sb.Append("; 自动快照上限= 自动型快照最多保留几份，超出的移到 存档库同级\\备份\\存档库回收_<日期>\\（默认 10）\n");
                sb.Append("自动快照上限=" + AutoKeep + "\n");
                sb.Append("; 自动备份= 1 = 打开工具和退出游戏时各自动存一份；0 = 不自动存，只显示当前存档（默认 0）\n");
                sb.Append("自动备份=" + (AutoBackup ? "1" : "0") + "\n");
                sb.Append("; 备份范围= 手动备份默认档型：双档 / 单人 / 联机（默认 双档）\n");
                sb.Append("备份范围=" + (BackupScope == SaveScope.Main ? "单人" : (BackupScope == SaveScope.Coop ? "联机" : "双档")) + "\n");
                sb.Append("; 备注前缀= 1 = 手动备份时备注自动加档位前缀（单人档- / 联机档-），默认 0 关闭\n");
                sb.Append("备注前缀=" + (NotePrefix ? "1" : "0") + "\n");
                sb.Append("; ahk路径= 垫步/冲刺分离脚本；留空=exe 同目录 垫步Alt冲刺Shift分离_优化版A2.ahk\n");
                sb.Append("ahk路径=" + (string.IsNullOrEmpty(AhkPath) ? DodgeHelper.DefaultAhkPath() : AhkPath) + "\n");
                File.WriteAllText(IniPath(), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        static bool TryReadIniValue(string path, string key, out string value)
        {
            value = "";
            try
            {
                if (!File.Exists(path)) return false;
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string t = raw.Trim();
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    if (t.Substring(0, eq).Trim() == key)
                    {
                        value = t.Substring(eq + 1).Trim();
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }
}