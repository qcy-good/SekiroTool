using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SekiroModOrganizer
{
    // 扫描新 mod 的结果窗：勾选要写进清单的条目（默认全勾）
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
            Text = "SekiroModOrganizer";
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
            Text = "SekiroModOrganizer";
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
}