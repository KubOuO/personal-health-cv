using System;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace HealthCv
{
    internal static class SmokeTest
    {
        [STAThread]
        private static void Main(string[] args)
        {
            var csv = ReportImport.Read(args[0]);
            Require(csv.Records.Count == 7 && csv.Records[1].Result == "103", "CSV rows");
            Require(csv.Source.ReadText().Contains("HbA1c"), "Original report readback");
            Require(ReportImport.NormalizeDate("2026/1/4") == "2026-01-04", "Date normalization");
            Require(!ReportImport.HasValidDate("2026-02-30"), "Invalid date handling");
            Require(csv.Records[0].SimilarTo(new Record { Date = "2024-04-22", Item = "空腹血糖", Unit = "mg/dL" }),
                "Possible duplicate match");
            var word = CheckDocumentImport();
            CheckLocalAiDrafts();
            CheckLocalAiStatus();

            string root = Path.Combine(Path.GetTempPath(), "healthcv-smoke-" + Guid.NewGuid().ToString("N"));
            var alice = new Profile { Name = "Synthetic profile Alice 337" };
            var bob = new Profile { Name = "Synthetic profile Bob 338" };
            try
            {
                var store = new Store(root);
                alice.Records.AddRange(csv.Records);
                alice.Reports.Add(csv.Source);
                Directory.CreateDirectory(root);
                var oldProfile = new JavaScriptSerializer().Serialize(new {
                    alice.Id, alice.Name, Summary = "Legacy summary", alice.Records, alice.Reports
                });
                File.WriteAllBytes(Path.Combine(root, alice.Id + ".profile"),
                    ProtectedData.Protect(Encoding.UTF8.GetBytes(oldProfile), null, DataProtectionScope.CurrentUser));
                store.Save(bob);
                alice = store.List().Single(profile => profile.Id == alice.Id);
                Require(alice.Details != null && alice.Weights.Count == 0 && alice.Medications.Count == 0 &&
                    alice.Records.Count == 7 && alice.Summary == "Legacy summary", "Legacy profile compatibility");
                alice.Summary = "Synthetic summary";
                alice.Details.HeightCm = 170;
                alice.Details.BirthYear = 1980;
                alice.Weights.Add(new WeightEntry { Date = "2025-06-09", Kg = 68, Notes = "Synthetic weight" });
                alice.Medications.Add(new MedicationEntry { Name = "Synthetic medication", StartDate = "2025-01-01" });
                store.Save(alice);
                var saved = store.List().ToArray();
                var restored = saved.Single(p => p.Id == alice.Id);
                Require(restored.Records.Count == 7 && restored.Reports.Single().Content == csv.Source.Content,
                    "Profile and exact original readback");
                bob.Records.AddRange(word.Records);
                bob.Reports.Add(word.Source);
                store.Save(bob);
                var savedWord = store.List().Single(p => p.Id == bob.Id);
                Require(savedWord.Records.Single().Source == word.Source.Hash &&
                    savedWord.Reports.Single().Content == word.Source.Content &&
                    savedWord.Reports.Single().ReadText() == word.Text, "Word source round trip");
                Require(restored.Summary == alice.Summary, "Profile update");
                Require(saved.Single(p => p.Id == bob.Id).Records.Count == 0, "Profile isolation");
                VerifyFamilyData(store, restored, saved.Single(p => p.Id == bob.Id), word);
                Require(!File.ReadAllText(Path.Combine(root, alice.Id + ".profile")).Contains(alice.Name),
                    "No plaintext profile name on disk");

                var cv = new MedicalCv(restored, true, true, true);
                Require(cv.Pages == 2, "Two-page CV");
                Require(new MedicalCv(saved.Single(p => p.Id == bob.Id), true, true, true).Pages == 1, "One-page empty CV");
                var expanded = new Profile { Name = "Synthetic multi-page CV" };
                expanded.Records.AddRange(Enumerable.Range(0, 48).Select(i => new Record {
                    Date = "2025-06-09", Item = "Synthetic finding " + i, Result = "Long report " + new string('字', 75),
                    Status = "追蹤"
                }));
                expanded.Records.AddRange(csv.Records);
                expanded.Summary = String.Join("\n", Enumerable.Repeat("虛構健康摘要", 55));
                expanded.Details = restored.Details;
                expanded.Weights.AddRange(new[] {
                    new WeightEntry { Date = "2025-06-09", Kg = 68 },
                    new WeightEntry { Date = "2025-06-09", Kg = 71 }
                });
                expanded.Medications.AddRange(Enumerable.Range(1, 16).Select(i => new MedicationEntry {
                    Name = "Synthetic active medication " + i, StartDate = "2025-01-01",
                    Notes = String.Join("\n", Enumerable.Repeat("虛構用藥備註", 4))
                }));
                var full = new MedicalCv(expanded, true, true, true, showDetails: true, showWeights: true, showMedications: true);
                var withoutFamily = new MedicalCv(expanded, true, true, true);
                Require(full.Pages > 2, "Overflow remains printable");
                Require(full.Pages > withoutFamily.Pages, "Additional CV sections are opt-in");
                Require(new MedicalCv(restored, false, false, false, showWeights: true).Pages == 1, "Single measurement CV");
                for (int page = 0; page < full.Pages; page++)
                    using (var bitmap = new Bitmap(740, 1000))
                    using (var graphics = Graphics.FromImage(bitmap))
                        full.DrawPage(graphics, page);
                var selected = new MedicalCv(expanded, false, true, false,
                    new System.Collections.Generic.HashSet<Record>(expanded.Records.Take(2)));
                Require(selected.Pages == 1, "Selecting findings reduces pages");
                if (args.Length > 1)
                {
                    string pdf = Path.GetFullPath(args[1]);
                    if (File.Exists(pdf)) throw new IOException("Test PDF already exists.");
                    using (var print = full.CreatePrintDocument())
                    {
                        print.PrinterSettings.PrinterName = "Microsoft Print to PDF";
                        print.PrinterSettings.PrintToFile = true;
                        print.PrinterSettings.PrintFileName = pdf;
                        print.PrintController = new StandardPrintController();
                        print.Print();
                    }
                    using (var output = File.OpenRead(pdf))
                    using (var reader = new BinaryReader(output))
                        Require(new string(reader.ReadChars(5)) == "%PDF-", "Windows PDF printer");
                    Console.WriteLine("Microsoft Print to PDF passed for " + full.Pages + " pages.");
                }
                Require(restored.Records.Last().DisplayCategory() == "影像檢查", "Legacy record category");
                var resources = typeof(DashboardView).Assembly.GetManifestResourceNames();
                Require(resources.Contains("HealthCv.Dashboard.html"), "Dashboard embedded");
#if TRIAL
                Require(resources.Contains("HealthCv.DemoReport.csv"), "Trial demo embedded");
#else
                Require(!resources.Contains("HealthCv.DemoReport.csv"), "Release excludes demo");
#endif
                for (int page = 0; page < cv.Pages; page++)
                {
                    using (var bitmap = new Bitmap(740, 1000))
                    using (var graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.Clear(Color.White);
                        cv.DrawPage(graphics, page);
                        int ink = Enumerable.Range(0, 74).Count(x => bitmap.GetPixel(x * 10, 91).R < 245);
                        Require(ink >= 50, "CV page rendering");
                    }
                }
                Console.WriteLine("Report import, legacy profiles, DPAPI, family data, BMI, medication dates, and CV rendering passed.");
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    File.Delete(Path.Combine(root, alice.Id + ".profile"));
                    File.Delete(Path.Combine(root, bob.Id + ".profile"));
                    Directory.Delete(root);
                }
            }
        }

        private static void VerifyFamilyData(Store store, Profile restored, Profile other, ReportImport word)
        {
            Require(restored.Details.HeightCm == 170 && restored.Details.BirthYear == 1980 &&
                restored.Weights.Single().Notes == "Synthetic weight" &&
                restored.Medications.Single().Name == "Synthetic medication", "Family data round trip");
            Require(other.Details.HeightCm == null && other.Weights.Count == 0 && other.Medications.Count == 0,
                "Family data isolation");
            var updated = restored.CopyForUpdate();
            updated.Records[0] = new Record { Date = "2024-04-22", Item = "空腹血糖", Result = "89", Unit = "mg/dL" };
            updated.Records.AddRange(word.Records);
            updated.Reports.Add(word.Source);
            Require(restored.Records[0].Result == "87" && restored.Records.Count == 7, "Original remains intact before save");
            store.Save(updated);
            var reopened = store.List().Single(profile => profile.Id == restored.Id);
            Require(reopened.Records[0].Result == "89" && reopened.Records.Count == 8 && reopened.Reports.Count == 2 &&
                reopened.Details.HeightCm == 170 && reopened.Medications.Count == 1 && reopened.Weights.Count == 1,
                "Adding and correcting reports preserves family data");
            var weight = reopened.Weights.Single();
            Require(weight.Bmi(170) == 23.5 && weight.Bmi(180) == 21.0 && weight.Bmi(null) == null, "BMI recalculation");
            var entry = reopened.Medications.Single();
            Require(!entry.IsCurrent("2024-12-31") && entry.IsCurrent("2025-01-01") && entry.IsCurrent("2025-02-01"),
                "Open-ended medication and inclusive start");
            entry.EndDate = "2025-02-01";
            Require(entry.IsCurrent("2025-02-01") && !entry.IsCurrent("2025-02-02"), "Inclusive medication end");
        }

        private static ReportImport CheckDocumentImport()
        {
            const string plain = "虛構報告\n胸部 X 光：無明顯變化。";
            var txt = ReportImport.ReadBytes("report.TXT", Encoding.GetEncoding(950).GetBytes(plain));
            Require(txt.Text == plain && txt.Records.Count == 0, "Big5 narrative preview");
            byte[] tab = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(
                "日期\t項目\t數值\t單位\n2026/1/4\tLDL\t108\tmg/dL")).ToArray();
            var tsv = ReportImport.ReadBytes("report.tsv", tab);
            Require(tsv.Records.Single().Date == "2026-01-04" && tsv.Records[0].Status == "待確認",
                "UTF-16 table and unspecified status");
            Require(ReportImport.ReadBytes("renamed.txt", tab).Source.Hash == tsv.Source.Hash, "Identical bytes across extensions");
            var md = ReportImport.ReadBytes("report.md", Encoding.UTF8.GetBytes(
                "# 虛構報告\n\n| 檢查日期 | 檢查項目 | 結果 | 正常範圍 |\n| :--- | --- | --- | ---: |\n" +
                "| 2026.1.4 | X 光 | 左 \\| 右 | |\n\n附註\n"));
            Require(md.Records.Single().Result == "左 | 右" && md.Records[0].Range == "" && md.Text.Contains("附註"),
                "Markdown table, blank range, and narrative");
            byte[] wordBytes = WordFile(
                "<w:p><w:r><w:t>虛構檢查報告</w:t></w:r></w:p><w:tbl>" +
                WordRow("檢查日期", "檢查項目", "結果", "狀態") +
                WordRow("2026-01-04", "腹部超音波", "未見明顯異常", "正常") +
                "</w:tbl><w:p><w:r><w:t>備註</w:t></w:r></w:p>");
            var word = ReportImport.ReadBytes("report.docx", wordBytes);
            Require(word.Records.Single().Item == "腹部超音波" && word.Records[0].Status == "正常" &&
                word.Text.IndexOf("虛構檢查報告", StringComparison.Ordinal) < word.Text.IndexOf("腹部超音波", StringComparison.Ordinal) &&
                word.Text.EndsWith("備註", StringComparison.Ordinal), "Word paragraphs and table order");
            ExpectInvalid(delegate { ReportImport.ReadBytes("old.doc", wordBytes); }, "Legacy Word format");
            ExpectInvalid(delegate { ReportImport.ReadBytes("broken.docx", tab); }, "Corrupt Word format");
            CheckWordCaseReports();
            CheckWordImagingReport();
            CheckWordUltrasoundReport();
            return word;
        }

        private static void CheckLocalAiStatus()
        {
            var serializer = new JavaScriptSerializer();
            var pending = new Record { Date = "2025-04-01", Item = "虛構檢查", Result = "negative.", Status = " 待確認 ", Source = "source-test" };
            string response = serializer.Serialize(new { status = "正常", evidence = "negative.", reason = "原文顯示陰性。" });
            using (var ai = new LocalAi())
            {
                var suggestion = ai.ParseStatus(response, pending);
                var applied = pending.WithStatus(suggestion.Status);
                Require(suggestion.Status == "正常" && suggestion.Evidence == pending.Result && pending.NeedsConfirmation &&
                    !applied.NeedsConfirmation && applied.Result == pending.Result && applied.Source == pending.Source,
                    "AI suggestions retain evidence and can change only the record's status");
                Require(ai.ParseStatus(response, new Record { Result = "明確的虛構發現。" }).Status == "待確認",
                    "A status suggestion needs a citation from this result");
                Require(ai.ParseStatus(serializer.Serialize(new { status = "正常", evidence = "N/A", reason = "無。" }),
                    new Record { Result = "N/A" }).Status == "待確認", "Missing result remains pending");
                Require(ai.ParseStatus(serializer.Serialize(new { status = "正常", evidence = "5.1", reason = "正常。" }),
                    new Record { Result = "5.1" }).Status == "待確認", "A numeric result without a reference range remains pending");
            }
        }

        private static void CheckLocalAiDrafts()
        {
            const string report = "印表日期：2026/10/20\n採檢日期：115年10月14日\nCRP\t<0.3\tmg/dL\t<0.5";
            var data = new JavaScriptSerializer().Serialize(new { records = new[] {
                new { date = "115年10月14日", item = "CRP", result = "<0.3 mg/dL", unit = "mg/dL", range = "<0.5", status = "正常",
                    evidence = new { date = "採檢日期：115年10月14日", result = "CRP\t<0.3\tmg/dL" } },
                new { date = "2026/10/20", item = "CRP", result = "0.3", unit = "mg/dL", range = "<0.5", status = "",
                    evidence = new { date = "2026/10/20", result = "0.3" } }
            } });
            using (var ai = new LocalAi())
            {
                var drafts = ai.ParseDrafts(data, report, "source-test");
                Require(drafts.Count == 2 && drafts[0].Record.Date == "2026-10-14" && drafts[0].Record.Result == "<0.3" &&
                    drafts[0].Record.Range == "<0.5" && drafts[0].Record.Status == "待確認" &&
                    drafts[0].Record.Source == "source-test" && drafts[0].Evidence[0].StartsWith("採檢日期") &&
                    drafts[1].Record.Date == "" && drafts[1].Record.Result == "",
                    "Local AI drafts require source evidence, reject administrative dates and preserve comparisons");
            }
        }

        private static void CheckWordUltrasoundReport()
        {
            const string title = "腹超-影像或病理報告內容";
            const string header = title + "\n114年6月11日\n虛構姓名";
            const string findings = "【LIVER】 Synthetic liver finding.\n【COMMON BILE DUCT】 Synthetic bile duct finding.\n" +
                "【KIDNEY】 Synthetic kidney finding.\n【DIAGNOSIS】 Synthetic diagnosis. 【SUGGESTION】 Synthetic suggestion.";
            const string signature = "虛構醫師-放診專醫字第99999號";
            var report = ReportImport.ReadBytes("synthetic-ultrasound.docx", WordFile(
                String.Concat((header + "\n" + findings + "\n" + signature).Split('\n').Select(WordParagraph))));
            var record = report.Records.Single();
            Require(record.Date == "2025-06-11" && record.Item == "腹部超音波" &&
                record.Result == findings && record.DisplayCategory() == "影像檢查" && record.Status == "待確認" &&
                report.Text.Contains(title) && report.Text.Contains(signature),
                "Word abdominal ultrasound abbreviation and bracketed sections without a report content heading");

            var table = ReportImport.ReadBytes("synthetic-ultrasound-table.docx", WordFile(
                "<w:tbl>" + WordRow(title) + WordRow("114年6月11日", "虛構姓名") + "</w:tbl>" +
                WordParagraph("[Liver] Synthetic finding.")));
            Require(table.Records.Single().Date == "2025-06-11" && table.Records[0].Result == "[Liver] Synthetic finding.",
                "Word ultrasound layout table and case-insensitive organ heading");

            var metadataOnly = ReportImport.ReadBytes("synthetic-ultrasound-metadata.docx", WordFile(
                String.Concat(header.Split('\n').Select(WordParagraph)) + WordParagraph("【病歷資料】虛構基本資料")));
            Require(metadataOnly.Records.Count == 0, "Word ultrasound metadata alone does not produce a result");
        }

        private static void CheckWordImagingReport()
        {
            const string item = "腎臟、輸尿管、膀胱腹部X光檢查";
            const string title = item + "影像或病理報告內容";
            const string signature = "虛構醫師-放診專醫字第99999號";
            const string findings = "K.U.B. examination Impression:\n1. Synthetic finding A.\n2. Synthetic finding B.";
            var report = ReportImport.ReadBytes("synthetic-imaging.docx", WordFile(
                WordParagraph(title) + WordParagraph("113年2月8日") +
                WordParagraph("虛構姓名　虛構院所") + WordParagraph("【報告內容】") +
                String.Concat(findings.Split('\n').Select(WordParagraph)) + WordParagraph(signature)));
            var record = report.Records.Single();
            Require(record.Date == "2024-02-08" && record.Item == item && record.Result == findings &&
                record.Status == "待確認" && record.DisplayCategory() == "影像檢查" &&
                report.Text.Contains(signature) && record.Source == report.Source.Hash,
                "Word imaging report with standalone ROC date, narrative and signature");

            var ambiguous = ReportImport.ReadBytes("synthetic-imaging-ambiguous.docx", WordFile(
                WordParagraph(title) + WordParagraph("113年2月8日") + WordParagraph("113年4月26日") +
                WordParagraph("【報告內容】檢查所見原文。")));
            Require(ambiguous.Records.Single().Date == "" && ambiguous.Records[0].Result == "檢查所見原文。",
                "Word imaging report does not assume which standalone date applies");

            var table = ReportImport.ReadBytes("synthetic-imaging-table.docx", WordFile(
                "<w:tbl>" + WordRow(title) + WordRow("113年2月8日", "虛構姓名") + "</w:tbl>" +
                WordParagraph("【報告內容】") + String.Concat(findings.Split('\n').Select(WordParagraph))));
            Require(table.Records.Single().Date == "2024-02-08" && table.Records[0].Result == findings,
                "Word imaging report header and date in a layout table");

            var metadata = ReportImport.ReadBytes("synthetic-imaging-metadata.docx", WordFile(
                WordParagraph(title) + WordParagraph("報告日期：113年2月8日") +
                WordParagraph("【報告內容】檢查所見原文。")));
            Require(metadata.Records.Single().Date == "" && metadata.Records[0].Result == "檢查所見原文。",
                "Word imaging report does not use a labeled report date as the exam date");
        }

        private static void CheckWordCaseReports()
        {
            byte[] narrative = WordFile(
                WordParagraph("2025/06/17 MRI of right knee was performed:") +
                WordParagraph("＞ Synthetic finding A.") +
                WordParagraph("＞ Synthetic finding B.") +
                WordParagraph("結論：建議與前次檢查比較。") +
                WordParagraph("報告日期：2026/07/12") +
                WordParagraph("檢查日期：2026/8/2　檢查項目：腹部超音波") +
                WordParagraph("檢查結果") + WordParagraph("與前次相同。") +
                WordParagraph("狀態：追蹤"));
            var cases = ReportImport.ReadBytes("synthetic-cases.docx", narrative);
            Require(cases.Records.Count == 2 && cases.Records[0].Date == "2025-06-17" &&
                cases.Records[0].Item == "MRI of right knee" &&
                cases.Records[0].Result == "＞ Synthetic finding A.\n＞ Synthetic finding B.\n結論：建議與前次檢查比較。" &&
                cases.Records[0].Status == "待確認" &&
                cases.Records[1].Date == "2026-08-02" && cases.Records[1].Item == "腹部超音波" &&
                cases.Records[1].Result == "與前次相同。" && cases.Records[1].Status == "追蹤" &&
                cases.Records.All(record => record.Source == cases.Source.Hash),
                "Dated and labeled Word case records with multiline findings");

            var mixed = ReportImport.ReadBytes("synthetic-mixed.docx", WordFile(
                WordParagraph("採檢時間：民國 115 年 7 月 1 日 08:30") +
                "<w:tbl><w:tr><w:tc><w:tcPr><w:gridSpan w:val=\"5\"/></w:tcPr>" +
                WordParagraph("虛構血液檢驗") + "</w:tc></w:tr>" +
                WordRow("檢驗名稱", "檢驗值", "單位", "參考值", "異常標記") +
                WordRow("PSA", "<0.3", "ng/mL", "<4.0", "") +
                WordRow("LDL", "135", "mg/dL", "<130", "H") +
                "</w:tbl><w:tbl>" +
                WordRow("檢查名稱：", "胸部 X 光", "檢查日期", "2026年8月1日") +
                WordRow("結果", "未見明顯異常") +
                WordRow("結論", "與前次相近") + "</w:tbl>" +
                WordParagraph("報告日期：2026/9/2") +
                "<w:tbl>" + WordRow("檢查項目", "結果") + WordRow("心電圖", "文字結果") + "</w:tbl>"));
            Require(mixed.Records.Count == 4 &&
                mixed.Records[0].Date == "2026-07-01" && mixed.Records[0].Result == "<0.3" &&
                mixed.Records[0].Unit == "ng/mL" && mixed.Records[0].Range == "<4.0" &&
                mixed.Records[1].Date == "2026-07-01" && mixed.Records[1].Status == "H" &&
                mixed.Records[2].Item == "胸部 X 光" && mixed.Records[2].Date == "2026-08-01" &&
                mixed.Records[2].Result == "未見明顯異常\n結論：與前次相近" && mixed.Records[3].Date == "",
                "Word shared exam date, merged title, key/value table, and missing date");

            var ambiguous = ReportImport.ReadBytes("synthetic-incomplete.docx", WordFile(
                WordParagraph("病史：2026/4/8 曾安排 MRI") +
                WordParagraph("報告日期：2026/9/2") +
                WordParagraph("檢查項目：心電圖") +
                WordParagraph("所見：竇性心律") +
                WordParagraph("檢查日期：2026/9/3") +
                WordParagraph("檢查項目：腹部超音波") +
                WordParagraph("所見：虛構影像所見")));
            Require(ambiguous.Records.Count == 2 && ambiguous.Records[0].Date == "" &&
                ambiguous.Records[0].Item == "心電圖" && ambiguous.Records[0].Range == "" &&
                ambiguous.Records[0].Status == "待確認" && ambiguous.Records[1].Date == "2026-09-03",
                "Word report metadata does not establish an exam date or reference values");
            var separateDate = ReportImport.ReadBytes("synthetic-separate-date.docx", WordFile(
                WordParagraph("檢查日期：2026-08-05") +
                WordParagraph("腹部超音波") +
                WordParagraph("虛構檢查結果。") +
                WordParagraph("結論：與前次相近")));
            Require(separateDate.Records.Single().Date == "2026-08-05" &&
                separateDate.Records[0].Item == "腹部超音波" &&
                separateDate.Records[0].Result == "虛構檢查結果。\n結論：與前次相近", "Word exam title after its labeled date");
            var english = ReportImport.ReadBytes("synthetic-english.docx", WordFile(
                WordParagraph("Report Date: 2026/09/02 Study Date: 2026/09/01 Test Name: MRI of knee") +
                WordParagraph("Findings: Synthetic case.")));
            Require(english.Records.Single().Date == "2026-09-01" &&
                english.Records[0].Item == "MRI of knee" && english.Records[0].Result == "Synthetic case.",
                "English Word labels retain their full name and distinguish report date");
            Require(ReportImport.ReadBytes("synthetic-empty.docx", WordFile("<w:p/>")).Records.Count == 0,
                "Word without text leaves review entry manual");
        }

        private static string WordParagraph(string value)
        {
            return "<w:p><w:r><w:t xml:space=\"preserve\">" + System.Security.SecurityElement.Escape(value) + "</w:t></w:r></w:p>";
        }

        private static string WordRow(params string[] cells)
        {
            return "<w:tr>" + String.Concat(cells.Select(value =>
                "<w:tc>" + WordParagraph(value) + "</w:tc>")) + "</w:tr>";
        }

        private static byte[] WordFile(string body)
        {
            using (var file = new MemoryStream())
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
                using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
                    writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
                        body + "</w:body></w:document>");
                return file.ToArray();
            }
        }

        private static void ExpectInvalid(Action read, string test)
        {
            try { read(); }
            catch (InvalidDataException) { return; }
            Require(false, test);
        }

        private static void Require(bool correct, string test)
        {
            if (!correct) throw new InvalidOperationException("Failed: " + test);
        }
    }
}
