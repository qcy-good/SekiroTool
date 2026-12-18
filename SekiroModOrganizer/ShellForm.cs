using System;
using System.Drawing;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 统一外壳：标题 + 页签（模组 / 存档）+ 内容区 + 底部状态栏
    // 窗口尺寸统一为 1000x640（最小 900x580），并在关闭时记进 设置.ini
    public class ShellForm : Form
    {
        private AppSettings _settings;
        private ModsPage _modsPage;
        private SavesPage _savesPage;
        private NavTab _tabMods;
        private NavTab _tabSaves;
        private Label _status;
        private Panel _content;
        private Timer _flash;
        private string _page = "mods";
        private Size _lastNormalClient = new Size(1000, 640);
        private DodgeHelper _dodge;
        private GameLauncher _launcher;

        public ShellForm()
        {
            _settings = AppSettings.Load();

            Text = "SekiroModOrganizer";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(1000, 640);
            MinimumSize = new Size(900, 580);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;

            // ---------- 头部 ----------
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 112;
            header.BackColor = Ui.Page;

            Label title = new Label();
            title.Text = "SekiroModOrganizer";
            title.Font = new Font("Microsoft YaHei UI", 20f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(28, 30, 34);
            title.AutoSize = true;
            title.Location = new Point(20, 12);
            header.Controls.Add(title);

            Label cfg = new Label();
            cfg.Text = "设置：" + AppSettings.IniPath();
            cfg.Font = new Font("Microsoft YaHei UI", 8.5f);
            cfg.ForeColor = Ui.TextDim;
            cfg.AutoSize = true;
            header.Controls.Add(cfg);
            header.Resize += delegate
            {
                cfg.Location = new Point(Math.Max(0, header.ClientSize.Width - cfg.Width - 20), 50);
            };

            _tabMods = new NavTab();
            _tabMods.Text = "模组";
            _tabMods.Location = new Point(20, 72);
            _tabMods.Click += delegate { ShowPage("mods"); };
            header.Controls.Add(_tabMods);

            _tabSaves = new NavTab();
            _tabSaves.Text = "存档";
            _tabSaves.Location = new Point(124, 72);
            _tabSaves.Click += delegate { ShowPage("saves"); };
            header.Controls.Add(_tabSaves);

            Panel sep = new Panel();
            sep.Dock = DockStyle.Top;
            sep.Height = 1;
            sep.BackColor = Ui.Line;

            // ---------- 内容区 ----------
            _content = new Panel();
            _content.Dock = DockStyle.Fill;
            _content.BackColor = Ui.Page;

            _modsPage = new ModsPage(_settings);
            _modsPage.Dock = DockStyle.Fill;
            _modsPage.StatusSink = SetStatus;

            _savesPage = new SavesPage(_settings);
            _savesPage.Dock = DockStyle.Fill;
            _savesPage.Visible = false;
            _savesPage.StatusSink = SetStatus;

            _content.Controls.Add(_modsPage);
            _content.Controls.Add(_savesPage);

            // 两页共用的「启动游戏」/ 游戏运行状态轮询（按钮状态、退出还原窗口、存档页退出收档都从这一份走）
            _launcher = new GameLauncher(_settings, this);
            _launcher.StatusSink = SetStatus;
            _modsPage.BindLauncher(_launcher);
            _savesPage.BindLauncher(_launcher);

            // ---------- 底部状态栏 ----------
            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 28;
            footer.BackColor = Ui.Page;

            _status = new Label();
            _status.Dock = DockStyle.Fill;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(22, 0, 0, 0);
            _status.Font = new Font("Microsoft YaHei UI", 8.5f);
            _status.ForeColor = Ui.Accent;
            _status.AutoEllipsis = true;
            footer.Controls.Add(_status);

            Controls.Add(_content);
            Controls.Add(footer);
            Controls.Add(sep);
            Controls.Add(header);

            _flash = new Timer();
            _flash.Interval = 4000;
            _flash.Tick += delegate { _flash.Stop(); _status.Text = ""; };

            ApplySavedBounds();
            ShowPage(_settings.Page == "saves" ? "saves" : "mods");

            // 垫步/冲刺分离 AHK 脚本联动：启动器起来就拉起（已在跑则接管），关闭窗口时退出
            _dodge = new DodgeHelper(_settings.AhkPath);
            _dodge.Start();
        }

        void ApplySavedBounds()
        {
            try
            {
                if (_settings.Width >= 860 && _settings.Height >= 520 && _settings.Width <= 4000 && _settings.Height <= 3000)
                    ClientSize = new Size(_settings.Width, _settings.Height);
                if (_settings.Left != int.MinValue && _settings.Top != int.MinValue)
                {
                    Rectangle r = new Rectangle(_settings.Left, _settings.Top, Width, Height);
                    bool visible = false;
                    foreach (Screen sc in Screen.AllScreens)
                    {
                        Rectangle inter = Rectangle.Intersect(r, sc.WorkingArea);
                        if (inter.Width > 120 && inter.Height > 80) { visible = true; break; }
                    }
                    if (visible)
                    {
                        StartPosition = FormStartPosition.Manual;
                        Location = new Point(_settings.Left, _settings.Top);
                    }
                }
                if (_settings.Maximized) WindowState = FormWindowState.Maximized;
            }
            catch { }
        }

        void ShowPage(string p)
        {
            _page = (p == "saves") ? "saves" : "mods";
            _modsPage.Visible = (_page == "mods");
            _savesPage.Visible = (_page == "saves");
            _tabMods.Active = (_page == "mods");
            _tabMods.Invalidate();
            _tabSaves.Active = (_page == "saves");
            _tabSaves.Invalidate();
            if (_page == "mods") _modsPage.Reload(); else _savesPage.Reload();
        }

        public void SetStatus(string s)
        {
            _status.Text = s ?? "";
            if (!string.IsNullOrEmpty(s))
            {
                _flash.Stop();
                _flash.Start();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Normal && ClientSize.Width > 0 && ClientSize.Height > 0)
                _lastNormalClient = ClientSize;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try
            {
                _settings.Width = _lastNormalClient.Width;
                _settings.Height = _lastNormalClient.Height;
                Point loc = (WindowState == FormWindowState.Normal) ? Location : RestoreBounds.Location;
                _settings.Left = loc.X;
                _settings.Top = loc.Y;
                _settings.Maximized = (WindowState == FormWindowState.Maximized);
                _settings.Page = _page;
                _settings.Save();
            }
            catch { }
            // 先发退出信号让脚本优雅释放按键，再直接结束本启动器拉起的 AHK 进程（避免残留）
            try { if (_dodge != null) _dodge.Stop(); } catch { }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _launcher != null) { _launcher.Dispose(); _launcher = null; }
            base.Dispose(disposing);
        }
    }
}