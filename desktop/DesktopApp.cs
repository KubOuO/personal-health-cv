using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace HealthCv
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string account = WindowsIdentity.GetCurrent().User.Value;
            bool firstInstance;
            using (var mutex = new Mutex(true, @"Local\PersonalHealthCv-" + account, out firstInstance))
            {
                if (!firstInstance)
                {
                    MessageBox.Show("個人健康 CV 已經開啟。請切換到原本的視窗。", "個人健康 CV");
                    return;
                }
                var store = new Store(Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData), "Personal Health CV", "Profiles"));
                using (var app = new DesktopApp(store)) Application.Run(app);
            }
        }
    }

    internal sealed partial class DesktopApp : Form
    {
        private readonly Store store;
        private readonly string webViewDataFolder;
        private readonly Label title = new Label();
        private readonly Panel content = new Panel();
        private Profile active;
        private DashboardView dashboard;
        private Profile[] profiles = new Profile[0];
        private bool demo;
        private bool runningCommand;
        private string dashboardNotice;
        internal static readonly Color Ink = Color.FromArgb(27, 49, 59);
        internal static readonly Color Petrol = Color.FromArgb(13, 92, 114);
        internal static readonly Color Canvas = Color.FromArgb(242, 246, 248);

        public DesktopApp(Store store, string webViewDataFolder = null)
        {
            this.store = store;
            this.webViewDataFolder = webViewDataFolder;
            Text = "個人健康 CV";
            Font = new Font("Microsoft JhengHei UI", 12F);
            ForeColor = Ink;
            BackColor = Canvas;
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1120, 720);
            MinimumSize = new Size(720, 520);
            title.Dock = DockStyle.Top;
            title.Height = 64;
            title.Padding = new Padding(24, 0, 12, 0);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.BackColor = Color.White;
            title.Font = new Font(Font.FontFamily, 19F, FontStyle.Bold);
            content.Dock = DockStyle.Fill;
            content.Padding = new Padding(24);
            Controls.Add(content);
            Controls.Add(title);
            Load += delegate {
                var work = Screen.FromControl(this).WorkingArea;
                using (var graphics = CreateGraphics())
                {
                    float scale = graphics.DpiX / 96F;
                    MinimumSize = new Size(Math.Min((int)(660 * scale), work.Width), Math.Min((int)(480 * scale), work.Height));
                    Size = new Size(Math.Min((int)(1120 * scale), work.Width), Math.Min((int)(720 * scale), work.Height));
                }
                Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
            };
            Shown += delegate { ShowProfiles(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ai.Dispose();
            base.Dispose(disposing);
        }

        internal static Button Action(string text, EventHandler handler, bool primary = false)
        {
            var button = new Button {
                Text = text, AutoSize = true, MinimumSize = new Size(108, 42),
                Padding = new Padding(8, 0, 8, 0), Margin = new Padding(0, 0, 8, 8),
                BackColor = primary ? Petrol : Color.White, ForeColor = primary ? Color.White : Ink,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = primary ? Petrol : Color.FromArgb(181, 198, 206);
            button.Click += handler;
            return button;
        }

        private void ShowProfiles()
        {
            active = null;
            demo = false;
            personalMasked = false;
            dashboardNotice = null;
            var available = new List<Profile>();
            try
            {
                foreach (var profile in store.List()) available.Add(profile);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "有健康檔案無法開啟。\n" + ex.Message, Text);
            }
            profiles = SortProfiles(available);
            if (dashboard != null)
            {
                dashboard.SelectProfile(profiles, null);
                return;
            }
            ResetContent();
            title.Visible = false;
            content.Padding = Padding.Empty;
            dashboard = new DashboardView(webViewDataFolder) { Dock = DockStyle.Fill };
            dashboard.Command += RunDashboardCommand;
            dashboard.CreateProfile += delegate(string name) {
                if (active != null || runningCommand) return;
                runningCommand = true;
                try
                {
                    string error;
                    if (!CreateHealthProfile(name, out error)) dashboard.SelectProfile(profiles, error);
                }
                finally { runningCommand = false; }
            };
            dashboard.Unavailable += delegate(Exception ex) {
                MessageBox.Show(this, "無法載入桌面介面，將切換成基本檢視。\n" + ex.Message, Text);
                if (active == null) ShowProfileList();
                else ShowTable();
            };
            content.Controls.Add(dashboard);
            dashboard.SelectProfile(profiles, null);
            dashboard.Open();
        }

        private bool CreateHealthProfile(string name, out string error)
        {
            string label = (name ?? "").Trim();
            error = ProfileNameError(label);
            if (error != null) return false;
            var profile = new Profile { Name = label };
            if (!TrySave(profile))
            {
                error = "儲存失敗，請再試一次。";
                return false;
            }
            active = profile;
            ShowDashboard();
            return true;
        }

        private string ProfileNameError(string label, Profile original = null)
        {
            if (label.Length == 0 || label.Length > 80 || label.Any(Char.IsControl))
                return "請輸入 1 到 80 個字的姓名或代稱。";
            if (profiles.Any(p => p != original && String.Equals(p.Name, label, StringComparison.CurrentCultureIgnoreCase)))
                return "已有同名檔案，請換一個代稱。";
            return null;
        }

        private static Profile[] SortProfiles(IEnumerable<Profile> entries)
        {
            return entries.OrderBy(p => p.Name, StringComparer.CurrentCulture).ToArray();
        }

        private void RefreshProfilePicker()
        {
            if (dashboard == null) ShowProfileList();
            else dashboard.SelectProfile(profiles, null);
        }

        private void RenameProfile(Profile profile)
        {
            using (var dialog = CreateDialog("重新命名健康檔案", new Size(540, 245)))
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(20) };
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var name = new TextBox { Text = profile.Name, MaxLength = 80, Dock = DockStyle.Top, AccessibleName = "新的姓名或代稱" };
                var error = new Label { AutoSize = true, ForeColor = Color.Maroon, Padding = new Padding(0, 8, 0, 0) };
                var save = Action("儲存名稱", delegate {
                    string label = name.Text.Trim();
                    error.Text = ProfileNameError(label, profile) ?? "";
                    if (error.Text.Length != 0) { name.Focus(); return; }
                    if (!String.Equals(profile.Name, label, StringComparison.Ordinal))
                    {
                        var renamed = profile.CopyForUpdate();
                        renamed.Name = label;
                        if (!TrySave(renamed)) return;
                        profiles = SortProfiles(profiles.Select(entry => entry == profile ? renamed : entry));
                    }
                    dialog.DialogResult = DialogResult.OK;
                }, true);
                var cancel = Action("取消", delegate { dialog.DialogResult = DialogResult.Cancel; });
                var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
                actions.Controls.Add(save);
                actions.Controls.Add(cancel);
                layout.Controls.Add(new Label { Text = "新的姓名或代稱", AutoSize = true }, 0, 0);
                layout.Controls.Add(name, 0, 1);
                layout.Controls.Add(error, 0, 2);
                layout.Controls.Add(actions, 0, 3);
                dialog.Controls.Add(layout);
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                dialog.Shown += delegate { name.Focus(); name.SelectAll(); };
                if (dialog.ShowDialog(this) == DialogResult.OK) RefreshProfilePicker();
            }
        }

        private void DeleteProfile(Profile profile)
        {
            var answer = MessageBox.Show(this, "要永久刪除「" + profile.Name + "」的健康檔案嗎？\n\n" +
                "這會移除這份健康檔案內的檢查紀錄、原始報告副本、體重與用藥資料。刪除後無法復原。",
                "刪除健康檔案", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            try { store.Delete(profile); }
            catch (IOException) { MessageBox.Show(this, "無法刪除健康檔案。請稍後再試。", Text); return; }
            catch (UnauthorizedAccessException) { MessageBox.Show(this, "無法刪除健康檔案。請確認檔案權限。", Text); return; }
            profiles = profiles.Where(entry => entry != profile).ToArray();
            RefreshProfilePicker();
        }

        private void ShowProfileList()
        {
            title.Visible = true;
            content.Padding = new Padding(24);
            title.Text = "個人健康 CV";
            ResetContent();
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var list = new ListBox { Dock = DockStyle.Fill, DisplayMember = "Name", AccessibleName = "健康檔案" };
            var name = new TextBox { Width = 240, AccessibleName = "姓名或代稱", MaxLength = 80 };
            var open = Action("開啟健康檔案", delegate { OpenSelected(list); }, true);
            list.Items.AddRange(profiles);
            layout.Controls.Add(new Label { Text = "選擇健康檔案", AutoSize = true }, 0, 0);
            layout.Controls.Add(list, 0, 1);
            var rename = Action("重新命名", delegate { if (list.SelectedItem is Profile) RenameProfile((Profile)list.SelectedItem); });
            var delete = Action("刪除", delegate { if (list.SelectedItem is Profile) DeleteProfile((Profile)list.SelectedItem); });
            var manage = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            manage.Controls.AddRange(new Control[] { open, rename, delete });
            layout.Controls.Add(manage, 0, 2);
            open.Enabled = rename.Enabled = delete.Enabled = false;
            list.SelectedIndexChanged += delegate { open.Enabled = rename.Enabled = delete.Enabled = list.SelectedItem != null; };
            list.DoubleClick += delegate { OpenSelected(list); };
            var create = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            create.Controls.Add(new Label { Text = "姓名或代稱", AutoSize = true, Margin = new Padding(0, 6, 8, 0) });
            create.Controls.Add(name);
            create.Controls.Add(Action("建立健康檔案", delegate {
                string error;
                if (!CreateHealthProfile(name.Text, out error))
                {
                    MessageBox.Show(this, error, Text);
                    name.Focus();
                }
            }, list.Items.Count == 0));
#if TRIAL
            create.Controls.Add(Action("開啟示範", delegate { OpenDemo(); }));
#endif
            layout.Controls.Add(create, 0, 3);
            content.Controls.Add(layout);
            if (list.Items.Count == 0) name.Select();
        }

#if TRIAL
        private void OpenDemo()
        {
            using (var stream = DashboardView.OpenResource("HealthCv.DemoReport.csv"))
            using (var bytes = new MemoryStream())
            {
                stream.CopyTo(bytes);
                var sample = ReportImport.ReadBytes("虛構健檢報告.csv", bytes.ToArray());
                active = new Profile {
                    Name = "虛擬患者示範", Summary = "本案例的檢查資料為虛構。",
                    Records = sample.Records, Reports = new List<Report> { sample.Source }
                };
            }
            demo = true;
            ShowDashboard();
        }
#endif

        private void OpenSelected(ListBox list)
        {
            if (list.SelectedItem == null) return;
            active = (Profile)list.SelectedItem;
            ShowDashboard();
        }

        private void ResetContent()
        {
            while (content.Controls.Count > 0) content.Controls[0].Dispose();
            dashboard = null;
        }

        private void ShowDashboard()
        {
            if (dashboard == null) ShowTable();
            else dashboard.Update(active, demo, dashboardNotice, personalMasked);
        }

        private void RunDashboardCommand(string command, int index)
        {
            if (runningCommand) return;
            runningCommand = true;
            try
            {
                if (active == null)
                {
                    if (index >= 0 && index < profiles.Length)
                    {
                        var profile = profiles[index];
                        switch (command)
                        {
                            case "open": active = profile; ShowDashboard(); break;
                            case "rename-profile": RenameProfile(profile); break;
                            case "delete-profile": DeleteProfile(profile); break;
                        }
                    }
#if TRIAL
                    if (command == "demo") OpenDemo();
#endif
                    return;
                }
                switch (command)
                {
                    case "profiles": ShowProfiles(); break;
                    case "print": ShowCv(this, EventArgs.Empty); break;
                    case "import": if (!demo) ImportReports(this, EventArgs.Empty); break;
                    case "ai": if (!demo && !personalMasked) ShowLocalAi(this); break;
                    case "ai-status":
                        if (index >= 0 && index < active.Records.Count) ReviewPendingStatus(active.Records[index]);
                        break;
                    case "add": if (!demo) AddRecord(); break;
                    case "privacy": TogglePersonalPrivacy(); break;
                    case "details": if (!demo && !personalMasked) EditDetails(); break;
                    case "weight": if (!demo && !personalMasked) EditWeight(index); break;
                    case "medication": if (!demo && !personalMasked) EditMedication(index); break;
                    case "record": if (index >= 0 && index < active.Records.Count) OpenRecord(active.Records[index]); break;
                }
            }
            finally { runningCommand = false; }
        }

        private void AddRecord()
        {
            if (Review(null, new List<Record> { new Record { Status = "待確認" } }) == DialogResult.OK)
            {
                dashboardNotice = "已新增檢查紀錄";
                RefreshDashboard();
            }
        }

        private void OpenRecord(Record record)
        {
            var report = active.Reports.Find(r => r.Hash == record.Source);
            if (!demo)
            {
                if (Review(report, new List<Record> { record }, edit: record) == DialogResult.OK)
                {
                    dashboardNotice = "已更新檢查紀錄";
                    RefreshDashboard();
                }
                return;
            }
            using (var dialog = CreateDialog(record.Item, new Size(800, 540)))
            {
                dialog.Controls.Add(ReportText(RecordText(record) +
                    (report == null ? "" : "\r\n\r\n原始報告\r\n" + report.ReadText())));
                dialog.ShowDialog(this);
            }
        }

        private void RefreshDashboard()
        {
            if (dashboard == null) ShowTable();
            else ShowDashboard();
        }

        private void ShowTable()
        {
            title.Text = (personalMasked ? "***" : active.Name) + "｜健康檔案";
            ResetContent();
            title.Visible = true;
            content.Padding = new Padding(24);
            var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8) };
            if (!demo)
            {
                tools.Controls.Add(Action("匯入報告", ImportReports, true));
                tools.Controls.Add(Action("手動新增", delegate { AddRecord(); }));
                if (!personalMasked)
                {
                    tools.Controls.Add(Action("本機 AI", delegate { ShowLocalAi(this); }));
                    tools.Controls.Add(Action("編輯基本資料", delegate { EditDetails(); }));
                    tools.Controls.Add(Action("體重／BMI", delegate { ShowFamilyList(true); }));
                    tools.Controls.Add(Action("用藥紀錄", delegate { ShowFamilyList(false); }));
                }
            }
            tools.Controls.Add(Action(personalMasked ? "顯示個人資料" : "屏蔽個人資料", delegate { TogglePersonalPrivacy(); }));
            tools.Controls.Add(Action("查看醫療 CV", ShowCv, true));
            tools.Controls.Add(Action("切換健康檔案", delegate { ShowProfiles(); }));
            var grid = CreateGrid(true);
            foreach (var record in active.Records.OrderByDescending(r => r.Date))
            {
                int index = grid.Rows.Add(record.Date, record.Item, record.Result, record.Unit,
                    DisplayRange(record), record.Status, record.DisplayCategory());
                grid.Rows[index].Tag = record;
            }
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
            var openReport = Action(demo ? "查看檢查紀錄" : "查看／更正紀錄", delegate {
                var record = grid.CurrentRow == null ? null : (Record)grid.CurrentRow.Tag;
                if (record != null) OpenRecord(record);
            });
            var aiStatus = Action("AI 判讀狀態", delegate {
                if (grid.CurrentRow != null) ReviewPendingStatus((Record)grid.CurrentRow.Tag);
            });
            aiStatus.Visible = !demo && !personalMasked;
            Action toggleReport = delegate {
                var record = grid.CurrentRow == null ? null : grid.CurrentRow.Tag as Record;
                openReport.Enabled = record != null;
                aiStatus.Enabled = record != null && record.NeedsConfirmation;
            };
            grid.SelectionChanged += delegate { toggleReport(); };
            toggleReport();
            var count = new Label {
                Text = active.Records.Count == 0 ? "尚無紀錄。請匯入報告或手動新增。" : active.Records.Count + " 筆檢查紀錄",
                AutoSize = true, Margin = new Padding(8, 9, 0, 0)
            };
            footer.Controls.Add(openReport);
            if (aiStatus.Visible) footer.Controls.Add(aiStatus);
            footer.Controls.Add(count);
            if (!String.IsNullOrWhiteSpace(dashboardNotice))
                footer.Controls.Add(new Label { Text = dashboardNotice, AutoSize = true, Margin = new Padding(8, 9, 0, 0) });
            content.Controls.Add(grid);
            content.Controls.Add(footer);
            content.Controls.Add(tools);
        }

        internal static string DisplayRange(Record record)
        {
            return String.IsNullOrWhiteSpace(record.Range) ? "未提供參考範圍" : record.Range;
        }

        private void ImportReports(object sender, EventArgs args)
        {
            using (var picker = new OpenFileDialog {
                Multiselect = true,
                Title = "選擇一份或多份健檢報告",
                Filter = "健檢報告 (*.csv; *.md; *.markdown; *.txt; *.tsv; *.docx)|*.csv;*.md;*.markdown;*.txt;*.tsv;*.docx" +
                    "|CSV (*.csv)|*.csv|Markdown (*.md; *.markdown)|*.md;*.markdown" +
                    "|文字檔 (*.txt; *.tsv)|*.txt;*.tsv|Word (*.docx)|*.docx|所有檔案 (*.*)|*.*"
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                string[] files = picker.FileNames;
                int imported = 0, skipped = 0, failed = 0;
                for (int i = 0; i < files.Length; i++)
                {
                    string file = files[i];
                    try
                    {
                        var report = ReportImport.Read(file);
                        if (active.Reports.Any(r => r.Hash == report.Source.Hash))
                        {
                            MessageBox.Show(this, report.Source.Name + " 已經匯入此健康檔案。", Text);
                            skipped++;
                            continue;
                        }
                        var decision = Review(report.Source, report.Records, i + 1, files.Length, preview: report.Text);
                        if (decision == DialogResult.OK) imported++;
                        else if (decision == DialogResult.Retry) skipped++;
                        else
                        {
                            skipped += files.Length - i;
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        MessageBox.Show(this, Path.GetFileName(file) + " 無法匯入。\n" + ex.Message, Text);
                    }
                }
                dashboardNotice = "已匯入 " + imported + " 份　｜　略過 " + skipped + " 份　｜　失敗 " + failed + " 份";
                RefreshDashboard();
            }
        }

        private DialogResult Review(Report source, List<Record> proposed, int current = 0, int total = 0,
            Record edit = null, string preview = null)
        {
            bool importing = total > 0;
            bool needsEntries = importing && proposed.Count == 0;
            string heading = edit != null ? "更正檢查紀錄" : source == null ? "手動新增檢查"
                : "核對報告 " + current + " / " + total + "｜" + source.Name;
            using (var dialog = CreateDialog(heading, new Size(1110, 680)))
            {
                if (source != null) dialog.WindowState = FormWindowState.Maximized;
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = source == null ? 1 : 2, RowCount = 3, Padding = new Padding(16) };
                if (source != null) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, source == null ? 100 : 63));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                RichTextBox original = null;
                if (source != null)
                {
                    layout.Controls.Add(new Label { Text = "原始報告文字", AutoSize = true }, 0, 0);
                    original = new RichTextBox {
                        Text = preview ?? source.ReadText(), Dock = DockStyle.Fill, ReadOnly = true,
                        WordWrap = !String.Equals(Path.GetExtension(source.Name), ".csv", StringComparison.OrdinalIgnoreCase),
                        BackColor = Color.White, DetectUrls = false, HideSelection = false, AccessibleName = "原始報告文字"
                    };
                    layout.Controls.Add(original, 0, 1);
                }
                int editColumn = source == null ? 0 : 1;
                var guide = new Label {
                    Text = "日期（YYYY-MM-DD）、檢查項目、結果為必填\n" + (needsEntries
                        ? "未辨識到可帶入的檢查。請對照左側內容填寫，或按「新增一列」。"
                        : (importing ? "已帶入 " + proposed.Count + " 筆，請對照左側原文核對。 " : "") +
                            "黃色欄位需要核對。疑似重複會在確認時逐筆比對。"),
                    AutoSize = true
                };
                layout.Controls.Add(guide, editColumn, 0);
                var grid = CreateGrid(false);
                grid.Columns[2].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                grid.AllowUserToResizeRows = true;
                grid.RowHeadersVisible = true;
                if (needsEntries) AddDraftRow(grid);
                foreach (var record in proposed)
                {
                    int index = grid.Rows.Add(record.Date, record.Item, record.Result, record.Unit, record.Range, record.Status, record.DisplayCategory());
                    var row = grid.Rows[index];
                    if (!ReportImport.HasValidDate(record.Date)) row.Cells[0].Style.BackColor = Color.LemonChiffon;
                    if (String.IsNullOrWhiteSpace(record.Item)) row.Cells[1].Style.BackColor = Color.LemonChiffon;
                    if (String.IsNullOrWhiteSpace(record.Result)) row.Cells[2].Style.BackColor = Color.LemonChiffon;
                    if (String.IsNullOrWhiteSpace(record.Range)) row.Cells[4].Style.BackColor = Color.LemonChiffon;
                    if (record.Status == "待確認") row.Cells[5].Style.BackColor = Color.LemonChiffon;
                    if (edit == null && (active.Records.Any(record.SimilarTo) || proposed.Count(record.SimilarTo) > 1))
                    {
                        row.Cells[1].Style.BackColor = Color.LemonChiffon;
                        row.Cells[1].ToolTipText = "疑似重複";
                    }
                }
                layout.Controls.Add(grid, editColumn, 1);
                var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 12, 0, 0) };
                if (source != null)
                {
                    actions.Controls.Add(Action("另存原始檔", delegate { SaveOriginal(dialog, source); }));
                    if (!personalMasked)
                        actions.Controls.Add(Action("詢問這份報告", delegate {
                            ShowLocalAi(dialog, original.SelectionLength > 0 ? original.SelectedText : original.Text);
                        }));
                }
                actions.Controls.Add(Action(edit == null ? "確認加入" : "儲存更正", delegate {
                    if (!grid.EndEdit()) return;
                    List<Record> confirmed = ReadDraft(dialog, grid, source, edit);
                    if (confirmed == null) return;
                    if (confirmed.Count == 0 && !importing) return;
                    var updated = active.CopyForUpdate();
                    if (edit == null)
                    {
                        updated.Records.AddRange(confirmed);
                        if (source != null) updated.Reports.Add(source);
                    }
                    else updated.Records[updated.Records.IndexOf(edit)] = confirmed[0];
                    if (SaveActive(updated)) dialog.DialogResult = DialogResult.OK;
                }, true));
                if (importing)
                {
                    if (original != null && !personalMasked)
                    {
                        grid.SelectionChanged += delegate { HighlightEvidence(original, grid); };
                        grid.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs args) {
                            if (args.RowIndex < 0 || args.ColumnIndex < 0) return;
                            var row = grid.Rows[args.RowIndex];
                            if (row.Tag is LocalAi.Draft)
                            {
                                row.Cells[args.ColumnIndex].Style.BackColor = Color.Empty;
                                row.Cells[args.ColumnIndex].Style.SelectionBackColor = Color.Empty;
                                row.Cells[args.ColumnIndex].Style.SelectionForeColor = Color.Empty;
                                row.Cells[args.ColumnIndex].ToolTipText = "";
                                HighlightEvidence(original, grid);
                            }
                        };
                        actions.Controls.Add(Action("AI 判讀", delegate {
                            if (!grid.EndEdit()) return;
                            string text = original.SelectionLength > 0 ? original.SelectedText : original.Text;
                            if (String.IsNullOrWhiteSpace(text) || text.Length > LocalAi.MaxReportCharacters)
                            {
                                MessageBox.Show(dialog, "請在左側選取一段報告文字，每次最多 " + LocalAi.MaxReportCharacters + " 字元。", Text);
                                return;
                            }
                            var drafts = RunAiExtraction(dialog, text, source.Hash);
                            if (drafts == null) return;
                            var existing = grid.Rows.Cast<DataGridViewRow>().Where(row =>
                                Cell(row, 0).Length > 0 || Cell(row, 1).Length > 0 || Cell(row, 2).Length > 0 ||
                                Cell(row, 3).Length > 0 || Cell(row, 4).Length > 0 || Cell(row, 6).Length > 0 ||
                                (Cell(row, 5).Length > 0 && Cell(row, 5) != "待確認")).ToList();
                            var additions = drafts.Where(draft => !existing.Any(row =>
                                Cell(row, 0) == draft.Record.Date &&
                                String.Equals(Cell(row, 1), draft.Record.Item, StringComparison.OrdinalIgnoreCase) &&
                                String.Equals(Cell(row, 3), draft.Record.Unit, StringComparison.OrdinalIgnoreCase) &&
                                Cell(row, 2) == draft.Record.Result)).ToList();
                            if (existing.Count + additions.Count > ReportImport.MaxRecords)
                            {
                                MessageBox.Show(dialog, "每份報告最多 1,000 筆紀錄，請移除不需要的列後再判讀。", Text);
                                return;
                            }
                            foreach (var row in grid.Rows.Cast<DataGridViewRow>().Except(existing).ToArray())
                                grid.Rows.Remove(row);
                            int first = grid.Rows.Count;
                            foreach (var draft in additions)
                            {
                                var record = draft.Record;
                                var row = grid.Rows[grid.Rows.Add(record.Date, record.Item, record.Result, record.Unit,
                                    record.Range, record.Status, record.DisplayCategory())];
                                row.Tag = draft;
                                for (int col = 0; col < draft.Evidence.Length; col++)
                                {
                                    if (draft.Evidence[col].Length == 0)
                                    {
                                        if (col != 3) row.Cells[col].Style.BackColor = Color.LemonChiffon;
                                        continue;
                                    }
                                    var cell = row.Cells[col];
                                    cell.Style.BackColor = EvidenceColors[col];
                                    cell.Style.SelectionBackColor = EvidenceColors[col];
                                    cell.Style.SelectionForeColor = Ink;
                                    cell.ToolTipText = draft.Evidence[col];
                                }
                            }
                            guide.Text = additions.Count == 0 ? "AI 已找到相同的草稿。請核對後確認加入。" :
                                "AI 已帶入 " + additions.Count + " 筆。點選欄位可對照左側同色原文，黃色欄位請補正。";
                            if (additions.Count > 0) grid.CurrentCell = grid.Rows[first].Cells[0];
                            HighlightEvidence(original, grid);
                        }));
                    }
                    actions.Controls.Add(Action("新增一列", delegate {
                        if (grid.Rows.Count >= ReportImport.MaxRecords)
                        {
                            MessageBox.Show(dialog, "每份報告最多 1,000 筆紀錄。", Text);
                            return;
                        }
                        if (grid.EndEdit())
                        {
                            AddDraftRow(grid);
                            grid.Focus();
                        }
                    }));
                    var removeRow = Action("移除選取列", delegate {
                        if (grid.CurrentRow == null || !grid.EndEdit()) return;
                        grid.Rows.RemoveAt(grid.CurrentRow.Index);
                        if (grid.Rows.Count == 0) AddDraftRow(grid);
                    });
                    removeRow.Enabled = grid.CurrentRow != null;
                    grid.SelectionChanged += delegate { removeRow.Enabled = grid.CurrentRow != null; };
                    actions.Controls.Add(removeRow);
                    actions.Controls.Add(Action("略過這份", delegate { dialog.DialogResult = DialogResult.Retry; }));
                    dialog.FormClosing += delegate(object sender, FormClosingEventArgs args) {
                        if (dialog.DialogResult == DialogResult.OK || dialog.DialogResult == DialogResult.Retry) return;
                        args.Cancel = MessageBox.Show(dialog, "已確認的報告會保留。要結束這次匯入嗎？", Text,
                            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes;
                        if (!args.Cancel) dialog.DialogResult = DialogResult.Cancel;
                    };
                }
                var cancel = Action(importing ? "結束匯入" : "取消", delegate { dialog.DialogResult = DialogResult.Cancel; });
                actions.Controls.Add(cancel);
                dialog.CancelButton = cancel;
                layout.Controls.Add(actions, 0, 2);
                layout.SetColumnSpan(actions, layout.ColumnCount);
                dialog.Controls.Add(layout);
                return dialog.ShowDialog(this);
            }
        }

        private static void AddDraftRow(DataGridView grid)
        {
            var row = grid.Rows[grid.Rows.Add("", "", "", "", "", "待確認", "")];
            foreach (int index in new[] { 0, 1, 2, 4, 5 })
                row.Cells[index].Style.BackColor = Color.LemonChiffon;
            grid.CurrentCell = row.Cells[0];
        }

        private void SaveOriginal(Form owner, Report source)
        {
            string extension = Path.GetExtension(source.Name);
            using (var picker = new SaveFileDialog {
                Title = "另存原始報告", FileName = source.Name, DefaultExt = extension.TrimStart('.'),
                Filter = "原始報告 (*" + extension + ")|*" + extension
            })
            {
                if (picker.ShowDialog(owner) != DialogResult.OK) return;
                try { File.WriteAllBytes(picker.FileName, Convert.FromBase64String(source.Content)); }
                catch (IOException ex) { MessageBox.Show(owner, "無法另存原始報告。\n" + ex.Message, Text); }
                catch (UnauthorizedAccessException ex) { MessageBox.Show(owner, "無法另存原始報告。\n" + ex.Message, Text); }
            }
        }

        private List<Record> ReadDraft(Form dialog, DataGridView grid, Report source, Record edit)
        {
            var pending = new List<Record>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                var record = new Record {
                    Date = ReportImport.NormalizeDate(Cell(row, 0)), Item = Cell(row, 1), Result = Cell(row, 2),
                    Unit = Cell(row, 3), Range = Cell(row, 4), Status = Cell(row, 5),
                    Source = edit != null ? edit.Source : source == null ? null : source.Hash, Category = Cell(row, 6)
                };
                if (!ReportImport.HasValidDate(record.Date) || record.Item.Length == 0 || record.Result.Length == 0)
                {
                    grid.CurrentCell = row.Cells[!ReportImport.HasValidDate(record.Date) ? 0 : record.Item.Length == 0 ? 1 : 2];
                    MessageBox.Show(dialog, "請補正第 " + (row.Index + 1) + " 列的日期、檢查項目或結果。", Text);
                    return null;
                }
                if (record.Status.Length == 0) record.Status = "待確認";
                pending.Add(record);
            }
            if (edit != null) return pending;

            var confirmed = new List<Record>();
            foreach (var record in pending)
            {
                var matches = active.Records.Concat(confirmed).Where(record.SimilarTo).ToList();
                if (matches.Count > 0)
                {
                    var decision = CompareDuplicate(dialog, matches, record);
                    if (decision == DialogResult.Cancel) return null;
                    if (decision != DialogResult.Yes) continue;
                }
                confirmed.Add(record);
            }
            return confirmed;
        }

        private DialogResult CompareDuplicate(Form owner, List<Record> matches, Record incoming)
        {
            using (var dialog = CreateDialog("核對疑似重複紀錄", new Size(740, 440)))
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(16) };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(new Label { Text = "先前紀錄", AutoSize = true }, 0, 0);
                layout.Controls.Add(new Label { Text = "本次匯入", AutoSize = true }, 1, 0);
                layout.Controls.Add(ReportText(String.Join("\r\n\r\n", matches.Select(RecordText))), 0, 1);
                layout.Controls.Add(ReportText(RecordText(incoming)), 1, 1);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
                buttons.Controls.Add(Action("保留舊紀錄", delegate { dialog.DialogResult = DialogResult.No; }, true));
                buttons.Controls.Add(Action("兩筆都保留", delegate { dialog.DialogResult = DialogResult.Yes; }));
                buttons.Controls.Add(Action("回到核對", delegate { dialog.DialogResult = DialogResult.Cancel; }));
                layout.Controls.Add(buttons, 0, 2);
                layout.SetColumnSpan(buttons, 2);
                dialog.Controls.Add(layout);
                var result = dialog.ShowDialog(owner);
                return result == DialogResult.Yes || result == DialogResult.No ? result : DialogResult.Cancel;
            }
        }

        private static string RecordText(Record record)
        {
            return record.Date + "　" + record.Item + "\r\n" + record.Result + " " + record.Unit +
                "\r\n" + DisplayRange(record) + "\r\n" + record.Status;
        }

        private static string Cell(DataGridViewRow row, int index)
        {
            return (Convert.ToString(row.Cells[index].Value) ?? "").Trim();
        }

        private void ShowCv(object sender, EventArgs args)
        {
            using (var dialog = CreateDialog("列印醫療 CV｜" + active.Name, new Size(1120, 780)))
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(16) };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 335));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var options = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
                var summary = PrintOption("基本健康摘要");
                var alerts = PrintOption("異常、追蹤與待確認");
                var trends = PrintOption("重要數值趨勢");
                var details = PrintOption("基本資料", false);
                var weights = PrintOption("體重／BMI 趨勢", false);
                var medications = PrintOption("目前用藥", false);
                var alertRecords = MedicalCv.AlertRecords(active).ToArray();
                var trendGroups = MedicalCv.TrendGroups(active).ToArray();
                var selectedAlerts = new CheckedListBox { Width = 306, Height = 150, CheckOnClick = true, HorizontalScrollbar = true, AccessibleName = "選擇留意事項" };
                foreach (var record in alertRecords)
                    selectedAlerts.Items.Add(record.Date + "　" + record.Item, true);
                var selectedTrends = new CheckedListBox { Width = 306, Height = 130, CheckOnClick = true, HorizontalScrollbar = true, AccessibleName = "選擇趨勢" };
                foreach (var group in trendGroups)
                    selectedTrends.Items.Add(group.First().Item + "　" + (group.First().Unit ?? ""), true);
                options.Controls.Add(summary);
                options.Controls.Add(details);
                options.Controls.Add(weights);
                options.Controls.Add(medications);
                options.Controls.Add(alerts);
                if (alertRecords.Length > 0) options.Controls.Add(selectedAlerts);
                options.Controls.Add(trends);
                if (trendGroups.Length > 0) options.Controls.Add(selectedTrends);
                var pageStatus = new Label { AutoSize = true, MaximumSize = new Size(300, 0), Margin = new Padding(0, 6, 0, 10) };
                options.Controls.Add(pageStatus);
                MedicalCv cv = null;
                var print = Action("列印／另存 PDF", delegate {
                    try { cv.Print(dialog); }
                    catch (Exception ex)
                    { MessageBox.Show(dialog, "無法列印。請檢查 Windows 印表機或 Microsoft Print to PDF。\n" + ex.Message, Text); }
                }, true);
                options.Controls.Add(print);
                var preview = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
                preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                preview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var turn = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
                int page = 0;
                var pageView = new CvPreviewSurface {
                    Dock = DockStyle.Fill, BackColor = Color.FromArgb(226, 232, 235),
                    AccessibleName = "醫療 CV 列印預覽"
                };
                pageView.Paint += delegate(object previewSender, PaintEventArgs paint) {
                    if (cv == null || pageView.Width <= 0 || pageView.Height <= 0) return;
                    float scale = Math.Min(pageView.Width / 740F, pageView.Height / 1000F);
                    var graphics = paint.Graphics;
                    var saved = graphics.Save();
                    graphics.TranslateTransform((pageView.Width - 740 * scale) / 2, (pageView.Height - 1000 * scale) / 2);
                    graphics.ScaleTransform(scale, scale);
                    graphics.FillRectangle(Brushes.White, 0, 0, 740, 1000);
                    graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    cv.DrawPage(graphics, page);
                    graphics.Restore(saved);
                };
                Button previous = null, next = null;
                var pageLabel = new Label { AutoSize = true, Margin = new Padding(7, 10, 12, 0) };
                Action draw = delegate {
                    page = Math.Min(page, cv.Pages - 1);
                    pageLabel.Text = "第 " + (page + 1) + " / " + cv.Pages + " 頁" + (page >= 2 ? "　超過兩頁" : "");
                    previous.Enabled = page > 0;
                    next.Enabled = page + 1 < cv.Pages;
                    pageView.Invalidate();
                };
                previous = Action("上一頁", delegate { page--; draw(); });
                next = Action("下一頁", delegate { page++; draw(); });
                turn.Controls.Add(previous);
                turn.Controls.Add(pageLabel);
                turn.Controls.Add(next);
                preview.Controls.Add(turn, 0, 0);
                preview.Controls.Add(pageView, 0, 1);
                Action update = delegate {
                    var includedAlerts = new HashSet<Record>(selectedAlerts.CheckedIndices.Cast<int>().Select(i => alertRecords[i]));
                    var includedTrends = new HashSet<string>(selectedTrends.CheckedIndices.Cast<int>().Select(i => trendGroups[i].Key),
                        StringComparer.OrdinalIgnoreCase);
                    cv = new MedicalCv(active, summary.Checked, alerts.Checked, trends.Checked, includedAlerts, includedTrends,
                        details.Checked, weights.Checked, medications.Checked);
                    pageStatus.Text = cv.Pages > 2 ? "共 " + cv.Pages + " 頁。可精簡內容，或照目前的頁數完整列印。" : "共 " + cv.Pages + " 頁";
                    pageStatus.ForeColor = cv.Pages > 2 ? Color.SaddleBrown : Ink;
                    selectedAlerts.Enabled = alerts.Checked;
                    selectedTrends.Enabled = trends.Checked;
                    print.Enabled = summary.Checked || details.Checked || weights.Checked || medications.Checked ||
                        alerts.Checked || trends.Checked;
                    draw();
                };
                foreach (var option in new[] { summary, alerts, trends, details, weights, medications })
                    option.CheckedChanged += delegate { update(); };
                foreach (var list in new[] { selectedAlerts, selectedTrends })
                    list.ItemCheck += delegate { dialog.BeginInvoke((MethodInvoker)delegate { if (!dialog.IsDisposed) update(); }); };
                layout.Controls.Add(options, 0, 0);
                layout.Controls.Add(preview, 1, 0);
                dialog.Controls.Add(layout);
                update();
                dialog.ShowDialog(this);
            }
        }

        private sealed class CvPreviewSurface : Panel
        {
            public CvPreviewSurface()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }

        private static CheckBox PrintOption(string text, bool selected = true)
        {
            return new CheckBox { Text = text, Checked = selected, AutoSize = true, Margin = new Padding(0, 4, 0, 12) };
        }

        private bool TrySave(Profile profile)
        {
            try { store.Save(profile); return true; }
            catch (Exception ex) { MessageBox.Show(this, "無法儲存健康檔案。\n" + ex.Message, Text); return false; }
        }

        private Form CreateDialog(string name, Size size)
        {
            return new Form {
                Text = name, ClientSize = size, StartPosition = FormStartPosition.CenterParent,
                MinimumSize = new Size(Math.Min(size.Width, 680), 300), Font = Font,
                ForeColor = Ink, BackColor = Canvas, ShowInTaskbar = false, MinimizeBox = false,
                AutoScaleMode = AutoScaleMode.Dpi
            };
        }

        private static TextBox ReportText(string value)
        {
            return new TextBox {
                Text = value.Replace("\r\n", "\n").Replace("\n", "\r\n"), Dock = DockStyle.Fill,
                ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                BackColor = Color.White, AccessibleName = "報告內容"
            };
        }

        private static DataGridView CreateGrid(bool readOnly)
        {
            var grid = new DataGridView {
                Dock = DockStyle.Fill, BackgroundColor = Color.White, ReadOnly = readOnly,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false,
                ColumnHeadersHeight = 40, SelectionMode = readOnly ? DataGridViewSelectionMode.FullRowSelect : DataGridViewSelectionMode.CellSelect,
                MultiSelect = false, AccessibleName = readOnly ? "檢查紀錄" : "核對檢查資料"
            };
            grid.RowTemplate.Height = 36;
            string[] columns = { "日期", "檢查項目", "結果", "單位", "參考範圍", "狀態", "類別" };
            float[] weights = { 110, 140, 190, 85, 130, 95, 95 };
            int[] minima = { 100, 96, 112, 65, 94, 74, 74 };
            for (int i = 0; i < columns.Length; i++)
            {
                grid.Columns.Add(new DataGridViewTextBoxColumn {
                    Name = "record" + i, HeaderText = columns[i], FillWeight = weights[i], MinimumWidth = minima[i],
                    SortMode = DataGridViewColumnSortMode.NotSortable
                });
            }
            return grid;
        }
    }
}
