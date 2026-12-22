using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SekiroModOrganizer
{
    // 新加的清单条目（扫描 / 拖放导入 / 还原删除 都用它）
    public struct NewEntry
    {
        public string Section;   // "natives" | "packages"
        public string Path;      // 相对 baseDir 的路径（正斜杠）
        public string Id;
        public string Title;
        public string Initializer; // 非空时写进清单：initializer = { function = "..." }
    }

    // 删除记录里的单个条目元数据（整文件夹删除时可能有多条，还原时一起写回清单）
    public class DeletedItemInfo
    {
        public string Section;
        public string Rel;
        public string Title;
        public string Id;
    }

    // 模组页的纯逻辑操作（从原启动器迁过来，口径不变）。
    // 弹窗一律由调用方用回调注入，方便单独测试 / 以后复用。
    public static class ModOps
    {
        public static readonly string[] DataDirs = new string[]
        {
            "param", "chr", "parts", "event", "map", "msg", "script", "action",
            "sound", "sfx", "mtd", "anim", "menu", "font", "shader"
        };

        public enum DropKind { Unknown, Native, Package }

        public delegate bool ConfirmReplaceDelegate(string destDir, string name, string kind);

        public class ImportResult
        {
            public List<NewEntry> Adds = new List<NewEntry>();
            public List<string> Said = new List<string>();
        }

        // ---------- 基础判断 ----------

        // 一个目录像什么 mod：有资源子目录 → 资源包；有 dll/asi → native；都没有 → 认不出
        public static DropKind KindOf(string dir, out List<string> dlls)
        {
            dlls = new List<string>();
            foreach (string d in DataDirs)
            {
                if (Directory.Exists(Path.Combine(dir, d))) return DropKind.Package;
            }
            foreach (string ext in new string[] { "*.dll", "*.asi" })
            {
                foreach (string f in Directory.GetFiles(dir, ext)) dlls.Add(f);
            }
            if (dlls.Count > 0) return DropKind.Native;
            return DropKind.Unknown;
        }

        public static bool LooksLikeMod(string dir)
        {
            foreach (string d in DataDirs) if (Directory.Exists(Path.Combine(dir, d))) return true;
            return Directory.GetFiles(dir, "*.dll").Length > 0 || Directory.GetFiles(dir, "*.asi").Length > 0;
        }

        // ---------- ASI 初始化符号 ----------

        // me3 只有写了 initializer 才会调用导出的初始化函数；ASI 插件一般导出 InitializeASI，
        // 不写这一行时 me3 只会 LoadLibrary，不会调它。这里直接读 PE 导出表确认有没有这个符号，
        // 有才自动补 initializer = { function = "InitializeASI" }（没有的照旧走 me3 默认逻辑）。
        public static string InitializerFor(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            if (!string.Equals(Path.GetExtension(file), ".asi", StringComparison.OrdinalIgnoreCase)) return null;
            return ExportsSymbol(file, "InitializeASI") ? "InitializeASI" : null;
        }

        public static bool ExportsSymbol(string file, string symbol)
        {
            try
            {
                if (!File.Exists(file) || string.IsNullOrEmpty(symbol)) return false;
                byte[] b = File.ReadAllBytes(file);
                if (b.Length < 0x40 || b[0] != (byte)'M' || b[1] != (byte)'Z') return false;
                int pe = BitConverter.ToInt32(b, 0x3C);
                if (pe <= 0 || pe + 24 > b.Length) return false;
                if (b[pe] != (byte)'P' || b[pe + 1] != (byte)'E' || b[pe + 2] != 0 || b[pe + 3] != 0) return false;
                int numSections = BitConverter.ToUInt16(b, pe + 6);
                int optSize = BitConverter.ToUInt16(b, pe + 20);
                int opt = pe + 24;
                if (opt + optSize > b.Length || optSize < 2) return false;
                ushort magic = BitConverter.ToUInt16(b, opt);
                int dataDir;
                if (magic == 0x10b) dataDir = opt + 96;
                else if (magic == 0x20b) dataDir = opt + 112;
                else return false;
                if (dataDir + 8 > b.Length) return false;
                int expRva = BitConverter.ToInt32(b, dataDir);
                int expSize = BitConverter.ToInt32(b, dataDir + 4);
                if (expRva <= 0 || expSize <= 0) return false;
                int secTable = opt + optSize;
                if (secTable + numSections * 40 > b.Length) return false;
                int expOff = RvaToOffset(b, secTable, numSections, expRva);
                if (expOff < 0 || expOff + 40 > b.Length) return false;
                int numNames = BitConverter.ToInt32(b, expOff + 24);
                int namesRva = BitConverter.ToInt32(b, expOff + 32);
                if (numNames <= 0 || numNames > 100000) return false;
                int namesOff = RvaToOffset(b, secTable, numSections, namesRva);
                if (namesOff < 0 || namesOff + numNames * 4 > b.Length) return false;
                for (int i = 0; i < numNames; i++)
                {
                    int nrva = BitConverter.ToInt32(b, namesOff + i * 4);
                    int noff = RvaToOffset(b, secTable, numSections, nrva);
                    if (noff < 0 || noff >= b.Length) continue;
                    int end = noff;
                    while (end < b.Length && b[end] != 0) end++;
                    if (end - noff != symbol.Length) continue;
                    bool eq = true;
                    for (int k = 0; k < symbol.Length; k++)
                        if (b[noff + k] != (byte)symbol[k]) { eq = false; break; }
                    if (eq) return true;
                }
                return false;
            }
            catch { return false; }
        }

        static int RvaToOffset(byte[] b, int secTable, int numSections, int rva)
        {
            for (int i = 0; i < numSections; i++)
            {
                int s = secTable + i * 40;
                if (s + 40 > b.Length) break;
                int vsize = BitConverter.ToInt32(b, s + 8);
                int va = BitConverter.ToInt32(b, s + 12);
                int rawSize = BitConverter.ToInt32(b, s + 16);
                int rawPtr = BitConverter.ToInt32(b, s + 20);
                int size = Math.Max(vsize, rawSize);
                if (rva >= va && rva < va + size) return rawPtr + (rva - va);
            }
            return -1;
        }

        // natives 条目 path 形如 natives/<文件夹>/<文件> 时，返回顶层 mod 文件夹 natives/<文件夹> 的完整路径；
        // 不在这层结构（例如直接 natives/xxx.dll）返回 null。
        public static string NativeTopFolder(string baseDir, string rel)
        {
            if (string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(rel)) return null;
            string r = rel.Replace('\\', '/').Trim().Trim('/');
            string[] parts = r.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return null;
            if (!string.Equals(parts[0], "natives", StringComparison.OrdinalIgnoreCase)) return null;
            if (parts[1] == "." || parts[1] == "..") return null;
            try { return Path.GetFullPath(Path.Combine(baseDir, parts[0], parts[1])); }
            catch { return null; }
        }

        // 压缩包里常见的"套一层同名文件夹"：剥到真正的内容目录。
        // 只在当前目录"还不像 mod"时往下走——否则 chr/param 这种单目录包会被剥穿。
        public static string UnwrapSingleDir(string dir)
        {
            for (int guard = 0; guard < 4; guard++)
            {
                if (LooksLikeMod(dir)) break;
                string[] files = Directory.GetFiles(dir);
                string[] dirs = Directory.GetDirectories(dir);
                if (files.Length == 0 && dirs.Length == 1) { dir = dirs[0]; continue; }
                break;
            }
            return dir;
        }

        public static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src))
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        public static bool IsSameOrUnder(string path, string root)
        {
            string a = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            string b = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }

        // ---------- 清单行辅助 ----------

        // 清单里 path 用单引号包，所以路径里的 ' 要处理掉（Windows 路径一般没有，防御性写）
        public static string EscapeSingle(string s)
        {
            if (s == null) return "";
            return s.Replace("'", "");
        }

        // 清单里 id 用双引号包；引号与反斜杠不能出现在 id 里
        public static string EscapeDouble(string s)
        {
            if (s == null) return "";
            return s.Replace("\"", "").Replace("\\", "");
        }

        // me3 的 id 直接用名字（实测支持中文 id），只去掉会让 TOML 引号出问题的字符；
        // 唯一性靠 used 集合保证：重名才加 -2 / -3 后缀。
        public static string UniqueId(string name, List<ModEntry> entries)
        {
            string baseId = (name ?? "").Trim();
            baseId = baseId.Replace("\"", "").Replace("'", "").Replace("\\", "").Replace("/", "").Trim();
            if (baseId.Length == 0) baseId = "mod";

            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModEntry e in entries) if (!string.IsNullOrEmpty(e.Id)) used.Add(e.Id.Trim());
            string cand = baseId;
            int n = 2;
            while (used.Contains(cand)) { cand = baseId + "-" + n; n++; }
            return cand;
        }

        // 同一次拖进来的多个 dll 会各发一个 id，这里统一去重（清单里已有 + 本次新加）。
        // natives 不用 id（me3 的 Native 没有这个字段），只给 packages 去重。
        public static void DedupeIds(List<NewEntry> adds, List<ModEntry> entries)
        {
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModEntry e in entries) if (!string.IsNullOrEmpty(e.Id)) used.Add(e.Id.Trim());
            for (int i = 0; i < adds.Count; i++)
            {
                NewEntry a = adds[i];
                if (string.Equals(a.Section, "natives", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(a.Id)) continue;
                string baseId = a.Id;
                int n = 2;
                while (used.Contains(a.Id)) { a.Id = baseId + "-" + n; n++; }
                used.Add(a.Id);
                adds[i] = a;
            }
        }

        public static ModEntry FindEntry(List<ModEntry> entries, string section, string relPath)
        {
            string b = (relPath ?? "").Replace('/', '\\').Trim();
            foreach (ModEntry e in entries)
            {
                if (e.Section != section) continue;
                if (string.Equals((e.Path ?? "").Replace('/', '\\').Trim(), b, StringComparison.OrdinalIgnoreCase))
                    return e;
            }
            return null;
        }

        public static NewEntry NewEntryOf(string section, string relPath, string nameForId, string title, List<ModEntry> entries)
        {
            NewEntry n = new NewEntry();
            n.Section = section;
            n.Path = relPath;
            // natives 在 me3 里没有 id；packages 仍用 id 作为唯一键
            n.Id = string.Equals(section, "natives", StringComparison.OrdinalIgnoreCase) ? "" : UniqueId(nameForId, entries);
            n.Title = title;
            return n;
        }

        // 落点在某张卡上且同区段 → 插到那张卡前面；否则插到本区段最后一块后面；
        // 本区段还没有条目 → 插到另一区段前面（保住"先 native 后资源包"的观感）
        public static int InsertionIndex(List<ModEntry> entries, List<string> lines, string section, int at)
        {
            if (at >= 0 && at < entries.Count && entries[at].Section == section)
                return entries[at].BlockStart;
            int lastEnd = -1;
            foreach (ModEntry e in entries) if (e.Section == section && e.BlockEnd > lastEnd) lastEnd = e.BlockEnd;
            if (lastEnd >= 0) return Math.Min(lastEnd + 1, lines.Count);
            foreach (ModEntry e in entries) if (e.Section != section) return e.BlockStart;
            return lines.Count;
        }

        // ---------- 扫描未登记的 mod ----------

        // 列出 baseDir\natives 与 baseDir\packages 里还没写进清单的 mod。
        // 已登记的条目：natives 的 path 是「目录/文件.dll」两级，packages 是一级目录。
        // 所以不能只比目录名，要同时记「完整相对路径」和「所属目录」，任一命中就算已登记。
        public static List<NewEntry> ScanCandidates(string baseDir, List<ModEntry> entries)
        {
            List<NewEntry> found = new List<NewEntry>();
            HashSet<string> knownFull = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModEntry e in entries)
            {
                if (string.IsNullOrEmpty(e.Path)) continue;
                string p = e.Path.Replace('/', '\\').Trim().ToLowerInvariant();
                knownFull.Add(p);
            }

            foreach (string section in new string[] { "natives", "packages" })
            {
                string root = Path.Combine(baseDir, section);
                if (!Directory.Exists(root)) continue;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string name = Path.GetFileName(dir);
                    if (name.StartsWith(".")) continue;
                    string relDir = (section + "\\" + name).ToLowerInvariant();

                    // 整个目录已登记（packages 的正常形态）→ 跳过
                    if (knownFull.Contains(relDir)) continue;
                    if (!LooksLikeMod(dir)) continue;      // 不像 mod 的目录跳过

                    bool isPackage = false;
                    foreach (string dd in DataDirs)
                        if (Directory.Exists(Path.Combine(dir, dd))) { isPackage = true; break; }

                    if (isPackage)
                    {
                        NewEntry n = new NewEntry();
                        n.Section = "packages";
                        n.Title = name;
                        n.Path = section + "/" + name;
                        n.Id = UniqueId(name, entries);
                        found.Add(n);
                    }
                    else
                    {
                        // natives：目录里每个 dll/asi 各算一条，但要跳过已经登记过的那个文件
                        List<string> all = new List<string>(Directory.GetFiles(dir, "*.dll"));
                        all.AddRange(Directory.GetFiles(dir, "*.asi"));
                        foreach (string lib in all)
                        {
                            string fileName = Path.GetFileName(lib);
                            string relFile = (relDir + "\\" + fileName).ToLowerInvariant();
                            if (knownFull.Contains(relFile)) continue;   // 这个 dll 已经在清单里

                            NewEntry n = new NewEntry();
                            n.Section = "natives";
                            // 新添加的 natives 标题统一用文件夹名；具体 DLL 文件名在副标题路径里
                            n.Title = name;
                            n.Path = section + "/" + name + "/" + fileName;
                            n.Initializer = InitializerFor(lib);
                            found.Add(n);
                        }
                    }
                }
            }
            return found;
        }

        // ---------- 拖放导入 ----------

        // 把拖进来的东西（mod 目录 / .zip / 单个 .dll|.asi）整理到 baseDir\natives|packages 下，
        // 返回要写进清单的新条目。confirmReplace 返回 false 表示用户拒绝覆盖，跳过该项。
        public static ImportResult ImportPaths(string baseDir, string[] paths, ConfirmReplaceDelegate confirmReplace,
            Action<string> info, Action<string> error)
        {
            ImportResult res = new ImportResult();
            if (paths == null || paths.Length == 0) return res;
            string packagesRoot = Path.Combine(baseDir, "packages");
            string nativesRoot = Path.Combine(baseDir, "natives");

            foreach (string raw in paths)
            {
                string p = (raw ?? "").Trim().Trim('"');
                if (p.Length == 0) continue;
                string temp = null;
                string label = "";
                string zipLabel = null;   // 包里没有外层文件夹时，用压缩包文件名当 mod 名
                try
                {
                    string src = p;
                    if (File.Exists(p))
                    {
                        string ext = Path.GetExtension(p).ToLowerInvariant();
                        if (ext == ".zip")
                        {
                            temp = Path.Combine(Path.GetTempPath(), "sekiro-mo-" + Guid.NewGuid().ToString("N"));
                            ZipFile.ExtractToDirectory(p, temp);
                            string unwrapped = UnwrapSingleDir(temp);
                            if (string.Equals(unwrapped, temp, StringComparison.OrdinalIgnoreCase))
                                zipLabel = Path.GetFileNameWithoutExtension(p);
                            src = unwrapped;
                        }
                        else if (ext == ".dll" || ext == ".asi")
                        {
                            // 单个 dll：放进 natives\<文件名>\，清单里只加这一个文件
                            string baseName = Path.GetFileNameWithoutExtension(p);
                            string dstDir = Path.Combine(nativesRoot, baseName);
                            if (!confirmReplace(dstDir, baseName, "native")) continue;
                            Directory.CreateDirectory(dstDir);
                            string dstFile = Path.Combine(dstDir, Path.GetFileName(p));
                            File.Copy(p, dstFile, true);
                            NewEntry one = NewEntryOf("natives", "natives/" + baseName + "/" + Path.GetFileName(p), baseName, baseName, new List<ModEntry>());
                            one.Initializer = InitializerFor(dstFile);
                            res.Adds.Add(one);
                            res.Said.Add(Path.GetFileName(p));
                            continue;
                        }
                        else
                        {
                            info("认不出这个文件：" + Path.GetFileName(p) + "\n支持 mod 文件夹、.zip、单个 .dll。");
                            continue;
                        }
                    }
                    if (!Directory.Exists(src))
                    {
                        info("找不到路径：" + p);
                        continue;
                    }

                    List<string> dlls;
                    DropKind kind = KindOf(src, out dlls);
                    label = zipLabel != null ? zipLabel : Path.GetFileName(src.TrimEnd('\\'));
                    if (kind == DropKind.Unknown)
                    {
                        info("认不出 mod 类型：" + label + "\n里面没有资源目录或 .dll。");
                        continue;
                    }

                    if (label.Length == 0) label = "mod";
                    string root = kind == DropKind.Package ? packagesRoot : nativesRoot;
                    string destDir = Path.Combine(root, label);
                    // 拖进来的本来就是 packages\X / natives\X 里的东西：不再拷一遍，只补清单
                    if (!IsSameOrUnder(src, root))
                    {
                        if (!confirmReplace(destDir, label, kind == DropKind.Package ? "资源包" : "native")) continue;
                        CopyDir(src, destDir);
                    }
                    else destDir = src;

                    if (kind == DropKind.Package)
                    {
                        res.Adds.Add(NewEntryOf("packages", "packages/" + label, label, label, new List<ModEntry>()));
                    }
                    else
                    {
                        List<string> got;
                        KindOf(destDir, out got);
                        foreach (string dll in got)
                        {
                            // natives 标题统一用文件夹名，具体 DLL 文件名在副标题路径里
                            NewEntry n = NewEntryOf("natives", "natives/" + label + "/" + Path.GetFileName(dll), label, label, new List<ModEntry>());
                            n.Initializer = InitializerFor(dll);
                            res.Adds.Add(n);
                        }
                    }
                    res.Said.Add(label);
                }
                catch (Exception ex)
                {
                    error("添加失败：" + ex.Message);
                }
                finally
                {
                    if (temp != null) { try { Directory.Delete(temp, true); } catch { } }
                }
            }
            return res;
        }

        // ---------- 改名 ----------

        // 改名：只改清单显示（注释）、id（仅 packages）、以及可选的磁盘文件夹名 / DLL 文件名。
        // natives 没有 me3 id；旧清单里已有的 id 行保持原样不动。
        // natives 的磁盘文件夹指 natives/<文件夹> 顶层目录；改文件夹名会同步更新同目录所有条目的 path。
        // 成功返回 null 并把写回结果交给调用方重新读取；失败返回给用户看的提示（此时清单未改动，
        // 磁盘改名失败或写清单失败时会尝试把已做的磁盘改名还原）。
        public static string Rename(string profilePath, string[] lines, ModEntry e, List<ModEntry> all,
            string newTitle, string newId, bool renameFolder, string newFolder, out string doneText)
        {
            return Rename(profilePath, lines, e, all, newTitle, newId, renameFolder, newFolder, false, "", out doneText);
        }

        public static string Rename(string profilePath, string[] lines, ModEntry e, List<ModEntry> all,
            string newTitle, string newId, bool renameFolder, string newFolder,
            bool renameFile, string newFile, out string doneText)
        {
            doneText = "";
            newTitle = (newTitle ?? "").Trim();
            newId = (newId ?? "").Trim();
            newFolder = (newFolder ?? "").Trim();
            newFile = (newFile ?? "").Trim();
            string oldTitle = e.Title == null ? "" : e.Title;
            string oldId = e.Id == null ? "" : e.Id;
            bool isNative = string.Equals(e.Section, "natives", StringComparison.OrdinalIgnoreCase);
            if (newTitle.Length == 0) return "标题不能为空，已取消";
            if (!isNative && newId.Length == 0) return "id 不能为空，已取消";
            if (renameFile && !isNative) renameFile = false;

            string baseDir = Path.GetDirectoryName(profilePath);
            string rel = e.Path == null ? "" : e.Path.Replace('/', '\\');
            string full = null;
            try
            {
                if (rel.Length > 0) full = Path.GetFullPath(Path.Combine(baseDir, rel));
            }
            catch (Exception ex)
            {
                return "路径无效：" + ex.Message;
            }
            if (full == null) return "路径无效，已取消";

            string topFolder = null;
            string oldFolder = "";
            string oldFileName = "";
            if (isNative)
            {
                topFolder = NativeTopFolder(baseDir, rel);
                oldFolder = topFolder == null ? "" : Path.GetFileName(topFolder);
                oldFileName = Path.GetFileName(full);
                if (renameFolder && topFolder == null)
                    return "这个条目不在 natives\\<文件夹>\\<文件> 结构里，不能重命名文件夹，已取消";
            }
            else
            {
                oldFolder = Path.GetFileName(full);
            }

            if (renameFolder && newFolder.Length == 0) return "文件夹名不能为空，已取消";
            if (renameFolder && !ValidChildName(newFolder)) return "文件夹名包含非法字符（\\ / : * ? \" < > |），已取消";
            bool doFolder = renameFolder && !string.Equals(newFolder, oldFolder, StringComparison.OrdinalIgnoreCase);

            if (renameFile)
            {
                if (newFile.Length == 0) return "DLL 文件名不能为空，已取消";
                if (!ValidChildName(newFile)) return "DLL 文件名包含非法字符（\\ / : * ? \" < > |），已取消";
                string oldExt = Path.GetExtension(oldFileName);
                string newExt = Path.GetExtension(newFile);
                if (!string.Equals(oldExt, ".dll", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(oldExt, ".asi", StringComparison.OrdinalIgnoreCase))
                    return "只支持重命名 .dll / .asi 文件，已取消";
                if (!string.Equals(oldExt, newExt, StringComparison.OrdinalIgnoreCase))
                    return "文件后缀要保持为 " + oldExt + "，已取消";
            }
            bool doFile = renameFile && !string.Equals(newFile, oldFileName, StringComparison.OrdinalIgnoreCase);

            // id 重复会静默吞掉条目（me3 用 IndexMap 按 id 收集），必须先拦
            if (!isNative && !string.Equals(newId, oldId, StringComparison.Ordinal))
            {
                foreach (ModEntry o in all)
                {
                    if (o == e || string.IsNullOrEmpty(o.Id)) continue;
                    if (string.Equals(o.Id.Trim(), newId, StringComparison.OrdinalIgnoreCase))
                        return "id「" + newId + "」已被其他条目占用，换一个。";
                }
            }

            // 先把磁盘上的校验全做完，再动文件/文件夹和清单
            string folderFull = null;
            string newFolderFull = null;
            string fileDest = null;
            string fileSource = null;
            if (isNative)
            {
                if (doFolder)
                {
                    folderFull = topFolder;
                    if (!Directory.Exists(folderFull)) return "找不到文件夹：natives\\" + oldFolder;
                    newFolderFull = Path.Combine(Path.GetDirectoryName(folderFull), newFolder);
                    if (Directory.Exists(newFolderFull) || File.Exists(newFolderFull))
                        return "目标文件夹已存在：" + newFolderFull + "\n换个名字。";
                }
                if (doFile)
                {
                    if (!File.Exists(full)) return "找不到文件：" + rel;
                    string workingFolder = doFolder ? newFolderFull
                        : (topFolder != null ? topFolder : Path.GetDirectoryName(full));
                    fileDest = Path.Combine(workingFolder, newFile);
                    if (File.Exists(fileDest) || Directory.Exists(fileDest))
                        return "目标文件已存在：" + fileDest + "\n换个名字。";
                    fileSource = full;
                }
            }
            else if (doFolder)
            {
                folderFull = full;
                if (!Directory.Exists(folderFull)) return "找不到文件夹：" + rel;
                newFolderFull = Path.Combine(Path.GetDirectoryName(folderFull), newFolder);
                if (Directory.Exists(newFolderFull) || File.Exists(newFolderFull))
                    return "目标文件夹已存在：" + newFolderFull + "\n换个名字。";
            }

            // 真正改磁盘：文件夹先改，再改里面的 DLL 文件名；后面写清单失败就按相反顺序还原
            bool folderMoved = false;
            bool fileMoved = false;
            string movedFileSource = null;
            string movedFileDest = fileDest;
            try
            {
                if (doFolder)
                {
                    Directory.Move(folderFull, newFolderFull);
                    folderMoved = true;
                }
                if (doFile)
                {
                    movedFileSource = doFolder ? Path.Combine(newFolderFull, oldFileName) : fileSource;
                    File.Move(movedFileSource, movedFileDest);
                    fileMoved = true;
                }
            }
            catch (Exception ex)
            {
                RollbackDiskRename(folderMoved, folderFull, newFolderFull, fileMoved, movedFileSource, movedFileDest);
                return "重命名失败，清单未改动：" + ex.Message;
            }

            // 组装要改 path 的条目（natives 整文件夹改名时，同目录其他条目也要一起更新）
            List<ModEntry> pathTargets = new List<ModEntry>();
            if (isNative)
            {
                if (doFolder)
                {
                    foreach (ModEntry o in all)
                    {
                        if (o.Section != "natives") continue;
                        string orel = o.Path == null ? "" : o.Path.Replace('/', '\\');
                        string otop = NativeTopFolder(baseDir, orel);
                        if (otop != null && string.Equals(otop, topFolder, StringComparison.OrdinalIgnoreCase))
                            pathTargets.Add(o);
                    }
                    if (!pathTargets.Contains(e)) pathTargets.Add(e);
                }
                else if (doFile)
                {
                    pathTargets.Add(e);
                }
            }
            else if (doFolder)
            {
                pathTargets.Add(e);
            }

            // 改清单：先更新所有受影响条目的 path 行和 packages 的 id 行（此时还没插入标题行，行号稳定）
            List<string> copy = new List<string>(lines);
            foreach (ModEntry o in pathTargets)
            {
                string updated = null;
                if (isNative)
                    updated = RenameNativePath(o.Path, oldFolder, doFolder ? newFolder : null,
                        (o == e && doFile) ? newFile : null);
                else if (doFolder && o == e)
                    updated = RenamePackagePath(o.Path, newFolder);
                if (updated == null) continue;
                int to = Math.Min(copy.Count - 1, o.BlockEnd);
                for (int i = o.StartLine + 1; i <= to; i++)
                {
                    string t = copy[i].Trim();
                    if (t.StartsWith("[[")) break;
                    if (t.StartsWith("path"))
                    {
                        copy[i] = "path = '" + EscapeSingle(updated.Replace('\\', '/')) + "'";
                        break;
                    }
                }
            }
            if (!isNative && !string.Equals(newId, oldId, StringComparison.Ordinal))
            {
                int to = Math.Min(copy.Count - 1, e.BlockEnd);
                for (int i = e.StartLine + 1; i <= to; i++)
                {
                    string t = copy[i].Trim();
                    if (t.StartsWith("[[")) break;
                    if (t.StartsWith("id"))
                    {
                        copy[i] = "id = \"" + EscapeDouble(newId) + "\"";
                        break;
                    }
                }
            }

            // 再改标题行（没有注释就在条目前面插一行）
            int titleLine = -1;
            for (int i = e.BlockStart; i <= e.BlockEnd && i < copy.Count; i++)
            {
                string t = copy[i].Trim();
                if (t.StartsWith("#")) { titleLine = i; break; }
                if (t.StartsWith("[[")) break;
            }
            if (titleLine >= 0) copy[titleLine] = "# " + newTitle;
            else copy.Insert(e.BlockStart, "# " + newTitle);

            try
            {
                File.WriteAllText(profilePath, string.Join("\r\n", copy.ToArray()) + "\r\n", new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                bool restored = RollbackDiskRename(folderMoved, folderFull, newFolderFull, fileMoved, movedFileSource, movedFileDest);
                string extra = (doFolder || doFile)
                    ? (restored ? "\n（磁盘改名已还原）" : "\n（磁盘改名未能完全还原，请手动检查）")
                    : "";
                return "写清单失败：" + ex.Message + extra;
            }

            List<string> done = new List<string>();
            if (newTitle != oldTitle) done.Add("标题");
            if (!isNative && newId != oldId) done.Add("id");
            if (doFolder) done.Add("文件夹");
            if (doFile) done.Add("DLL 文件名");
            doneText = done.Count == 0 ? "无变化" : string.Join("、", done.ToArray());
            return null;
        }

        static bool ValidChildName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name == "." || name == "..") return false;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            if (name.EndsWith(" ") || name.EndsWith(".")) return false;
            return true;
        }

        static string RenameNativePath(string rawPath, string oldFolder, string newFolder, string newFile)
        {
            string p = (rawPath ?? "").Replace('\\', '/').Trim();
            if (p.Length == 0) return rawPath;
            string[] parts = p.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return rawPath;
            if (!string.Equals(parts[0], "natives", StringComparison.OrdinalIgnoreCase)) return rawPath;
            bool changed = false;
            if (!string.IsNullOrEmpty(newFolder) && !string.IsNullOrEmpty(oldFolder)
                && parts.Length >= 3 && string.Equals(parts[1], oldFolder, StringComparison.OrdinalIgnoreCase))
            {
                parts[1] = newFolder;
                changed = true;
            }
            if (!string.IsNullOrEmpty(newFile))
            {
                parts[parts.Length - 1] = newFile;
                changed = true;
            }
            return changed ? string.Join("/", parts) : rawPath;
        }

        static string RenamePackagePath(string rawPath, string newFolder)
        {
            string p = (rawPath ?? "").Replace('\\', '/').TrimEnd('/');
            int cut = p.LastIndexOf('/');
            return cut >= 0 ? p.Substring(0, cut + 1) + newFolder : newFolder;
        }

        static bool RollbackDiskRename(bool folderMoved, string folderFull, string newFolderFull,
            bool fileMoved, string fileSource, string fileDest)
        {
            bool ok = true;
            if (fileMoved && !string.IsNullOrEmpty(fileSource) && !string.IsNullOrEmpty(fileDest))
            {
                try { File.Move(fileDest, fileSource); }
                catch { ok = false; }
            }
            if (folderMoved && !string.IsNullOrEmpty(folderFull) && !string.IsNullOrEmpty(newFolderFull))
            {
                try { Directory.Move(newFolderFull, folderFull); }
                catch { ok = false; }
            }
            return ok;
        }

        // ---------- 删除记录（供「还原删除」用） ----------

        // 删除记录存在合并后的设置目录：%LOCALAPPDATA%\SekiroTool\SekiroModOrganizer\删除记录.txt
        // 每行：时间|section|相对路径|绝对路径|标题[|额外条目 Base64]（最多留 20 条）。
        // 第 6 段记录被一起摘掉的所有条目元数据（整文件夹删除时可能有多条）；旧 5 段记录仍可读取。
        public static string DeletedLogPath()
        {
            return Path.Combine(AppSettings.SettingsDir(), "删除记录.txt");
        }

        public static void RememberDeleted(string title, string section, string rel, string full)
        {
            List<DeletedItemInfo> one = new List<DeletedItemInfo>();
            DeletedItemInfo it = new DeletedItemInfo();
            it.Section = section;
            it.Rel = rel;
            it.Title = title;
            it.Id = "";
            one.Add(it);
            RememberDeleted(title, section, rel, full, one);
        }

        public static void RememberDeleted(string title, string section, string rel, string full, List<DeletedItemInfo> items)
        {
            try
            {
                string logPath = DeletedLogPath();
                List<string> keep = new List<string>();
                if (File.Exists(logPath))
                {
                    try
                    {
                        foreach (string ln in File.ReadAllLines(logPath, Encoding.UTF8))
                        {
                            string[] p = ln.Split('|');
                            // 保留"文件还在回收站里"的记录；已经还原的（磁盘上又有了）丢掉
                            if (p.Length >= 4 && !(File.Exists(p[3]) || Directory.Exists(p[3]))) keep.Add(ln);
                        }
                    }
                    catch { }
                }
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "|" + section + "|" + rel + "|" + full + "|" + title;
                string extra = EncodeDeletedItems(items);
                if (extra.Length > 0) line += "|" + extra;
                keep.Add(line);
                while (keep.Count > 20) keep.RemoveAt(0);
                File.WriteAllLines(logPath, keep.ToArray(), new UTF8Encoding(false));
            }
            catch { }   // 记不上不影响删除本身
        }

        // 每条条目编码为 Base64(section \t rel \t title \t id)，再用逗号拼起来；
        // Base64 不带 | 和逗号，塞进删除记录的追加字段不会破坏原有分列。
        public static string EncodeDeletedItems(List<DeletedItemInfo> items)
        {
            if (items == null || items.Count == 0) return "";
            List<string> parts = new List<string>();
            foreach (DeletedItemInfo it in items)
            {
                string raw = (it.Section ?? "") + "\t" + (it.Rel ?? "") + "\t" + (it.Title ?? "") + "\t" + (it.Id ?? "");
                parts.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(raw)));
            }
            return string.Join(",", parts.ToArray());
        }

        public static List<DeletedItemInfo> DecodeDeletedItems(string extra)
        {
            List<DeletedItemInfo> res = new List<DeletedItemInfo>();
            if (string.IsNullOrEmpty(extra)) return res;
            foreach (string p in extra.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string raw = Encoding.UTF8.GetString(Convert.FromBase64String(p));
                    string[] a = raw.Split(new char[] { '\t' });
                    if (a.Length < 4) continue;
                    DeletedItemInfo it = new DeletedItemInfo();
                    it.Section = a[0];
                    it.Rel = a[1];
                    it.Title = a.Length > 4 ? string.Join("\t", a, 2, a.Length - 3) : a[2];
                    it.Id = a[a.Length - 1];
                    res.Add(it);
                }
                catch { }
            }
            return res;
        }
    }
}