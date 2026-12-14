# Personal Health CV

Personal Health CV 是 Windows 10／11 的本機健康紀錄工具。你可以為自己或家人分開建立健康檔案，匯入歷年的健檢報告，查看異常事項與數值趨勢，再選出重點列印成醫療 CV，方便看診時與醫師核對。

## 目前功能

- **個人與家庭檔案**：以姓名或代稱建立多份健康檔案，從首頁切換、重新命名或刪除。
- **基本資料、體重及用藥**：可填寫出生年份、身高、血型、過敏與病史，管理每筆體重及用藥紀錄。BMI 依目前身高回算。Dashboard 可屏蔽個人資料。
- **批次匯入與核對**：一次選取多份報告，逐份對照原文與擷取欄位。可新增、移除或修正紀錄，確認後才儲存。相同檔案會提示已匯入，疑似重複的紀錄會並排比較。
- **本機 AI**：透過 Ollama 使用 Gemma 或其他已安裝的本機模型。可協助擷取報告欄位、解釋一份報告，或參考目前檔案的檢查紀錄回答問題。
- **健康 Dashboard**：瀏覽檢查時間軸、待追蹤與異常事項及健康紀錄索引。索引可依類別篩選，點檢查項目即可查看與更正。
- **數值趨勢**：按檢查項目及單位呈現各次結果。點開趨勢圖可查看歷次檢查的日期、數值、參考範圍與狀態。
- **醫療 CV**：勾選健康摘要、異常與追蹤事項、重要數值趨勢，在列印前預覽頁數。可列印紙本或透過 Windows 存成 PDF。

## 如何下載與開啟

此分支提供原始碼。從 GitHub 下載後，請先在 Windows 建置執行檔。請使用 64 位元 Windows 10／11、.NET Framework 4.7.2 或更新版本，並安裝 Microsoft Edge WebView2 Runtime。建置另外需要 WebView2 SDK。

