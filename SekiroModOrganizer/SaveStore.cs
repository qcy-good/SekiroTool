using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    public enum SaveScope
    {
        Both = 0,   // 主线 .sl2 + 联机 .co2
        Main = 1,   // 仅主线 .sl2
        Coop = 2    // 仅联机 .co2
    }

    public class Snap
    {
        public bool IsLive;       // true = 列表顶上那条"游戏里的当前存档"，不是库里的快照
        public string Dir;
        public string Name;       // 文件夹名（或 live 的账户目录名）
        public string Note;       // 备注（从文件夹名拆出来）
        public string Kind;       // 手动 / 自动 / 当前
        public bool Auto;
        public DateTime Time;     // 快照创建时间（排序基准）；live 为最近写入
        public DateTime SavedAt;  // 快照里 sl2/co2 谁更新显示谁
        public long Size;         // 名义大小（存档文件合计）
        public string Sl2;        // 快照里 S0000.sl2 路径（仅联机快照为 null）
        public string Co2;        // 快照里 S0000.co2 路径（仅主档快照为 null）
        public bool HasMain;
        public bool HasCoop;
        public SaveScope Scope;   // 按快照里实际存在的文件判定
        public string Pair;       // 含档型的内容指纹（去重/同内容统计用）
        public bool IsCurrent;    // ✔：内容与当前存档一致且是「上次读取」的那份；没有任何快照命中时 live 行打勾
    }

    // 存档库逻辑（从原「只狼存档管理器」SaveManager.cs 迁入）：
    // 只读 %APPDATA%\Sekiro 下的游戏存档；写入只发生在存档库、游戏存档目录（仅读回时）、设置目录。
    public static class SaveStore
    {
        public const string SAVE_STEM = "S0000";
        public static readonly string[] SAVE_EXTS = new string[] { ".sl2", ".co2" };
        public const string LAST_READ_CURRENT = "(游戏当前存档)";

        // 存档库根目录：未配置 = exe 同目录\存档库；配置了就用它（相对路径按 exe 所在目录解析）
        public static string ResolveLibRoot(AppSettings s)
        {
            string p = s == null ? "" : (s.LibraryPath ?? "").Trim().Trim('"');
            try
            {
                if (p.Length == 0) return Path.Combine(Application.StartupPath, "存档库");
                if (!Path.IsPathRooted(p)) p = Path.Combine(Application.StartupPath, p);
                return Path.GetFullPath(p);
            }
            catch
            {
                return Path.Combine(Application.StartupPath, "存档库");
            }
        }

        public static string LiveRoot()
        {
            return Environment.ExpandEnvironmentVariables(@"%APPDATA%\Sekiro");
        }

        // 找 %APPDATA%\Sekiro\<账户>（S0000.sl2 或 S0000.co2 任意存在即可）；多账户取存档最近写入的那个
        public static string FindLiveAccountDir()
        {
            try
            {
                string root = LiveRoot();
                if (!Directory.Exists(root)) return null;
                string best = null;
                DateTime bestT = DateTime.MinValue;
                foreach (string d in Directory.GetDirectories(root))
                {
                    string sl2 = Path.Combine(d, SAVE_STEM + ".sl2");
                    string co2 = Path.Combine(d, SAVE_STEM + ".co2");
                    if (!File.Exists(sl2) && !File.Exists(co2)) continue;
                    DateTime t = LatestWrite(d);
                    if (best == null || t > bestT) { best = d; bestT = t; }
                }
                return best;
            }
            catch { return null; }
        }

        public static bool GameRunning()
        {
            try { return System.Diagnostics.Process.GetProcessesByName("sekiro").Length > 0; }
            catch { return false; }
        }

        // 旧存档管理器的状态目录（只读兜底：排序/上次读取 首次在本工具里没有时去这里读，不写它）
        public static string LegacyStateDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SekiroTool", "存档管理");
        }

        // ---------- 哈希 ----------

        // SHA256 走系统 CNG（SHA256CryptoServiceProvider）：比 SHA256Managed 快约 7 倍
        // （实测 12MB：129ms → 18ms），失败再退回 SHA256.Create()。
        public static string Sha256(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
            {
                byte[] buf = new byte[1 << 20];
                byte[] hash;
                try
                {
                    using (HashAlgorithm sha = new SHA256CryptoServiceProvider())
                        hash = HashStream(sha, fs, buf);
                }
                catch
                {
                    fs.Position = 0;
                    using (HashAlgorithm sha = SHA256.Create())
                        hash = HashStream(sha, fs, buf);
                }
                return BitConverter.ToString(hash).Replace("-", "");
            }
        }

        static byte[] HashStream(HashAlgorithm sha, FileStream fs, byte[] buf)
        {
            int n;
            while ((n = fs.Read(buf, 0, buf.Length)) > 0) sha.TransformBlock(buf, 0, n, null, 0);
            sha.TransformFinalBlock(new byte[0], 0, 0);
            return sha.Hash;
        }

        // 带缓存取哈希：文件 大小 + 修改时间 没变就直接用上次结果；读不到返回 null
        public static string HashOf(string path, HashCache cache)
        {
            if (string.IsNullOrEmpty(path)) return null;
            long size = 0, ticks = 0;
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists) return null;
                size = fi.Length;
                ticks = fi.LastWriteTimeUtc.Ticks;
            }
            catch { return null; }
            if (cache != null)
            {
                string hit = cache.Get(path, size, ticks);
                if (hit != null) return hit;
            }
            string h = null;
            try { h = Sha256(path); } catch { return null; }
            if (cache != null) cache.Put(path, size, ticks, h);
            return h;
        }

        // ---------- 档型与内容指纹 ----------

        public static string ScopeLabel(SaveScope scope)
        {
            if (scope == SaveScope.Main) return "单人";
            if (scope == SaveScope.Coop) return "联机";
            return "双档";
        }

        // 手动备份备注的档位前缀：单人 → 单人档-，联机 → 联机档-，双档暂不加
        public static string AutoNotePrefix(SaveScope scope)
        {
            if (scope == SaveScope.Main) return "单人档-";
            if (scope == SaveScope.Coop) return "联机档-";
            return "";
        }

        // 备份时给备注自动加/换成当前档位前缀（已手打过前缀不会叠加；备注留空保持留空）
        public static string ApplyNotePrefix(string note, SaveScope scope)
        {
            string t = (note ?? "").Trim();
            if (scope == SaveScope.Both || t.Length == 0) return t;
            if (t.StartsWith("单人档-")) t = t.Substring(4);
            else if (t.StartsWith("联机档-")) t = t.Substring(4);
            return AutoNotePrefix(scope) + t;
        }

        public static SaveScope ScopeFrom(bool hasMain, bool hasCoop)
        {
            if (hasMain && hasCoop) return SaveScope.Both;
            if (hasCoop) return SaveScope.Coop;
            return SaveScope.Main;
        }

        public static SaveScope ScopeOfDir(string dir)
        {
            string sl2 = Path.Combine(dir, SAVE_STEM + ".sl2");
            string co2 = Path.Combine(dir, SAVE_STEM + ".co2");
            return ScopeFrom(File.Exists(sl2), File.Exists(co2));
        }

        // 按指定档型取指纹（缺所需文件返回 null）；前缀带档型，避免主线快照和双档快照误判同内容
        public static string ContentKeyForScope(string dir, SaveScope scope, HashCache cache)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            string a = null, b = null;
            if (scope != SaveScope.Coop)
            {
                string sl2 = Path.Combine(dir, SAVE_STEM + ".sl2");
                if (!File.Exists(sl2)) return null;
                a = HashOf(sl2, cache);
                if (a == null) return null;
            }
            if (scope != SaveScope.Main)
            {
                string co2 = Path.Combine(dir, SAVE_STEM + ".co2");
                if (!File.Exists(co2)) return null;
                b = HashOf(co2, cache);
                if (b == null) return null;
            }
            return ((int)scope).ToString(CultureInfo.InvariantCulture) + ":" + (a == null ? "-" : a) + "|" + (b == null ? "-" : b);
        }

        // 目录里实际存在哪些档就按哪种档型取指纹；一个都没有返回 null
        public static string ContentKey(string dir, HashCache cache)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            string sl2 = Path.Combine(dir, SAVE_STEM + ".sl2");
            string co2 = Path.Combine(dir, SAVE_STEM + ".co2");
            bool hm = File.Exists(sl2), hc = File.Exists(co2);
            if (!hm && !hc) return null;
            return ContentKeyForScope(dir, ScopeFrom(hm, hc), cache);
        }

        // 读回前保护：按快照档型，看当前游戏目录里有哪些对应文件可备份
        static bool AvailableScopeForRestore(string dir, SaveScope snapScope, out SaveScope actual)
        {
            bool hm = File.Exists(Path.Combine(dir, SAVE_STEM + ".sl2"));
            bool hc = File.Exists(Path.Combine(dir, SAVE_STEM + ".co2"));
            if (snapScope == SaveScope.Main) { actual = SaveScope.Main; return hm; }
            if (snapScope == SaveScope.Coop) { actual = SaveScope.Coop; return hc; }
            if (hm && hc) { actual = SaveScope.Both; return true; }
            if (hm) { actual = SaveScope.Main; return true; }
            if (hc) { actual = SaveScope.Coop; return true; }
            actual = SaveScope.Main;
            return false;
        }

        // 快照所含档型与当前存档是否一致（主线快照只比 sl2，联机快照只比 co2，双档两份都比）
        static bool MatchesLive(Snap s, string liveSl2, string liveCo2, string hSl2, string hCo2, HashCache cache)
        {
            if (s.Scope == SaveScope.Main) return SameFile(s.Sl2, liveSl2, hSl2, cache);
            if (s.Scope == SaveScope.Coop) return SameFile(s.Co2, liveCo2, hCo2, cache);
            return SameFile(s.Sl2, liveSl2, hSl2, cache) && SameFile(s.Co2, liveCo2, hCo2, cache);
        }

        // 存在性 + 大小 + 哈希三重一致才算同一个文件；hashOfB 传 null（读不到）判不一致
        public static bool SameFile(string a, string b, string hashOfB, HashCache cache)
        {
            bool ea = File.Exists(a), eb = File.Exists(b);
            if (!ea || !eb) return ea == eb;          // 两边都没有（如 co2）也算一致
            if (hashOfB == null) return false;
            long la = 0, lb = 0;
            try { la = new FileInfo(a).Length; lb = new FileInfo(b).Length; } catch { return false; }
            if (la != lb) return false;
            return HashOf(a, cache) == hashOfB;
        }

        // ---------- 扫描 + ✔ 判定 ----------

        // 返回列表：第一条固定是"游戏里的当前存档"，后面是库里的快照（自定义顺序优先，否则按创建时间倒序）。
        // ✔ 判定（严格口径，照原存档管理器）：
        //   · 只有「上次读取过（上次读取.txt 记的名字）」且内容（sl2 + co2 成对）与当前存档一致的那一份快照打 ✔
        //   · 仅仅备份出了同内容快照、没读取过它 → 不把 ✔ 挪过去，✔ 留在 live 行
        //   · 不论工具有没有跟着游戏跑过，都按内容 + 上次读取记录重新判
        public static List<Snap> Scan(string liveAccountDir, string libRoot, HashCache cache,
                                      string lastRead, string settingsDir, string legacyDir)
        {
            List<Snap> items = new List<Snap>();
            if (string.IsNullOrEmpty(liveAccountDir)) return items;
            string liveSl2 = Path.Combine(liveAccountDir, SAVE_STEM + ".sl2");
            string liveCo2 = Path.Combine(liveAccountDir, SAVE_STEM + ".co2");
            bool liveHasMain = File.Exists(liveSl2);
            bool liveHasCoop = File.Exists(liveCo2);
            if (!liveHasMain && !liveHasCoop) return items;
            string hSl2 = HashOf(liveSl2, cache);
            string hCo2 = HashOf(liveCo2, cache);

            Snap live = new Snap();
            live.IsLive = true;
            live.Dir = liveAccountDir;
            live.Name = Path.GetFileName(liveAccountDir.TrimEnd('\\'));
            live.Note = "游戏里的当前存档";
            live.Kind = "当前";
            live.Auto = false;
            live.HasMain = liveHasMain;
            live.HasCoop = liveHasCoop;
            live.Scope = ScopeFrom(liveHasMain, liveHasCoop);
            live.Sl2 = liveHasMain ? liveSl2 : null;
            live.Co2 = liveHasCoop ? liveCo2 : null;
            live.SavedAt = LatestWrite(liveAccountDir);
            live.Time = live.SavedAt;
            try { live.Size = SumSaveFiles(liveAccountDir); } catch { }
            live.Pair = ContentKey(liveAccountDir, cache);
            items.Add(live);

            string accName = live.Name;
            string root = Path.Combine(libRoot, accName);
            if (!Directory.Exists(root)) { live.IsCurrent = true; return items; }

            List<Snap> snaps = new List<Snap>();
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); }
            catch { live.IsCurrent = true; return items; }
            foreach (string d in dirs)
            {
                string name = Path.GetFileName(d);
                string sl2 = Path.Combine(d, SAVE_STEM + ".sl2");
                string co2 = Path.Combine(d, SAVE_STEM + ".co2");
                bool hasMain = File.Exists(sl2);
                bool hasCoop = File.Exists(co2);
                if (!hasMain && !hasCoop) continue;
                Snap s = new Snap();
                s.Dir = d;
                s.Name = name;
                s.HasMain = hasMain;
                s.HasCoop = hasCoop;
                s.Scope = ScopeFrom(hasMain, hasCoop);
                s.Sl2 = hasMain ? sl2 : null;
                s.Co2 = hasCoop ? co2 : null;
                try { s.Size = SumSaveFiles(d); } catch { }
                s.SavedAt = LatestWrite(d);
                try { s.Time = Directory.GetCreationTime(d); } catch { s.Time = s.SavedAt; }
                s.Kind = KindOf(name);
                s.Auto = (s.Kind == "自动");
                s.Note = ExtractNote(name);
                s.Pair = ContentKey(d, cache);
                snaps.Add(s);
            }
            snaps.Sort(delegate(Snap a, Snap b) { return b.Time.CompareTo(a.Time); });

            // 自定义顺序：已有项按记录顺序；新自动档接在最后一个自动档后面（从上往下），
