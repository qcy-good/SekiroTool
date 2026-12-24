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
        private Label _info, _warn, _lblNote, _lblScope;
        private UiInput _note;
        private CheckBox _chkPrefix;
        private ScopeSwitch _scopeSwitch;
        private List<Snap> _allSnaps = new List<Snap>();   // 全部快照（不随档位页过滤），用于切换页面/保存完整排序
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
        private bool _recycleBusy;    // 后台查找/还原回收站进行中（防重复触发）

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

            _chkPrefix = new CheckBox();
            _chkPrefix.Text = "备注自动加前缀";
            _chkPrefix.AutoSize = true;
            _chkPrefix.BackColor = Ui.Page;
            _chkPrefix.ForeColor = Ui.TextSub;
            _chkPrefix.Font = new Font("Microsoft YaHei UI", 8.5f);
            _chkPrefix.Checked = _settings.NotePrefix;
            _chkPrefix.CheckedChanged += delegate
            {
                if (_settings.NotePrefix != _chkPrefix.Checked)
                {
                    _settings.NotePrefix = _chkPrefix.Checked;
                    _settings.Save();
                }
                UpdateNoteCue();
            };
            _top.Controls.Add(_chkPrefix);

            _lblScope = new Label();
            _lblScope.Text = "档位页";
            _lblScope.AutoSize = true;
            _lblScope.ForeColor = Ui.TextSub;
            _top.Controls.Add(_lblScope);

            _scopeSwitch = new ScopeSwitch();
            _scopeSwitch.Selected = _settings.BackupScope;
            _scopeSwitch.HasMain = true;
            _scopeSwitch.HasCoop = true;
            _scopeSwitch.ScopeChanged += delegate
            {
                if (_settings.BackupScope != _scopeSwitch.Selected)
                {
                    _settings.BackupScope = _scopeSwitch.Selected;
                    _settings.Save();
                }
                UpdateNoteCue();
                ShowScopePage(null);
            };
            _top.Controls.Add(_scopeSwitch);
            UpdateNoteCue();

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
            int swW = 156;
            int swX = btnX - 10 - swW;
            _scopeSwitch.SetBounds(swX, 50, swW, 30);
            _lblScope.Location = new Point(swX - 8 - _lblScope.Width, 58);
            int noteW = _lblScope.Left - 12 - 76;
            if (noteW < 120) noteW = 120;
            int prefW = 116;
            int inputW = noteW - prefW - 8;
            if (inputW < 120) inputW = 120;
            _note.SetBounds(76, 50, inputW, 30);
            _chkPrefix.Location = new Point(76 + inputW + 8, 56);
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
                miRevert.Enabled = !_recycleBusy;   // 全局项：空白处右键也能还原；后台找回收站时先禁用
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
            UpdateBackupScopeState();
            if (err != null)
            {
                _warn.ForeColor = Color.FromArgb(180, 40, 40);
                _warn.Text = "⚠ 扫描存档失败：" + err;
                if (SaveStore.GameRunning()) SetGameRunningHint(true);
                _busy = false;
                return;
            }
            if (snaps == null) snaps = new List<Snap>();
            _allSnaps = snaps;

            // 还原刷新前的选中项；没有就选当前快照，再退到第一份库内快照，别静默落到只读 live 卡
            string pickDir = _list.Selected != null ? _list.Selected.Dir : null;
            if (_wantSelectDir != null) { pickDir = _wantSelectDir; _wantSelectDir = null; }
            if (pickDir == null)
            {
                foreach (Snap s in snaps)
                    if (s.IsCurrent && !s.IsLive) { pickDir = s.Dir; break; }
            }
            ShowScopePage(pickDir);

            string rootLive = SaveStore.LiveRoot();
            string liveSl2 = accountDir == null ? null : Path.Combine(accountDir, SaveStore.SAVE_STEM + ".sl2");
            string liveCo2 = accountDir == null ? null : Path.Combine(accountDir, SaveStore.SAVE_STEM + ".co2");
            _info.Text = "当前存档　单人 " + LiveText(liveSl2) + "　｜　联机 " + LiveText(liveCo2);

            // ---- 统计 + 提示（口径同原存档管理器）----
            string hSl2 = SaveStore.HashOf(liveSl2, _hashCache);
            string hCo2 = SaveStore.HashOf(liveCo2, _hashCache);
            int n = 0;
            long total = 0;
            int dupCount = 0;
            bool anyMatch = false;
            bool sl2Any = (hSl2 == null), co2Any = (hCo2 == null);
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
                if (s.HasMain && hSl2 != null && SaveStore.SameFile(s.Sl2, liveSl2, hSl2, _hashCache)) sl2Any = true;
                if (s.HasCoop && hCo2 != null && SaveStore.SameFile(s.Co2, liveCo2, hCo2, _hashCache)) co2Any = true;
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
                    _warn.Text = "⚠ 这个存档目录里没有 " + SaveStore.SAVE_STEM + ".sl2 或 " + SaveStore.SAVE_STEM + ".co2（还没在游戏里存过档？）· " + stat;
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
                if (!sl2Any && !co2Any) who = "单人档、联机档都有未备份的新进度";
                else if (!sl2Any) who = "单人档有未备份的新进度";
                else if (!co2Any) who = "联机档有未备份的新进度";
                else who = "单人与联机档不是同一次备份的";
                _warn.Text = "⚠ " + who + " · " + stat;
            }
            if (SaveStore.GameRunning()) SetGameRunningHint(true);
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
            string hash = SaveStore.ContentKey(_accountDir, _hashCache);
            if (hash == null) return;
            // 只要存档库里已有同档型同内容的快照就不新建，不必是最新那份
            string same = SaveStore.FindSameContentSnapshot(_libRoot, _accountDir, hash, _hashCache);
            if (same != null)
            {
                Say("存档内容和「" + Path.GetFileName(same) + "」一样，未新建自动快照");
                return;
            }
            Snap s = SaveStore.BackupCurrent(_accountDir, _libRoot, "自动", "启动", true, _hashCache, SaveScope.Both);
            if (s == null) return;
            SaveStore.RotateAuto(_libRoot, _accountDir, _settings.AutoKeep, IsCustomLib(), Application.StartupPath);
            Reload();
            Say("检测到存档有变化，已自动存一份（" + SaveStore.ScopeLabel(s.Scope) + "）");
        }

        // ---------- 备份当前存档 ----------

        static SaveScope PickAvailableScope(SaveScope preferred, bool hasMain, bool hasCoop)
        {
            if (ScopeSwitch.IsAvailable(preferred, hasMain, hasCoop)) return preferred;
            if (hasMain && hasCoop) return SaveScope.Both;
            if (hasMain) return SaveScope.Main;
            if (hasCoop) return SaveScope.Coop;
            return preferred;
        }

        // 档位页：按当前选中的档位过滤快照，并保留完整排序 _allSnaps
        void ShowScopePage(string pickDir)
        {
            SaveScope scope = _scopeSwitch.Selected;
            List<Snap> view = new List<Snap>();
            foreach (Snap s in _allSnaps)
                if (s.IsLive || s.Scope == scope) view.Add(s);
            string empty;
            if (_allSnaps.Count == 0 && _busy) empty = "正在读取存档…";
            else if (scope == SaveScope.Both) empty = "还没有双档快照";
            else if (scope == SaveScope.Main) empty = "还没有单人快照";
            else empty = "还没有联机快照";
            _list.SetEmptyText(empty);
            _list.SetItems(view, pickDir);
        }

        void UpdateNoteCue()
        {
            SaveScope sc = _scopeSwitch.Selected;
            if (!_settings.NotePrefix) _note.Cue = "给这次备份起个名，可留空";
            else if (sc == SaveScope.Main) _note.Cue = "备注自动加「单人档-」前缀，可留空";
            else if (sc == SaveScope.Coop) _note.Cue = "备注自动加「联机档-」前缀，可留空";
            else _note.Cue = "给这次备份起个名，可留空（双档不加前缀）";
        }

        void UpdateBackupScopeState()
        {
            // 三个档位都是独立页面，缺当前游戏文件也能点进去看历史快照
            _scopeSwitch.HasMain = true;
            _scopeSwitch.HasCoop = true;
            UpdateNoteCue();
        }

        void Backup()
        {
            if (_accountDir == null)
            {
                UiDialog.Error(FindForm(), "SekiroModOrganizer", "没找到游戏存档（%APPDATA%\\Sekiro\\<账户>\\S0000.sl2 或 S0000.co2）。");
                return;
            }
            bool hm = File.Exists(Path.Combine(_accountDir, SaveStore.SAVE_STEM + ".sl2"));
            bool hc = File.Exists(Path.Combine(_accountDir, SaveStore.SAVE_STEM + ".co2"));
            SaveScope scope = PickAvailableScope(_scopeSwitch.Selected, hm, hc);
            if (_scopeSwitch.Selected != scope)
            {
                _scopeSwitch.Selected = scope;
                ShowScopePage(null);
            }
            if (_settings.BackupScope != scope)
            {
                _settings.BackupScope = scope;
                _settings.Save();
            }
            UpdateNoteCue();
            if (!ScopeSwitch.IsAvailable(scope, hm, hc))
            {
                UiDialog.Error(FindForm(), "SekiroModOrganizer", "没有可备份的存档文件（S0000.sl2 / S0000.co2 都不存在）。");
                return;
            }
            string rawNote = (_note.Text ?? "").Trim();
            string note = _settings.NotePrefix ? SaveStore.ApplyNotePrefix(rawNote, scope) : rawNote;
            Snap s = SaveStore.BackupCurrent(_accountDir, _libRoot, "手动", note, false, _hashCache, scope);
            if (s == null)
            {
                UiDialog.Error(FindForm(), "备份失败", "复制存档失败（所选的存档文件不存在，或游戏正在运行/存档目录不可写）。");
                return;
            }
            _note.Text = "";
            _wantSelectDir = s.Dir;
            Reload();
            Say("已备份" + SaveStore.ScopeLabel(s.Scope) + "到 存档库\\" + Path.GetFileName(_accountDir.TrimEnd('\\')) + "\\" + s.Name);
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
            using (RestoreDialog dlg = new RestoreDialog(s.Time, s.Note, s.Name, s.Auto, SaveStore.ScopeLabel(s.Scope)))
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

        // 回收站只读当前用户 $I 元数据（不再走 Shell.Application 逐项 COM），且查找与还原都放后台线程，界面不卡
        void RestoreFromRecycleBinDialog()
        {
            if (_recycleBusy) { Say("正在处理回收站，请稍候…"); return; }
            string lib = string.IsNullOrEmpty(_libRoot) ? SaveStore.ResolveLibRoot(_settings) : _libRoot;
            _recycleBusy = true;
            Say("正在查找回收站…");
            UiTask.Run(delegate
            {
                List<string> found = new List<string>();
                try { found = SaveStore.ListRecycledSnapshots(lib); } catch { }
                UiTask.Post(this, delegate
                {
                    _recycleBusy = false;
                    if (IsDisposed) return;
                    if (found == null || found.Count == 0)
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
                        RestoreChosenSnapshot(orig);
                    }
                });
            });
        }

        void RestoreChosenSnapshot(string orig)
        {
            if (_recycleBusy) return;
            _recycleBusy = true;
            string name = Path.GetFileName(orig.TrimEnd('\\'));
            Say("正在从回收站还原：" + name + "…");
            UiTask.Run(delegate
            {
                bool ok = false;
                try { ok = Native.RestoreFromRecycleBin(orig); } catch { }
                UiTask.Post(this, delegate
                {
                    _recycleBusy = false;
                    if (IsDisposed) return;
                    if (ok)
                    {
                        Reload();
                        Say("已从回收站还原：" + name + "（若不在列表里点「刷新」）");
                    }
                    else
                    {
                        Say("还原失败：可能已清空回收站，或原位置不可写");
                    }
                });
            });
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
            SaveScope scope = _scopeSwitch.Selected;
            // 只把当前档位页里的新顺序填回完整排序对应档位的位置，不丢其它档位页的顺序
            Snap live = null;
            List<Snap> full = new List<Snap>();
            foreach (Snap s in _allSnaps)
            {
                if (s.IsLive) live = s;
                else full.Add(s);
            }
            Queue<Snap> moved = new Queue<Snap>();
            foreach (Snap s in _list.Items)
                if (!s.IsLive && s.Scope == scope) moved.Enqueue(s);
            for (int i = 0; i < full.Count && moved.Count > 0; i++)
            {
                if (full[i].Scope == scope) full[i] = moved.Dequeue();
            }
            SaveStore.SaveOrder(AppSettings.SettingsDir(), SaveStore.LegacyStateDir(), acc, full);
            _allSnaps = new List<Snap>();
            if (live != null) _allSnaps.Add(live);
            _allSnaps.AddRange(full);
        }

        // ---------- 启动游戏（逻辑与轮询在 ShellForm 共用的 GameLauncher 里，两页按钮状态自动同步） ----------

        public void BindLauncher(GameLauncher launcher)
        {
            _game = launcher;
            launcher.StateChanged += delegate(bool locked) { GameLauncher.StyleLaunchButton(_launch, locked); };
            // 游戏启动瞬间只改「游戏运行中」提示，不再全量扫描存档库/算哈希，避免和游戏加载抢磁盘；
            // 退出后仍由 OnGameExited 等 2 秒收档并刷新；切到存档页或切回窗口照常刷新。
            launcher.GameStarted += delegate { SetGameRunningHint(true); };
            launcher.GameExited += delegate { SetGameRunningHint(false); OnGameExited(); };
            GameLauncher.StyleLaunchButton(_launch, launcher.Locked);
        }

        // 只更新顶部提示里的「⚠ 游戏运行中」，不动列表和哈希
        void SetGameRunningHint(bool on)
        {
            if (_warn == null || _warn.IsDisposed) return;
            const string tag = "⚠ 游戏运行中";
            string cur = _warn.Text ?? "";
            string clean = cur.Replace("　" + tag, "").Replace(tag, "").TrimEnd('　', ' ');
            _warn.Text = on ? (clean.Length == 0 ? tag : clean + "　" + tag) : clean;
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
            string key = _accountDir == null ? null : SaveStore.ContentKey(_accountDir, _hashCache);
            if (key == null)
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

            string same = SaveStore.FindSameContentSnapshot(_libRoot, _accountDir, key, _hashCache);
            if (same != null)
            {
                SaveStore.SaveLastRead(settingsDir, SaveStore.LAST_READ_CURRENT);
                Reload();
                Say("刚退出游戏：存档和「" + Path.GetFileName(same) + "」一样，没新建快照");
                return;
            }

            Snap s = SaveStore.BackupCurrent(_accountDir, _libRoot, "自动", "退出", true, _hashCache, SaveScope.Both);
            if (s == null) { Reload(); return; }
            SaveStore.RotateAuto(_libRoot, _accountDir, _settings.AutoKeep, IsCustomLib(), Application.StartupPath);
            SaveStore.SaveLastRead(settingsDir, SaveStore.LAST_READ_CURRENT);
            _wantSelectDir = s.Dir;
            Reload();
            Say("刚退出游戏，已自动把这次的存档收进存档库（" + SaveStore.ScopeLabel(s.Scope) + "）");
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
            if (_collectTimer != null && _collectTimer.Enabled) return;  // 退出收档的 2 秒等待里不提前刷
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
        private Font _fTitle, _fSub, _fHead;
        private string _emptyText = "还没有存档快照";
        private System.Windows.Forms.Timer _edge;
        // 自己管垂直滚动（不用 ScrollableControl.AutoScroll 的像素滚动：
        // 它滚动时直接挪屏幕像素、只补画露出的一条，会把固定表头留在列表中间）
        private VScrollBar _vsb;
        private int _scrollY;
        private int _contentH;
        private bool _syncingSb;

        // 拖拽排序（动画与显示形式对齐模组页 ModListView：虚线占位 + 半透浮动卡 + 带折角箭头的插入线）
        private bool _pressed;
        private int _pressedIdx = -1;
        private int _pressY;
        private int _dragDy;
        private bool _dragging;
        private int _dragFrom = -1;
        private int _dropAt = -1;

        // 拖动时浮动卡的透明度（与模组页共用同一份口径/同一个 透明度.txt）：
        // 第一行文字层、第二行背景层（0.10~1.00）
        static float GhostTextAlpha = 1.00f;
        static float GhostBgAlpha = 0.10f;

        static SnapListView()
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
        public event EventHandler RestoreRequested;
        public event EventHandler NoteRequested;
        public event EventHandler DeleteRequested;
        public event EventHandler OrderChanged;

        public SnapListView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.Page;
            AutoScroll = false;
            TabStop = true;
            _fTitle = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            _fSub = new Font("Microsoft YaHei UI", 9f);
            _fHead = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);

            _vsb = new VScrollBar();
            _vsb.Dock = DockStyle.Right;
            _vsb.Width = SystemInformation.VerticalScrollBarWidth;
            _vsb.Visible = false;
            _vsb.TabStop = false;
            _vsb.ValueChanged += delegate
            {
                if (_syncingSb) return;
                int v = _vsb.Value;
                if (v != _scrollY) { _scrollY = v; Invalidate(); }
            };
            Controls.Add(_vsb);

            _edge = new System.Windows.Forms.Timer();
            _edge.Interval = 40;
            _edge.Tick += delegate { EdgeScroll(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_edge != null) { _edge.Dispose(); _edge = null; }
                if (_vsb != null) { _vsb.Dispose(); _vsb = null; }
                if (_fTitle != null) _fTitle.Dispose();
                if (_fSub != null) _fSub.Dispose();
                if (_fHead != null) _fHead.Dispose();
            }
            base.Dispose(disposing);
        }

        void ResetDrag()
        {
            if (_edge != null) _edge.Stop();
            _pressed = false;
            _pressedIdx = -1;
            _dragging = false;
            _dragFrom = -1;
            _dropAt = -1;
            if (Capture) Capture = false;
            if (Cursor == Cursors.SizeAll) Cursor = Cursors.Default;
        }

        public int SnapCount { get { return Items.Count; } }
        public void SetEmptyText(string text) { _emptyText = text ?? ""; Invalidate(); }

        public Snap Selected
        {
            get { return (_selected >= 0 && _selected < Items.Count) ? Items[_selected] : null; }
        }

        public void SetItems(List<Snap> items, string selectDir)
        {
            ResetDrag();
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
            _scrollY = 0;
            Relayout();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        int ScrollReserve()
        {
            return (_vsb != null && _vsb.Visible) ? _vsb.Width : 0;
        }

        void SyncScrollBar()
        {
            if (_vsb == null) return;
            int h = Math.Max(1, ClientSize.Height);
            int max = Math.Max(0, _contentH - h);
            if (_scrollY > max) _scrollY = max;
            if (_scrollY < 0) _scrollY = 0;
            _syncingSb = true;
            try
            {
                if (max <= 0)
                {
                    _vsb.Visible = false;
                    _vsb.Value = 0;
                }
                else
                {
                    _vsb.Visible = true;
                    _vsb.Minimum = 0;
                    _vsb.SmallChange = CardH;
                    _vsb.LargeChange = h;
                    _vsb.Maximum = max + h - 1;
                    _vsb.Value = _scrollY;
                }
            }
            finally { _syncingSb = false; }
        }

        void SetScrollY(int y)
        {
            int max = Math.Max(0, _contentH - Math.Max(1, ClientSize.Height));
            if (y < 0) y = 0;
            if (y > max) y = max;
            if (y == _scrollY) return;
            _scrollY = y;
            if (_vsb != null && _vsb.Visible && _vsb.Value != y)
            {
                _syncingSb = true;
                try { _vsb.Value = y; }
                finally { _syncingSb = false; }
            }
            Invalidate();
        }

        private int CardWidth()
        {
            int w = ClientSize.Width - Side * 2 - ScrollReserve();
            if (w < 200) w = 200;
            return w;
        }

        private Rectangle CardRectContent(int i)
        {
            int y = HeaderH + 6 + i * (CardH + Gap);
            return new Rectangle(Side, y, CardWidth(), CardH);
        }

        private Rectangle CardRect(int i)
        {
            Rectangle r = CardRectContent(i);
            r.Offset(0, -_scrollY);
            return r;
        }

        private void Relayout()
        {
            _contentH = HeaderH + 6 + Items.Count * (CardH + Gap) + 6;
            SyncScrollBar();
            Invalidate();
        }

        private int HitIndex(int y)
        {
            if (y < HeaderH) return -1;
            int cy = y + _scrollY;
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
            int scrollY = _scrollY;
            int h = ClientSize.Height;
            if (top < scrollY + HeaderH) scrollY = Math.Max(0, top - HeaderH);
            else if (bottom > scrollY + h) scrollY = bottom - h;
            SetScrollY(scrollY);
        }

        private void SelectIndex(int idx)
        {
            if (idx < 0 || idx >= Items.Count) return;
            if (_selected != idx) { _selected = idx; Invalidate(); }
        }

        // 有 live 卡时它固定在第 0 行不参与拖动；没有 live 卡的分页从第 0 行起都可以拖
        private int FirstDraggableIndex()
        {
            return (Items.Count > 0 && Items[0].IsLive) ? 1 : 0;
        }

        // 拖拽落点：鼠标客户区 Y 对应的插入缝。返回 i 表示插到 Items[i] 前面；
        // Items.Count 表示插到最后一份快照之后。跟模组页一致：同一落点（原位置前后）不画线。
        private int DropIndexAt(int clientY)
        {
            int cy = clientY + _scrollY;
            int start = FirstDraggableIndex();
            for (int i = start; i < Items.Count; i++)
            {
                Rectangle r = CardRectContent(i);
                if (cy < r.Top + r.Height / 2) return i;
            }
            return Items.Count;
        }

        void UpdateDrop(Point p)
        {
            int start = FirstDraggableIndex();
            int at = DropIndexAt(p.Y);
            if (at < start) at = start;
            if (at > Items.Count) at = Items.Count;
            _dropAt = at;
            Invalidate();
        }

        // 拖到上下边缘时自动滚动，长列表也能拖到底（口径同模组页，顶部让开表头）
        void EdgeScroll()
        {
            if (!_dragging) { _edge.Stop(); return; }
            int y = PointToClient(Cursor.Position).Y;
            int step = 0;
            if (y < HeaderH + 22) step = -14;
            else if (y > ClientSize.Height - 26) step = 14;
            if (step == 0) return;
            SetScrollY(_scrollY + step);
            UpdateDrop(PointToClient(Cursor.Position));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                UpdateDrop(e.Location);
                return;
            }
            if (_pressed && _pressedIdx >= FirstDraggableIndex())
            {
                if (Math.Abs(e.Y - _pressY) > 4)
                {
                    _dragging = true;
                    _dragFrom = _pressedIdx;
                    _dropAt = _dragFrom;
                    _hover = -1;
                    Capture = true;
                    Cursor = Cursors.SizeAll;
                    if (_edge != null) _edge.Start();
                    UpdateDrop(e.Location);
                    return;
                }
            }
            int idx = HitIndex(e.Y);
            if (idx != _hover) { _hover = idx; Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragging || _pressed) return;
            if (_hover != -1) { _hover = -1; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            int idx = HitIndex(e.Y);
            if (idx < 0) return;
            SelectIndex(idx);
            if (idx >= FirstDraggableIndex())   // live 卡固定第一，不参与拖动
            {
                Rectangle content = CardRectContent(idx);
                int cy = e.Y + _scrollY;
                _pressed = true;
                _pressedIdx = idx;
                _pressY = e.Y;
                _dragDy = cy - content.Top;
                _dropAt = idx;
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

            bool wasDrag = _dragging;
            int from = _dragFrom, to = _dropAt;
            if (_edge != null) _edge.Stop();
            _pressed = false;
            _pressedIdx = -1;
            _dragging = false;
            _dragFrom = -1;
            _dropAt = -1;
            if (Capture) Capture = false;
            if (wasDrag && Cursor == Cursors.SizeAll) Cursor = Cursors.Default;

            if (wasDrag)
            {
                Invalidate();
                int start = FirstDraggableIndex();
                if (from >= start && to >= start && to <= Items.Count && from < Items.Count)
                {
                    if (to > from) to--;
                    if (to != from && to >= start)
                    {
                        Snap moved = Items[from];
                        Items.RemoveAt(from);
                        Items.Insert(to, moved);
                        _selected = to;
                        Invalidate();
                        EventHandler h = OrderChanged;
                        if (h != null) h(this, EventArgs.Empty);
                    }
                }
                return;
            }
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
                // Esc 取消本次拖动，卡片回原位
                ResetDrag();
                Invalidate();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Down && _selected + 1 < Items.Count) { SelectIndex(_selected + 1); EnsureVisible(_selected); e.Handled = true; }
            else if (e.KeyCode == Keys.Up && _selected > 0) { SelectIndex(_selected - 1); EnsureVisible(_selected); e.Handled = true; }
            else if (e.KeyCode == Keys.F2) { EventHandler h = NoteRequested; if (h != null) h(this, EventArgs.Empty); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete) { EventHandler h = DeleteRequested; if (h != null) h(this, EventArgs.Empty); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { EventHandler h = RestoreRequested; if (h != null) h(this, EventArgs.Empty); e.Handled = true; }
        }

        // 滚轮按卡片步长滚（口径同模组页），每次滚动整块重绘，避免留下重复表头
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_dragging) return;
            int step = e.Delta > 0 ? -(CardH + Gap) * 2 : (CardH + Gap) * 2;
            SetScrollY(_scrollY + step);
        }

        private int[] ColWidths(int cardW)
        {
            int inner = Math.Max(200, cardW - 24);
            int wState = 56, wBackup = 126, wKind = 78, wSaved = 126, wSize = 58;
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
                    if (_dragging && i == _dragFrom)
                    {
                        DrawPlaceholder(g, r);
                        continue;
                    }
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
                    string kindText = s.IsLive ? ("当前·" + SaveStore.ScopeLabel(s.Scope)) : (s.Kind + "·" + SaveStore.ScopeLabel(s.Scope));
                    DrawCell(g, kindText, _fSub, Ui.TextMain, new Rectangle(x, y, ws[3], h));
                    x += ws[3] + 8;
                    DrawCell(g, s.SavedAt.ToString("yyyy-MM-dd HH:mm"), _fSub, Ui.TextMain,
                        new Rectangle(x, y, ws[4], h));
                    x += ws[4] + 8;
                    DrawCell(g, SaveStore.SizeText(s.Size), _fSub, Ui.TextMain, new Rectangle(x, y, ws[5], h));
                    x += ws[5] + 8;
                    DrawCell(g, s.Name, _fSub, Ui.TextSub, new Rectangle(x, y, Math.Max(20, r.Right - 12 - x), h));
                }
            }
            // 顺序同模组页：先画（几乎全透的）浮动卡、再画插入线，线永远在上面不被卡片盖住
            if (_dragging) DrawGhost(g);
            if (_dragging) DrawInsertLine(g, -_scrollY);
            g.ResetClip();

            using (SolidBrush hb = new SolidBrush(Ui.Page))
                g.FillRectangle(hb, 0, 0, ClientSize.Width, HeaderH);
            int[] hw = ColWidths(CardWidth());
            int hx = Side + 12;
            int hy = 4;
            int hh = HeaderH - 6;
            string[] heads = { "当前", "备注", "备份时间", "类型", "存档写入", "大小", "文件夹" };
            int usableW = ClientSize.Width - ScrollReserve();
            for (int c = 0; c < heads.Length; c++)
            {
                int cw = c == heads.Length - 1 ? Math.Max(20, usableW - Side - 12 - hx) : hw[c];
                DrawCell(g, heads[c], _fHead, Ui.TextSub, new Rectangle(hx, hy, cw, hh));
                hx += hw[c] + 8;
            }
            using (Pen line = new Pen(Color.FromArgb(214, 219, 226)))
                g.DrawLine(line, 0, HeaderH - 1, usableW, HeaderH - 1);
        }

        // 被拖走的卡片原位留虚线占位（口径同模组页：只画虚线框，不填底不写字）
        void DrawPlaceholder(Graphics g, Rectangle r)
        {
            using (GraphicsPath p = Ui.Round(r, 8))
            using (Pen pen = new Pen(Color.FromArgb(198, 203, 210)))
            {
                pen.DashStyle = DashStyle.Dash;
                g.DrawPath(pen, p);
            }
        }

        // 算出插入线的 Y（客户区坐标 + oy）。原位置前后不画线；返回 int.MinValue 表示不画。
        int InsertLineY(int oy)
        {
            int start = FirstDraggableIndex();
            if (_dragFrom >= start && (_dropAt == _dragFrom || _dropAt == _dragFrom + 1)) return int.MinValue;
            if (_dropAt < start || Items.Count <= 1) return int.MinValue;
            if (_dropAt >= Items.Count)
            {
                Rectangle last = CardRectContent(Items.Count - 1);
                return last.Bottom + oy + Gap / 2;
            }
            Rectangle s = CardRectContent(_dropAt);
            return s.Top + oy - Gap / 2;
        }

        // 插入线：细横线 1.5px + 左端实心折角箭头（样式、尺寸、落缝口径同模组页）
        void DrawInsertLine(Graphics g, int oy)
        {
            int y = InsertLineY(oy);
            if (y == int.MinValue) return;
            Rectangle anchor = _dropAt >= Items.Count
                ? CardRectContent(Items.Count - 1)
                : CardRectContent(_dropAt);
            int lx = anchor.X + 8;
            int lw = anchor.Width - 16;
            if (lw < 40) lw = 40;
            Color lineColor = Ui.Accent;

            using (SolidBrush b = new SolidBrush(lineColor))
                g.FillRectangle(b, lx, y - 0.75f, lw, 1.5f);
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
        // 两层分开合成（同模组页）：背景层按 GhostBgAlpha 贴（默认 0.10，几乎全透）并给线让缝；
        // 文字层按 GhostTextAlpha 贴（默认 1.0，保证可读），绝不切线。
        void DrawGhost(Graphics g)
        {
            if (_dragFrom < FirstDraggableIndex() || _dragFrom >= Items.Count) return;
            Rectangle src = CardRectContent(_dragFrom);
            Point cp = PointToClient(Cursor.Position);
            int top = cp.Y - _dragDy;
            Rectangle r = new Rectangle(src.X, top, src.Width, src.Height);
            Snap s = Items[_dragFrom];

            int pad = 10;
            int bw = r.Width + pad * 2;
            int bh = r.Height + pad * 2;
            Rectangle inner = new Rectangle(pad, pad, r.Width, r.Height);

            // ---------- 层1：阴影 + 卡面 + 描边 ----------
            using (Bitmap bgBmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics bg = Graphics.FromImage(bgBmp))
                {
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    bg.Clear(Color.Transparent);

                    for (int k = 3; k >= 1; k--)
                    {
                        Rectangle sh = new Rectangle(inner.X + k / 2, inner.Y + k + 1,
                                                     inner.Width, inner.Height);
                        using (GraphicsPath p = Ui.Round(sh, 10))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(14 + k * 5, 0, 0, 0)))
                            bg.FillPath(b, p);
                    }

                    using (GraphicsPath p = Ui.Round(inner, 8))
                    using (SolidBrush b = new SolidBrush(Color.White))
                        bg.FillPath(b, p);
                    using (GraphicsPath p = Ui.Round(inner, 8))
                    using (Pen pen = new Pen(Color.FromArgb(150, 160, 172), 1.4f))
                        bg.DrawPath(pen, p);
                }
                BlitWithAlpha(g, bgBmp, r, pad, bw, bh, GhostBgAlpha, true);
            }

            // ---------- 层2：文字（GDI+ 画到透明位图，避免 TextRenderer 在 alpha 上刷白底） ----------
            using (Bitmap fgBmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics fg = Graphics.FromImage(fgBmp))
                {
                    fg.SmoothingMode = SmoothingMode.AntiAlias;
                    fg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    fg.Clear(Color.Transparent);
                    DrawCardTextGdi(fg, s, inner);
                }
                BlitWithAlpha(g, fgBmp, r, pad, bw, bh, GhostTextAlpha, false);
            }
        }

        void DrawCardTextGdi(Graphics g, Snap s, Rectangle r)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Near;

                int[] ws = ColWidths(r.Width);
                int x = r.X + 12;
                int y = r.Y + 4;
                int h = r.Height - 8;
                string state = s.IsCurrent ? "✔" : "";
                DrawGhostCell(g, state, _fSub, s.IsLive || s.IsCurrent ? Ui.Accent : Ui.TextSub,
                    new Rectangle(x, y, ws[0], h), sf);
                x += ws[0] + 8;
                string title = s.IsLive ? "游戏里的当前存档" : (string.IsNullOrEmpty(s.Note) ? "无备注" : s.Note);
                DrawGhostCell(g, title, _fTitle, Ui.TextMain, new Rectangle(x, y, ws[1], h), sf);
                x += ws[1] + 8;
                DrawGhostCell(g, s.IsLive ? "—" : s.Time.ToString("yyyy-MM-dd HH:mm"), _fSub, Ui.TextMain,
                    new Rectangle(x, y, ws[2], h), sf);
                x += ws[2] + 8;
                string kindText = s.IsLive ? ("当前·" + SaveStore.ScopeLabel(s.Scope)) : (s.Kind + "·" + SaveStore.ScopeLabel(s.Scope));
                DrawGhostCell(g, kindText, _fSub, Ui.TextMain, new Rectangle(x, y, ws[3], h), sf);
                x += ws[3] + 8;
                DrawGhostCell(g, s.SavedAt.ToString("yyyy-MM-dd HH:mm"), _fSub, Ui.TextMain,
                    new Rectangle(x, y, ws[4], h), sf);
                x += ws[4] + 8;
                DrawGhostCell(g, SaveStore.SizeText(s.Size), _fSub, Ui.TextMain, new Rectangle(x, y, ws[5], h), sf);
                x += ws[5] + 8;
                DrawGhostCell(g, s.Name, _fSub, Ui.TextSub, new Rectangle(x, y, Math.Max(20, r.Right - 12 - x), h), sf);
            }
        }

        void DrawGhostCell(Graphics g, string text, Font font, Color color, Rectangle rect, StringFormat sf)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (SolidBrush b = new SolidBrush(color))
                g.DrawString(text, font, b, new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), sf);
        }

        // 把离屏位图按 alpha 贴到目标 Graphics；cutForLine=true（背景层专用）时在线所在处切一条缝。
        void BlitWithAlpha(Graphics g, Bitmap bmp, Rectangle r, int pad, int bw, int bh,
                           float alpha, bool cutForLine)
        {
            int cutTop = -1, cutH = 0;
            if (cutForLine)
            {
                int lineY = InsertLineY(-_scrollY);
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
    }
}