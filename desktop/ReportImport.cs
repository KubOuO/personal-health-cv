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
                report.Text = ReadWord(bytes, table => report.AddTable(table));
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
                    if (Records.Count == MaxRecords)
                        throw new InvalidDataException("每份報告最多 1,000 筆紀錄，請拆成較小的檔案。");
                    string status = Cell(values, indexes[5]);
                    Records.Add(new Record {
                        Date = NormalizeDate(Cell(values, indexes[0])),
                        Item = Cell(values, indexes[1]), Result = Cell(values, indexes[2]),
                        Unit = Cell(values, indexes[3]), Range = Cell(values, indexes[4]),
                        Status = status.Length == 0 ? "待確認" : status, Source = Source.Hash, Category = Cell(values, indexes[6])
                    });
                }
                return true;
            }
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

        private static string ReadWord(byte[] bytes, Action<IEnumerable<string[]>> addTable)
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
                                preview.AppendLine(WordParagraph(block, ns));
                                continue;
                            }

                            var rows = block.Elements(ns + "tr").Select(row => row.Elements(ns + "tc")
                                .Select(cell => String.Join("\n", cell.Descendants(ns + "p").Select(p => WordParagraph(p, ns))))
                                .ToArray()).ToList();
                            foreach (var row in rows)
                                preview.AppendLine(String.Join("\t", row));
                            if (addTable != null && !block.Descendants(ns + "tbl").Any() &&
                                !block.Descendants().Any(n => n.Name == ns + "gridSpan" || n.Name == ns + "vMerge" ||
                                    n.Name == ns + "hMerge" || n.Name == ns + "gridBefore"))
                                addTable(rows);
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