// 新手动备份固定追加到列表最底部
            List<string> savedOrder = LoadOrder(settingsDir, legacyDir, accName);
            if (savedOrder.Count > 0)
            {
                List<Snap> ordered = new List<Snap>();
                HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string name in savedOrder)
                {
                    foreach (Snap s0 in snaps)
                    {
                        if (used.Contains(s0.Name)) continue;
                        if (!string.Equals(s0.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                        ordered.Add(s0);
                        used.Add(s0.Name);
                        break;
                    }
                }
                List<Snap> rest = new List<Snap>();
                foreach (Snap s0 in snaps) if (!used.Contains(s0.Name)) rest.Add(s0);
                if (ordered.Count == 0) ordered.AddRange(rest);
                else if (rest.Count > 0)
                {
                    List<Snap> restAuto = new List<Snap>();
                    List<Snap> restManual = new List<Snap>();
                    foreach (Snap s0 in rest)
                    {
                        if (s0.Kind == "自动") restAuto.Add(s0);
                        else restManual.Add(s0);
                    }
                    restAuto.Sort(delegate(Snap a, Snap b)
                    {
                        int c = a.Time.CompareTo(b.Time);
                        return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
                    });
                    restManual.Sort(delegate(Snap a, Snap b)
                    {
                        int c = a.Time.CompareTo(b.Time);
                        return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
                    });
                    if (restAuto.Count > 0)
                    {
                        int autoEnd = -1;
                        for (int i = 0; i < ordered.Count; i++)
                            if (ordered[i].Kind == "自动") autoEnd = i;
                        ordered.InsertRange(autoEnd + 1, restAuto);
                    }
                    if (restManual.Count > 0) ordered.AddRange(restManual);
                }
                snaps = ordered;
            }
            SaveOrder(settingsDir, legacyDir, accName, snaps);

            // 定唯一 ✔ 目标：名字等于上次读取记录，且按快照自身档型与当前存档一致
            Snap curSnap = null;
            foreach (Snap s0 in snaps)
            {
                if (lastRead == null || !string.Equals(s0.Name, lastRead, StringComparison.OrdinalIgnoreCase)) continue;
                if (!MatchesLive(s0, liveSl2, liveCo2, hSl2, hCo2, cache)) continue;
                curSnap = s0;
                break;
            }

            bool anyMatch = false;
            foreach (Snap s in snaps)
            {
                s.IsCurrent = ReferenceEquals(s, curSnap);
                if (s.IsCurrent) anyMatch = true;
                items.Add(s);
            }
            live.IsCurrent = !anyMatch;
            return items;
        }

        // 上次读取记录：%LOCALAPPDATA%\SekiroTool\SekiroModOrganizer\上次读取.txt
        // 普通值 = 快照目录名；哨兵 "(游戏当前存档)" = 退出游戏后进度来自它自己。
        public static string LoadLastRead(string settingsDir, string legacyDir)
        {
            try
            {
                string p = Path.Combine(settingsDir, "上次读取.txt");
                if (!File.Exists(p) && !string.IsNullOrEmpty(legacyDir)) p = Path.Combine(legacyDir, "上次读取.txt");
                if (!File.Exists(p)) return null;
                string v = File.ReadAllText(p, Encoding.UTF8).Trim();
                return v.Length == 0 ? null : v;
            }
            catch { return null; }
        }

        public static void SaveLastRead(string settingsDir, string snapName)
        {
            try { File.WriteAllText(Path.Combine(settingsDir, "上次读取.txt"), snapName ?? "", new UTF8Encoding(false)); }
            catch { }
        }

        // ---------- 排序记录（按账户存） ----------

        static List<string> ReadOrder(string p)
        {
            List<string> res = new List<string>();
            try
            {
                if (!File.Exists(p)) return res;
                foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string t = line.Trim();
                    if (t.Length > 0) res.Add(t);
                }
            }
            catch { }
            return res;
        }

        public static List<string> LoadOrder(string settingsDir, string legacyDir, string accName)
        {
            List<string> res = ReadOrder(Path.Combine(settingsDir, "排序_" + accName + ".txt"));
            if (res.Count == 0 && !string.IsNullOrEmpty(legacyDir))
                res = ReadOrder(Path.Combine(legacyDir, "排序_" + accName + ".txt"));
            return res;
        }

        public static void SaveOrder(string settingsDir, string legacyDir, string accName, List<Snap> items)
        {
            try
            {
                List<string> names = new List<string>();
                foreach (Snap s in items) if (s != null && !s.IsLive) names.Add(s.Name);
                List<string> old = LoadOrder(settingsDir, legacyDir, accName);
                if (old.Count == names.Count)
                {
                    bool same = true;
                    for (int i = 0; i < old.Count; i++)
                    {
                        if (string.Equals(old[i], names[i], StringComparison.OrdinalIgnoreCase)) continue;
                        same = false; break;
                    }
                    if (same) return;
                }
                File.WriteAllLines(Path.Combine(settingsDir, "排序_" + accName + ".txt"), names.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        static void RenameOrderEntry(string settingsDir, string legacyDir, string accName, string oldName, string newName)
        {
            try
            {
                List<string> names = LoadOrder(settingsDir, legacyDir, accName);
                bool changed = false;
                for (int i = 0; i < names.Count; i++)
                {
                    if (!string.Equals(names[i], oldName, StringComparison.OrdinalIgnoreCase)) continue;
                    names[i] = newName;
                    changed = true;
                }
                if (changed)
                    File.WriteAllLines(Path.Combine(settingsDir, "排序_" + accName + ".txt"), names.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        // ---------- 备份 / 回收 ----------

        // 备份当前存档到 存档库\<账户>\<yyyy-MM-dd_HHmm>_<类型>_<备注>
        // 只复制 scope 指定的档；scope=Both 时若只存在一种文件，就按实际存在的那种备份。
        // 存档库里已有逐字节相同的文件 → 建硬链接，不吃第二份空间
        public static Snap BackupCurrent(string liveAccountDir, string libRoot, string kind, string note, bool silent, HashCache cache)
        {
            return BackupCurrent(liveAccountDir, libRoot, kind, note, silent, cache, SaveScope.Both);
        }

        public static Snap BackupCurrent(string liveAccountDir, string libRoot, string kind, string note, bool silent, HashCache cache, SaveScope scope)
        {
            if (string.IsNullOrEmpty(liveAccountDir)) return null;
            string curMain = Path.Combine(liveAccountDir, SAVE_STEM + ".sl2");
            string curCoop = Path.Combine(liveAccountDir, SAVE_STEM + ".co2");
            bool canMain = scope != SaveScope.Coop && File.Exists(curMain);
            bool canCoop = scope != SaveScope.Main && File.Exists(curCoop);
            if (!canMain && !canCoop) return null;
            if (note == null) note = "";
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
            string folder = stamp + "_" + kind + "_" + (note.Length == 0 ? "无备注" : SafeName(note));
            string acc = Path.GetFileName(liveAccountDir.TrimEnd('\\'));
            string root = Path.Combine(libRoot, acc);
            string dir = Path.Combine(root, folder);
            int dup = 2;
            string baseDir = dir;
            while (Directory.Exists(dir)) { dir = baseDir + "(" + dup + ")"; dup++; }

            bool created = false;
            try
            {
                Directory.CreateDirectory(dir);
                created = true;
                bool copiedMain = canMain && CopyIntoSnapshot(liveAccountDir, dir, root, ".sl2", cache);
                bool copiedCoop = canCoop && CopyIntoSnapshot(liveAccountDir, dir, root, ".co2", cache);
                if (!copiedMain && !copiedCoop)
                {
                    try { Directory.Delete(dir, true); } catch { }
                    return null;
                }
                Snap s = new Snap();
                s.Dir = dir;
                s.Name = Path.GetFileName(dir);
                s.HasMain = copiedMain;
                s.HasCoop = copiedCoop;
                s.Scope = ScopeFrom(copiedMain, copiedCoop);
                s.Sl2 = copiedMain ? Path.Combine(dir, SAVE_STEM + ".sl2") : null;
                s.Co2 = copiedCoop ? Path.Combine(dir, SAVE_STEM + ".co2") : null;
                s.Size = SumSaveFiles(dir);
                s.SavedAt = LatestWrite(dir);
                s.Time = DateTime.Now;
                s.Kind = kind;
                s.Auto = (kind == "自动");
                s.Note = note;
                s.Pair = ContentKey(dir, cache);
                return s;
            }
            catch
            {
                if (created) { try { Directory.Delete(dir, true); } catch { } }
                return null;
            }
        }

        static bool CopyIntoSnapshot(string srcDir, string dstDir, string accRoot, string ext, HashCache cache)
        {
            string f = Path.Combine(srcDir, SAVE_STEM + ext);
            if (!File.Exists(f)) return false;
            string dst = Path.Combine(dstDir, Path.GetFileName(f));
            string same = FindSameContentFile(accRoot, f, cache);
            if (same != null && MakeHardLink(dst, same)) return true;
            File.Copy(f, dst, true);
            return true;
        }

        // 存档库里有没有档型与内容都完全相同的快照（自动备份/读回前保护去重）
        public static string FindSameContentSnapshot(string libRoot, string liveAccountDir, string key, HashCache cache)
        {
            if (key == null || string.IsNullOrEmpty(liveAccountDir)) return null;
            string root = Path.Combine(libRoot, Path.GetFileName(liveAccountDir.TrimEnd('\\')));
            if (!Directory.Exists(root)) return null;
            try
            {
                foreach (string d in Directory.GetDirectories(root))
                {
                    if (ContentKey(d, cache) == key) return d;
                }
            }
            catch { }
            return null;
        }

        // 在所有快照里找一个和 file 逐字节相同的文件，返回它的路径（找不到返回 null）
        static string FindSameContentFile(string accRoot, string file, HashCache cache)
        {
            if (!Directory.Exists(accRoot)) return null;
            string name = Path.GetFileName(file);
            long len = 0;
            try { len = new FileInfo(file).Length; } catch { return null; }
            string h = HashOf(file, cache);
            if (h == null) return null;
            try
            {
                foreach (string d in Directory.GetDirectories(accRoot))
                {
                    string cand = Path.Combine(d, name);
                    if (!File.Exists(cand)) continue;
                    try { if (new FileInfo(cand).Length != len) continue; } catch { continue; }
                    if (HashOf(cand, cache) == h) return cand;
                }
            }
            catch { }
            return null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string linkPath, string existingPath, IntPtr security);

        // 同卷硬链接；跨卷或文件系统不支持时返回 false，调用方退回普通复制
        static bool MakeHardLink(string linkPath, string existingPath)
        {
            try
            {
                if (File.Exists(linkPath)) File.Delete(linkPath);
                return CreateHardLink(linkPath, existingPath, IntPtr.Zero);
            }
            catch { return false; }
        }

        // 自动型快照超过上限时，较旧的移到 备份\存档库回收_<日期>\；
        // 默认路径沿用旧行为：没有「备份」目录就退回回收站；自定义存档库路径时自动建「备份」。
        public static void RotateAuto(string libRoot, string liveAccountDir, int autoKeep, bool customLib, string exeDir)
        {
            if (string.IsNullOrEmpty(liveAccountDir)) return;
            string root = Path.Combine(libRoot, Path.GetFileName(liveAccountDir.TrimEnd('\\')));
            if (!Directory.Exists(root)) return;
            List<string> autos = new List<string>();
            try
            {
                foreach (string d in Directory.GetDirectories(root))
                    if (KindOf(Path.GetFileName(d)) == "自动") autos.Add(d);
            }
            catch { return; }
            autos.Sort();
            int over = autos.Count - Math.Max(1, autoKeep);
            if (over <= 0) return;
            string day = RotateOutRoot(libRoot, customLib, exeDir);
            for (int i = 0; i < over && i < autos.Count; i++)
            {
                if (day == null) { Native.Recycle(autos[i]); continue; }
                string target = Path.Combine(day, Path.GetFileName(autos[i]));
                if (Directory.Exists(target)) target = target + "_" + DateTime.Now.ToString("HHmmss");
                try { Directory.Move(autos[i], target); }
                catch { Native.Recycle(autos[i]); }
            }
        }

        static string RotateOutRoot(string libRoot, bool customLib, string exeDir)
        {
            try
            {
                string bak = null;
                if (customLib)
                {
                    string parent = Path.GetDirectoryName(libRoot.TrimEnd('\\', '/'));
                    if (!string.IsNullOrEmpty(parent)) bak = Path.Combine(parent, "备份");
                }
                else
                {
                    DirectoryInfo up = Directory.GetParent(exeDir.TrimEnd('\\'));
                    if (up != null) bak = Path.Combine(up.FullName, "备份");
                }
                if (bak == null) return null;
                if (!customLib && !Directory.Exists(bak)) return null;
                string day = Path.Combine(bak, "存档库回收_" + DateTime.Now.ToString("yyyyMMdd"));
                Directory.CreateDirectory(day);
                return day;
            }
            catch { }
            return null;
        }

        // ---------- 读回 / 改备注 ----------

        // 把快照读回游戏存档目录：备份并读取 / 直接读取 两种模式。
        // 快照里有什么文件就只覆盖什么文件；不删除快照未包含的那一份（例如旧的主线快照不会碰现场联机档）。
        // 返回给用户看的一句话（失败返回 "读取失败：..."）
        public static string RestoreSnapshot(string accountDir, string libRoot, Snap s, bool backup,
            int autoKeep, bool customLib, string exeDir, string settingsDir, HashCache cache)
        {
            try
            {
                if (string.IsNullOrEmpty(accountDir)) return "读取失败：没有定位到游戏存档目录";
                string snapMain = Path.Combine(s.Dir, SAVE_STEM + ".sl2");
                string snapCoop = Path.Combine(s.Dir, SAVE_STEM + ".co2");
                bool snapHasMain = File.Exists(snapMain);
                bool snapHasCoop = File.Exists(snapCoop);
                if (!snapHasMain && !snapHasCoop) return "读取失败：快照里没有存档文件";
                SaveScope snapScope = ScopeFrom(snapHasMain, snapHasCoop);

                // 读取前保护：按快照档型只备份要覆盖的那一种档，库里已有同档型同内容就不再复制一份
                string sameSnap = null;
                Snap guard = null;
                bool canGuard = false;
                if (backup)
                {
                    SaveScope liveScope;
                    if (AvailableScopeForRestore(accountDir, snapScope, out liveScope))
                    {
                        string liveKey = ContentKeyForScope(accountDir, liveScope, cache);
                        if (liveKey != null)
                        {
                            canGuard = true;
                            sameSnap = FindSameContentSnapshot(libRoot, accountDir, liveKey, cache);
                            if (sameSnap == null)
                                guard = BackupCurrent(accountDir, libRoot, "自动", "读取前", true, cache, liveScope);
                        }
                    }
                }
                if (guard != null) RotateAuto(libRoot, accountDir, autoKeep, customLib, exeDir);

                if (snapHasMain) CopyShared(snapMain, Path.Combine(accountDir, SAVE_STEM + ".sl2"));
                if (snapHasCoop) CopyShared(snapCoop, Path.Combine(accountDir, SAVE_STEM + ".co2"));

                string tail;
                if (!backup) tail = "（按设置未备份原存档）";
                else if (guard != null) tail = "（原存档已备份）";
                else if (sameSnap != null) tail = "（原存档与「" + Path.GetFileName(sameSnap) + "」相同，未重复备份）";
                else if (!canGuard) tail = "（原存档没有对应档，无需备份）";
                else tail = "（原存档读取失败，未备份）";

                if (snapScope == SaveScope.Main && File.Exists(Path.Combine(accountDir, SAVE_STEM + ".co2")))
                    tail += "；联机档未包含在此快照中，保持不变";
                if (snapScope == SaveScope.Coop && File.Exists(Path.Combine(accountDir, SAVE_STEM + ".sl2")))
                    tail += "；单人档未包含在此快照中，保持不变";

                SaveLastRead(settingsDir, s.Name);     // ✔ 移到这次读取的快照
                return "已读取快照：" + (string.IsNullOrEmpty(s.Note) ? s.Name : s.Note)
                    + "（" + ScopeLabel(snapScope) + "）" + tail;
            }
            catch (Exception ex)
            {
                return "读取失败：" + ex.Message;
            }
        }

        // 改备注：把快照文件夹里的备注段换掉（时间戳、类型不变），多份同名加 (2)
        public static bool RenameNote(string settingsDir, string legacyDir, string accName, Snap s, string rawNote,
            out string newDir, out string message)
        {
            newDir = s == null ? null : s.Dir;
            message = "";
            if (s == null) return false;
            string note = (rawNote ?? "").Trim();
            string nn = note.Length == 0 ? "无备注" : note;
            string safe = SafeName(nn);
            if (safe.Length == 0) safe = "无备注";

            string[] p = s.Name.Split('_');
            string stamp = p.Length >= 2 ? p[0] + "_" + p[1] : s.Name;
            string newName = stamp + "_" + s.Kind + "_" + safe;
            if (newName == s.Name) { message = "备注没有变化"; return false; }

            string parent = Path.GetDirectoryName(s.Dir);
            string target = Path.Combine(parent, newName);
            int i = 2;
            string baseTarget = target;
            while (Directory.Exists(target)) { target = baseTarget + "(" + i + ")"; i++; }
            try
            {
                Directory.Move(s.Dir, target);
                RenameOrderEntry(settingsDir, legacyDir, accName, s.Name, Path.GetFileName(target));
                newDir = target;
                message = "备注已改为：" + nn;
                return true;
            }
            catch (Exception ex)
            {
                message = "改备注失败：" + ex.Message;
                return false;
            }
        }

        // 读取快照到游戏存档：用 File.Copy（保留源 mtime），失败重试 5 次
        static void CopyShared(string src, string dst)
        {
            Exception last = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Copy(src, dst, true);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    System.Threading.Thread.Sleep(120 * (attempt + 1));
                }
            }
            throw last;
        }

        // 从系统回收站里找存档库的快照文件夹（「还原删除」用）
        // 直接读当前用户 $Recycle.Bin\<SID>\$I 元数据，不全量走 Shell COM；只找存档库所在盘符
        public static List<string> ListRecycledSnapshots(string libRoot)
        {
            List<string> res = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(libRoot)) return res;
                string fullRoot = Path.GetFullPath(libRoot);
                string root = fullRoot.TrimEnd('\\');
                if (root.Length == 0) return res;
                string drive = Path.GetPathRoot(fullRoot);
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (RecycleEntry e in RecycleStore.ListForDrive(drive))
                {
                    if (!e.HasData) continue;   // 元数据还在但数据已丢失的孤儿条目，不列出来
                    string orig = e.OriginalPath.TrimEnd('\\');
                    if (!orig.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                    string nm = Path.GetFileName(orig);
                    if (string.IsNullOrEmpty(nm) || nm.Length < 16) continue;
                    if (!Regex.IsMatch(nm, @"^\d{4}-\d{2}-\d{2}_\d{4}_")) continue;
                    if (!seen.Add(orig)) continue;
                    res.Add(orig);
                }
            }
            catch { }
            return res;
        }

        // ---------- 小工具 ----------

        // 快照里 sl2 与 co2 谁更新就显示谁：只显示 sl2 会让"联机档刚存过"看起来没动
        public static DateTime LatestWrite(string dir)
        {
            DateTime t = DateTime.MinValue;
            foreach (string ext in SAVE_EXTS)
            {
                string f = Path.Combine(dir, SAVE_STEM + ext);
                if (!File.Exists(f)) continue;
                DateTime x = File.GetLastWriteTime(f);
                if (x > t) t = x;
            }
            return t == DateTime.MinValue ? DateTime.Now : t;
        }

        static long SumSaveFiles(string dir)
        {
            long sum = 0;
            try
            {
                foreach (string ext in SAVE_EXTS)
                {
                    string f = Path.Combine(dir, SAVE_STEM + ext);
                    if (!File.Exists(f)) continue;
                    try { sum += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return sum;
        }

        // 2026-12-07_1126_自动_启动
        public static string KindOf(string folderName)
        {
            string[] p = folderName.Split('_');
            if (p.Length >= 3) return p[2];
            return "手动";
        }

        public static string ExtractNote(string folderName)
        {
            string[] p = folderName.Split('_');
            if (p.Length <= 3) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 3; i < p.Length; i++)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(p[i]);
            }
            return sb.ToString();
        }

        public static string SafeName(string s)
        {
            if (s == null) return "";
            char[] bad = new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|', '\r', '\n', '\t' };
            foreach (char c in bad) s = s.Replace(c, ' ');
            s = s.Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (s.Length > 40) s = s.Substring(0, 40);
            return s.Replace(' ', '_');
        }

        public static string SizeText(long b)
        {
            if (b >= 1024L * 1024L * 1024L) return ((double)b / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            if (b >= 1024L * 1024L) return ((double)b / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            if (b >= 1024) return ((double)b / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return b + " B";
        }
    }

    // 快速哈希缓存：文件路径 -> (sha256, size, mtimeUtcTicks)
    // 存 %LOCALAPPDATA%\SekiroTool\SekiroModOrganizer\hashcache.txt
    // 一行：sha256|size|ticks|fullPath；文件大小或修改时间变了自动视为失效、重新哈希
    // （扫描在后台线程、读档/备份在 UI 线程都会用，方法里加锁保证线程安全）
    public class HashCache
    {
        class Entry
        {
            public string Hash;
            public long Size;
            public long Ticks;
        }

        private readonly object _sync = new object();
        private Dictionary<string, Entry> _map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly string _path;
        private bool _dirty;

        public HashCache(string path)
        {
            _path = path;
            Load();
        }

        public static string DefaultPath()
        {
            return Path.Combine(AppSettings.SettingsDir(), "hashcache.txt");
        }

        void Load()
        {
            try
            {
                if (string.IsNullOrEmpty(_path) || !File.Exists(_path)) return;
                foreach (string raw in File.ReadAllLines(_path, Encoding.UTF8))
                {
                    if (raw.Length < 70) continue;
                    string[] p = raw.Split(new char[] { '|' }, 4);
                    if (p.Length < 4) continue;
                    long size, ticks;
                    if (!long.TryParse(p[1], out size)) continue;
                    if (!long.TryParse(p[2], out ticks)) continue;
                    Entry e = new Entry();
                    e.Hash = p[0];
                    e.Size = size;
                    e.Ticks = ticks;
                    _map[p[3]] = e;
                }
            }
            catch { }
        }

        public string Get(string file, long size, long ticks)
        {
            lock (_sync)
            {
                Entry e;
                if (_map.TryGetValue(file, out e) && e.Size == size && e.Ticks == ticks) return e.Hash;
                return null;
            }
        }

        public void Put(string file, long size, long ticks, string hash)
        {
            lock (_sync)
            {
                Entry old;
                if (_map.TryGetValue(file, out old) && old.Hash == hash && old.Size == size && old.Ticks == ticks) return;
                Entry e = new Entry();
                e.Hash = hash;
                e.Size = size;
                e.Ticks = ticks;
                _map[file] = e;
                _dirty = true;
            }
        }

        public void Save()
        {
            lock (_sync)
            {
                if (!_dirty || string.IsNullOrEmpty(_path)) return;
                try
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (KeyValuePair<string, Entry> kv in _map)
                    {
                        if (!File.Exists(kv.Key)) continue;   // 顺手清掉已不存在的文件
                        sb.Append(kv.Value.Hash).Append('|').Append(kv.Value.Size).Append('|').Append(kv.Value.Ticks).Append('|').Append(kv.Key).Append('\n');
                    }
                    File.WriteAllText(_path, sb.ToString(), new UTF8Encoding(false));
                    _dirty = false;
                }
                catch { }
            }
        }
    }
}