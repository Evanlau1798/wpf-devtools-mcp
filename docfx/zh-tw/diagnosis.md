# 如何驗證診斷結果

[English](../diagnosis.md)

## 查詢執行中的 WPF 偵錯視窗

每個 Server 同時只能保留一個事後選取的專案。要換專案，請先停止前一個選取工作。

自含式 .NET 8.0.34 請依[既有視窗接入說明](reference/tools/index.md#wpf8)操作。以下是 .NET 10 流程。如果故障已經出現，請保留程式與 MCP Server。依[原始碼建置說明](https://github.com/Evanlau1798/wpf-devtools-mcp#try-the-wpf-source-build)，在開發主機用 `Select-WpfDebugProject.ps1` 選定本機專案的執行檔。限自己信任的 .NET 10 x64 WPF 偵錯專案，使用已安裝的框架，保留偵錯符號並關閉最佳化。請選取 `bin/<組態>/<目標框架>` 下的執行檔。.NET 10 Windows 專案可以在 `bin/` 後加上 `x64/`，或在目標框架後加上 `/win-x64`，兩者也可同時出現。請使用原建置目錄，避開 `publish` 子目錄。主機必須能辨識這次使用的 Server。連線時使用選取結果中的程序與主視窗。若 Windows 未提供主視窗代號，請只保留 WPF 主視窗可見。即使設定了 `ShowInTaskbar="False"`，仍可用相同方式選取。`connect` 本身不會啟用程式。

使用 `wpf-attach` 時可在原視窗查具名按鈕、命令綁定及具名 TextBlock 的文字綁定。在 `get_ui_summary` 選擇 `buttons`、`commands` 或 `boundText`，再依下方相應步驟查詢。即使屬性有標記，事後接入也會回報 `sourceReadAvailable=false`，並拒絕 `read_binding_number`。選取工作最多持續 30 分鐘，停止工作、關閉視窗或 Server 退出都會撤銷存取。檢查器可能留到應用程式結束。同一工作內重連會保留接入方式並回報 `reusedExistingHost`，請重新取得目標及元素代號。

開始新的偵錯工作時，也可用 `Start-WpfDebugApp.ps1` 啟動程式，或在指定視窗啟用 SDK。偵錯啟動會在子程序載入檢查器，只開放主視窗。使用 .NET 10 時，請保留依賴共用執行階段的 WPF 完整建置輸出，執行檔旁須有同一次建置的 `.runtimeconfig.json`。檔案遺漏或無法讀取時，請重新建置。這個啟動器無法讓 .NET Framework 4.8 專案使用目前的檢查器。

工具是否需要確認由 MCP 主機決定，DevTools 不會另外彈窗。SDK 會核對實際 Server 執行檔路徑。兩個框架都核對 Windows 使用者 SID、完整性 SID 與 Windows 工作階段（Process.SessionId）。請使用同一互動桌面。未驗證同一工作階段內不同登入身分之間的隔離。能以您的身分執行該 Server 的其他用戶端，也能查詢已啟用的視窗。

任務已指定程序或視窗時，請在 `connect` 帶入已知的 `processId`、`windowHandle` 或兩者，也可搭配 `framework="winui"`。這些條件只會縮小已啟用的候選範圍。收到 `TargetNotEnabled` 時，保留原程序並停止，不要省略條件重試或自行另開程式。.NET 10 WPF 直接整合 SDK 會回報 `wpf-sdk`，透過偵錯啟動則為 `wpf-launch`。請一併重建 Server 與 Inspector。自含式 .NET 8.0.34 x64 開發程式可選擇[事後接入、偵錯啟動或隔離式 WPF SDK](reference/tools/index.md#wpf8)。模式分別為 `wpf-attach-net8`、`wpf-launch-net8` 和 `wpf-sdk-net8`，請先核對 `connect` 回傳的能力，再選用下方的診斷步驟。

如果想先列出候選視窗，WPF 可呼叫 `get_processes()`，WinUI 3 則用 `get_processes(framework="winui")`。清單只列已提供診斷端點的視窗，每筆包含程序代號、視窗控制代碼及執行檔名稱，省略完整路徑與視窗標題。`architecture` 是程序架構。`runtimeModule` 僅在觀察到唯一的 `coreclr.dll` 或 `clr.dll` 時列出該模組名稱。Windows 回報程序有套件身分時，`hasPackageIdentity` 為 true，包含使用外部位置的套件。沒有套件身分時為 false。這三欄無法確認時均可為 null。伺服器不讀取套件名稱，也不能只憑身分判定安裝方式或是否能連線。自含單檔可能內嵌執行階段。WPF 連線後用 `ping` 確認執行階段版本。新版 WinUI SDK 會在連線時回報目標的 .NET `runtime` 和程序 `architecture`，每次 `ping` 核實連線後才傳回這兩欄。同窗使用 WinApp 也適用。舊 SDK 或只有 WinApp 時這兩欄未知。升級時先更新伺服器，再更新 SDK。清單本身無法保證可連線。可沿用 `connect` 的 `processId` 與 `windowHandle` 縮小範圍。判定視窗不存在前須先確認 `truncated`。

懷疑連線卡住時，可呼叫 `ping(targetId)`。WPF 的 `wpf-dispatcher` 表示所選視窗的 Dispatcher 已回應，附上實際執行階段和架構。WPF 往返時限為三秒。WinUI 的 `winui-surface` 表示同一個可見的 DevTools Surface 及根節點仍在，需另看 SDK Dispatcher 的回應才能判斷 UI 執行緒狀態。`elapsedMs` 包含傳輸時間，WinUI 也包含啟動 CLI 的時間。成功時原元素代號仍有效。逾時後請重新連線到原視窗，並重新取得代號。

所有工具的參數名稱須與 `tools/list` 的大小寫相符。舊版 `windowFilter`、`selectionStrategy` 等參數會得到 `UnknownArgument`。請先核對原本要查的視窗，再用新版識別方式連線。

1. 自動探索時呼叫 `connect()`。一個視窗直接取得 `targetId`。收到 `AmbiguousTarget` 時，依已知的程序 ID 和視窗控制代碼比對，60 秒內用 `connect(choiceId)` 指定。無法分辨就停止。候選不包含視窗標題或程式路徑。
2. 呼叫 `get_ui_summary(targetId)`，依按鈕名稱與位置區分同名項目。每次重新取得摘要，舊元素代號就會失效。摘要若被截斷，無法斷言其他按鈕不存在。
3. 呼叫 `get_interaction_readiness(targetId, elementId)`，查看按鈕和祖先的有效值與屬性來源。只有子項被強制轉值的資訊，無法確定原因。命令仍未求值。 WinUI SDK 有 `buttonState` 時，請改用 `sdkName` 選取內建 `Button`，不使用 WPF 摘要。`hitTestBlockedDepth` 為 0 表示按鈕本身的 `IsHitTestVisible` 為 false，1 表示第一個 false 出現在視覺父項，null 表示沿途到應用程式內容根都未發現 false。已啟用的按鈕仍可能被覆蓋，因此 `pointerHit` 會保留 `Unknown`。
4. 呼叫 `disconnect(targetId)` 結束連線。每條連線最多 30 分鐘。要停止接受新連線，請關閉視窗。整合 SDK 的程式也能由開發者取消監聽。

## 定位同名控制項

1. 呼叫 `get_visual_tree(targetId, pageSize=32)`。WPF 從視窗開始，WinApp 從已連線的 DevTools Surface 開始。WinUI SDK 有 `visualSubtree` 時，先以 `select_winui_field` 的 `sdkName` 選取，再於首個樹查詢傳入該 `elementId`。未具名且已實現的 ItemsRepeater 或 ListView 列可用 [SDK 索引選取](reference/tools/index.md#inspect-an-unnamed-realized-row)。同窗雙來源省略根時走 WinApp。SDK 頁面標記 `source="sdk"`，只列結構，不核發子項操作代號。遇受保護輸入或巢狀清單會停止深入，判斷缺項前請查 `relation.skipped`。實例無法核實而回覆 `TreeUnavailable` 時請重新查詢。根節點的 `index` 與 `depth` 都是 0。每頁預設 48 個節點，最多 64 個。
2. 用 `parentIndex` 追溯各候選所在容器。若有 `nextCursor`，只帶 `targetId` 與 `cursor=nextCursor` 繼續呼叫。每個游標只可使用一次。只合併 `snapshotId` 相同的頁面。遇到 `TreeChanged` 或 `StaleCursor` 請重新查詢。
3. 如需縮小範圍，另開查詢並指定 `elementId`、深度上限 `depth` 或型別短名 `filter`，例如 `Button`。型別須完全符合。設定 `compact=true` 會省略名稱與子節點數。篩選請用工具顯示的型別。WinUI DevTools 顯示的模板子項型別可能比應用端的 .NET 型別更具體。篩選保留前序走訪的索引，父節點可能位於其他頁或不在篩選結果內。需要追溯路徑時請保留完整結果。
4. 非空的樹節點代號可交給 `get_visual_count` 或當作新樹的根。可見的 WPF 按鈕也能查 `get_interaction_readiness`。命令資訊仍須使用命令摘要。查文字時請使用 WPF 綁定文字摘要或以 `select_winui_field` 選取靜態 WinUI 欄位。

另開樹查詢會取代樹代號和游標。重新取得 WPF 摘要或重新選定 WinUI 欄位也會清除它們。密碼控制項和下層節點不提供名稱及代號。樹查詢不回傳文字值。代號為空的節點只提供結構，包含 WinUI 已辨識的回收分支。WinUI 樹代號只識別視覺物件。同一物件可以換綁資料而保留 handle，請勿用樹代號、名稱或位置推斷資料列身分。

`visited` 是指定深度內篩選前的節點數，`matched` 是所有頁面符合條件的數量。WinApp 的 `scanned` 包含整個 Surface，SDK 子樹則等於 `visited`。`elapsedMs` 是這次查詢的時間。若還能翻頁、`depthLimited` 為真或 `skippedBranches` 大於零，`truncated` 就會為真。若受深度限制，須另開查詢調整深度。省略深度可走訪 12,000 個節點及傳輸限制內的所有層級。超限失敗時不會回傳部分樹。

## 比對 WPF 邏輯父層和視覺父層

用 `get_logical_tree(targetId)` 查看邏輯內容的歸屬。只查表單的一部分時，可指定有效的視覺 `elementId`。TextBlock 可能有 Run、Span 或 String 子項。直接加入 ItemsControl 的項目可能出現在邏輯樹。透過 ItemsSource 提供的項目可能只在產生的視覺容器中顯示。查詢僅列出結構與型別，不回傳文字、資料值或新的元素代號。

設 `compareVisual=true`，在同一次 Dispatcher 操作中取得兩棵樹。例如某個 TextBlock 的邏輯父層是 ContentControl，視覺父層卻是模板建立的 ContentPresenter。先找到邏輯樹上的 TextBlock，依 `relation.otherIndex` 找到相同實例，再比較兩邊的 `parentIndex` 路徑。

- `relation.side` 標示所屬的樹。邏輯樹在前，視覺樹在後，兩個根的深度均為 0。索引以篩選及分頁前的合併結果為準。
- `Both` 表示同一物件在兩邊都出現。`LogicalOnly` 和 `VisualOnly` 表示另一邊查無對應物件。深度限制、略過分支或身分不明導致無法判斷時會回覆 `Unknown`。名稱相同不足以配對。
- `relation.skipped` 標示受保護的輸入分支（`PasswordBox`、`TextBoxBase`）或自訂子項存取方法。這些分支省略子項數。`truncated` 為真時，查看 `skippedBranches`、`depthLimited` 與 `nextCursor`。 若通往指定子樹的路徑經過受保護分支或自訂視覺子項存取方法，工具可能在走訪前回覆 `TreeUnavailable`。請從視窗根節點重查，並核對略過的分支。

深度、篩選、精簡與每頁筆數的用法和視覺樹相同。兩棵樹合計上限 12,000 筆。續頁只將 `targetId` 和 `cursor` 傳給 `get_logical_tree`。若找不到被型別篩選排除的父層，請移除篩選再查。遇到 `TreeChanged` 或 `StaleCursor` 請重查。新開邏輯樹、視覺樹或摘要會讓先前的邏輯樹游標失效。邏輯樹查詢會保留現有視覺代號。

## 核對 WinUI 3 SDK 子樹的內容歸屬

確認 SDK 能力含 `logicalTree`。用 `select_winui_field` 的 `sdkName` 選取唯一已載入的元素，將取得的 `elementId` 傳給 `get_logical_tree`。已選取的清單回收列不能當作根。WinApp 視覺代號無法定位 SDK 元素。同窗雙來源時也只由 SDK 提供這份結果。

邏輯側涵蓋 Panel 子項、Border 子項、直接設在本機的內容元素，以及 TextBlock 和 Span 的行內集合。SDK 核對各框架元素的擁有者。可設 `compareVisual=true`，看 Button 和內容之間在視覺側多出的 ContentPresenter。即使跨頁也可用 `relation.otherIndex` 配對。不回傳文字、項目資料或新的元素代號。

SDK 略過輸入分支（`Protected`）、項目控制項與重複器（`Items`），以及無法核實的內容，例如綁定運算式（`Unverified`）。找不到配對時可能標為 `Unknown`。沿用上述 WPF 分頁參數。開始新的 SDK 樹查詢或換選元素會使游標失效。樹改變或游標過期時，從有效的 SDK 選取重新查詢。

每次續頁前，SDK 都會重新核對結構與元素實例。`TreeChanged` 表示確認有差異。即使畫面看來相同，弱參照失效也可能使查詢回傳 `TreeUnavailable`。請捨棄失敗快照的全部頁面，改從較小的根查詢或降低深度，盡量在一頁內取得結果。兩次取樣無法證實期間發生的變動。

## 查 WPF 登錄名稱與重建版面

用 `get_namescope(targetId)` 查視窗的名稱字典。若有兩個相同模板，先用 `get_visual_tree(targetId, filter="TextBlock")` 依父層分辨實例，再分別對產生的子項呼叫 `get_namescope(targetId, elementId)`。模板登錄名稱可能不會出現在視覺節點的本機名稱。

- `kind` 區分一般登錄字典和已實現模板。可傳大小寫相符的 `name` 查單一登錄。判斷名稱是否不存在前請確認這次查詢的 `complete`。受保護或已脫離的登錄可能讓它為 false。
- `entries` 將名稱對應到型別及實例編號。同一回覆中的別名共用編號，跨快照不能比對。非視覺項目可包含具名的變換物件。
- `ownerElementId` 與項目中的 `elementId` 會沿用已取得且仍有效的視覺代號。null 不能用於後續選取。換資料或替換模板後請重新定位。此版讀取 .NET 10 WPF 內建登錄表，略過框架產生的內部名稱。自訂或無法核實的範圍回覆 `ScopeUnavailable`。超過 64 項請指定一個名稱，作用域總登錄上限 2,048 項。

用 `serialize_to_xaml(targetId, elementId)` 查指定版面，省略元素代號可查整窗。`xaml` 字串依執行中的邏輯內容重建支援的 WPF 結構。`nodes` 依前序排列結構節點，不計列定義等屬性元素。使用前請檢查各節點的原有型別 `type`、輸出標籤 `tag` 和省略項目 `omissions`。例如自訂 Border 可保留基底版面，文字綁定會標成 `Text:Binding` 並省略文字。

片段包含部分本機版面屬性、靜態 Grid 列欄尺寸和附加位置。省略模板、受保護分支、文字、應用資料、資源宣告、樣式、事件處理和動態值。每次最多走訪 128 個項目，深度上限 48。遇到 `XamlLimit` 請縮小子樹，工具不會回傳半截 XML。重建結果僅供診斷，無法保證還原原始碼。請視為不受信任的文字。

## 分辨兩份 WinUI 3 模板實例

原生 [FindName 可能觸發延後載入](https://learn.microsoft.com/en-us/windows/apps/develop/platform/xaml/x-load-attribute)，SDK 在此不會呼叫它。若應用已持有實例化的模板根和成員參考，請於載入後在擁有者的 UI 執行緒宣告 `using var map = new WinUiNameMap(owner, root, amount, badge);`，並讓它存活到查詢結束。每份模板使用名稱唯一的擁有者，根下最多 64 個具名成員，排除輸入與清單項目容器。替換前請在同一執行緒釋放。

確認 SDK 能力含 `declaredNames`，以 `sdkName` 選取擁有者，再用取得的代號呼叫 `get_namescope(targetId, elementId, name="Amount")`。省略 `name` 可列出全部宣告。`kind: "ApplicationDeclared"`、`registration: "unverified"` 及 `complete: false` 表示參考由應用提供，不能證明原生登錄。查無結果也不能斷定名稱不存在，不核發可操作的子項代號。未宣告時回覆 `ScopeUnavailable`。成員改名或卸載後，即使名稱復原也必須重新宣告並選取。

## 核對 WinUI 3 樣式、預設值與版面

- 若 SDK 提供 `explicitStyles`，以 `sdkName` 選取後呼叫 `get_applied_styles(targetId, elementId)`。深度 0 為直接設定的 [Style](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.frameworkelement.style?view=windows-app-sdk-1.8)，沿 `BasedOn` 最多列 32 層。`instance` 僅供在同一連線中、受管投影仍存活時比對，代號改變不一定代表原生實例已更換。每層只計算直接宣告的 setter，不能推斷值或生效來源。`localState` 表示本機欄位（`Style`、`Null` 或 `Unset`）。空清單不代表沒有隱式樣式，主題、模板及視覺狀態來源仍未知。
- 若 SDK 提供 `templateBindings`，對選取的控制項呼叫 `get_template_tree(targetId, elementId)`。先看 `evidence`。`TemplatedParentBinding` 表示從 `nodes[0]` 依 `parentIndex` 連接的每一項，都有 Width、Height、Opacity 或 Visibility 的既存綁定，且[來源物件](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.data.bindingexpression.dataitem?view=windows-app-sdk-1.8)就是控制項。`FrameworkTemplatePart` 僅列一個直接視覺根，實例須與 `ItemsView.ScrollView` 或 `ScrollView.ScrollPresenter` 相同。若中間隔著 Grid，無法據此推論該 Grid 的歸屬。`skippedBranches` 是略過的分支數。名稱未核實登錄，同名無法證明歸屬。`TemplateUnavailable` 不代表沒有模板。
- 對以 `sdkName` 選取的 WinUI 3 內建元素，先確認有 `propertyMetadata`，再以 `get_dp_metadata(targetId, elementId, propertyName="Width")` 查[該型別的預設值](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.dependencyproperty.getmetadata?view=windows-app-sdk-1.8)，不是目前生效值。支援 Width、Height（含 Actual、Min、Max）、HorizontalAlignment、VerticalAlignment、Opacity、Visibility、StackPanel.Orientation，以及 Grid 的 Row、Column、RowSpan、ColumnSpan。Grid 屬性必須加上 `Grid.`。SDK 回報識別項的擁有者，不推斷登錄歷史。原始登錄型別與 WPF 專屬旗標為 null，不支援自訂目標或屬性。若 SDK 另有 `layoutBindings`，除唯讀的 ActualWidth 和 ActualHeight 外，同一批屬性都可用 `get_bindings` 查詢。例如三個相同的寬度可以分別來自常數、`x:Bind` 或一般 Binding。只有最後一個有一般綁定運算式，`Unknown` 不能代表常數。有 `layoutValues` 時可對相同的可寫屬性呼叫 `get_dp_value_source`，比較 `value` 和[動畫基準值 `animationBase`](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.dependencyobject.getanimationbasevalue?view=windows-app-sdk-1.8)。例如綁定的寬度仍以 41.5 為基準，動畫期間顯示 81.5。兩者相同也不能排除動畫。`localState` 只表示是否有本機值，`bindingExpression` 只表示能否觀察到一般綁定。SDK 回 `baseSource: "Unknown"`，不提供修改代號。
- 先確認 SDK 能力含 `serializeToXaml`。用 `select_winui_field(targetId, sdkName="SaveButton")` 選取名稱唯一、已載入的元素，再呼叫 `serialize_to_xaml(targetId, elementId)`。WinApp 的代號、回收清單項目或單獨的視窗代號都不能指定這棵子樹。SDK 未提供這項能力時，工具回覆 `Unsupported`。

這是執行期觀察結果（`source: "sdk"`、`projection: "runtimeReconstruction"`）。按前序走訪輸出的 XML，依索引和父節點核對 `nodes`。SDK 只沿已確認歸屬的內容重建，不跟隨模板的視覺包裝層。支援 Grid、StackPanel、Border、ContentControl、Button、CheckBox、RadioButton、ToggleButton、TextBlock 與 Image。自訂型別可用受支援的基底代替。Grid 列欄定義、模板、輸入分支、文字與未確認歸屬的內容都會省略，請查看每個節點的 `omissions`。

`observed` 只列片段中實際輸出的佈局屬性，每種只列一次。Width、Height 和 StackPanel 的 Orientation 可顯示當下的本機值，來源仍未知（`layoutSource: "unknown"`、`sourceXaml: "unavailable"`）。例如 `Dynamic:Width` 表示偵測到綁定而省略寬度；看到 41.5 也無法排除 `x:Bind`。請勿把片段當成可信任的標記載入。元素被替換時請重新選取（`StaleElement`），遇到 `XamlUnavailable` 請選支援的根元素，遇到 `XamlLimit` 請縮小子樹（最多走訪 128 個節點，深度上限 48）。

## 比對 WPF 按鈕的樣式與模板

從 `get_visual_tree` 選取按鈕本身。若兩個按鈕外觀相同，分別用各自的 `elementId` 進行以下查詢。

1. 呼叫 `get_applied_styles(targetId, elementId)`。檢查 Style 屬性的 `baseSource` 和 `isExpression`。隱式樣式可能為 `ImplicitStyleReference`。明設 null 可能顯示 `Local` 且只剩主題。
2. 依 `layer` 分開看 `Style` 和 `Theme`。每層從深度 0 開始，沿 BasedOn 逐層往上。每一列列出目標型別、直接宣告的 setter 數和屬性名稱。計數也包含事件 setter。查某個屬性實際由哪一層提供，請再用 `get_dp_value_source`。
3. 呼叫 `get_template_tree(targetId, elementId)`。先檢查 `state`。可能未指定模板（`NoTemplate`）、已有模板但尚無根（`NotRealized`）或已產生實例（`Realized`）。查詢不會要求套用模板。
4. `nodes` 的 `parentIndex` 以本次陣列的零起算位置為準。只沿同一控制項的 TemplatedParent 關係往下。外部內容、巢狀模板、受保護分支與自訂視覺子項會計入 `skippedBranches`。只有核實登錄表後才提供模板名稱。`hasPartPrefix` 表示名稱以 PART_ 開頭。這不能證明控制項宣告了同名必要部件。只沿用仍有效的視覺代號，重建後請重新定位。

.NET 10 WPF 的樣式查詢上限為共 64 層和 512 個 setter。ControlTemplate 支援最多 256 筆、檢查 512 個節點，不支援文字輸入控制項及自訂視覺存取路徑。超限回覆 `StyleLimit` 或 `TemplateLimit`，不提供不完整清單。WinUI 3 請分別檢查 SDK 的 `explicitStyles` 和 `templateBindings`。只用 WinApp 時不支援這兩項。

## 判讀 WPF 觸發條件與生效項目

呼叫 `get_triggers(targetId, elementId)`。在選定的 .NET 10 WPF 元素上，查已套用樣式、主題、控制項本身的 ControlTemplate 和元素事件宣告。若要查模板中的條件，請選取擁有模板的控制項。

- 先看 `layer`、BasedOn 的 `depth` 和該層的 `order`。再看 `conditions` 的屬性、簡單 Binding 路徑、可提供的純量預期值、證據和 `match`。多條件需全部 `Matched`。一項確定不符合就回 `Unmatched`。缺少條件運算式時可見 `ExpressionNotCreated`，查詢不會為此建立 Binding。自訂物件不作比較，字串值不回傳。
- 查每個 setter 的 `effect`。例如條件符合，但本機 Width 仍使 setter 成為 `Overridden`。條件未符合時回 `Inactive`。有同層競爭且能核實時，`winnerIndex` 是本次 triggers 陣列內從零起算的勝出列。只判定能確認優先序和純量宣告的生效者。未核實的高順位候選、動畫或運算式可能使結果為 `Unknown`。條件未知時，較低順位的樣式 setter 或預設值不足以證明它已被覆蓋。主題觸發器勝出時，`layer` 為 `Theme`，`baseSource` 為 `DefaultStyleTrigger`。
- `Event` 僅描述事件宣告，不提供發生紀錄。此版不涵蓋 DataTemplate 的條件。超過 128 個宣告、條件和 setter 合計超過 512 筆或傳輸超限回覆 `TriggerLimit`。指定範本部件尚未實現、受保護或無法驗證時可能回覆 `TriggersUnavailable`。

## 找出含有指定鍵的資源字典

呼叫 `get_resource_chain(targetId, elementId, resourceKey)`，指定最多 256 個 UTF-16 碼元、區分大小寫的完整字串鍵。空字串和空白字串各自精確比對。可加上 `propertyName`，例如 `MinWidth`，核對本機資源運算式。同名屬性請附註冊擁有者。WinUI 3 的字典走訪仍回 `Unsupported`：測試中，呼叫 `ContainsKey` 或只列舉 `Keys` 都會建立原本[延遲載入的資源](https://learn.microsoft.com/en-us/windows/apps/develop/performance/optimize-xaml-loading#optimize-resources-and-resource-dictionaries)。數值吻合不能證明是哪個鍵供值。

- **限制。** .NET 10 WPF 最多走訪 64 個元素、128 個樣式、128 次字典和 16,384 個項目。超限回 `ResourceLimit` 且不回傳部分結果。無法驗證視窗路徑或儲存方式時可能回 `ResourcesUnavailable`。
- 按查找順序讀取 `chain`。每一列對應一份已存在的字典。`distance` 從所選元素開始計算框架父層數，Application 列沒有距離。依序檢查元素、樣式及 BasedOn 鏈、模板、主題樣式，再往上查祖先和應用程式。會考慮屬性本身的排除規則與繼承邊界。未查系統資源。先查字典自身，再按加入順序反向走訪合併字典。`parentIndex` 對應本次陣列中從零起算的上層字典列，`mergedIndex` 是合併集合中的原始索引。`dictionaryId` 只適用於目前連線內的比對。
- 在 .NET 10，查找進入父層時會套用該層的 `Skip…Now`。若直接從該元素起查，仍可能查到自身和外層的鍵。`Skip…Next` 會先查自身再跳轉。`SkipToApp` 表示查找轉向應用程式，即使當時沒有 Application 物件也保留此資訊。
- `firstMatchId` 指向第一份含有相同字串鍵的字典。若為 null，代表在 `boundary` 所示範圍內找不到此鍵。查詢不展開資源值或延遲項，也無法還原先前的解析結果。實測停用主題時，重新查找得到 160，控制項仍使用 207。請另以 `get_dp_value_source` 核對實際值。
- `reference` 可核實本機 `DynamicResource`，或以 `DifferentKey` 表示使用了其他鍵，保留其他鍵的內容。無法確認時回 `Unknown`，省略屬性時回 `NotRequested`。常數與已解析的靜態引用可能完全相同。指定屬性時，原始宣告 `declaration` 仍為未知。沒有應用程式提供的記錄時，`resolution` 也為 `Unknown`。
- **WPF SDK 的歷史記錄。** 若開發版已在視窗初始化時接收 [StaticResourceResolved](https://learn.microsoft.com/en-us/dotnet/api/system.windows.diagnostics.resourcedictionarydiagnostics.staticresourceresolved)，請在原處理常式中，僅對這個視窗且已確認不含敏感資訊的事件同步呼叫 `WpfInspectionHost.RecordStaticResource(this, e)`。只支援視窗的 Dispatcher 上、`Initialized` 之前的內建 Button `Width` 和 `Height`。請使用配套的 SDK 與 Server。SDK 不會啟用全域診斷、註冊事件或重播查找。
- 有 `reportedStaticResources` 時，指定屬性和正確的鍵。若 `resolution=ApplicationReported`，`reportedResolution.dictionaryId` 是應用程式記錄的原字典。例如初次解析得到 140，之後在按鈕加上同鍵 207，`firstMatchId` 會改變，記錄的字典不變。`sequence` 和 `reportedAtUnixMs` 是回報順序和時間，並非獨立驗證的解析時間。這不能證明目前仍由該字典供值。同一實例與屬性有多筆記錄、原字典已離開查找鏈或視窗超過 128 筆時不採用該記錄。

## 擷取單一 WPF 元素

確認連線能力含有 `elementScreenshot`。需要看實際繪圖時，以最新的視覺樹或摘要代號呼叫 `element_screenshot(targetId, elementId)`。三種 WPF 接入都使用已連線的程序和視窗。WinUI 3 目前回覆 `Unsupported`。

- 回覆包含一個 MCP `image` 區塊，`data` 是 Base64 PNG。文字和結構資料只列中繼資料。依 `pixelWidth`、`pixelHeight` 和兩軸 `dpiScaleX`、`dpiScaleY` 比對尺寸。
- `captureKind=elementOffscreen` 表示以元素本地座標繪製，保留自身支援的矩形裁切，消除畫面上的位移和旋轉。其他視窗或同層元素的遮擋狀況為 `unknown`。這張圖無法證明使用者當下看到哪些像素。
- 圖中可能含有可見子項的文字和影像。工具不儲存 PNG，宿主收到後依其自身規則處理。請先確認開發資料可供宿主使用。
- `CaptureUnavailable` 表示無法確認完整範圍。請選擇已排版且完整位於祖先裁切範圍內的可見子元素。已測範圍包含一般按鈕、文字、凍結的純色和漸層筆刷，以及記憶體中的凍結 CachedBitmap。密碼框、文字輸入框、外部視覺筆刷、未確認的繪圖資源、動畫和遮罩等情況會停止擷取。
- `CaptureLimit` 表示單邊超過 4,096 像素、總數超過 2,097,152 像素或 PNG 超過 1 MiB。可改選較小的元素。失敗時不回傳部分影像。

## 標示所選元素

確認 `connect` 回覆包含 `highlightElement`。呼叫 `highlight_element(targetId, elementId)` 可在目前視窗中暫時加入黑白雙線框。線框不接收鍵盤焦點或指標輸入。WPF 使用最新的視覺樹或摘要代號。WinUI 3 使用下方 SDK 選取流程取得的代號。

- `duration` 使用整數毫秒，預設 2,000，可指定 1 至 30,000。期限到達後由應用的 UI 執行緒移除。若執行緒忙碌，移除可能延後。`Added` 表示已加入標示。遮擋、裁切或太短的時間仍可能讓你看不到標示。
- 要提前清除，使用相同代號呼叫 `highlight_element(targetId, elementId, duration=0)`。`Cleared` 表示已移除，`Inactive` 表示此代號沒有作用中的標示。這不會移除其他元素的標示。
- 每個連線一次只標示一個元素。WPF 中，改標其他元素、重新取得視覺樹或摘要、元素隱藏、卸載、資料切換或斷線會移除原有標示。若讀到 `StaleElement`，請重新定位預期的資料列。`HighlightUnavailable` 表示目前無法核實可見性、排版、路徑或裝飾層。

### 用 WinUI 3 開發用 SDK 標示元素

1. 視窗載入後呼叫 `WinUiInspectionHost.ListenAsync(window, serverPath, stopToken)`。無須提供表單或逐一登錄元素。請搭配同一版 Server 與 SDK，舊 Server 可能拒絕新版 SDK 的握手。
2. 用 `connect(framework="winui")` 連入目標視窗。確認 SDK 來源有 `namedElements` 和 `highlightElement`。只連入 WinApp 或舊 SDK 未宣告能力時會回覆 `Unsupported`。
3. 呼叫 `select_winui_field(targetId, sdkName="SaveButton")`。僅傳入專案中的確切名稱作為選取條件。將回傳的 `elementId` 交給 `highlight_element`。WinApp 樹代號、驗證欄位與狀態根的代號不能用來標示。

SDK 搜尋視窗內已載入的內容，保留延遲載入，除下述已實現的列元素外，略過 TextBox、PasswordBox、RichEditBox、NumberBox、AutoSuggestBox、ItemsControl 和 ItemsRepeater 分支。在這個範圍內名稱須唯一，最多 128 個字母、數字或底線，開頭限字母或底線。同名會回覆 `AmbiguousElement`。搜尋上限為 12,000 個節點，選取路徑最多檢查 128 層。

選擇可見、至少 8 × 8 DIP 的元素。應用已占用合成子視覺位置時會回覆 `HighlightUnavailable`。若應用在標示期間換上自己的視覺，清除時會保留它。應用自行擷取的影像可能包含線框。重選、隱藏、卸載、資料切換、斷線或停止監聽時會清除標示。選取兩分鐘後失效，再次標示不會延長期限。換資料或收到 `StaleElement` 後請重新選取。

## 控制項有尺寸，為什麼看不見

從 `get_visual_tree` 或 WinUI SDK 的具名元素取得代號後，使用同一組 `targetId` 和 `elementId` 呼叫 `get_layout_info`。先核對 `layoutInfo` 能力。尺寸以 DIP 表示。`desired` 是排版要求，可能包含邊距。`actual` 與 `render` 是框架回報的尺寸。查詢不會強制排版。

### WPF

1. 先查 `pathValid`。若為假，尺寸和位置留空。`collapsedDistance` 為 0 表示本身收合，1 是視覺父層，依此類推。若為空，等程式排版完成後再查。`isMeasureValid` 和 `isArrangeValid` 只描述所選元素。
2. `toWindow` 依 WPF 矩陣慣例把元素內的點轉為視窗 DIP。`windowBounds` 是轉換後呈現框的外接矩形。`screenOriginPixels` 是元素原點的螢幕座標，旋轉後可能不在外接矩形左上角。分別讀取兩軸的 `dpiScaleX` 和 `dpiScaleY`。
3. 呼叫 `get_clipping_info`。沿視覺父層依 `distance` 找裁切者，對照 `clientBounds`、各層幾何的外接矩形及最後的 `intersectionBounds`。`area` 以平方 DIP 計算。交集為空時矩形留空。工具以多邊形近似曲線，分別計算各層填滿的區域。交集只代表呈現框通過裁切的範圍。另查 `isVisible`。同層遮擋、透明度、遮罩和實際繪出的像素均無法由交集判定。

查詢上限為 128 層、32 個裁切區，每個展平後的路徑最多 128 個圖形與 2,048 個線段端點。支援矩形、橢圓、PathGeometry 和 StreamGeometry。特效或不支援的路徑會回報 `LayoutUnavailable`，超限回報 `LayoutLimit`。遇到 `LayoutCollapsed` 先查收合位置。`LayoutPending` 代表仍待排版。

### WinUI 3

使用 WinUI SDK 時，先查 `providers` 中 SDK 這一筆是否包含 `layoutInfo` 和 `clippingInfo`。用 `select_winui_field(targetId, sdkName="SaveButton")` 取得兩個工具共用的代號。每次查詢各自讀取當下狀態，請確認回覆的 `source` 是 `sdk`。

- `get_layout_info` 提供框架回報的尺寸，`corners` 是呈現框變換後的四角，座標使用 XamlRoot DIP。第一個角為 `rootOrigin`，旋轉後可能與 `rootBounds` 左上角不同。視窗內容根在選取路徑內沒有 `parentOrigin`。用 `rasterizationScale` 換算像素。排版有效性仍為未知。
- `get_clipping_info` 計算變換後的呈現框與根範圍、視覺祖先路徑上各層 XAML `Clip` 矩形的交集。距離 0 代表元素本身，每增加 1 代表往視覺父層移動一層。捲動區可檢查 `ScrollContentPresenter`。工具使用旋轉後的四角求交集，再取最終外接框。面積以平方 DIP 表示。
- `empty=true` 表示幾何交集面積為零。交集也可能全被其他控制項蓋住，所以遮擋狀態仍為未知。計算範圍不含遮罩、隱含繪圖限制和僅存在於合成層的裁切。路徑含 3D 變換、超過 32 個裁切區或座標超出支援範圍時，可能回覆 `GeometryUnavailable`。請選擇已載入、可見且路徑為平面變換的元素。

使用 WinApp 的視覺樹代號或已選取的靜態 TextBlock。`rootOrigin` 和 `parentOrigin` 分別是相對根與父層的原點。缺少欄位時傳回空值。框架可能保留收合前的尺寸，`layoutValidity` 為 `Unknown`。這些欄位不足以重建旋轉或縮放後的外框，也無法驗證裁切。只登錄 SDK 視覺狀態根無法提供這些讀值。

## 在兩個框架計算已建立的視覺節點

呼叫 `get_visual_count(targetId)` 後先確認 `rootKind`。WPF 從 `wpf-window` 起算。若有 WinApp，預設從 `winui-surface` 起算，不含上方祖先。若只有 WinUI SDK，請確認 `connect` 列出 `sdkVisualCount`，預設根為 `winui-content`（`Window.Content`）。兩種 SDK 情境都能用 `select_winui_field(sdkName)` 選取的 `elementId` 計算 SDK 子樹，回覆的 `source` 為 `sdk`。請先升級伺服器再升級 SDK。舊伺服器遇到新 SDK 可能會回覆 `InvalidHandshake`。舊 SDK 缺少此能力時，SDK 計數回覆 `Unsupported`。若只想計算子樹，請帶入最新樹查詢、WPF 摘要或 WinApp TextBlock 選取的 `elementId`，這時 `rootKind` 會是 `element`。若用 WPF 綁定代號，請選來源已解析的綁定。元素失效時請重新選取，保留原本的範圍。

計數包含根節點、模板產生的子項，以及收合後仍留在樹中的節點。虛擬化清單尚未建立視覺節點的資料列不計入。每次查詢都重新計數，回覆不含標籤、資料值或個別節點。

WPF 和 WinUI SDK 在介面執行緒上計數。WinApp 每次都要驗證整個 DevTools Surface，指定欄位時也一樣。走訪上限為 12,000 個節點。遇到 `TreeLimit`、樹不完整或 WinApp 輸出超限，總數仍未知。成功時 `rootIncluded` 為真，`truncated` 為假。

## 查明 WPF 綁定與屬性值來源

1. 從 `get_visual_tree` 選取控制項。三種 WPF 接入方式都可用 `get_bindings(targetId, elementId, propertyName="Text")`。依回覆的 owner 區分 TextBox、TextBlock 與 ComboBox。
2. 若要檢查整份表單，使用 `get_bindings(targetId, elementId, recursive=true)`。省略元素代號會從視窗開始。每個 `location` 是從本次根節點開始、由零起算的視覺子節點索引路徑，空字串代表根。操作前用目前的樹重新確認實例。取得新摘要後，舊樹代號失效。
3. 逐項查看各屬性的 `parts`。第一筆是最外層運算式，`parentIndex` 指向同陣列的父項。PriorityBinding 某個子項失敗時，另一個 `activeChild` 仍可能正常。分開判讀 `hasValidationError` 與 `status`。查詢只反映當下，無法還原先前錯誤。`PathError` 也可能由中間物件為 null 引起。
4. 呼叫 `get_dp_value_source(targetId, elementId, propertyName="Width")` 查目前生效的基礎來源。分別檢查 `isAnimated`、`isExpression`、`isCoerced`、`isCurrent`。例如本機寬度可能覆蓋樣式觸發條件，待應用程式清除本機值後，再查一次確認哪一層生效。
5. 用相同參數呼叫 `get_dp_metadata`，核對實際衍生型別的預設值與旗標。旗標為 null 代表取不到。`owner` 可以是 `AddOwner` 加入的別名，`registeredOwner` 是最初的登錄型別。

綁定模式與更新時機依宣告呈現，`Default` 交由 WPF 決定。`sourceKind` 可辨認現存的指定來源、ElementName 或 RelativeSource。`ImplicitOrUnknown` 包含顯式指定 null。只顯示簡單成員路徑。這三項查詢不回傳輸入文字、物件值、轉換參數或驗證訊息。可取回布林、數字及支援的列舉值。請查看 `valueState` 或 `defaultState`，區分 `Value`、`Null`、`NonFinite` 和 `Withheld`。比較儲存值與具體型別預設值時，請參閱 [.NET 10 WPF 版面值格式](reference/tools/index.md#net-10-wpf-版面值)。

判斷屬性是否沒有綁定前，請檢查 `unresolvedExpressions`。切換觸發條件後，WPF 可能保留兩個標示 Active 的運算式。在 .NET 10 上，Inspector 會核對已儲存的運算式與生效樣式層，避免讓 WPF 重跑判斷。例如標籤從 `Morning` 切換到 `Evening`，畫面可能仍顯示 125。`get_bindings` 會核對 `Trigger` 或 `MultiTrigger` 既有的屬性條件。若能核實所有相關條件與各自獨立的一般綁定宣告，會優先採用衍生樣式，並在同一樣式取最後符合的 setter。對應運算式須為 Active。判定過程不比對顯示文字。需要自訂比較、重用綁定宣告或涉及資源運算式時，仍可能無法解析。更新和摘要不採用這項額外判斷。計數只涵蓋這次檢查的屬性。`boundText` 或 `commands` 摘要遇到無法解析的運算式時，會標示 `truncated=true`。

若要定位解析失敗的地方，請在 `get_bindings` 同時提供 `elementId` 與 `propertyName`，並維持 `recursive=false`。檢查每個簡單綁定的 `parts`。在可辨識的 .NET 10 內部結構上，`resolutionState="Stored"` 表示讀到了 WPF 保留的路徑資料。`pathSegments` 按成員順序排列。

- `AccessorPresent` 表示 WPF 保留了來源與存取方式。該段仍可能傳出 null，或在求值時失敗。
- `Unresolved` 表示 WPF 記錄了路徑錯誤，這一段缺少來源。例如 `Order.Customer.Amount` 的第二段未解析，請先檢查 Order 實例和 Customer 成員，兩者都可能是原因。
- `Unconfirmed` 表示無法確認這一段，包含失效段落之後可能殘留的舊資料。

`usingFallback` 是該綁定當下的旗標。請配合 `status` 判讀，轉換失敗也可能使用替代值。`Active` 無法證明目標剛剛收到更新。`resolutionState="Unavailable"` 表示無法取得可靠的分段資料，例如非作用中的優先綁定分支或非同步綁定。隱藏的路徑及廣域查詢不包含分段資料。這些欄位無法還原上次轉換前的值。

在 .NET 10 上，`coverage="wpf-registered"` 會檢查已建立視覺節點上已登錄的屬性。遇到 `AmbiguousProperty`，省略篩選條件重新查詢綁定，選用回覆的 `qualifiedProperty`，例如 `Example.Meter.Rate`。若完整名稱仍有歧義，工具會拒絕選取。`UnsupportedProperty` 表示目前無法確認該名稱或其適用性。`Withheld` 也可能表示讀取屬性值會載入延遲資源。

若 `coverage="wpf-catalog"`，僅涵蓋[相容清單](reference/tools/index.md)。

兩種掃描都會在指定屬性但沒有任何可確認適用的節點時回覆 `UnsupportedProperty`。若已檢查適用的節點，結果仍為空，請核對 `checkedProperties`、`unresolvedExpressions` 與 `skippedBranches`。掃描跳過 PasswordBox 分支與無法綁定的唯讀屬性。單次最多 2,048 節點（含略過的分支根）、根以下 64 層、1,048,576 次屬性檢查、合計 64 個運算式及 128 KiB 內部訊息。遇到 `BindingLimit` 請縮小子樹或指定單一屬性，遇到 `StaleElement` 請重新定位。

`PropertyRegistryBusy` 或 `PropertyRegistryChanged` 表示登錄期間無法取得一致的結果，稍後可直接重試。若登錄表超過 16,384 筆，會回覆 `PropertyRegistryLimit`。

## WPF 欄位的 DataContext 從哪裡來？

用 `get_visual_tree` 選取欄位，再呼叫 `get_viewmodel(targetId, elementId)`。三種 WPF 接入方式都能查詢。從 `chain` 第一筆選定元素往上讀到視窗，`parentKind` 表示這一筆如何連到下一層。工具優先沿邏輯父層查找。模板產生的子項若沒有邏輯父層，則沿視覺樹尋找最近的 FrameworkElement，常見的是 ContentPresenter。WinUI 3 開發 SDK 可用 `sdkName` 選取，回傳視覺路徑上的參考與本機設定，繼承關係未知。

1. 找出 `baseSource` 從 `Inherited` 變成 `Local` 的位置。本機設定可能仍指向同一物件，也可能明確設為 null 而中斷繼承。一起核對 `dataState`、`isExpression`、`isCurrent` 與 `isCoerced`。
2. 在同一次回覆內比較 `contextIndex`。索引從零開始，指向同一物件首次出現的位置。兩筆資料的 `dataType` 可能相同，索引卻不同。null 沒有索引。資料列回收或收到 `StaleElement` 時，請重新選取元素。
3. 若 DataContext 本身有綁定，可查看 `sourceKind` 與簡單路徑 `path`，索引鍵會省略。若要確認欄位的 **Text** 綁定是否另有來源，請對同一元素用 `get_bindings` 查 Text。

`properties` 列出所選元素當下 DataContext 的公開 CLR 執行個體屬性，排除索引子。可指定完整且區分大小寫的 `propertyName`，例如 `Submit`，長度 1 至 512 個字元且不得全為空白。工具先篩選再分頁，每頁最多 64 筆。用 `propertiesTruncated` 確認是否還有其他宣告。泛型顯示定義名稱，省略型別引數。`publicGetter`、`publicSetter` 與 `commandType` 只描述型別宣告。工具不讀取屬性值、不呼叫 getter、不檢查命令能否執行，也不執行命令。

若有 `nextCursor`，沿用相同目標、元素和篩選條件，將它傳入下一次的 `cursor`。每頁的代號僅可續查一次。換列或重查第一頁後，請從頭取得新清單。舊版若顯示截斷但沒有代號，只能以精確名稱查詢。不同頁面不得合併推論物件身分。

### 明確讀取一個模型值

只用於已確認不含敏感資料的開發欄位。WPF 三種接入先選取可見的元素，WinUI 3 開發 SDK 則使用 `sdkName`。呼叫 `get_viewmodel(targetId, elementId, propertyName="Quantity")`。唯一符合且可公開讀取的 Int32、Boolean 或 Decimal 屬性可能提供 `readId`。省略欄名不會產生讀值代號。

若確實要執行應用程式碼，使用 `read_viewmodel_property(targetId, elementId, propertyName="Quantity", readId=...)`。代號最多有效 60 秒，限最新查詢使用一次。工具只呼叫該欄 getter，`value` 是它當下的回覆，無法證明實際儲存內容或業務版本。執行可能改變資料或聯絡外部服務。`StaleRead` 表示代號不適用，`GetterFailed` 表示 getter 失敗。遇到 `ReadInterrupted`、逾時或失聯，應用程式碼可能已執行，請勿自動重送。

`ContextUnavailable` 表示無法確認一路到所選視窗的關係。收到 `ViewModelLimit` 時可指定屬性名稱或改查較上層的元素。超過 64 層或回覆過大時，不會回傳殘缺的鏈。

## 設定與清除 WPF 本機值

1. 選取可見的 WPF 元素，呼叫 `get_dp_value_source`。記下 `baseSource`、`value` 和 `propertyType`。只有回傳 `changeId` 時才能繼續。請使用最新查詢的相同目標、元素與完整屬性名稱，代號限 60 秒內使用一次。
2. 例如本機寬度 125 要改成 145，呼叫 `set_dp_value(targetId, elementId, propertyName="Width", changeId=..., expectedValue=125, value=145)`。再次查詢後，使用新代號呼叫 `clear_dp_value(targetId, elementId, propertyName="Width", changeId=..., expectedValue=145)`。若樣式提供 135，結果會顯示 `Style` 和 135。沒有本機值時回報 `NoLocalValue`。
3. 這兩項操作可執行應用程式碼，也可能影響其他元素。另查排版與實際畫面。若要還原，先重新查值和來源，確認沒有其他變更。原來是本機值才寫回原值，原本沒有本機值則明確清除覆寫。代號無法證明中間沒有變更。`ChangeThrew`、`ChangedDuringEdit`、`ChangeInterrupted` 或斷線時仍可能已生效，請勿自動重送或還原。

支援寬高、最小與最大寬高（DIP）、水平與垂直對齊、`Grid.Row`、`Grid.Column`、兩者的 Span、`Panel.ZIndex`、`ClipToBounds`、`SnapsToDevicePixels` 和 `UseLayoutRounding`。設定 `Margin` 或 Border、Control 的 `Padding` 和 `BorderThickness` 時，`Thickness` 的預期值與新值都用 `[左, 上, 右, 下]` 四個有限的 DIP 數字，例如 `[1,2.75,5,6]`。只有外距允許負數。若控制項原本的本機內距為負，因工具無法還原，可查值但不提供本機編輯。布林與數字使用 JSON 原生型別，列舉使用精確名稱。自動尺寸與無上限分別用 `"NaN"`、`"PositiveInfinity"`。綁定、資源運算式、動畫、強制轉值、目前值覆寫或無法確認的原值均不可直接設定或清除。WinUI 3 暫不支援這兩項修改。

## 暫改單一元素的 WPF 樣式

1. 使用 `get_dp_value_source` 精確查詢版面屬性。只有 `styleAction="apply"` 時才可套用。起始範圍限本機明確指定的樣式，且有一個直接宣告、目前生效的常數 setter。隱式、動態、重複及被遮蔽的 setter 不提供套用動作。
2. 例如從樣式寬度 135 改成 165，呼叫 `override_style_setter(targetId, elementId, propertyName="Width", changeId=..., expectedValue=135, action="apply", value=165)`。選定元素使用以原樣式為 `BasedOn` 的新樣式。共用樣式本身保持不變，原有觸發器或本機值仍可能優先生效。更換樣式可能執行應用程式碼、重建模板或影響子項。
3. 還原時再查同一屬性，取得 `styleAction="restore"` 及新代號。指定 `action="restore"` 和當下生效的 `expectedValue`，省略 `value`。工具會核對該元素和變體的身分，再還原原始樣式參考。若期間加上本機寬度 152，它仍會覆蓋樣式。應用換掉樣式或來源已不可核實時，請停止並重新診斷。代號期限同本機值操作。斷線不自動還原。 若後來的綁定或動態資源遮蔽了 setter，仍可用當前可讀的純量還原樣式。此代號不能改寫或清除該運算式。

## 捲動到選定元素

連線提供 `scrollToElement` 時，呼叫 `scroll_to_element(targetId, elementId)`。請選取當前 WPF 視覺元素，或以 `sdkName` 選取 WinUI 3 SDK 元素。這個動作可能執行應用程式的事件處理常式，不會傳送桌面輸入。

- 元素須已建立，預設要能完整放進單一 ScrollViewer。若剛好有兩層，確認 WPF Inspector 或 WinUI 3 SDK 有 `nestedScroll` 後傳入 `nested=true`。WinUI 每一層的檢視器與內容呈現器必須指向同一個視覺內容實例。工具最多向目標要求一次捲動（WPF 的 `BringIntoView` 或 WinUI 的 `StartBringIntoView`）。用 `before`、`after` 核對內層位移、單位與變換後邊界，再用 `before.outer`、`after.outer` 核對外層。超過兩層、可視範圍內另設明確裁切、WinUI 內容縮放均不支援。WinUI SDK 可選取已建立且名稱唯一的 ListViewItem，或 ItemsRepeater 的直接列元素（型別限 Border、Grid、StackPanel）。有 `visualSubtree` 時也可用該列查 `get_visual_tree`。ListView 通知清單重設、替換該列、在該列或之前插入或移除項目後，請重新選取。即使內容不變且位置立刻復原也一樣。舊版 SDK 或未發通知時仍可能漏掉位置往返。SDK 選取時核對所屬容器和索引，不搜尋列範本，也不把繼承的 DataContext 當成資料列身分。ListViewItem 內容改變、ItemsRepeater 索引改變（即使立刻復原）或回收後，請重新選取。兩個框架都不依列號建立容器。
- `AlreadyVisible` 表示未送出請求。其餘情況最多請求捲動一次。`Scrolled` 需要位移改變，且連續兩次觀察位置穩定、外框完整進入可視範圍。比較 `before` 和 `after`。邊界及可視範圍尺寸以 DIP 表示。請查看 `offsetUnit`，WPF 的位移可能採用內容邏輯單位。結果無法證明桌面可見性、其他物件是否遮蔽或移動原因。
- `ScrollUnavailable` 表示無法確認先決條件。`StaleElement` 表示需重新選取預定項目。應用程式攔截請求時，可能收到 `ScrollNotConfirmed`。遇到此結果、`ScrollInterrupted`、取消或斷線時，請先核對畫面及資料列身分。畫面可能已移動，切勿自動重試。

## 要求重新排版

呼叫 `invalidate_layout(targetId, elementId)`。WPF 省略元素時作用於已連線視窗。WinUI 3 需要支援 `invalidateLayout` 的開發 SDK 及以 `sdkName` 選定的元素。工具只呼叫一次 `InvalidateMeasure`。收到 `Requested` 後，等待正常排版，再以 `get_layout_info` 查詢原元素。框架可能合併請求，重算後尺寸也可能相同。若收到 `LayoutInterrupted` 或失聯，請先核對畫面，勿自動重送。 WPF 版面要求可指定已載入且透明度為零的元素。

## 監看相依性屬性

連線列出 `watchDpChanges` 時，可用 `watch_dp_changes` 監看單一元素。WPF 使用目前樹或摘要的元素代號。WinUI 3 以 `sdkName` 選取 SDK 內的具名元素。可選 `Width`、`Height`、`MinWidth`、`MinHeight`、`MaxWidth`、`MaxHeight` 或 `Opacity`。自動尺寸會顯示為 `"NaN"`，無上限會顯示為 `"Infinity"`。 若有 `watchBooleanChanges`，也能監看 `IsEnabled`（WinUI 僅限 `Control`）或 `IsHitTestVisible`。初始值和後續值都是 JSON 布林值，值改變時才增加序號。`true` 仍可能受到祖先或遮擋影響。布林監看請搭配同版 Server 與 SDK。新版 Server 仍可使用舊版的數值監看。若有 `watchVisibilityChanges`，也能[監看選定元素的 `Visibility` 相依性屬性](reference/tools/index.md#監看-visibility)。

1. 呼叫 `watch_dp_changes(targetId, elementId, propertyName="Width")`，保留回傳的 `subscriptionId` 及初始值 `initial`。同一視窗連線同時只保留一筆生效值訂閱。 尺寸沒變時也能另行[監看綁定狀態與回退值](reference/tools/index.md#尺寸不變時如何判讀綁定)。
2. 重現問題後，沿用相同目標、元素和屬性，帶入 `action="read"`、訂閱代號及 `afterSequence=0`。之後讀取可帶入上次的 `lastSequence`。讀取不會刪除紀錄，超前的序號會被拒絕。
3. 改用 `action="stop"` 並帶入相同參數，取回最後一批紀錄並解除監看。過期或失效後不能再取回歷史。關閉連線也會解除監看。

每筆紀錄包含順序、從開始經過的毫秒數、框架回呼當下的生效值。重複指定相同值可能不會產生通知，重入時也可能已讀到後續值。從開始起最多保留 60 秒內最新的 64 筆紀錄。`missed` 只統計指定序號之後被覆蓋的筆數，無法計算未觸發通知的寫入。實例或資料身分改變、隱藏、卸載或重新選取都可能提早結束監看。WPF 重新查樹或摘要會停止監看。若 STDIO 用戶端可接收自訂通知，可將 `read` 改成 `follow`，監聽 `notifications/wpf-devtools/changes`（路由事件為 `notifications/wpf-devtools/visits`）。伺服器先讀取回呼紀錄，再讀十次，每次間隔 100 毫秒，另計處理時間。僅有新紀錄時才在回覆前傳送。等回覆後再呼叫其他工具，訂閱不因這次請求而停止或延長。請用 `notificationCount`、`lastSequence`、`missed` 核對實收批次。同一訂閱內以序號排序，不能依用戶端回呼順序推斷。漏收時以最後確認的游標讀取。取消請求可能結束整段連線。

## 調查綁定來源留存

如果同一控制項的同一屬性會反覆換綁定，請在提供 `bindingRetention` 的連線上，選定一個使用 WPF 本機綁定或 WinUI 3 SDK 綁定（`sdkName`）的元素。來源須為參考型別，排除字串與密碼框。呼叫 `find_binding_leaks`。監測不列舉其他控制項，也不讀取來源欄位值。

1. 傳入 `targetId`、`elementId` 和 `propertyName`（`Width`、`Height` 或 `Opacity`）。可附上相符的 `processId` 和 `threshold`（1 至 512 個相異來源，預設 100）。保留回傳的 `observationId`。
2. 在應用程式正常操作下重現換綁定的情境。工具以弱參照記錄，不主動觸發垃圾回收。預設模式下須維持相同的資料內容（`DataContext`）。UI 執行緒可用時約每 50 毫秒採樣一次，讀取或停止時也會取樣。即使 `skipped` 為零，快速切換仍可能漏記。
3. 重複相同範圍與門檻，附上觀察代號及 `action="read"` 或 `action="stop"`。同一時間只能有一個觀察。讀取不會延長 60 秒期限，重新選取或控制項換列會結束定時觀察。
4. 在 WPF 呼叫 `get_ui_summary` 或開始新的 `get_visual_tree` 查詢前，請先停止定時觀察。重新整理會清除觀察（`StaleObservation`），沿用游標續頁則不會。兩種框架都能比較同一個控制項切換過的資料列。先確認連線有 `bindingRows`，每次呼叫都傳 `sampleRows=true`。這個模式（`sampling="explicitRows"`）只在開始、讀取與停止時取樣。換列後須傳入同一個控制項的新代號。WPF 重新查詢視覺樹，WinUI 3 用同一個 `sdkName` 直接重選原本的 .NET 實例。改選其他欄位、選取失敗或切換資料提供者都會結束觀察，切回時須重新開始。此模式不適用於清單自動產生的列或 `ItemsRepeater` 的項目。同名替代品不能加入，兩次呼叫間未選取的列不列入計算。

`evidence` 中的 `distinct` 是觀測到的相異來源數，同一實例重複出現只計一次。`ended` 排除當前來源，分為出現完整回收機會後弱參照已找不到對象的 `collected`、觀測到關係結束後尚待完整回收機會的 `pending`，以及之後仍存活的 `surviving`。`expressions` 計算仍有運算式存活的來源。`associated` 還要求曾明確指定該來源的綁定定義仍存活。只有應用程式快取來源不列入。

關聯數達門檻時，`potential` 在 `candidates` 列出本次觀察的來源序號。再次讀取可能撤回候選，無法據此判定持有者或證實永久洩漏。`belowThreshold` 只涵蓋此次樣本。尚無關係結束、仍待回收、無法辨識樣本或超過 512 個相異來源時會回傳 `inconclusive`。要定位持有物件的原因，請以記憶體分析工具複查。

## 量測 UI 繪製回呼

在提供 `renderStats` 的連線上，重現工作負載時呼叫一次 `get_render_stats(targetId)`。工具會監聽約一秒，等待期間 UI 仍可運作。WPF 使用 `Rendering`，WinUI 3 須透過 SDK 使用 `Rendered`。同一 UI 執行緒的其他視窗可能影響結果。監聽本身也會改變排程，尤其是 WPF 閒置時。

- 在相同負載下比較 `sampleMs`、`callbacks`、`callbackHz`。`intervalMs` 用單調時鐘量測回呼間隔。只有 WinUI 3 提供框架回報的 `frameDurationMs`，可能未涵蓋應用程式本身的工作。
- 每組可用的分布提供樣本數、中位數、以最近排名法計算的第 95 百分位數與最大值。分布取最近 512 筆回呼。`dropped` 只計算緩衝區淘汰的筆數，不能據此計算漏掉的顯示幀。兩筆回呼才有間隔。閒置期間若沒有回呼，也就沒有幀耗時資料。
- 解除監聽後，工具再從選取的 WPF 視窗或 WinUI 3 視窗內容根節點計算視覺節點數。沒有總數時請查 `countError`。

這些量測無法判定 GPU 耗時、畫面實際顯示的幀率或特定元素的成本。判斷變慢原因前請用獨立追蹤資料核對。

## 追蹤一種路由事件

選取可見元素。WPF 連線須提供 `routedEvents` 或 `passiveEvents`（.NET 8），可追蹤已註冊的事件。WinUI 3 須提供 `traceRoutedEvents` 並透過 SDK 按名稱選取元素。SDK 接受 `BringIntoViewRequested`、`Tapped`、`PreviewKeyDown`、`KeyDown`、`PreviewKeyUp` 或 `KeyUp`。如有 `focusRoutes`，可在預期接收焦點的元素追蹤 `GettingFocus`，或在原先持有焦點的元素追蹤 `LosingFocus`。逐筆比較已處理旗標 `handled` 和取消旗標 `cancel`。祖先仍可改變兩者，請在應用程式核對最終焦點。追蹤本身不會移動焦點。請先更新 Server，舊版會拒絕新版 SDK 的連線。只有原始來源正是選取實例的事件才會記錄，所以點到按鈕範本內的子元素時可能看不到紀錄。

**重新查詢 WPF 視覺樹或摘要前，先停止追蹤並讀完最後一批紀錄。** 開始新的 `get_visual_tree` 查詢（含子樹）或呼叫 `get_ui_summary` 會結束追蹤並捨棄未讀紀錄。沿用舊 `subscriptionId` 會得到 `StaleSubscription`。這兩種查詢也會撤銷尚未使用的 `dispatchId`（`StaleDispatch`）。請重新選取元素，再呼叫 `get_event_handlers` 取得新代號。以有效游標接續讀取同一棵樹不會重設這些代號。

1. 呼叫 `trace_routed_events(targetId, elementId, eventName)`。WPF 必要時補上登錄事件的 `ownerType`。保存 `subscriptionId` 並維持選取。
2. 重現操作。以原參數加上訂閱代號、`action="read"` 和 `afterSequence=0` 讀取。下次沿用上次的 `lastSequence` 作為游標。以 `action="stop"` 取回最後一批並解除監聽。
3. 按序閱讀 `visits`。每筆代表監聽節點的一次回呼，含已處理的事件。`distance` 是沿視覺樹向上幾層，選取元素為零。`handled` 是當下的處理狀態。不收集事件內容與按鍵值。

一次只追蹤一種事件，最長 60 秒，保留最近 64 筆回呼。`missed` 計算游標之後已覆寫的筆數。同一路由可能分布在不同批次。紀錄沒有逐次派送的識別碼，也無法據此判定特定應用處理常式有執行。僅監聽視覺路徑上的 UI 元素。直接事件只監聽選取元素。選取消失、逾時或中斷連線可能使未讀紀錄失效。需要通知時可用 `action="follow"`，用法見「監看相依性屬性」。

**WinUI 3 註冊清單。** 有 `registeredHandlers` 能力時，先以 `sdkName` 選取元素，再呼叫 `get_event_handlers`，例如指定 `eventName="BringIntoViewRequested"`。也支援 Tapped、KeyDown、KeyUp、PreviewKeyDown、PreviewKeyUp。如有 `focusRoutes`，還可查詢 `GettingFocus` 和 `LosingFocus`。SDK 依註冊順序列出應用程式透過 `WinUiRoutedHandler` 掛上的處理常式。例如元素載入後，在 UI 執行緒保留 `new WinUiRoutedHandler(panel, "Tapped", "OpenDetails", new TappedEventHandler(OnTapped), handledEventsToo: true)`，不要再另外掛一次。每個元素最多 48 筆，同一事件的識別鍵須唯一且不含敏感資料（ASCII 字母開頭，限英數及底線，最多 64 字元）。請在同一執行緒 Dispose，元素卸載也會解除。`scope="sdkRegistrations"` 固定回覆 `complete=false`。即使清單是空的，應用程式仍可能有其他處理常式。查詢不觸發事件，也不提供 `dispatchId`。若 WinApp 有 `eventDeclaration`，以 `name` 與 `automationId` 選取 TextBlock，再用 `get_event_handlers` 指定 `eventName="BringIntoViewRequested"` 和 `declarationOnly=true`。`attribute=Present` 或 `Absent` 只表示核實過的自閉合 XAML 標記中有無這個直接屬性，屬性可分行書寫。程式可以解除原始註冊，也可以另行新增，因此 `currentRegistration` 和 `invocation` 都是 `Unknown`。只接受簡單的處理常式識別字，不會回傳名稱。無法核實的標記回 `SourceUnavailable`。
## 查 WPF 路由事件
連線列出 `routedEvents` 或 `passiveEvents` 時，選取可見的 WPF 元素。`passiveEvents` 僅供觀察，不簽發派送代號。呼叫 `get_event_handlers(targetId, elementId, eventName="Click")` 查詢已註冊事件。同名事件不只一個時，另給登錄型別的完整 `ownerType`，例如 `System.Windows.Controls.Primitives.ButtonBase`。查詢不會觸發事件。

- `handlers` 列出這個節點的註冊來源、類別、宣告型別、方法與 `handledEventsToo`。同一筆註冊可能含多個呼叫，重複註冊也會分列。分別查類別、實例、樣式、控制項模板及父模板。清單不含祖先、一般 CLR 事件及處理常式內部再呼叫的程式碼。
- 請先看 `complete` 和 `unavailable`。在 .NET 8 及 .NET 10 上，查詢都依賴 WPF 內部註冊表，部分來源可能無法辨識，例如 ContentPresenter 的模板。註冊表忙碌或無法存取時可能回報錯誤，超過 48 筆則拒絕。部分清單即使空白也不能證明沒有註冊。無法從清單判斷實際執行者。
- 使用者明確要求合成派送時，才能在 60 秒內沿用相同參數及取得的 `dispatchId` 呼叫 `fire_routed_event`。每次查詢都會取代上次的派送代號。只有在 .NET 10 上，清單完整且事件採用一般 `RoutedEventHandler` 時才可能提供代號。Loaded、Unloaded 和需要專用引數的事件不提供。
- 工具以選定元素為來源呼叫一次 `RaiseEvent`，可執行應用處理常式及造成不可逆的影響。`Raised` 表示派送已返回，`handled` 為最後處理狀態。這項操作無法模擬真實輸入或證明命令執行。中斷後應另行查證，勿自動重送。

本版 WinUI 3 未提供這兩項操作。

## 要求更新單一 Binding

1. 僅用於確認不含敏感資料的開發欄位。以 `get_bindings` 指定 `elementId` 與 `propertyName`，不遞迴。WPF 查 `Width` 時依支援方向提供 `toTargetId` 或 `toSourceId`。WinUI SDK 以 `sdkName` 選取 Slider 後查 `Value`，只有明確指定觸發方式的 TwoWay 綁定可提供寫回代號。缺少所需方向的代號就停下。
2. 例如要從來源更新畫面，使用 `toTargetId` 呼叫 `force_binding_update(targetId, elementId, propertyName="Width", direction="toTarget", updateId=...)`。要寫回來源則指定 `direction="toSource"`，使用 `toSourceId`。兩個代號共用一次機會，限最新查詢後 60 秒內使用。操作會執行應用程式碼，可能影響外部服務。寫回使用執行當下的待更新值。
3. 查看 `invocation` 後另驗應用。`Returned` 只代表呼叫已返回。轉換器可能不傳值且沒有驗證錯誤，通知也可能同步更新其他欄位，因此 `transfer` 與 `otherEffects` 維持 `Unknown`。WPF 另回報當下的 `bindingStatus` 和 `hasValidationError`，稍後的驗證結果仍可能改變。
4. `StaleUpdate` 代表無效或已被取代的觀測。收到 `BindingUpdateError`（WPF 已返回但回報綁定錯誤）、`UpdateThrew`、`UpdateInterrupted`、逾時或失聯時，應用可能已變動。請勿自動重送、反向操作或還原。

這項操作要求 WPF 綁定目前 DataContext 上的單層成員且同步執行，或使用 WinUI SDK 支援的 Slider 明確寫回。MultiBinding、巢狀路徑及編譯式 `x:Bind` 不提供代號。工具不會重套整個頁面的綁定。

## 修改模型屬性

僅在明確要修改已確認非敏感的開發資料時使用。選取 WPF 視覺元素或 WinUI SDK 的 `sdkName` 元素，以 `read_viewmodel_property` 明確讀取該欄。若同一受管物件有可修改的公開 Int32、Boolean 或 Decimal 屬性，回覆可能提供 `writeId`。沒有代號就停下，僅憑公開 setter 宣告無法判定能寫入。

例如讀到 12 後，呼叫 `modify_viewmodel(targetId, elementId, propertyName="Quantity", writeId=..., expectedValue=12, value=45)`。兩個值都須符合原值型別。代號限 60 秒內使用一次。重新查詢模型或主動求值、執行命令會使代號失效。工具重讀原欄核對，至多呼叫一次 setter，選取仍有效才回讀同一欄。每一步都可能影響外部服務。

Decimal 使用 `{"decimal":"12.30"}`，原樣傳回讀到的物件作為 `expectedValue`。新值也須使用這種格式。以句點分隔小數，保留末尾零及負零符號。科學記號、千分位、前置正號、多餘前置零、超出 .NET Decimal 範圍或需要捨入的值都會被拒絕。`12.3` 與 `12.30` 的小數位數不同，核對時視為不同值。

- `Matched` 代表最後一次 getter 回傳請求值。請另驗實際儲存值、通知與畫面。兩次讀取間可能發生無通知的變更又還原，`businessVersion` 仍為 `Unknown`，無法保證原子更新。
- `ValueChanged`、`GetterFailed`、`CheckInterrupted` 或 `StaleWrite` 表示未呼叫 setter。型別不符回覆 `InvalidModelValue`。
- `ReadbackDiffers`、`ReadbackFailed` 或 `ReadbackInterrupted` 表示 setter 已返回。`SetterThrew` 仍可能已部分寫入。若收到 `WriteInterrupted`、逾時或失聯，setter 可能已執行。請檢查應用，禁止自動重送或還原。

## 錯誤已清除，為何表單仍然無法送出？

用 `get_validation_errors(targetId)` 查詢 WPF 視窗內已建立的視覺節點。若只查一個欄位，從 `get_visual_tree` 取得新的 `elementId` 一併傳入。指定代號只查該元素。欄位本身沒有錯誤時，表單上的 BindingGroup 仍可能有錯。三種 WPF 接入方式都能查詢。WinUI 3 請改用登錄的表單驗證。

- `errors` 逐筆列出 WPF 已公布在 [Validation.Errors](https://learn.microsoft.com/en-us/dotnet/api/system.windows.controls.validation.geterrors?view=windowsdesktop-10.0) 的錯誤。同一規則的多筆錯誤會分開保留。請看相對於查詢根節點的 `location`、規則型別和 `origin`。若能對應當前綁定，會提供 `qualifiedProperty`、依 `get_bindings` 順序由零起算的 `partIndex` 和 `bindingStatus`。群組或歸屬未知時不指定屬性。回覆省略訊息、例外和輸入值。
- `bindingIssues` 另列路徑與傳值失敗、`AsyncRequestPending` 及 `isDirty=true` 的待寫回狀態。優先綁定要一起看 `activeChild`。未作用的分支失敗時，畫面仍可能正常。換列後，請重新取樹並核對目前綁定，舊位置只能用來協助定位。
- `pendingValidation="Unobserved"` 表示無法確認應用程式是否仍在驗證。清單為空只代表這次取樣的狀態。查詢不會向資料模型索取錯誤或執行驗證規則。可在應用程式處理通知後重查。

若欄位偶爾出錯，重現問題時用 `get_validation_errors(targetId, elementId, observe=true)` 查單一 WPF 視覺元素。最後一筆快照 `current` 即使正常，前面的 `samples` 仍可能有 `PathError`。共讀六次，每次列出 `startMs`、`endMs`、涵蓋範圍、`publishedErrorCount` 與 `bindingIssues`。兩次讀取間等待 200 毫秒，不開啟追蹤，無法確認間隔內的變化或每次是否為同一個綁定。選取失效或任一快照超過 8,192 個 UTF-16 碼元就停止，不回傳先前的樣本。遇到 `ValidationLimit` 時先拿掉 `observe` 再試。

請看 `coverage` 和 `unresolvedExpressions` 判斷綁定歸屬是否有缺漏。PasswordBox 分支會略過並計入 `skippedBranches`。尚未建立的項目和其他視窗不在範圍內。節點、深度、屬性檢查與訊息大小沿用前述上限。驗證查詢最多檢查 16,384 個運算式分支，每項屬性最多 64 個。驗證錯誤和綁定問題各最多 64 筆。遇到 `ValidationLimit` 不會回傳部分清單，請改查單一欄位或等錯誤減少後重試。相容清單可能沒有適用於該節點的屬性。此時 `checkedProperties=0` 仍會列出 WPF 已公布的錯誤，綁定歸屬無法確認，`bindingIssues` 為空。

## 卡片已啟用，操作卻沒有反應

呼叫 `get_ui_summary(targetId, kind="commands")`，可找到直接綁定命令的 WPF ButtonBase 控制項，包括沒有名稱的卡片。依控制項型別與視覺樹位置辨識目標。位置只適用於當次摘要，若仍無法分辨就停止。

用這份摘要中的元素代號查 `get_interaction_readiness`，會多回傳命令綁定狀態、可辨識的簡單路徑，以及命令是否存在。卡片即使已啟用，仍可能同時出現 `PathError` 與 `hasCommand=false`。請比對程式碼裡的資料上下文與綁定路徑。查詢不回傳標題與命令參數，也不呼叫 `CanExecute` 或 `Execute`。修正後仍須另行驗證實際導覽結果。

### 查詢未綁定按鈕的命令

1. 先核對 `connect` 的 `modelCommands` 與 `evaluateCommands`。WPF 三種接入可用 `get_visual_tree` 選定已載入且可見的元素。WinUI 3 只用開發 SDK 的 `sdkName` 代號。只查該元素當下的受管 DataContext。
2. 用 `get_commands(targetId, elementId)` 列出所有公開可讀、非索引、宣告型別可指派給 ICommand 的執行個體屬性。包含繼承和自訂命令類別。可用 `commandName` 精確篩選。每頁 1 至 16 筆，將 `nextOffset` 傳入下一次的 `offset`，保留相同條件。回覆 `NotEvaluated` 只表示有宣告。事件與宣告為 object 的屬性不在清單內。
3. 只有明確需要判斷可執行性時，才呼叫 `evaluate_commands(targetId, elementId, evaluationId, commandNames=["Save"])`。使用最後一頁的單次代號，讀下一頁會使舊代號失效。指定清單內的唯一名稱。共用的 `parameter` 預設為 null，支援布林值、32 位元有號整數、最長 256 個 UTF-16 單位的字串。若 `connect` 列出 `decimalCommandParameter`，可傳 `parameter={"decimal":"12.30"}` 保留 Decimal 的小數位數和零的正負號。物件只接受這個欄位；小數點用半形句點，不使用指數、四捨五入或多餘的前導零。直接傳字串仍是字串。搭配舊版 SDK 時，在呼叫 getter 前即回 `Unsupported`。先更新 Server，舊版 Server 可能拒絕新版 SDK 握手。請勿傳入敏感資料。
4. **這會在 UI 執行緒執行應用程式碼，可能改變資料或呼叫外部服務。** 每個名稱依序呼叫一次 getter，取得命令才呼叫一次 [CanExecute](https://learn.microsoft.com/en-us/dotnet/api/system.windows.input.icommand.canexecute?view=net-10.0)。不呼叫 Execute。`Allowed` 與 `Denied` 只代表當次參數下的結果。`Null`、`GetterFailed`、`CanExecuteFailed` 分別表示命令為空、getter 失敗或求值失敗。失敗不會回傳原始例外。遇到 `EvaluationInterrupted`、逾時或失聯，部分程式碼可能已執行。先檢查目標，不要自動重送。 WPF [RoutedCommand](https://learn.microsoft.com/en-us/dotnet/api/system.windows.input.routedcommand.canexecute?view=windowsdesktop-10.0) 以所選元素為路由起點，不使用目前鍵盤焦點。這次查詢無法重現按鈕另設的 CommandTarget。

### 執行一個已確認的命令

只在確實要觸發業務操作時使用。確認 `connect` 有 `executeCommand`，在上述選定元素呼叫 `get_commands(targetId, elementId, commandName="Save")`。只有精確符合唯一宣告時才提供 `executionId`。一頁的求值與執行代號只能擇一使用一次，不必先求值。重查命令會使舊頁失效。

呼叫 `execute_command(targetId, elementId, executionId, commandName="Save", parameter=12)`。參數型別限制與求值相同。工具讀一次 getter，用同一實例及參數檢查，獲允許後才呼叫一次 [Execute](https://learn.microsoft.com/en-us/dotnet/api/system.windows.input.icommand.execute?view=net-10.0)。WPF 路由起點為所選元素。[CommandBinding](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Input/Command/CommandBinding.cs) 在處理事件時可能自行再檢查 CanExecute。這項操作不模擬按鈕點擊。

- `effect=NotStarted` 只表示未呼叫 Execute。可能原因包括命令為空、拒絕、檢查失敗，以及檢查時選取失效的 `CheckInterrupted`。getter 和檢查仍可能改變資料。
- `Returned` 表示呼叫已返回。請另查實際導覽、資料或通知，以確認業務結果。即使同步呼叫拋出例外（`ExecuteThrew`），也可能已改變資料。
- `effect=Unknown`、`ExecutionInterrupted`、逾時或失聯時，請直接檢查應用程式。已開始的程式碼可能繼續執行。請勿自動重試。

## 修正後回到原本的欄位

WPF 先呼叫 `get_ui_summary(targetId, kind="boundText")`，再對具名且有綁定的 TextBlock 執行 `get_binding(targetId, elementId)`。先前的按鈕代號會失效。切換資料列後請重新定位。三種接入方式都可能回傳最多 256 個字元的目標文字，請使用受信任且資料適合提供給 Agent 的開發程式。

`bindingStatus` 與 `bindingPath` 描述當下的簡單綁定。遇到 `PathError` 要對照程式碼宣告，中途物件為空也可能出現相同現象。檢查器不會逐層讀取來源或重新執行 getter。`visibleText` 是通過版面檢查的目標值，仍需獨立核對實際顯示。裁切、文字省略、非作用中或不支援的欄位可能回傳 null，請先查看 `textState`。

`textState="UnresolvedSource"` 表示無法核對來源列。這個代號只能查一次控制項上的綁定狀態和路徑，不回傳文字，也不能呼叫 getter。即使在首次查詢前已換列，仍可能看到相同的錯誤路徑。再次查詢請重新取得摘要，並另外核對資料列。

綁定為 `Active` 時，畫面仍可能停在舊文字。讓使用者或測試端逐次操作，每次都回讀文字並核對預期狀態。單次觀察無法證明有發出變更通知。

### 選用的來源比對

只有在任務需要比較畫面值和資料來源時，才查看最新 `get_binding` 回覆中的 `sourceReadAvailable`。開發程式必須已用 `[InspectableNumber]` 標示該公開的 `int` 或 `decimal` 屬性。僅適用於快速且無副作用的 getter。不支援未標示的屬性或任意指定成員。

若可用，請在一分鐘內呼叫 `read_binding_number(targetId, elementId)`。這個工具**會在 UI 執行緒執行應用程式碼**。每個元素代號只可嘗試一次，getter 擲出例外也會消耗這次機會。取消無法撤回已開始的 getter。請勿自動重試。基本綁定查詢仍可使用。

## 在已啟動的 WinUI 3 應用程式查驗證結果

開發版程式可引用與 MCP Server 同一次建置的 `WpfDevTools.WinUI.dll`。實測環境為未封裝的 x64 .NET 10 程式，目標 Windows 10.0.26100.0，Windows App SDK 1.8.260317003。請勿在正式版啟用。MCP 主機負責授權，SDK 會核對連入的 Server 執行檔路徑、Windows 帳號、工作階段與完整性層級。能用該帳號執行指定 Server 的人即可存取已啟用的視窗。

在視窗與兩個 TextBox 載入後，於 UI 執行緒呼叫下列開發用程式。讓表單在監聽期間保持有效，並交給應用程式原有的驗證流程。`serverPath` 是 MCP 主機登錄的 Server 絕對路徑。請觀察工作是否失敗，取消權杖即可停止。

```csharp
using var form = new WinUiValidation(window, ("Amount", amountBox), ("Total", totalBox));
var ticket = form.Begin();
// 應用程式自己的驗證器產生的一筆共同錯誤
form.Publish(ticket, new ValidationIssue(1, Rule.Range, IssueKind.Shared, "Amount", "Total"));
await WinUiInspectionHost.ListenAsync(window, serverPath, stopToken, form);
```

匯入 `WpfDevTools.WinUI`。每份表單可登錄 1 至 64 個不同欄位。鍵以英文字母開頭，只能用 ASCII 字母、數字和底線，上限 64 字元。不要使用輸入值或業務列代號。錯誤編號為同批內唯一的正整數。`Field` 指一欄，`Shared` 指多欄，`Form` 與 `Unassigned` 不帶欄位。規則有 `Required`、`Range`、`Cross` 和 `Other`。SDK 不傳送訊息、輸入值或資料物件。

1. 正常啟動程式，呼叫 `get_processes(framework="winui")` 和 `connect(framework="winui", processId=..., windowHandle=...)`。確認 `providers` 有 SDK 協定 1 與 `customValidation`。未提供表單時，仍可檢查 Dispatcher 回應和標示具名元素。
2. 用 `get_validation_errors(targetId)` 查登錄的整份表單。每筆錯誤的 `fields` 是 `registered` 由零開始的索引。`unregistered` 和 `protectedBranches` 分列已建立但未登錄的文字框及略過的密碼分支。SDK 不會重新執行驗證或讀取原生驗證訊息。
3. 查單欄時，用 `select_winui_field(targetId, validationKey="Amount")` 取得 `elementId`，再傳給 `get_validation_errors`。只列影響該欄的錯誤，共同錯誤保留類別且只列索引零。過期代號不會自動改查整窗。
4. 空清單要配合 `state` 判讀。`Published` 表示最近一批已完成，`Pending` 表示應用程式已開始新工作，`Unobserved` 表示目前沒有可用結果。超過 64 筆錯誤或全窗掃描超過 12,000 個節點會回 `ValidationLimit`，不提供局部結果。

請在 UI 執行緒呼叫 `Begin`、`Publish` 和 `Cancel`。新工作使上一張票失效，遲到的發布回傳 false。資料來源變更或欄位卸載會讓整批結果及選取失效。若用同一物件切換業務列，請先呼叫 `Invalidate()`。同列一般更新只需開始新工作。若替換控制項，請重建表單與監聽。兩欄的發布版本相同無法證明它們代表相同資料列。

SDK 追蹤登錄欄位取得資料的路徑。即使父層攔下通知並立刻換回原物件，繼承的資料曾經變更就會使舊票失效。本機來源變更也可能使相同有效值的選取失效。欄位有穩定的本機資料來源時，更高層的不相關變化不會清除結果。失效後請重新選取並確認是否已有新結果。重連無法取回過期的發布批次。

同一視窗即使也由下方 WinApp 啟動，仍只列一筆。`winui-sdk` 不需要 WinApp。`winui-headless` 保留 WinApp 工具，也可同時包含 SDK。`ping` 會核對已連線的 SDK Dispatcher 和原 Surface。只有 SDK 時回 `winui-dispatcher`，兩者並用時分列 `dispatcherElapsedMs` 和 `surfaceElapsedMs`。新增來源須重連才可使用。任一來源消失時請重連並重新選取。兩個來源各自核發元素代號。切換選取的欄位會清除前次欄位和視覺代號。SDK 有 `visualSubtree` 時，將選取代號傳給 `get_visual_tree`。靜態欄位文字仍由 WinApp 讀取。啟動器會固定唯一可見的 WinApp Surface 和根。輸入指示視窗可能另有代號，請使用應用或 `Surface.list` 回報的視窗代號。出現第二個可見的桌面 XAML 主視窗時，原選取會中斷。

## 查 WinUI 3 根元素的視覺狀態

開發版可用 WinUI SDK 檢查已載入的視覺狀態群組。沿用前述視窗、UI 執行緒及伺服器執行檔。傳入實際持有群組的元素，例如控制項版面的 Grid，以及程式本來已持有的一個群組，例如原本用來訂閱狀態變化的群組。請勿為登錄而查詢名稱、用索引取第一組或主動切換狀態，這些操作可能提前執行延遲模板內的標記延伸。

```csharp
using var roots = new WinUiVisualStates(window, ("Main", layoutGrid, choices));
await WinUiInspectionHost.ListenAsync(window, serverPath, stopToken, validation: null, visualStates: roots);
```

若要共用表單驗證，第四個參數傳入表單實例。登錄 1 至 64 個不同的根元素，固定識別字規則與表單相同。程式需保留既有參考。若同一批物件改指其他紀錄而 DataContext 不變，先呼叫 `roots.Invalidate()`。停止監聽後再釋放登錄。SDK 在選取期間追蹤該根繼承的資料。路徑變更時請重新選取。其他根的資料獨立變更不會使這次選取失效。

1. 在 `connect` 確認 SDK 公告了 `visualStates`。依序呼叫 `select_winui_field(targetId, rootKey="Main")` 及 `get_triggers(targetId, elementId)`。WinApp 樹代號和驗證欄位鍵無法識別狀態根。
2. `groups` 內每組的 `current` 都從自身 `states` 陣列的零起算，沒有當前狀態時為 null。狀態內的 `triggers` 列出內建 StateTrigger 的旗標，其他型別的旗標為 null。若有 `adaptiveTriggers`，請依相同索引讀取內建 AdaptiveTrigger 的 `minWindowWidth` 和 `minWindowHeight`，單位是有效像素。零是有效門檻，某一維度為 null 表示沒有可回報的下限。其他類型的項目為 null。請用 `current` 核對實際狀態，單憑門檻無法判定。舊 SDK 可能缺少這些資料。請先升級 Server，舊 Server 收到新版回覆時可能回報 `InvalidWinUiReply`。
3. 兩個狀態都可能讓寬度變成 132。比較 `setterCount` 及依宣告順序排列的 `setterPaths`，例如 `["Width"]` 和 `["Width", "Height"]`。只列出可辨識的佈局屬性名稱，其餘位置為 null。空陣列表示沒有 setter；整個欄位為 null 或缺少時，表示 SDK 未提供宣告資料。查詢不解析目標、不讀 setter 值，不能證明哪個 setter 生效，也不查 FrameworkElement 事件觸發器或回放歷史。

SDK 最多暫存選定的群組兩分鐘，讀取不延長期限。切換欄位、卸載、更換資料、替換群組或到期後請重新選取。原根或登錄群組已消失時需重新登錄。缺少該能力回 `Unsupported`，狀態無法核實回 `StatesUnavailable`，同一根超過 16 個群組、128 個狀態、256 個觸發條件或 256 個 setter回 `StateLimit`。錯誤不附帶部分清單。

## 查 WinUI 3 寬度與可見性的來源

1. 用 `connect(framework="winui")` 連線，確認能力清單包含 `dpValueSource`。從 `get_visual_tree` 選擇有代號的節點，或沿用 `select_winui_field` 的 WinApp TextBlock 代號。回收容器或密碼欄位不提供可重用的視覺節點代號。
2. 以同一個 `targetId` 和 `elementId` 呼叫 `get_dp_value_source`，指定 `Width` 或 `Visibility`。也接受 `FrameworkElement.Width` 和 `UIElement.Visibility`。一次僅回覆一個屬性。
3. `baseSource` 是 WinApp 回報的生效層，例如 `Style`、`Local` 或 `Default`。查詢 TextBlock 的 `Width` 時，若 WinApp 確認有一般綁定，會回覆 `baseSource="Binding"`。數字是 Width 屬性目前的值，不是文字寬度。常數、資源與 `x:Bind` 都可能顯示 `Local`，回覆不包含綁定路徑或資源鍵。若不需要數字，請確認有 `widthBinding`，以 `name` 和 `automationId` 選取欄位，再用 `get_bindings` 查 `Width`。`Unknown` 不代表沒有綁定。有 `bindingDeclaration` 時，再用 `get_bindings` 指定 `declarationOnly=true` 和 `propertyName="Text"` 或 `"Width"`。WinApp 須核實下述同類 TextBlock 宣告。例如 `{x:Bind Model.Price, Mode=OneWay}` 會回 `declaration=x:Bind` 與 `explicitMode=OneWay`，一般 `Binding` 和常值 `Literal` 分開標示。只辨認以點分隔的簡單識別字與可選的明寫模式，逗號後可省略空格。其他標記或無法核實的來源回 `SourceUnavailable`。父層可能指定 `x:DefaultBindMode`，省略模式時仍回 `Unknown`。不傳回值、路徑或原始標記。宣告為 OneWay 仍可能缺少通知，因此 `currentBinding` 與 `transfer` 都是 `Unknown`。有 `widthDeclaration` 時，可沿用同一選取，以 `get_resource_chain` 指定 `propertyName="Width"` 與 `resourceKey="Meter"`。WinApp 必須能核對建置時的原始碼、唯一的自閉合 TextBlock 宣告、`x:Name` 與 `AutomationProperties.AutomationId`。標記可以分行，行數須符合回報的來源範圍，長度上限為 4,096 個 UTF-16 編碼單元。鍵名限 256 個 ASCII 字元，以英文字母或底線開頭，其後可含英數字、底線、點或連字號。`declaration` 回 `StaticResource`、`ThemeResource` 或 `DifferentKey`，沒有可核實的宣告則回 `SourceUnavailable`。不傳回原始標記、鍵名或來源路徑。即使主題宣告仍在，後來寫入的同值也可能不再跟隨主題，因此 `currentSource` 仍為 `Unknown`，`complete=false`。若無法確認來源會回覆 `SourceUnavailable`。即使寬度相同，清除本機值後也可能由樣式接手。明確將寬度設為 Auto 時，可能看到 `valueState="Unset"`、`value=null` 和 `baseSource="Local"` 同時出現。

在 WinApp 視覺樹選取 WinUI 3 的 Button 後，還可以指定 `Style` 或 `Template`（也接受 `FrameworkElement.Style`、`Control.Template`）。此時 `valueState="SourceOnly"`、`value=null`。只依 `baseSource` 判斷指定屬性的來源。隱式樣式可以讓 Template 來自 Style，同時 Style 屬性本身仍顯示 Default。這些資料無法還原 BasedOn、主題字典或模板子項所有權。

同一按鈕也能以 `Height` 或 `FrameworkElement.Height` 讀取本機高度。`Width` 在來源是 `Animation` 時可回傳有限數值。兩個 VisualState 可以有相同寬度和來源。`Local` 也可能來自主題資源，不足以核實資源鍵或引用方式。

此查詢未提供遭覆蓋的層次或 WPF 的動畫、強制轉值及運算式旗標。未提供的旗標不可當作 false。連線中斷或節點改變後請重新選取。

## 查核 WinUI 3 欄位

檢查[既有的 WinApp 視窗](reference/tools/index.md#檢查執行中的-winapp-視窗)請使用獨立的視覺診斷流程。使用可信任、本機可重建的 C# 未封裝 Debug 專案，先建置 Windows x64 版本。將 [Microsoft WinApp 0.9.0 x64](https://github.com/microsoft/WinAppCli/releases/tag/v0.9.0) 或 [Microsoft WinApp 0.8.0 x64](https://github.com/microsoft/WinAppCli/releases/tag/v0.8.0) 完整解壓縮至可信任的本機目錄。透過 PowerShell 7.4 以上版本執行已註冊 Server 旁的[偵錯啟動腳本](https://github.com/Evanlau1798/wpf-devtools-mcp#try-winui-3)。使用 `-Project` 時腳本會啟動新的應用程式並在可寫入的 Server 目錄暫存程序識別檔，不會附加到既有程序。停止腳本就會撤銷探索資格。App 和 Microsoft DevTools 元件會留到 App 結束。 請讓 `winapp.exe` 和兩個 DevTools DLL 來自同一份套件。`connect` 回覆的 `providers` 中，`winapp` 的 `version` 代表所用的 CLI 版本。既有視窗請使用原先啟用它的套件。

先使用只有一個可見視窗的開發資料。選擇 x:Name 唯一的固定 TextBlock，指定能識別該筆資料且唯一的 AutomationId。直接父層及上兩層須為 Grid、StackPanel、Border、RelativePanel 或 CommunityToolkit SwitchPresenter。避開會回收或原地換資料的範本。若欄位代碼與識別資料全都不變，無法靠元素代碼察覺底層商業物件已更換。

1. 呼叫 `connect(framework="winui")`。有多個候選時，於 60 秒內帶相同 framework 與已確認的 choiceId 重試。不要依順序猜測。
2. 以[官方範例](https://github.com/microsoft/WinAppCli/tree/v0.8.0/samples/winui-unpackaged-app)為例，呼叫 `select_winui_field(targetId, name="CounterText", automationId="CounterDisplay")`。此步依 x:Name 核對結構及資料識別，傳回 elementId。每次讀取都會再核對識別。
3. 計數器可見時，呼叫 `read_winui_field(targetId, elementId, field="text")`，未操作前應顯示 `Count: 0`。若欄位消失，逐次指定 `regionVisibility`（上兩層）、`parentVisibility`（直接父層）或 `visibility`（欄位本身）。父層收合時，欄位自己的 Visibility 仍可能是 Visible。各次查詢代表不同時間點。
4. 切換框架前先呼叫 `disconnect(targetId)`。重開 App 後重新連線與選取。缺少 WinApp、結果無效、逾時或視窗失效時，先排除該原因。WPF 可以獨立使用。

欄位可見時，使用 `read_winui_field(targetId, elementId, field="textBinding")` 查詢文字綁定的證據。只有 WinApp 證實 Text 使用一般綁定時才回傳 `Binding`。一般值會得到 `Unknown`，可能來自編譯式 `x:Bind` 或固定文字。這次回覆省略文字內容。若要讀目前的目標字串，請另查 `text`。這兩種查詢都無法確認來源路徑或通知是否送達。

若視窗啟用開發 SDK，可在 `providers` 的 `sdk` 項目查找 `bindings` 與 `viewModel`，再以 `select_winui_field(targetId, sdkName="AmountLabel")` 選取唯一且已載入的 TextBlock。只使用這次取得的代號。 若有 `bindingSubtree`，可用 `sdkName` 選取容器，再呼叫 `get_bindings(targetId, elementId, propertyName="Text", recursive=true)`。範圍包含根和已實現的視覺後代，含範本零件。`visited` 包含走訪到的輸入與項目分支邊界，`skippedBranches` 計算略過的分支數。`bindings` 列出一般綁定，`unknown` 計算屬性適用但未觀察到運算式的欄位，可能包含 `x:Bind`。`index` 是本次快照從零起算的前序走訪位置。查詢不提供後代操作代號或更新權限。遇到 `BindingLimit` 請縮小範圍，限制為 12,000 個節點、64 筆綁定及 128 KiB 的 SDK 回覆。先升級 Server 再升級 SDK，舊 SDK 仍可使用原有單欄查詢。

1. 呼叫 `get_bindings(targetId, elementId, propertyName="Text")`。若 `kind` 是 `Binding`，先看模式、簡單路徑、轉換器是否存在及來源種類。`item=SameAsContext` 只代表目前 DataItem 和所選元素的 DataContext 參考相同。錯誤路徑也可能有 DataItem。對不超過 16 段的簡單 DataContext 路徑，若有 `clrPath.publicGetters`，可逐段比對。例如 `Row.Amunt` 的 `[true,false]` 表示第一段有公開 getter，但 Row 的宣告型別找不到 `Amunt` 的公開非索引 getter。SDK 從實際模型型別出發，後續只看密封參考型別的宣告，不執行 getter。陣列中的 null 代表無從判斷。這項資料不能證明執行期出錯或缺少通知。`transfer` 一律是 `Unknown`。沒有一般運算式時，`kind=Unknown` 也可能是固定文字或編譯式綁定。
2. 若來源是 DataContext 且路徑為 `Amount`，呼叫 `get_viewmodel(targetId, elementId, propertyName="Amount")`。省略欄位會分頁列出每頁最多 64 個公開實例屬性宣告，不含索引子。只檢查所選元素目前的模型，不執行 getter、轉換器或命令，不回傳值。
3. `chain` 由所選元素沿視覺樹列到 SDK 根元素。比對同次回覆中的 `contextIndex` 與 `local`。`Unset` 代表該層沒有本機值，`Null` 代表本機空值。即使兩層指向同一物件，下層仍可能指定了 `Value`。這些觀察無法證實邏輯繼承、資料傳遞成功或編譯式綁定的根。變更資料或重新掛載後請重新選取。

若想知道哪一層設定決定了 Visibility，請依序選用欄位的 `visibilitySource`、直接父層的 `parentVisibilitySource` 或上兩層的 `regionVisibilitySource`。每次只回傳該元素當下生效的來源，支援 `Default`、`Style`、`Local`。例如本機設為 Visible 時，即使樣式原本設為 Collapsed，仍只會回報 `Local`，無法據此判斷該樣式是否存在。來源缺失或無法辨識時回報 `SourceUnavailable`，可繼續使用同一欄位代號查詢值。

Server 透過官方實驗性操作 Surface.list 與 VisualTree.enumerate 在本機尋找唯一的欄位路徑。每次 VisualTree.query 都在記憶體內處理一個已選元素的完整屬性集合。讀文字時另行核對兩層容器、資料識別、可見性及無障礙元素的畫面位置。回覆只含指定欄位與對應識別碼。Server 不保存樹或屬性集合，主機可能保存指定欄位的回覆。單看 Visible 無法證明欄位沒有被其他內容遮住。

### 篩選後欄位消失

我們在隔離的 [WinUI Gallery 副本](https://github.com/microsoft/WinUI-Gallery/tree/07ff476140efb9ed8de5e4778160b34d8bbf358f)首頁植入兩個故障，讓既有的 `RecentlyVisitedTitle` 文字欄位顯示合成資料。故障和資料識別碼都只存在於測試副本。

欄位起初顯示 `125`。測試程式切換畫面後，我們分別查詢兩層容器。以下是直接父層的回覆範例，兩個代號都已代換。

```json
{
  "success": true,
  "targetId": "<targetId>",
  "elementId": "<elementId>",
  "field": "parentVisibility",
  "value": "Collapsed"
}
```

| 測試操作 | RecentSamplesPanel 的 `parentVisibility` | RecentRegion 的 `regionVisibility` |
| --- | --- | --- |
| 篩選 | Collapsed | Visible |
| 重新整理 | Visible | Collapsed |
| 沒有歷史紀錄 | Visible | Visible |

沒有歷史紀錄時，欄位本身應該收合。實測欄位回報 `Collapsed`，讀取文字收到 `FieldNotVisible`。不能用收合前的數值推斷隱藏後的內容。

我們移除兩條誤將共用容器收合的指派，保留空資料時隱藏欄位的條件。重建並重新連線後，舊代號失效。再次篩選和重新整理時，兩層容器及相鄰標題皆可見。另用 UI Automation 核對 EntryA 顯示 `125`、EntryB 顯示 `219`，沒有歷史紀錄時欄位仍隱藏。

### 欄位仍可見，數值卻沒有更新

在另一份未封裝範例副本中，我們把固定的 TextBlock 綁定到會發出 `PropertyChanged` 通知的屬性。來源從 `125` 變為 `219` 後，MCP 與 UI Automation 仍讀到 `125`。查核 XAML 發現 `{x:Bind Data.Amount}` [預設採用 OneTime](https://learn.microsoft.com/en-us/windows/apps/develop/data-binding/data-binding-in-depth)。只把這段改為 `{x:Bind Data.Amount, Mode=OneWay}`，重建並重播相同更新，兩邊都讀到 `219`。

只有需要跟隨來源更新的欄位才適用這項修正。請另外核對綁定宣告及變更通知。工具能讀取畫面欄位，無法單靠讀值判定編譯式綁定的模式或來源是否變更。

## 確認修正結果

同樣是明細金額不見了，WPF 可能是資料綁定路徑拼錯，WinUI 3 可能是金額顯示後上層容器才收合。只看一塊空白，無法分辨原因。

另外取得修改與重建許可後，重新選取修正版的程序。用兩筆不同訂單、相鄰欄位及一個應保持隱藏的欄位交叉核對，確認資料真的出現在正確的那一列。沿用舊元素代號或只確認建置成功，都不足以驗收。

[回到平台進度](index.md)
