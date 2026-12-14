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
        public ProfileDetails Details { get; set; }
        public List<WeightEntry> Weights { get; set; }
        public List<MedicationEntry> Medications { get; set; }

        public Profile()
        {
            Id = Guid.NewGuid().ToString("N");
            Records = new List<Record>();
            Reports = new List<Report>();
            Details = new ProfileDetails();
            Weights = new List<WeightEntry>();
            Medications = new List<MedicationEntry>();
        }

        internal Profile CopyForUpdate()
        {
            var copy = (Profile)MemberwiseClone();
            copy.Records = new List<Record>(Records);
            copy.Reports = new List<Report>(Reports);
            copy.Weights = new List<WeightEntry>(Weights);
            copy.Medications = new List<MedicationEntry>(Medications);
            return copy;
        }
    }

    public sealed class ProfileDetails
    {
        public int? BirthYear { get; set; }
        public string Sex { get; set; }
        public decimal? HeightCm { get; set; }
        public string BloodType { get; set; }
        public string Allergies { get; set; }
        public string MedicalHistory { get; set; }
        public string FamilyHistory { get; set; }

        internal IEnumerable<KeyValuePair<string, string>> DisplayFields(int year)
        {
            if (BirthYear.HasValue)
                yield return new KeyValuePair<string, string>("出生年份", BirthYear + "（約 " + (year - BirthYear.Value) + " 歲）");
            if (!String.IsNullOrWhiteSpace(Sex)) yield return new KeyValuePair<string, string>("性別", Sex);
            if (HeightCm.HasValue) yield return new KeyValuePair<string, string>("身高", HeightCm.Value.ToString("0.##") + " cm");
            if (!String.IsNullOrWhiteSpace(BloodType)) yield return new KeyValuePair<string, string>("血型", BloodType);
            if (!String.IsNullOrWhiteSpace(Allergies)) yield return new KeyValuePair<string, string>("過敏史", Allergies);
            if (!String.IsNullOrWhiteSpace(MedicalHistory)) yield return new KeyValuePair<string, string>("慢性病／重大病史", MedicalHistory);
            if (!String.IsNullOrWhiteSpace(FamilyHistory)) yield return new KeyValuePair<string, string>("家族病史", FamilyHistory);
        }
    }

    public sealed class WeightEntry
    {
        public string Date { get; set; }
        public decimal Kg { get; set; }
        public string Notes { get; set; }

        internal double? Bmi(decimal? heightCm)
        {
            if (!heightCm.HasValue || heightCm.Value <= 0) return null;
            double metres = (double)heightCm.Value / 100;
            return Math.Round((double)Kg / (metres * metres), 1, MidpointRounding.AwayFromZero);
        }
    }

    public sealed class MedicationEntry
    {
        public string Name { get; set; }
        public string Dose { get; set; }
        public string Frequency { get; set; }
        public string Purpose { get; set; }
        public string StartDate { get; set; }
        public string EndDate { get; set; }
        public string Physician { get; set; }
        public string Notes { get; set; }

        internal bool IsCurrent(string today)
        {
            return String.CompareOrdinal(StartDate, today) <= 0 &&
                (String.IsNullOrEmpty(EndDate) || String.CompareOrdinal(EndDate, today) >= 0);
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

        internal bool NeedsConfirmation { get { return String.IsNullOrWhiteSpace(Status) || Status.Trim() == "待確認"; } }

        internal Record WithStatus(string status)
        {
            var updated = (Record)MemberwiseClone();
            updated.Status = status;
            return updated;
        }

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
                    profile.Details = profile.Details ?? new ProfileDetails();
                    profile.Weights = profile.Weights ?? new List<WeightEntry>();
                    profile.Medications = profile.Medications ?? new List<MedicationEntry>();
                    yield return profile;
                }
                finally { Array.Clear(plaintext, 0, plaintext.Length); }
            }
        }

        public void Save(Profile profile)
        {
            string path = ProfilePath(profile.Id);
            Directory.CreateDirectory(root);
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

        internal void Delete(Profile profile)
        {
            File.Delete(ProfilePath(profile.Id));
        }

        private string ProfilePath(string id)
        {
            Guid parsed;
            if (!Guid.TryParseExact(id, "N", out parsed))
                throw new InvalidDataException("健康檔案識別碼錯誤。");
            return Path.Combine(root, id + ".profile");
        }
    }

}
