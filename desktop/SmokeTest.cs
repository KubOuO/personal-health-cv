using System;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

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

            string root = Path.Combine(Path.GetTempPath(), "healthcv-smoke-" + Guid.NewGuid().ToString("N"));
            var alice = new Profile { Name = "Synthetic profile Alice 337" };
            var bob = new Profile { Name = "Synthetic profile Bob 338" };
            try
            {
                var store = new Store(root);
                alice.Records.AddRange(csv.Records);
                alice.Reports.Add(csv.Source);
                store.Save(alice);
                store.Save(bob);
                alice.Summary = "Synthetic summary";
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
                var full = new MedicalCv(expanded, true, true, true);
                Require(full.Pages > 2, "Overflow remains printable");
                for (int page = 2; page < full.Pages; page++)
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
                Console.WriteLine("CSV, Markdown, TXT, TSV, DOCX, original copies, DPAPI, profile isolation, and CV rendering passed.");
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
            return word;
        }

        private static string WordRow(params string[] cells)
        {
            return "<w:tr>" + String.Concat(cells.Select(value =>
                "<w:tc><w:p><w:r><w:t>" + value + "</w:t></w:r></w:p></w:tc>")) + "</w:tr>";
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
