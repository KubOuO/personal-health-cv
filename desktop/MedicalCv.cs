using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace HealthCv
{
    internal sealed class MedicalCv
    {
        private readonly Profile profile;
        private const float ContentTop = 108;
        private const float ContentBottom = 951;
        private readonly List<List<DrawBlock>> pages = new List<List<DrawBlock>>();

        private delegate void Painter(Graphics graphics, float top);

        private sealed class DrawBlock
        {
            public float Top;
            public Painter Draw;
        }

        internal MedicalCv(Profile profile, bool showSummary, bool showAlerts, bool showTrends,
            HashSet<Record> includedAlerts = null, HashSet<string> includedTrends = null,
            bool showDetails = false, bool showWeights = false, bool showMedications = false)
        {
            this.profile = profile;
            pages.Add(new List<DrawBlock>());
            float y = ContentTop;
            Action<float, Painter> add = delegate(float height, Painter painter) {
                if (y + height > ContentBottom)
                {
                    pages.Add(new List<DrawBlock>());
                    y = ContentTop;
                }
                pages.Last().Add(new DrawBlock { Top = y, Draw = painter });
                y += height;
            };
            using (var bitmap = new Bitmap(1, 1))
            using (var measure = Graphics.FromImage(bitmap))
            using (var regular = RegularFont())
            {
                Action<string, float> section = delegate(string title, float minimum) {
                    if (y + 32 + minimum > ContentBottom)
                    {
                        pages.Add(new List<DrawBlock>());
                        y = ContentTop;
                    }
                    add(32, delegate(Graphics g, float top) { DrawText(g, title, true, top, 31); });
                };
                Action<string> paragraph = delegate(string value) {
                    foreach (string line in Wrap(measure, regular, value, 720))
                        add(21, delegate(Graphics g, float top) { DrawText(g, line, false, top, 21); });
                    add(12, delegate { });
                };
                Action<string, string, string[], double[]> chart = delegate(string item, string unit, string[] dates, double[] values) {
                    add(195, delegate(Graphics g, float top) {
                        using (var font = RegularFont())
                        using (var bold = HeadingFont())
                        using (var brush = new SolidBrush(DesktopApp.Ink))
                        using (var pen = new Pen(Color.FromArgb(197, 213, 218)))
                            DrawTrend(g, item, unit, dates, values, top, bold, font, brush, pen);
                    });
                };
                if (showDetails)
                {
                    var fields = profile.Details.DisplayFields(DateTime.Today.Year).ToArray();
                    if (fields.Length > 0)
                    {
                        section("基本資料", 21);
                        foreach (var field in fields) paragraph(field.Key + "　" + field.Value);
                    }
                }
                if (showSummary)
                {
                    section("健康摘要", 21);
                    paragraph(String.IsNullOrWhiteSpace(profile.Summary) ? "尚未填寫" : profile.Summary);
                }
                if (showMedications)
                {
                    string today = DesktopApp.TodayText();
                    var medications = profile.Medications.Where(entry => entry.IsCurrent(today))
                        .OrderByDescending(entry => entry.StartDate).ToArray();
                    section("目前用藥", 21);
                    if (medications.Length == 0) paragraph("目前沒有用藥紀錄");
                    foreach (var entry in medications)
                    {
                        paragraph(String.Join("\n", new[] {
                            entry.Name + "　" + entry.StartDate + " ～ " + (String.IsNullOrEmpty(entry.EndDate) ? "持續中" : entry.EndDate),
                            NamedValue("劑量", entry.Dose), NamedValue("頻率", entry.Frequency), NamedValue("用途", entry.Purpose),
                            NamedValue("醫師", entry.Physician), NamedValue("備註", entry.Notes)
                        }.Where(text => text != null)));
                    }
                }
                if (showAlerts)
                {
                    var alerts = AlertRecords(profile).Where(r => includedAlerts == null || includedAlerts.Contains(r)).ToArray();
                    section("異常、追蹤與待確認", alerts.Length == 0 ? 21 : 48);
                    if (alerts.Length == 0) paragraph("沒有選取的異常、追蹤或待確認紀錄");
                    foreach (var record in alerts)
                    {
                        string label = record.Date + "　" + record.Item + "　｜　" + record.Status;
                        var lines = Wrap(measure, regular, label, 720).Concat(Wrap(measure, regular,
                            (record.Result ?? "") + " " + (record.Unit ?? ""), 720)).ToArray();
                        for (int start = 0; start < lines.Length;)
                        {
                            if (y + 48 > ContentBottom)
                            {
                                pages.Add(new List<DrawBlock>());
                                y = ContentTop;
                            }
                            int count = Math.Min(lines.Length - start, (int)((ContentBottom - y - 12) / 21));
                            string[] part = lines.Skip(start).Take(count).ToArray();
                            bool continued = start > 0;
                            add(12 + 21 * count, delegate(Graphics g, float top) {
                                using (var pen = new Pen(Color.FromArgb(197, 213, 218)))
                                    g.DrawLine(pen, 0, top, 740, top);
                                for (int line = 0; line < part.Length; line++)
                                    DrawText(g, (continued && line == 0 ? "（續）" : "") + part[line], false, top + 5 + 21 * line, 21);
                            });
                            start += count;
                        }
                    }
                }
                if (showWeights)
                {
                    var weights = profile.Weights.OrderBy(entry => entry.Date).ToArray();
                    var height = profile.Details.HeightCm;
                    section(height.HasValue ? "體重／BMI" : "體重", weights.Length > 1 ? 228 : 21);
                    if (weights.Length == 0) paragraph("尚無體重紀錄");
                    if (weights.Length == 1)
                    {
                        var entry = weights[0];
                        double? bmi = entry.Bmi(height);
                        paragraph(entry.Date + "　" + entry.Kg + " kg" +
                            (bmi.HasValue ? "　BMI " + bmi.Value.ToString("0.0") + "（依目前身高 " + height + " cm 計算）" : ""));
                    }
                    if (weights.Length > 1)
                    {
                        if (height.HasValue) paragraph("BMI 依目前身高 " + height + " cm 計算。");
                        string[] dates = weights.Select(entry => entry.Date).ToArray();
                        chart("體重", "kg", dates, weights.Select(entry => (double)entry.Kg).ToArray());
                        if (height.HasValue)
                            chart("BMI", "kg/m²", dates, weights.Select(entry => entry.Bmi(height).Value).ToArray());
                    }
                }
                if (showTrends)
                {
                    var trends = TrendGroups(profile).Where(g => includedTrends == null || includedTrends.Contains(g.Key)).ToArray();
                    if (trends.Length > 0 && y > ContentTop)
                    {
                        pages.Add(new List<DrawBlock>());
                        y = ContentTop;
                    }
                    section("重要數值趨勢", trends.Length == 0 ? 21 : 195);
                    if (trends.Length == 0) paragraph("沒有選取可列印的趨勢");
                    foreach (var group in trends)
                    {
                        var records = group.OrderBy(r => r.Date).ToArray();
                        chart(records[0].Item, records[0].Unit, records.Select(r => r.Date).ToArray(),
                            records.Select(r => (double)r.NumericValue().Value).ToArray());
                    }
                }
                if (!showSummary && !showAlerts && !showTrends && !showDetails && !showWeights && !showMedications)
                    paragraph("請選擇要列印的內容");
            }
        }

        internal int Pages { get { return pages.Count; } }

        private static string NamedValue(string label, string value)
        {
            return String.IsNullOrWhiteSpace(value) ? null : label + "　" + value;
        }

        internal static IEnumerable<Record> AlertRecords(Profile profile)
        {
            return profile.Records.Where(r => !String.Equals(r.Status, "正常") &&
                !String.Equals(r.Status, "參考範圍內") && !String.Equals(r.Status, "normal", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.Date);
        }

        internal static IEnumerable<IGrouping<string, Record>> TrendGroups(Profile profile)
        {
            return profile.Records.Where(r => r.NumericValue().HasValue && ReportImport.HasValidDate(r.Date))
                .GroupBy(r => r.Item + "\n" + r.Unit, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Select(r => r.Date).Distinct().Count() >= 2)
                .OrderByDescending(g => g.Max(r => r.Date)).ThenBy(g => g.Key);
        }

        internal void Print(Form owner)
        {
            using (var document = CreatePrintDocument())
            using (var picker = new PrintDialog { Document = document, UseEXDialog = true })
            {
                if (picker.ShowDialog(owner) == DialogResult.OK) document.Print();
            }
        }

        internal PrintDocument CreatePrintDocument()
        {
            var document = new PrintDocument { DocumentName = "個人醫療 CV" };
            document.DefaultPageSettings.Margins = new Margins(45, 45, 45, 45);
            int page = 0;
            document.BeginPrint += delegate { page = 0; };
            document.PrintPage += delegate(object sender, PrintPageEventArgs e) {
                e.Graphics.TranslateTransform(e.MarginBounds.Left, e.MarginBounds.Top);
                float scale = Math.Min(e.MarginBounds.Width / 740F, e.MarginBounds.Height / 1000F);
                e.Graphics.ScaleTransform(scale, scale);
                DrawPage(e.Graphics, page++);
                e.HasMorePages = page < Pages;
            };
            return document;
        }

        private static Font RegularFont()
        {
            return new Font("Microsoft JhengHei UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        private static Font HeadingFont()
        {
            return new Font("Microsoft JhengHei UI", 18, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        private static IEnumerable<string> Wrap(Graphics graphics, Font font, string text, float width)
        {
            foreach (string paragraph in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string rest = paragraph;
                while (rest.Length > 0)
                {
                    int count, lines;
                    using (var format = new StringFormat { FormatFlags = StringFormatFlags.LineLimit })
                        graphics.MeasureString(rest, font, new SizeF(width, 21), format, out count, out lines);
                    count = Math.Max(1, count);
                    if (count < rest.Length && Char.IsHighSurrogate(rest[count - 1])) count++;
                    yield return rest.Substring(0, count);
                    rest = rest.Substring(count);
                }
                if (paragraph.Length == 0) yield return "";
            }
        }

        private static void DrawText(Graphics graphics, string text, bool heading, float top, float height)
        {
            using (var font = heading ? HeadingFont() : RegularFont())
            using (var ink = new SolidBrush(DesktopApp.Ink))
                Write(graphics, text, font, ink, 0, top, 740, height);
        }

        internal void DrawPage(Graphics g, int page)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var regular = RegularFont())
            using (var heading = HeadingFont())
            using (var large = new Font("Microsoft JhengHei UI", 30, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(DesktopApp.Ink))
            using (var line = new Pen(Color.FromArgb(197, 213, 218)))
            {
                Write(g, "個人醫療 CV", large, ink, 0, 0, 740, 44);
                Write(g, profile.Name, heading, ink, 0, 52, 740, 30);
                g.DrawLine(line, 0, 91, 740, 91);
                foreach (var block in pages[page]) block.Draw(g, block.Top);
                Write(g, (page + 1) + " / " + Pages, regular, ink, 678, 976, 62, 24);
            }
        }

        private static void DrawTrend(Graphics g, string item, string unit, string[] dateLabels, double[] values,
            float top, Font heading, Font regular, Brush ink, Pen grid)
        {
            var dates = dateLabels.Select(date => DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray();
            double min = values.Min(), max = values.Max();
            double padding = max == min ? Math.Max(Math.Abs(max) * .1, 0.01) : (max - min) * .12;
            min -= padding;
            max += padding;
            float left = 83, right = 694, y = top + 45, height = 84;
            double days = (dates.Last() - dates.First()).TotalDays;
            var points = values.Select((value, i) => new PointF(
                days == 0 ? (left + right) / 2 : left + (float)((dates[i] - dates[0]).TotalDays / days) * (right - left),
                y + (float)((max - value) / (max - min)) * height)).ToArray();
            Write(g, item + "　" + unit, heading, ink, 0, top, 740, 26);
            for (int i = 0; i < 3; i++)
            {
                float yy = y + height * i / 2;
                g.DrawLine(grid, left, yy, right, yy);
                string tick = (max - (max - min) * i / 2).ToString("G4", CultureInfo.InvariantCulture);
                Write(g, tick, regular, ink, 0, yy - 9, 78, 22);
            }
            g.DrawLine(grid, left, y, left, y + height);
            using (var line = new Pen(DesktopApp.Petrol, 2))
            using (var dot = new SolidBrush(DesktopApp.Petrol))
            {
                g.DrawLines(line, points);
                foreach (var point in points) g.FillEllipse(dot, point.X - 3, point.Y - 3, 6, 6);
            }
            if (days == 0) Write(g, dateLabels[0], regular, ink, (left + right) / 2 - 40, y + height + 11, 120, 22);
            else
            {
                Write(g, dateLabels[0], regular, ink, left, y + height + 11, 120, 22);
                Write(g, dateLabels[dateLabels.Length - 1], regular, ink, right - 85, y + height + 11, 120, 22);
            }
        }

        private static void Write(Graphics g, string text, Font font, Brush ink, float x, float y, float w, float h)
        {
            using (var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit })
                g.DrawString(text, font, ink, new RectangleF(x, y, w, h), format);
        }
    }
}