1. 在 GitHub 的 `main` 分支按 **Code → Download ZIP**，再解壓縮。也可以用下方 Git 指令下載。
2. 安裝 **Evergreen WebView2 Runtime**。接著開啟 WebView2 SDK 的 NuGet 頁面，下載 `.nupkg`，把副檔名改為 `.zip`，並將內容解壓縮到專案根目錄的 `WebView2` 資料夾。確認其下有 `lib\net462` 和 `runtimes\win-x64\native`。 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download-section) · [WebView2 SDK 1.0.3240.44](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3240.44)
3. 在解壓縮後的專案根目錄開啟 PowerShell，貼上以下指令並按 Enter。

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\desktop\build.ps1 -WebView2Sdk .\WebView2 -Release -Test
   ```

4. 在檔案總管開啟 `desktop\build\release`，雙擊 **`PersonalHealthCV.exe`**。如要移動程式，請把同名 `.exe.config` 和以下三個 DLL 一起放在執行檔所在的資料夾。健康檔案另外儲存在目前 Windows 帳號的本機資料目錄。

   - `Microsoft.Web.WebView2.Core.dll`
   - `Microsoft.Web.WebView2.WinForms.dll`
   - `WebView2Loader.dll`

若習慣用 Git，可在步驟 1 改用以下指令。

```powershell
git clone https://github.com/KubOuO/personal-health-cv.git
cd personal-health-cv
```

想先用虛構資料瀏覽介面，可以在建置命令中省略 `-Release`，然後開啟 `desktop\build\PersonalHealthCV.exe` 並選「開啟示範」。正式建置會省略示範入口和內嵌的示範資料。

## 第一次使用

1. **建立健康檔案**：開啟程式，輸入姓名或代稱，按「建立健康檔案」。已有檔案時，點名稱即可進入，或在清單底部按「新增檔案」。
2. **匯入報告**：在 Dashboard 按「匯入報告」，選取手邊的檔案。若只有紙本，也可按「手動新增」輸入檢查紀錄。
3. **核對資料**：左側顯示原始報告文字，右側顯示日期、檢查項目、結果、單位、參考範圍、狀態與類別。日期、檢查項目與結果為必填。可按「新增一列」補上其他檢查，或用「另存原始檔」查看 Word 圖片與排版。
4. **確認加入**：每確認一份，就將該份紀錄與原始檔副本存入目前開啟的健康檔案。之後可從健康紀錄索引點選項目更正。
5. **列印或存成 PDF**：按「列印醫療 CV」，勾選想交給醫師的項目，在預覽確認頁數後按「列印／另存 PDF」。要儲存 PDF，請選 **Microsoft Print to PDF**，再選擇檔名與位置。預覽以一至兩頁為目標，也可照實際頁數列印。

## 管理自己與家人的資料

從 Dashboard 按「切換健康檔案」回到選擇畫面。每張檔案卡片下方可按「重新命名」修改姓名或代稱，原有紀錄會保留。按「刪除」後會再次確認。確認刪除後，該人的健康資料與檔案內的原始報告副本無法復原。

1. 在 Dashboard 第一區按「編輯基本資料」，填寫想保留的欄位與健康摘要。身高以公分輸入，留白時只顯示體重。
2. 在「體重／BMI」按「新增體重」，輸入日期、公斤數及選填備註。表格可從「編輯」修正或刪除單筆，同一天可以保留多筆。修改身高後，所有歷史 BMI 都會依目前身高重新計算。
3. 在「目前用藥」按「新增用藥」，至少填藥名與開始日期。結束日期留白代表持續中。可展開「完整用藥紀錄」，查看、編輯或刪除過去或尚未開始的用藥。
4. 出示 Dashboard 前可按「屏蔽個人資料」，遮罩名稱與個人摘要，隱藏體重和用藥區。列印內容由預覽中的勾選決定。「基本資料」「體重／BMI 趨勢」「目前用藥」預設不勾選。

舊版加密健康檔案可直接開啟。新增的欄位與既有的檢查資料一起存於原本的健康檔案。

## 匯入格式與範例

| 檔案格式 | 如何帶入資料 |
| --- | --- |
| CSV（`.csv`） | 第一列須包含日期、檢查項目、結果。欄位對應後，會逐列預填。 |
| Markdown（`.md`、`.markdown`） | 有上述欄名的 Markdown 表格可預填。段落可對照左側原文手動填寫。 |
| 純文字（`.txt`、`.tsv`） | 以 Tab 分隔且有上述欄名的資料可預填。一般段落可對照原文手動填寫。 |
| Word（`.docx`） | 有欄名的檢驗表格、欄位式病例及日期開頭的常見影像或功能檢查段落可預填。舊 `.doc` 請先另存成 `.docx`。 |

Word 可用「檢查日期」「檢查項目」「檢查結果」標出各筆紀錄，並保留多行所見及結論。檢驗表格若共用日期，可在表格前標示「採檢日期」。影像報告可從「【報告內容】」或常見器官小節帶入原文，「腹超」會帶入為「腹部超音波」。標題下方的獨立民國日期會轉成西元。請核對預填日期是否為實際檢查日，日期空白時可在核對畫面補上。掃描或圖片型 Word 目前需對照原檔手動輸入。

表格也可以包含「單位」「參考範圍」「狀態」「類別」。缺少參考範圍時顯示「未提供參考範圍」，缺少狀態時顯示「待確認」。日期建議使用 `YYYY-MM-DD`。文字檔每份上限為 2 MB，Word 每份上限為 20 MB，且內文 XML 上限為 12 MB。每份報告最多 1,000 筆紀錄。

```csv
日期,檢查項目,結果,單位,參考範圍,狀態,類別
2026-10-08,空腹血糖,94,mg/dL,70–99,正常,血液檢查
```

可用 [虛構健檢報告](desktop/demo-report.csv) 練習。手邊若是 Excel 表格，可先另存為 **CSV UTF-8**，核對欄名後再匯入。直接讀取 `.xlsx`、獨立時間欄及 PDF／圖片匯入目前列為後續功能。

## 使用本機 AI

1. 若專案旁已有 `desktop\build\gemma-benchmark` 的 Ollama 與 Gemma 模型，程式會在開啟 AI 視窗時載入。首次安裝的電腦可安裝並啟動 Windows 版 Ollama，再用 PowerShell 下載下列任一模型。為維持離線使用，可先在 Ollama 關閉雲端功能。 [Ollama for Windows](https://ollama.com/download/windows) · [Ollama 離線設定](https://docs.ollama.com/faq#how-do-i-disable-ollama-s-cloud-features)

   ```powershell
   ollama pull gemma4:e2b-it-q4_K_M
   ```

   較小的 E2B 約 4.6 GB。電腦記憶體和顯示記憶體較充足時也可以下載 E4B（約 6.6 GB），或選擇已安裝的其他本機文字模型。

   ```powershell
   ollama pull gemma4:e4b-it-q4_K_M
   ```

2. **擷取欄位**。在匯入核對畫面按「AI 判讀」→「開始判讀」。它會使用左側的報告文字。長報告可先反白選取要處理的段落，每次最多 6,500 字元。帶回來的欄位可以點選，左側會用相同顏色顯示對應原文。核對、修正後按「確認加入」才會存檔。每次判讀可補入新草稿，現有草稿仍可編輯或移除。
3. **詢問報告或歷次紀錄**。核對視窗按「詢問這份報告」，或從 Dashboard 頁首按「本機 AI」。選模型，輸入問題後按「送出問題」。可取消勾選「參考目前健康檔案的檢查紀錄」做一般問答。檢查紀錄較多時會依問題與日期取出相關片段。對話可按「清除對話」，視窗關閉後也會清除。
4. **核對已匯入的狀態**。在 Dashboard 的「檢查活動」點選該筆的「待確認 · AI 判讀」，選模型後按「開始判讀」。可查看狀態建議、原文依據與說明。按「採用建議」才會儲存該筆的新狀態。資料不足時保留「待確認」。

程式只將此次選用的文字送到這台電腦上的 Ollama。模型回答可能有誤，醫療決策請以原報告及醫師意見為準。掃描或圖片型報告仍需先取得可讀文字。

## 資料保存

- 健康檔案與匯入的原始報告副本儲存在 `%LOCALAPPDATA%\Personal Health CV\Profiles`。程式以 Windows DPAPI 使用目前 Windows 帳號保護資料，日常使用可離線進行。
- GitHub 版包含程式碼、說明及虛構的測試報告。原始健檢資料、健康檔案與建置輸出保存在本機。另存的原始報告或 PDF 由使用者自行管理。
- 目前的加密檔案與 Windows 帳號綁定。跨電腦的加密備份與還原仍在規劃。

## 開發與測試

桌面程式以 C# Windows Forms 管理檔案、核對視窗及列印，透過 WebView2 顯示內嵌的 HTML、CSS 和 JavaScript Dashboard。

| 位置 | 用途 |
| --- | --- |
| [`DesktopApp.cs`](desktop/DesktopApp.cs) | 健康檔案入口、匯入核對、手動編輯、列印預覽 |
| [`HealthData.cs`](desktop/HealthData.cs) | 紀錄模型與本機加密儲存 |
| [`ReportImport.cs`](desktop/ReportImport.cs) | 報告讀取、欄位擷取與原文預覽 |
| [`DashboardView.cs`](desktop/DashboardView.cs) 和 `dashboard.*` | 桌面與 Dashboard 的資料交換與視覺呈現 |
| [`MedicalCv.cs`](desktop/MedicalCv.cs) | 醫療 CV 排版及列印 |
| [`SmokeTest.cs`](desktop/SmokeTest.cs) | 使用虛構資料驗證匯入、檔案儲存與 CV 繪製 |

`-Test` 會在建置後執行測試。更多設計與規劃可參閱 [桌面版規格](DESKTOP-SPEC.md)。
