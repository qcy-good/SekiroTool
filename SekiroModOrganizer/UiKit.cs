using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 公共配色与圆角工具（沿用原启动器 / 存档管理器那一套）
    static class Ui
    {
        public static readonly Color Page = Color.FromArgb(245, 246, 248);
        public static readonly Color Accent = Color.FromArgb(0, 158, 190);
        public static readonly Color TextMain = Color.FromArgb(32, 34, 38);
        public static readonly Color TextDim = Color.FromArgb(150, 155, 163);
        public static readonly Color TextSub = Color.FromArgb(140, 144, 152);
        public static readonly Color Line = Color.FromArgb(226, 229, 234);

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int maxR = Math.Min(r.Width, r.Height) / 2;
            if (radius > maxR) radius = maxR;
            if (radius <= 0) { p.AddRectangle(r); return p; }
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // 主操作按钮（红/青实心圆角）
    public class AccentButton : Control
    {
        private bool _hover;
        private bool _down;
        public Color BaseColor = Color.FromArgb(196, 58, 54);

        public AccentButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Ui.Page;
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (Enabled) _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        static Color Shift(Color c, int d)
        {
            int r = c.R + d, g = c.G + d, b = c.B + d;
            if (r < 0) r = 0; if (r > 255) r = 255;
            if (g < 0) g = 0; if (g > 255) g = 255;
            if (b < 0) b = 0; if (b > 255) b = 255;
            return Color.FromArgb(r, g, b);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color baseColor = Enabled ? BaseColor : Color.FromArgb(210, 214, 220);
            if (Enabled && _hover) baseColor = Shift(baseColor, 18);
            if (Enabled && _down) baseColor = Shift(baseColor, -22);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(r, 8))
            using (SolidBrush b = new SolidBrush(baseColor))
                g.FillPath(b, p);
            TextRenderer.DrawText(g, Text, Font, r, Color.White,
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    // 描边圆角次按钮
    public class SecondaryButton : Control
    {
        private bool _hover, _down;
        public SecondaryButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Ui.Page;
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = _down ? Color.FromArgb(236, 238, 242) : (_hover ? Color.FromArgb(248, 250, 252) : Color.White);
            using (GraphicsPath p = Ui.Round(r, 8))
            {
                using (SolidBrush b = new SolidBrush(fill))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(_hover ? Ui.Accent : Color.FromArgb(208, 213, 220), 1f))
                    g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, r, _hover ? Ui.Accent : Ui.TextMain,
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    // 文字链接
    public class FlatLink : Control
    {
        private bool _hover;
        public FlatLink()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Ui.Page;
            Cursor = Cursors.Hand;
            Height = 26;
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(0, 0, Width, Height),
                _hover ? Ui.Accent : Color.FromArgb(120, 124, 132),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        }
    }

    // 顶部页签
    public class NavTab : Control
    {
        private bool _hover;
        public bool Active;
        public NavTab()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Page;
            Cursor = Cursors.Hand;
            Size = new Size(96, 34);
            Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Active ? Ui.Accent : (_hover ? Color.FromArgb(226, 244, 248) : Color.FromArgb(236, 238, 242));
            using (GraphicsPath p = Ui.Round(r, 8))
            using (SolidBrush b = new SolidBrush(fill))
                g.FillPath(b, p);
            Color tc = Active ? Color.White : (_hover ? Ui.Accent : Color.FromArgb(90, 96, 106));
            TextRenderer.DrawText(g, Text, Font, r, tc,
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    // 三段式存档档型开关（双档 / 单人 / 联机），当前选中项持续高亮，缺文件的档位置灰
    public class ScopeSwitch : Control
    {
        private SaveScope _selected = SaveScope.Both;
        private bool _hasMain = true, _hasCoop = true;
        private int _hover = -1;
        public event EventHandler ScopeChanged;

        public ScopeSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            Height = 30;
            TabStop = false;
        }

        public SaveScope Selected
        {
            get { return _selected; }
            set
            {
                if (_selected == value) return;
                _selected = value;
                Invalidate();
            }
        }

        public bool HasMain
        {
            get { return _hasMain; }
            set { if (_hasMain != value) { _hasMain = value; Invalidate(); } }
        }

        public bool HasCoop
        {
            get { return _hasCoop; }
            set { if (_hasCoop != value) { _hasCoop = value; Invalidate(); } }
        }

        public static bool IsAvailable(SaveScope scope, bool hasMain, bool hasCoop)
        {
            if (scope == SaveScope.Main) return hasMain;
            if (scope == SaveScope.Coop) return hasCoop;
            return hasMain && hasCoop;
        }

        static SaveScope ScopeAt(int index)
        {
            if (index == 1) return SaveScope.Main;
            if (index == 2) return SaveScope.Coop;
            return SaveScope.Both;
        }

        bool SegmentEnabled(int index)
        {
            return IsAvailable(ScopeAt(index), _hasMain, _hasCoop);
        }

        int HitIndex(int x)
        {
            if (Width <= 4) return -1;
            int innerW = Width - 4;
            for (int i = 0; i < 3; i++)
            {
                int x0 = 2 + innerW * i / 3;
                int x1 = 2 + innerW * (i + 1) / 3;
                if (x >= x0 && x < x1) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = HitIndex(e.X);
            bool ok = i >= 0 && Enabled && SegmentEnabled(i);
            Cursor = ok ? Cursors.Hand : Cursors.Default;
            if (i != _hover) { _hover = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = -1;
            Cursor = Cursors.Default;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            int i = HitIndex(e.X);
            if (i < 0 || !SegmentEnabled(i)) return;
            SaveScope sc = ScopeAt(i);
            _selected = sc;
            Invalidate();
            EventHandler h = ScopeChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(outer, 8))
            using (SolidBrush b = new SolidBrush(Color.White))
                g.FillPath(b, p);
            using (GraphicsPath p = Ui.Round(outer, 8))
            using (Pen pen = new Pen(Color.FromArgb(208, 213, 220), 1f))
                g.DrawPath(pen, p);

            int innerW = Math.Max(0, Width - 4);
            string[] labels = new string[] { "双档", "单人", "联机" };
            for (int i = 0; i < 3; i++)
            {
                int x0 = 2 + innerW * i / 3;
                int x1 = 2 + innerW * (i + 1) / 3;
                Rectangle seg = new Rectangle(x0, 2, Math.Max(0, x1 - x0), Height - 4);
                SaveScope sc = ScopeAt(i);
                bool en = IsAvailable(sc, _hasMain, _hasCoop);
                bool sel = en && sc == _selected;
                if (sel)
                {
                    using (GraphicsPath p = Ui.Round(seg, 6))
                    using (SolidBrush b = new SolidBrush(Ui.Accent))
                        g.FillPath(b, p);
                }
                else if (en && i == _hover)
                {
                    using (GraphicsPath p = Ui.Round(seg, 6))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(226, 244, 248)))
                        g.FillPath(b, p);
                }
                Color tc = sel ? Color.White : (en ? Ui.TextMain : Ui.TextDim);
                TextRenderer.DrawText(g, labels[i], Font, seg, tc,
                    TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }

    // 轻量圆角输入框（搜索框 / 备注框共用）
    public class UiInput : Control
    {
        private TextBox _box;
        private bool _focus, _inputEnabled = true, _search;
        private string _cue = "";
        public new event EventHandler TextChanged;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        private const int EM_SETCUEBANNER = 0x1501;

        public UiInput()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            Cursor = Cursors.IBeam;
            _box = new TextBox();
            _box.BorderStyle = BorderStyle.None;
            _box.Font = Font;
            _box.ForeColor = Ui.TextMain;
            _box.BackColor = Color.White;
            _box.GotFocus += delegate { _focus = true; Invalidate(); };
            _box.LostFocus += delegate { _focus = false; Invalidate(); };
            _box.TextChanged += delegate
            {
                EventHandler h = TextChanged;
                if (h != null) h(this, EventArgs.Empty);
            };
            Controls.Add(_box);
            Height = 30;
        }

        public new string Text
        {
            get { return _box.Text; }
            set { _box.Text = value == null ? "" : value; }
        }
        public string Cue
        {
            get { return _cue; }
            set { _cue = value == null ? "" : value; ApplyCue(); }
        }
        public bool SearchIcon
        {
            get { return _search; }
            set { _search = value; LayoutBox(); Invalidate(); }
        }
        public bool InputEnabled
        {
            get { return _inputEnabled; }
            set
            {
                _inputEnabled = value;
                _box.Enabled = value;
                _box.BackColor = value ? Color.White : Color.FromArgb(240, 241, 244);
                Invalidate();
            }
        }
        public void FocusInput() { _box.Focus(); }
        public void SelectAllText() { _box.Focus(); _box.SelectAll(); }

        private void ApplyCue()
        {
            if (_box == null) return;
            SendMessage(_box.Handle, EM_SETCUEBANNER, new IntPtr(1), _cue);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LayoutBox();
            ApplyCue();
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBox();
        }
        private void LayoutBox()
        {
            if (_box == null) return;
            int left = _search ? 28 : 10;
            _box.Location = new Point(left, Math.Max(2, (Height - _box.Height) / 2));
            _box.Width = Math.Max(20, Width - left - 10);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (_inputEnabled) _box.Focus();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(r, 8))
            {
                using (SolidBrush b = new SolidBrush(_inputEnabled ? Color.White : Color.FromArgb(240, 241, 244)))
                    e.Graphics.FillPath(b, p);
                using (Pen pen = new Pen(!_inputEnabled ? Color.FromArgb(224, 227, 232)
                    : (_focus ? Ui.Accent : Color.FromArgb(208, 213, 220)), _focus && _inputEnabled ? 1.6f : 1f))
                    e.Graphics.DrawPath(pen, p);
            }
            if (_search)
            {
                using (Pen pen = new Pen(Color.FromArgb(150, 155, 163), 1.4f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    e.Graphics.DrawEllipse(pen, 10f, 8f, 7f, 7f);
                    e.Graphics.DrawLine(pen, 16f, 14f, 19f, 17f);
                }
            }
        }
    }

    // 统一提示/确认窗
    public class UiDialogForm : Form
    {
        public UiDialogForm(string header, string message, string okText, string cancelText, bool danger)
        {
            Text = "SekiroModOrganizer";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            int pad = 20, w = 430;
            Label head = new Label();
            head.Text = header ?? "";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = false;
            head.Location = new Point(pad, 16);
            head.Size = new Size(w - pad * 2, 26);
            Controls.Add(head);

            Label body = new Label();
            body.Text = message ?? "";
            body.ForeColor = Color.FromArgb(72, 76, 84);
            body.AutoSize = false;
            body.Location = new Point(pad, 48);
            int bodyH = 0;
            string[] lines = body.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string ln in lines)
            {
                if (ln.Length == 0) { bodyH += 10; continue; }
                Size ls = TextRenderer.MeasureText(ln, body.Font, new Size(w - pad * 2, 2000),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                bodyH += Math.Max(20, ls.Height);
            }
            body.Size = new Size(w - pad * 2, Math.Max(24, bodyH + 8));
            Controls.Add(body);

            int btnW = 92, btnH = 34;
            int y = 48 + body.Size.Height + 18;
            bool hasCancel = !string.IsNullOrEmpty(cancelText);
            int x = w - pad - btnW;

            AccentButton ok = new AccentButton();
            ok.Text = string.IsNullOrEmpty(okText) ? "确定" : okText;
            ok.BaseColor = danger ? Color.FromArgb(196, 58, 54) : Ui.Accent;
            ok.SetBounds(hasCancel ? x - btnW - 10 : x, y, btnW, btnH);
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            if (hasCancel)
            {
                SecondaryButton cancel = new SecondaryButton();
                cancel.Text = cancelText;
                cancel.SetBounds(x, y, btnW, btnH);
                cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
                Controls.Add(cancel);
            }

            ClientSize = new Size(w, y + btnH + 18);
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    DialogResult = hasCancel ? DialogResult.Cancel : DialogResult.OK;
                    Close();
                }
                else if (e.KeyCode == Keys.Enter)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
            };
        }
    }

    static class UiDialog
    {
        public static void Info(IWin32Window owner, string header, string message)
        {
            Info(owner, header, message, "确定");
        }
        public static void Info(IWin32Window owner, string header, string message, string okText)
        {
            using (UiDialogForm d = new UiDialogForm(header, message, okText ?? "确定", null, false))
                d.ShowDialog(owner);
        }
        public static void Error(IWin32Window owner, string header, string message)
        {
            using (UiDialogForm d = new UiDialogForm(header, message, "确定", null, true))
                d.ShowDialog(owner);
        }
        public static bool Confirm(IWin32Window owner, string header, string message)
        {
            return Confirm(owner, header, message, "确定", false);
        }
        public static bool Confirm(IWin32Window owner, string header, string message, string okText, bool danger)
        {
            using (UiDialogForm d = new UiDialogForm(header, message, okText ?? "确定", "取消", danger))
                return d.ShowDialog(owner) == DialogResult.OK;
        }

        // 把对话框居中到 owner 上：显示前就算好位置，不用 CenterParent（首帧会闪一下）
        public static void PlaceCentered(Form dlg, Form owner)
        {
            if (owner == null) { dlg.StartPosition = FormStartPosition.CenterScreen; return; }
            Rectangle ob = owner.WindowState == FormWindowState.Normal ? owner.Bounds : owner.RestoreBounds;
            int x = ob.Left + (ob.Width - dlg.Width) / 2;
            int y = ob.Top + (ob.Height - dlg.Height) / 2;
            Rectangle wa = Screen.FromControl(owner).WorkingArea;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            if (x + dlg.Width > wa.Right) x = wa.Right - dlg.Width;
            if (y + dlg.Height > wa.Bottom) y = wa.Bottom - dlg.Height;
            dlg.StartPosition = FormStartPosition.Manual;
            dlg.Location = new Point(x, y);
        }
    }

    // 右键菜单图标：用 GDI+ 画 16x16 小图，不依赖外部资源，换电脑也能用
    static class MenuIcons
    {
        static Bitmap New()
        {
            Bitmap b = new Bitmap(16, 16);
            b.SetResolution(96, 96);
            return b;
        }

        public static Image Rename()
        {
            Bitmap b = New();
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color c = Color.FromArgb(70, 74, 82);
                using (Pen p = new Pen(c, 1.5f))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, 4f, 12f, 10.5f, 5.5f);      // 笔杆
                    g.DrawLine(p, 10.5f, 5.5f, 13f, 3f);      // 笔尾
                    g.DrawLine(p, 4f, 12f, 2.5f, 13.5f);      // 笔尖
                    g.DrawLine(p, 2.5f, 13.5f, 4.5f, 13.2f);
                }
            }
            return b;
        }

        // 读档：蓝色三角播放图标（存档页右键菜单用）
        public static Image Read()
        {
            Bitmap b = New();
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PointF[] pts = new PointF[] { new PointF(5f, 3f), new PointF(13f, 8f), new PointF(5f, 13f) };
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddPolygon(pts);
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(0, 140, 170)))
                        g.FillPath(fill, path);
                }
            }
            return b;
        }

        public static Image Open()
        {
            Bitmap b = New();
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PointF[] pts = new PointF[] {
                    new PointF(1.5f, 4f), new PointF(5.8f, 4f), new PointF(7.3f, 5.5f),
                    new PointF(14f, 5.5f), new PointF(14f, 12.5f), new PointF(1.5f, 12.5f)
                };
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddPolygon(pts);
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(247, 195, 86)))
                        g.FillPath(fill, path);
                    using (Pen p = new Pen(Color.FromArgb(196, 148, 44), 1.1f))
                        g.DrawPath(p, path);
                }
            }
            return b;
        }

        public static Image Delete()
        {
            Bitmap b = New();
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color c = Color.FromArgb(200, 56, 52);
                using (Pen p = new Pen(c, 1.4f))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, 3f, 4.5f, 13f, 4.5f);        // 桶盖
                    g.DrawLine(p, 6f, 4.5f, 6f, 3f);           // 提手
                    g.DrawLine(p, 6f, 3f, 10f, 3f);
                    g.DrawLine(p, 10f, 3f, 10f, 4.5f);
                    g.DrawLine(p, 4f, 4.5f, 4.6f, 13f);        // 桶身
                    g.DrawLine(p, 12f, 4.5f, 11.4f, 13f);
                    g.DrawLine(p, 4.6f, 13f, 11.4f, 13f);
                    g.DrawLine(p, 6.6f, 6.8f, 6.8f, 11f);      // 竖纹
                    g.DrawLine(p, 9.4f, 6.8f, 9.2f, 11f);
                }
            }
            return b;
        }

        public static Image Restore()
        {
            Bitmap b = New();
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color c = Color.FromArgb(0, 140, 170);
                using (Pen p = new Pen(c, 1.6f))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawArc(p, 3.5f, 4.5f, 9f, 9f, 210, 240);
                    g.DrawLine(p, 4.1f, 6.8f, 2.2f, 4.4f);
                    g.DrawLine(p, 4.1f, 6.8f, 6.7f, 5.9f);
                }
            }
            return b;
        }
    }

    // 右键菜单的轻量渲染：白底、浅青色圆角高亮，跟主界面配色一致
    class MenuRenderer : ToolStripProfessionalRenderer
    {
        public MenuRenderer() : base(new MenuColorTable()) { RoundedEdges = false; }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            Rectangle r = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
            using (GraphicsPath p = Ui.Round(r, 4))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(230, 246, 250)))
                e.Graphics.FillPath(b, p);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? e.Item.ForeColor : Color.FromArgb(170, 174, 180);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(Color.FromArgb(226, 229, 234)))
                e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using (GraphicsPath p = Ui.Round(r, 8))
            using (Pen pen = new Pen(Color.FromArgb(208, 213, 220)))
                e.Graphics.DrawPath(pen, p);
        }
    }

    class MenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Color.White; } }
        public override Color MenuBorder { get { return Color.FromArgb(208, 213, 220); } }
        public override Color ImageMarginGradientBegin { get { return Color.White; } }
        public override Color ImageMarginGradientMiddle { get { return Color.White; } }
        public override Color ImageMarginGradientEnd { get { return Color.White; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color SeparatorDark { get { return Color.FromArgb(226, 229, 234); } }
        public override Color SeparatorLight { get { return Color.White; } }
    }

    // 直接读当前用户回收站里的 $I 元数据 / $R 数据文件：
    //   - 不走 Shell.Application 的 Verbs().DoIt()：它依赖 UI/消息泵，放后台线程会卡住，逐项 COM 调用也慢
    //   - $I 格式：版本(8) + 原始大小(8) + 删除时间(8) + 原始路径（v1 固定 520 字节 UTF-16；v2 长度4字节 + UTF-16 字符）
    public class RecycleEntry
    {
        public string InfoPath;
        public string DataPath;
        public string OriginalPath;
        public DateTime DeletedAt;

        public bool HasData
        {
            get
            {
                if (string.IsNullOrEmpty(DataPath)) return false;
                return File.Exists(DataPath) || Directory.Exists(DataPath);
            }
        }
    }

    static class RecycleStore
    {
        static string OwnRecycleDir(string driveRoot)
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(driveRoot));
                if (string.IsNullOrEmpty(root)) return null;
                string sid = WindowsIdentity.GetCurrent().User.Value;
                return Path.Combine(Path.Combine(root, "$Recycle.Bin"), sid);
            }
            catch { return null; }
        }

        static bool ReadOriginalPath(string infoPath, out string originalPath)
        {
            originalPath = null;
            try
            {
                byte[] b = File.ReadAllBytes(infoPath);
                if (b.Length < 28) return false;
                long ver = BitConverter.ToInt64(b, 0);
                string p;
                if (ver == 2)
                {
                    int chars = BitConverter.ToInt32(b, 24);
                    int maxChars = (b.Length - 28) / 2;
                    if (chars <= 0 || maxChars <= 0) return false;
                    if (chars > maxChars) chars = maxChars;
                    p = Encoding.Unicode.GetString(b, 28, chars * 2);
                }
                else if (ver == 1)
                {
                    int maxBytes = Math.Min(520, b.Length - 24);
                    if (maxBytes <= 0) return false;
                    p = Encoding.Unicode.GetString(b, 24, maxBytes);
                    int z = p.IndexOf('\0');
                    if (z >= 0) p = p.Substring(0, z);
                }
                else return false;
                p = p.TrimEnd('\0');
                if (p.Length == 0) return false;
                originalPath = p.TrimEnd('\\');
                return true;
            }
            catch { return false; }
        }

        // 列出某个盘符下当前用户回收站里的条目（按删除/写入时间倒序；读不了的条目跳过）
        public static List<RecycleEntry> ListForDrive(string driveRoot)
        {
            List<RecycleEntry> res = new List<RecycleEntry>();
            try
            {
                string dir = OwnRecycleDir(driveRoot);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return res;
                foreach (string info in Directory.GetFiles(dir, "$I*"))
                {
                    string name = Path.GetFileName(info);
                    if (name.Length < 3) continue;
                    string orig;
                    if (!ReadOriginalPath(info, out orig)) continue;
                    RecycleEntry e = new RecycleEntry();
                    e.InfoPath = info;
                    e.DataPath = Path.Combine(dir, "$R" + name.Substring(2));
                    e.OriginalPath = orig;
                    try { e.DeletedAt = File.GetLastWriteTimeUtc(info); }
                    catch { e.DeletedAt = DateTime.MinValue; }
                    res.Add(e);
                }
            }
            catch { }
            res.Sort(delegate(RecycleEntry a, RecycleEntry b) { return b.DeletedAt.CompareTo(a.DeletedAt); });
            return res;
        }

        public static bool Restore(string originalPath)
        {
            try
            {
                if (string.IsNullOrEmpty(originalPath)) return false;
                string want = originalPath.TrimEnd('\\');
                if (want.Length == 0) return false;
                if (File.Exists(want) || Directory.Exists(want)) return false;
                string drive = Path.GetPathRoot(want);
                if (string.IsNullOrEmpty(drive)) return false;
                foreach (RecycleEntry e in ListForDrive(drive))
                {
                    if (!string.Equals(e.OriginalPath.TrimEnd('\\'), want, StringComparison.OrdinalIgnoreCase)) continue;
                    bool isDir = Directory.Exists(e.DataPath);
                    bool isFile = File.Exists(e.DataPath);
                    if (!isDir && !isFile) continue;
                    string parent = Path.GetDirectoryName(want);
                    if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                        Directory.CreateDirectory(parent);
                    if (isDir) Directory.Move(e.DataPath, want);
                    else File.Move(e.DataPath, want);
                    try { File.Delete(e.InfoPath); } catch { }
                    return File.Exists(want) || Directory.Exists(want);
                }
            }
            catch { }
            return false;
        }
    }

    // 后台线程跑可能耗时的文件/系统操作，完成后回 UI 线程执行回调；
    // 每类操作在界面侧另加忙碌标记防重复触发。
    static class UiTask
    {
        public static void Run(Action work)
        {
            if (work == null) return;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try { work(); }
                catch { }
            });
        }

        public static void Post(Control owner, Action work)
        {
            if (owner == null || owner.IsDisposed || work == null) return;
            try
            {
                if (owner.IsHandleCreated)
                    owner.BeginInvoke((MethodInvoker)delegate
                    {
                        if (!owner.IsDisposed) work();
                    });
            }
            catch { }
        }
    }

    // 单实例唤醒 + 回收站 需要的 Win32 调用
    static class Native
    {
        public const int SW_RESTORE = 9;
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);

        // ---------- 回收站 ----------
        // SHFileOperation 是 Win32 里删到回收站的经典做法：带 FOF_ALLOWUNDO 就会进回收站，
        // 用户能在回收站里还原。不用 File.Delete，那样是永久删除。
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

        /// <summary>把文件或目录删到回收站。返回 true 表示成功。</summary>
        public static bool Recycle(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            SHFILEOPSTRUCT op = new SHFILEOPSTRUCT();
            op.wFunc = FO_DELETE;
            // pFrom 必须以双 null 结尾，否则会把后面的内存也当成路径
            op.pFrom = path + "\0\0";
            op.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI);
            int rc = SHFileOperation(ref op);
            return rc == 0 && !op.fAnyOperationsAborted;
        }

        // ---------- 从回收站还原 ----------
        // 直接按 $I 元数据找到原路径、把 $R 数据移回原位并删掉 $I，不调用 Shell 的还原动词（后台调用会卡住）
        public static bool RestoreFromRecycleBin(string originalPath)
        {
            return RecycleStore.Restore(originalPath);
        }
    }
}