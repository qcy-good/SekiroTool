using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SekiroLauncher
{
    // 待写入清单的一条（拖放导入和"扫描新 mod"共用）
    public struct NewEntry
    {
        public string Section;   // natives / packages
        public string Path;      // 清单里的相对路径（反斜杠）
        public string Id;
        public string Title;
    }

    public class ModEntry
    {
        public string Section;      // natives / packages
        public string Path;
        public string Id;
        public string Title;
        public bool Enabled;
        public int StartLine;
        public int EnabledLine;
        public int BlockStart;      // 本条目"整块"的第一行（含上方注释）
        public int BlockEnd;        // 本条目整块的最后一行（含）
        public bool FileOk = true;   // 清单里写的路径在不在磁盘上

        public string Key { get { return Section + "|" + (Path == null ? "" : Path) + "|" + (Id == null ? "" : Id); } }
        public string Subtitle
        {
            get
            {
                string p = Path == null ? "" : Path.Replace('/', '\\');
                while (p.Contains("\\\\")) p = p.Replace("\\\\", "\\");   // 手写的双反斜杠归一显示
                string head = Section == "packages" ? "资源包 · " : "DLL · ";
                return head + p + (FileOk ? "" : "  （文件缺失）");
            }
        }
    }

    static class Ui
    {
        public static readonly Color Page = Color.FromArgb(245, 246, 248);
        public static readonly Color Accent = Color.FromArgb(0, 158, 190);
        public static readonly Color TextMain = Color.FromArgb(32, 34, 38);
        public static readonly Color TextDim = Color.FromArgb(150, 155, 163);
        public static readonly Color TextSub = Color.FromArgb(140, 144, 152);

        // 拖动时浮动卡的透明度：背景和文字分开调。
        // 分两层的好处：背景可以很透（看清底下插到哪），文字保持可读。
        // 想改：exe 同目录放 透明度.txt，两行 —— 第一行文字、第二行背景。
        public static float GhostTextAlpha = 1.00f;   // 文字 + 开关
        public static float GhostBgAlpha = 0.10f;     // 阴影 + 卡面 + 描边

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            // 以前这里写成"宽或高 <= 2*半径就退化成矩形"，
            // 结果胶囊开关（高正好等于 2*半径）全被画成方块——这才是"不圆"的根因。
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

    // 一块画布把整个列表画完：双缓冲一次成图，拖动/缩放都不会出现残影。
    // 拖动交互按主流列表做法：源行留虚线占位 → 目标处画插入线 → 光标下跟一张浮动卡片。
    public class ModList : ScrollableControl
    {
        private const int RowH = 44;   // 原来是 54：双行文字实际只用 46，缩到 44 少滚一屏
        private const int Gap = 5;     // 原来是 6
        private const int CapH = 20;   // 分组标题，原来 22
        private const int SwitchW = 46;
        private const int SwitchH = 26;

        private class Slot
        {
            public int Entry = -1;
            public string Caption;
            public Rectangle R;
            public bool IsRow { get { return Entry >= 0; } }
        }

        public List<ModEntry> Entries = new List<ModEntry>();
        public event EventHandler Toggled;
        public event EventHandler OrderChanged;

        private List<Slot> _slots = new List<Slot>();
        private Dictionary<int, float> _knob = new Dictionary<int, float>();
        private Timer _anim;
        private Timer _edge;
        private Font _fTitle, _fSub, _fCap;

        private int _hover = -1;
        private bool _overSwitch;
        private bool _pressed;
        private bool _dragging;
        private int _dragFrom = -1;
        private int _dragDy;
        private int _dropAt = -1;
        private int _dropAtRaw = -1;
        private ContextMenuStrip _menu;   // 整个列表复用同一个右键菜单，随控件释放
        private int _menuIdx = -1;        // 当前菜单对应的条目下标

        public ModList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.Page;
            AutoScroll = true;
            TabStop = true;
            Cursor = Cursors.Default;
            AllowDrop = true;          // 第 87 条：接资源管理器拖进来的 mod

            _fTitle = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            _fSub = new Font("Microsoft YaHei UI", 8f);
            _fCap = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);

            _anim = new Timer();
            _anim.Interval = 15;
            _anim.Tick += delegate { StepAnim(); };

            _edge = new Timer();
            _edge.Interval = 40;
            _edge.Tick += delegate { EdgeScroll(); };
        }

        // ---------- 第 87 条：从资源管理器拖 mod 进来 ----------
        // paths：拖进来的文件/文件夹（可能一次拖好几个）
        // at：落点命中的行号，-1 = 没落在某张卡上（由 MainForm 决定放到区段末尾）
        public event Action<string[], int> FilesDropped;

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

        public void Rebind(List<ModEntry> entries)
        {
            Entries = entries;
            _knob.Clear();
            for (int i = 0; i < Entries.Count; i++) _knob[i] = Entries[i].Enabled ? 1f : 0f;
            _hover = -1; _pressed = false; _dragging = false; _dragFrom = -1; _dropAt = -1; _dropAtRaw = -1;
            RebuildView();
            Relayout();
        }

        // 搜索过滤：只影响"画哪些卡"，不动 Entries 本身。
        // Entries 必须保持全量，因为开关、拖动排序、写回清单都按它的索引来；
        // 过滤只改 _view（画的时候用的下标列表），关掉搜索就恢复全量。
        private string _filter = "";
        private List<int> _view = new List<int>();

        public string Filter
        {
            get { return _filter; }
            set
            {
                string v = value == null ? "" : value.Trim();
                if (v == _filter) return;
                _filter = v;
                RebuildView();
                Relayout();
                Invalidate();
            }
        }

        public int VisibleCount { get { return _view.Count; } }
        public int TotalCount { get { return Entries == null ? 0 : Entries.Count; } }

        private void RebuildView()
        {
            _view.Clear();
            if (Entries == null) return;
            if (_filter.Length == 0)
            {
                for (int i = 0; i < Entries.Count; i++) _view.Add(i);
                return;
            }
            string[] terms = _filter.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < Entries.Count; i++)
            {
                ModEntry e = Entries[i];
                string hay = ((e.Title == null ? "" : e.Title) + " " +
                              (e.Path == null ? "" : e.Path) + " " +
                              (e.Id == null ? "" : e.Id)).ToLowerInvariant();
                bool all = true;
                for (int t = 0; t < terms.Length; t++)
                {
                    if (hay.IndexOf(terms[t].ToLowerInvariant()) < 0) { all = false; break; }
                }
                if (all) _view.Add(i);
            }
        }

        private bool _relaying;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!_relaying) Relayout();   // 卡片宽度必须跟着窗口走，只重绘不重排会留一圈空白
        }

        private void Relayout()
        {
            if (_relaying) return;
            _relaying = true;
            _slots.Clear();
            // 竖滚动条占的是客户区里的一条，而 AutoScrollMinSize 是在下面才设的：
            // 这里直接读 VerticalScroll.Visible 会读到"还没滚动条"的旧状态，卡片就会画到滚动条底下。
            // 所以先按内容高度自己判断要不要留出那条宽度。
            int total = 4;
            for (int v = 0; v < _view.Count; v++)
            {
                int i = _view[v];
                int prev = v == 0 ? -1 : _view[v - 1];
                if (prev < 0 || Entries[i].Section != Entries[prev].Section) total += CapH + Gap;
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
                if (prev < 0 || Entries[i].Section != Entries[prev].Section)
                {
                    Slot c = new Slot();
                    c.Caption = Entries[i].Section == "natives" ? "native 插件" : "资源包";
                    c.R = new Rectangle(2, y, w, CapH);
                    _slots.Add(c);
                    // 标题和本组第一张卡之间留一条 6px 的缝：拖到"本组最前面"时斜杠画在这条缝里，
                    // 既压不到标题文字，也不会跑到上一组的地盘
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

        private Slot SlotOf(int entry)
        {
            for (int i = 0; i < _slots.Count; i++) if (_slots[i].Entry == entry) return _slots[i];
            return null;
        }

        /// <summary>紧挨在某个 slot 上方的 slot（列表最顶上返回 null）</summary>
        private Slot SlotBefore(Slot s)
        {
            int i = _slots.IndexOf(s);
            return i > 0 ? _slots[i - 1] : null;
        }

        private int RowAt(int contentY)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                Slot s = _slots[i];
                if (!s.IsRow) continue;
                if (contentY >= s.R.Top && contentY < s.R.Bottom) return s.Entry;
            }
            return -1;
        }

        private Rectangle SwitchRect(Rectangle row)
        {
            return new Rectangle(row.Right - 16 - SwitchW, row.Y + (row.Height - SwitchH) / 2, SwitchW, SwitchH);
        }

        // ---------- 画 ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Ui.Page);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int oy = AutoScrollPosition.Y;
            for (int i = 0; i < _slots.Count; i++)
            {
                Slot s = _slots[i];
                Rectangle r = new Rectangle(s.R.X, s.R.Y + oy, s.R.Width, s.R.Height);
                if (r.Bottom < -20) continue;
                if (r.Top > ClientSize.Height + 20) break;
                if (s.IsRow) DrawRow(g, s.Entry, r); else DrawCaption(g, s.Caption, r);
            }
            // 顺序很关键：浮动卡片是**不透明**的，必须先画卡、再画插入线，
            // 否则往下拖时卡片正好压在落点上方，把线整个盖住（"往下拖看不到线"就是这个）。
            if (_dragging) DrawGhost(g);
            if (_dragging && _dropAt >= 0) DrawInsertLine(g, oy);
        }

        private void DrawCaption(Graphics g, string text, Rectangle r)
        {
            TextRenderer.DrawText(g, text, _fCap,
                new Rectangle(r.X + 6, r.Bottom - 20, r.Width, 18),
                Color.FromArgb(168, 172, 180),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        private void DrawRow(Graphics g, int idx, Rectangle r)
        {
            ModEntry e = Entries[idx];

            // 被拖走的那一行：留虚线占位，表示它原来在哪
            if (_dragging && idx == _dragFrom)
            {
                using (GraphicsPath p = Ui.Round(r, 10))
                using (Pen pen = new Pen(Color.FromArgb(198, 203, 210)))
                {
                    pen.DashStyle = DashStyle.Dash;
                    g.DrawPath(pen, p);
                }
                return;
            }

            bool hover = !_dragging && _hover == idx;
            using (GraphicsPath p = Ui.Round(r, 10))
            using (SolidBrush b = new SolidBrush(hover ? Color.FromArgb(252, 253, 254) : Color.White))
                g.FillPath(b, p);

            // 悬停时左侧露两列小圆点，暗示"这里可以抓"
            if (hover && !_overSwitch)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(196, 201, 208)))
                {
                    int gy = r.Y + r.Height / 2 - 9;
                    for (int k = 0; k < 3; k++)
                    {
                        g.FillEllipse(b, 8, gy + k * 7, 2, 2);
                        g.FillEllipse(b, 12, gy + k * 7, 2, 2);
                    }
                }
            }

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

            DrawSwitch(g, idx, SwitchRect(r), e.Enabled);
        }

        private void DrawSwitch(Graphics g, int idx, Rectangle r, bool on)
        {
            float pos;
            if (!_knob.TryGetValue(idx, out pos)) { pos = on ? 1f : 0f; _knob[idx] = pos; }

            // 关：系统开关那种极淡灰胶囊；开：品牌青色。
            // 颜色在 0.35~0.75 之间淡入，滑到位就是纯青；不用"按位置混色"（那会让中间态发脏）
            Color off = Color.FromArgb(228, 229, 232);
            float c = (pos - 0.35f) / 0.4f;
            if (c < 0f) c = 0f;
            if (c > 1f) c = 1f;
            Color track = Color.FromArgb(
                (int)(off.R + (Ui.Accent.R - off.R) * c),
                (int)(off.G + (Ui.Accent.G - off.G) * c),
                (int)(off.B + (Ui.Accent.B - off.B) * c));

            int th = 24, ty = r.Y + (r.Height - th) / 2;
            Rectangle tr = new Rectangle(r.X + 1, ty, r.Width - 2, th);
            using (GraphicsPath p = Ui.Round(tr, th / 2))
            using (SolidBrush b = new SolidBrush(track))
                g.FillPath(b, p);

            int kd = th - 4;
            int minX = tr.Left + 2;
            int maxX = tr.Right - kd - 2;
            int kx = (int)(minX + (maxX - minX) * pos);
            Rectangle kr = new Rectangle(kx, ty + 2, kd, kd);

            // 柔和外投影：用径向渐变一次铺开（层叠圆会留下硬边圈）
            Rectangle sh = new Rectangle(kr.X - 2, kr.Y + 1, kr.Width + 4, kr.Height + 4);
            using (GraphicsPath sp = new GraphicsPath())
            {
                sp.AddEllipse(sh);
                using (PathGradientBrush pb = new PathGradientBrush(sp))
                {
                    pb.CenterColor = Color.FromArgb(46, 0, 0, 0);
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, 0, 0, 0) };
                    g.FillPath(pb, sp);
                }
            }
            using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, kr);
            using (Pen pen = new Pen(Color.FromArgb(14, 0, 0, 0))) g.DrawEllipse(pen, kr);
        }

        // 算出插入线的 Y（屏幕坐标）。DrawInsertLine 和 DrawGhost 都要用：
        // 线要画在卡片上面，同时卡片要在线的位置"让"出一条缝，两边口径必须一致。
        // 返回 int.MinValue 表示这次不该画线。
        private int InsertLineY(int oy)
        {
            if (_dragFrom >= 0 && (_dropAt == _dragFrom || _dropAt == _dragFrom + 1)) return int.MinValue;
            if (_dropAt < 0) return int.MinValue;

            if (_dropAt >= Entries.Count)
            {
                Slot last = SlotOf(Entries.Count - 1);
                if (last == null) return int.MinValue;
                return last.R.Bottom + oy + Gap / 2;
            }
            Slot s = SlotOf(_dropAt);
            if (s == null) return int.MinValue;
            int y = s.R.Top + oy - Gap / 2;
            Slot cap = SlotBefore(s);
            if (cap != null && !cap.IsRow)
            {
                bool sameGroup = _dragFrom >= 0 && _dragFrom < Entries.Count
                                 && Entries[_dragFrom].Section == Entries[_dropAt].Section;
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

        private void DrawInsertLine(Graphics g, int oy)
        {
            int y = InsertLineY(oy);
            if (y == int.MinValue) return;

            // 锚定用的卡片：决定线的左右宽度
            Rectangle anchor;
            if (_dropAt >= Entries.Count)
            {
                Slot last = SlotOf(Entries.Count - 1);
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
                    bool sameGroup = _dragFrom >= 0 && _dragFrom < Entries.Count
                                     && Entries[_dragFrom].Section == Entries[_dropAt].Section;
                    if (!sameGroup)
                    {
                        Slot prevRow = SlotBefore(cap);
                        if (prevRow == null || !prevRow.IsRow) return;
                        anchor = prevRow.R;
                    }
                }
            }

            // 参考 DSH 列表那种效果：一根细横线 + 左端一个小折角箭头。
            //
            // 尺寸必须卡在「行间隙」里，否则会戳进上下卡片的文字区（用户反馈"横杠挡住字"）。
            // 间隙只有 Gap(=5)px，所以：
            //   · 线高 1.5px，落在缝正中
            //   · 箭头半高 3px（总高 6px），比缝略高一点但不碰文字——
            //     卡片文字从 r.Y+4 开始，线在 r.Y-Gap/2，箭头底到 r.Y+0.5，留 3.5px 余量
            //   · 箭头横向在 anchor.X+8..+12，文字从 +18 起，水平方向也不压字
            int lx = anchor.X + 10;
            int lw = anchor.Width - 20;
            if (lw < 40) lw = 40;
            Color lineColor = Ui.Accent;

            // 线：1.5px（用矩形填，避免 Pen 抗锯齿把它糊成 2px 虚边）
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

        // 浮动卡片：跟着光标走，位置不夹紧（可以在列表外自由移动）。
        //
        // 两层分开合成，这样背景能很透、文字仍然清晰：
        //   层1 = 阴影 + 卡面 + 描边，整体按 Ui.GhostBgAlpha 贴（默认 0.1，几乎全透）
        //   层2 = 文字 + 开关，整体按 Ui.GhostTextAlpha 贴（默认 0.8，保证可读）
        // 不能只画一层再调透明度：那样背景和文字一起变淡，透到 0.1 时字也没了。
        private void DrawGhost(Graphics g)
        {
            if (_dragFrom < 0 || _dragFrom >= Entries.Count) return;
            Slot src = SlotOf(_dragFrom);
            if (src == null) return;

            // 位置：跟光标走，不再夹紧到"行带"里——用户要求可以拖到列表外
            Point cp = PointToClient(Cursor.Position);
            int top = cp.Y - _dragDy;
            // 宽度/高度与原卡片一致（不再两侧收 8px，保持原样式）
            Rectangle r = new Rectangle(src.R.X, top, src.R.Width, src.R.Height);

            bool allowed = _dropAtRaw == _dropAt;
            ModEntry e = Entries[_dragFrom];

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
                BlitWithAlpha(g, bgBmp, r, pad, bw, bh, Ui.GhostBgAlpha, true);   // 背景层：给线让缝
            }

            // ---------- 层2：文字 + 开关 ----------
            using (Bitmap fgBmp = new Bitmap(bw, bh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics fg = Graphics.FromImage(fgBmp))
                {
                    fg.SmoothingMode = SmoothingMode.AntiAlias;
                    fg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    fg.Clear(Color.Transparent);

                    // 文字：必须 Graphics.DrawString（GDI+），不能用 TextRenderer（GDI）。
                    // TextRenderer 画到带 alpha 的位图上会忽略 alpha，在字周围刷白底块 → 重影。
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
                BlitWithAlpha(g, fgBmp, r, pad, bw, bh, Ui.GhostTextAlpha, false); // 文字层：绝不切，否则字被拦腰截断
            }
        }

        // 把离屏位图按 alpha 贴到目标 Graphics；如果插入线落在卡片范围内，切一条缝让线露出来
        // 把离屏位图按 alpha 贴到目标 Graphics。
        // cutForLine=true 时（只给背景层用）：若插入线落在卡片范围内，切一条缝让线露出来。
        // **文字层绝不能切**——旧版两层都切，结果线的位置正好把文字拦腰截断（"横杠挡住字"）。
        private void BlitWithAlpha(Graphics g, Bitmap bmp, Rectangle r, int pad, int bw, int bh,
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


        // 拖动时的静态开关：只按 on/off 画终态，不走 _knob 动画
        private void DrawSwitchStatic(Graphics g, Rectangle r, bool on)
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

        // ---------- 交互 ----------

        private int ContentY(Point client)
        {
            return client.Y - AutoScrollPosition.Y;
        }

        private int GroupLo(int from)
        {
            string sec = Entries[from].Section;
            int lo = from;
            while (lo - 1 >= 0 && Entries[lo - 1].Section == sec) lo--;
            return lo;
        }

        private int GroupHi(int from)
        {
            string sec = Entries[from].Section;
            int hi = from;
            while (hi + 1 < Entries.Count && Entries[hi + 1].Section == sec) hi++;
            return hi;
        }

        // 落点口径（已和用户确认）：指针一进目标卡片，就算"插到这张卡前面"，
        // 不等到越过卡片中线
        private int RawIndexAt(int contentY)
        {
            int at = Entries.Count;
            for (int i = 0; i < Entries.Count; i++)
            {
                Slot s = SlotOf(i);
                if (s == null) continue;
                if (contentY < s.R.Bottom) { at = i; break; }
            }
            return at;
        }

        private int DropIndexAt(int contentY, int from)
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

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();

            int contentY = ContentY(e.Location);
            int idx = RowAt(contentY);
            if (idx < 0) return;
            Slot s = SlotOf(idx);
            if (s == null) return;

            // 点在开关上：直接切换，不参与拖动
            Rectangle sr = SwitchRect(new Rectangle(s.R.X, s.R.Y, s.R.Width, s.R.Height));
            Point content = new Point(e.X, contentY);
            if (sr.Contains(content))
            {
                SetOne(idx, !Entries[idx].Enabled);
                _pressed = false;
                return;
            }

            _pressed = true;
            _dragging = false;
            _dragFrom = idx;
            _dragDy = contentY - s.R.Top;
            _dropAt = idx;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point cp = Cursor.Position;
            int contentY = ContentY(PointToClient(cp));

            if (_pressed && !_dragging && _dragFrom >= 0)
            {
                // 搜索过滤时不允许拖动排序：此时屏幕上只是全量列表的一个子集，
                // 拖动落点换算成全量索引会错位，写回清单就会把顺序搞乱。
                // 想排序先清空搜索框。
                if (_filter.Length > 0) { _pressed = false; return; }
                Slot s = SlotOf(_dragFrom);
                if (s != null && Math.Abs(contentY - (s.R.Top + _dragDy)) > 4)
                {
                    _dragging = true;
                    _dropAt = _dragFrom;
                    _dropAtRaw = _dragFrom;
                    Cursor = Cursors.SizeAll;
                    _edge.Start();
                }
            }

            if (_dragging)
            {
                _dropAtRaw = RawIndexAt(contentY);
                _dropAt = DropIndexAt(contentY, _dragFrom);
                Invalidate();
                return;
            }

            int idx = RowAt(contentY);
            bool over = false;
            if (idx >= 0)
            {
                Slot s = SlotOf(idx);
                if (s != null)
                {
                    Point client = PointToClient(cp);
                    over = SwitchRect(s.R).Contains(new Point(client.X, ContentY(client)));
                }
            }
            if (idx != _hover || over != _overSwitch)
            {
                _hover = idx;
                _overSwitch = over;
                Cursor = over ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            else if (over)
            {
                Cursor = Cursors.Hand;
            }
        }

        // 右键菜单：修改名称 / 打开位置 / 删除模组 / 还原删除。事件带回被点的条目索引，具体操作由 MainForm 做。
        public event Action<int> RenameRequested;
        public event Action<int> DeleteRequested;
        public event Action<int> RevealRequested;
        public event EventHandler RestoreLastRequested;

        private static ToolStripMenuItem MenuItem(string text, Image icon, Color fore)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Image = icon;
            mi.ImageScaling = ToolStripItemImageScaling.None;
            mi.ForeColor = fore;
            mi.Padding = new Padding(2, 4, 10, 4);   // 四项同高、同宽，标题对齐
            return mi;
        }

        // 右键菜单只建一次，之后重复使用；不放在 Closed 里 Dispose（WinForms 还在收尾时会崩）
        private ContextMenuStrip EnsureMenu()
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
            // 四项都用自绘小图标 + 颜色区分：改名/打开用中性色，删除红色，还原青色
            ToolStripMenuItem miRename = MenuItem("修改名称", MenuIcons.Rename(), Color.FromArgb(48, 52, 60));
            // 第二项：直接在资源管理器里定位这个 mod 在磁盘上的位置（packages 下是目录本身，
            // natives 下是那个 dll，用 /select, 帮它选中）
            ToolStripMenuItem miReveal = MenuItem("打开位置", MenuIcons.Open(), Color.FromArgb(48, 52, 60));
            ToolStripMenuItem miDelete = MenuItem("删除模组", MenuIcons.Delete(), Color.FromArgb(196, 58, 54));
            ToolStripMenuItem miRestore = MenuItem("还原删除", MenuIcons.Restore(), Color.FromArgb(0, 132, 160));
            miRename.Click += delegate { Action<int> h = RenameRequested; if (h != null) h(_menuIdx); };
            miReveal.Click += delegate { Action<int> h = RevealRequested; if (h != null) h(_menuIdx); };
            miDelete.Click += delegate { Action<int> h = DeleteRequested; if (h != null) h(_menuIdx); };
            miRestore.Click += delegate { EventHandler h = RestoreLastRequested; if (h != null) h(this, EventArgs.Empty); };
            menu.Items.Add(miRename);
            menu.Items.Add(miReveal);
            menu.Items.Add(new ToolStripSeparator());   // 改/看 与 删/还原 分开
            menu.Items.Add(miDelete);
            menu.Items.Add(miRestore);
            _menu = menu;
            return menu;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _menu != null)
            {
                _menu.Dispose();
                _menu = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button == MouseButtons.Right)
            {
                int idx = RowAt(ContentY(e.Location));
                if (idx < 0) return;
                _hover = idx;
                _menuIdx = idx;
                Invalidate();

                ContextMenuStrip menu = EnsureMenu();
                menu.Show(this, e.Location);
                return;
            }

            if (e.Button != MouseButtons.Left) return;

            bool wasDrag = _dragging;
            int from = _dragFrom, to = _dropAt;
            bool allowed = _dropAtRaw == _dropAt;   // 松手在"不能放"的位置就弹回去，不硬塞到最近的空位

            _edge.Stop();
            _pressed = false;
            _dragging = false;
            _dragFrom = -1;
            _dropAt = -1;
            _dropAtRaw = -1;
            Capture = false;
            Cursor = Cursors.Default;

            if (wasDrag)
            {
                Invalidate();
                if (!allowed) return;
                if (to > from) to--;
                if (to != from && to >= 0)
                {
                    ModEntry moved = Entries[from];
                    Entries.RemoveAt(from);
                    Entries.Insert(to, moved);
                    if (OrderChanged != null) OrderChanged(this, EventArgs.Empty);
                }
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragging) return;
            if (_hover != -1 || _overSwitch)
            {
                _hover = -1;                _overSwitch = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && _dragging)
            {
                // Esc 取消本次拖动，行回原位
                _edge.Stop();
                _dragging = false;
                _pressed = false;
                _dragFrom = -1;
                _dropAt = -1;
                _dropAtRaw = -1;
                Capture = false;
                Cursor = Cursors.Default;
                Invalidate();
                e.Handled = true;
            }
        }

        // 拖到上下边缘时自动滚动，长列表也能拖到底
        private void EdgeScroll()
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
            _dropAtRaw = RawIndexAt(ContentY(PointToClient(Cursor.Position)));
            _dropAt = DropIndexAt(ContentY(PointToClient(Cursor.Position)), _dragFrom);
            Invalidate();
        }

        private void SetOne(int idx, bool on)
        {
            if (idx < 0 || idx >= Entries.Count) return;
            Entries[idx].Enabled = on;
            _knob[idx] = on ? 0.35f : 0.65f;   // 从中间弹一下，别硬跳
            _anim.Start();
            Invalidate();
            if (Toggled != null) Toggled(this, EventArgs.Empty);
        }

        public void SetAll(bool on)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                Entries[i].Enabled = on;
                _knob[i] = on ? 0.35f : 0.65f;
            }
            _anim.Start();
            Invalidate();
            if (Toggled != null) Toggled(this, EventArgs.Empty);
        }

        private void StepAnim()
        {
            bool busy = false;
            for (int i = 0; i < Entries.Count; i++)
            {
                float target = Entries[i].Enabled ? 1f : 0f;
                float pos;
                if (!_knob.TryGetValue(i, out pos)) { _knob[i] = target; continue; }
                if (Math.Abs(pos - target) < 0.06f) { _knob[i] = target; continue; }
                _knob[i] = pos + (target - pos) * 0.4f;
                busy = true;
            }
            if (!busy) _anim.Stop();
            Invalidate();
        }
    }

    public class AccentButton : Control
    {
        private bool _hover;
        private bool _down;
        public Color BaseColor = Color.FromArgb(196, 58, 54);   // 默认跟「启动游戏」一致；对话框按语义换色
        public AccentButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Ui.Page;
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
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
            Color baseColor = BaseColor;
            if (_hover) baseColor = Shift(baseColor, 18);
            if (_down) baseColor = Shift(baseColor, -22);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ui.Round(r, 8))
            using (SolidBrush b = new SolidBrush(baseColor))
                g.FillPath(b, p);
            TextRenderer.DrawText(g, Text, Font, r, Color.White,
                TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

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

    // 描边圆角次按钮（取消等），跟主界面的 AccentButton / 卡片同一套圆角风格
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

    // 轻量圆角输入框：搜索框和改名弹窗的输入框共用，内部只有一个无边框 TextBox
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
        public void SelectAllText() { _box.SelectAll(); }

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

    // 统一提示/确认窗：浅灰底 + 粗体标题 + 灰正文 + 圆角按钮
    public class UiDialogForm : Form
    {
        public UiDialogForm(string header, string message, string okText, string cancelText, bool danger)
        {
            Text = "只狼模组启动器";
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
    }

    public class MainForm : Form
    {
        private string _profilePath;
        private string _me3Manual;      // 用户在询问窗里手选过的 me3.exe（存 启动器.ini 的 me3路径=）
        private string _ahkPath;        // 垫步/冲刺分离 ahk（启动器.ini 的 ahk路径=；空=默认 mods\垫步Alt冲刺Shift分离_优化版A2.ahk）
        private string[] _lines;
        private List<ModEntry> _entries = new List<ModEntry>();
        private ModList _list;
        private Label _status;
        private Label _summary;
        private UiInput _search;
        private Timer _flash;

        public MainForm()
        {
            MigrateStateFiles();  // 旧版状态文件 → %LOCALAPPDATA%\SekiroTool\模组启动\（只搬一次）
            LoadGhostAlpha();     // 先读透明度设置（exe 旁 透明度.txt，可选）
            Text = "只狼模组启动器";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            ClientSize = new Size(470, 540);
            MinimumSize = new Size(430, 430);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            DoubleBuffered = true;
            Padding = new Padding(18, 122, 18, 6);

            _profilePath = FindProfile();
            if (_profilePath == null)
            {
                UiDialog.Info(null, "没找到 .me3 清单", "请把启动器放到整合包根目录再运行。");
                Environment.Exit(1);
            }
            LoadProfile();

            Label title = new Label();
            title.Text = "只狼模组启动器";
            title.Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(28, 30, 34);
            title.AutoSize = true;
            title.Location = new Point(20, 16);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "开关直接读写 " + System.IO.Path.GetFileName(_profilePath) + "，改完自动保存 · 拖入 mod 文件夹 / .zip 添加";
            sub.Font = new Font("Microsoft YaHei UI", 8.5f);
            sub.ForeColor = Ui.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(22, 50);
            Controls.Add(sub);

            _summary = new Label();
            _summary.Font = new Font("Microsoft YaHei UI", 8.5f);
            _summary.ForeColor = Ui.TextSub;
            _summary.AutoSize = true;
            _summary.Location = new Point(22, 68);
            Controls.Add(_summary);

            // 搜索框：23 个 mod 逐个找太慢，按标题 / 路径 / id 过滤（空格分隔多个词，全中才显示）
            _search = new UiInput();
            _search.SearchIcon = true;
            _search.Cue = "搜索 mod（标题 / 路径）";
            _search.Location = new Point(22, 86);
            _search.Size = new Size((ClientSize.Width - 44) / 2, 30);
            _search.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            Controls.Add(_search);

            _search.TextChanged += delegate
            {
                _list.Filter = _search.Text;
                RefreshSummary();
            };

            _list = new ModList();
            _list.Dock = DockStyle.Fill;
            _list.Toggled += delegate
            {
                SaveAll();
                RefreshSummary();
                ShowStatus("已保存到 " + System.IO.Path.GetFileName(_profilePath));
            };
            _list.OrderChanged += delegate
            {
                SaveAll();
                ApplyOrder();
                LoadProfile();
                Rebind();
                RefreshSummary();
                ShowStatus("顺序已写入 " + System.IO.Path.GetFileName(_profilePath));
            };
            Controls.Add(_list);
            _list.Rebind(_entries);
            _list.FilesDropped += delegate(string[] paths, int at) { ImportDropped(paths, at); };
            _list.RenameRequested += delegate(int idx) { RenameEntry(idx); };
            _list.RevealRequested += delegate(int idx) { RevealEntry(idx); };
            _list.DeleteRequested += delegate(int idx) { DeleteEntry(idx); };
            _list.RestoreLastRequested += delegate { RestoreLastDeleted(); };

            // 拖到标题/底部按钮这些非列表区域也接住，统一当"放到区段末尾"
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

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 86;
            bottom.BackColor = Ui.Page;
            Controls.Add(bottom);

            AccentButton launch = new AccentButton();
            launch.Text = "启动游戏";
            launch.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            launch.Size = new Size(160, 44);
            launch.Location = new Point(0, 4);
            launch.Click += delegate { Launch(); };
            bottom.Controls.Add(launch);
            _launch = launch;

            FlatLink all = new FlatLink();
            all.Text = "全部开启";
            all.Size = new Size(70, 26);
            all.Tag = "link";
            all.Click += delegate { _list.SetAll(true); };
            bottom.Controls.Add(all);

            FlatLink none = new FlatLink();
            none.Text = "全部关闭";
            none.Size = new Size(70, 26);
            none.Tag = "link";
            none.Click += delegate { _list.SetAll(false); };
            bottom.Controls.Add(none);

            FlatLink folder = new FlatLink();
            folder.Text = "打开目录";
            folder.Size = new Size(70, 26);
            folder.Tag = "link";
            folder.Click += delegate
            {
                Process.Start("explorer.exe", "/select,\"" + _profilePath + "\"");
            };
            bottom.Controls.Add(folder);

            // 扫描：natives/ 和 packages/ 下有没有还没登记进清单的目录，列出来让你选。
            FlatLink scan = new FlatLink();
            scan.Text = "扫描新 mod";
            scan.Size = new Size(84, 26);
            scan.Tag = "link";
            scan.Click += delegate { ScanForNewMods(); };
            bottom.Controls.Add(scan);

            // 设置目录：%LOCALAPPDATA%\SekiroTool\模组启动\（ini / 删除记录 / 透明度）
            FlatLink settings = new FlatLink();
            settings.Text = "打开设置目录";
            settings.Size = new Size(100, 26);
            settings.Tag = "link2";
            settings.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + SettingsDir() + "\""); }
                catch (Exception ex) { ShowStatus("打开设置目录失败：" + ex.Message); }
            };
            bottom.Controls.Add(settings);

            _status = new Label();
            _status.Font = new Font("Microsoft YaHei UI", 8.5f);
            _status.ForeColor = Ui.Accent;
            _status.AutoSize = true;
            _status.Location = new Point(2, 56);
            bottom.Controls.Add(_status);

            _bottom = bottom;
            RepositionBottom();
            bottom.Resize += delegate { RepositionBottom(); };

            _flash = new Timer();
            _flash.Interval = 1400;
            _flash.Tick += delegate { _status.Text = ""; _flash.Stop(); };

            // 启动后不退出：留在这里盯游戏进程，游戏关掉再把窗口还回来
            _watch = new Timer();
            _watch.Interval = 1500;
            _watch.Tick += delegate { WatchGame(); };

            LoadBounds();
            RefreshSummary();
            StartDodgeHelper();
        }

        // ---- 垫步/冲刺分离 ahk 联动（2026-12-15）----
        // 启动器启动即拉起 ahk；已在跑则接管（不改它的运行，退出时一样发信号关掉）。
        // 路径：启动器.ini 的 ahk路径=，留空用 mods\垫步Alt冲刺Shift分离_优化版A2.ahk。
        private static string AhkEventName = "Local\\SekiroTool.ExitDodgeHelper";
        private Process _dodgeHelperProc;   // 本启动器拉起的 ahk 进程（换任意脚本也能在退出时直接结束）

        private static string DefaultAhkPath()
        {
            return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),
                "垫步Alt冲刺Shift分离_优化版A2.ahk");
        }

        private void StartDodgeHelper()
        {
            try
            {
                // 退出事件先复位：上次退出的 Set 状态不能让这次刚启动的脚本立刻自杀。
                // CreateEvent 保证事件存在（脚本随后 CreateEvent 会拿到同一个）。
                bool created0;
                using (System.Threading.EventWaitHandle ev0 = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset, AhkEventName, out created0))
                {
                    ev0.Reset();
                }

                string script = string.IsNullOrEmpty(_ahkPath) ? DefaultAhkPath() : _ahkPath;
                if (!File.Exists(script)) return;   // 没有脚本就算了，不影响启动器
                string exe = @"C:\Program Files\AutoHotkey\v2\AutoHotkey64.exe";
                if (!File.Exists(exe)) return;     // 没装 AutoHotkey v2 也不影响

                // 脚本若已在跑（持有 run-event），就不重复拉；接管它，退出时同样发信号关掉。
                // 只 OpenExisting、不创建——创建会残留导致误判。
                bool alreadyRunning;
                try
                {
                    using (System.Threading.EventWaitHandle runEv = System.Threading.EventWaitHandle.OpenExisting("Local\\SekiroTool.DodgeHelperRunning")) { }
                    alreadyRunning = true;
                }
                catch { alreadyRunning = false; }
                if (alreadyRunning) return;

                ProcessStartInfo psi = new ProcessStartInfo(exe, "\"" + script + "\"");
                psi.UseShellExecute = false;
                _dodgeHelperProc = Process.Start(psi);
            }
            catch { }
        }

        private void StopDodgeHelper()
        {
            // 1) 先走旧的具名事件联动：支持该信号的脚本（A2 等）会自己释放按键并退出
            try
            {
                // 发退出信号：脚本 Watchdog（250 ms）检测到后 ReleaseAll() + ExitApp()。
                // 用 OpenExisting —— 不创建，避免脚本没跑时新建一个残留事件。
                // Set 之后轮询等 run-event 消失（脚本退出会关闭它的句柄、事件销毁），
                // 最多约 1.5 s；不在这里 Reset，下次启动 StartDodgeHelper 会 Reset。
                using (System.Threading.EventWaitHandle ev = System.Threading.EventWaitHandle.OpenExisting(AhkEventName))
                {
                    ev.Set();
                }
                for (int i = 0; i < 30; i++)   // 30 × 50 ms = 1.5 s
                {
                    bool stillRunning;
                    try
                    {
                        using (System.Threading.EventWaitHandle runEv2 = System.Threading.EventWaitHandle.OpenExisting("Local\\SekiroTool.DodgeHelperRunning")) { }
                        stillRunning = true;
                    }
                    catch { stillRunning = false; }
                    if (!stillRunning) break;
                    System.Threading.Thread.Sleep(50);
                }
            }
            catch { }

            // 2) 通用兜底：不管 ahk路径= 换成哪个脚本、脚本有没有实现退出事件，
            //    只要是本启动器拉起的进程，关闭窗口时直接结束它，避免残留在后台。
            try
            {
                Process p = _dodgeHelperProc;
                _dodgeHelperProc = null;
                if (p != null)
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.Kill();
                            p.WaitForExit(500);
                        }
                    }
                    catch { }
                    try { p.Dispose(); } catch { }
                }
            }
            catch { }
        }

        private Panel _bottom;
        private AccentButton _launch;      // 启动按钮：游戏跑起来时禁用，回来再放开
        private Timer _watch;              // 轮询 sekiro 进程
        private bool _sawGame;             // 见过游戏进程（防止 me3 还没拉起来就误判已退出）
        private int _watchTicks;
        private Size _lastNormalClient = new Size(470, 540);

        // 右下三个链接跟着窗口宽度走，避免拉大后飘在半空
        private void RepositionBottom()
        {
            if (_bottom == null) return;
            int right = _bottom.ClientSize.Width;
            int y = 12;
            int i = 0;
            for (int k = _bottom.Controls.Count - 1; k >= 0; k--)
            {
                Control c = _bottom.Controls[k];
                if (!"link".Equals(c.Tag)) continue;
                c.Location = new Point(right - 78 - i * 74, y);
                i++;
            }
            // 第二行右侧：打开设置目录（不与第一排的四个链接抢位置）
            for (int k = 0; k < _bottom.Controls.Count; k++)
            {
                Control c = _bottom.Controls[k];
                if ("link2".Equals(c.Tag)) c.Location = new Point(right - c.Width - 4, 56);
            }
        }

        private void Rebind()
        {
            _list.Rebind(_entries);
        }

        // 读 exe 同目录的 透明度.txt：
        //   第一行 = 文字透明度（0.10~1.00，默认 0.80）
        //   第二行 = 背景透明度（0.10~1.00，默认 0.10）
        // 只写一行就只改文字。这是个人偏好文件，不进发行包。
        private static void LoadGhostAlpha()
        {
            try
            {
                string p = Path.Combine(SettingsDir(), "透明度.txt");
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
                if (vals.Count >= 1) Ui.GhostTextAlpha = vals[0];
                if (vals.Count >= 2) Ui.GhostBgAlpha = vals[1];
            }
            catch { }
        }

        // 重新读清单并重建界面。手动改了 .me3、或外部工具写了清单后用。
        private void ReloadProfile(string status)
        {
            try
            {
                LoadProfile();
                Rebind();
                if (_list != null) _list.Filter = _search == null ? "" : _search.Text;
                RefreshSummary();
                ShowStatus(status);
            }
            catch (Exception ex)
            {
                ShowStatus("重新读取失败：" + ex.Message);
            }
        }

        // 扫描 natives/ 和 packages/ 下"磁盘上有、清单里没有"的条目，列出来让用户勾选添加。
        // 目录形状沿用拖放那套判断：有 .dll/.asi = native；有 param/chr/parts… = 资源包。
        private void ScanForNewMods()
        {
            string baseDir = System.IO.Path.GetDirectoryName(_profilePath);
            List<NewEntry> found = new List<NewEntry>();

            // 已登记的条目：natives 的 path 是「目录/文件.dll」两级，packages 是一级目录。
            // 所以不能只比目录名，要同时记「完整相对路径」和「所属目录」，任一命中就算已登记。
            HashSet<string> knownFull = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> knownDir = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModEntry e in _entries)
            {
                if (string.IsNullOrEmpty(e.Path)) continue;
                string p = e.Path.Replace('/', '\\').Trim().ToLowerInvariant();
                knownFull.Add(p);
                int cut = p.LastIndexOf('\\');
                if (cut > 0) knownDir.Add(p.Substring(0, cut));   // natives\修改器
            }

            foreach (string section in new string[] { "natives", "packages" })
            {
                string root = System.IO.Path.Combine(baseDir, section);
                if (!Directory.Exists(root)) continue;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string name = System.IO.Path.GetFileName(dir);
                    if (name.StartsWith(".")) continue;
                    string relDir = (section + "\\" + name).ToLowerInvariant();

                    // 整个目录已登记（packages 的正常形态）→ 跳过
                    if (knownFull.Contains(relDir)) continue;
                    if (!LooksLikeMod(dir)) continue;      // 不像 mod 的目录跳过

                    bool isPackage = false;
                    foreach (string dd in DataDirs)
                        if (Directory.Exists(System.IO.Path.Combine(dir, dd))) { isPackage = true; break; }

                    if (isPackage)
                    {
                        NewEntry n = new NewEntry();
                        n.Section = "packages";
                        n.Title = name;
                        n.Path = section + "/" + name;
                        n.Id = UniqueId(name);
                        found.Add(n);
                    }
                    else
                    {
                        // natives：目录里每个 dll/asi 各算一条，但要跳过已经登记过的那个文件
                        string[] libs = Directory.GetFiles(dir, "*.dll");
                        string[] asis = Directory.GetFiles(dir, "*.asi");
                        List<string> all = new List<string>(libs);
                        all.AddRange(asis);
                        foreach (string lib in all)
                        {
                            string fileName = System.IO.Path.GetFileName(lib);
                            string relFile = (relDir + "\\" + fileName).ToLowerInvariant();
                            if (knownFull.Contains(relFile)) continue;   // 这个 dll 已经在清单里

                            NewEntry n = new NewEntry();
                            n.Section = "natives";
                            n.Title = name + " · " + fileName;
                            n.Path = section + "/" + name + "/" + fileName;
                            n.Id = UniqueId(name + "-" + System.IO.Path.GetFileNameWithoutExtension(lib));
                            found.Add(n);
                        }
                    }
                }
            }

            if (found.Count == 0)
            {
                ShowStatus("扫描完毕：natives / packages 下没有未登记的 mod");
                return;
            }

            using (ScanDialog dlg = new ScanDialog(found))
            {
                PlaceCentered(dlg, this);
                if (dlg.ShowDialog(this) != DialogResult.OK) { ShowStatus("已取消添加"); return; }
                List<NewEntry> picked = dlg.Picked;
                if (picked.Count == 0) { ShowStatus("没有选中任何条目"); return; }
                WriteNewBlocks(picked, -1);
                ReloadProfile("已添加 " + picked.Count + " 个 mod 到清单");
            }
        }

        // ---------- 改名 / 删除（右键菜单） ----------

        // 把对话框居中到 owner 上（照存档管理器第 52 条的教训：显示前就算好位置，
        // 不要用 CenterParent——它会先把窗口按默认位置建出来再挪，首帧会闪一下）
        private static void PlaceCentered(Form dlg, Form owner)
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

        // 打开这个 mod 在磁盘上的位置。
        // packages 下 path 指向目录 → 打开该目录本身（进去就能看到 chr/param 等）；
        // natives 下 path 指向具体 dll → 用 /select, 帮它选中那个文件，
        // 这样两种条目都是"打开后正好停在这个 mod 的文件上"。
        private void RevealEntry(int idx)
        {
            if (idx < 0 || idx >= _entries.Count) return;
            ModEntry e = _entries[idx];
            string title = e.Title == null || e.Title.Length == 0 ? e.Id : e.Title;

            string baseDir = System.IO.Path.GetDirectoryName(_profilePath);
            string rel = e.Path == null ? "" : e.Path.Replace('/', '\\');
            if (rel.Length == 0)
            {
                ShowStatus("「" + title + "」没有登记路径，无法定位");
                return;
            }

            string full;
            try { full = System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, rel)); }
            catch (Exception ex) { ShowStatus("路径无效：" + ex.Message); return; }

            try
            {
                bool isDir = Directory.Exists(full);
                bool isFile = !isDir && File.Exists(full);

                if (isFile)
                {
                    // 文件（natives 的 dll）：打开父目录并选中它
                    Process.Start("explorer.exe", "/select,\"" + full + "\"");
                    ShowStatus("已定位：" + rel);
                }
                else if (isDir)
                {
                    // 目录（packages 的资源包）：直接打开这个目录
                    Process.Start("explorer.exe", "\"" + full + "\"");
                    ShowStatus("已打开：" + rel);
                }
                else
                {
                    // 磁盘上没有：退回到父目录，别让用户点了没反应
                    string parent = System.IO.Path.GetDirectoryName(full);
                    if (parent != null && Directory.Exists(parent))
                    {
                        Process.Start("explorer.exe", "\"" + parent + "\"");
                        ShowStatus("「" + rel + "」不在磁盘上（清单里登记了但找不到），已打开上级目录");
                    }
                    else
                    {
                        ShowStatus("找不到位置：" + rel + "（磁盘上没有，上级目录也不存在）");
                    }
                }
            }
            catch (Exception ex)
            {
                ShowStatus("打开文件位置失败：" + ex.Message);
            }
        }

        // 改名：可以只改标题（清单注释），也可以同时改 id、改文件夹名。
        // 三者关系：path 指向文件夹，id 是 me3 的唯一键，标题只是给人看的注释。
        // 改文件夹名必须同步改 path，否则 me3 找不到文件。
        private void RenameEntry(int idx)
        {
            if (idx < 0 || idx >= _entries.Count) return;
            ModEntry e = _entries[idx];
            string oldTitle = e.Title == null ? "" : e.Title;
            string oldId = e.Id == null ? "" : e.Id;
            string baseDir = System.IO.Path.GetDirectoryName(_profilePath);
            string rel = e.Path == null ? "" : e.Path.Replace('/', '\\');
            string full = rel.Length == 0 ? null : System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, rel));
            string oldFolder = full == null ? "" : System.IO.Path.GetFileName(full);

            using (RenameDialog dlg = new RenameDialog(oldTitle, oldId, oldFolder))
            {
                PlaceCentered(dlg, this);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string newTitle = dlg.TitleValue.Trim();
                string newId = dlg.IdValue.Trim();
                string newFolder = dlg.FolderValue.Trim();
                bool doFolder = dlg.RenameFolder && newFolder.Length > 0 && newFolder != oldFolder;

                if (newTitle.Length == 0) { ShowStatus("标题不能为空，已取消"); return; }
                if (newId.Length == 0) { ShowStatus("id 不能为空，已取消"); return; }

                // id 重复会静默吞掉条目（me3 用 IndexMap 按 id 收集），必须先拦
                if (!string.Equals(newId, oldId, StringComparison.Ordinal))
                {
                    foreach (ModEntry o in _entries)
                    {
                        if (o == e || string.IsNullOrEmpty(o.Id)) continue;
                        if (string.Equals(o.Id.Trim(), newId, StringComparison.OrdinalIgnoreCase))
                        {
                            UiDialog.Info(this, "id 重复", "id「" + newId + "」已被其他条目占用，换一个。");
                            return;
                        }
                    }
                }

                // 改文件夹名：先重命名目录，成功才改清单（失败就什么都不改）
                string newRel = rel;
                if (doFolder)
                {
                    if (full == null || !Directory.Exists(full))
                    {
                        UiDialog.Info(this, "改文件夹名", "找不到文件夹：" + rel);
                        return;
                    }
                    try
                    {
                        string parent = System.IO.Path.GetDirectoryName(full);
                        string dst = System.IO.Path.Combine(parent, newFolder);
                        if (Directory.Exists(dst) || File.Exists(dst))
                        {
                            UiDialog.Info(this, "改文件夹名", "目标文件夹已存在：" + dst + "\n换个名字。");
                            return;
                        }
                        Directory.Move(full, dst);
                        // path 里只替换最后一段，保留原来的分隔符风格
                        int cut = rel.LastIndexOf('\\');
                        newRel = cut >= 0 ? rel.Substring(0, cut + 1) + newFolder : newFolder;
                    }
                    catch (Exception ex)
                    {
                        UiDialog.Error(this, "重命名失败", "重命名失败，清单未改动：" + ex.Message);
                        return;
                    }
                }

                // 改清单：标题行、id 行、path 行
                List<string> lines = new List<string>(_lines);

                int titleLine = -1;
                for (int i = e.BlockStart; i <= e.BlockEnd && i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("#")) { titleLine = i; break; }
                    if (t.StartsWith("[[")) break;
                }
                if (titleLine >= 0) lines[titleLine] = "# " + newTitle;
                else lines.Insert(e.BlockStart, "# " + newTitle);

                for (int i = e.BlockStart; i <= e.BlockEnd && i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("id"))
                    {
                        lines[i] = "id = \"" + EscapeDouble(newId) + "\"";
                    }
                    else if (t.StartsWith("path") && newRel != rel)
                    {
                        lines[i] = "path = '" + EscapeSingle(newRel.Replace('\\', '/')) + "'";
                    }
                }

                File.WriteAllText(_profilePath, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
                LoadProfile();
                Rebind();
                RefreshSummary();

                List<string> done = new List<string>();
                if (newTitle != oldTitle) done.Add("标题");
                if (newId != oldId) done.Add("id");
                if (doFolder) done.Add("文件夹");
                ShowStatus("已修改：" + (done.Count == 0 ? "无变化" : string.Join("、", done.ToArray())));
            }
        }

        // 删除 = 从清单里摘掉整块 + 把磁盘上的目录移进 备份\删除的mod\
        // 绝不直接删目录：mod 动辄几百 MB，删错了没法恢复。
        private void DeleteEntry(int idx)
        {
            if (idx < 0 || idx >= _entries.Count) return;
            ModEntry e = _entries[idx];
            string title = e.Title == null ? e.Id : e.Title;

            // 算出这个条目在磁盘上占的路径（natives 下是单个 dll，packages 下是整个目录）
            string baseDir = System.IO.Path.GetDirectoryName(_profilePath);
            string rel = e.Path == null ? "" : e.Path.Replace('/', '\\');
            string full = rel.Length == 0 ? null : System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, rel));
            bool onDisk = full != null && (Directory.Exists(full) || File.Exists(full));

            string msg = onDisk
                ? "删除「" + title + "」？\n\n文件会移到回收站，清单条目一并移除。"
                : "删除「" + title + "」？\n\n磁盘上没有这个文件，只从清单移除。";
            if (!UiDialog.Confirm(this, "删除模组", msg, "删除", true))
            { ShowStatus("已取消删除"); return; }

            // 1) 先删到回收站。失败就不改清单，保证两边一致。
            if (onDisk)
            {
                try
                {
                    if (!Native.Recycle(full))
                    {
                        UiDialog.Error(this, "删除失败", "删到回收站失败，清单未改动。\n请先关闭占用它的程序。");
                        return;
                    }
                }
                catch (Exception ex)
                {
                    UiDialog.Error(this, "删除失败", "删到回收站出错：" + ex.Message);
                    return;
                }
            }

            // 2) 再摘清单块（从后往前删，索引不串）
            List<string> lines = new List<string>(_lines);
            int from = Math.Max(0, e.BlockStart);
            int to = Math.Min(lines.Count - 1, e.BlockEnd);
            for (int i = to; i >= from; i--) lines.RemoveAt(i);
            // 顺手把紧跟其后的空行也收掉，避免清单里留一串空行
            while (from < lines.Count && lines[from].Trim() == "") lines.RemoveAt(from);

            // 3) 写回清单
            File.WriteAllText(_profilePath, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));

            // 4) 记一笔，供"还原上次删除"用
            if (onDisk) RememberDeleted(title, e.Section, rel, full);

            LoadProfile();
            Rebind();
            RefreshSummary();
            ShowStatus(onDisk
                ? "已删除：" + title + "（右键可「还原删除」）"
                : "已从清单移除：" + title);
        }

        // ---------- 删除记录 / 还原 ----------

        // 启动器状态目录：%LOCALAPPDATA%\SekiroTool\模组启动\
        private static string SettingsDir()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SekiroTool", "模组启动");
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        // 删除记录存放位置：%LOCALAPPDATA%\SekiroTool\模组启动\删除记录.txt。
        // 以前写在 exe 同目录，会把 mods 根目录弄脏；读取/写入都走这里，旧文件在启动时搬过来。
        private static string DeletedLogPath()
        {
            return Path.Combine(SettingsDir(), "删除记录.txt");
        }

        // 把旧版状态文件搬到 %LOCALAPPDATA%\SekiroTool\模组启动\（只搬一次）：
        //   启动器.ini、透明度.txt：从 exe 同目录搬（新位置已有就不动旧文件）
        //   删除记录.txt：从 exe 同目录（老版本）或 SekiroTool\ 顶层（上一版）搬；新位置
        //   已有记录时把旧行并进来（同内容去重）后删掉旧文件。
        // 旧文件不在、或搬不动时什么都不做，下次启动再试。
        private static void MigrateStateFiles()
        {
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SekiroTool");

                // 启动器.ini：新位置没有才搬
                string newIni = Path.Combine(SettingsDir(), "启动器.ini");
                string oldIni = Path.Combine(exeDir, "启动器.ini");
                if (!File.Exists(newIni) && File.Exists(oldIni))
                {
                    try { File.Move(oldIni, newIni); } catch { }
                }

                // 透明度.txt：新位置没有才搬
                string newAlpha = Path.Combine(SettingsDir(), "透明度.txt");
                string oldAlpha = Path.Combine(exeDir, "透明度.txt");
                if (!File.Exists(newAlpha) && File.Exists(oldAlpha))
                {
                    try { File.Move(oldAlpha, newAlpha); } catch { }
                }

                // 删除记录.txt：可能有两个旧位置
                string newLog = DeletedLogPath();
                List<string> lines = new List<string>();
                if (File.Exists(newLog))
                {
                    try { lines.AddRange(File.ReadAllLines(newLog, Encoding.UTF8)); } catch { }
                }
                List<string> oldLogs = new List<string>();
                foreach (string oldLog in new string[]
                {
                    Path.Combine(exeDir, "删除记录.txt"),
                    Path.Combine(root, "删除记录.txt")
                })
                {
                    if (!File.Exists(oldLog)) continue;
                    try
                    {
                        foreach (string ln in File.ReadAllLines(oldLog, Encoding.UTF8))
                        {
                            if (!string.IsNullOrEmpty(ln) && !lines.Contains(ln)) lines.Add(ln);
                        }
                    }
                    catch { }
                    oldLogs.Add(oldLog);
                }
                if (oldLogs.Count > 0)
                {
                    File.WriteAllLines(newLog, lines.ToArray(), new UTF8Encoding(false));
                    // 新文件写成功后再删旧文件
                    foreach (string oldLog in oldLogs) { try { File.Delete(oldLog); } catch { } }
                }
            }
            catch { }   // 搬不动不影响启动，下次再试
        }

        // 记一笔删除，供"还原上次删除"用。存在 %LOCALAPPDATA%\SekiroTool\模组启动\删除记录.txt，
        // 每行：时间|section|相对路径|绝对路径|标题。最多留 20 条。
        private void RememberDeleted(string title, string section, string rel, string full)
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
                keep.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "|" + section + "|" + rel + "|" + full + "|" + title);
                while (keep.Count > 20) keep.RemoveAt(0);
                File.WriteAllLines(logPath, keep.ToArray(), new UTF8Encoding(false));
            }
            catch { }   // 记不上不影响删除本身
        }

        // 从最近删除往回找一条还能还原的，还原文件 + 加回清单
        private void RestoreLastDeleted()
        {
            string logPath = DeletedLogPath();
            if (!File.Exists(logPath)) { ShowStatus("还没有删除记录"); return; }

            string[] all;
            try { all = File.ReadAllLines(logPath, Encoding.UTF8); }
            catch (Exception ex) { ShowStatus("读删除记录失败：" + ex.Message); return; }

            for (int i = all.Length - 1; i >= 0; i--)
            {
                string[] p = all[i].Split('|');
                if (p.Length < 5) continue;
                string section = p[1], rel = p[2], full = p[3], title = p[4];
                if (File.Exists(full) || Directory.Exists(full)) continue;   // 已还原

                if (!UiDialog.Confirm(this, "还原删除",
                    "还原「" + title + "」？\n\n" + rel +
                    "\n会从回收站还原并重新加入清单。", "还原", false))
                { ShowStatus("已取消还原"); return; }

                if (!Native.RestoreFromRecycleBin(full))
                {
                    UiDialog.Error(this, "还原失败", "可能回收站已清空或文件被占用。\n原路径：\n" + full);
                    return;
                }

                // 文件回来了，补清单条目
                NewEntry n = new NewEntry();
                n.Section = section;
                n.Path = rel;
                n.Title = title;
                n.Id = UniqueId(Path.GetFileNameWithoutExtension(rel));
                List<NewEntry> one = new List<NewEntry>();
                one.Add(n);
                WriteNewBlocks(one, -1);

                // 这条记录用掉了，从文件里删掉
                List<string> keep = new List<string>();
                for (int k = 0; k < all.Length; k++) if (k != i) keep.Add(all[k]);
                try { File.WriteAllLines(logPath, keep.ToArray(), new UTF8Encoding(false)); } catch { }

                ReloadProfile("已还原：" + title);
                return;
            }

            ShowStatus("删除记录里没有可还原的条目（都已还原或回收站已清空）");
        }

        // ---------- 窗口习惯记忆 ----------

        private string IniPath()
        {
            return Path.Combine(SettingsDir(), "启动器.ini");
        }

        private void LoadBounds()
        {
            try
            {
                if (!File.Exists(IniPath())) return;
                int w = 0, h = 0, x = int.MinValue, y = int.MinValue, maxed = 0;
                foreach (string line in File.ReadAllLines(IniPath(), Encoding.UTF8))
                {
                    string t = line.Trim();
                    int eq = t.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = t.Substring(0, eq).Trim();
                    string val = t.Substring(eq + 1).Trim();
                    if (key == "me3路径") { _me3Manual = val.Length == 0 ? null : val; continue; }
                    if (key == "ahk路径") { _ahkPath = val.Length == 0 ? null : val; continue; }
                    int v;
                    if (!int.TryParse(val, out v)) continue;
                    if (key == "宽") w = v;
                    else if (key == "高") h = v;
                    else if (key == "左") x = v;
                    else if (key == "上") y = v;
                    else if (key == "最大化") maxed = v;
                }
                if (w >= 430 && h >= 430 && w <= 4000 && h <= 3000) ClientSize = new Size(w, h);
                if (x != int.MinValue && y != int.MinValue)
                {
                    Rectangle r = new Rectangle(x, y, ClientSize.Width, ClientSize.Height);
                    foreach (Screen s in Screen.AllScreens)
                    {
                        Rectangle inter = Rectangle.Intersect(r, s.WorkingArea);
                        if (inter.Width > 120 && inter.Height > 80)
                        {
                            StartPosition = FormStartPosition.Manual;
                            Location = new Point(x, y);
                            break;
                        }
                    }
                }
                if (maxed == 1) WindowState = FormWindowState.Maximized;
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Normal) _lastNormalClient = ClientSize;
        }

        private void SaveBounds()
        {
            try
            {
                // 存客户区尺寸（不是外框）：否则每次"存外框、当客户区还原"会让窗口一轮比一轮大
                int cw = WindowState == FormWindowState.Normal ? ClientSize.Width : _lastNormalClient.Width;
                int ch = WindowState == FormWindowState.Normal ? ClientSize.Height : _lastNormalClient.Height;
                Rectangle rb = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("; 只狼模组启动器 窗口习惯，删掉本文件即恢复默认 470x540");
                sb.AppendLine("; 宽高是客户区尺寸；最大化=1 表示下次也最大化打开");
                sb.AppendLine("宽=" + cw);
                sb.AppendLine("高=" + ch);
                sb.AppendLine("左=" + rb.X);
                sb.AppendLine("上=" + rb.Y);
                sb.AppendLine("最大化=" + (WindowState == FormWindowState.Maximized ? 1 : 0));
                if (!string.IsNullOrEmpty(_me3Manual)) sb.AppendLine("me3路径=" + _me3Manual);
                // 始终写出这一行，让用户看得见、改得动（2026-12-16）。
                // 留空=默认 exe 同目录的垫步/冲刺分离脚本；填错/删文件则静默跳过，不影响启动器。
                sb.AppendLine("; ahk路径= 垫步/冲刺分离脚本；留空=exe 同目录 垫步Alt冲刺Shift分离_优化版A2.ahk");
                sb.AppendLine("ahk路径=" + (string.IsNullOrEmpty(_ahkPath) ? DefaultAhkPath() : _ahkPath));
                File.WriteAllText(IniPath(), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveBounds();
            StopDodgeHelper();   // 通知 ahk 脚本优雅释放按键后退出（2026-12-15）
            base.OnFormClosing(e);
        }

        private string FindProfile()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string found = FindProfileIn(dir);
            if (found != null) return found;
            // 启动器放在 工具\ 之类子目录时，往上一层找
            DirectoryInfo up = Directory.GetParent(dir.TrimEnd('\\'));
            if (up != null) return FindProfileIn(up.FullName);
            return null;
        }

        private string FindProfileIn(string dir)
        {
            // 名字不固定：只狼整合.me3 / 只狼.me3 / 随便什么.me3 都认
            string prefer = System.IO.Path.Combine(dir, "只狼整合.me3");
            if (File.Exists(prefer)) return prefer;
            string prefer2 = System.IO.Path.Combine(dir, "只狼.me3");
            if (File.Exists(prefer2)) return prefer2;
            string[] files = Directory.GetFiles(dir, "*.me3");
            if (files.Length > 0)
            {
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                return files[0];
            }
            return null;
        }

        private void LoadProfile()
        {
            _lines = ReadLinesSmart(_profilePath);
            _entries = Parse(_lines, System.IO.Path.GetDirectoryName(_profilePath));
        }

        // 清单可能是 UTF-8（me3 的要求），也可能被记事本存成 GBK。
        // 先按严格 UTF-8 解，失败再按 GBK 解，避免中文标题变乱码/识别不出。
        private static string[] ReadLinesSmart(string path)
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

        private static string ValueOf(string line)
        {
            int i = line.IndexOf('=');
            return i < 0 ? "" : line.Substring(i + 1).Trim();
        }

        private static string Unquote(string v)
        {
            v = v.Trim();
            if (v.Length >= 2 && (v[0] == '\'' || v[0] == '"') && v[v.Length - 1] == v[0])
                return v.Substring(1, v.Length - 2);
            return v;
        }

        // 没有上方注释时，用“这个 dll 所在的文件夹名”当标题：
        //   natives\血量mod\NumbersMod.dll -> 血量mod
        //   具体数字显示\NumbersMod.dll    -> 具体数字显示   （平铺的中文目录结构）
        //   单独一个 NumbersMod.dll        -> NumbersMod
        private static string NativeTitle(string path)
        {
            string p = (path == null ? "" : path).Replace('\\', '/').Trim();
            p = p.TrimStart('.').TrimStart('/').TrimEnd('/');
            if (p.Length == 0) return "mod";
            // 去掉空段：手写清单里 "a\\b.dll" 这种双反斜杠很常见
            string[] parts = p.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "mod";
            string last = parts[parts.Length - 1];
            string ext = System.IO.Path.GetExtension(last).ToLowerInvariant();
            bool isFile = ext == ".dll" || ext == ".asi";
            if (isFile)
            {
                if (parts.Length >= 2) return parts[parts.Length - 2];
                return System.IO.Path.GetFileNameWithoutExtension(last);
            }
            return last;
        }

        private static List<ModEntry> Parse(string[] lines, string baseDir)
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
                    fallback = System.IO.Path.GetFileName((e.Path == null ? "mod" : e.Path).Replace('\\', '/').TrimEnd('/'));
                }
                else
                {
                    fallback = NativeTitle(e.Path);
                }
                e.Title = cs.Count > 0 ? string.Join(" ", cs.ToArray()) : fallback;

                // 路径存在性检查：中文目录、平铺目录结构都按清单所在目录相对解析
                if (!string.IsNullOrEmpty(e.Path) && !string.IsNullOrEmpty(baseDir))
                {
                    string full = System.IO.Path.Combine(baseDir, e.Path.Replace('/', '\\').TrimStart('\\'));
                    e.FileOk = File.Exists(full) || Directory.Exists(full);
                }
                list.Add(e);
                i = j - 1;
            }
            // 块边界要按"下一条目的块起点"来切：条目体里可能夹着下一条的注释行，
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

        // 按 _entries 的当前顺序重排清单里的整块（含注释），文件头注释保留在最前
        private void ApplyOrder()
        {
            if (_entries.Count == 0) return;
            int first = _lines.Length;
            foreach (ModEntry e in _entries) if (e.BlockStart < first) first = e.BlockStart;
            List<string> outp = new List<string>();
            for (int i = 0; i < first; i++) outp.Add(_lines[i]);
            foreach (ModEntry e in _entries)
            {
                List<string> blk = new List<string>();
                for (int i = e.BlockStart; i <= e.BlockEnd && i < _lines.Length; i++) blk.Add(_lines[i]);
                while (blk.Count > 0 && blk[blk.Count - 1].Trim() == "") blk.RemoveAt(blk.Count - 1);
                outp.AddRange(blk);
                outp.Add("");
            }
            while (outp.Count > 0 && outp[outp.Count - 1].Trim() == "") outp.RemoveAt(outp.Count - 1);
            File.WriteAllText(_profilePath, string.Join("\r\n", outp.ToArray()) + "\r\n", new UTF8Encoding(false));
            _lines = outp.ToArray();
        }

        private void SaveAll()
        {
            List<string> lines = new List<string>(_lines);
            for (int idx = _entries.Count - 1; idx >= 0; idx--)
            {
                ModEntry e = _entries[idx];
                string val = "enabled = " + (e.Enabled ? "true" : "false");
                if (e.EnabledLine >= 0)
                {
                    lines[e.EnabledLine] = val;
                }
                else
                {
                    lines.Insert(e.StartLine + 1, val);
                }
            }
            File.WriteAllText(_profilePath, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));

            _lines = lines.ToArray();
            List<ModEntry> fresh = Parse(_lines, System.IO.Path.GetDirectoryName(_profilePath));
            for (int i = 0; i < _entries.Count && i < fresh.Count; i++)
            {
                _entries[i].StartLine = fresh[i].StartLine;
                _entries[i].EnabledLine = fresh[i].EnabledLine;
            }
        }

        // ================= 第 87 条：拖进来的 mod 自动识别并入库 =================
        // 只认目录形状，不猜文件名：
        //   有 param/chr/parts/event/map/msg… → 资源包（packages）
        //   有 .dll / .asi                     → native（natives）
        // 文件夹原样拷进对应目录，再往清单里补一块 [[natives]] / [[packages]]。

        private static readonly string[] DataDirs = { "param", "chr", "parts", "event", "map", "msg", "script", "action", "sound", "sfx", "mtd", "anim", "menu", "font", "shader" };

        private enum DropKind { Unknown, Native, Package }

        private static DropKind KindOf(string dir, out List<string> dlls)
        {
            dlls = new List<string>();
            if (!Directory.Exists(dir)) return DropKind.Unknown;
            foreach (string d in Directory.GetFiles(dir, "*.dll")) dlls.Add(d);
            foreach (string a in Directory.GetFiles(dir, "*.asi")) dlls.Add(a);
            foreach (string d in DataDirs) if (Directory.Exists(Path.Combine(dir, d))) return DropKind.Package;
            return dlls.Count > 0 ? DropKind.Native : DropKind.Unknown;
        }

        private void ImportDropped(string[] paths, int at)
        {
            if (paths == null || paths.Length == 0) return;
            string baseDir = Path.GetDirectoryName(_profilePath);
            string packagesRoot = Path.Combine(baseDir, "packages");
            string nativesRoot = Path.Combine(baseDir, "natives");
            List<NewEntry> adds = new List<NewEntry>();
            List<string> said = new List<string>();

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
                            temp = Path.Combine(Path.GetTempPath(), "sekiro-launcher-" + Guid.NewGuid().ToString("N"));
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
                            if (!ConfirmReplace(dstDir, baseName, "native")) continue;
                            Directory.CreateDirectory(dstDir);
                            File.Copy(p, Path.Combine(dstDir, Path.GetFileName(p)), true);
                            adds.Add(NewEntryOf("natives", "natives/" + baseName + "/" + Path.GetFileName(p), baseName, baseName));
                            said.Add(Path.GetFileName(p));
                            continue;
                        }
                        else
                        {
                            UiDialog.Info(this, "添加 Mod", "认不出这个文件：" + Path.GetFileName(p) +
                                "\n支持 mod 文件夹、.zip、单个 .dll。");
                            continue;
                        }
                    }
                    if (!Directory.Exists(src))
                    {
                        UiDialog.Info(this, "添加 Mod", "找不到路径：" + p);
                        continue;
                    }

                    List<string> dlls;
                    DropKind kind = KindOf(src, out dlls);
                    label = zipLabel != null ? zipLabel : Path.GetFileName(src.TrimEnd('\\'));
                    if (kind == DropKind.Unknown)
                    {
                        UiDialog.Info(this, "添加 Mod", "认不出 mod 类型：" + label +
                            "\n里面没有资源目录或 .dll。");
                        continue;
                    }

                    if (label.Length == 0) label = "mod";
                    string root = kind == DropKind.Package ? packagesRoot : nativesRoot;
                    string destDir = Path.Combine(root, label);
                    // 拖进来的本来就是 packages\X / natives\X 里的东西：不再拷一遍，只补清单
                    if (!IsSameOrUnder(src, root))
                    {
                        if (!ConfirmReplace(destDir, label, kind == DropKind.Package ? "资源包" : "native")) continue;
                        CopyDir(src, destDir);
                    }
                    else destDir = src;

                    if (kind == DropKind.Package)
                    {
                        adds.Add(NewEntryOf("packages", "packages/" + label, label, label));
                    }
                    else
                    {
                        List<string> got;
                        KindOf(destDir, out got);
                        foreach (string dll in got)
                        {
                            string title = got.Count > 1 ? label + " · " + Path.GetFileNameWithoutExtension(dll) : label;
                            adds.Add(NewEntryOf("natives", "natives/" + label + "/" + Path.GetFileName(dll), label, title));
                        }
                    }
                    said.Add(label);
                }
                catch (Exception ex)
                {
                    UiDialog.Error(this, "添加 Mod", "添加失败：" + ex.Message);
                }
                finally
                {
                    if (temp != null) { try { Directory.Delete(temp, true); } catch { } }
                }
            }

            if (adds.Count == 0) { RefreshSummary(); return; }

            // 清单里已经有同一路径的：不重复加，只把它打开
            List<NewEntry> final = new List<NewEntry>();
            foreach (NewEntry a in adds)
            {
                ModEntry old = FindEntry(a.Section, a.Path);
                if (old != null) { old.Enabled = true; continue; }
                final.Add(a);
            }

            SaveAll();
            DedupeIds(final);
            if (final.Count > 0) WriteNewBlocks(final, at);
            LoadProfile();
            Rebind();
            RefreshSummary();
            string names = string.Join("、", said.ToArray());
            ShowStatus(final.Count > 0
                ? "已添加 " + names + "，已写入 " + Path.GetFileName(_profilePath)
                : "已在列表里，已启用 " + names);
        }

        // 同一次拖进来的多个 dll 会各发一个 id，这里统一去重（清单里已有 + 本次新加）
        private void DedupeIds(List<NewEntry> adds)
        {
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModEntry e in _entries) if (!string.IsNullOrEmpty(e.Id)) used.Add(e.Id.Trim());
            for (int i = 0; i < adds.Count; i++)
            {
                NewEntry a = adds[i];
                string baseId = a.Id;
                int n = 2;
                while (used.Contains(a.Id)) { a.Id = baseId + "-" + n; n++; }
                used.Add(a.Id);
                adds[i] = a;
            }
        }

        private NewEntry NewEntryOf(string section, string relPath, string nameForId, string title)
        {
            NewEntry n = new NewEntry();
            n.Section = section;
            n.Path = relPath;
            n.Id = UniqueId(nameForId);
            n.Title = title;
            return n;
        }

        // me3 的 id 用 ASCII 最稳；中文名取不出字母就退成 mod / mod-2
        // id 直接用文件夹名（2026-12-10 实测：me3 0.13.0 完全支持中文 id，
        // profile show 能正确列出「快速归佛」这种中文 id，所以不必再过滤成 ASCII）。
        // 唯一性靠 used 集合保证：重名才加 -2 / -3 后缀。
        private string UniqueId(string name)
        {
            string baseId = (name ?? "").Trim();
            // 只去掉会让 TOML 引号出问题的字符；中文、空格、括号都保留
            baseId = baseId.Replace("\"", "").Replace("'", "").Replace("\\", "").Replace("/", "").Trim();
            if (baseId.Length == 0) baseId = "mod";

            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModEntry e in _entries) if (!string.IsNullOrEmpty(e.Id)) used.Add(e.Id.Trim());
            string cand = baseId;
            int n = 2;
            while (used.Contains(cand)) { cand = baseId + "-" + n; n++; }
            return cand;
        }

        private ModEntry FindEntry(string section, string relPath)
        {
            string b = (relPath ?? "").Replace('/', '\\').Trim();
            foreach (ModEntry e in _entries)
            {
                if (e.Section != section) continue;
                if (string.Equals((e.Path ?? "").Replace('/', '\\').Trim(), b, StringComparison.OrdinalIgnoreCase))
                    return e;
            }
            return null;
        }

        private void WriteNewBlocks(List<NewEntry> adds, int at)
        {
            string baseDir = Path.GetDirectoryName(_profilePath);
            List<string> lines = new List<string>(_lines);
            int dropAt = at;
            foreach (NewEntry a in adds)
            {
                List<ModEntry> cur = Parse(lines.ToArray(), baseDir);
                int pos = InsertionIndex(cur, lines, a.Section, dropAt);
                dropAt = -1;
                List<string> blk = new List<string>();
                blk.Add("# " + a.Title);
                blk.Add(a.Section == "natives" ? "[[natives]]" : "[[packages]]");
                // 与手写清单同款：enabled → id → path，路径统一用正斜杠（/）。
                // me3 的清单语法要求：path 用单引号、id 用双引号；不加引号 me3 解析不出这个条目。
                blk.Add("enabled = true");
                blk.Add("id = \"" + EscapeDouble(a.Id) + "\"");
                blk.Add("path = '" + EscapeSingle((a.Path ?? "").Replace('\\', '/')) + "'");
                if (pos > 0 && lines[pos - 1].Trim() != "") { lines.Insert(pos, ""); pos++; }
                lines.InsertRange(pos, blk);
                int after = pos + blk.Count;
                if (after < lines.Count && lines[after].Trim() != "") lines.Insert(after, "");
            }
            while (lines.Count > 0 && lines[lines.Count - 1].Trim() == "") lines.RemoveAt(lines.Count - 1);
            File.WriteAllText(_profilePath, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
            _lines = lines.ToArray();
        }

        // 清单里 path 用单引号包，所以路径里的 ' 要处理掉（Windows 路径一般没有，防御性写）
        private static string EscapeSingle(string s)
        {
            if (s == null) return "";
            return s.Replace("'", "");
        }

        // 清单里 id 用双引号包；id 本身只保留 ASCII 字母数字和 - _ ，这里再兜一层
        private static string EscapeDouble(string s)
        {
            if (s == null) return "";
            return s.Replace("\"", "").Replace("\\", "");
        }

        // 落点在某张卡上且同区段 → 插到那张卡前面；否则插到本区段最后一块后面；
        // 本区段还没有条目 → 插到另一区段前面（保住"先 native 后资源包"的观感）
        private static int InsertionIndex(List<ModEntry> entries, List<string> lines, string section, int at)
        {
            if (at >= 0 && at < entries.Count && entries[at].Section == section)
                return entries[at].BlockStart;
            int lastEnd = -1;
            foreach (ModEntry e in entries) if (e.Section == section && e.BlockEnd > lastEnd) lastEnd = e.BlockEnd;
            if (lastEnd >= 0) return Math.Min(lastEnd + 1, lines.Count);
            foreach (ModEntry e in entries) if (e.Section != section) return e.BlockStart;
            return lines.Count;
        }

        private static bool IsSameOrUnder(string path, string root)
        {
            string a = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            string b = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }

        // 压缩包里常见的"套一层同名文件夹"：剥到真正的内容目录。
        // 只在当前目录"还不像 mod"时往下走——否则 chr/param 这种单目录包会被剥穿。
        private static string UnwrapSingleDir(string dir)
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

        private static bool LooksLikeMod(string dir)
        {
            foreach (string d in DataDirs) if (Directory.Exists(Path.Combine(dir, d))) return true;
            return Directory.GetFiles(dir, "*.dll").Length > 0 || Directory.GetFiles(dir, "*.asi").Length > 0;
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(src))
                CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        private bool ConfirmReplace(string destDir, string name, string kind)
        {
            if (!Directory.Exists(destDir) && !File.Exists(destDir)) return true;
            if (!UiDialog.Confirm(this, "添加 Mod",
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
                UiDialog.Error(this, "添加 Mod", "删不掉旧文件：" + ex.Message);
                return false;
            }
            return true;
        }

        private void RefreshSummary()
        {
            int on = 0;
            foreach (ModEntry e in _entries) if (e.Enabled) on++;
            string s = _entries.Count + " 个 mod，当前开启 " + on + " 个";
            if (_list != null && _list.Filter.Length > 0)
                s += "　·　搜索到 " + _list.VisibleCount + " 个";
            _summary.Text = s;
        }

        private void ShowStatus(string s)
        {
            _status.Text = s;
            _flash.Stop();
            _flash.Start();
        }

        // me3.exe 的找法统一在 Me3Find 里，这里只把"用户手动指过的"带进去
        private string Me3Path()
        {
            return Me3Find.Find(_me3Manual);
        }

        // 找不到 me3 时给三条路：手动选 / 去下载 / 取消。选了就记住，下次不再问。
        private string AskForMe3()
        {
            int choice;
            using (Me3MissingDialog dlg = new Me3MissingDialog())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                choice = dlg.Choice;
            }
            if (choice == Me3MissingDialog.DOWNLOAD)
            {
                try { Process.Start("https://github.com/garyttierney/me3/releases/latest"); } catch { }
                return null;
            }
            string picked = PickMe3File();
            if (picked == null) return null;
            _me3Manual = picked;
            SaveBounds();                       // 顺手把 me3路径 写进 启动器.ini
            ShowStatus("已记住 me3 位置");
            return picked;
        }

        private string PickMe3File()
        {
            using (OpenFileDialog f = new OpenFileDialog())
            {
                f.Title = "选择 me3.exe";
                f.Filter = "me3|me3.exe|程序|*.exe";
                f.CheckFileExists = true;
                if (f.ShowDialog(this) != DialogResult.OK) return null;
                string s = f.FileName;
                if (!string.Equals(Path.GetFileName(s), "me3.exe", StringComparison.OrdinalIgnoreCase))
                {
                    if (!UiDialog.Confirm(this, "只狼模组启动器",
                        "选中的不是 me3.exe，仍要使用吗？", "使用", false)) return null;
                }
                return s;
            }
        }

        /// <summary>诊断用：把"找不到 me3"的询问与手动选择跑一遍，返回选到的路径（--ask-me3）</summary>
        public string AskForMe3ForTest()
        {
            return AskForMe3();
        }

        /// <summary>诊断用：打印全部候选与命中结果（--probe-me3）</summary>
        public void ProbeMe3(string logPath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("启动器目录=" + Path.GetDirectoryName(Application.ExecutablePath));
            sb.AppendLine("ini 里的 me3路径=" + (_me3Manual == null ? "(空)" : _me3Manual));
            foreach (string c in Me3Find.Candidates(_me3Manual))
                sb.AppendLine((File.Exists(c) ? "[有] " : "[无] ") + c);
            string hit = Me3Find.Find(_me3Manual);
            sb.AppendLine("PATH=" + (Environment.GetEnvironmentVariable("PATH") == null ? "(空)" : "有值"));
            string ap = Me3Find.FromAppPaths();
            sb.AppendLine("App Paths=" + (ap == null ? "(无)" : ap));
            string reg = Me3Find.FromRegistry();
            sb.AppendLine("注册表=" + (reg == null ? "(无)" : reg));
            string assoc = Me3Find.FromFileAssociation();
            sb.AppendLine("me3.mod-profile 关联=" + (assoc == null ? "(无)" : assoc));
            sb.AppendLine("最终=" + (hit == null ? "(没找到，会弹三键窗)" : hit));
            File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
        }

        private void Launch()
        {
            SaveAll();
            Process[] running = Process.GetProcessesByName("sekiro");
            if (running.Length > 0)
            {
                UiDialog.Info(this, "只狼模组启动器", "游戏已在运行，先关闭再启动。");
                return;
            }
            string me3 = Me3Path();
            if (me3 == null)
            {
                me3 = AskForMe3();
                if (me3 == null) return;
            }
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = me3;
            psi.Arguments = "launch --auto-detect -p \"" + _profilePath + "\"";
            psi.WorkingDirectory = System.IO.Path.GetDirectoryName(me3);
            try
            {
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                UiDialog.Error(this, "只狼模组启动器", "启动 me3 失败：" + ex.Message + "\n" + me3);
                return;
            }

            // 不退出：缩到任务栏盯着 sekiro 进程，游戏关掉后不主动打扰
            _sawGame = false;
            _watchTicks = 0;
            if (_launch != null)
            {
                _launch.Enabled = false;
                _launch.Text = "游戏运行中";
            }
            ShowStatus("已交给 me3 启动，游戏退出后这个窗口会自己回来");
            WindowState = FormWindowState.Minimized;
            _watch.Start();
        }

        private void WatchGame()
        {
            _watchTicks++;
            if (Process.GetProcessesByName("sekiro").Length > 0)
            {
                _sawGame = true;
                return;
            }
            // 刚点完还没起来，先等一会儿；等太久说明启动失败了
            if (!_sawGame && _watchTicks < 40) return;
            _watch.Stop();
            if (_launch != null)
            {
                _launch.Enabled = true;
                _launch.Text = "启动游戏";
            }
            // 不自动弹回窗口：留在任务栏，用户自己点回来
            ShowStatus(_sawGame ? "游戏已退出，可以改配置了" : "没检测到游戏进程，启动可能失败");
        }
    }

    // me3.exe 的查找逻辑（独立出来，方便 --probe-me3 诊断时打印同一份候选列表）
    public static class Me3Find
    {
        /// <summary>
        /// 按"用户指过的 → 启动器旁边 → 官方默认 → Program Files / 各种包管理器 → PATH
        /// → App Paths → 安装器注册表 → .me3 文件关联"逐级找。
        /// 玩家怎么装的都有（官方安装器 / 解压到任意目录 / scoop / choco / 别人帮他装的），
        /// 所以最后两条是"系统自己认为 me3 在哪儿"，能兜住我们猜不到的位置。
        /// </summary>
        public static string Find(string manual)
        {
            if (!string.IsNullOrEmpty(manual) && File.Exists(manual)) return manual;
            foreach (string s in Candidates(manual)) if (File.Exists(s)) return s;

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

        /// <summary>固定候选路径（不含 PATH / 注册表 / 关联），诊断时逐条打印"有/无"</summary>
        public static List<string> Candidates(string manual)
        {
            List<string> list = new List<string>();
            if (!string.IsNullOrEmpty(manual)) list.Add(manual);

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

            list.Add(Path.Combine(la, @"Programs\garyttierney\me3\bin\me3.exe"));   // 官方安装器默认
            list.Add(Path.Combine(pf, @"garyttierney\me3\bin\me3.exe"));
            list.Add(Path.Combine(pf, @"me3\me3.exe"));
            list.Add(Path.Combine(pf86, @"garyttierney\me3\bin\me3.exe"));
            list.Add(Path.Combine(pf86, @"me3\me3.exe"));
            list.Add(Path.Combine(home, @"me3\me3.exe"));
            list.Add(Path.Combine(home, @".me3\bin\me3.exe"));
            list.Add(Path.Combine(la, @"me3\bin\me3.exe"));
            list.Add(Path.Combine(la, @"Programs\me3\bin\me3.exe"));

            // 包管理器 / 绿色版常见落点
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

        /// <summary>标准 App Paths 键（有些安装器/包管理器会写）</summary>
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

        /// <summary>
        /// 注册表 Install_Dir：安装器写的是 HKCU\Software\garyttierney\me3（installer.nsi:214，PRODUCT=garyttierney\me3），
        /// 老版本可能写 Software\me3，两个都试；再不行扫卸载项的 InstallLocation。
        /// </summary>
        public static string FromRegistry()
        {
            RegistryKey[] roots = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine };
            string[] dirKeys = new string[] { @"Software\garyttierney\me3", @"Software\me3",
                                              @"Software\WOW6432Node\garyttierney\me3" };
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

        /// <summary>
        /// 从 .me3 的文件关联反查 me3.exe：官方安装器会写
        /// HKCU\Software\Classes\.me3 → me3.mod-profile → shell\open\command = "…\me3.exe" launch -p "%1"。
        /// 这条能兜住"装在哪儿谁也说不清、但他装完能双击 .me3"的机器。
        /// 只从命令行里取出 exe 路径自己启动，不把启动动作交给系统（避免关联被改成记事本之类）。
        /// </summary>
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

        /// <summary>从 "C:\path\me3.exe" launch -p "%1" 这种命令行里取出 exe 路径</summary>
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

    // 扫描结果小窗：列出"磁盘上有、清单里没有"的 mod，勾选后加入清单
    public class ScanDialog : Form
    {
        private CheckedListBox _box;
        private List<NewEntry> _all;

        public List<NewEntry> Picked
        {
            get
            {
                List<NewEntry> r = new List<NewEntry>();
                for (int i = 0; i < _box.Items.Count; i++)
                    if (_box.GetItemChecked(i)) r.Add(_all[i]);
                return r;
            }
        }

        public ScanDialog(List<NewEntry> items)
        {
            _all = items;
            Text = "只狼模组启动器";
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = true;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(520, 360);
            MinimumSize = new Size(420, 280);
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label head = new Label();
            head.Text = "扫描到 " + items.Count + " 个未登记的 mod";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = true;
            head.Location = new Point(18, 14);
            Controls.Add(head);

            Label tip = new Label();
            tip.Text = "勾选要添加的 mod，点「添加到清单」：";
            tip.ForeColor = Ui.TextSub;
            tip.AutoSize = true;
            tip.Location = new Point(18, 44);
            Controls.Add(tip);

            _box = new CheckedListBox();
            _box.CheckOnClick = true;
            _box.BorderStyle = BorderStyle.FixedSingle;
            _box.BackColor = Color.White;
            _box.Location = new Point(18, 68);
            _box.Size = new Size(ClientSize.Width - 36, ClientSize.Height - 136);
            _box.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _box.Font = new Font("Microsoft YaHei UI", 9f);
            foreach (NewEntry n in items)
            {
                string label = (n.Section == "natives" ? "[DLL] " : "[包] ") + n.Title + "   →  " + n.Path;
                _box.Items.Add(label, true);      // 默认全勾：用户点扫描通常就是要加
            }
            Controls.Add(_box);

            SecondaryButton all = new SecondaryButton();
            all.Text = "全选";
            all.Location = new Point(18, ClientSize.Height - 50);
            all.Size = new Size(64, 32);
            all.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            all.Click += delegate { SetAll(true); };
            Controls.Add(all);

            SecondaryButton none = new SecondaryButton();
            none.Text = "全不选";
            none.Location = new Point(88, ClientSize.Height - 50);
            none.Size = new Size(76, 32);
            none.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            none.Click += delegate { SetAll(false); };
            Controls.Add(none);

            AccentButton ok = new AccentButton();
            ok.Text = "添加到清单";
            ok.BaseColor = Ui.Accent;
            ok.Location = new Point(ClientSize.Width - 18 - 80 - 10 - 110, ClientSize.Height - 50);
            ok.Size = new Size(110, 32);
            ok.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            SecondaryButton cancel = new SecondaryButton();
            cancel.Text = "取消";
            cancel.Location = new Point(ClientSize.Width - 18 - 80, ClientSize.Height - 50);
            cancel.Size = new Size(80, 32);
            cancel.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
        }

        private void SetAll(bool on)
        {
            for (int i = 0; i < _box.Items.Count; i++) _box.SetItemChecked(i, on);
        }
    }

    // 修改名称小窗：标题（清单注释）/ id（me3 唯一键）/ 文件夹名（可选）
    public class RenameDialog : Form
    {
        private UiInput _title;
        private UiInput _id;
        private UiInput _folder;
        private CheckBox _chkFolder;

        public string TitleValue { get { return _title.Text; } }
        public string IdValue { get { return _id.Text; } }
        public string FolderValue { get { return _folder.Text; } }
        public bool RenameFolder { get { return _chkFolder.Checked; } }

        public RenameDialog(string title, string id, string folder)
        {
            Text = "只狼模组启动器";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(440, 324);
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label head = new Label();
            head.Text = "修改名称";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = true;
            head.Location = new Point(20, 14);
            Controls.Add(head);

            Label sub = new Label();
            sub.Text = "只改清单显示；勾选后才会重命名文件夹";
            sub.ForeColor = Ui.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(20, 42);
            Controls.Add(sub);

            Label l1 = new Label();
            l1.Text = "名称（列表显示用）";
            l1.ForeColor = Ui.TextMain;
            l1.AutoSize = true;
            l1.Location = new Point(20, 74);
            Controls.Add(l1);

            _title = new UiInput();
            _title.Text = title == null ? "" : title;
            _title.SetBounds(20, 96, 400, 30);
            Controls.Add(_title);

            Label l2 = new Label();
            l2.Text = "id（me3 唯一键，不能重复）";
            l2.ForeColor = Ui.TextMain;
            l2.AutoSize = true;
            l2.Location = new Point(20, 138);
            Controls.Add(l2);

            _id = new UiInput();
            _id.Text = id == null ? "" : id;
            _id.SetBounds(20, 160, 400, 30);
            Controls.Add(_id);

            _chkFolder = new CheckBox();
            _chkFolder.Text = "同时重命名磁盘文件夹";
            _chkFolder.AutoSize = true;
            _chkFolder.BackColor = Ui.Page;
            _chkFolder.ForeColor = Ui.TextMain;
            _chkFolder.Location = new Point(20, 202);
            _chkFolder.Checked = false;          // 默认不勾：改文件夹风险更高
            Controls.Add(_chkFolder);

            _folder = new UiInput();
            _folder.Text = folder == null ? "" : folder;
            _folder.SetBounds(20, 228, 400, 30);
            _folder.InputEnabled = false;        // 勾了才启用
            Controls.Add(_folder);

            _chkFolder.CheckedChanged += delegate
            {
                _folder.InputEnabled = _chkFolder.Checked;
                if (_chkFolder.Checked) _folder.FocusInput();
            };

            AccentButton ok = new AccentButton();
            ok.Text = "确定";
            ok.BaseColor = Ui.Accent;
            ok.SetBounds(226, 274, 92, 34);
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            SecondaryButton cancel = new SecondaryButton();
            cancel.Text = "取消";
            cancel.SetBounds(328, 274, 92, 34);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { DialogResult = DialogResult.OK; Close(); }
                else if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
        }
    }

    // 找不到 me3 时的三键小窗：手动选 / 去下载 / 取消（跟存档管理器的询问窗一个路子）
    public class Me3MissingDialog : Form
    {
        public const int PICK = 1;
        public const int DOWNLOAD = 2;

        public int Choice;          // 0 取消 / 1 手动选 / 2 去下载

        public Me3MissingDialog()
        {
            Text = "只狼模组启动器";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(470, 168);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label head = new Label();
            head.Text = "没找到 me3.exe";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = false;
            head.Location = new Point(18, 14);
            head.Size = new Size(430, 26);
            Controls.Add(head);

            Label body = new Label();
            body.Text = "me3 是加载 mod 的启动器，装一次即可。\r\n"
                      + "不在默认位置时，手动选择 me3.exe（一般在 …\\me3\\bin\\）。";
            body.ForeColor = Ui.TextSub;
            body.AutoSize = false;
            body.Location = new Point(18, 44);
            body.Size = new Size(434, 46);
            Controls.Add(body);

            AccentButton pick = new AccentButton();
            pick.Text = "手动选择 me3.exe";
            pick.BaseColor = Ui.Accent;
            pick.SetBounds(18, 116, 160, 34);
            pick.Click += delegate { Choice = PICK; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(pick);

            SecondaryButton dl = new SecondaryButton();
            dl.Text = "去下载 me3";
            dl.SetBounds(190, 116, 120, 34);
            dl.Click += delegate { Choice = DOWNLOAD; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(dl);

            SecondaryButton cancel = new SecondaryButton();
            cancel.Text = "取消";
            cancel.SetBounds(322, 116, 80, 34);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 诊断入口（正常双击不走）：--probe-me3 <日志> 打印查找结果；--me3-dialog 只弹那个小窗
            if (args != null && args.Length >= 2 && args[0] == "--probe-me3")
            {
                MainForm mf = new MainForm();
                mf.ProbeMe3(args[1]);
                return;
            }
            if (args != null && args.Length >= 1 && args[0] == "--me3-dialog")
            {
                using (Me3MissingDialog d = new Me3MissingDialog())
                {
                    d.ShowDialog();
                }
                return;
            }
            if (args != null && args.Length >= 2 && args[0] == "--ask-me3")
            {
                // 走真实的"找不到 me3 → 三键窗 → 手动选择 → 记住"整条链路，但不启动游戏
                MainForm mf = new MainForm();
                mf.Show();
                string got = mf.AskForMe3ForTest();
                File.WriteAllText(args[1], "picked=" + (got == null ? "(取消)" : got) + "\r\n", new UTF8Encoding(false));
                mf.Close();
                return;
            }

            // 单实例闸门：两个启动器同时开着会互相踩 启动器.ini（窗口尺寸）和只狼.me3
            // （各自读一份旧清单再写回，后写的把先写的改动抹掉）。放在诊断入口之后，
            // 不影响 --probe-me3 这类测试路径。
            bool createdNew;
            using (System.Threading.Mutex mutex = new System.Threading.Mutex(true, MUTEX_NAME, out createdNew))
            {
                if (!createdNew)
                {
                    ActivateExisting();
                    return;
                }
                Application.Run(new MainForm());
                try { mutex.ReleaseMutex(); } catch { }
            }
        }

        const string MUTEX_NAME = "Global\\SekiroTool.Launcher.SingleInstance";

        // 把已经在跑的那个实例的窗口调到最前（同进程名 + 有可见主窗口）。
        static void ActivateExisting()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("只狼模组启动器"))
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

    // 单实例需要的 Win32 调用（不引第三方库）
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
        // 实测（2026-12-10）：回收站条目的还原动词在中文系统叫「还原(&E)」，
        // 不是「还原」——直接 InvokeVerb("还原") 会静默失败，这就是上一版还原不了的原因。
        // 正确做法：把 Verbs() 列出来，按名字里含"还原"/"Restore"挑一个执行。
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

                    // 0 = 名称, 1 = 原位置
                    string name = (string)bin.GetType().InvokeMember("GetDetailsOf",
                        System.Reflection.BindingFlags.InvokeMethod, null, bin, new object[] { item, 0 });
                    string loc = (string)bin.GetType().InvokeMember("GetDetailsOf",
                        System.Reflection.BindingFlags.InvokeMethod, null, bin, new object[] { item, 1 });
                    if (name == null) continue;
                    if (!string.Equals(name, wantName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (loc != null && !string.Equals(loc.TrimEnd('\\'), wantDir, StringComparison.OrdinalIgnoreCase)) continue;

                    // 找到了：按动词名挑"还原"，不要写死「还原」（中文系统实际是「还原(&E)」）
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
                            if (vn.IndexOf("还原", StringComparison.Ordinal) < 0 &&
                                vn.IndexOf("Restore", StringComparison.OrdinalIgnoreCase) < 0) continue;

                            verb.GetType().InvokeMember("DoIt",
                                System.Reflection.BindingFlags.InvokeMethod, null, verb, null);
                            done = true;
                            break;
                        }
                    }
                    if (!done)
                    {
                        // 兜底：Shell 认 &Restore 这个规范名
                        item.GetType().InvokeMember("InvokeVerb",
                            System.Reflection.BindingFlags.InvokeMethod, null, item, new object[] { "&Restore" });
                    }

                    // 等文件系统落盘（回收站还原是异步的）
                    for (int wait = 0; wait < 40; wait++)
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
}
