using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SekiroModOrganizer
{
    public class ModEntry
    {
        public string Section;      // natives / packages
        public string Path;
        public string Id;
        public string Title;
        public bool Enabled;
        public bool HasInitializer; // 条目块里是否已经写了 initializer 行（ASI 初始化函数）
        public int StartLine;
        public int EnabledLine;
        public int BlockStart;      // 本条目"整块"的第一行（含上方注释）
        public int BlockEnd;        // 本条目整块的最后一行（含）
        public bool FileOk = true;  // 清单里写的路径在不在磁盘上

        public string Key { get { return Section + "|" + (Path == null ? "" : Path) + "|" + (Id == null ? "" : Id); } }
        public string Subtitle
        {
            get
            {
                string p = Path == null ? "" : Path.Replace('/', '\\');
                while (p.Contains("\\\\")) p = p.Replace("\\\\", "\\");
                string head = Section == "packages" ? "资源包 · " : "DLL · ";
                return head + p + (FileOk ? "" : "  （文件缺失）");
            }
        }
    }

    // me3 清单（.me3）的查找 / 解析 / 写入。解析口径与原启动器一致：
    //   - 条目正上方连续的 # 注释拼成标题；没有注释就用路径末段当标题
    //   - 写回只改 enabled 行，其余行原样保留
    public static class ProfileStore
    {
        public static string FindProfile(string configured)
        {
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;

            // 从 exe 所在目录逐级向上找：本目录 → 本目录\mods → 上级 → 上级\mods → …
            // 这样 exe 放在整合包根（mods\）能用，放在仓库 SekiroTool\SekiroModOrganizer\ 也能找到 <游戏根目录>\mods\只狼.me3
            string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
            {
                string hit = FindProfileIn(dir);
                if (hit == null) hit = FindProfileIn(Path.Combine(dir, "mods"));
                if (hit != null) return hit;
                DirectoryInfo up = Directory.GetParent(dir);
                if (up == null) break;
                dir = up.FullName;
            }
            return null;
        }

        static string FindProfileIn(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return null;
                string p1 = Path.Combine(dir, "只狼.me3");
                if (File.Exists(p1)) return p1;
                string p2 = Path.Combine(dir, "只狼整合.me3");
                if (File.Exists(p2)) return p2;
                string[] files = Directory.GetFiles(dir, "*.me3");
                if (files.Length == 0) return null;
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                return files[0];
            }
            catch { return null; }
        }

        // 清单可能是 UTF-8（me3 的要求），也可能被记事本存成 GBK。
        // 先按严格 UTF-8 解，失败再按 GBK 解，避免中文标题变乱码/识别不出。
        public static string[] ReadLinesSmart(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            string text = null;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                text = Encoding.GetEncoding(936).GetString(bytes);
            }
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        static string ValueOf(string line)
        {
            int i = line.IndexOf('=');
            return i < 0 ? "" : line.Substring(i + 1).Trim();
        }

        static string Unquote(string v)
        {
            v = v.Trim();
            if (v.Length >= 2 && (v[0] == '\'' || v[0] == '"') && v[v.Length - 1] == v[0])
                return v.Substring(1, v.Length - 2);
            return v;
        }

        // 没有上方注释时，用“这个 dll 所在的文件夹名”当标题
        static string NativeTitle(string path)
        {
            string p = (path == null ? "" : path).Replace('\\', '/').Trim();
            p = p.TrimStart('.').TrimStart('/').TrimEnd('/');
            if (p.Length == 0) return "mod";
            string[] parts = p.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "mod";
            string last = parts[parts.Length - 1];
            string ext = Path.GetExtension(last).ToLowerInvariant();
            bool isFile = ext == ".dll" || ext == ".asi";
            if (isFile)
            {
                if (parts.Length >= 2) return parts[parts.Length - 2];
                return Path.GetFileNameWithoutExtension(last);
            }
            return last;
        }

        public static List<ModEntry> Parse(string[] lines, string baseDir)
        {
            List<ModEntry> list = new List<ModEntry>();
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t != "[[natives]]" && t != "[[packages]]") continue;

                ModEntry e = new ModEntry();
                e.Section = t == "[[natives]]" ? "natives" : "packages";
                e.StartLine = i;
                e.Enabled = true;
                e.EnabledLine = -1;

                int j = i + 1;
                for (; j < lines.Length; j++)
                {
                    string s = lines[j].Trim();
                    if (s.StartsWith("[[")) break;
                    if (s.StartsWith("path")) e.Path = Unquote(ValueOf(s));
                    else if (s.StartsWith("id")) e.Id = Unquote(ValueOf(s));
                    else if (s.StartsWith("enabled"))
                    {
                        e.EnabledLine = j;
                        e.Enabled = ValueOf(s).ToLower() == "true";
                    }
                    else if (s.StartsWith("initializer")) e.HasInitializer = true;
                }

                List<string> cs = new List<string>();
                int k = i - 1;
                while (k >= 0 && lines[k].Trim() == "") k--;
                while (k >= 0 && lines[k].TrimStart().StartsWith("#"))
                {
                    cs.Insert(0, lines[k].Trim().TrimStart('#').Trim());
                    k--;
                }
                e.BlockStart = cs.Count > 0 ? k + 1 : i;
                string fallback;
                if (e.Section == "packages")
                {
                    fallback = Path.GetFileName((e.Path == null ? "mod" : e.Path).Replace('\\', '/').TrimEnd('/'));
                }
                else
                {
                    fallback = NativeTitle(e.Path);
                }
                e.Title = cs.Count > 0 ? string.Join(" ", cs.ToArray()) : fallback;

                if (!string.IsNullOrEmpty(e.Path) && !string.IsNullOrEmpty(baseDir))
                {
                    string full = Path.Combine(baseDir, e.Path.Replace('/', '\\').TrimStart('\\'));
                    e.FileOk = File.Exists(full) || Directory.Exists(full);
                }
                list.Add(e);
                i = j - 1;
            }
            // 块边界按"下一条目的块起点"来切：条目体里可能夹着下一条的注释行，
            // 若用 j-1 当结尾会把下一条的注释算进来，重排后注释会重复。
            for (int n = 0; n < list.Count; n++)
            {
                if (n + 1 < list.Count)
                {
                    int end = list[n + 1].BlockStart - 1;
                    while (end > list[n].StartLine && lines[end].Trim() == "") end--;
                    list[n].BlockEnd = end;
                }
                else
                {
                    int end = lines.Length - 1;
                    while (end > list[n].StartLine && lines[end].Trim() == "") end--;
                    list[n].BlockEnd = end;
                }
            }
            return list;
        }

        // 把 entries 的 Enabled 写回 lines 并落盘（UTF-8 无 BOM、CRLF），返回写回后的行数组
        public static string[] WriteEnabled(string path, string[] lines, List<ModEntry> entries)
        {
            List<string> copy = new List<string>(lines);
            for (int idx = entries.Count - 1; idx >= 0; idx--)
            {
                ModEntry e = entries[idx];
                string val = "enabled = " + (e.Enabled ? "true" : "false");
                if (e.EnabledLine >= 0)
                {
                    copy[e.EnabledLine] = val;
                }
                else
                {
                    copy.Insert(e.StartLine + 1, val);
                }
            }
            File.WriteAllText(path, string.Join("\r\n", copy.ToArray()) + "\r\n", new UTF8Encoding(false));
            return copy.ToArray();
        }

        // 往清单里补新块（原启动器 WriteNewBlocks 迁过来，口径不变）。
        // adds 里的条目按顺序插到 at 指向的条目之前（at = -1 表示追加到本区段末尾）。
        // 手写清单同款：enabled → id（仅 packages）→ path，路径统一用正斜杠（/）；
        // natives 不写 id（me3 的 Native 没有 id 字段），旧 natives 条目已有的 id 行保持原样。
        public static string[] WriteNewBlocks(string path, string[] lines, List<NewEntry> adds, int at)
        {
            string baseDir = Path.GetDirectoryName(path);
            List<string> copy = new List<string>(lines);
            int dropAt = at;
            foreach (NewEntry a in adds)
            {
                List<ModEntry> cur = Parse(copy.ToArray(), baseDir);
                int pos = ModOps.InsertionIndex(cur, copy, a.Section, dropAt);
                dropAt = -1;
                List<string> blk = new List<string>();
                blk.Add("# " + a.Title);
                blk.Add(a.Section == "natives" ? "[[natives]]" : "[[packages]]");
                blk.Add("enabled = true");
                if (!string.IsNullOrEmpty(a.Id))
                    blk.Add("id = \"" + ModOps.EscapeDouble(a.Id) + "\"");
                blk.Add("path = '" + ModOps.EscapeSingle((a.Path ?? "").Replace('\\', '/')) + "'");
                if (!string.IsNullOrEmpty(a.Initializer))
                    blk.Add("initializer = { function = \"" + ModOps.EscapeDouble(a.Initializer) + "\" }");
                if (pos > 0 && copy[pos - 1].Trim() != "") { copy.Insert(pos, ""); pos++; }
                copy.InsertRange(pos, blk);
                int after = pos + blk.Count;
                if (after < copy.Count && copy[after].Trim() != "") copy.Insert(after, "");
            }
            while (copy.Count > 0 && copy[copy.Count - 1].Trim() == "") copy.RemoveAt(copy.Count - 1);
            File.WriteAllText(path, string.Join("\r\n", copy.ToArray()) + "\r\n", new UTF8Encoding(false));
            return copy.ToArray();
        }

        // 按 entries 的当前顺序重排清单里的整块（含上方注释），文件头注释保留在最前。
        // 拖拽排序松手后调用：写回并返回新行数组。
        public static string[] ApplyOrder(string path, string[] lines, List<ModEntry> entries)
        {
            if (entries.Count == 0) return lines;
            int first = lines.Length;
            foreach (ModEntry e in entries) if (e.BlockStart < first) first = e.BlockStart;
            List<string> outp = new List<string>();
            for (int i = 0; i < first; i++) outp.Add(lines[i]);
            foreach (ModEntry e in entries)
            {
                List<string> blk = new List<string>();
                for (int i = e.BlockStart; i <= e.BlockEnd && i < lines.Length; i++) blk.Add(lines[i]);
                while (blk.Count > 0 && blk[blk.Count - 1].Trim() == "") blk.RemoveAt(blk.Count - 1);
                outp.AddRange(blk);
                outp.Add("");
            }
            while (outp.Count > 0 && outp[outp.Count - 1].Trim() == "") outp.RemoveAt(outp.Count - 1);
            File.WriteAllText(path, string.Join("\r\n", outp.ToArray()) + "\r\n", new UTF8Encoding(false));
            return outp.ToArray();
        }

        // 给已有条目补一行 initializer（旧版本导入的 ASI 条目缺这行时用），紧跟 path 行写回。
        public static string[] AddInitializer(string path, string[] lines, ModEntry e, string symbol)
        {
            List<string> copy = new List<string>(lines);
            int insertAt = -1;
            for (int i = e.StartLine + 1; i <= e.BlockEnd && i < copy.Count; i++)
            {
                if (copy[i].Trim().StartsWith("path")) { insertAt = i + 1; break; }
            }
            if (insertAt < 0) insertAt = Math.Min(copy.Count, e.StartLine + 1);
            copy.Insert(insertAt, "initializer = { function = \"" + ModOps.EscapeDouble(symbol) + "\" }");
            File.WriteAllText(path, string.Join("\r\n", copy.ToArray()) + "\r\n", new UTF8Encoding(false));
            return copy.ToArray();
        }

        // 摘掉一个条目整块（含上方注释与块后空行），写回并返回新行数组
        public static string[] RemoveBlock(string path, string[] lines, ModEntry e)
        {
            List<string> copy = new List<string>(lines);
            int from = Math.Max(0, e.BlockStart);
            int to = Math.Min(copy.Count - 1, e.BlockEnd);
            for (int i = to; i >= from; i--) copy.RemoveAt(i);
            while (from < copy.Count && copy[from].Trim() == "") copy.RemoveAt(from);
            File.WriteAllText(path, string.Join("\r\n", copy.ToArray()) + "\r\n", new UTF8Encoding(false));
            return copy.ToArray();
        }
    }

    // me3.exe 的查找逻辑（从原启动器 Me3Find 迁过来；只自动查找，不提供手填路径）
    public static class Me3Find
    {
        public static string Find()
        {
            foreach (string s in Candidates()) if (File.Exists(s)) return s;

            string path = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(path))
            {
                foreach (string d in path.Split(';'))
                {
                    if (d == null || d.Trim().Length == 0) continue;
                    try
                    {
                        string s = Path.Combine(d.Trim().Trim('"'), "me3.exe");
                        if (File.Exists(s)) return s;
                    }
                    catch { }
                }
            }

            string s1 = FromAppPaths();
            if (s1 != null) return s1;
            string s2 = FromRegistry();
            if (s2 != null) return s2;
            return FromFileAssociation();
        }

        public static List<string> Candidates()
        {
            List<string> list = new List<string>();
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            list.Add(Path.Combine(dir, "me3.exe"));
            list.Add(Path.Combine(dir, @"bin\me3.exe"));
            list.Add(Path.Combine(dir, @"me3\me3.exe"));
            list.Add(Path.Combine(dir, @"me3\bin\me3.exe"));

            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

            list.Add(Path.Combine(la, @"Programs\garyttierney\me3\bin\me3.exe"));
            list.Add(Path.Combine(pf, @"garyttierney\me3\bin\me3.exe"));
            list.Add(Path.Combine(pf, @"me3\me3.exe"));
            list.Add(Path.Combine(pf86, @"garyttierney\me3\bin\me3.exe"));
            list.Add(Path.Combine(pf86, @"me3\me3.exe"));
            list.Add(Path.Combine(home, @"me3\me3.exe"));
            list.Add(Path.Combine(home, @".me3\bin\me3.exe"));
            list.Add(Path.Combine(la, @"me3\bin\me3.exe"));
            list.Add(Path.Combine(la, @"Programs\me3\bin\me3.exe"));

            list.Add(Path.Combine(home, @"scoop\apps\me3\current\me3.exe"));
            list.Add(Path.Combine(home, @"scoop\shims\me3.exe"));
            list.Add(Path.Combine(common, @"chocolatey\bin\me3.exe"));
            list.Add(Path.Combine(common, @"chocolatey\lib\me3\tools\me3.exe"));
            list.Add(Path.Combine(home, @"Downloads\me3\me3.exe"));
            list.Add(Path.Combine(home, @"Downloads\me3\me3\me3.exe"));
            list.Add(Path.Combine(home, @"Desktop\me3\me3.exe"));
            list.Add(Path.Combine(home, @"Documents\me3\me3.exe"));
            list.Add(Path.Combine(appdata, @"me3\me3.exe"));
            return list;
        }

        public static string FromAppPaths()
        {
            RegistryKey[] views = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine };
            foreach (RegistryKey root in views)
            {
                try
                {
                    using (RegistryKey k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\me3.exe"))
                    {
                        if (k == null) continue;
                        string p = k.GetValue("") as string;
                        if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
                    }
                }
                catch { }
            }
            return null;
        }

        public static string FromRegistry()
        {
            RegistryKey[] roots = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine };
            string[] dirKeys = new string[] { @"Software\garyttierney\me3", @"Software\me3", @"Software\WOW6432Node\garyttierney\me3" };
            foreach (RegistryKey root in roots)
            {
                foreach (string dk in dirKeys)
                {
                    try
                    {
                        using (RegistryKey k = root.OpenSubKey(dk))
                        {
                            if (k == null) continue;
                            string s = TryDir(k.GetValue("Install_Dir") as string);
                            if (s != null) return s;
                        }
                    }
                    catch { }
                }
            }
            foreach (RegistryKey root in roots)
            {
                foreach (string sub in new string[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                                                      @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    try
                    {
                        using (RegistryKey un = root.OpenSubKey(sub))
                        {
                            if (un == null) continue;
                            foreach (string name in un.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey e = un.OpenSubKey(name))
                                    {
                                        if (e == null) continue;
                                        string dn = e.GetValue("DisplayName") as string;
                                        if (dn == null || dn.IndexOf("me3", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                        string s = TryDir(e.GetValue("InstallLocation") as string);
                                        if (s != null) return s;
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
            return null;
        }

        static string TryDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try
            {
                string s = Path.Combine(dir, @"bin\me3.exe");
                if (File.Exists(s)) return s;
                s = Path.Combine(dir, "me3.exe");
                if (File.Exists(s)) return s;
            }
            catch { }
            return null;
        }

        public static string FromFileAssociation()
        {
            try
            {
                string cls = null;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\.me3"))
                {
                    if (k != null) cls = k.GetValue("") as string;
                }
                if (string.IsNullOrEmpty(cls))
                {
                    using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(".me3"))
                    {
                        if (k != null) cls = k.GetValue("") as string;
                    }
                }
                if (string.IsNullOrEmpty(cls)) return null;

                string cmd = null;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + cls + @"\shell\open\command"))
                {
                    if (k != null) cmd = k.GetValue("") as string;
                }
                if (string.IsNullOrEmpty(cmd))
                {
                    using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(cls + @"\shell\open\command"))
                    {
                        if (k != null) cmd = k.GetValue("") as string;
                    }
                }
                string exe = ExeFromCommand(cmd);
                if (exe != null && File.Exists(exe)) return exe;
            }
            catch { }
            return null;
        }

        public static string ExeFromCommand(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return null;
            cmd = cmd.Trim();
            if (cmd.StartsWith("\""))
            {
                int end = cmd.IndexOf('"', 1);
                if (end < 2) return null;
                return cmd.Substring(1, end - 1);
            }
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            return cmd.Substring(0, i + 4).Trim();
        }
    }
}