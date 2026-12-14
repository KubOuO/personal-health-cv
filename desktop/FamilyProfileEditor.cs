using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace HealthCv
{
    internal sealed partial class DesktopApp
    {
        private bool personalMasked;

        private bool SaveActive(Profile updated)
        {
            if (!TrySave(updated)) return false;
            active = updated;
            return true;
        }

        private void TogglePersonalPrivacy()
        {
            personalMasked = !personalMasked;
            RefreshDashboard();
        }

        private void EditDetails()
        {
            var details = active.Details;
            EditFamilyFields("編輯基本資料",
                new[] { "出生年份（西元）", "性別", "目前身高（cm）", "血型", "過敏史", "慢性病／重大病史", "家族病史", "健康摘要" },
                new[] { details.BirthYear.ToString(), details.Sex, details.HeightCm.ToString(), details.BloodType,
                    details.Allergies, details.MedicalHistory, details.FamilyHistory, active.Summary },
                4, values => {
                    int year = 0;
                    decimal height = 0;
                    if (values[0].Length > 0 && (!Int32.TryParse(values[0], out year) || year < 1 || year > DateTime.Today.Year))
                        return "請輸入有效的西元出生年份。";
                    if (values[2].Length > 0 && !PositiveNumber(values[2], out height))
                        return "身高請輸入大於零的公分數值。";
                    var updated = active.CopyForUpdate();
                    updated.Details = new ProfileDetails {
                        BirthYear = year == 0 ? null : (int?)year, Sex = values[1],
                        HeightCm = height == 0 ? null : (decimal?)height, BloodType = values[3],
                        Allergies = values[4], MedicalHistory = values[5], FamilyHistory = values[6]
                    };
                    updated.Summary = values[7];
                    return SaveActive(updated) ? null : "";
                });
        }

        private void EditWeight(int index, bool refresh = true)
        {
            if (index < -1 || index >= active.Weights.Count) return;
            string today = TodayText();
            var entry = index < 0 ? new WeightEntry { Date = today } : active.Weights[index];
            EditFamilyFields(index < 0 ? "新增體重" : "編輯體重",
                new[] { "日期（YYYY-MM-DD）", "體重（kg）", "備註" },
                new[] { entry.Date, index < 0 ? "" : entry.Kg.ToString(), entry.Notes }, 2, values => {
                    string date = ReportImport.NormalizeDate(values[0]);
                    decimal kg;
                    if (!ReportImport.HasValidDate(date) || String.CompareOrdinal(date, today) > 0)
                        return "請輸入有效且不晚於今天的日期。";
                    if (!PositiveNumber(values[1], out kg)) return "體重請輸入大於零的公斤數值。";
                    var updated = active.CopyForUpdate();
                    var value = new WeightEntry { Date = date, Kg = kg, Notes = values[2] };
                    if (index < 0) updated.Weights.Add(value);
                    else updated.Weights[index] = value;
                    return SaveActive(updated) ? null : "";
                }, index < 0 ? (Func<bool>)null : delegate {
                    var updated = active.CopyForUpdate();
                    updated.Weights.RemoveAt(index);
                    return SaveActive(updated);
                }, refresh);
        }

        private void EditMedication(int index, bool refresh = true)
        {
            if (index < -1 || index >= active.Medications.Count) return;
            var entry = index < 0 ? new MedicationEntry { StartDate = TodayText() } : active.Medications[index];
            EditFamilyFields(index < 0 ? "新增用藥" : "編輯用藥",
                new[] { "藥名", "劑量", "頻率", "用途", "開始日期（YYYY-MM-DD）", "結束日期（留白為持續中）", "醫師姓名", "備註" },
                new[] { entry.Name, entry.Dose, entry.Frequency, entry.Purpose, entry.StartDate, entry.EndDate, entry.Physician, entry.Notes },
                7, values => {
                    string start = ReportImport.NormalizeDate(values[4]), end = ReportImport.NormalizeDate(values[5]);
                    if (values[0].Length == 0) return "請填寫藥名。";
                    if (!ReportImport.HasValidDate(start)) return "請輸入有效的開始日期。";
                    if (end.Length > 0 && (!ReportImport.HasValidDate(end) || String.CompareOrdinal(end, start) < 0))
                        return "結束日期必須有效且不早於開始日期。";
                    var updated = active.CopyForUpdate();
                    var value = new MedicationEntry {
                        Name = values[0], Dose = values[1], Frequency = values[2], Purpose = values[3],
                        StartDate = start, EndDate = end, Physician = values[6], Notes = values[7]
                    };
                    if (index < 0) updated.Medications.Add(value);
                    else updated.Medications[index] = value;
                    return SaveActive(updated) ? null : "";
                }, index < 0 ? (Func<bool>)null : delegate {
                    var updated = active.CopyForUpdate();
                    updated.Medications.RemoveAt(index);
                    return SaveActive(updated);
                }, refresh);
        }

        private static bool PositiveNumber(string text, out decimal number)
        {
            return Decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out number) && number > 0;
        }

        internal static string TodayText()
        {
            return DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        // A null validation result means saved. An empty result means TrySave already displayed the error.
        private void EditFamilyFields(string caption, string[] labels, string[] values, int multilineFrom,
            Func<string[], string> save, Func<bool> delete = null, bool refresh = true)
        {
            using (var dialog = CreateDialog(caption, new Size(720, labels.Length > 3 ? 580 : 310)))
            {
                var fields = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16),
                    ColumnCount = 2, RowCount = labels.Length };
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var inputs = new TextBox[labels.Length];
                for (int i = 0; i < labels.Length; i++)
                {
                    bool multiline = i >= multilineFrom;
                    inputs[i] = new TextBox {
                        Text = values[i] ?? "", Dock = DockStyle.Top, AccessibleName = labels[i], Multiline = multiline,
                        Height = multiline ? 66 : 28, MaxLength = multiline ? 2000 : 200,
                        ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, Margin = new Padding(8, 4, 8, 8)
                    };
                    fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    fields.Controls.Add(new Label { Text = labels[i], AutoSize = true, Margin = new Padding(0, 7, 0, 4) }, 0, i);
                    fields.Controls.Add(inputs[i], 1, i);
                }
                var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(16, 8, 16, 0) };
                var confirm = Action("儲存", delegate {
                    string error = save(inputs.Select(field => field.Text.Trim()).ToArray());
                    if (error == null) dialog.DialogResult = DialogResult.OK;
                    else if (error.Length > 0) MessageBox.Show(dialog, error, caption);
                }, true);
                var cancel = Action("取消", delegate { dialog.DialogResult = DialogResult.Cancel; });
                actions.Controls.Add(confirm);
                actions.Controls.Add(cancel);
                if (delete != null) actions.Controls.Add(Action("刪除這筆", delegate {
                    if (MessageBox.Show(dialog, "確定刪除這筆紀錄？", caption, MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes && delete())
                        dialog.DialogResult = DialogResult.OK;
                }));
                dialog.AcceptButton = confirm;
                dialog.CancelButton = cancel;
                dialog.Controls.Add(fields);
                dialog.Controls.Add(actions);
                if (dialog.ShowDialog(this) == DialogResult.OK && refresh) RefreshDashboard();
            }
        }

        private void ShowFamilyList(bool weights)
        {
            using (var dialog = CreateDialog(weights ? "體重／BMI" : "用藥紀錄", new Size(750, 460)))
            {
                var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
                Action reload = delegate {
                    list.Items.Clear();
                    if (weights)
                        foreach (var entry in active.Weights)
                        {
                            double? bmi = entry.Bmi(active.Details.HeightCm);
                            list.Items.Add(entry.Date + "　" + entry.Kg + " kg" +
                                (bmi.HasValue ? "　BMI " + bmi.Value.ToString("0.0") : "") + "　" + entry.Notes);
                        }
                    else
                        foreach (var entry in active.Medications)
                            list.Items.Add(entry.Name + "　" + entry.StartDate + " ～ " + (entry.EndDate ?? "") +
                                (entry.IsCurrent(TodayText()) ? "　目前用藥" : ""));
                    if (list.Items.Count > 0) list.SelectedIndex = 0;
                };
                Action<int> edit = delegate(int index) {
                    if (weights) EditWeight(index, false);
                    else EditMedication(index, false);
                    reload();
                };
                var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
                actions.Controls.Add(Action(weights ? "新增體重" : "新增用藥", delegate { edit(-1); }, true));
                var editButton = Action("編輯選取紀錄", delegate { if (list.SelectedIndex >= 0) edit(list.SelectedIndex); });
                actions.Controls.Add(editButton);
                if (weights && active.Details.HeightCm.HasValue)
                    dialog.Controls.Add(new Label {
                        Text = "BMI 依目前身高 " + active.Details.HeightCm + " cm 計算。", Dock = DockStyle.Bottom, AutoSize = true
                    });
                list.SelectedIndexChanged += delegate { editButton.Enabled = list.SelectedIndex >= 0; };
                dialog.Controls.Add(list);
                dialog.Controls.Add(actions);
                reload();
                editButton.Enabled = list.SelectedIndex >= 0;
                dialog.ShowDialog(this);
            }
        }
    }
}
