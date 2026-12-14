param(
    [switch]$Test,
    [switch]$Release,
    [string]$WebView2Sdk,
    [string]$TestPdf,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '找不到 Windows .NET Framework 4 編譯器。' }

$sdkFiles = @('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll')
if (-not $WebView2Sdk) {
    $teams = Join-Path $env:LOCALAPPDATA 'Microsoft\TeamsMeetingAdd-in'
    if (Test-Path -LiteralPath $teams) {
        $WebView2Sdk = Get-ChildItem -LiteralPath $teams -Directory | Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName 'x64' } |
            Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Microsoft.Web.WebView2.WinForms.dll') } |
            Select-Object -First 1
    }
}
if (-not $WebView2Sdk) { throw '找不到 WebView2 SDK。請解壓縮 Microsoft.Web.WebView2 NuGet 套件，並用 -WebView2Sdk 指定路徑。' }
$sdk = (Resolve-Path -LiteralPath $WebView2Sdk).Path
$sdkLib = if (Test-Path -LiteralPath (Join-Path $sdk 'lib\net462')) { Join-Path $sdk 'lib\net462' } else { $sdk }
$sdkDlls = @($sdkFiles | ForEach-Object { Join-Path $sdkLib $_ })
$loader = Join-Path $sdk 'runtimes\win-x64\native\WebView2Loader.dll'
foreach ($file in ($sdkDlls + $loader)) {
    if (-not (Test-Path -LiteralPath $file)) { throw "找不到 WebView2 元件：$file" }
}

$output = Join-Path $PSScriptRoot 'build'
if ($Release) { $output = Join-Path $output 'release' }
if ($OutputDirectory) { $output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory) }
New-Item -ItemType Directory -Path $output -Force | Out-Null
foreach ($file in ($sdkDlls + $loader)) { Copy-Item -LiteralPath $file -Destination $output -Force }
$exe = Join-Path $output 'PersonalHealthCV.exe'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$appConfig = Join-Path $PSScriptRoot 'app.config'
$references = @(
    'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Security.dll',
    'System.Web.Extensions.dll', 'Microsoft.VisualBasic.dll', 'System.IO.Compression.dll',
    'System.Xml.dll', 'System.Xml.Linq.dll', 'System.Configuration.dll', 'System.Net.Http.dll'
) | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$references = @($references) + @($sdkDlls | ForEach-Object { '/reference:' + $_ })
$sources = @('HealthData.cs', 'ReportImport.cs', 'DesktopApp.cs', 'FamilyProfileEditor.cs', 'DashboardView.cs', 'MedicalCv.cs', 'LocalAi.cs', 'LocalAiDialogs.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }

$styles = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'dashboard.css'))
$page = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'dashboard.html'))
$script = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'dashboard.js'))
if (-not $Release) {
    $page = $page.Replace('<!-- TRIAL_DEMO -->', '<div class="picker-demo"><button type="button" data-command="demo">開啟示範</button></div>')
}
$dashboard = Join-Path $output 'dashboard.html'
[IO.File]::WriteAllText($dashboard, $page.Replace('/* DASHBOARD_STYLES */', $styles).Replace('/* DASHBOARD_SCRIPT */', $script))
$resources = @("/resource:$dashboard,HealthCv.Dashboard.html")
if (-not $Release) {
    $demo = Join-Path $PSScriptRoot 'demo-report.csv'
    $resources += '/define:TRIAL', "/resource:$demo,HealthCv.DemoReport.csv"
}

& $compiler /nologo /platform:x64 /target:winexe /codepage:65001 "/win32manifest:$manifest" "/out:$exe" @references @resources @sources
if ($LASTEXITCODE -ne 0) { throw '桌面試用版編譯失敗。' }
Copy-Item -LiteralPath $appConfig -Destination ($exe + '.config') -Force
Write-Output $exe

if ($Test) {
    $testDir = Join-Path $PSScriptRoot 'build\checks'
    if ($Release) { $testDir = Join-Path $testDir 'release' }
    New-Item -ItemType Directory -Path $testDir -Force | Out-Null
    foreach ($file in $sdkDlls) { Copy-Item -LiteralPath $file -Destination $testDir -Force }
    $testExe = Join-Path $testDir 'SmokeTest.exe'
    $testSource = Join-Path $PSScriptRoot 'SmokeTest.cs'
    $report = Join-Path $PSScriptRoot 'demo-report.csv'
    & $compiler /nologo /platform:x64 /target:exe /codepage:65001 /main:HealthCv.SmokeTest "/out:$testExe" @references @resources @sources $testSource
    if ($LASTEXITCODE -ne 0) { throw '試用版測試程式編譯失敗。' }
    if ($TestPdf) { & $testExe $report $TestPdf }
    else { & $testExe $report }
    if ($LASTEXITCODE -ne 0) { throw '試用版測試失敗。' }
}
