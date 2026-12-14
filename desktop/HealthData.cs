using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace HealthCv
{
    public sealed class Profile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Summary { get; set; }
        public List<Record> Records { get; set; }
        public List<Report> Reports { get; set; }

        public Profile()
        {
            Id = Guid.NewGuid().ToString("N");
            Records = new List<Record>();
            Reports = new List<Report>();
        }
    }

    public sealed class Record
    {
        public string Date { get; set; }
        public string Item { get; set; }
        public string Result { get; set; }
        public string Unit { get; set; }
        public string Range { get; set; }
        public string Status { get; set; }
        public string Source { get; set; }
        public string Category { get; set; }

        public string DisplayCategory()
        {
            if (!String.IsNullOrWhiteSpace(Category)) return Category;
            string item = Item ?? "";
            if (System.Text.RegularExpressions.Regex.IsMatch(item,
                @"超音波|超聲波|磁振|磁共振|斷層|X[ -]?光|(?<![A-Za-z])(CT|MRI|PET|X[ -]?ray)(?![A-Za-z])",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "影像檢查";
            if (System.Text.RegularExpressions.Regex.IsMatch(item, @"心電圖|肺功能|聽力|視力|骨密度")) return "功能檢查";
            if (System.Text.RegularExpressions.Regex.IsMatch(item,
                @"血糖|血脂|膽固醇|三酸甘油|白血球|紅血球|血小板|血色素|肌酸酐|尿素氮|HbA1c|(?<![A-Za-z])(AST|ALT|BUN|LDL|HDL|eGFR|PSA|CBC)(?![A-Za-z])",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return "血液檢查";
            return "其他檢查";
        }

        public decimal? NumericValue()
        {
            decimal value;
            return decimal.TryParse(Result, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value) ? (decimal?)value : null;
        }

        public bool SimilarTo(Record other)
        {
            return Date == other.Date && String.Equals(Item, other.Item, StringComparison.OrdinalIgnoreCase)
                && String.Equals(Unit ?? "", other.Unit ?? "", StringComparison.OrdinalIgnoreCase);
        }
    }

    public sealed class Report
    {
        public string Hash { get; set; }
        public string Name { get; set; }
        public string Content { get; set; }

        public string ReadText()
        {
            return ReportImport.Preview(Name, Convert.FromBase64String(Content));
        }
    }

    internal sealed class Store
    {
        private readonly string root;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };

        public Store(string rootDirectory)
        {
            root = rootDirectory;
        }

        public IEnumerable<Profile> List()
        {
            if (!Directory.Exists(root)) yield break;
            foreach (string path in Directory.EnumerateFiles(root, "*.profile"))
            {
                string id = Path.GetFileNameWithoutExtension(path);
                Guid parsed;
                if (!Guid.TryParseExact(id, "N", out parsed)) continue;
                byte[] plaintext = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                try
                {
                    var profile = json.Deserialize<Profile>(Encoding.UTF8.GetString(plaintext));
                    if (profile == null || profile.Id != id || profile.Records == null || profile.Reports == null)
                        throw new InvalidDataException("健康檔案內容不完整。");
                    yield return profile;
                }
                finally { Array.Clear(plaintext, 0, plaintext.Length); }
            }
        }

        public void Save(Profile profile)
        {
            Guid id;
            if (!Guid.TryParseExact(profile.Id, "N", out id))
                throw new InvalidDataException("健康檔案識別碼錯誤。");
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, profile.Id + ".profile");
            string temp = Path.Combine(root, Guid.NewGuid().ToString("N") + ".pending");
            byte[] jsonBytes = Encoding.UTF8.GetBytes(json.Serialize(profile));
            try
            {
                File.WriteAllBytes(temp, ProtectedData.Protect(jsonBytes, null, DataProtectionScope.CurrentUser));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                Array.Clear(jsonBytes, 0, jsonBytes.Length);
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }

}
