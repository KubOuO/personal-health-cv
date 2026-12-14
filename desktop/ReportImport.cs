using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace HealthCv
{
    internal sealed class ReportImport
    {
        internal const int MaxRecords = 1000;
        private const int MaxFileBytes = 20 * 1024 * 1024;
        private const int MaxTextBytes = 2 * 1024 * 1024;
        private const int MaxWordXmlBytes = 12 * 1024 * 1024;
        private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private static readonly XNamespace StrictWord = "http://purl.oclc.org/ooxml/wordprocessingml/main";
        private static readonly string[][] headings = {
            new[] { "日期", "檢查日期", "檢驗日期", "date" },
            new[] { "檢查項目", "檢驗項目", "項目", "item" },
            new[] { "結果", "檢查結果", "檢驗結果", "數值", "result" },
            new[] { "單位", "unit" },
            new[] { "參考範圍", "正常範圍", "reference" },
            new[] { "狀態", "status" },
            new[] { "類別", "category" }
        };
        private static readonly string[][] wordHeadings = {
            new[] { "檢查時間", "檢驗時間", "採檢日期", "採檢時間", "採樣日期", "Exam Date", "Examination Date", "Study Date", "Test Date", "Collection Date" },
            new[] { "檢測項目", "檢查名稱", "檢驗名稱", "Test", "Test Name", "Exam", "Examination", "Procedure" },
            new[] { "檢測結果", "檢驗值", "所見", "影像所見", "檢查所見", "結論", "判讀", "醫師判讀", "Findings", "Impression", "Conclusion", "Value" },
            new[] { "Units" },
            new[] { "參考值", "正常值", "Reference Range", "Normal Range" },
            new[] { "異常標記", "Flag" },
            new[] { "檢查類別", "檢驗類別" }
        };
        private static readonly Regex wordDate = new Regex(
            @"^(?<date>(?:民國\s*[0-9]{1,3}|[0-9]{4})\s*(?:年|[./-])\s*[0-9]{1,2}\s*(?:月|[./-])\s*[0-9]{1,2}(?:\s*日)?)(?![0-9])");
        private static readonly Regex examName = new Regex(
            @"超音波|超聲波|磁振|磁共振|斷層|內視鏡|胃鏡|腸鏡|心電圖|肺功能|X[ -]?光|\b(?:CT|MRI|PET|X[ -]?ray|ultrasound|ECG|EKG)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex wordClock = new Regex(@"^(?:T|\s+)[0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?(?=\s|$)");
        private static readonly Regex fieldLine = new Regex(@"^(?<name>[^:：\t]+)[:：\t](?<value>.*)$");
        private const string OtherWordLabels =
            "姓名|病歷號碼?|出生日期|報告日期|報告時間|列印日期|列印時間|發報日期|簽發日期|病史|主訴|臨床診斷|用藥紀錄|備註|" +
            "Patient Name|Date of Birth|DOB|Report Date|Print Date|History|Clinical History";
        private static readonly Regex inlineWordField = new Regex(
            @"(?:^|[\t\u3000 ])(?:" + String.Join("|", headings.SelectMany(labels => labels)
                .Concat(wordHeadings.SelectMany(labels => labels)).Select(Regex.Escape)) + "|" + OtherWordLabels + @")[ \t]*[:：]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex otherSection = new Regex(
            @"^(?:" + OtherWordLabels + @")\s*(?:[:：\t]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex imagingReportTitle = new Regex(
            @"^(?<item>[^:：。！？]{1,140}?)\s*(?:[-－–—]\s*)?(?:影像或病理|影像(?:學)?|病理)(?:檢查)?報告(?:內容)?[：:]?$");
        private static readonly Regex reportContentHeading = new Regex(
            @"^(?:【\s*報告內容\s*】|報告內容(?=\s*[:：]|$))\s*[:：]?\s*");
        private static readonly Regex imagingSectionHeading = new Regex(
            @"^(?:【|\[)\s*(?:LIVER|(?:INTRAHEPATIC|COMMON) BILE DUCT|GALL\s?BLADDER|PORTAL VEIN|PANCREAS|SPLEEN|KIDNEYS?|FINDINGS|IMPRESSION|DIAGNOSIS|CONCLUSION|肝臟?|肝內膽管|總膽管|膽囊|門靜脈|胰臟?|脾臟?|腎臟?|所見|結論|診斷)\s*(?:】|\])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex reportSignature = new Regex(
            @"^(?:判讀醫師|報告醫師|放射科醫師|簽署醫師)\s*[:：]|^[\p{IsCJKUnifiedIdeographs}]{2,6}\s*[-－–—]\s*[\p{IsCJKUnifiedIdeographs}]{0,10}醫字第\s*[0-9]+\s*號\s*$");
        private static readonly Regex bareRocDate = new Regex(@"^[0-9]{1,3}\s*年");

        public Report Source { get; private set; }
        public string Text { get; private set; }
        public List<Record> Records { get; private set; }

        public static ReportImport Read(string path)
        {
            string extension = SupportedExtension(path);
            byte[] bytes;
            using (var input = File.OpenRead(path))
            {
                long length = input.Length;
                int maxBytes = extension == ".docx" ? MaxFileBytes : MaxTextBytes;
                if (length == 0 || length > maxBytes)
                    throw new InvalidDataException("每份報告須有內容，且不可超過 " + (maxBytes / (1024 * 1024)) + " MB。");

                bytes = new byte[(int)length];
                for (int offset = 0; offset < bytes.Length;)
                {
                    int read = input.Read(bytes, offset, bytes.Length - offset);
                    if (read == 0) throw new IOException("檔案在讀取時變更，請重新選取。");
                    offset += read;
                }
            }
            return ReadBytes(Path.GetFileName(path), bytes);
        }

        internal static ReportImport ReadBytes(string name, byte[] bytes)
        {
            string extension = SupportedExtension(name);
            string hash;
            using (var sha = SHA256.Create()) hash = Convert.ToBase64String(sha.ComputeHash(bytes));
            var report = new ReportImport {
                Source = new Report { Hash = hash, Name = name, Content = Convert.ToBase64String(bytes) },
                Records = new List<Record>()
            };
            if (extension == ".docx")
            {
                var wordDraft = new WordDraft(report);
                report.Text = ReadWord(bytes, wordDraft);
                wordDraft.Flush();
                return report;
            }

            report.Text = Decode(bytes);
            if (String.IsNullOrWhiteSpace(report.Text) || report.Text.IndexOf('\0') >= 0)
                throw new InvalidDataException("檔案沒有可讀取的文字。請確認格式，或另存為 UTF-8 純文字檔。");

            if (extension == ".csv")
            {
                using (var parser = new TextFieldParser(new StringReader(report.Text)))
                {
                    parser.SetDelimiters(",");
                    parser.HasFieldsEnclosedInQuotes = true;
                    if (!report.AddTable(ReadCsvRows(parser)))
                        throw new InvalidDataException("CSV 第一列需包含「日期、檢查項目、結果」。");
                }
                if (report.Records.Count == 0) throw new InvalidDataException("CSV 沒有檢查紀錄。");
            }
            else if (extension == ".md" || extension == ".markdown")
            {
                foreach (var table in MarkdownTables(report.Text))
                    report.AddTable(table);
            }
            else
            {
                using (var reader = new StringReader(report.Text))
                    report.AddTable(ReadTabRows(reader));
            }
            return report;
        }

        internal static string Preview(string name, byte[] bytes)
        {
            return String.Equals(Path.GetExtension(name), ".docx", StringComparison.OrdinalIgnoreCase)
                ? ReadWord(bytes, null) : Decode(bytes);
        }

        private static string SupportedExtension(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            switch (extension)
            {
                case ".csv":
                case ".md":
                case ".markdown":
                case ".txt":
                case ".tsv":
                case ".docx":
                    return extension;
                case ".doc":
                    throw new InvalidDataException("請先在 Word 將 .doc 另存成 .docx，再選取新檔案。");
                default:
                    throw new InvalidDataException("請選取 CSV、Markdown、TXT、TSV 或 Word (.docx) 報告。");
            }
        }

        private static string Decode(byte[] bytes)
        {
            if (bytes.Length >= 2 && bytes[0] == 255 && bytes[1] == 254)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 254 && bytes[1] == 255)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException)
            {
                try {
                    return Encoding.GetEncoding(950, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
                        .GetString(bytes);
                }
                catch (DecoderFallbackException)
                {
                    throw new InvalidDataException("無法讀取文字編碼。請將檔案另存為 UTF-8 後重新匯入。");
                }
            }
        }

        private bool AddTable(IEnumerable<string[]> rows)
        {
            using (var source = rows.GetEnumerator())
            {
                if (!source.MoveNext()) return false;
                string[] header = source.Current;
                var indexes = headings.Select(names => Array.FindIndex(header,
                    value => names.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))).ToArray();
                if (indexes.Take(3).Contains(-1)) return false;

                while (source.MoveNext())
                {
                    var values = source.Current;
                    if (values.All(String.IsNullOrWhiteSpace)) continue;
                    var fields = indexes.Select(index => Cell(values, index)).ToArray();
                    fields[0] = NormalizeDate(fields[0]);
                    AddRecord(fields);
                }
                return true;
            }
        }

        private void AddRecord(string[] fields)
        {
            if (Records.Count == MaxRecords)
                throw new InvalidDataException("每份報告最多 1,000 筆紀錄，請拆成較小的檔案。");
            Records.Add(new Record {
                Date = fields[0], Item = fields[1], Result = fields[2], Unit = fields[3], Range = fields[4],
                Status = String.IsNullOrEmpty(fields[5]) ? "待確認" : fields[5], Source = Source.Hash, Category = fields[6]
            });
        }

        private static IEnumerable<string[]> ReadCsvRows(TextFieldParser parser)
        {
            while (!parser.EndOfData)
                yield return parser.ReadFields();
        }

        private static IEnumerable<string[]> ReadTabRows(StringReader reader)
        {
            string line;
            while ((line = reader.ReadLine()) != null)
                if (!String.IsNullOrWhiteSpace(line))
                    yield return line.Split('\t');
        }

        private static IEnumerable<List<string[]>> MarkdownTables(string text)
        {
            using (var reader = new StringReader(text))
            {
                string line = reader.ReadLine();
                while (line != null)
                {
                    string header = line;
                    line = reader.ReadLine();
                    if (line == null || !header.Contains("|") || !line.Contains("|")) continue;
                    var columns = MarkdownCells(header);
                    var divider = MarkdownCells(line);
                    if (columns.Length != divider.Length || !divider.All(cell => Regex.IsMatch(cell.Trim(), @"^:?-{1,}:?$")))
                        continue;

                    var rows = new List<string[]> { columns };
                    while ((line = reader.ReadLine()) != null && line.Contains("|"))
                        rows.Add(MarkdownCells(line));
                    yield return rows;
                }
            }
        }

        private static string[] MarkdownCells(string line)
        {
            string[] cells = Regex.Split(line.Trim(), @"(?<!\\)\|");
            int start = cells[0].Length == 0 ? 1 : 0;
            int end = cells[cells.Length - 1].Length == 0 ? cells.Length - 1 : cells.Length;
            return cells.Skip(start).Take(end - start).Select(cell => cell.Replace(@"\|", "|")).ToArray();
        }

        private static string ReadWord(byte[] bytes, WordDraft draft)
        {
            try
            {
                using (var file = new MemoryStream(bytes, false))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                {
                    var entry = zip.GetEntry("word/document.xml");
                    if (entry == null)
                        throw new InvalidDataException("找不到 Word 文件內容。請確認檔案可開啟，並另存為 .docx。");
                    if (entry.Length > MaxWordXmlBytes)
                        throw new InvalidDataException("Word 文字內容超過 12 MB，請拆成較小的檔案。");

                    using (var stream = entry.Open())
                    using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
                        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxWordXmlBytes
                    }))
                    {
                        var root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
                        XNamespace ns = root.Name.Namespace;
                        var body = root.Element(ns + "body");
                        if ((ns != Word && ns != StrictWord) || body == null)
                            throw new InvalidDataException("Word 文件的內文格式無法讀取。");

                        var preview = new StringBuilder();
                        foreach (var block in body.Descendants())
                        {
                            if (block.Name != ns + "p" && block.Name != ns + "tbl") continue;
                            if (block.Ancestors().TakeWhile(node => node != body)
                                .Any(node => node.Name == ns + "tbl" || node.Name == ns + "p")) continue;
                            if (block.Name == ns + "p")
                            {
                                string paragraph = WordParagraph(block, ns);
                                preview.AppendLine(paragraph);
                                if (draft != null) draft.AddParagraph(paragraph);
                                continue;
                            }

                            var tableRows = block.Elements(ns + "tr").ToList();
                            var rows = tableRows.Select(row => row.Elements(ns + "tc").Select(cell =>
                                String.Join("\n", cell.Descendants(ns + "p").Select(p => WordParagraph(p, ns)))).ToArray()).ToList();
                            foreach (var row in rows)
                                preview.AppendLine(String.Join("\t", row));
                            if (draft != null)
                            {
                                var aligned = tableRows.Select(row => !row.Descendants().Any(n =>
                                    n.Name == ns + "gridSpan" || n.Name == ns + "vMerge" || n.Name == ns + "hMerge" ||
                                    n.Name == ns + "gridBefore" || n.Name == ns + "tbl")).ToArray();
                                if (block.Descendants(ns + "tbl").Any()) draft.Flush();
                                else draft.AddTable(rows, aligned);
                            }
                        }
                        string text = preview.ToString().Trim();
                        return text.Length > 0 ? text : "此文件沒有可預覽的內文文字。請另存原始檔後對照填寫。";
                    }
                }
            }
            catch (XmlException)
            {
                throw new InvalidDataException("無法讀取 Word 文件內文。請在 Word 確認檔案可開啟，或另存為新的 .docx 後重試。");
            }
        }

        private static string WordParagraph(XElement paragraph, XNamespace ns)
        {
            var text = new StringBuilder();
            foreach (var node in paragraph.Descendants())
            {
                if (node.Name == ns + "t") text.Append(node.Value);
                else if (node.Name == ns + "tab") text.Append('\t');
                else if (node.Name == ns + "br" || node.Name == ns + "cr") text.Append('\n');
            }
            return text.ToString();
        }

        private static int WordField(string label)
        {
            label = label.Trim().TrimEnd(':', '：').TrimEnd();
            for (int field = 0; field < headings.Length; field++)
                if (headings[field].Contains(label, StringComparer.OrdinalIgnoreCase) ||
                    wordHeadings[field].Contains(label, StringComparer.OrdinalIgnoreCase))
                    return field;
            return -1;
        }

        private static string ReadWordDate(string value, out string remainder)
        {
            Match match = wordDate.Match(value);
            remainder = value;
            if (!match.Success) return "";
            string date = match.Groups["date"].Value;
            var parts = Regex.Matches(date, "[0-9]+");
            int year = Int32.Parse(parts[0].Value, CultureInfo.InvariantCulture);
            if (date.StartsWith("民國", StringComparison.Ordinal))
            {
                if (year == 0) return "";
                year += 1911;
            }
            date = year.ToString("0000", CultureInfo.InvariantCulture) + "-" + parts[1].Value + "-" + parts[2].Value;
            date = NormalizeDate(date);
            if (!HasValidDate(date)) return "";
            remainder = wordClock.Replace(value.Substring(match.Length), "", 1).Trim();
            return date;
        }

        private static string NormalizeWordDate(string value)
        {
            string remainder;
            string date = ReadWordDate(value, out remainder);
            return remainder.Length == 0 ? date : value;
        }

        internal static string NormalizeExtractedDate(string value)
        {
            string date = NormalizeWordDate(bareRocDate.IsMatch(value) ? "民國 " + value : value);
            return HasValidDate(date) ? date : "";
        }

        private static IEnumerable<string> WordLines(string paragraph)
        {
            foreach (string rawLine in paragraph.Split('\n'))
            {
                string line = rawLine.Trim();
                var field = inlineWordField.Match(line);
                if (!field.Success || field.Index != 0)
                {
                    yield return line;
                    continue;
                }
                while (field.Success)
                {
                    var next = field.NextMatch();
                    int end = next.Success ? next.Index : line.Length;
                    yield return line.Substring(field.Index, end - field.Index).Trim();
                    field = next;
                }
            }
        }

        private sealed class WordDraft
        {
            private readonly ReportImport report;
            private readonly string[] fields = new string[headings.Length];
            private readonly List<string> findings = new List<string>();
            private int readingField = -1;
            private string reportItem;
            private string reportDate;
            private bool readingReportDate;
            private bool readingReportContent;

            internal WordDraft(ReportImport report)
            {
                this.report = report;
            }

            internal void AddParagraph(string paragraph)
            {
                foreach (string line in WordLines(paragraph))
                {
                    if (line.Length == 0) continue;
                    if (TryImagingReportLine(line)) continue;
                    var match = fieldLine.Match(line);
                    string label = match.Success ? match.Groups["name"].Value : line;
                    int field = WordField(label);
                    if (field >= 0)
                    {
                        SetField(field, match.Success ? match.Groups["value"].Value.Trim() : "", label);
                    }
                    else if (otherSection.IsMatch(line))
                    {
                        if (HasExam()) Flush();
                        readingField = -1;
                    }
                    else if (TryExamHeading(line)) continue;
                    else if (readingField == 2)
                    {
                        findings.Add(line);
                    }
                    else if (readingField >= 0)
                    {
                        fields[readingField] = readingField == 0 ? NormalizeWordDate(line) : line;
                        readingField = -1;
                    }
                }
            }

            private static string ReadImagingReportItem(string line)
            {
                var title = imagingReportTitle.Match(line);
                string item = title.Groups["item"].Value.Trim();
                if (item == "腹超" || item == "腹部超音波檢查") return "腹部超音波";
                return examName.IsMatch(item) ? item : "";
            }

            private bool TryImagingReportLine(string line)
            {
                string item = ReadImagingReportItem(line);
                if (item.Length > 0)
                {
                    Flush();
                    reportItem = item;
                    readingReportDate = true;
                    return true;
                }
                if (reportItem == null) return false;
                if (readingReportContent)
                {
                    if (reportSignature.IsMatch(line)) Flush();
                    else findings.Add(line);
                    return true;
                }
                var heading = reportContentHeading.Match(line);
                if (heading.Success || imagingSectionHeading.IsMatch(line))
                {
                    if (String.IsNullOrEmpty(fields[0])) fields[0] = reportDate;
                    if (String.IsNullOrEmpty(fields[1])) fields[1] = reportItem;
                    string result = heading.Success ? line.Substring(heading.Length).Trim() : line;
                    if (result.Length > 0) findings.Add(result);
                    readingReportContent = true;
                    return true;
                }

                // Only a standalone date directly under the recognized report title is a candidate.
                if (readingReportDate)
                {
                    string date = NormalizeWordDate(bareRocDate.IsMatch(line) ? "民國 " + line : line);
                    if (HasValidDate(date))
                    {
                        if (reportDate == null) reportDate = date;
                        else if (reportDate != date) reportDate = "";
                        return true;
                    }
                    readingReportDate = false;
                }
                return false;
            }

            private bool TryExamHeading(string line)
            {
                string rest;
                string date = ReadWordDate(line, out rest);
                bool dateOnHeading = date.Length > 0;
                if (!dateOnHeading && (HasExam() || !HasValidDate(fields[0]))) return false;
                rest = rest.TrimStart(':', '：', '、', '|', ' ', '\t');
                int delimiter = rest.IndexOfAny(new[] { ':', '：' });
                string item = delimiter >= 0 ? rest.Substring(0, delimiter).Trim() : rest;
                if (item.Length > 140 || item.IndexOfAny(new[] { '。', '！', '？', '；' }) >= 0 || !examName.IsMatch(item))
                    return false;
                if (dateOnHeading)
                {
                    Flush();
                    fields[0] = date;
                }
                fields[1] = Regex.Replace(item, @"\s+was performed\.?$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (delimiter >= 0)
                {
                    string result = rest.Substring(delimiter + 1).Trim();
                    if (result.Length > 0) findings.Add(result);
                }
                readingField = 2;
                return true;
            }

            private void SetField(int field, string value, string label)
            {
                if ((field == 0 && HasExam() && (!String.IsNullOrEmpty(fields[0]) || findings.Count > 0)) ||
                    (field == 1 && !String.IsNullOrEmpty(fields[1]))) Flush();
                if (field == 2)
                {
                    if (findings.Count > 0) findings.Add(label.Trim() + "：" + value);
                    else if (value.Length > 0) findings.Add(value);
                }
                else fields[field] = field == 0 ? NormalizeWordDate(value) : value;
                readingField = field == 2 || value.Length == 0 ? field : -1;
            }

            private bool HasExam()
            {
                return !String.IsNullOrEmpty(fields[1]) || findings.Count > 0;
            }

            internal void Flush()
            {
                if (!String.IsNullOrEmpty(fields[1]) || (findings.Count > 0 && !String.IsNullOrEmpty(fields[0])))
                {
                    fields[2] = String.Join("\n", findings);
                    report.AddRecord(fields.Select(value => value ?? "").ToArray());
                }
                Array.Clear(fields, 0, fields.Length);
                findings.Clear();
                readingField = -1;
                reportItem = null;
                reportDate = null;
                readingReportDate = false;
                readingReportContent = false;
            }

            internal void AddTable(List<string[]> rows, bool[] aligned)
            {
                int[] columns = null;
                string sharedDate = "";
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    var rowFields = row.Select(WordField).ToArray();
                    if (columns == null && row.Length >= 2 && row.Length % 2 == 0 &&
                        Enumerable.Range(0, row.Length / 2).All(pair => rowFields[pair * 2] >= 0) &&
                        Enumerable.Range(0, row.Length / 2).Any(pair => rowFields[pair * 2 + 1] < 0))
                    {
                        for (int col = 0; col < row.Length; col += 2)
                            SetField(rowFields[col], row[col + 1].Trim(), row[col]);
                    }
                    else if (aligned[i] && rowFields.Contains(1) && rowFields.Contains(2))
                    {
                        if (columns == null)
                        {
                            if (!HasExam() && HasValidDate(fields[0])) sharedDate = fields[0];
                            Flush();
                        }
                        columns = Enumerable.Range(0, fields.Length).Select(field => Array.IndexOf(rowFields, field)).ToArray();
                    }
                    else if (columns == null)
                    {
                        if (row.Length == 1) AddParagraph(row[0]);
                        else if (reportItem != null || row.Any(cell => ReadImagingReportItem(cell.Trim()).Length > 0))
                            foreach (string cell in row) AddParagraph(cell);
                    }
                    else if (aligned[i])
                    {
                        var values = columns.Select(index => Cell(row, index)).ToArray();
                        if (values[1].Length == 0 && values[2].Length == 0) continue;
                        values[0] = columns[0] < 0 ? sharedDate : NormalizeWordDate(values[0]);
                        report.AddRecord(values);
                    }
                    else if (row.Any(value => !String.IsNullOrWhiteSpace(value)))
                    {
                        // A section break inside a table may introduce a different collection date.
                        sharedDate = "";
                    }
                }
                if (reportItem == null) Flush();
            }
        }

        private static string Cell(string[] row, int index)
        {
            return index >= 0 && index < row.Length ? row[index].Trim() : "";
        }

        public static string NormalizeDate(string value)
        {
            DateTime date;
            return DateTime.TryParseExact(value, new[] { "yyyy-M-d", "yyyy/M/d", "yyyy.M.d" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : value;
        }

        public static bool HasValidDate(string value)
        {
            DateTime date;
            return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }
    }
}
