using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 存档页（从原「只狼存档管理器」SaveManager.cs 迁入）：
    //   打勾判定（✔ 上次读取且内容与当前存档一致的那份）、存档读回、删除（回收站+还原删除）、
    //   改备注、拖拽排序、备份当前存档、自动备份轮询（启动/退出游戏自动收档 + 自动快照上限轮转）
    public class SavesPage : UserControl
    {
        private AppSettings _settings;
        private SnapListView _list;
        private Panel _top, _bottom;
        private Label _info, _warn, _lblNote;
        private UiInput _note;
        private AccentButton _backup;
        private AccentButton _launch;
        private string _accountDir;
        private string _libRoot = "";
        private HashCache _hashCache;
        private bool _busy;           // 后台扫描进行中（同一时间只跑一个）
        private bool _pendingReload;  // 扫描期间又有刷新请求 → 扫完再扫一次
        // 后台扫描结果先放这里，等控件拿到窗口句柄后再贴到界面上。
        // （窗口构造期间就会调 Reload：扫描太快的话完成时句柄还没建，不能直接丢弃结果，否则一直卡"正在读取存档…"）
        private readonly object _pendingLock = new object();
        private bool _hasPending;
        private string _pAcc, _pLib, _pErr;
        private List<Snap> _pSnaps;
        private string _wantSelectDir; // 下一次刷新后希望选中的快照目录
        private DateTime _lastLoad = DateTime.MinValue;
        private bool _firstScanApplied;

        // 两页共用的「启动游戏」与游戏状态轮询（由 ShellForm 创建）
        private GameLauncher _game;
        // 退出游戏后的收档延时：等 2 秒让游戏/Steam 把档写完，读不到哈希再隔 2 秒重试
        private System.Windows.Forms.Timer _collectTimer;
        private DateTime _collectAt = DateTime.MinValue;
        private int _collectRetry;
        private Form _hookedForm;

        public Action<string> StatusSink;

        public SavesPage(AppSettings settings)
        {
            _settings = settings;
            _hashCache = new HashCache(HashCache.DefaultPath());
            BackColor = Ui.Page;
            Padding = new Padding(22, 2, 22, 6);
            Font = new Font("Microsoft YaHei UI", 9f);

            // ---------- 顶部：当前存档信息 + 未备份提醒 + 备份备注 ----------
            _top = new Panel();
            _top.Dock = DockStyle.Top;
            _top.Height = 96;
            _top.BackColor = Ui.Page;
            _top.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Color.FromArgb(214, 217, 223)))
                    e.Graphics.DrawLine(pen, 0, _top.Height - 1, _top.Width, _top.Height - 1);
            };

            _info = new Label();
            _info.AutoSize = false;
            _info.ForeColor = Ui.TextSub;
            _info.TextAlign = ContentAlignment.MiddleLeft;
            _info.AutoEllipsis = true;
            _top.Controls.Add(_info);

            _warn = new Label();
            _warn.AutoSize = false;
            _warn.ForeColor = Ui.TextSub;
            _warn.TextAlign = ContentAlignment.MiddleLeft;
            _warn.AutoEllipsis = true;
            _top.Controls.Add(_warn);

            _lblNote = new Label();
            _lblNote.Text = "备份备注";
            _lblNote.AutoSize = true;
            _lblNote.ForeColor = Ui.TextSub;
            _lblNote.Location = new Point(12, 58);
            _top.Controls.Add(_lblNote);

            _note = new UiInput();
            _note.Cue = "给这次备份起个名，可留空";
            _note.SetBounds(76, 50, 300, 30);
            _top.Controls.Add(_note);

            _backup = new AccentButton();
            _backup.Text = "备份当前存档";
            _backup.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _backup.Size = new Size(140, 34);
            _backup.Click += delegate { Backup(); };
            _top.Controls.Add(_backup);

            _top.Resize += delegate { LayoutTop(); };

            // ---------- 底部：启动游戏 + 快捷链接（排版同模组页：左下大按钮，链接排在右边） ----------
            _bottom = new Panel();
            _bottom.Dock = DockStyle.Bottom;
            _bottom.Height = 54;
            _bottom.BackColor = Ui.Page;

            _launch = new AccentButton();
            _launch.Text = "启动游戏";
            _launch.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            _launch.Size = new Size(150, 40);
            _launch.Location = new Point(0, 4);
            _launch.Click += delegate { if (_game != null) _game.Launch(); };
            _bottom.Controls.Add(_launch);

            FlatLink refresh = new FlatLink();
            refresh.Text = "刷新";
            refresh.Size = new Size(50, 26);
            refresh.Location = new Point(166, 12);
            refresh.Click += delegate { Reload(); };
            _bottom.Controls.Add(refresh);

            FlatLink openLib = new FlatLink();
            openLib.Text = "打开存档库";
            openLib.Size = new Size(90, 26);
            openLib.Location = new Point(222, 12);
            openLib.Click += delegate { OpenLib(); };
            _bottom.Controls.Add(openLib);

            FlatLink openSaves = new FlatLink();
            openSaves.Text = "打开游戏存档目录";
            openSaves.Size = new Size(126, 26);
            openSaves.Location = new Point(318, 12);
            openSaves.Click += delegate { OpenLive(); };
            _bottom.Controls.Add(openSaves);

            FlatLink openSettings = new FlatLink();
            openSettings.Text = "打开设置目录";
            openSettings.Size = new Size(100, 26);
            openSettings.Location = new Point(450, 12);
            openSettings.Click += delegate { OpenSettingsDir(); };
            _bottom.Controls.Add(openSettings);

            // ---------- 列表 ----------
            _list = new SnapListView();
            _list.Dock = DockStyle.Fill;
            _list.BackColor = Ui.Page;
            _list.RestoreRequested += delegate { RestoreSelected(); };
            _list.NoteRequested += delegate { EditNote(); };
            _list.DeleteRequested += delegate { DeleteSelected(); };
            _list.OrderChanged += delegate { OnOrderChanged(); };
            BuildContextMenu();

            Controls.Add(_list);
            Controls.Add(_bottom);
            Controls.Add(_top);

            LayoutTop();
            _collectTimer = new System.Windows.Forms.Timer();
            _collectTimer.Interval = 2000;
            _collectTimer.Tick += delegate { CollectTick(); };
        }

        void LayoutTop()
        {
            int w = _top.ClientSize.Width;
            if (w < 100) return;
            int btnX = w - 12 - _backup.Width;
            _backup.Location = new Point(btnX, 48);
            int noteW = btnX - 12 - 76;
            if (noteW < 160) noteW = 160;
            _note.SetBounds(76, 50, noteW, 30);
            int infoW = Math.Max(120, w - 24);
            _info.SetBounds(12, 9, infoW, 18);
            _warn.SetBounds(12, 28, infoW, 17);
        }

        // ---------- 右键菜单 ----------

        void BuildContextMenu()
        {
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

            ToolStripMenuItem miRead = MenuItem("读取存档", MenuIcons.Read(), Color.FromArgb(48, 52, 60));
            miRead.Click += delegate { RestoreSelected(); };
            ToolStripMenuItem miNote = MenuItem("修改备注", MenuIcons.Rename(), Color.FromArgb(48, 52, 60));
            miNote.Click += delegate { EditNote(); };
            ToolStripMenuItem miOpen = MenuItem("打开位置", MenuIcons.Open(), Color.FromArgb(48, 52, 60));
            miOpen.Click += delegate
            {
                Snap s = _list.Selected;
                if (s != null) OpenFolder(s.Dir);
            };
            ToolStripMenuItem miDel = MenuItem("删除存档", MenuIcons.Delete(), Color.FromArgb(196, 58, 54));
            miDel.Click += delegate { DeleteSelected(); };
            ToolStripMenuItem miRevert = MenuItem("还原删除", MenuIcons.Restore(), Color.FromArgb(48, 52, 60));
            miRevert.Click += delegate { RestoreFromRecycleBinDialog(); };

            menu.Items.Add(miRead);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miNote);
            menu.Items.Add(miOpen);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miDel);
            menu.Items.Add(miRevert);

            menu.Opening += delegate
            {
                Snap sel = _list.Selected;
                bool has = sel != null;
                bool live = sel != null && sel.IsLive;
                miRead.Enabled = has && !live;
                miNote.Enabled = has && !live;
                miOpen.Enabled = has;
                miDel.Enabled = has && !live;
                miRevert.Enabled = true;   // 全局项：空白处右键也能还原
            };
            _list.ContextMenuStrip = menu;
        }

        static ToolStripMenuItem MenuItem(string text, Image icon, Color fore)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Image = icon;
            mi.ImageScaling = ToolStripItemImageScaling.None;
            mi.ForeColor = fore;
            mi.Padding = new Padding(2, 4, 10, 4);
            return mi;
        }

        // ---------- 页面显示 / 刷新 ----------

        // 后台线程扫描（读盘 + 哈希不占 UI 线程），扫完再回到界面刷新
        public void Reload()
        {
            if (_busy) { _pendingReload = true; return; }
            _busy = true;

            string lib = SaveStore.ResolveLibRoot(_settings);
            string settingsDir = AppSettings.SettingsDir();
            string legacy = SaveStore.LegacyStateDir();
            if (_list.SnapCount == 0)
            {
                _list.SetEmptyText("正在读取存档…");
                _list.SetItems(new List<Snap>(), null);
                _info.Text = "正在读取存档…";
            }

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                string accountDir = null;
                List<Snap> snaps = null;
                string err = null;
                string lastRead = null;
                try
                {
                    accountDir = SaveStore.FindLiveAccountDir();
                    lastRead = SaveStore.LoadLastRead(settingsDir, legacy);
                    snaps = SaveStore.Scan(accountDir, lib, _hashCache, lastRead, settingsDir, legacy);
                    _hashCache.Save();
                }
                catch (Exception ex) { err = ex.Message; }

                lock (_pendingLock)
                {
                    _hasPending = true;
                    _pAcc = accountDir;
                    _pLib = lib;
                    _pSnaps = snaps;
                    _pErr = err;
                }
                try
                {
                    if (IsDisposed) return;
                    if (IsHandleCreated) BeginInvoke((MethodInvoker)ApplyPending);
                    // 句柄还没建：OnHandleCreated 里会调 ApplyPending
                }
                catch { }
            });
        }

        // 在 UI 线程把后台扫描结果应用到界面（只跑一次）
        void ApplyPending()
        {
            if (IsDisposed) return;
            string acc, lib, err;
            List<Snap> snaps;
            lock (_pendingLock)
            {
                if (!_hasPending) return;
                _hasPending = false;
                acc = _pAcc; lib = _pLib; snaps = _pSnaps; err = _pErr;
            }
            ApplyScan(acc, lib, snaps, err);
            _busy = false;
            if (_pendingReload) { _pendingReload = false; Reload(); }
        }

        void ApplyScan(string accountDir, string lib, List<Snap> snaps, string err)
        {
            _accountDir = accountDir;
            _libRoot = lib;
            if (err != null)
            {
                _warn.ForeColor = Color.FromArgb(180, 40, 40);
                _warn.Text = "⚠ 扫描存档失败：" + err;
                _busy = false;
                return;
            }
            if (snaps == null) snaps = new List<Snap>();

            // 还原刷新前的选中项；没有就选当前快照，再退到第一份库内快照，别静默落到只读 live 卡
            string pickDir = _list.Selected != null ? _list.Selected.Dir : null;
            if (_wantSelectDir != null) { pickDir = _wantSelectDir; _wantSelectDir = null; }
            if (pickDir == null)
            {
                foreach (Snap s in snaps)
                    if (s.IsCurrent && !s.IsLive) { pickDir = s.Dir; break; }
            }
            _list.SetEmptyText("还没有存档快照");
            _list.SetItems(snaps, pickDir);

            string rootLive = SaveStore.LiveRoot();
            string liveSl2 = accountDir == null ? null : Path.Combine(accountDir, SaveStore.SAVE_STEM + ".sl2");
            string liveCo2 = accountDir == null ? null : Path.Combine(accountDir, SaveStore.SAVE_STEM + ".co2");
            _info.Text = "当前存档　主线 " + LiveText(liveSl2) + "　｜　联机 " + LiveText(liveCo2);

            // ---- 统计 + 提示（口径同原存档管理器）----
            string hSl2 = SaveStore.HashOf(liveSl2, _hashCache);
            string hCo2 = SaveStore.HashOf(liveCo2, _hashCache);
            int n = 0;
            long total = 0;
            int dupCount = 0;
            bool anyMatch = false, sl2Any = false, co2Any = false;
            Dictionary<string, bool> seenPair = new Dictionary<string, bool>();
            foreach (Snap s in snaps)
            {
                if (s.IsLive) continue;
                n++;
                if (s.IsCurrent) anyMatch = true;
                if (s.Pair != null && seenPair.ContainsKey(s.Pair)) dupCount++;
                else
                {
                    if (s.Pair != null) seenPair[s.Pair] = true;
                    total += s.Size;
                }
                if (SaveStore.SameFile(s.Sl2, liveSl2, hSl2, _hashCache)) sl2Any = true;
                if (SaveStore.SameFile(Path.Combine(s.Dir, SaveStore.SAVE_STEM + ".co2"), liveCo2, hCo2, _hashCache)) co2Any = true;
            }

            string stat = "快照 " + n + " 份" + (n > 0 ? " · 实占 " + SaveStore.SizeText(total) : "");
            if (dupCount > 0) stat += "（" + dupCount + " 份与其它快照同内容）";
            if (hSl2 == null && hCo2 == null)
            {
                _warn.ForeColor = Color.FromArgb(180, 40, 40);
                // 分清两件事：根本没装游戏（存档目录都不存在），和装了但读不了（游戏占用/权限）
                if (!Directory.Exists(rootLive))
                    _warn.Text = "⚠ 还没找到游戏存档（这台机器没装只狼，或还没进过游戏）· " + stat;
                else if (accountDir == null)
                    _warn.Text = "⚠ 这个存档目录里没有 " + SaveStore.SAVE_STEM + ".sl2（还没在游戏里存过档？）· " + stat;
                else
                    _warn.Text = "⚠ 读不到当前存档（游戏可能正占用着）· " + stat;
            }
            else if (anyMatch)
            {
                _warn.ForeColor = Color.FromArgb(110, 110, 110);
                _warn.Text = stat;
            }
            else if (!_settings.AutoBackup)
            {
                // 自动备份关着的时候，"库里没有当前存档的快照"是正常状态，不是错误
                _warn.ForeColor = Color.FromArgb(110, 110, 110);
                _warn.Text = stat + " · 当前存档未入库（自动备份已关闭，需要时点「备份当前存档」）";
            }
            else
            {
                _warn.ForeColor = Color.FromArgb(180, 40, 40);
                string who;
                if (!sl2Any && !co2Any) who = "主线档、联机档都有未备份的新进度";
                else if (!sl2Any) who = "主线档有未备份的新进度";
                else if (!co2Any) who = "联机档有未备份的新进度";
                else who = "主线与联机档不是同一次备份的";
                _warn.Text = "⚠ " + who + " · " + stat;
            }
            if (SaveStore.GameRunning()) _warn.Text += "　⚠ 游戏运行中";
            _lastLoad = DateTime.Now;

            // 首次扫描完成：如果开了自动备份，打开工具时自动存一份
            if (!_firstScanApplied)
            {
                _firstScanApplied = true;
                if (_settings.AutoBackup) AutoSnapshotStartup();
            }
        }

        static string LiveText(string path)
        {
            if (path == null || !File.Exists(path)) return "无";
            try { return new FileInfo(path).LastWriteTime.ToString("MM-dd HH:mm"); }
            catch { return "?"; }
        }

        bool IsCustomLib()
        {
            return !string.IsNullOrEmpty((_settings.LibraryPath ?? "").Trim());
        }

        void AutoSnapshotStartup()
        {
            if (!_settings.AutoBackup || _accountDir == null) return;
            string cur = Path.Combine(_accountDir, SaveStore.SAVE_STEM + ".sl2");
            if (!File.Exists(cur)) return;
            string hash = SaveStore.PairHash(_accountDir, _hashCache);
            if (hash == null) return;
            // 只要存档库里已有同样内容的快照就不新建，不必是最新那份
            string same = SaveStore.FindSamePairSnapshot(_libRoot, _accountDir, hash, _hashCache);
            if (same != null)
            {
                Say("存档内容和「" + Path.GetFileName(same) + "」一样，未新建自动快照");
                return;
            }
            Snap s = SaveStore.BackupCurrent(_accountDir, _libRoot, "自动", "启动", true, _hashCache);
            if (s == null) return;
            SaveStore.RotateAuto(_libRoot, _accountDir, _settings.AutoKeep, IsCustomLib(), Application.StartupPath);
            Reload();
            Say("检测到存档有变化，已自动存一份");
        }

        // ---------- 备份当前存档 ----------

        void Backup()
        {
            if (_accountDir == null)
            {
                UiDialog.Error(FindForm(), "SekiroModOrganizer", "没找到游戏存档（%APPDATA%\\Sekiro\\<账户>\\S0000.sl2）。");
                return;
            }
            string note = (_note.Text ?? "").Trim();
            Snap s = SaveStore.BackupCurrent(_accountDir, _libRoot, "手动", note, false, _hashCache);
            if (s == null)
            {
                UiDialog.Error(FindForm(), "备份失败", "复制存档失败（游戏可能正在运行，或存档目录不可写）。");
                return;
            }
            _note.Text = "";
            _wantSelectDir = s.Dir;
            Reload();
            Say("已备份到 存档库\\" + Path.GetFileName(_accountDir.TrimEnd('\\')) + "\\" + s.Name);
        }

        // ---------- 存档读回 ----------

        void RestoreSelected()
        {
            Snap s = _list.Selected;
            if (s == null) { Say("先在列表里选一份快照"); return; }
            if (s.IsLive)
            {
                Say("这一行就是游戏里的当前存档，不需要读取");
                return;
            }
            if (_accountDir == null) { Say("没有定位到游戏存档目录"); return; }
            Form owner = FindForm();

            // 游戏运行中：允许读回，但要二次确认（标题界面实测可行）。
            // 警告：内存里的旧进度退出时会写回，可能覆盖这次读回。
            if (SaveStore.GameRunning())
            {
                if (!UiDialog.Confirm(owner, "游戏运行中", "仍要读回存档？\n\n读回后请立刻退回标题界面，不要直接进游戏。", "继续读取", false))
                { Say("已取消读回（游戏正在运行）"); return; }
            }

            // 三键每次都要问：备份并读取 / 直接读取 / 取消，不做"记住上次"
            bool backup;
            using (RestoreDialog dlg = new RestoreDialog(s.Time, s.Note, s.Name, s.Auto))
            {
                UiDialog.PlaceCentered(dlg, owner);
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                backup = dlg.Mode == RestoreDialog.BACKUP;
            }

            string msg = SaveStore.RestoreSnapshot(_accountDir, _libRoot, s, backup,
                _settings.AutoKeep, IsCustomLib(), Application.StartupPath, AppSettings.SettingsDir(), _hashCache);
            Say(msg);
            if (msg.StartsWith("已读取") && SaveStore.GameRunning())
                Say("★ 现在请退回标题界面重新读取存档，不要直接进游戏（内存旧进度会覆盖）");
            Reload();
        }

        // ---------- 删除 / 还原删除 ----------

        void DeleteSelected()
        {
            Snap s = _list.Selected;
            if (s == null) { Say("先选一份快照"); return; }
            if (s.IsLive) { Say("这一行是游戏里的当前存档，不能移入回收"); return; }
            string show = string.IsNullOrEmpty(s.Note) ? s.Name : s.Note;
            if (!UiDialog.Confirm(FindForm(), "删除存档",
                "删除「" + show + "」？\n\n会移到系统回收站，可右键「还原删除」。", "删除", true)) return;
            if (Native.Recycle(s.Dir))
            {
                Reload();
                Say("已删除到系统回收站");
            }
            else
            {
                Say("删除失败：可能被占用，或回收站不可用");
            }
        }

        void RestoreFromRecycleBinDialog()
        {
            List<string> found = SaveStore.ListRecycledSnapshots(_libRoot);
            if (found.Count == 0)
            {
                Say("回收站里没有找到快照文件夹（可能已清空，或不在回收站里）");
                return;
            }
            using (RecyclePickDialog dlg = new RecyclePickDialog(found))
            {
                Form owner = FindForm();
                UiDialog.PlaceCentered(dlg, owner);
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                string orig = dlg.Picked;
                if (orig == null) return;
                string name = Path.GetFileName(orig.TrimEnd('\\'));
                if (Native.RestoreFromRecycleBin(orig))
                {
                    Reload();
                    Say("已从回收站还原：" + name + "（若不在列表里点「刷新」）");
                }
                else
                {
                    Say("还原失败：可能已清空回收站，或原位置不可写");
                }
            }
        }

        // ---------- 改备注 / 排序 ----------

        void EditNote()
        {
            Snap s = _list.Selected;
            if (s == null) { Say("先在列表里选一份快照，再改备注"); return; }
            if (s.IsLive) { Say("这一行是游戏里的当前存档，没有备注可改"); return; }

            string note = NoteDialog.Ask(s.Note, FindForm());
            if (note == null) return;                 // 取消

            string acc = _accountDir == null ? "_未知账户" : Path.GetFileName(_accountDir.TrimEnd('\\'));
            string newDir, msg;
            bool ok = SaveStore.RenameNote(AppSettings.SettingsDir(), SaveStore.LegacyStateDir(), acc, s, note, out newDir, out msg);
            Say(msg);
            if (ok)
            {
                _wantSelectDir = newDir;
                Reload();
            }
        }

        void OnOrderChanged()
        {
            string acc = _accountDir == null ? "_未知账户" : Path.GetFileName(_accountDir.TrimEnd('\\'));
            SaveStore.SaveOrder(AppSettings.SettingsDir(), SaveStore.LegacyStateDir(), acc, _list.Items);
        }

        // ---------- 启动游戏（逻辑与轮询在 ShellForm 共用的 GameLauncher 里，两页按钮状态自动同步） ----------

        public void BindLauncher(GameLauncher launcher)
        {
            _game = launcher;
            launcher.StateChanged += delegate(bool locked) { GameLauncher.StyleLaunchButton(_launch, locked); };
            launcher.GameStarted += delegate { Reload(); };        // 让"⚠ 游戏运行中"当场出现，不用等切窗口
            launcher.GameExited += delegate { OnGameExited(); };  // 退出后收档（等 2 秒再读，别读到写了一半的档）
            GameLauncher.StyleLaunchButton(_launch, launcher.Locked);
        }

        // ---------- 退出游戏后的收档（延时 + 读不到哈希时重试） ----------

        void OnGameExited()
        {
            _collectRetry = 0;
            _collectAt = DateTime.Now;      // 先等 2 秒，给游戏和 Steam 把文件写完的时间
            _collectTimer.Stop();
            _collectTimer.Start();
        }

        void CollectTick()
        {
            _collectTimer.Stop();
            if ((DateTime.Now - _collectAt).TotalSeconds < 2) { _collectTimer.Start(); return; }
            CollectAfterExit();
        }

        void CollectAfterExit()
        {
            string cur = _accountDir == null ? null : Path.Combine(_accountDir, SaveStore.SAVE_STEM + ".sl2");
            string pair = (cur == null || !File.Exists(cur)) ? null : SaveStore.PairHash(_accountDir, _hashCache);
            if (pair == null)
            {
                // 文件还被占着 / 还没落盘 / 读不出哈希：再等几轮；实在不行就放弃，下次启动 AutoSnapshot 会补
                if (_collectRetry++ < 3) { _collectAt = DateTime.Now; _collectTimer.Start(); return; }
                Reload();
                return;
            }
            string settingsDir = AppSettings.SettingsDir();

            if (!_settings.AutoBackup)
            {
                // 关掉自动备份：退出后只刷新列表，让"当前存档"那行显示最新状态
                SaveStore.SaveLastRead(settingsDir, SaveStore.LAST_READ_CURRENT);
                Reload();
                Say("刚退出游戏：当前存档已刷新（自动备份已关闭，未新建快照）");
                return;
            }

            string same = SaveStore.FindSamePairSnapshot(_libRoot, _accountDir, pair, _hashCache);
            if (same != null)
            {
                SaveStore.SaveLastRead(settingsDir, SaveStore.LAST_READ_CURRENT);
                Reload();
                Say("刚退出游戏：存档和「" + Path.GetFileName(same) + "」一样，没新建快照");
                return;
            }

            Snap s = SaveStore.BackupCurrent(_accountDir, _libRoot, "自动", "退出", true, _hashCache);
            if (s == null) { Reload(); return; }
            SaveStore.RotateAuto(_libRoot, _accountDir, _settings.AutoKeep, IsCustomLib(), Application.StartupPath);
            SaveStore.SaveLastRead(settingsDir, SaveStore.LAST_READ_CURRENT);
            _wantSelectDir = s.Dir;
            Reload();
            Say("刚退出游戏，已自动把这次的存档收进存档库");
        }

        // ---------- 从游戏切回来就重新比对一次（✔ 和未备份提示不停在旧状态） ----------

        void HookFormEvents()
        {
            Form f = FindForm();
            if (f == null || ReferenceEquals(f, _hookedForm)) return;
            if (_hookedForm != null) _hookedForm.Activated -= OnOwnerActivated;
            _hookedForm = f;
            _hookedForm.Activated += OnOwnerActivated;
        }

        void OnOwnerActivated(object sender, EventArgs e)
        {
            if (!Visible) return;
            if ((DateTime.Now - _lastLoad).TotalSeconds < 2) return;
            Reload();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            HookFormEvents();
            bool pending;
            lock (_pendingLock) pending = _hasPending;
            if (pending)
            {
                try { BeginInvoke((MethodInvoker)ApplyPending); }
                catch { }
            }
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            HookFormEvents();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_collectTimer != null) { _collectTimer.Stop(); _collectTimer.Dispose(); _collectTimer = null; }
                if (_hookedForm != null) { _hookedForm.Activated -= OnOwnerActivated; _hookedForm = null; }
            }
            base.Dispose(disposing);
        }

        // ---------- 打开目录 / 提示 ----------

        void OpenLib()
        {
            try
            {
                if (!Directory.Exists(_libRoot)) Directory.CreateDirectory(_libRoot);
                Process.Start("explorer.exe", "\"" + _libRoot + "\"");
            }
            catch (Exception ex) { Say("打开存档库失败：" + ex.Message); }
        }

        void OpenLive()
        {
            try
            {
                string root = SaveStore.LiveRoot();
                if (!Directory.Exists(root))
                {
                    UiDialog.Info(FindForm(), "SekiroModOrganizer", "游戏存档目录还不存在：\n" + root);
                    return;
                }
                Process.Start("explorer.exe", "\"" + root + "\"");
            }
            catch (Exception ex) { Say("打开游戏存档目录失败：" + ex.Message); }
        }

        void OpenSettingsDir()
        {
            try { Process.Start("explorer.exe", "\"" + AppSettings.SettingsDir() + "\""); }
            catch (Exception ex) { Say("打开设置目录失败：" + ex.Message); }
        }

        void OpenFolder(string path)
        {
            if (path == null) return;
            if (!Directory.Exists(path)) { Say("目录不存在：" + path); return; }
            try { Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception ex) { Say("打开目录失败：" + ex.Message); }
        }

        void Say(string s)
        {
            Action<string> h = StatusSink;
            if (h != null) h(s);
        }
    }

    // 存档卡片列表（原存档管理器 SnapList 原样迁入）：
    // 单控件自绘，表头 当前/备注/备份时间/类型/存档写入/大小/文件夹；
    // 第一行固定是"游戏里的当前存档"（不可读/删/改），下面按自定义顺序排库内快照，可拖拽排序。
    public class SnapListView : ScrollableControl
    {
        private const int HeaderH = 28;
        private const int CardH = 52;
        private const int Gap = 6;
        private const int Side = 14;
        public List<Snap> Items = new List<Snap>();
        private int _selected = -1;
        private int _hover = -1;
        private bool _pressed, _dragging;
        private int _dragFrom = -1, _dragStartY, _dropAt = -1;
        private Font _fTitle, _fSub, _fHead;
        private string _emptyText = "还没有存档快照";
        public event EventHandler RestoreRequested;
        public event EventHandler NoteRequested;
        public event EventHandler DeleteRequested;
        public event EventHandler OrderChanged;

        public SnapListView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.Page;
            AutoScroll = true;
            TabStop = true;
            _fTitle = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            _fSub = new Font("Microsoft YaHei UI", 9f);
            _fHead = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_fTitle != null) _fTitle.Dispose();
                if (_fSub != null) _fSub.Dispose();
                if (_fHead != null) _fHead.Dispose();
            }
            base.Dispose(disposing);
        }

        public int SnapCount { get { return Items.Count; } }
        public void SetEmptyText(string text) { _emptyText = text ?? ""; Invalidate(); }

        public Snap Selected
        {
            get { return (_selected >= 0 && _selected < Items.Count) ? Items[_selected] : null; }
        }

        public void SetItems(List<Snap> items, string selectDir)
        {
            Items = items ?? new List<Snap>();
            _selected = -1;
            _hover = -1;
            if (!string.IsNullOrEmpty(selectDir))
            {
                for (int i = 0; i < Items.Count; i++)
                    if (string.Equals(Items[i].Dir, selectDir, StringComparison.OrdinalIgnoreCase)) { _selected = i; break; }
            }
            if (_selected < 0)
            {
                for (int i = 0; i < Items.Count; i++)
                    if (Items[i].IsCurrent && !Items[i].IsLive) { _selected = i; break; }
            }
            if (_selected < 0)
            {
                for (int i = 0; i < Items.Count; i++)
                    if (!Items[i].IsLive) { _selected = i; break; }
            }
            if (_selected < 0 && Items.Count > 0) _selected = 0;
            AutoScrollPosition = new Point(0, 0);
            Relayout();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        private int CardWidth()
        {
            int w = ClientSize.Width - Side * 2;
            if (w < 200) w = 200;
            return w;
        }

        private Rectangle CardRect(int i)
        {
            int y = HeaderH + 6 + i * (CardH + Gap) + AutoScrollPosition.Y;
            return new Rectangle(Side, y, CardWidth(), CardH);
        }

        private void Relayout()
        {
            int total = HeaderH + 6 + Items.Count * (CardH + Gap) + 6;
            AutoScrollMinSize = new Size(0, total);
            Invalidate();
        }

        private int HitIndex(int y)
        {
            if (y < HeaderH) return -1;
            int cy = y - AutoScrollPosition.Y;
            for (int i = 0; i < Items.Count; i++)
            {
                int top = HeaderH + 6 + i * (CardH + Gap);
                if (cy >= top && cy < top + CardH) return i;
            }
            return -1;
        }

        private void EnsureVisible(int i)
        {
            int top = HeaderH + 6 + i * (CardH + Gap);
            int bottom = top + CardH;
            int scrollY = -AutoScrollPosition.Y;
            int h = ClientSize.Height;
            if (top < scrollY + HeaderH) scrollY = Math.Max(0, top - HeaderH);
            else if (bottom > scrollY + h) scrollY = bottom - h;
            AutoScrollPosition = new Point(0, scrollY);
        }

        private void SelectIndex(int idx)
        {
            if (idx < 0 || idx >= Items.Count) return;
            if (_selected != idx) { _selected = idx; Invalidate(); }
        }

        private int SnapDropIndex(int y)
        {
            int snapCount = Math.Max(0, Items.Count - 1);
            for (int i = 1; i < Items.Count; i++)
            {
                Rectangle r = CardRect(i);
                if (y < r.Top + r.Height / 2) return i - 1;
            }
            return snapCount;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_pressed && _dragFrom >= 0)
            {
                if (!_dragging && Math.Abs(e.Y - _dragStartY) > 4) { _dragging = true; Cursor = Cursors.SizeAll; }
                if (_dragging) { _dropAt = SnapDropIndex(e.Y); Invalidate(); return; }
            }
            int idx = HitIndex(e.Y);
            if (idx != _hover) { _hover = idx; Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging && _hover != -1) { _hover = -1; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            int idx = HitIndex(e.Y);
            if (idx < 0) return;
            SelectIndex(idx);
            if (idx > 0)   // live 卡固定第一，不参与拖动
            {
                _pressed = true;
                _dragFrom = idx;
                _dragStartY = e.Y;
                _dragging = false;
                _dropAt = idx - 1;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int idx = HitIndex(e.Y);
            if (e.Button == MouseButtons.Right)
            {
                if (idx >= 0) SelectIndex(idx);
                else { _selected = -1; Invalidate(); }
                if (ContextMenuStrip != null) ContextMenuStrip.Show(this, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (_dragging && _dragFrom >= 1)
            {
                int target = _dropAt;
                if (target > _dragFrom - 1) target--;
                target = Math.Max(0, Math.Min(Items.Count - 2, target));
                Snap moved = Items[_dragFrom];
                Items.RemoveAt(_dragFrom);
                Items.Insert(target + 1, moved);
                _selected = target + 1;
                _dragging = false; _pressed = false; _dragFrom = -1;
                Cursor = Cursors.Default;
                Invalidate();
                EventHandler h = OrderChanged;
                if (h != null) h(this, EventArgs.Empty);
                return;
            }
            _pressed = false; _dragging = false; _dragFrom = -1; Cursor = Cursors.Default;
            if (idx >= 0) SelectIndex(idx);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (_selected >= 0)
            {
                EventHandler h = RestoreRequested;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && _dragging)
            {
                _dragging = false; _pressed = false; _dragFrom = -1;
                Cursor = Cursors.Default; Invalidate(); e.Handled = true; return;
            }
            if (e.KeyCode == Keys.Down && _selected + 1 < Items.Count) { SelectIndex(_selected + 1); EnsureVisible(_selected); e.Handled = true; }
            else if (e.KeyCode == Keys.Up && _selected > 0) { SelectIndex(_selected - 1); EnsureVisible(_selected); e.Handled = true; }
            else if (e.KeyCode == Keys.F2) { EventHandler h = NoteRequested; if (h != null) h(this, EventArgs.Empty); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete) { EventHandler h = DeleteRequested; if (h != null) h(this, EventArgs.Empty); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { EventHandler h = RestoreRequested; if (h != null) h(this, EventArgs.Empty); e.Handled = true; }
        }

        private int[] ColWidths(int cardW)
        {
            int inner = Math.Max(200, cardW - 24);
            int wState = 56, wBackup = 126, wKind = 44, wSaved = 126, wSize = 58;
            int wNote = Math.Max(100, inner * 20 / 100);
            int gaps = 6 * 8;
            int wFolder = inner - wState - wNote - wBackup - wKind - wSaved - wSize - gaps;
            if (wFolder < 70)
            {
                wNote = Math.Max(80, wNote - (70 - wFolder));
                wFolder = inner - wState - wNote - wBackup - wKind - wSaved - wSize - gaps;
            }
            if (wFolder < 50) wFolder = 50;
            return new int[] { wState, wNote, wBackup, wKind, wSaved, wSize, wFolder };
        }

        private void DrawCell(Graphics g, string text, Font font, Color color, Rectangle r)
        {
            TextRenderer.DrawText(g, text ?? "", font, r, color,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Ui.Page);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            g.SetClip(new Rectangle(0, HeaderH, ClientSize.Width, Math.Max(0, ClientSize.Height - HeaderH)));
            if (Items.Count == 0)
            {
                TextRenderer.DrawText(g, _emptyText, _fSub,
                    new Rectangle(0, HeaderH, ClientSize.Width, Math.Max(0, ClientSize.Height - HeaderH)),
                    Ui.TextSub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            else
            {
                for (int i = 0; i < Items.Count; i++)
                {
                    Snap s = Items[i];
                    Rectangle r = CardRect(i);
                    if (r.Bottom < HeaderH || r.Top > ClientSize.Height) continue;
                    bool sel = i == _selected;
                    bool hover = i == _hover && !sel;
                    using (GraphicsPath p = Ui.Round(r, 8))
                    {
                        using (SolidBrush b = new SolidBrush(hover ? Color.FromArgb(252, 253, 254) : Color.White))
                            g.FillPath(b, p);
                        using (Pen pen = new Pen(sel ? Ui.Accent : Color.FromArgb(214, 219, 226), sel ? 1.6f : 1f))
                            g.DrawPath(pen, p);
                    }
                    int[] ws = ColWidths(r.Width);
                    int x = r.X + 12;
                    int y = r.Y + 4;
                    int h = r.Height - 8;
                    string state = s.IsCurrent ? "✔" : "";
                    DrawCell(g, state, _fSub, s.IsLive || s.IsCurrent ? Ui.Accent : Ui.TextSub,
                        new Rectangle(x, y, ws[0], h));
                    x += ws[0] + 8;
                    string title = s.IsLive ? "游戏里的当前存档" : (string.IsNullOrEmpty(s.Note) ? "无备注" : s.Note);
                    DrawCell(g, title, _fTitle, Ui.TextMain, new Rectangle(x, y, ws[1], h));
                    x += ws[1] + 8;
                    DrawCell(g, s.IsLive ? "—" : s.Time.ToString("yyyy-MM-dd HH:mm"), _fSub, Ui.TextMain,
                        new Rectangle(x, y, ws[2], h));
                    x += ws[2] + 8;
                    DrawCell(g, s.Kind, _fSub, Ui.TextMain, new Rectangle(x, y, ws[3], h));
                    x += ws[3] + 8;
                    DrawCell(g, s.SavedAt.ToString("yyyy-MM-dd HH:mm"), _fSub, Ui.TextMain,
                        new Rectangle(x, y, ws[4], h));
                    x += ws[4] + 8;
                    DrawCell(g, SaveStore.SizeText(s.Size), _fSub, Ui.TextMain, new Rectangle(x, y, ws[5], h));
                    x += ws[5] + 8;
                    DrawCell(g, s.Name, _fSub, Ui.TextSub, new Rectangle(x, y, Math.Max(20, r.Right - 12 - x), h));
                }
            }
            if (_dragging && _dropAt >= 0 && Items.Count > 1)
            {
                int lineY;
                if (_dropAt <= 0) lineY = CardRect(1).Top - Gap / 2;
                else lineY = CardRect(Math.Min(_dropAt, Items.Count - 1)).Bottom + Gap / 2;
                using (Pen pen = new Pen(Ui.Accent, 2f))
                    g.DrawLine(pen, Side + 10, lineY, Side + CardWidth() - 10, lineY);
            }
            g.ResetClip();

            using (SolidBrush hb = new SolidBrush(Ui.Page))
                g.FillRectangle(hb, 0, 0, ClientSize.Width, HeaderH);
            int[] hw = ColWidths(CardWidth());
            int hx = Side + 12;
            int hy = 4;
            int hh = HeaderH - 6;
            string[] heads = { "当前", "备注", "备份时间", "类型", "存档写入", "大小", "文件夹" };
            for (int c = 0; c < heads.Length; c++)
            {
                int cw = c == heads.Length - 1 ? Math.Max(20, ClientSize.Width - Side - 12 - hx) : hw[c];
                DrawCell(g, heads[c], _fHead, Ui.TextSub, new Rectangle(hx, hy, cw, hh));
                hx += hw[c] + 8;
            }
            using (Pen line = new Pen(Color.FromArgb(214, 219, 226)))
                g.DrawLine(line, 0, HeaderH - 1, ClientSize.Width, HeaderH - 1);
        }
    }
}