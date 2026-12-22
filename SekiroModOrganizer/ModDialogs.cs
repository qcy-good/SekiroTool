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

    public enum NativeDeleteChoice { Cancel, SingleFile, WholeFolder }

    // 同目录有多条 natives 时的删除范围选择窗：默认安全项「仅删除此 DLL」，
    // 想连整个 mod 文件夹一起清掉时选「删除整个文件夹」。
    public class NativeDeleteDialog : Form
    {
        public NativeDeleteChoice Choice = NativeDeleteChoice.Cancel;

        public NativeDeleteDialog(string title, string fileName, string folderRel, int entryCount)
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

            int pad = 20, w = 520;
            Label head = new Label();
            head.Text = "删除模组";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = false;
            head.Location = new Point(pad, 16);
            head.Size = new Size(w - pad * 2, 26);
            Controls.Add(head);

            string msg =
                "「" + title + "」\n" +
                "文件夹 " + folderRel + " 里共有 " + entryCount + " 条已登记 DLL 条目。\n\n" +
                "请选择删除范围：\n" +
                "· 仅删除此 DLL：只摘掉当前这一条清单；磁盘上只移走 " + fileName + "，同文件夹其他 DLL 和条目保留。\n" +
                "· 删除整个文件夹：把 " + folderRel + " 整个移到回收站，并摘掉全部 " + entryCount + " 条清单条目。";

            Label body = new Label();
            body.Text = msg;
            body.ForeColor = Color.FromArgb(72, 76, 84);
            body.AutoSize = false;
            body.Location = new Point(pad, 48);
            int bodyH = 0;
            string[] lines = msg.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string ln in lines)
            {
                if (ln.Length == 0) { bodyH += 10; continue; }
                Size ls = TextRenderer.MeasureText(ln, body.Font, new Size(w - pad * 2, 2000),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                bodyH += Math.Max(20, ls.Height);
            }
            body.Size = new Size(w - pad * 2, Math.Max(24, bodyH + 8));
            Controls.Add(body);

            int btnH = 34;
            int y = 48 + body.Size.Height + 16;
            int cancelW = 76, singleW = 128, wholeW = 132;
            int xWhole = w - pad - wholeW;
            int xSingle = xWhole - 10 - singleW;
            int xCancel = xSingle - 10 - cancelW;

            SecondaryButton cancel = new SecondaryButton();
            cancel.Text = "取消";
            cancel.SetBounds(xCancel, y, cancelW, btnH);
            cancel.Click += delegate { Choice = NativeDeleteChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AccentButton single = new AccentButton();
            single.Text = "仅删除此 DLL";
            single.BaseColor = Ui.Accent;
            single.SetBounds(xSingle, y, singleW, btnH);
            single.Click += delegate { Choice = NativeDeleteChoice.SingleFile; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(single);

            AccentButton whole = new AccentButton();
            whole.Text = "删除整个文件夹";
            whole.BaseColor = Color.FromArgb(196, 58, 54);
            whole.SetBounds(xWhole, y, wholeW, btnH);
            whole.Click += delegate { Choice = NativeDeleteChoice.WholeFolder; DialogResult = DialogResult.OK; Close(); };
            Controls.Add(whole);

            ClientSize = new Size(w, y + btnH + 18);
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { Choice = NativeDeleteChoice.Cancel; DialogResult = DialogResult.Cancel; Close(); }
                else if (e.KeyCode == Keys.Enter) { Choice = NativeDeleteChoice.SingleFile; DialogResult = DialogResult.OK; Close(); }
            };
        }
    }

    // 修改名称小窗：标题（清单注释）/ id（仅 packages，me3 唯一键）/ 文件夹名（可选）/ DLL 文件名（仅 natives，可选）
    public class RenameDialog : Form
    {
        private UiInput _title;
        private UiInput _id;
        private UiInput _folder;
        private CheckBox _chkFolder;
        private UiInput _dllFile;
        private CheckBox _chkDllFile;

        public string TitleValue { get { return _title.Text; } }
        public string IdValue { get { return _id.Text; } }
        public string FolderValue { get { return _folder.Text; } }
        public bool RenameFolder { get { return _chkFolder.Checked; } }
        public string DllFileValue { get { return _dllFile.Text; } }
        public bool RenameDllFile { get { return _chkDllFile.Checked; } }

        public RenameDialog(string title, string id, string folder)
            : this(title, id, folder, true, false, "", true)
        {
        }

        public RenameDialog(string title, string id, string folder, bool showId)
            : this(title, id, folder, showId, false, "", true)
        {
        }

        public RenameDialog(string title, string id, string folder, bool showId, bool showDllFile,
            string dllFile, bool allowFolderRename)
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

            Label head = new Label();
            head.Text = "修改名称";
            head.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            head.ForeColor = Ui.TextMain;
            head.AutoSize = true;
            head.Location = new Point(20, 14);
            Controls.Add(head);

            Label sub = new Label();
            sub.Text = "只改清单显示；磁盘改名需勾选下方选项";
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
            l2.Visible = showId;
            Controls.Add(l2);

            _id = new UiInput();
            _id.Text = id == null ? "" : id;
            _id.SetBounds(20, 160, 400, 30);
            _id.Visible = showId;
            Controls.Add(_id);

            int nextY = 138;
            if (showId) nextY = 202;

            _chkFolder = new CheckBox();
            _chkFolder.Text = "同时重命名磁盘文件夹";
            _chkFolder.AutoSize = true;
            _chkFolder.BackColor = Ui.Page;
            _chkFolder.ForeColor = Ui.TextMain;
            _chkFolder.Visible = allowFolderRename;
            _chkFolder.Checked = false;          // 默认不勾：磁盘改名风险更高
            Controls.Add(_chkFolder);

            _folder = new UiInput();
            _folder.Text = folder == null ? "" : folder;
            _folder.SetBounds(20, 0, 400, 30);
            _folder.InputEnabled = false;        // 勾了才启用
            _folder.Visible = allowFolderRename;
            Controls.Add(_folder);

            _chkFolder.CheckedChanged += delegate
            {
                _folder.InputEnabled = _chkFolder.Checked;
                if (_chkFolder.Checked) _folder.FocusInput();
            };

            if (allowFolderRename)
            {
                _chkFolder.Location = new Point(20, nextY);
                _folder.SetBounds(20, nextY + 26, 400, 30);
                nextY += 64;
            }

            _chkDllFile = new CheckBox();
            _chkDllFile.Text = "同时重命名 DLL 文件";
            _chkDllFile.AutoSize = true;
            _chkDllFile.BackColor = Ui.Page;
            _chkDllFile.ForeColor = Ui.TextMain;
            _chkDllFile.Visible = showDllFile;
            _chkDllFile.Checked = false;
            Controls.Add(_chkDllFile);

            _dllFile = new UiInput();
            _dllFile.Text = dllFile == null ? "" : dllFile;
            _dllFile.SetBounds(20, 0, 400, 30);
            _dllFile.InputEnabled = false;
            _dllFile.Visible = showDllFile;
            Controls.Add(_dllFile);

            _chkDllFile.CheckedChanged += delegate
            {
                _dllFile.InputEnabled = _chkDllFile.Checked;
                if (_chkDllFile.Checked) _dllFile.FocusInput();
            };

            if (showDllFile)
            {
                _chkDllFile.Location = new Point(20, nextY);
                _dllFile.SetBounds(20, nextY + 26, 400, 30);
                nextY += 64;
            }

            int btnY = nextY + 8;
            AccentButton ok = new AccentButton();
            ok.Text = "确定";
            ok.BaseColor = Ui.Accent;
            ok.SetBounds(226, btnY, 92, 34);
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            SecondaryButton cancel = new SecondaryButton();
            cancel.Text = "取消";
            cancel.SetBounds(328, btnY, 92, 34);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            ClientSize = new Size(440, btnY + 34 + 16);
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { DialogResult = DialogResult.OK; Close(); }
                else if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
        }
    }
}