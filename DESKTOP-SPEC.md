# Personal Health CV 桌面版

每位使用者在自己的 Windows 電腦建立健康檔案，匯入報告並確認內容，再產生可帶去看診的醫療 CV。目前提供 Windows 10／11 x64 原始碼建置，開啟方式見 [README](README.md)。

## 使用流程

1. 初次開啟時直接輸入姓名或代稱，按 Enter 或「建立健康檔案」進入 Dashboard。已有檔案時，點一下姓名或代稱卡片即可開啟，清單下方可新增檔案。Dashboard 頁首持續顯示目前開啟的檔案名稱。
2. 可混合選取多份 CSV、Markdown（.md／.markdown）、純文字（.txt／.tsv）及 Word（.docx）報告。舊版 Word（.doc）請先另存為 .docx。
3. 在獨立的大畫面逐份核對，左側預覽原始文字，右側可修正表格欄位並增減紀錄。Word 的圖片或完整版面可用「另存原始檔」取得。黃色欄位標示缺漏或疑似重複。疑似重複逐筆並排比對，可保留舊紀錄或兩筆都保留。
4. 每確認一份即儲存正式紀錄及原始報告副本。結束匯入時保留已確認的報告，下次可重新選檔，程式會提示相同檔案已匯入。整批處理後回到 Dashboard，頁首顯示匯入、略過及失敗份數。
5. 開啟檔案後直接進入原本 Tidewell 樣式的 Dashboard。頁首可匯入、手動新增、列印及切換檔案。空檔案會顯示匯入第一份報告的入口。可從健康紀錄索引開啟既有紀錄，對照原始報告並儲存更正。
6. 列印 CV 時同時顯示預覽和勾選項目。預設包含基本健康摘要、異常與追蹤事項及重要趨勢。以兩頁為目標，預覽會標記第 3 頁起的內容。使用者可取消勾選個別事項和趨勢，也可以照原頁數列印。

## 本機資料保存

- 每份健康檔案獨立保存。程式以 Windows DPAPI 使用目前的 Windows 帳號加密各份健康檔案及原始報告副本。
- 日期無法辨識時由使用者補正。未提供參考範圍或狀態時保留原始結果，並標記缺漏。CV 顯示檔案名稱或代稱。
- 試用建置內嵌一份虛構報告。使用者匯入的檔案與健康紀錄保存在自己的電腦。

## 首個試用版本

雙擊 `desktop\build\PersonalHealthCV.exe`，可選「開啟示範」或建立自己的健康檔案。從 Dashboard 頁首選「匯入報告」或手動新增。要存成 PDF，按「列印醫療 CV」，在預覽中選「列印／另存 PDF」，再選 Windows 的 Microsoft Print to PDF。

試用時可選用 `desktop\demo-report.csv`。CSV、Markdown 表格、Tab 分隔文字及 Word 表格若有「日期、檢查項目、結果」等欄名，程式會預填可核對的紀錄。也可以加上「單位、參考範圍、狀態、類別」。段落式報告可對照左側文字，按「新增一列」逐筆填寫。未填類別時會依常見檢查名稱提供可更正的分類。

文字格式每份上限 2 MB，Word 每份上限 20 MB，內文 XML 上限 12 MB。每份報告最多可確認 1,000 筆紀錄。

Windows Forms 以 Microsoft Edge WebView2 Runtime 載入本機 HTML Dashboard。健康檔案仍存於目前 Windows 帳號的本機應用程式資料目錄，由 Windows DPAPI 保護，含原始報告副本。既有桌面檔案可直接開啟。原專案資料夾的報告可自行選取匯入。

用 `desktop\build.ps1 -Test` 建置試用版。用 `desktop\build.ps1 -Release -Test` 建置正式設定，產物位於 `desktop\build\release`，排除示範按鈕與示範資料。建置可用 `-WebView2Sdk` 指定解壓縮的 Microsoft.Web.WebView2 NuGet 套件根目錄。執行時需將建置產物中的 WebView2 DLL、`PersonalHealthCV.exe.config` 與執行檔放在同一個資料夾。程式支援 PerMonitorV2 DPI 縮放，列印預覽直接依視窗尺寸重新繪製。

## 後續規劃

- Windows 安裝程式、個別檔案密碼與跨電腦加密備份及還原。
- 直接匯入 Excel（.xlsx）、獨立時間欄、段落自動擷取及 PDF／圖片／DICOM 匯入。
- 可選的本機 AI 判讀。Gemma 模型仍在驗證階段。規劃讓使用者點選後擷取，原文與核對欄位以同色標記，確認後才儲存。模型連接方式預留擴充至其他本機模型、連線模型與 AI bot。
