using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SekiroSaveManager
{
    // Win32 回收站：删到系统回收站 + 从回收站还原（与模组启动器同一套实现，已实测）
    static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }
        public const uint FO_DELETE = 0x0003;
        public const ushort FOF_SILENT = 0x0004;
        public const ushort FOF_NOCONFIRMATION = 0x0010;
        public const ushort FOF_ALLOWUNDO = 0x0040;
        public const ushort FOF_NOERRORUI = 0x0400;
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        // 单实例前置已有窗口用（2026-12-15，与启动器同款）
        public const int SW_RESTORE = 9;
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);

        /// <summary>删到 Windows 系统回收站（可在资源管理器里还原）。</summary>
        public static bool Recycle(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT();
            op.wFunc = FO_DELETE;
            op.pFrom = path + "\0\0";   // 必须双 null 结尾
            op.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI);
            int rc = SHFileOperation(ref op);
            return rc == 0 && !op.fAnyOperationsAborted;
        }

        /// <summary>从系统回收站还原：按原名+原位置匹配，执行"还原"动词。</summary>
        public static bool RestoreFromRecycleBin(string originalPath)
        {
            if (string.IsNullOrEmpty(originalPath)) return false;
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null) return false;
                object shell = Activator.CreateInstance(shellType);
                object bin = shellType.InvokeMember("Namespace",
                    System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { 10 });
                if (bin == null) return false;
                object items = bin.GetType().InvokeMember("Items",
                    System.Reflection.BindingFlags.InvokeMethod, null, bin, null);
                if (items == null) return false;
                int count = (int)items.GetType().InvokeMember("Count",
                    System.Reflection.BindingFlags.GetProperty, null, items, null);
                string want = originalPath.TrimEnd('\\');
                string wantName = System.IO.Path.GetFileName(want);
                string wantDir = System.IO.Path.GetDirectoryName(want);
                for (int i = 0; i < count; i++)
                {
                    object item = items.GetType().InvokeMember("Item",
                        System.Reflection.BindingFlags.InvokeMethod, null, items, new object[] { i });
                    if (item == null) continue;
                    string name = (string)bin.GetType().InvokeMember("GetDetailsOf",
                        System.Reflection.BindingFlags.InvokeMethod, null, bin, new object[] { item, 0 });
                    string loc = (string)bin.GetType().InvokeMember("GetDetailsOf",
                        System.Reflection.BindingFlags.InvokeMethod, null, bin, new object[] { item, 1 });
                    if (name == null) continue;
                    if (!string.Equals(name, wantName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (loc != null && !string.Equals(loc.TrimEnd('\\'), wantDir, StringComparison.OrdinalIgnoreCase)) continue;
                    object verbs = item.GetType().InvokeMember("Verbs",
                        System.Reflection.BindingFlags.InvokeMethod, null, item, null);
                    bool done = false;
                    if (verbs != null)
                    {
                        int vc = (int)verbs.GetType().InvokeMember("Count",
                            System.Reflection.BindingFlags.GetProperty, null, verbs, null);
                        for (int v = 0; v < vc; v++)
                        {
                            object verb = verbs.GetType().InvokeMember("Item",
                                System.Reflection.BindingFlags.InvokeMethod, null, verbs, new object[] { v });
                            if (verb == null) continue;
                            string vn = (string)verb.GetType().InvokeMember("Name",
                                System.Reflection.BindingFlags.GetProperty, null, verb, null);
                            if (vn == null) continue;
                            // 中文系统叫 "还原(&E)"，写死"还原"会静默失败
                            if (vn.IndexOf("还原", StringComparison.Ordinal) < 0 &&
                                vn.IndexOf("Restore", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            verb.GetType().InvokeMember("DoIt",
                                System.Reflection.BindingFlags.InvokeMethod, null, verb, null);
                            done = true;
                            break;
                        }
                    }
                    if (!done)
                        item.GetType().InvokeMember("InvokeVerb",
                            System.Reflection.BindingFlags.InvokeMethod, null, item, new object[] { "&Restore" });
                    for (int w = 0; w < 40; w++)
                    {
                        System.Threading.Thread.Sleep(100);
                        if (System.IO.File.Exists(want) || System.IO.Directory.Exists(want)) return true;
                    }
                    return System.IO.File.Exists(want) || System.IO.Directory.Exists(want);
                }
            }
            catch { }
            return false;
        }
    }

    // .NET Framework 4 / csc v4.0.30319 => 只允许 C# 5 语法（不要插值字符串、?.、表达式体成员）
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // 诊断入口（正常双击不会走到这里）：--flash-test old|new <日志路径>
            // 用途：测"读档询问框第一次出现的首帧位置"，客观判定有没有在屏幕左上角闪一下
            if (args != null && args.Length >= 3 && args[0] == "--flash-test")
            {
                FlashTest.Run(args[1], args[2]);
                return;
            }
            bool createdNew = false;
            using (System.Threading.Mutex mtx = new System.Threading.Mutex(true,
                "Global\\SekiroTool.SaveManager.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    ActivateExisting();   // 2026-12-15：与启动器一致——前置已有窗口，不再弹提示
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }

        // 单实例命中时把已在运行的存档管理器窗口调到最前（与启动器 ActivateExisting 同款）。
        static void ActivateExisting()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("只狼存档管理器"))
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

    // 只在 --flash-test 下使用的最小诊断器：摆一个与主窗同尺寸的宿主窗，弹一次读档询问框，
    // 记录窗口"被创建 / 首次可见 / 首次绘制"三个时点的位置。历史结论写进交接文档。
    static class FlashTest
    {
        public static string LogPath;
        static readonly Stopwatch Clock = new Stopwatch();

        public static void Log(string s)
        {
            if (LogPath == null) return;
            try
            {
                File.AppendAllText(LogPath, Clock.ElapsedMilliseconds.ToString("0.0").PadLeft(7) + " ms  " + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public static void Run(string mode, string logPath)
        {
            LogPath = logPath;
            try { File.Delete(logPath); } catch { }
            Clock.Start();
            Log("mode=" + mode);

            Screen scr = Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;
            Log("screen=" + scr.Bounds.Width + "x" + scr.Bounds.Height + " work=" + wa.Width + "x" + wa.Height);

            var owner = new Form();
            owner.Text = "flash-test-host";
            owner.FormBorderStyle = FormBorderStyle.FixedSingle;
            owner.ClientSize = new Size(880, 497);
            owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(wa.Left + (wa.Width - 896) / 2, wa.Top + (wa.Height - 536) / 2);
            owner.Show();
            Log("host shown bounds=" + owner.Bounds);
            Application.DoEvents();
            System.Threading.Thread.Sleep(450);

            using (var dlg = new RestoreDialog(new DateTime(2026, 12, 8, 14, 44, 0), "诊断", "诊断"))
            {
                if (mode == "new") MainForm.PlaceCentered(dlg, owner);
                Log("before ShowDialog: bounds=" + dlg.Bounds + " start=" + dlg.StartPosition);
                var timer = new System.Windows.Forms.Timer();
                timer.Interval = 700;
                timer.Tick += delegate { timer.Stop(); dlg.Close(); };
                timer.Start();
                dlg.ShowDialog(owner);
                Log("dialog closed");
            }
            owner.Close();
            Log("done");
        }
    }

    class Snap
    {
        public string Dir;
        public string Name;
        public string Note;
        public string Kind;
        public bool Auto;
        public DateTime Time;      // 备份时间（文件夹创建时间）
        public DateTime SavedAt;   // 存档自身写入时间
        public long Size;
        public string Sl2;
        public string Pair;   // sl2+co2 联合指纹，用来判断两份快照是不是同一内容
        public bool IsLive;   // true = 列表顶上那条"游戏里的当前存档"，不是库里的快照
    }

    class MainForm : Form
    {
        const string SAVE_ROOT = @"%APPDATA%\Sekiro";
        const string SAVE_STEM = "S0000";
        const string AUTO_KEEP_KEY = "自动快照上限";   // 界面.ini 里的键名，默认 10 份
        const int AUTO_KEEP_DEFAULT = 10;
        const string AUTO_BACKUP_KEY = "自动备份";     // 界面.ini 里的键名：1 = 启动/退出时自动各存一份，0 = 只显示不备份
        const int AUTO_BACKUP_DEFAULT = 0;
        static readonly string[] SAVE_EXTS = new string[] { ".sl2", ".co2" };

        string _libRoot;
        string _account;
        int _autoKeep = AUTO_KEEP_DEFAULT;   // 自动快照保留份数，可在 界面.ini 改
        bool _autoBackup = AUTO_BACKUP_DEFAULT == 1;   // 启动/退出时是否自动建快照，可在 界面.ini 改
        ListView _list;
        ComboBox _accounts;
        DateTime _lastLoad = DateTime.MinValue;   // 防止切窗口太频繁重复算哈希
        string _lastReadNow;                       // "上次读取"记录（同内容多份时的取舍依据）
        bool _markLiveNow;                         // true = 库里没有和当前存档同内容的快照，✔ 落 live 行
        Label _status;
        Label _info;
        Label _warn;
        TextBox _note;
        Panel _noteHost;
        Label _noteHint;
        Panel _top, _bottom;
        Label _lblAcc, _lblNote;
        Button _btnBackup, _btnRestore, _btnDelete, _btnOpenLib, _btnOpenSave, _btnRefresh, _btnRecycle, _btnOpenSettings;

        // 游戏进程轮询：用来抓"刚退出游戏"这个时刻，退出后自动把这次玩的存档收进库
        Timer _watch;
        bool _sawGame;                       // 之前见到游戏在跑（不然后台随便退个进程也会触发）
        DateTime _exitAt = DateTime.MinValue; // 第一次发现游戏不在的时刻，用来等它把档写完
        int _exitRetry;

        const int DEFAULT_W = 900;
        const int DEFAULT_H = 430;

        public MainForm()
        {
            Text = "只狼存档管理器";
            ClientSize = new Size(DEFAULT_W, DEFAULT_H);
            MinimumSize = new Size(760, 380);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            MigrateStateFiles();
            _libRoot = Path.Combine(Application.StartupPath, "存档库");
            LoadHashCache();
            LoadBounds();

            BuildUi();
            ApplyLayout(ClientSize.Width);
            DetectAccounts();
            LoadSnapshots();
            AutoSnapshot();
            StartGameWatch();
        }

        // ---------- 窗口尺寸记忆 ----------

        // 存档管理器状态目录：%LOCALAPPDATA%\SekiroTool\存档管理\
        static string SettingsDir()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SekiroTool", "存档管理");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        // 把旧版状态文件搬到 %LOCALAPPDATA%\SekiroTool\存档管理\（只搬一次，新位置已有就不动）：
        //   界面.ini：旧版在 exe 同目录（mods\）
        //   hashcache.txt、上次读取.txt：上一版在 SekiroTool\ 顶层
        static void MigrateStateFiles()
        {
            try
            {
                string dir = SettingsDir();
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SekiroTool");
                foreach (string[] pair in new string[][]
                {
                    new string[] { Path.Combine(Application.StartupPath, "界面.ini"), Path.Combine(dir, "界面.ini") },
                    new string[] { Path.Combine(root, "hashcache.txt"), Path.Combine(dir, "hashcache.txt") },
                    new string[] { Path.Combine(root, "上次读取.txt"), Path.Combine(dir, "上次读取.txt") }
                })
                {
                    try
                    {
                        if (!File.Exists(pair[1]) && File.Exists(pair[0])) File.Move(pair[0], pair[1]);
                    }
                    catch { }
                }
            }
            catch { }
        }

        string IniPath() { return Path.Combine(SettingsDir(), "界面.ini"); }

        void LoadBounds()
        {
            try
            {
                string p = IniPath();
                if (!File.Exists(p)) return;
                int w = 0, h = 0, x = int.MinValue, y = int.MinValue;
                foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string t = line.Trim();
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = t.Substring(0, eq).Trim();
                    string raw = t.Substring(eq + 1).Trim();
                    int v;
                    if (!int.TryParse(raw, out v)) continue;
                    if (k == "宽") w = v;
                    else if (k == "高") h = v;
                    else if (k == "左") x = v;
                    else if (k == "上") y = v;
                    else if (k == AUTO_KEEP_KEY) _autoKeep = Math.Max(1, Math.Min(50, v));
                    else if (k == AUTO_BACKUP_KEY) _autoBackup = v != 0;
                }
                if (w < 760 || h < 380) return;
                if (w > 4000 || h > 3000) return;
                ClientSize = new Size(w, h);
                if (x != int.MinValue && y != int.MinValue)
                {
                    Rectangle r = new Rectangle(x, y, w, h);
                    bool visible = false;
                    foreach (Screen s in Screen.AllScreens)
                    {
                        Rectangle inter = Rectangle.Intersect(r, s.WorkingArea);
                        if (inter.Width > 120 && inter.Height > 80) { visible = true; break; }
                    }
                    if (visible) { StartPosition = FormStartPosition.Manual; Location = new Point(x, y); }
                }
            }
            catch { }
        }

        void SaveBounds()
        {
            // 最大化时记还原后的尺寸/位置，否则会把整屏尺寸写进 ini
            Rectangle b;
            if (WindowState == FormWindowState.Normal) b = new Rectangle(Location, ClientSize);
            else b = RestoreBounds;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("; 只狼存档管理器 窗口位置记忆，删掉本文件即恢复默认 900x430");
                sb.AppendLine("; 自动快照上限：自动型快照最多保留几份，超出的移到 备份\\存档库回收_<日期>\\（默认 10）");
                sb.AppendLine("; 自动备份：1 = 打开工具和退出游戏时各自动存一份；0 = 不自动存，只在列表里显示当前存档（默认 0）");
                sb.AppendLine("宽=" + b.Width);
                sb.AppendLine("高=" + b.Height);
                sb.AppendLine("左=" + b.X);
                sb.AppendLine("上=" + b.Y);
                sb.AppendLine(AUTO_KEEP_KEY + "=" + _autoKeep);
                sb.AppendLine(AUTO_BACKUP_KEY + "=" + (_autoBackup ? 1 : 0));
                File.WriteAllText(IniPath(), sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveBounds();
            base.OnFormClosing(e);
            SaveHashCache();
        }

        void BuildUi()
        {
            _top = new Panel();
            _top.Dock = DockStyle.Top;
            _top.Height = 84;
            _top.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(214, 217, 223)))
                    e.Graphics.DrawLine(pen, 0, _top.Height - 1, _top.Width, _top.Height - 1);
            };
            Controls.Add(_top);

            _lblAcc = new Label();
            _lblAcc.Text = "存档账户";
            _lblAcc.AutoSize = true;
            _lblAcc.Location = new Point(12, 14);
            _top.Controls.Add(_lblAcc);

            _accounts = new ComboBox();
            _accounts.DropDownStyle = ComboBoxStyle.DropDownList;
            _accounts.Location = new Point(76, 10);
            _accounts.Width = 210;
            _accounts.SelectedIndexChanged += delegate { OnAccountChanged(); };
            _top.Controls.Add(_accounts);

            _info = new Label();
            _info.AutoSize = false;
            _info.Location = new Point(300, 10);
            _info.Size = new Size(300, 17);
            _info.ForeColor = Color.FromArgb(90, 90, 90);
            _top.Controls.Add(_info);

            _warn = new Label();
            _warn.AutoSize = false;
            _warn.Location = new Point(300, 28);
            _warn.Size = new Size(300, 16);
            _warn.ForeColor = Color.FromArgb(110, 110, 110);
            _top.Controls.Add(_warn);

            _lblNote = new Label();
            _lblNote.Text = "备份备注";
            _lblNote.AutoSize = true;
            _lblNote.Location = new Point(12, 53);
            _top.Controls.Add(_lblNote);

            // 备注框：白底外框 + 无边框文本 + 灰字占位，整体高度与右侧按钮一致
            _noteHost = new Panel();
            _noteHost.BackColor = Color.White;
            _noteHost.BorderStyle = BorderStyle.FixedSingle;
            _noteHost.Location = new Point(76, 48);
            _noteHost.Size = new Size(300, 28);
            _top.Controls.Add(_noteHost);

            _note = new TextBox();
            _note.BorderStyle = BorderStyle.None;
            _note.Location = new Point(5, 3);
            _note.Width = 288;
            _note.TextChanged += delegate { UpdateNoteHint(); };
            _note.Enter += delegate { UpdateNoteHint(); };
            _note.Leave += delegate { UpdateNoteHint(); };
            _noteHost.Controls.Add(_note);

            _noteHint = new Label();
            _noteHint.Text = "给这次备份起个名，可留空";
            _noteHint.ForeColor = Color.FromArgb(158, 161, 168);
            _noteHint.BackColor = Color.White;
            _noteHint.AutoSize = true;
            _noteHint.Location = new Point(6, 6);
            _noteHint.Cursor = Cursors.IBeam;
            _noteHint.Click += delegate { _note.Focus(); };
            _noteHost.Controls.Add(_noteHint);
            _noteHint.BringToFront();

            _btnBackup = MakeButton("备份当前存档", 0, 48, 110);
            _btnBackup.Click += delegate { BackupNow(); };
            _top.Controls.Add(_btnBackup);

            _btnRestore = MakeButton("读取选中", 0, 48, 90);
            _btnRestore.Click += delegate { RestoreSelected(); };
            _top.Controls.Add(_btnRestore);

            _btnDelete = MakeButton("移入回收", 0, 48, 88);
            _btnDelete.Click += delegate { DeleteSelected(); };
            _top.Controls.Add(_btnDelete);

            _list = new ListView();
            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.MultiSelect = false;
            _list.HideSelection = false;
            _list.GridLines = false;
            _list.Columns.Add("当前", 42);
            _list.Columns.Add("备份时间", 120);
            _list.Columns.Add("备注", 118);
            _list.Columns.Add("类型", 44);
            _list.Columns.Add("存档写入", 120);
            _list.Columns.Add("大小", 60);
            _list.Columns.Add("文件夹", 240);
            _list.Columns[0].TextAlign = HorizontalAlignment.Center;
            _list.DoubleClick += delegate { RestoreSelected(); };
            _list.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right)
                {
                    ListViewItem hit = _list.GetItemAt(e.X, e.Y);
                    if (hit != null) hit.Selected = true;
                    else _list.SelectedItems.Clear();   // 空白处右键：只留全局项（还原）可用
                }
            };
            _list.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F2) { EditNote(); e.Handled = true; }
                else if (e.KeyCode == Keys.Delete) { DeleteSelected(); e.Handled = true; }
            };
            BuildContextMenu();
            Controls.Add(_list);

            _bottom = new Panel();
            _bottom.Dock = DockStyle.Bottom;
            _bottom.Height = 76;
            Controls.Add(_bottom);

            _btnRefresh = MakeButton("刷新", 12, 8, 76);
            _btnRefresh.Click += delegate { LoadSnapshots(); };
            _bottom.Controls.Add(_btnRefresh);

            _btnOpenLib = MakeButton("打开存档库", 94, 8, 100);
            _btnOpenLib.Click += delegate { OpenFolder(_libRoot); };
            _bottom.Controls.Add(_btnOpenLib);

            _btnOpenSave = MakeButton("打开游戏存档目录", 200, 8, 140);
            _btnOpenSave.Click += delegate { if (_account != null) OpenFolder(_account); };
            _bottom.Controls.Add(_btnOpenSave);

            _btnRecycle = MakeButton("回收站", 346, 8, 76);
            _btnRecycle.Click += delegate { RestoreFromRecycleBinDialog(); };
            _bottom.Controls.Add(_btnRecycle);

            _btnOpenSettings = MakeButton("打开设置目录", 428, 8, 100);
            _btnOpenSettings.Click += delegate { OpenFolder(SettingsDir()); };
            _bottom.Controls.Add(_btnOpenSettings);

            _status = new Label();
            _status.AutoSize = false;
            _status.Location = new Point(536, 10);
            _status.ForeColor = Color.FromArgb(60, 60, 60);
            _bottom.Controls.Add(_status);

            _list.BringToFront();
            Resize += delegate { ApplyLayout(ClientSize.Width); };
            // 从游戏切回来就重新比对一次：✔ 和"未备份"提示不会停在旧状态
            Activated += delegate
            {
                if (_list == null) return;
                if ((DateTime.Now - _lastLoad).TotalSeconds < 2) return;
                LoadSnapshots();
            };
        }

        void BuildContextMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Font = new Font("Microsoft YaHei UI", 9f);

            var miRead = new ToolStripMenuItem("读取这份存档");
            miRead.Click += delegate { RestoreSelected(); };
            menu.Items.Add(miRead);

            var miNote = new ToolStripMenuItem("改备注…（F2）");
            miNote.Click += delegate { EditNote(); };
            menu.Items.Add(miNote);
            menu.Items.Add(new ToolStripSeparator());

            var miOpen = new ToolStripMenuItem("打开这快照的文件夹");
            miOpen.Click += delegate
            {
                Snap s = Selected();
                if (s != null) OpenFolder(s.Dir);
            };
            menu.Items.Add(miOpen);

            var miDel = new ToolStripMenuItem("移入回收");
            miDel.Click += delegate { DeleteSelected(); };
            menu.Items.Add(miDel);

            menu.Items.Add(new ToolStripSeparator());
            var miRevert = new ToolStripMenuItem("从回收站还原…");
            miRevert.Click += delegate { RestoreFromRecycleBinDialog(); };
            menu.Items.Add(miRevert);

            menu.Opening += delegate
            {
                bool has = _list.SelectedItems.Count > 0;
                Snap sel = Selected();
                bool live = sel != null && sel.IsLive;
                miRead.Enabled = has && !live;
                miNote.Enabled = has && !live;
                miOpen.Enabled = has;
                miDel.Enabled = has && !live;
                miRevert.Enabled = true;   // 全局项：空白处右键也能还原
            };
            _list.ContextMenuStrip = menu;
        }

        void ApplyLayout(int w)
        {
            if (w < 400) w = 400;
            const int gap = 6, rightPad = 12;
            const int bwRead = 90, bwDel = 88, bwBackup = 110;
            int bw = bwBackup + gap + bwRead + gap + bwDel;
            int x = w - rightPad - bw;
            if (x < 280) x = 280;
            _btnBackup.Location = new Point(x, 48);
            _btnRestore.Location = new Point(x + bwBackup + gap, 48);
            _btnDelete.Location = new Point(x + bwBackup + gap + bwRead + gap, 48);

            int noteW = x - 76 - 12;
            if (noteW < 160) noteW = 160;
            _noteHost.Width = noteW;
            _note.Width = noteW - 12;

            int infoLeft = 300;
            int infoW = w - infoLeft - 14;
            if (infoW < 160) infoW = 160;
            _info.Location = new Point(infoLeft, 10);
            _info.Size = new Size(infoW, 17);
            _warn.Location = new Point(infoLeft, 28);
            _warn.Size = new Size(infoW, 16);

            _status.Location = new Point(536, 10);
            _status.Size = new Size(Math.Max(120, w - 548), 56);

            int fixedW = 42 + 120 + 118 + 44 + 120 + 60;
            int lastW = w - fixedW - 26;
            if (lastW < 200) lastW = 200;
            _list.Columns[6].Width = lastW;
        }

        // 在显示之前就把位置算好：StartPosition.CenterParent 是"先按默认位置创建窗口、再挪过去"，
        // 首帧会停在屏幕左上角（(0,0) 附近）闪一下。改成 Manual + 预先给 Location，窗口一出生就在正确位置。
        public static void PlaceCentered(Form dlg, Form owner)
        {
            Rectangle area = (owner != null && owner.Visible) ? owner.Bounds : Screen.PrimaryScreen.WorkingArea;
            Rectangle wa = Screen.FromRectangle(area).WorkingArea;
            int w = dlg.Width, h = dlg.Height;
            int x = area.Left + (area.Width - w) / 2;
            int y = area.Top + (area.Height - h) / 2;
            if (x + w > wa.Right) x = wa.Right - w;
            if (y + h > wa.Bottom) y = wa.Bottom - h;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            dlg.StartPosition = FormStartPosition.Manual;
            dlg.Location = new Point(x, y);
        }

        Button MakeButton(string text, int x, int y, int w)
        {
            var b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 28);
            b.UseVisualStyleBackColor = true;
            return b;
        }

        // 备注没内容且没在输入时，显示灰字占位
        void UpdateNoteHint()
        {
            if (_noteHint == null || _note == null) return;
            _noteHint.Visible = _note.Text.Length == 0 && !_note.Focused;
        }

        void Say(string msg)
        {
            _status.Text = msg + "\r\n" + DateTime.Now.ToString("HH:mm:ss");
        }

        void OpenFolder(string path)
        {
            if (path == null) return;
            if (!Directory.Exists(path)) { Say("目录不存在：" + path); return; }
            Process.Start("explorer.exe", "\"" + path + "\"");
        }

        // ---------- 账户 ----------

        void DetectAccounts()
        {
            _accounts.Items.Clear();
            string root = Environment.ExpandEnvironmentVariables(SAVE_ROOT);
            if (!Directory.Exists(root)) { Say("找不到 Sekiro 存档根目录：" + root); return; }
            string[] dirs = Directory.GetDirectories(root);
            foreach (string d in dirs)
            {
                if (File.Exists(Path.Combine(d, SAVE_STEM + ".sl2")))
                {
                    _accounts.Items.Add(new AccountItem(Path.GetFileName(d), d));
                }
            }
            if (_accounts.Items.Count == 0) { Say("没有找到 " + SAVE_STEM + ".sl2 存档"); return; }
            _accounts.SelectedIndex = 0;
        }

        void OnAccountChanged()
        {
            AccountItem it = _accounts.SelectedItem as AccountItem;
            _account = it == null ? null : it.Dir;
            LoadSnapshots();
        }

        class AccountItem
        {
            readonly string _label;
            public readonly string Dir;
            public AccountItem(string label, string dir) { _label = label; Dir = dir; }
            public override string ToString() { return _label; }
        }

        // ---------- 存档库 ----------

        string SnapshotDirFor()
        {
            string acc = _account == null ? "_未知账户" : Path.GetFileName(_account.TrimEnd('\\'));
            return Path.Combine(_libRoot, acc);
        }

        string CurrentSl2()
        {
            return _account == null ? null : Path.Combine(_account, SAVE_STEM + ".sl2");
        }

        bool GameRunning()
        {
            Process[] ps = Process.GetProcessesByName("sekiro");
            return ps.Length > 0;
        }

        void LoadSnapshots()
        {
            // 快照 = sl2(主线) + co2(联机)，两个都得对上才算"当前存档"
            // ✔：全列表只有一个，标"游戏当前存档和库里哪一份内容一样"。
            // 判定只认内容（sl2+co2 逐字节相同），不再依赖"上次读取"记录：
            // 那样才在"工具没跟着游戏一起跑"的时候也能认出当前存档来自哪份快照。
            _lastReadNow = LoadLastRead();
            // 先不急着定 ✔ 落谁身上：等下面扫完快照，按内容匹配的结果再定
            _markLiveNow = false;
            string curSl2 = CurrentSl2();
            string curDir = _account;
            string liveSl2 = curSl2;
            string liveCo2 = curDir == null ? null : Path.Combine(curDir, SAVE_STEM + ".co2");
            string hSl2 = HashOf(liveSl2);
            string hCo2 = HashOf(liveCo2);
            bool anyMatch = false, sl2Any = false, co2Any = false;
            ListViewItem curItem = null;
            string prevSel = null;
            Snap ps = Selected();
            if (ps != null && !ps.IsLive) prevSel = ps.Dir;

            _list.BeginUpdate();
            _list.Items.Clear();
            string root = SnapshotDirFor();

            // 第一行永远是"游戏里的当前存档"，不是库里的快照：只用来一眼认出现在的进度，
            // 不能读、不能删、不能改备注（那几处都会检查 Snap.IsLive）
            ListViewItem liveItem = null;
            if (liveSl2 != null && File.Exists(liveSl2))
            {
                var lv = new ListViewItem("");   // 勾稍后按内容匹配结果决定
                lv.SubItems.Add("—");
                lv.SubItems.Add("游戏里的当前存档");
                lv.SubItems.Add("当前");
                lv.SubItems.Add(LatestWrite(curDir).ToString("yyyy-MM-dd HH:mm"));
                lv.SubItems.Add(SizeText(new FileInfo(liveSl2).Length
                    + (liveCo2 != null && File.Exists(liveCo2) ? new FileInfo(liveCo2).Length : 0)));
                lv.SubItems.Add(Path.GetFileName(curDir));
                Snap live = new Snap();
                live.Dir = curDir;
                live.Name = Path.GetFileName(curDir);
                live.Note = "游戏里的当前存档";
                live.Kind = "当前";
                live.Auto = false;
                live.IsLive = true;
                live.Sl2 = liveSl2;
                live.SavedAt = LatestWrite(curDir);
                live.Time = live.SavedAt;
                lv.Tag = live;
                lv.BackColor = Color.FromArgb(226, 240, 252);
                lv.Font = new Font(Font, FontStyle.Bold);
                _list.Items.Add(lv);
                liveItem = lv;
            }

            long total = 0;
            int n = 0;
            int dupCount = 0;
            Dictionary<string, bool> seenPair = new Dictionary<string, bool>();
            if (Directory.Exists(root))
            {
                string[] dirs = Directory.GetDirectories(root);
                List<Snap> snaps = new List<Snap>();
                foreach (string d in dirs)
                {
                    string name = Path.GetFileName(d);
                    string sl2 = Path.Combine(d, SAVE_STEM + ".sl2");
                    if (!File.Exists(sl2)) continue;
                    Snap s = new Snap();
                    s.Dir = d;
                    s.Name = name;
                    s.Sl2 = sl2;
                    s.Size = new FileInfo(sl2).Length + SizeOfOthers(d);
                    s.SavedAt = LatestWrite(d);
                    s.Time = Directory.GetCreationTime(d);
                    s.Kind = KindOf(name);
                    s.Auto = s.Kind == "自动";
                    s.Note = ExtractNote(name);
                    string snapCo2 = Path.Combine(d, SAVE_STEM + ".co2");
                    s.Pair = PairOf(sl2, snapCo2);
                    snaps.Add(s);
                    // 内容相同的快照按硬链接存放，实际只占一份；统计时不能重复算
                    if (s.Pair != null && seenPair.ContainsKey(s.Pair)) dupCount++;
                    else
                    {
                        if (s.Pair != null) seenPair[s.Pair] = true;
                        total += s.Size;
                    }
                    n++;
                }
                snaps.Sort(delegate (Snap a, Snap b) { return b.Time.CompareTo(a.Time); });

                // 定唯一 ✔ 目标：只认内容，不看"上次读取"记录。
                // 这样工具没和游戏一起跑（没看到退出、没走过读档流程）时也不会出现"勾停在旧快照"的僵局。
                //
                // 判定必须 sl2 + co2 成对都对上（严格）：
                // 实测这两份快照的 sl2 内容完全相同（只差 co2），只比 sl2 的话两份都"命中"，
                // 勾会随机落到最新那份，明明当前进度不是它。
                // co2 才是每次游戏会话都会重写的那个文件：玩完退出后 co2 变了 → 整对匹配不上
                // → 勾落回 live 行，正确表达"现在这份进度库里还没有"。读取快照后 co2 被整份复制
                // 回来，整对能对上 → 勾落在那份快照上。
                Snap curSnap = null;
                Snap curLoose = null;
                foreach (Snap s0 in snaps)
                {
                    string c0 = Path.Combine(s0.Dir, SAVE_STEM + ".co2");
                    if (!SameFile(s0.Sl2, liveSl2, hSl2)) continue;
                    if (!SameFile(c0, liveCo2, hCo2)) continue;
                    if (curLoose == null) curLoose = s0;   // snaps 已按时间倒序，第一个就是最新的
                    if (_lastReadNow != null &&
                        string.Equals(s0.Name, _lastReadNow, StringComparison.OrdinalIgnoreCase))
                    {
                        curSnap = s0;
                        break;
                    }
                }
                if (curSnap == null) curSnap = curLoose;

                foreach (Snap s in snaps)
                {
                    bool sl2Ok = SameFile(s.Sl2, liveSl2, hSl2);
                    bool co2Ok = SameFile(Path.Combine(s.Dir, SAVE_STEM + ".co2"), liveCo2, hCo2);
                    if (sl2Ok) sl2Any = true;
                    if (co2Ok) co2Any = true;
                    bool isCur = ReferenceEquals(s, curSnap);

                    var li = new ListViewItem(isCur ? "✔" : "");
                    li.SubItems.Add(s.Time.ToString("yyyy-MM-dd HH:mm:ss"));
                    li.SubItems.Add(s.Note);
                    li.SubItems.Add(s.Kind);
                    li.SubItems.Add(s.SavedAt.ToString("yyyy-MM-dd HH:mm"));
                    li.SubItems.Add(SizeText(s.Size));
                    li.SubItems.Add(s.Name);
                    li.Tag = s;
                    if (isCur)
                    {
                        li.BackColor = Color.FromArgb(226, 243, 226);
                        li.Font = new Font(Font, FontStyle.Bold);
                        anyMatch = true;
                        if (curItem == null) curItem = li;
                    }
                    else if (s.Auto) li.ForeColor = Color.FromArgb(110, 110, 110);
                    _list.Items.Add(li);
                }
            }
            _list.EndUpdate();

            // 库里没有和当前存档同内容的快照：勾落在顶上那条 live 行，表示"现在这份还没入库"。
            // 全列表始终只有一个 ✔，靠的就是这里和上面 isCur 互斥。
            _markLiveNow = !anyMatch;
            if (liveItem != null && _markLiveNow) liveItem.Text = "✔";

            // 还原刷新前的选中项，别每次自动刷新都把用户的选择抢走
            ListViewItem pick = null;
            if (prevSel != null)
            {
                foreach (ListViewItem li in _list.Items)
                {
                    Snap s = li.Tag as Snap;
                    if (s != null && s.Dir == prevSel) { pick = li; break; }
                }
            }
            if (pick == null) pick = curItem;
            if (pick == null)
            {
                foreach (ListViewItem li in _list.Items)
                {
                    Snap s = li.Tag as Snap;
                    if (s != null && !s.IsLive) { pick = li; break; }   // 别静默落到只读 live 行
                }
            }
            if (pick == null) pick = liveItem;
            if (pick != null) { pick.Selected = true; pick.EnsureVisible(); }

            _info.Text = "当前存档　主线 " + LiveText(liveSl2) + "　｜　联机 " + LiveText(liveCo2);

            // 第二行平时只说人话的统计；出问题才变红字
            string stat = "快照 " + n + " 份" + (n > 0 ? " · 实占 " + SizeText(total) : "");
            if (dupCount > 0) stat += "（" + dupCount + " 份与其它快照同内容）";
            if (hSl2 == null && hCo2 == null)
            {
                _warn.ForeColor = Color.FromArgb(180, 40, 40);
                // 分清两件事：根本没装游戏（存档目录都不存在），和装了但读不了（游戏占用/权限）
                string rootDir = Environment.ExpandEnvironmentVariables(SAVE_ROOT);
                if (!Directory.Exists(rootDir))
                    _warn.Text = "⚠ 还没找到游戏存档（这台机器没装只狼，或还没进过游戏）· " + stat;
                else if (_account == null)
                    _warn.Text = "⚠ 这个存档目录里没有 " + SAVE_STEM + ".sl2（还没在游戏里存过档？）· " + stat;
                else
                    _warn.Text = "⚠ 读不到当前存档（游戏可能正占用着）· " + stat;
            }
            else if (anyMatch)
            {
                _warn.ForeColor = Color.FromArgb(110, 110, 110);
                _warn.Text = stat;
            }
            else if (!_autoBackup)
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
            if (GameRunning()) _warn.Text += "　⚠ 游戏运行中";
            _lastLoad = DateTime.Now;
        }

        static string LiveText(string path)
        {
            if (path == null || !File.Exists(path)) return "无";
            try { return new FileInfo(path).LastWriteTime.ToString("MM-dd HH:mm"); }
            catch { return "?"; }
        }

        // 存在性 + 大小 + 哈希三重一致才算同一个文件；哈希传 null 表示读不到，直接判不一致
        static bool SameFile(string a, string b, string hashOfB)
        {
            if (hashOfB == null) return false;
            bool ea = File.Exists(a), eb = File.Exists(b);
            if (!ea || !eb) return ea == eb;          // 两边都没有 co2 也算一致
            long la = 0, lb = 0;
            try { la = new FileInfo(a).Length; lb = new FileInfo(b).Length; } catch { return false; }
            if (la != lb) return false;
            return HashOf(a) == hashOfB;
        }

        // 快照里 sl2 与 co2 谁更新就显示谁：只显示 sl2 会让"联机档刚存过"看起来没动
        static DateTime LatestWrite(string dir)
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

        static long SizeOfOthers(string dir)
        {
            long sum = 0;
            foreach (string f in Directory.GetFiles(dir))
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                if (n == SAVE_STEM.ToLowerInvariant() + ".sl2") continue;
                try { sum += new FileInfo(f).Length; } catch { }
            }
            return sum;
        }

        static string KindOf(string folderName)
        {
            // 2026-12-07_1126_自动_启动
            string[] p = folderName.Split('_');
            if (p.Length >= 3) return p[2];
            return "手动";
        }

        static string ExtractNote(string folderName)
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

        static string SizeText(long b)
        {
            if (b >= 1024 * 1024) return (b / 1024.0 / 1024.0).ToString("0.0") + " MB";
            if (b >= 1024) return (b / 1024).ToString("0") + " KB";
            return b + " B";
        }

        static string SafeName(string s)
        {
            if (s == null) return "";
            char[] bad = new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|', '\r', '\n', '\t' };
            foreach (char c in bad) s = s.Replace(c, ' ');
            s = s.Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (s.Length > 40) s = s.Substring(0, 40);
            return s.Replace(' ', '_');
        }

        // ---------- 备份 ----------

        Snap BackupCurrent(string kind, string note, bool silent)
        {
            string cur = CurrentSl2();
            if (cur == null || !File.Exists(cur)) { if (!silent) Say("没有当前存档可备份"); return null; }

            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
            string folder = stamp + "_" + kind + "_" + (note.Length == 0 ? "无备注" : SafeName(note));
            string dir = Path.Combine(SnapshotDirFor(), folder);
            int dup = 2;
            string baseDir = dir;
            while (Directory.Exists(dir)) { dir = baseDir + "(" + dup + ")"; dup++; }

            try
            {
                Directory.CreateDirectory(dir);
                string src = Path.GetDirectoryName(cur);
                int linked = 0;
                foreach (string ext in SAVE_EXTS)
                {
                    string f = Path.Combine(src, SAVE_STEM + ext);
                    if (!File.Exists(f)) continue;
                    string dst = Path.Combine(dir, Path.GetFileName(f));
                    // 存档库里已有逐字节相同的文件 → 建硬链接，不吃第二份空间
                    string same = FindSameContentFile(f);
                    if (same != null && MakeHardLink(dst, same)) { linked++; }
                    else File.Copy(f, dst, true);
                }
                if (!File.Exists(Path.Combine(dir, SAVE_STEM + ".sl2")))
                {
                    Directory.Delete(dir, true);
                    if (!silent) Say("当前存档读不到，已取消");
                    return null;
                }
                Snap s = new Snap();
                s.Dir = dir;
                s.Name = Path.GetFileName(dir);
                s.Sl2 = Path.Combine(dir, SAVE_STEM + ".sl2");
                s.Size = new FileInfo(s.Sl2).Length + SizeOfOthers(dir);
                s.SavedAt = LatestWrite(dir);
                s.Time = DateTime.Now;
                s.Kind = kind;
                s.Auto = kind == "自动";
                s.Note = note;
                if (!silent)
                {
                    Say("已备份到 存档库\\" + Path.GetFileName(SnapshotDirFor()) + "\\" + s.Name
                        + (linked > 0 ? "（内容重复，已用硬链接，不占新空间）" : ""));
                    LoadSnapshots();
                }
                return s;
            }
            catch (Exception ex)
            {
                Say("备份失败：" + ex.Message);
                return null;
            }
        }

        void BackupNow()
        {
            string note = _note.Text.Trim();
            Snap s = BackupCurrent("手动", note, false);
            if (s != null) _note.Text = "";
        }

        // sl2 + co2 的联合指纹：只比 sl2 会漏掉"联机档变了但主线没动"的情况
        static string PairOf(string sl2, string co2)
        {
            string a = HashOf(sl2);
            if (a == null) return null;
            string b = HashOf(co2);
            return a + "|" + (b == null ? "-" : b);
        }

        static string PairHash(string dir)
        {
            return PairOf(Path.Combine(dir, SAVE_STEM + ".sl2"), Path.Combine(dir, SAVE_STEM + ".co2"));
        }

        // 存档库里有没有内容和 dirOfLive 完全相同的快照（用于自动备份去重）
        string FindSamePairSnapshot(string pair)
        {
            string root = SnapshotDirFor();
            if (pair == null || !Directory.Exists(root)) return null;
            foreach (string d in Directory.GetDirectories(root))
            {
                if (File.Exists(Path.Combine(d, SAVE_STEM + ".sl2")) && PairHash(d) == pair) return d;
            }
            return null;
        }

        // 在所有快照里找一个和 file 逐字节相同的文件，返回它的路径（找不到返回 null）
        string FindSameContentFile(string file)
        {
            string root = SnapshotDirFor();
            if (!Directory.Exists(root)) return null;
            string name = Path.GetFileName(file);
            long len = 0;
            try { len = new FileInfo(file).Length; } catch { return null; }
            string h = HashOf(file);
            if (h == null) return null;
            foreach (string d in Directory.GetDirectories(root))
            {
                string cand = Path.Combine(d, name);
                if (!File.Exists(cand)) continue;
                try { if (new FileInfo(cand).Length != len) continue; } catch { continue; }
                if (HashOf(cand) == h) return cand;
            }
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

        void AutoSnapshot()
        {
            if (!_autoBackup) return;   // 关掉自动备份：只在列表里显示当前存档，不落盘
            string cur = CurrentSl2();
            if (cur == null || !File.Exists(cur)) return;
            string dir0 = Path.GetDirectoryName(cur);
            string hash = PairHash(dir0);
            if (hash == null) return;

            // 只要存档库里已有同样内容的快照就不新建，不必是最新那份
            string same = FindSamePairSnapshot(hash);
            if (same != null)
            {
                Say("存档内容和「" + Path.GetFileName(same) + "」一样，未新建自动快照");
                return;
            }
            BackupCurrent("自动", "启动", true);
            RotateAuto();
            LoadSnapshots();
            Say("检测到存档有变化，已自动存一份");
        }

        // 自动型快照超过上限时，较旧的移到 备份\存档库回收_<日期>\；
        // 没有 备份\ 目录就退回库内 _已删除（那里仍占空间，至少能在库里找到）
        string RotateOutRoot()
        {
            try
            {
                DirectoryInfo parent = Directory.GetParent(Application.StartupPath);
                if (parent != null)
                {
                    string bak = Path.Combine(parent.FullName, "备份");
                    if (Directory.Exists(bak))
                    {
                        string day = Path.Combine(bak, "存档库回收_" + DateTime.Now.ToString("yyyyMMdd"));
                        Directory.CreateDirectory(day);
                        return day;
                    }
                }
            }
            catch { }
            return null;
        }

        void RotateAuto()
        {
            string root = SnapshotDirFor();
            if (!Directory.Exists(root)) return;
            List<string> autos = new List<string>();
            foreach (string d in Directory.GetDirectories(root))
            {
                string n = Path.GetFileName(d);
                if (KindOf(n) == "自动") autos.Add(d);
            }
            autos.Sort();
            int over = autos.Count - _autoKeep;
            if (over <= 0) return;
            string day = RotateOutRoot();
            for (int i = 0; i < over && i < autos.Count; i++)
            {
                if (day == null) { MoveToTrash(autos[i]); continue; }
                string target = Path.Combine(day, Path.GetFileName(autos[i]));
                if (Directory.Exists(target)) target = target + "_" + DateTime.Now.ToString("HHmmss");
                try { Directory.Move(autos[i], target); }
                catch { MoveToTrash(autos[i]); }
            }
        }

        // ---------- 退出游戏就自动收档 ----------
        // 场景：管理器开着 → 进游戏改档 → 退出游戏 → 列表里直接出现"这次玩出来的那份"，
        // 并且因为内容和当前存档一致，会带 ✔ 被选中；不用再手点"备份当前存档"。
        // 内容没变（和历史某份快照逐字节相同）就不新建，只刷新状态。

        void StartGameWatch()
        {
            _watch = new Timer();
            _watch.Interval = 2000;
            _watch.Tick += delegate { WatchGame(); };
            _watch.Start();
        }

        void WatchGame()
        {
            bool running = GameRunning();
            if (running)
            {
                if (!_sawGame)
                {
                    _sawGame = true;
                    LoadSnapshots();          // 让"⚠ 游戏运行中"当场出现，不用等切窗口
                }
                _exitAt = DateTime.MinValue;
                _exitRetry = 0;
                return;
            }
            if (!_sawGame) return;            // 本来就没见它跑过，不管

            // 刚退：先等两秒，给游戏和 Steam 把文件写完的时间，别读到写了一半的档
            if (_exitAt == DateTime.MinValue) { _exitAt = DateTime.Now; return; }
            if ((DateTime.Now - _exitAt).TotalSeconds < 2) return;

            CollectAfterExit();
        }

        void CollectAfterExit()
        {
            string cur = CurrentSl2();
            string pair = (cur == null || !File.Exists(cur)) ? null : PairHash(Path.GetDirectoryName(cur));
            if (pair == null)
            {
                // 文件还被占着 / 还没落盘 / 读不出哈希：再等几轮；实在不行就放弃，下次启动 AutoSnapshot 会补
                if (_exitRetry++ < 3) { _exitAt = DateTime.Now; return; }
                EndGameWatch();
                LoadSnapshots();
                return;
            }
            EndGameWatch();

            if (!_autoBackup)
            {
                // 关掉自动备份：退出后只刷新列表，让"当前存档"那行显示最新状态
                SaveLastRead("(游戏当前存档)");
                LoadSnapshots();
                Say("刚退出游戏：当前存档已刷新（自动备份已关闭，未新建快照）");
                return;
            }

            string same = FindSamePairSnapshot(pair);
            if (same != null)
            {
                SaveLastRead("(游戏当前存档)");
                LoadSnapshots();
                Say("刚退出游戏：存档和「" + Path.GetFileName(same) + "」一样，没新建快照");
                return;
            }

            Snap s = BackupCurrent("自动", "退出", true);
            if (s == null) { LoadSnapshots(); return; }
            RotateAuto();
            SaveLastRead("(游戏当前存档)");
            LoadSnapshots();
            SelectDir(s.Dir);
            Say("刚退出游戏，已自动把这次的存档收进存档库");
        }

        void EndGameWatch()
        {
            _sawGame = false;
            _exitAt = DateTime.MinValue;
            _exitRetry = 0;
        }

        void SelectDir(string dir)
        {
            foreach (ListViewItem li in _list.Items)
            {
                Snap s = li.Tag as Snap;
                if (s != null && s.Dir == dir) { li.Selected = true; li.EnsureVisible(); break; }
            }
        }

        // ---------- 哈希（带缓存）----------
        // 存档文件一份 22 MB 左右，整库十几份，全量 SHA256 一次要 0.5 秒；
        // 但同一个文件只要「大小 + 写入时间」没变，内容就不会变，直接复用上次的哈希。

        static readonly Dictionary<string, string> _hashCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static bool _hashDirty;

        static string HashCachePath()
        {
            return Path.Combine(SettingsDir(), "hashcache.txt");
        }

        static void LoadHashCache()
        {
            try
            {
                string p = HashCachePath();
                if (!File.Exists(p)) return;
                foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length != 4) continue;
                    if (f[2].Length != 64) continue;
                    _hashCache[f[0] + "|" + f[1] + "|" + f[3]] = f[2];
                }
            }
            catch { }
        }

        static void SaveHashCache()
        {
            if (!_hashDirty) return;
            try
            {
                var sb = new StringBuilder();
                // key = 写入时间Ticks|大小|路径
                foreach (KeyValuePair<string, string> kv in _hashCache)
                {
                    int p1 = kv.Key.IndexOf('|');
                    if (p1 < 0) continue;
                    int p2 = kv.Key.IndexOf('|', p1 + 1);
                    if (p2 < 0) continue;
                    sb.Append(kv.Key.Substring(0, p1)).Append('\t');
                    sb.Append(kv.Key.Substring(p1 + 1, p2 - p1 - 1)).Append('\t');
                    sb.Append(kv.Value).Append('\t');
                    sb.Append(kv.Key.Substring(p2 + 1)).Append('\n');
                }
                File.WriteAllText(HashCachePath(), sb.ToString(), Encoding.UTF8);
                _hashDirty = false;
            }
            catch { }
        }

        static string HashOf(string path)
        {
            if (path == null) return null;
            long len, ticks;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return null;
                len = fi.Length;
                ticks = fi.LastWriteTimeUtc.Ticks;
            }
            catch { return null; }

            string key = ticks + "|" + len + "|" + path;
            string h;
            if (_hashCache.TryGetValue(key, out h)) return h;

            h = HashFile(path);
            if (h != null)
            {
                if (_hashCache.Count > 4000) _hashCache.Clear();   // 防止无限长
                _hashCache[key] = h;
                _hashDirty = true;
            }
            return h;
        }

        static string HashFile(string path)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16))
                {
                    byte[] h = sha.ComputeHash(fs);
                    var sb = new StringBuilder(64);
                    foreach (byte b in h) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return null; }
        }

        // ---------- 恢复 / 删除 ----------

        Snap Selected()
        {
            if (_list.SelectedItems.Count == 0) return null;
            return _list.SelectedItems[0].Tag as Snap;
        }

        // 选中项是可操作的"库里的快照"吗？顶上那条"当前存档"不是，不能读/删/改备注
        Snap SelectedSnapshot()
        {
            Snap s = Selected();
            if (s == null || s.IsLive) return null;
            return s;
        }

        void RestoreSelected()
        {
            Snap s = Selected();
            if (s == null) { Say("先在列表里选一份快照"); return; }
            if (s.IsLive)
            {
                Say("这一行就是游戏里的当前存档，不需要读取");
                return;
            }
            if (_account == null) { Say("没有定位到游戏存档目录"); return; }
            // 游戏运行中：允许读回，但要二次确认（标题界面实测可行）。
            // 警告：内存里的旧进度退出时会写回，可能覆盖这次读回。
            if (GameRunning())
            {
                DialogResult r = MessageBox.Show(
                    "游戏正在运行。\r\n\r\n现在读回存档是可行的，但请注意：\r\n" +
                    "· 读回后请立刻退回标题界面，再重新读取存档\r\n" +
                    "· 不要直接进游戏（内存里的旧进度退出时会覆盖这次读回）\r\n" +
                    "· 读回前建议先备份当前进度\r\n\r\n确定继续读回？",
                    "游戏运行中，确认读回", MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.OK) { Say("已取消读回（游戏正在运行）"); return; }
            }

            // 三键每次都要问：备份并读取 / 直接读取 / 取消，不做"记住上次"
            // 自动档：置灰"备份并读取"，只留"直接读取"
            bool backup;
            using (var dlg = new RestoreDialog(s.Time, s.Note, s.Name, s.Auto))
            {
                PlaceCentered(dlg, this);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                backup = dlg.Mode == RestoreDialog.BACKUP;
            }

            // 读取前保护：库里已有同样内容就不再复制一份（否则每次读档都白占 22.8 MB）
            string livePair = backup ? PairHash(_account) : null;
            string sameSnap = (backup && livePair != null) ? FindSamePairSnapshot(livePair) : null;
            Snap guard = (backup && sameSnap == null) ? BackupCurrent("自动", "读取前", true) : null;
            if (guard != null) RotateAuto();
            try
            {
                string[] files = Directory.GetFiles(s.Dir, SAVE_STEM + ".*");
                foreach (string f in files)
                {
                    string dst = Path.Combine(_account, Path.GetFileName(f));
                    CopyShared(f, dst);   // src 快照只读；dst 游戏存档唯一写入方
                }
                string tail = !backup ? "（按设置未备份原存档）"
                            : guard != null ? "（原存档已备份）"
                            : sameSnap != null ? "（原存档与「" + Path.GetFileName(sameSnap) + "」相同，未重复备份）"
                            : "";
                Say("已读取快照：" + s.Note + tail);
                SaveLastRead(s.Name);     // ✔ 移到这次读取的快照
                if (GameRunning())
                    Say("★ 现在请退回标题界面重新读取存档，不要直接进游戏（内存旧进度会覆盖）");
                LoadSnapshots();
            }
            catch (Exception ex)
            {
                Say("读取失败：" + ex.Message);
            }
        }

        void DeleteSelected()
        {
            Snap s = Selected();
            if (s == null) { Say("先选一份快照"); return; }
            if (s.IsLive) { Say("这一行是游戏里的当前存档，不能移入回收"); return; }
            if (MessageBox.Show("把快照「" + s.Note + "」删到系统回收站？\r\n\r\n会出现在 Windows 回收站里，右键即可还原。",
                "移入回收", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            MoveToTrash(s.Dir);
            LoadSnapshots();
            Say("已删除到系统回收站");
        }

        void EditNote()
        {
            Snap s = Selected();
            if (s == null) { Say("先在列表里选一份快照，再改备注"); return; }
            if (s.IsLive) { Say("这一行是游戏里的当前存档，没有备注可改"); return; }

            string note = NoteDialog.Ask(s.Note, this);
            if (note == null) return;                 // 取消
            note = note.Trim();
            string nn = note.Length == 0 ? "无备注" : note;
            string safe = SafeName(nn);
            if (safe.Length == 0) safe = "无备注";

            string[] p = s.Name.Split('_');
            string stamp = p.Length >= 2 ? p[0] + "_" + p[1] : s.Name;
            string kind = s.Kind;
            string newName = stamp + "_" + kind + "_" + safe;
            if (newName == s.Name) { Say("备注没有变化"); return; }

            string parent = Path.GetDirectoryName(s.Dir);
            string target = Path.Combine(parent, newName);
            int i = 2;
            string baseTarget = target;
            while (Directory.Exists(target)) { target = baseTarget + "(" + i + ")"; i++; }

            try
            {
                Directory.Move(s.Dir, target);
                LoadSnapshots();
                Say("备注已改为：" + nn);
            }
            catch (Exception ex)
            {
                Say("改备注失败：" + ex.Message);
            }
        }

        // ---------- 上次读取记录（决定 ✔ 位置）----------
        // %LOCALAPPDATA%\SekiroTool\存档管理\上次读取.txt
        // 普通值 = 快照目录名；哨兵 "(游戏当前存档)" = 退出游戏后进度来自它自己。
        static string LastReadPath()
        {
            return Path.Combine(SettingsDir(), "上次读取.txt");
        }

        static string LoadLastRead()
        {
            try
            {
                string p = LastReadPath();
                if (!File.Exists(p)) return null;
                string v = File.ReadAllText(p, Encoding.UTF8).Trim();
                return v.Length == 0 ? null : v;
            }
            catch { return null; }
        }

        static void SaveLastRead(string snapName)
        {
            try { File.WriteAllText(LastReadPath(), snapName ?? "", new UTF8Encoding(false)); }
            catch { }
        }

        // ---------- 复制快照到游戏存档 ----------
        // 用 File.Copy（12-10 原版行为）：它会**保留源文件的修改时间**，
        // 所以读取弦一郎后，"存档写入"仍显示 12-08 23:42，跟快照一致。
        // 之前误改成 FileStream+FileMode.Create，会把 mtime 重置成当前时间（实测确认），已改回。
        // src = 快照只读；dst = 游戏存档，唯一写入方。
        static void CopyShared(string src, string dst)
        {
            Exception last = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Copy(src, dst, true);   // 保留源 mtime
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

        // ---------- 从系统回收站还原 ----------
        void RestoreFromRecycleBinDialog()
        {
            List<string> found = ListRecycledSnapshots();
            if (found.Count == 0)
            {
                Say("回收站里没有找到快照文件夹（可能已清空，或不在回收站里）");
                return;
            }
            using (var dlg = new RecyclePickDialog(found))
            {
                PlaceCentered(dlg, this);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string orig = dlg.Picked;
                if (orig == null) return;
                string name = Path.GetFileName(orig.TrimEnd('\\'));
                if (Native.RestoreFromRecycleBin(orig))
                {
                    LoadSnapshots();
                    Say("已从回收站还原：" + name + "（若不在列表里点「刷新」）");
                }
                else
                {
                    Say("还原失败：可能已清空回收站，或原位置不可写");
                }
            }
        }

        List<string> ListRecycledSnapshots()
        {
            List<string> res = new List<string>();
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null) return res;
                object shell = Activator.CreateInstance(shellType);
                object bin = shellType.InvokeMember("Namespace",
                    System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { 10 });
                if (bin == null) return res;
                object items = bin.GetType().InvokeMember("Items",
                    System.Reflection.BindingFlags.InvokeMethod, null, bin, null);
                if (items == null) return res;
                int count = (int)items.GetType().InvokeMember("Count",
                    System.Reflection.BindingFlags.GetProperty, null, items, null);
                for (int i = 0; i < count; i++)
                {
                    object item = items.GetType().InvokeMember("Item",
                        System.Reflection.BindingFlags.InvokeMethod, null, items, new object[] { i });
                    if (item == null) continue;
                    string nm = (string)bin.GetType().InvokeMember("GetDetailsOf",
                        System.Reflection.BindingFlags.InvokeMethod, null, bin, new object[] { item, 0 });
                    string loc = (string)bin.GetType().InvokeMember("GetDetailsOf",
                        System.Reflection.BindingFlags.InvokeMethod, null, bin, new object[] { item, 1 });
                    if (nm == null || loc == null) continue;
                    if (nm.Length < 16) continue;
                    if (!System.Text.RegularExpressions.Regex.IsMatch(nm, @"^\d{4}-\d{2}-\d{2}_\d{4}_")) continue;
                    if (_libRoot != null && loc.IndexOf(_libRoot, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    res.Add(Path.Combine(loc.TrimEnd('\\'), nm));
                }
            }
            catch { }
            return res;
        }

        void MoveToTrash(string dir)
        {
            try
            {
                if (Native.Recycle(dir))
                    Say("已删除到系统回收站（可在资源管理器回收站里还原）");
                else
                    Say("删除失败：可能被占用，或回收站不可用");
            }
            catch (Exception ex) { Say("删除失败：" + ex.Message); }
        }
    }

    // 回收站快照选择窗
    class RecyclePickDialog : Form
    {
        ListBox _list;
        List<string> _items;
        public string Picked;

        public RecyclePickDialog(List<string> items)
        {
            _items = items;
            Text = "从回收站还原（" + items.Count + " 份快照）";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.Manual;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(480, 320);
            Font = new Font("Microsoft YaHei UI", 9f);

            var tip = new Label();
            tip.AutoSize = false;
            tip.Location = new Point(14, 10);
            tip.Size = new Size(450, 20);
            tip.Text = "选一份要还原回存档库的快照：";
            Controls.Add(tip);

            _list = new ListBox();
            _list.Location = new Point(14, 34);
            _list.Size = new Size(452, 230);
            _list.IntegralHeight = false;
            _list.Font = new Font("Microsoft YaHei UI", 9f);
            foreach (string x in items) _list.Items.Add(Path.GetFileName(x));
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            _list.DoubleClick += delegate { Accept(); };
            Controls.Add(_list);

            var ok = new Button();
            ok.Text = "还原";
            ok.Location = new Point(316, 276);
            ok.Size = new Size(72, 28);
            ok.Click += delegate { Accept(); };
            Controls.Add(ok);

            var cancel = new Button();
            cancel.Text = "取消";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(394, 276);
            cancel.Size = new Size(72, 28);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        void Accept()
        {
            if (_list.SelectedIndex < 0) return;
            Picked = _items[_list.SelectedIndex];
            DialogResult = DialogResult.OK;
        }
    }

    class NoteDialog : Form
    {
        TextBox _box;
        string _result;

        public static string Ask(string current, Form owner)
        {
            using (var d = new NoteDialog())
            {
                d._box.Text = current == null ? "" : current;
                d._box.SelectAll();
                MainForm.PlaceCentered(d, owner);
                if (d.ShowDialog(owner) != DialogResult.OK) return null;
                return d._result;
            }
        }

        public NoteDialog()
        {
            Text = "修改备注";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(360, 108);
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var lbl = new Label();
            lbl.Text = "备注（留空＝无备注）";
            lbl.AutoSize = true;
            lbl.Location = new Point(14, 14);
            Controls.Add(lbl);

            _box = new TextBox();
            _box.Location = new Point(14, 38);
            _box.Width = 332;
            Controls.Add(_box);

            var ok = new Button();
            ok.Text = "确定";
            ok.DialogResult = DialogResult.OK;
            ok.Location = new Point(190, 72);
            ok.Size = new Size(74, 26);
            ok.Click += delegate { _result = _box.Text; };
            Controls.Add(ok);

            var cancel = new Button();
            cancel.Text = "取消";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(272, 72);
            cancel.Size = new Size(74, 26);
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }
    }

    // 读档前询问：备份并读取 / 直接读取 / 取消
    class RestoreDialog : Form
    {
        public const int BACKUP = 1;
        public const int DIRECT = 2;

        public int Mode;            // 0 取消 / 1 备份并读取 / 2 直接读取

        // ---- 诊断埋点（只在 --flash-test 下输出，正常使用 LogPath 为 null，什么都不做）----
        int _paints;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            FlashTest.Log("OnHandleCreated  bounds=" + Bounds);
        }

        protected override void SetVisibleCore(bool value)
        {
            FlashTest.Log("SetVisibleCore(" + value + ") 前 bounds=" + Bounds);
            base.SetVisibleCore(value);
            FlashTest.Log("SetVisibleCore(" + value + ") 后 bounds=" + Bounds);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FlashTest.Log("OnShown  bounds=" + Bounds);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x000F && _paints < 4)      // WM_PAINT
            {
                _paints++;
                FlashTest.Log("WM_PAINT#" + _paints + "  bounds=" + Bounds);
            }
            base.WndProc(ref m);
        }

        public RestoreDialog(DateTime when, string note, string folder)
            : this(when, note, folder, false) { }

        // isAuto=true：自动档本身就是"读取前备份的当前进度"，再备份没意义 → 置灰
        public RestoreDialog(DateTime when, string note, string folder, bool isAuto)
        {
            Text = "读取存档";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(430, 140);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var lbl = new Label();
            lbl.AutoSize = false;
            lbl.Location = new Point(16, 12);
            lbl.Size = new Size(398, 34);
            lbl.Text = "要读取的快照\r\n" + when.ToString("yyyy-MM-dd HH:mm") + "　·　" + note;
            Controls.Add(lbl);

            var q = new Label();
            q.AutoSize = false;
            q.Location = new Point(16, 52);
            q.Size = new Size(398, 38);
            q.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            q.Text = isAuto
                ? "这是自动档（读取前备份的当前进度）。\r\n读取它不会影响别的档。"
                : "读取前先把当前进度备份一份吗？\r\n备份约 45 MB，自动快照超出上限时会被挤掉";
            Controls.Add(q);

            var b1 = new Button();
            b1.Text = "备份并读取";
            b1.Location = new Point(16, 96);
            b1.Size = new Size(112, 30);
            b1.Click += delegate { Mode = BACKUP; DialogResult = DialogResult.OK; };
            Controls.Add(b1);
            if (isAuto) b1.Enabled = false;   // 自动档只读取

            var b2 = new Button();
            b2.Text = "直接读取";
            b2.Location = new Point(136, 96);
            b2.Size = new Size(100, 30);
            b2.Click += delegate { Mode = DIRECT; DialogResult = DialogResult.OK; };
            Controls.Add(b2);

            var b3 = new Button();
            b3.Text = "取消";
            b3.DialogResult = DialogResult.Cancel;
            b3.Location = new Point(340, 96);
            b3.Size = new Size(74, 30);
            Controls.Add(b3);

            AcceptButton = isAuto ? b2 : b1;   // 回车别落到禁用按钮上
            CancelButton = b3;
        }
    }
}
