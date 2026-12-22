using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 模组页：读 / 写 mods 目录下的 .me3 清单。
    // 功能：开关、搜索、全部开/关、打开目录、重新读取、启动游戏、
    //      拖放导入、右键（修改名称 / 打开位置 / 删除模组 / 还原删除）、扫描新 mod、拖拽排序。
    public class ModsPage : UserControl
    {
        private AppSettings _settings;
        private string _profilePath;
        private string[] _lines = new string[0];
        private List<ModEntry> _entries = new List<ModEntry>();
        private bool _restoreBusy;   // 后台从回收站还原进行中

        private ModListView _list;
        private UiInput _search;
        private Label _summary;
        private AccentButton _launch;
        private GameLauncher _launcher;

        public Action<string> StatusSink;

        public ModsPage(AppSettings settings)
        {
            _settings = settings;
            BackColor = Ui.Page;
            Padding = new Padding(22, 2, 22, 6);
            Font = new Font("Microsoft YaHei UI", 9f);

            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 42;
            top.BackColor = Ui.Page;

            _summary = new Label();
            _summary.AutoSize = true;
            _summary.Font = new Font("Microsoft YaHei UI", 9f);
            _summary.ForeColor = Ui.TextSub;
            _summary.Location = new Point(0, 7);

            _search = new UiInput();
            _search.SearchIcon = true;
            _search.Cue = "搜索 mod（标题 / 路径）";
            _search.Size = new Size(250, 30);
            _search.TextChanged += delegate
            {
                _list.SetFilter(_search.Text);
            };
            top.Controls.Add(_summary);
            top.Controls.Add(_search);
            top.Resize += delegate
            {
                _search.Location = new Point(Math.Max(0, top.ClientSize.Width - _search.Width), 2);
            };

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 54;
            bottom.BackColor = Ui.Page;

            _launch = new AccentButton();
            _launch.Text = "启动游戏";
            _launch.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            _launch.Size = new Size(150, 40);
            _launch.Location = new Point(0, 4);
            _launch.Click += delegate { if (_launcher != null) _launcher.Launch(); };
            bottom.Controls.Add(_launch);

            FlatLink all = new FlatLink();
            all.Text = "全部开启";
            all.Size = new Size(70, 26);
            all.Location = new Point(166, 12);
            all.Click += delegate { SetAll(true); };
            bottom.Controls.Add(all);

            FlatLink none = new FlatLink();
            none.Text = "全部关闭";
            none.Size = new Size(70, 26);
            none.Location = new Point(238, 12);
            none.Click += delegate { SetAll(false); };
            bottom.Controls.Add(none);

            FlatLink folder = new FlatLink();
            folder.Text = "打开目录";
            folder.Size = new Size(70, 26);
            folder.Location = new Point(310, 12);
            folder.Click += delegate { OpenFolder(); };
            bottom.Controls.Add(folder);

            FlatLink scan = new FlatLink();
            scan.Text = "扫描新 mod";
            scan.Size = new Size(84, 26);
            scan.Location = new Point(382, 12);
            scan.Click += delegate { ScanForNewMods(); };
            bottom.Controls.Add(scan);

            FlatLink reload = new FlatLink();
            reload.Text = "重新读取";
            reload.Size = new Size(78, 26);
            reload.Location = new Point(470, 12);
            reload.Click += delegate
            {
                Reload();
                Say("已重新读取清单");
            };
            bottom.Controls.Add(reload);

            FlatLink cfg = new FlatLink();
            cfg.Text = "打开设置目录";
            cfg.Size = new Size(104, 26);
            cfg.Location = new Point(552, 12);
            cfg.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + AppSettings.SettingsDir() + "\""); }
                catch (Exception ex) { Say("打开设置目录失败：" + ex.Message); }
            };
            bottom.Controls.Add(cfg);

            FlatLink me3 = new FlatLink();
            me3.Text = "打开.me3";
            me3.Size = new Size(78, 26);
            me3.Location = new Point(660, 12);
            me3.Click += delegate { OpenProfile(); };
            bottom.Controls.Add(me3);

            _list = new ModListView();
            _list.Dock = DockStyle.Fill;
            _list.ToggleRequested += delegate(int idx) { ToggleEntry(idx); };
            _list.RenameRequested += delegate(int idx) { RenameEntry(idx); };
            _list.RevealRequested += delegate(int idx) { RevealEntry(idx); };
            _list.DeleteRequested += delegate(int idx) { DeleteEntry(idx); };
            _list.RestoreLastRequested += delegate { RestoreLastDeleted(); };
            _list.FilesDropped += delegate(string[] paths, int at) { ImportDropped(paths, at); };
            _list.OrderChanged += delegate { OnOrderChanged(); };

            // 拖到标题 / 底部按钮这些非列表区域也接住，统一当"放到区段末尾"
            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e)
            {
                e.Effect = (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                    ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                string[] ps = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (ps != null && ps.Length > 0) ImportDropped(ps, -1);
            };

            Controls.Add(_list);
            Controls.Add(bottom);
            Controls.Add(top);
        }

        // 页面显示 / 重新读取时调用：从磁盘重读清单
        public void Reload()
        {
            _profilePath = ProfileStore.FindProfile(_settings.ProfilePath);
            if (_profilePath == null)
            {
                _lines = new string[0];
                _entries = new List<ModEntry>();
                _list.Rebind(_entries, _search.Text);
                _summary.Text = "没找到 .me3 清单：把 exe 放到整合包根目录，或在设置的「清单路径=」填上清单完整路径";
                return;
            }
            try
            {
                _lines = ProfileStore.ReadLinesSmart(_profilePath);
                _entries = ProfileStore.Parse(_lines, Path.GetDirectoryName(_profilePath));
            }
            catch (Exception ex)
            {
                _lines = new string[0];
                _entries = new List<ModEntry>();
                _summary.Text = "读取清单失败：" + ex.Message;
            }
            _list.Rebind(_entries, _search.Text);
            RefreshSummary();
        }

        void RefreshSummary()
        {
            if (_profilePath == null) return;
            int nAll = 0, nOn = 0, pAll = 0, pOn = 0, missing = 0;
            foreach (ModEntry e in _entries)
            {
                if (e.Section == "natives") { nAll++; if (e.Enabled) nOn++; }
                else { pAll++; if (e.Enabled) pOn++; }
                if (!e.FileOk) missing++;
            }
            string s = "清单 " + Path.GetFileName(_profilePath) + " · 原生 DLL " + nOn + "/" + nAll + " 启用 · 资源包 " + pOn + "/" + pAll + " 启用";
            if (missing > 0) s += " · " + missing + " 项路径缺失";
            _summary.Text = s;
        }

        void ToggleEntry(int idx)
        {
            if (_profilePath == null || idx < 0 || idx >= _entries.Count) return;
            ModEntry e = _entries[idx];
            bool want = !e.Enabled;
            try
            {
                e.Enabled = want;
                _lines = ProfileStore.WriteEnabled(_profilePath, _lines, _entries);
                _entries = ProfileStore.Parse(_lines, Path.GetDirectoryName(_profilePath));
                _list.Rebind(_entries, _search.Text);
                RefreshSummary();
                Say((want ? "已开启：" : "已关闭：") + e.Title + "（已写入 " + Path.GetFileName(_profilePath) + "）");
            }
            catch (Exception ex)
            {
                e.Enabled = !want;
                _list.Rebind(_entries, _search.Text);
                UiDialog.Error(FindForm(), "保存失败", "写入清单失败：" + ex.Message);
            }
        }

        void SetAll(bool on)
        {
            if (_profilePath == null) return;
            if (_entries.Count == 0) return;
            try
            {
                foreach (ModEntry e in _entries) e.Enabled = on;
                _lines = ProfileStore.WriteEnabled(_profilePath, _lines, _entries);
                _entries = ProfileStore.Parse(_lines, Path.GetDirectoryName(_profilePath));
                _list.Rebind(_entries, _search.Text);
                RefreshSummary();
                Say((on ? "已全部开启" : "已全部关闭") + "（已写入 " + Path.GetFileName(_profilePath) + "）");
            }
            catch (Exception ex)
            {
                UiDialog.Error(FindForm(), "保存失败", "写入清单失败：" + ex.Message);
                Reload();
            }
        }

        void OpenFolder()
        {
            if (_profilePath == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + _profilePath + "\""); }
            catch (Exception ex) { Say("打开目录失败：" + ex.Message); }
        }

        // 用记事本打开当前正在用的 .me3 清单编辑（文件名不固定，按自动查找 / 设置里的清单路径来）
        void OpenProfile()
        {
            string path = ProfileStore.FindProfile(_settings.ProfilePath);
            if (string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(_profilePath) && File.Exists(_profilePath))
                path = _profilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Say("没找到 .me3 清单");
                return;
            }
            try
            {
                Process.Start("notepad.exe", "\"" + path + "\"");
                Say("已用记事本打开 " + Path.GetFileName(path));
            }
            catch (Exception ex) { Say("打开 .me3 失败：" + ex.Message); }
        }

        // ---------- 拖拽排序：松手后把新顺序写回清单 ----------

        void OnOrderChanged()
        {
            if (_profilePath == null) return;
            try
            {
                _lines = ProfileStore.ApplyOrder(_profilePath, _lines, _entries);
                _lines = ProfileStore.ReadLinesSmart(_profilePath);
                _entries = ProfileStore.Parse(_lines, Path.GetDirectoryName(_profilePath));
                _list.Rebind(_entries, _search.Text);
                RefreshSummary();
                Say("顺序已写入 " + Path.GetFileName(_profilePath));
            }
            catch (Exception ex)
            {
                UiDialog.Error(FindForm(), "保存失败", "写入清单失败：" + ex.Message);
                Reload();
            }
        }

        // ---------- 扫描新 mod ----------

        void ScanForNewMods()
        {
            if (_profilePath == null) return;
            string baseDir = Path.GetDirectoryName(_profilePath);
            List<NewEntry> found = ModOps.ScanCandidates(baseDir, _entries);
            if (found.Count == 0)
            {
                Say("扫描完毕：natives / packages 下没有未登记的 mod");
                return;
            }

            using (ScanDialog dlg = new ScanDialog(found))
            {
                UiDialog.PlaceCentered(dlg, FindForm());
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) { Say("已取消添加"); return; }
                List<NewEntry> picked = dlg.Picked;
                if (picked.Count == 0) { Say("没有选中任何条目"); return; }
                try
                {
                    _lines = ProfileStore.WriteNewBlocks(_profilePath, _lines, picked, -1);
                }
                catch (Exception ex)
                {
                    UiDialog.Error(FindForm(), "扫描新 mod", "写入清单失败：" + ex.Message);
                    return;
                }
                Reload();
                Say("已添加 " + picked.Count + " 个 mod 到清单");
            }
        }

        // ---------- 拖放导入 ----------

        void ImportDropped(string[] paths, int at)
        {
            if (paths == null || paths.Length == 0) return;
            if (_profilePath == null)
            {
                UiDialog.Error(FindForm(), "添加 Mod", "没找到 .me3 清单，不能导入。");
                return;
            }
            string baseDir = Path.GetDirectoryName(_profilePath);
            IWin32Window owner = FindForm();

            ModOps.ImportResult res = ModOps.ImportPaths(baseDir, paths,
                delegate(string destDir, string name, string kind) { return ConfirmReplace(destDir, name, kind); },
                delegate(string msg) { UiDialog.Info(owner, "添加 Mod", msg); },
                delegate(string msg) { UiDialog.Error(owner, "添加 Mod", msg); });

            if (res.Adds.Count == 0) { RefreshSummary(); return; }

            // 清单里已经有同一路径的：不重复加，只把它打开；旧条目缺 ASI initializer 的顺手补上
            bool touched = false;
            List<NewEntry> final = new List<NewEntry>();
            List<NewEntry> fixInit = new List<NewEntry>();
            foreach (NewEntry a in res.Adds)
            {
                ModEntry old = ModOps.FindEntry(_entries, a.Section, a.Path);
                if (old != null)
                {
                    if (!old.Enabled) { old.Enabled = true; touched = true; }
                    if (!string.IsNullOrEmpty(a.Initializer) && !old.HasInitializer) fixInit.Add(a);
                    continue;
                }
                final.Add(a);
            }

            try
            {
                if (touched || final.Count > 0)
                {
                    _lines = ProfileStore.WriteEnabled(_profilePath, _lines, _entries);
                    _entries = ProfileStore.Parse(_lines, baseDir);
                    if (final.Count > 0)
                    {
                        ModOps.DedupeIds(final, _entries);
                        _lines = ProfileStore.WriteNewBlocks(_profilePath, _lines, final, at);
                        _entries = ProfileStore.Parse(_lines, baseDir);
                    }
                }
                if (fixInit.Count > 0)
                {
                    _entries = ProfileStore.Parse(_lines, baseDir);
                    foreach (NewEntry fx in fixInit)
                    {
                        ModEntry cur = ModOps.FindEntry(_entries, fx.Section, fx.Path);
                        if (cur == null || cur.HasInitializer) continue;
                        _lines = ProfileStore.AddInitializer(_profilePath, _lines, cur, fx.Initializer);
                        _entries = ProfileStore.Parse(_lines, baseDir);
                    }
                }
            }
            catch (Exception ex)
            {
                UiDialog.Error(owner, "添加 Mod", "写入清单失败：" + ex.Message);
                Reload();
                return;
            }

            Reload();
            string names = string.Join("、", res.Said.ToArray());
            Say(final.Count > 0
                ? "已添加 " + names + "，已写入 " + Path.GetFileName(_profilePath)
                : "已在列表里，已启用 " + names);
        }

        bool ConfirmReplace(string destDir, string name, string kind)
        {
            if (!Directory.Exists(destDir) && !File.Exists(destDir)) return true;
            if (!UiDialog.Confirm(FindForm(), "添加 Mod",
                "已有同名的" + kind + "：" + name + "\n覆盖它吗？",
                "覆盖", true))
                return false;
            try
            {
                if (Directory.Exists(destDir)) Directory.Delete(destDir, true);
                else File.Delete(destDir);
            }
            catch (Exception ex)
            {
                UiDialog.Error(FindForm(), "添加 Mod", "删不掉旧文件：" + ex.Message);
                return false;
            }
            return true;
        }

        // ---------- 右键菜单：打开位置 / 修改名称 / 删除 / 还原 ----------

        // 打开这个 mod 在磁盘上的位置：
        // packages 下 path 指向目录 → 打开该目录本身；natives 下指向具体 dll → 用 /select, 选中该文件
        void RevealEntry(int idx)
        {
            if (_profilePath == null || idx < 0 || idx >= _entries.Count) return;
            ModEntry e = _entries[idx];
            string title = e.Title == null || e.Title.Length == 0 ? e.Id : e.Title;

            string baseDir = Path.GetDirectoryName(_profilePath);
            string rel = e.Path == null ? "" : e.Path.Replace('/', '\\');
            if (rel.Length == 0)
            {
                Say("「" + title + "」没有登记路径，无法定位");
                return;
            }

            string full;
            try { full = Path.GetFullPath(Path.Combine(baseDir, rel)); }
            catch (Exception ex) { Say("路径无效：" + ex.Message); return; }

            try
            {
                bool isDir = Directory.Exists(full);
                bool isFile = !isDir && File.Exists(full);

                if (isFile)
                {
                    Process.Start("explorer.exe", "/select,\"" + full + "\"");
                    Say("已定位：" + rel);
                }
                else if (isDir)
                {
                    Process.Start("explorer.exe", "\"" + full + "\"");
                    Say("已打开：" + rel);
                }
                else
                {
                    // 磁盘上没有：退回到父目录，别让用户点了没反应
                    string parent = Path.GetDirectoryName(full);
                    if (parent != null && Directory.Exists(parent))
                    {
                        Process.Start("explorer.exe", "\"" + parent + "\"");
                        Say("「" + rel + "」不在磁盘上（清单里登记了但找不到），已打开上级目录");
                    }
                    else
                    {
                        Say("找不到位置：" + rel + "（磁盘上没有，上级目录也不存在）");
                    }
                }
            }
            catch (Exception ex)
            {
                Say("打开文件位置失败：" + ex.Message);
            }
        }

        // 改名：可以只改标题（清单注释），也可以同时改 id（仅 packages）、改文件夹名、改 DLL 文件名（仅 natives）。
        // natives 没有 me3 id：改名窗不显示 id 栏，旧清单里已有的 id 行保持原样；
        // natives 的文件夹名要取 natives/<文件夹> 的顶层文件夹（不是 DLL 文件名）。
        void RenameEntry(int idx)
        {
            if (_profilePath == null || idx < 0 || idx >= _entries.Count) return;
            ModEntry e = _entries[idx];
            bool isNative = e.Section == "natives";
            string oldTitle = e.Title == null ? "" : e.Title;
            string oldId = e.Id == null ? "" : e.Id;
            string baseDir = Path.GetDirectoryName(_profilePath);
            string rel = e.Path == null ? "" : e.Path.Replace('/', '\\');
            string full = rel.Length == 0 ? null : Path.GetFullPath(Path.Combine(baseDir, rel));

            string oldFolder = "";
            string oldDllFile = "";
            bool allowFolder = false;
            if (isNative)
            {
                string top = ModOps.NativeTopFolder(baseDir, rel);
                if (top != null)
                {
                    oldFolder = Path.GetFileName(top);
                    allowFolder = true;
                }
                oldDllFile = full == null ? "" : Path.GetFileName(full);
            }
            else
            {
                oldFolder = full == null ? "" : Path.GetFileName(full);
                allowFolder = true;
            }

            using (RenameDialog dlg = new RenameDialog(oldTitle, oldId, oldFolder,
                !isNative, isNative, oldDllFile, allowFolder))
            {
                UiDialog.PlaceCentered(dlg, FindForm());
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;

                string newTitle = dlg.TitleValue.Trim();
                string newId = dlg.IdValue.Trim();
                string newFolder = dlg.FolderValue.Trim();
                string newDllFile = dlg.DllFileValue.Trim();

                string done;
                string err = ModOps.Rename(_profilePath, _lines, e, _entries,
                    newTitle, newId, dlg.RenameFolder, newFolder,
                    dlg.RenameDllFile, newDllFile, out done);
                if (err != null)
                {
                    UiDialog.Info(FindForm(), "修改名称", err);
                    return;
                }
                Reload();
                Say("已修改：" + done);
            }
        }

        // 删除 = 从清单里摘掉整块 + 把磁盘上的东西移进回收站（绝不直接删）。
        // natives 条目按"整个 mod 文件夹"删的规则：
        //   - 文件夹里只有当前这 1 条清单条目：连同 natives/<文件夹> 整个目录一起删（带走配置/依赖）
        //   - 同文件夹有 2 条及以上清单条目：弹窗让用户选「仅删除此 DLL」或「删除整个文件夹」
        //   - 不在 natives/<文件夹>/<文件> 结构里的退回单文件
        void DeleteEntry(int idx)
        {
            if (_profilePath == null || idx < 0 || idx >= _entries.Count) return;
            ModEntry e = _entries[idx];
            string title = e.Title == null || e.Title.Length == 0 ? e.Id : e.Title;
            if (string.IsNullOrEmpty(title)) title = e.Path;

            string baseDir = Path.GetDirectoryName(_profilePath);
            string rel = e.Path == null ? "" : e.Path.Replace('/', '\\');
            string full = rel.Length == 0 ? null : Path.GetFullPath(Path.Combine(baseDir, rel));

            List<ModEntry> victims = new List<ModEntry>();
            victims.Add(e);
            string deleteTarget = full;
            string showPath = rel;
            bool folderDelete = false;
            string topFolder = null;
            bool confirmed = false;

            if (e.Section == "natives")
            {
                string top = ModOps.NativeTopFolder(baseDir, rel);
                if (top != null && Directory.Exists(top))
                {
                    topFolder = top;
                    List<ModEntry> folderEntries = new List<ModEntry>();
                    foreach (ModEntry o in _entries)
                    {
                        if (o.Section != "natives") continue;
                        string orel = o.Path == null ? "" : o.Path.Replace('/', '\\');
                        string otop = ModOps.NativeTopFolder(baseDir, orel);
                        if (otop != null && string.Equals(otop, top, StringComparison.OrdinalIgnoreCase))
                            folderEntries.Add(o);
                    }
                    if (folderEntries.Count == 0) folderEntries.Add(e);
                    string folderRel = "natives\\" + Path.GetFileName(top);

                    if (folderEntries.Count == 1)
                    {
                        folderDelete = true;
                        deleteTarget = top;
                        showPath = folderRel;
                        victims = new List<ModEntry>(folderEntries);
                    }
                    else
                    {
                        using (NativeDeleteDialog dlg = new NativeDeleteDialog(title, Path.GetFileName(rel), folderRel, folderEntries.Count))
                        {
                            UiDialog.PlaceCentered(dlg, FindForm());
                            dlg.ShowDialog(FindForm());
                            if (dlg.Choice == NativeDeleteChoice.Cancel)
                            {
                                Say("已取消删除");
                                return;
                            }
                            confirmed = true;
                            if (dlg.Choice == NativeDeleteChoice.WholeFolder)
                            {
                                folderDelete = true;
                                deleteTarget = top;
                                showPath = folderRel;
                                victims = new List<ModEntry>(folderEntries);
                            }
                            else
                            {
                                folderDelete = false;
                                deleteTarget = full;
                                showPath = rel;
                                victims = new List<ModEntry>();
                                victims.Add(e);
                            }
                        }
                    }
                }
            }

            bool targetIsDir = deleteTarget != null && Directory.Exists(deleteTarget);
            bool onDisk = targetIsDir || (deleteTarget != null && File.Exists(deleteTarget));

            if (!confirmed)
            {
                string msg;
                if (!onDisk)
                {
                    msg = "删除「" + title + "」？\n\n磁盘上没有这个文件，只从清单移除。";
                }
                else if (folderDelete || targetIsDir)
                {
                    msg = "删除「" + title + "」？\n\n会把整个文件夹 " + showPath + " 移到回收站"
                        + (victims.Count > 1 ? "，并一并移除 " + victims.Count + " 条清单条目" : "，清单条目一并移除") + "。";
                }
                else
                {
                    msg = "删除「" + title + "」？\n\n文件会移到回收站，清单条目一并移除。";
                }
                if (!UiDialog.Confirm(FindForm(), "删除模组", msg, "删除", true))
                {
                    Say("已取消删除");
                    return;
                }
            }

            // 1) 先删到回收站。失败就不改清单，保证两边一致。
            if (onDisk)
            {
                try
                {
                    if (!Native.Recycle(deleteTarget))
                    {
                        UiDialog.Error(FindForm(), "删除失败", "删到回收站失败，清单未改动。\n请先关闭占用它的程序。");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    UiDialog.Error(FindForm(), "删除失败", "删到回收站出错：" + ex.Message + "\n清单未改动。");
                    return;
                }
            }

            // 2) 再摘清单块并写回（从下往上摘，行号不会互相影响）
            try
            {
                List<ModEntry> ordered = new List<ModEntry>(victims);
                ordered.Sort(delegate(ModEntry a, ModEntry b) { return b.BlockStart.CompareTo(a.BlockStart); });
                foreach (ModEntry v in ordered)
                    _lines = ProfileStore.RemoveBlock(_profilePath, _lines, v);
            }
            catch (Exception ex)
            {
                UiDialog.Error(FindForm(), "删除失败", "写清单失败：" + ex.Message);
                Reload();
                return;
            }

            // 单文件删除后，如果同目录已经空掉，顺手收掉空文件夹（还原文件时 RecycleStore 会自动重建父目录）
            if (onDisk && !folderDelete && topFolder != null && Directory.Exists(topFolder))
            {
                try
                {
                    if (Directory.GetFiles(topFolder).Length == 0 && Directory.GetDirectories(topFolder).Length == 0)
                        Directory.Delete(topFolder, false);
                }
                catch { }
            }

            // 3) 记一笔，供"还原删除"用（整文件夹删除时记录文件夹路径和全部被摘条目的元数据）
            if (onDisk)
            {
                List<DeletedItemInfo> items = new List<DeletedItemInfo>();
                foreach (ModEntry v in victims)
                {
                    DeletedItemInfo it = new DeletedItemInfo();
                    it.Section = v.Section;
                    it.Rel = v.Path == null ? "" : v.Path;
                    it.Title = v.Title == null || v.Title.Length == 0 ? title : v.Title;
                    it.Id = v.Id == null ? "" : v.Id;
                    items.Add(it);
                }
                ModOps.RememberDeleted(title, e.Section, rel, deleteTarget, items);
            }

            Reload();
            if (!onDisk)
            {
                Say("已从清单移除：" + title);
            }
            else
            {
                bool isFolder = folderDelete || targetIsDir;
                string suffix = isFolder
                    ? "（整个文件夹已移到回收站" + (victims.Count > 1 ? "，移除 " + victims.Count + " 条清单" : "") + "，右键可「还原删除」）"
                    : "（已移到回收站，右键可「还原删除」）";
                Say("已删除：" + title + suffix);
            }
        }

        // 从最近删除往回找一条还能还原的，后台从回收站还原文件，回到 UI 线程再补清单
        void RestoreLastDeleted()
        {
            if (_profilePath == null) return;
            if (_restoreBusy) { Say("正在从回收站还原，请稍候…"); return; }
            string logPath = ModOps.DeletedLogPath();
            if (!File.Exists(logPath)) { Say("还没有删除记录"); return; }

            string[] all;
            try { all = File.ReadAllLines(logPath, Encoding.UTF8); }
            catch (Exception ex) { Say("读删除记录失败：" + ex.Message); return; }

            for (int i = all.Length - 1; i >= 0; i--)
            {
                string[] p = all[i].Split('|');
                if (p.Length < 5) continue;
                string section = p[1], rel = p[2], full = p[3], title = p[4];
                if (File.Exists(full) || Directory.Exists(full)) continue;   // 已还原

                List<DeletedItemInfo> items = p.Length >= 6 ? ModOps.DecodeDeletedItems(p[5]) : new List<DeletedItemInfo>();
                if (items.Count == 0)
                {
                    DeletedItemInfo oneItem = new DeletedItemInfo();
                    oneItem.Section = section;
                    oneItem.Rel = rel;
                    oneItem.Title = title;
                    oneItem.Id = "";
                    items.Add(oneItem);
                }

                if (!UiDialog.Confirm(FindForm(), "还原删除",
                    "还原「" + title + "」？\n\n" + rel +
                    "\n会从回收站还原并重新加入清单" + (items.Count > 1 ? "（共 " + items.Count + " 条）" : "") + "。", "还原", false))
                { Say("已取消还原"); return; }

                string capLog = logPath;
                string capLine = all[i];
                string capFull = full;
                List<DeletedItemInfo> capItems = items;
                _restoreBusy = true;
                Say("正在从回收站还原：" + title + "…");
                UiTask.Run(delegate
                {
                    bool ok = false;
                    try { ok = Native.RestoreFromRecycleBin(capFull); } catch { }
                    UiTask.Post(this, delegate
                    {
                        _restoreBusy = false;
                        if (IsDisposed) return;
                        if (!ok)
                        {
                            UiDialog.Error(FindForm(), "还原失败",
                                "可能回收站已清空或文件被占用。\n原路径：\n" + capFull);
                            return;
                        }
                        FinishRestoreLastDeleted(capLog, capLine, capItems);
                    });
                });
                return;
            }

            Say("删除记录里没有可还原的条目（都已还原或回收站已清空）");
        }

        void FinishRestoreLastDeleted(string logPath, string logLine, List<DeletedItemInfo> items)
        {
            if (_profilePath == null || items == null || items.Count == 0) return;

            // 文件回来了，补清单条目（整文件夹删除时把被摘掉的多条一起加回）
            string baseDir = Path.GetDirectoryName(_profilePath);
            List<NewEntry> add = new List<NewEntry>();
            string firstTitle = "";
            foreach (DeletedItemInfo it in items)
            {
                string sec = it.Section ?? "";
                string rel = it.Rel ?? "";
                NewEntry n = ModOps.NewEntryOf(sec, rel, Path.GetFileNameWithoutExtension(rel), it.Title, _entries);
                if (string.Equals(sec, "natives", StringComparison.OrdinalIgnoreCase))
                    n.Id = it.Id ?? "";   // 旧条目原本有 id 的，还原时保留
                try
                {
                    string restoredFile = Path.Combine(baseDir, rel.Replace('/', '\\').TrimStart('\\'));
                    n.Initializer = ModOps.InitializerFor(restoredFile);
                }
                catch { }
                add.Add(n);
                if (firstTitle.Length == 0) firstTitle = it.Title ?? "";
            }
            try
            {
                _lines = ProfileStore.WriteNewBlocks(_profilePath, _lines, add, -1);
            }
            catch (Exception ex)
            {
                UiDialog.Error(FindForm(), "还原失败", "文件已从回收站还原，但写入清单失败：" + ex.Message);
                Reload();
                return;
            }

            // 这条记录用掉了，从文件里删掉（后台期间记录文件可能被别的删除追加过，重新读一遍再按原行匹配）
            try
            {
                string[] all = File.ReadAllLines(logPath, Encoding.UTF8);
                List<string> keep = new List<string>();
                bool removed = false;
                for (int k = 0; k < all.Length; k++)
                {
                    if (!removed && string.Equals(all[k], logLine, StringComparison.Ordinal))
                    {
                        removed = true;
                        continue;
                    }
                    keep.Add(all[k]);
                }
                if (removed)
                    File.WriteAllLines(logPath, keep.ToArray(), new UTF8Encoding(false));
            }
            catch { }

            Reload();
            Say("已还原：" + firstTitle + (items.Count > 1 ? " 等 " + items.Count + " 条" : ""));
        }

        // ---------- 启动游戏（逻辑与轮询在 ShellForm 共用的 GameLauncher 里，两页按钮状态自动同步） ----------

        public void BindLauncher(GameLauncher launcher)
        {
            _launcher = launcher;
            launcher.StateChanged += delegate(bool locked) { GameLauncher.StyleLaunchButton(_launch, locked); };
            GameLauncher.StyleLaunchButton(_launch, launcher.Locked);
        }

        void Say(string s)
        {
            Action<string> h = StatusSink;
            if (h != null) h(s);
        }
    }

    // 模组列表：自绘卡片行（标题 + 路径 + 右侧开关），带搜索过滤、滚动、右键菜单、
    // 拖拽排序（同区段内上下拖，松手写回清单）、接收资源管理器拖进来的 mod
    public class ModListView : ScrollableControl
    {
        private const int RowH = 46;
        private const int Gap = 5;
        private const int CapH = 24;
        private const int SwitchW = 46;
        private const int SwitchH = 26;

        private class Slot
        {
            public int Entry = -1;
            public string Caption;
            public Rectangle R;
            public bool IsRow { get { return Entry >= 0; } }
        }

        private List<ModEntry> _entries = new List<ModEntry>();
        private List<int> _view = new List<int>();
        private List<Slot> _slots = new List<Slot>();
        private string _filter = "";
        private int _hover = -1;
        private bool _overSwitch;
        private bool _relaying;
        private Font _fTitle, _fSub, _fCap;

        // 右键菜单
        private ContextMenuStrip _menu;
        private int _menuIdx = -1;

        // 拖拽排序
        private bool _pressed;
        private int _pressedIdx = -1;
        private int _pressY;
        private int _dragDy;
        private bool _dragging;
        private int _dragFrom = -1;
        private int _dropAt = -1;
        private int _dropAtRaw = -1;
        private Timer _edge;

        public event Action<int> ToggleRequested;
        public event Action<int> RenameRequested;
        public event Action<int> RevealRequested;
        public event Action<int> DeleteRequested;
        public event EventHandler RestoreLastRequested;
        public event EventHandler OrderChanged;
        public event Action<string[], int> FilesDropped;

        public ModListView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.Page;
            AutoScroll = true;
            TabStop = true;
            AllowDrop = true;          // 接资源管理器拖进来的 mod

            _fTitle = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            _fSub = new Font("Microsoft YaHei UI", 8f);
            _fCap = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);

            _edge = new Timer();
            _edge.Interval = 40;
            _edge.Tick += delegate { EdgeScroll(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_menu != null) { _menu.Dispose(); _menu = null; }
                if (_edge != null) { _edge.Dispose(); _edge = null; }
            }
            base.Dispose(disposing);
        }

        public void Rebind(List<ModEntry> entries, string filter)
        {
            _entries = entries ?? new List<ModEntry>();
            _filter = filter ?? "";
            _hover = -1;
            _overSwitch = false;
            ResetDrag();
            RebuildView();
            Relayout();
        }

        public void SetFilter(string filter)
        {
            _filter = filter ?? "";
            _hover = -1;
            _overSwitch = false;
            ResetDrag();
            RebuildView();
            Relayout();
        }

        void ResetDrag()
        {
            if (_edge != null) _edge.Stop();
            _pressed = false;
            _pressedIdx = -1;
            _dragging = false;
            _dragFrom = -1;
            _dropAt = -1;
            _dropAtRaw = -1;
            if (Capture) Capture = false;
        }

        void RebuildView()
        {
            _view.Clear();
            string[] terms = _filter.Trim().ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < _entries.Count; i++)
            {
                ModEntry e = _entries[i];
                bool ok = true;
                if (terms.Length > 0)
                {
                    string hay = ((e.Title ?? "") + " " + (e.Path ?? "") + " " + (e.Id ?? "") + " " + (e.Section ?? "")).ToLowerInvariant();
                    for (int t = 0; t < terms.Length; t++)
                    {
                        if (hay.IndexOf(terms[t], StringComparison.Ordinal) < 0) { ok = false; break; }
                    }
                }
                if (ok) _view.Add(i);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!_relaying) Relayout();
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            Invalidate();
        }

        void Relayout()
        {
            if (_relaying) return;
            _relaying = true;
            _slots.Clear();
            int total = 4;
            for (int v = 0; v < _view.Count; v++)
            {
                int i = _view[v];
                int prev = v == 0 ? -1 : _view[v - 1];
                if (prev < 0 || _entries[i].Section != _entries[prev].Section) total += CapH + Gap;
                total += RowH + Gap;
            }
            total += 4;
            int reserve = total > ClientSize.Height ? SystemInformation.VerticalScrollBarWidth : 0;
            int w = ClientSize.Width - 2 - reserve;
            if (w < 160) w = 160;
            int y = 4;
            for (int v = 0; v < _view.Count; v++)
            {
                int i = _view[v];
                int prev = v == 0 ? -1 : _view[v - 1];
                if (prev < 0 || _entries[i].Section != _entries[prev].Section)
                {
                    Slot c = new Slot();
                    c.Caption = _entries[i].Section == "natives" ? "原生 DLL（natives）" : "资源包（packages）";
                    c.R = new Rectangle(2, y, w, CapH);
                    _slots.Add(c);
                    y += CapH + Gap;
                }
                Slot s = new Slot();
                s.Entry = i;
                s.R = new Rectangle(2, y, w, RowH);
                _slots.Add(s);
                y += RowH + Gap;
            }
            y += 4;
            AutoScrollMinSize = new Size(0, y);
            _relaying = false;
            Invalidate();
        }

        Slot SlotOf(int entry)
        {
            for (int i = 0; i < _slots.Count; i++) if (_slots[i].Entry == entry) return _slots[i];
            return null;
        }

        Rectangle SwitchRect(Rectangle row)
        {
            return new Rectangle(row.Right - 16 - SwitchW, row.Y + (row.Height - SwitchH) / 2, SwitchW, SwitchH);
        }

        // ---------- 外部拖入（资源管理器 → 列表） ----------

        private static bool HasFileDrop(DragEventArgs e)
        {
            return e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop);
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            e.Effect = HasFileDrop(e) ? DragDropEffects.Copy : DragDropEffects.None;
            base.OnDragEnter(e);
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            e.Effect = HasFileDrop(e) ? DragDropEffects.Copy : DragDropEffects.None;
            base.OnDragOver(e);
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            if (!HasFileDrop(e)) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            // DragEventArgs 的 X/Y 是屏幕坐标；RowAt 要的是内容坐标（减掉滚动偏移）
            Point p = PointToClient(new Point(e.X, e.Y));
            int at = RowAt(p.Y - AutoScrollPosition.Y);
            Action<string[], int> h = FilesDropped;
            if (h != null) h(paths, at);
        }

        // ---------- 绘制 ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Ui.Page);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int oy = AutoScrollPosition.Y;

            if (_view.Count == 0)
            {
                string msg = _entries.Count == 0 ? "清单里没有可显示的条目" : "没有匹配的 mod";
                TextRenderer.DrawText(g, msg, _fSub, new Rectangle(10, 20, ClientSize.Width - 20, 24), Ui.TextDim,
                    TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                return;
            }

            for (int i = 0; i < _slots.Count; i++)
            {
                Slot s = _slots[i];
                Rectangle r = new Rectangle(s.R.X, s.R.Y + oy, s.R.Width, s.R.Height);
                if (r.Bottom < -20) continue;
                if (r.Top > ClientSize.Height + 20) break;
                if (s.IsRow)
                {
                    if (_dragging && s.Entry == _dragFrom) DrawPlaceholder(g, r);
                    else DrawRow(g, s.Entry, r);
                }
                else DrawCaption(g, s.Caption, r);
            }

            // 顺序照原启动器：先画（几乎全透的）浮动卡、再画插入线，线永远在上面，不会被卡片盖住
            if (_dragging) DrawGhost(g);
            if (_dragging && _dropAt >= 0) DrawInsertLine(g, oy);
        }

        void DrawCaption(Graphics g, string text, Rectangle r)
        {
            TextRenderer.DrawText(g, text, _fCap, new Rectangle(r.X + 6, r.Bottom - 20, r.Width, 18),
                Color.FromArgb(168, 172, 180),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        void DrawRow(Graphics g, int idx, Rectangle r)
        {
            ModEntry e = _entries[idx];
            bool hover = _hover == idx;

            using (GraphicsPath p = Ui.Round(r, 10))
            using (SolidBrush b = new SolidBrush(hover ? Color.FromArgb(252, 253, 254) : Color.White))
                g.FillPath(b, p);
            using (GraphicsPath p = Ui.Round(r, 10))
            using (Pen pen = new Pen(hover ? Color.FromArgb(210, 232, 238) : Color.FromArgb(232, 234, 238)))
                g.DrawPath(pen, p);

            Color titleColor = e.Enabled ? Ui.TextMain : Ui.TextDim;
            Color subColor = e.Enabled ? Ui.TextSub : Color.FromArgb(184, 188, 195);
            int textW = r.Width - 16 - 18 - SwitchW - 14;
            if (textW < 40) textW = 40;

            TextRenderer.DrawText(g, e.Title, _fTitle,
                new Rectangle(r.X + 18, r.Y + 4, textW, 19), titleColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, e.Subtitle, _fSub,
                new Rectangle(r.X + 18, r.Y + 23, textW, 16), subColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

            DrawSwitch(g, SwitchRect(r), e.Enabled);
        }

        // 被拖走的那一行原位留虚线占位（原启动器样式：只画虚线框，不填底、不写字，
        // 避免和跟着鼠标走的浮动卡文字叠在一起）
        void DrawPlaceholder(Graphics g, Rectangle r)
        {
            using (GraphicsPath p = Ui.Round(r, 10))
            using (Pen pen = new Pen(Color.FromArgb(198, 203, 210)))
            {
                pen.DashStyle = DashStyle.Dash;
                g.DrawPath(pen, p);
            }
        }

        // 拖动时浮动卡的透明度（原启动器调好的口径）：背景层几乎全透、文字层清晰。
        // 想改：设置目录或 exe 同目录放 透明度.txt，第一行文字、第二行背景（0.10~1.00）。
        static float GhostTextAlpha = 1.00f;   // 文字 + 开关
        static float GhostBgAlpha = 0.10f;     // 阴影 + 卡面 + 描边

        static ModListView()
        {
            try
            {
                string p = Path.Combine(AppSettings.SettingsDir(), "透明度.txt");
                if (!File.Exists(p)) p = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "透明度.txt");
                if (!File.Exists(p)) return;
                List<float> vals = new List<float>();
                foreach (string ln in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string s = ln.Trim();
                    if (s.Length == 0 || s.StartsWith(";") || s.StartsWith("#")) continue;
                    float v;
                    if (float.TryParse(s, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out v))
                    {
                        if (v >= 0.10f && v <= 1.0f) vals.Add(v);
                    }
                    if (vals.Count >= 2) break;
                }
                if (vals.Count >= 1) GhostTextAlpha = vals[0];
                if (vals.Count >= 2) GhostBgAlpha = vals[1];
            }
            catch { }
        }

        Slot SlotBefore(Slot s)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i] == s) return i > 0 ? _slots[i - 1] : null;
            }
            return null;
        }

        // 算出插入线的 Y（客户区坐标 + oy）。DrawInsertLine 和 DrawGhost 都要用：
        // 线要画在卡片上面，同时卡片要在线的位置"让"出一条缝，两边口径必须一致。
        // 返回 int.MinValue 表示这次不该画线。
        int InsertLineY(int oy)
        {
            if (_dragFrom >= 0 && (_dropAt == _dragFrom || _dropAt == _dragFrom + 1)) return int.MinValue;
            if (_dropAt < 0) return int.MinValue;

            if (_dropAt >= _entries.Count)
            {
                Slot last = SlotOf(_entries.Count - 1);
                if (last == null) return int.MinValue;
                return last.R.Bottom + oy + Gap / 2;
            }
            Slot s = SlotOf(_dropAt);
            if (s == null) return int.MinValue;
            int y = s.R.Top + oy - Gap / 2;
            Slot cap = SlotBefore(s);
            if (cap != null && !cap.IsRow)
            {
                bool sameGroup = _dragFrom >= 0 && _dragFrom < _entries.Count
                                 && _entries[_dragFrom].Section == _entries[_dropAt].Section;
                if (sameGroup)
                {
                    y = s.R.Top + oy - Gap / 2;
                }
                else
                {
                    Slot prevRow = SlotBefore(cap);
                    if (prevRow == null || !prevRow.IsRow) return int.MinValue;
                    y = prevRow.R.Bottom + oy + Gap / 2;
                }
            }
            return y;
        }

        // 松手后会插到哪：照着原启动器调了很久的样式——一根细横线 + 左端实心小折角箭头。
        // 尺寸必须卡在「行间隙」(Gap=5px)里，不能戳进上下卡片的文字区（否则"横杠挡住字"）：
        //   · 线高 1.5px，落在缝正中（用矩形填，避免 Pen 抗锯齿糊成 2px 虚边）
        //   · 箭头半高 3px，横向在 anchor.X+8..+12，文字从 +18 起，不压字
        void DrawInsertLine(Graphics g, int oy)
        {
            int y = InsertLineY(oy);
            if (y == int.MinValue) return;

            // 锚定用的卡片：决定线的左右宽度
            Rectangle anchor;
            if (_dropAt >= _entries.Count)
            {
                Slot last = SlotOf(_entries.Count - 1);
                if (last == null) return;
                anchor = last.R;
            }
            else
            {
                Slot s = SlotOf(_dropAt);
                if (s == null) return;
                anchor = s.R;
                Slot cap = SlotBefore(s);
                if (cap != null && !cap.IsRow)
                {
                    bool sameGroup = _dragFrom >= 0 && _dragFrom < _entries.Count
                                     && _entries[_dragFrom].Section == _entries[_dropAt].Section;
                    if (!sameGroup)
                    {
                        Slot prevRow = SlotBefore(cap);
                        if (prevRow == null || !prevRow.IsRow) return;
                        anchor = prevRow.R;
                    }
                }
            }

            int lx = anchor.X + 10;
            int lw = anchor.Width - 20;
            if (lw < 40) lw = 40;
            Color lineColor = Ui.Accent;

            // 线：1.5px
            using (SolidBrush b = new SolidBrush(lineColor))
                g.FillRectangle(b, lx, y - 0.75f, lw, 1.5f);

            // 折角箭头：实心三角，半高 3px
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddLines(new PointF[] {
                    new PointF(lx - 1f, y - 3f),
                    new PointF(lx + 3f, y),
                    new PointF(lx - 1f, y + 3f) });
                gp.CloseFigure();
                using (SolidBrush b = new SolidBrush(lineColor))
                    g.FillPath(b, gp);
            }
        }

        // 浮动卡片：跟着光标走，位置不夹紧（可以拖到列表外）。
        // 两层分开合成（原启动器做法）：背景可以很透（看清底下插到哪），文字仍然清晰：
        //   层1 = 阴影 + 卡面 + 描边，整体按 GhostBgAlpha 贴（默认 0.10，几乎全透），并给线让一条缝
        //   层2 = 文字 + 开关，整体按 GhostTextAlpha 贴（默认 1.0，保证可读），绝不切线
        void DrawGhost(Graphics g)
        {
            if (_dragFrom < 0 || _dragFrom >= _entries.Count) return;
            Slot src = SlotOf(_dragFrom);
            if (src == null) return;

            Point cp = PointToClient(Cursor.Position);
            int top = cp.Y - _dragDy;
            Rectangle r = new Rectangle(src.R.X, top, src.R.Width, src.R.Height);

            bool allowed = _dropAtRaw == _dropAt;
            ModEntry e = _entries[_dragFrom];

            int pad = 10;                      // 阴影余量
            int bw = r.Width + pad * 2;
            int bh = r.Height + pad * 2;
            Rectangle inner = new Rectangle(pad, pad, r.Width, r.Height);

            // ---------- 层1：背景（阴影 + 卡面 + 描边）----------
            using (Bitmap bgBmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics bg = Graphics.FromImage(bgBmp))
                {
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    bg.Clear(Color.Transparent);

                    // 阴影：画三层由淡到浓
                    for (int k = 3; k >= 1; k--)
                    {
                        Rectangle sh = new Rectangle(inner.X + k / 2, inner.Y + k + 1,
                                                     inner.Width, inner.Height);
                        using (GraphicsPath p = Ui.Round(sh, 12))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(14 + k * 5, 0, 0, 0)))
                            bg.FillPath(b, p);
                    }

                    // 卡面
                    using (GraphicsPath p = Ui.Round(inner, 10))
                    using (SolidBrush b = new SolidBrush(allowed ? Color.White : Color.FromArgb(250, 250, 251)))
                        bg.FillPath(b, p);
                    // 描边：背景很透时靠这道边框把卡片轮廓勾出来
                    using (GraphicsPath p = Ui.Round(inner, 10))
                    using (Pen pen = new Pen(allowed ? Color.FromArgb(150, 160, 172) : Color.FromArgb(196, 201, 208), 1.4f))
                        bg.DrawPath(pen, p);
                }
                BlitWithAlpha(g, bgBmp, r, pad, bw, bh, GhostBgAlpha, true);   // 背景层：给线让缝
            }

            // ---------- 层2：文字 + 开关 ----------
            using (Bitmap fgBmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics fg = Graphics.FromImage(fgBmp))
                {
                    fg.SmoothingMode = SmoothingMode.AntiAlias;
                    fg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    fg.Clear(Color.Transparent);

                    // 文字必须 Graphics.DrawString（GDI+），不能用 TextRenderer（GDI）：
                    // GDI 画到带 alpha 的位图上会忽略 alpha，在字周围刷白底块 → 重影。
                    int textW = inner.Width - 18 - 18 - SwitchW - 14;
                    if (textW < 40) textW = 40;
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Trimming = StringTrimming.EllipsisCharacter;
                        sf.FormatFlags = StringFormatFlags.NoWrap;
                        using (SolidBrush tb = new SolidBrush(Ui.TextMain))
                            fg.DrawString(e.Title, _fTitle, tb,
                                new RectangleF(inner.X + 18, inner.Y + 4, textW, 19), sf);
                        using (SolidBrush sb2 = new SolidBrush(Ui.TextSub))
                            fg.DrawString(e.Subtitle, _fSub, sb2,
                                new RectangleF(inner.X + 18, inner.Y + 22, textW, 16), sf);
                    }

                    DrawSwitchStatic(fg, SwitchRect(inner), e.Enabled);
                }
                BlitWithAlpha(g, fgBmp, r, pad, bw, bh, GhostTextAlpha, false); // 文字层：绝不切，否则字被拦腰截断
            }
        }

        // 把离屏位图按 alpha 贴到目标 Graphics。
        // cutForLine=true 时（只给背景层用）：若插入线落在卡片范围内，切一条缝让线露出来。
        // 文字层绝不能切——否则线的位置正好把文字拦腰截断（"横杠挡住字"）。
        void BlitWithAlpha(Graphics g, Bitmap bmp, Rectangle r, int pad, int bw, int bh,
                           float alpha, bool cutForLine)
        {
            int cutTop = -1, cutH = 0;
            if (cutForLine)
            {
                int lineY = InsertLineY(AutoScrollPosition.Y);
                if (lineY != int.MinValue && lineY >= r.Y && lineY <= r.Bottom)
                {
                    cutTop = lineY - 4 - (r.Y - pad);
                    cutH = 9;
                    if (cutTop < 0) { cutH += cutTop; cutTop = 0; }
                    if (cutTop + cutH > bh) cutH = bh - cutTop;
                }
            }

            System.Drawing.Imaging.ColorMatrix cm = new System.Drawing.Imaging.ColorMatrix();
            cm.Matrix33 = alpha;
            using (System.Drawing.Imaging.ImageAttributes ia = new System.Drawing.Imaging.ImageAttributes())
            {
                ia.SetColorMatrix(cm);
                if (cutH <= 0)
                {
                    g.DrawImage(bmp, new Rectangle(r.X - pad, r.Y - pad, bw, bh),
                        0, 0, bw, bh, GraphicsUnit.Pixel, ia);
                }
                else
                {
                    if (cutTop > 0)
                        g.DrawImage(bmp, new Rectangle(r.X - pad, r.Y - pad, bw, cutTop),
                            0, 0, bw, cutTop, GraphicsUnit.Pixel, ia);
                    int restY = cutTop + cutH;
                    int restH = bh - restY;
                    if (restH > 0)
                        g.DrawImage(bmp, new Rectangle(r.X - pad, r.Y - pad + restY, bw, restH),
                            0, restY, bw, restH, GraphicsUnit.Pixel, ia);
                }
            }
        }

        // 拖动时的静态开关：只按 on/off 画终态，不走动画
        void DrawSwitchStatic(Graphics g, Rectangle r, bool on)
        {
            int rad = Math.Min(r.Width, r.Height) / 2;
            using (GraphicsPath p = Ui.Round(r, rad))
            using (SolidBrush b = new SolidBrush(on ? Ui.Accent : Color.FromArgb(228, 229, 232)))
                g.FillPath(b, p);
            int d = r.Height - 6;
            int kx = on ? r.Right - d - 3 : r.Left + 3;
            using (SolidBrush b = new SolidBrush(Color.White))
                g.FillEllipse(b, kx, r.Top + 3, d, d);
        }

        void DrawSwitch(Graphics g, Rectangle r, bool on)
        {
            int th = 24, ty = r.Y + (r.Height - th) / 2;
            Rectangle tr = new Rectangle(r.X + 1, ty, r.Width - 2, th);
            using (GraphicsPath p = Ui.Round(tr, th / 2))
            using (SolidBrush b = new SolidBrush(on ? Ui.Accent : Color.FromArgb(228, 229, 232)))
                g.FillPath(b, p);
            int kd = th - 4;
            int kx = on ? tr.Right - kd - 2 : tr.Left + 2;
            Rectangle kr = new Rectangle(kx, ty + 2, kd, kd);
            using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, kr);
            using (Pen pen = new Pen(Color.FromArgb(14, 0, 0, 0))) g.DrawEllipse(pen, kr);
        }

        // ---------- 命中测试 ----------

        int ContentY(Point p)
        {
            return p.Y - AutoScrollPosition.Y;
        }

        int RowAt(int contentY)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                Slot s = _slots[i];
                if (!s.IsRow) continue;
                if (contentY >= s.R.Top && contentY < s.R.Bottom) return s.Entry;
            }
            return -1;
        }

        // 拖拽落点：鼠标内容坐标对应的"插入缝"（0..Count），不看区段限制
        int RawIndexAt(int contentY)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                Slot s = _slots[i];
                if (!s.IsRow) continue;
                if (contentY < s.R.Bottom) return s.Entry;
            }
            return _entries.Count;
        }

        int GroupLo(int idx)
        {
            string sec = _entries[idx].Section;
            int lo = idx;
            while (lo > 0 && _entries[lo - 1].Section == sec) lo--;
            return lo;
        }

        int GroupHi(int idx)
        {
            string sec = _entries[idx].Section;
            int hi = idx;
            while (hi + 1 < _entries.Count && _entries[hi + 1].Section == sec) hi++;
            return hi;
        }

        // 把落点夹在本区段内（natives 和 packages 不互相串），跨区段时 dropAt 与 raw 不一致 → 松手弹回
        int DropIndexAt(int contentY, int from)
        {
            int lo = GroupLo(from), hi = GroupHi(from);
            int at = hi + 1;
            for (int i = lo; i <= hi; i++)
            {
                Slot s = SlotOf(i);
                if (s == null) continue;
                if (contentY < s.R.Bottom) { at = i; break; }
            }
            return at;
        }

        void UpdateDrop(Point p)
        {
            int cy = ContentY(p);
            _dropAtRaw = RawIndexAt(cy);
            _dropAt = DropIndexAt(cy, _dragFrom);
            Invalidate();
        }

        // 拖到上下边缘时自动滚动，长列表也能拖到底
        void EdgeScroll()
        {
            if (!_dragging) { _edge.Stop(); return; }
            int y = PointToClient(Cursor.Position).Y;
            int step = 0;
            if (y < 26) step = -14;
            else if (y > ClientSize.Height - 26) step = 14;
            if (step == 0) return;
            int want = -AutoScrollPosition.Y + step;
            if (want < 0) want = 0;
            int max = AutoScrollMinSize.Height - ClientSize.Height;
            if (max < 0) max = 0;
            if (want > max) want = max;
            AutoScrollPosition = new Point(0, want);
            UpdateDrop(PointToClient(Cursor.Position));
        }

        // ---------- 鼠标 / 键盘 ----------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                UpdateDrop(e.Location);
                return;
            }
            if (_pressed && _pressedIdx >= 0)
            {
                if (Math.Abs(e.Y - _pressY) > 4)
                {
                    if (_filter.Length > 0)
                    {
                        // 搜索过滤时顺序只代表筛选结果，不许拖
                        _pressed = false;
                        _pressedIdx = -1;
                    }
                    else
                    {
                        _dragging = true;
                        _dragFrom = _pressedIdx;
                        _dropAt = _dragFrom;
                        _dropAtRaw = _dragFrom;
                        _hover = -1;
                        _overSwitch = false;
                        Capture = true;
                        Cursor = Cursors.SizeAll;
                        _edge.Start();
                        UpdateDrop(e.Location);
                        return;
                    }
                }
            }

            int cy = ContentY(e.Location);
            int idx = RowAt(cy);
            bool over = false;
            if (idx >= 0)
            {
                Slot s = SlotOf(idx);
                if (s != null) over = SwitchRect(new Rectangle(s.R.X, s.R.Y, s.R.Width, s.R.Height)).Contains(new Point(e.X, cy));
            }
            if (idx != _hover || over != _overSwitch)
            {
                _hover = idx;
                _overSwitch = over;
                Cursor = over ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragging || _pressed) return;
            if (_hover != -1)
            {
                _hover = -1;
                _overSwitch = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int cy = ContentY(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                int ridx = RowAt(cy);
                if (ridx < 0)
                {
                    // 空白处右键：同样弹菜单，条目类操作置灰，只有「还原删除」可用（口径同存档页）
                    _menuIdx = -1;
                    _hover = -1;
                    Cursor = Cursors.Default;
                    Invalidate();
                    Focus();
                    EnsureMenu().Show(this, e.Location);
                    return;
                }
                _hover = ridx;
                _menuIdx = ridx;
                Invalidate();
                Focus();
                EnsureMenu().Show(this, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            Focus();
            int idx = RowAt(cy);
            if (idx < 0) return;
            Slot s = SlotOf(idx);
            if (s == null) return;
            if (SwitchRect(new Rectangle(s.R.X, s.R.Y, s.R.Width, s.R.Height)).Contains(new Point(e.X, cy)))
            {
                Action<int> h = ToggleRequested;
                if (h != null) h(idx);
                return;
            }
            // 按在卡片上：先记下，移动超过 4px 才算拖动（单击仍是普通点选）
            _pressed = true;
            _pressedIdx = idx;
            _pressY = e.Y;
            _dragDy = cy - s.R.Top;
            _dropAt = idx;
            _dropAtRaw = idx;
            Capture = true;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;

            bool wasDrag = _dragging;
            int from = _dragFrom, to = _dropAt;
            bool allowed = _dropAtRaw == _dropAt;   // 松手在"不能放"的位置就弹回去，不硬塞到最近的空位

            if (_edge != null) _edge.Stop();
            _pressed = false;
            _pressedIdx = -1;
            _dragging = false;
            _dragFrom = -1;
            _dropAt = -1;
            _dropAtRaw = -1;
            if (Capture) Capture = false;
            if (wasDrag && Cursor == Cursors.SizeAll) Cursor = Cursors.Default;

            if (wasDrag)
            {
                Invalidate();
                if (!allowed) return;
                if (to > from) to--;
                if (to != from && to >= 0 && from >= 0 && to < _entries.Count && from < _entries.Count)
                {
                    ModEntry moved = _entries[from];
                    _entries.RemoveAt(from);
                    _entries.Insert(to, moved);
                    EventHandler h = OrderChanged;
                    if (h != null) h(this, EventArgs.Empty);
                }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && _dragging)
            {
                // Esc 取消本次拖动，行回原位
                if (_edge != null) _edge.Stop();
                _pressed = false;
                _pressedIdx = -1;
                _dragging = false;
                _dragFrom = -1;
                _dropAt = -1;
                _dropAtRaw = -1;
                if (Capture) Capture = false;
                Cursor = Cursors.Default;
                Invalidate();
                e.Handled = true;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_dragging) return;
            int step = e.Delta > 0 ? -RowH * 2 : RowH * 2;
            int max = Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height);
            int want = -AutoScrollPosition.Y + step;
            if (want < 0) want = 0;
            if (want > max) want = max;
            AutoScrollPosition = new Point(0, want);
            Invalidate();
        }

        // ---------- 右键菜单 ----------

        private static ToolStripMenuItem MenuItem(string text, Image icon, Color fore)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Image = icon;
            mi.ImageScaling = ToolStripItemImageScaling.None;
            mi.ForeColor = fore;
            mi.Padding = new Padding(2, 4, 10, 4);   // 四项同高、同宽，标题对齐
            return mi;
        }

        // 右键菜单只建一次，之后重复使用
        ContextMenuStrip EnsureMenu()
        {
            if (_menu != null) return _menu;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = new Font("Microsoft YaHei UI", 9f);
            menu.Renderer = new MenuRenderer();
            menu.BackColor = Color.White;
            menu.ShowCheckMargin = false;
            menu.ShowImageMargin = true;
            menu.ImageScalingSize = new Size(16, 16);
            menu.Padding = new Padding(4, 4, 4, 4);
            menu.Opened += delegate
            {
                if (menu.Region == null && menu.Width > 0 && menu.Height > 0)
                {
                    using (GraphicsPath p = Ui.Round(new Rectangle(0, 0, menu.Width, menu.Height), 8))
                        menu.Region = new Region(p);
                }
            };
            // 四项都用自绘小图标：改名/打开/还原用中性深灰（默认黑），删除红色
            ToolStripMenuItem miRename = MenuItem("修改名称", MenuIcons.Rename(), Color.FromArgb(48, 52, 60));
            ToolStripMenuItem miReveal = MenuItem("打开位置", MenuIcons.Open(), Color.FromArgb(48, 52, 60));
            ToolStripMenuItem miDelete = MenuItem("删除模组", MenuIcons.Delete(), Color.FromArgb(196, 58, 54));
            ToolStripMenuItem miRestore = MenuItem("还原删除", MenuIcons.Restore(), Color.FromArgb(48, 52, 60));
            miRename.Click += delegate { Action<int> h = RenameRequested; if (h != null) h(_menuIdx); };
            miReveal.Click += delegate { Action<int> h = RevealRequested; if (h != null) h(_menuIdx); };
            miDelete.Click += delegate { Action<int> h = DeleteRequested; if (h != null) h(_menuIdx); };
            miRestore.Click += delegate { EventHandler h = RestoreLastRequested; if (h != null) h(this, EventArgs.Empty); };
            menu.Items.Add(miRename);
            menu.Items.Add(miReveal);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miDelete);
            menu.Items.Add(miRestore);
            // 空白处右键（_menuIdx = -1）：只有「还原删除」可点，其余置灰
            menu.Opening += delegate
            {
                bool has = _menuIdx >= 0 && _menuIdx < _entries.Count;
                miRename.Enabled = has;
                miReveal.Enabled = has;
                miDelete.Enabled = has;
                miRestore.Enabled = true;
            };
            _menu = menu;
            return menu;
        }
    }
}