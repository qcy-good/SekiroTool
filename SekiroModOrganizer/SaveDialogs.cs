using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 改备注（原存档管理器 NoteDialog）
    class NoteDialog : Form
    {
        UiInput _box;
        string _result;

        public static string Ask(string current, Form owner)
        {
            using (NoteDialog d = new NoteDialog())
            {
                d._box.Text = current == null ? "" : current;
                d._box.SelectAllText();
                UiDialog.PlaceCentered(d, owner);
                if (d.ShowDialog(owner) != DialogResult.OK) return null;
                return d._result;
            }
        }

        public NoteDialog()
        {
            Text = "SekiroModOrganizer";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(430, 164);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label head = new Label();
            head.Text = "修改备注";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = true;
            head.Location = new Point(20, 14);
            Controls.Add(head);

            Label lbl = new Label();
            lbl.Text = "备注（留空＝无备注）";
            lbl.AutoSize = true;
            lbl.ForeColor = Ui.TextSub;
            lbl.Location = new Point(20, 44);
            Controls.Add(lbl);

            _box = new UiInput();
            _box.SetBounds(20, 68, 390, 30);
            Controls.Add(_box);

            AccentButton ok = new AccentButton();
            ok.Text = "确定";
            ok.BaseColor = Ui.Accent;
            ok.SetBounds(216, 112, 92, 34);
            ok.Click += delegate { _result = _box.Text; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            SecondaryButton cancel = new SecondaryButton();
            cancel.Text = "取消";
            cancel.SetBounds(318, 112, 92, 34);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { _result = _box.Text; DialogResult = DialogResult.OK; Close(); }
                else if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
        }
    }

    // 读回前询问：备份并读取 / 直接读取 / 取消（原存档管理器 RestoreDialog）
    class RestoreDialog : Form
    {
        public const int BACKUP = 1;
        public const int DIRECT = 2;

        public int Mode;            // 0 取消 / 1 备份并读取 / 2 直接读取

        public RestoreDialog(DateTime when, string note, string folder)
            : this(when, note, folder, false, "双档") { }

        public RestoreDialog(DateTime when, string note, string folder, bool isAuto)
            : this(when, note, folder, isAuto, "双档") { }

        // isAuto=true：自动档本身就是"读取前备份的当前进度"，再备份没意义 → 置灰
        public RestoreDialog(DateTime when, string note, string folder, bool isAuto, string scopeLabel)
        {
            Text = "SekiroModOrganizer";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(440, 192);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label head = new Label();
            head.Text = "读取存档";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = true;
            head.Location = new Point(20, 14);
            Controls.Add(head);

            Label lbl = new Label();
            lbl.AutoSize = false;
            lbl.Location = new Point(20, 46);
            lbl.Size = new Size(400, 20);
            lbl.ForeColor = Ui.TextSub;
            lbl.AutoEllipsis = true;
            lbl.Text = when.ToString("yyyy-MM-dd HH:mm") + "　·　" + (string.IsNullOrEmpty(scopeLabel) ? "双档" : scopeLabel) + "快照　·　" + (string.IsNullOrEmpty(note) ? "无备注" : note);
            Controls.Add(lbl);

            Label q = new Label();
            q.AutoSize = false;
            q.Location = new Point(20, 74);
            q.Size = new Size(400, 40);
            q.ForeColor = Ui.TextMain;
            q.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            q.Text = isAuto
                ? "自动档：读取它不会影响别的档。"
                : "读取前先备份当前进度吗？";
            Controls.Add(q);

            AccentButton b1 = new AccentButton();
            b1.Text = "备份并读取";
            b1.BaseColor = Ui.Accent;
            b1.SetBounds(20, 140, 130, 34);
            b1.Click += delegate { Mode = BACKUP; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(b1);
            if (isAuto) b1.Enabled = false;   // 自动档只读取

            SecondaryButton b2 = new SecondaryButton();
            b2.Text = "直接读取";
            b2.SetBounds(160, 140, 110, 34);
            b2.Click += delegate { Mode = DIRECT; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(b2);

            SecondaryButton b3 = new SecondaryButton();
            b3.Text = "取消";
            b3.SetBounds(328, 140, 92, 34);
            b3.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(b3);

            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
                else if (e.KeyCode == Keys.Enter)
                {
                    if (!isAuto) { Mode = BACKUP; DialogResult = DialogResult.OK; Close(); }
                    else { Mode = DIRECT; DialogResult = DialogResult.OK; Close(); }
                }
            };
        }
    }

    // 回收站快照选择窗（还原删除用；原存档管理器 RecyclePickDialog）
    class RecyclePickDialog : Form
    {
        ListBox _list;
        List<string> _items;
        public string Picked;

        public RecyclePickDialog(List<string> items)
        {
            _items = items;
            Text = "SekiroModOrganizer";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(480, 334);
            BackColor = Ui.Page;
            Font = new Font("Microsoft YaHei UI", 9f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label head = new Label();
            head.Text = "还原删除（" + items.Count + " 份）";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = true;
            head.Location = new Point(20, 14);
            Controls.Add(head);

            Label tip = new Label();
            tip.AutoSize = false;
            tip.Location = new Point(20, 44);
            tip.Size = new Size(440, 20);
            tip.ForeColor = Ui.TextSub;
            tip.Text = "选一份要还原回存档库的快照：";
            Controls.Add(tip);

            _list = new ListBox();
            _list.Location = new Point(20, 68);
            _list.Size = new Size(440, 200);
            _list.IntegralHeight = false;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.BackColor = Color.White;
            _list.Font = new Font("Microsoft YaHei UI", 9f);
            foreach (string x in items) _list.Items.Add(Path.GetFileName(x));
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            _list.DoubleClick += delegate { Accept(); };
            Controls.Add(_list);

            AccentButton ok = new AccentButton();
            ok.Text = "还原";
            ok.BaseColor = Ui.Accent;
            ok.SetBounds(276, 282, 92, 34);
            ok.Click += delegate { Accept(); };
            Controls.Add(ok);

            SecondaryButton cancel = new SecondaryButton();
            cancel.Text = "取消";
            cancel.SetBounds(378, 282, 82, 34);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
        }

        void Accept()
        {
            if (_list.SelectedIndex < 0) return;
            Picked = _items[_list.SelectedIndex];
            DialogResult = DialogResult.OK;
        }
    }
}