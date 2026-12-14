using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;

namespace HealthCv
{
    internal sealed class DashboardView : WebView2
    {
        private const string DashboardUrl = "https://healthcv.invalid/dashboard";
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        private readonly string userDataFolder;
        private bool ready;
        private int revision;
        private object snapshot;
        private Timer loadTimeout;
        public event Action<string, int> Command;
        public event Action<string> CreateProfile;
        public event Action<Exception> Unavailable;

        public DashboardView(string userDataFolder = null)
        {
            this.userDataFolder = userDataFolder ?? Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "Personal Health CV", "WebView");
        }

        internal static Stream OpenResource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        internal async void Open()
        {
            loadTimeout = new Timer { Interval = 15000 };
            loadTimeout.Tick += delegate { ReportUnavailable(new TimeoutException("Dashboard 載入逾時。")); };
            loadTimeout.Start();
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
                if (IsDisposed) return;
                await EnsureCoreWebView2Async(environment);
                if (IsDisposed) return;
                var core = CoreWebView2;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) => {
                    bool page = e.Request.Uri == DashboardUrl && e.Request.Method == "GET";
                    e.Response = environment.CreateWebResourceResponse(
                        page ? OpenResource("HealthCv.Dashboard.html") : Stream.Null,
                        page ? 200 : 403, page ? "OK" : "Forbidden",
                        "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                };
                core.NavigationStarting += (s, e) => { e.Cancel = !IsLocalPage(e.Uri); };
                core.NewWindowRequested += (s, e) => { e.Handled = true; };
                core.DownloadStarting += (s, e) => { e.Cancel = true; };
                core.PermissionRequested += (s, e) => { e.State = CoreWebView2PermissionState.Deny; };
                core.WebMessageReceived += Receive;
                core.NavigationCompleted += (s, e) => {
                    if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        ReportUnavailable(new InvalidOperationException(e.WebErrorStatus.ToString()));
                };
                core.Navigate(DashboardUrl);
            }
            catch (Exception ex)
            {
                ReportUnavailable(ex);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && loadTimeout != null)
            {
                loadTimeout.Dispose();
                loadTimeout = null;
            }
            base.Dispose(disposing);
        }

        private void ReportUnavailable(Exception error)
        {
            if (IsDisposed || loadTimeout == null) return;
            loadTimeout.Stop();
            BeginInvoke((MethodInvoker)delegate { if (!IsDisposed && Unavailable != null) Unavailable(error); });
        }

        private void Receive(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!IsLocalPage(e.Source) || IsDisposed) return;
            string command;
            try { command = e.TryGetWebMessageAsString(); }
            catch (ArgumentException) { return; }
            if (command == "ready")
            {
                ready = true;
                Publish();
                return;
            }
            if (!ready) return;
            var parts = command.Split(':');
            int version, index = -1;
            if (parts.Length < 2 || !Int32.TryParse(parts[0], out version)) return;
            if (parts[1] == "create" && parts.Length >= 3)
            {
                string name = command.Substring(parts[0].Length + ":create:".Length);
                BeginInvoke((MethodInvoker)delegate {
                    if (!IsDisposed && version == revision && CreateProfile != null) CreateProfile(name);
                });
                return;
            }
            if (parts.Length > 3 || (parts.Length == 3 && !Int32.TryParse(parts[2], out index))) return;
            if (parts[1] == "rendered")
            {
                if (version == revision && loadTimeout != null) loadTimeout.Stop();
                return;
            }
            BeginInvoke((MethodInvoker)delegate {
                if (!IsDisposed && Command != null && version == revision) Command(parts[1], index);
            });
        }

        private static bool IsLocalPage(string uri)
        {
            return String.Equals(uri, DashboardUrl, StringComparison.Ordinal) ||
                (uri != null && uri.StartsWith(DashboardUrl + "#", StringComparison.Ordinal));
        }

        internal void Update(Profile profile, bool demo, string notice, bool masked = false)
        {
            string today = DesktopApp.TodayText();
            snapshot = new {
                version = ++revision, name = masked ? "***" : profile.Name, demo, notice, masked,
                personal = masked ? null : new {
                    fields = profile.Details.DisplayFields(DateTime.Today.Year).Select(field => new { label = field.Key, value = field.Value }).ToArray(),
                    summary = profile.Summary, height = profile.Details.HeightCm,
                    weights = profile.Weights.Select((entry, index) => new {
                        index, date = entry.Date, kg = entry.Kg, bmi = entry.Bmi(profile.Details.HeightCm), notes = entry.Notes
                    }).OrderBy(entry => entry.date).ToArray(),
                    medications = profile.Medications.Select((entry, index) => new {
                        index, name = entry.Name, dose = entry.Dose, frequency = entry.Frequency, purpose = entry.Purpose,
                        start = entry.StartDate, end = entry.EndDate, physician = entry.Physician, notes = entry.Notes,
                        current = entry.IsCurrent(today)
                    }).OrderByDescending(entry => entry.current).ThenByDescending(entry => entry.start).ToArray()
                },
                records = profile.Records.Select((r, index) => new {
                    index, date = r.Date, item = r.Item, result = r.Result, unit = r.Unit,
                    range = r.Range, status = r.NeedsConfirmation ? "待確認" : r.Status,
                    canReviewStatus = !demo && !masked && r.NeedsConfirmation,
                    category = r.DisplayCategory(), value = r.NumericValue()
                }).ToArray()
            };
            Publish();
        }

        internal void SelectProfile(Profile[] profiles, string error)
        {
            snapshot = new {
                version = ++revision, picker = true, error,
                profiles = profiles.Select(p => p.Name).ToArray()
            };
            Publish();
        }

        private void Publish()
        {
            if (ready && snapshot != null && !IsDisposed) CoreWebView2.PostWebMessageAsJson(json.Serialize(snapshot));
        }
    }
}
