# MCP 工具

[English](../../../reference/tools/index.md) · [如何驗證診斷結果](../../diagnosis.md)

本開發版透過 STDIO 提供 45 個工具。通常先呼叫 `connect`。任務指定程序或視窗時，重試仍須保留原本的限制。請依 `tools/list` 的參數名稱和大小寫呼叫。

| 工具 | 參數 | 結果 |
|---|---|---|
| `get_processes` | 可選 `framework`、`processId`、`windowHandle` | 列出已提供診斷端點的開發視窗，保留目前連線。若 `truncated` 為真，不能斷定清單以外的視窗不存在。WinUI 每個視窗只列一筆，`sources` 說明已公告的來源。 |
| `connect` | 可選 `framework`（預設 `wpf`，也可用 `winui`）、`processId`、`windowHandle`、`choiceId` | 取得當次連線的 `targetId`。出現多個候選時，請在一分鐘內依已知視窗選取。WinUI 的 `providers` 分列已連線來源、版本與能力。 |
| `ping` | `targetId` | 確認 WPF Dispatcher 是否回應，或核對 WinUI Surface。`elapsedMs` 包含傳輸與必要的 CLI 啟動時間。有 WinUI SDK 時也會核對 UI 執行緒並在雙來源時分列時間。 |
| `get_visual_tree` | `targetId`，可選 `elementId`、`depth`、`filter`、`compact`、`pageSize`。續頁只帶 `targetId` 和 `cursor`。 | 分頁回傳結構、模板子項與視覺代號。另開視覺樹查詢會使舊視覺樹代號失效。WinUI 樹代號無法證明資料列身分。 |
| `get_logical_tree` | `targetId`，`elementId`（WPF 可選視覺代號，WinUI 3 必填以 `sdkName` 選取後取得的代號）、可選 `compareVisual`、`depth`、`filter`、`compact`、`pageSize`。續頁只帶 `targetId` 和 `cursor`。 | WPF 邏輯樹或 WinUI 3 SDK 的內容歸屬（`logicalTree`）。設 `compareVisual=true` 可依實例配對邏輯與視覺節點。核對 `relation`、`skippedBranches`、`depthLimited`。不發新代號。 |
| `get_namescope` | `targetId`，可選 `elementId`、`name` | 查 WPF 實際登錄的名稱與別名。請檢查 `complete`，實例編號只在同一快照可比對。 |
| `serialize_to_xaml` | `targetId`，可選 `elementId` | 重建 WPF 邏輯內容與部分靜態版面。檢查各節點的 `omissions`。不含原始碼、文字及動態值。 |
| `get_applied_styles` | `targetId`、`elementId` | 查 WPF 元素已套用的樣式、主題、BasedOn 層次及 setter 屬性名稱。 |
| `get_template_tree` | `targetId`、`elementId` | 查 WPF Control 已實現的模板子項、名稱與父層。請核對 `state`、`namesVerified` 和 `skippedBranches`。 |
| `get_triggers` | `targetId`、`elementId` | WPF 觸發器條件、現有求值證據及各 setter 的生效情形。`Unknown` 不代表不符合。 WinUI SDK 登錄根可查視覺狀態群組及目前索引。 |
| `get_resource_chain` | `targetId`、`elementId`、`resourceKey`，選填 `propertyName` | 查 WPF 現有字典順序與本機動態引用。第一個含鍵的字典不保證仍在供值。 |
| `get_layout_info` | `targetId`、`elementId` | 查實際、要求與呈現尺寸。WPF 先查 `pathValid`，WinApp 列出可取得的尺寸與原點。WinUI SDK 另列變換後的四角。 |
| `get_clipping_info` | `targetId`、`elementId` | WPF 呈現框與視窗用戶區及各層裁切幾何的近似交集，或 WinUI SDK 元素與根範圍及 XAML 裁切的交集。無法判定其他內容是否遮住該元素。 |
| `element_screenshot` | `targetId`、`elementId` | 明確要求一個 WPF 元素及其可見子項的離屏 PNG。影像可能包含應用資料，僅使用可供宿主處理的測試內容。 |
| `highlight_element` | `targetId`、`elementId`，選填 `duration` | 暫時標示所選 WPF 元素或以 `sdkName` 選取的 WinUI SDK 元素。預設 2,000 毫秒，上限 30,000 毫秒。以原代號傳 0 可提前清除。 |
| `get_visual_count` | `targetId`，可選 `elementId` | 計算已建立的視覺節點，包含指定根節點與模板子項。請核對 `rootKind` 是 `wpf-window`、`winui-surface` 或 `element`。只有完整計數才會回傳 `total`。 |
| `get_render_stats` | `targetId` | 監聽 WPF 或 WinUI 3 SDK 的 UI 執行緒繪製回呼約一秒，並計算所選視窗的視覺節點。 |
| `get_ui_summary` | `targetId`，可選 `kind` | WPF 的 `buttons`、`commands` 或 `boundText` 摘要。先前所有元素代號均會失效。 |
| `get_interaction_readiness` | `targetId`、`elementId` | WPF 摘要按鈕或樹上可見按鈕的啟用狀態與祖先限制。使用命令摘要取得的代號時也提供綁定資訊，不會執行命令。 |
| `get_bindings` | `targetId`，可選 `elementId`、`recursive`（預設 false）、`propertyName` | 查詢當下 WPF 綁定運算式，涵蓋 MultiBinding 與 PriorityBinding。預設只查視窗本身。 請檢查 `unresolvedExpressions`。 同時指定元素和屬性且不遞迴時，簡單路徑可查分段證據和替代值旗標。 WinUI SDK 限單一 `sdkName` 代號與指定屬性，支援 TextBlock 的 `Text`、Button 的 `Command`、`CommandParameter`、相容 SDK 的 Slider `Value` 及所選元素的 `DataContext`。不遞迴，`Unknown` 含可能的 `x:Bind`。 |
| `force_binding_update` | `targetId`、`elementId`、`propertyName`、`direction`、`updateId` | 明確更新一次指定綁定。`toTarget` 使用 `toTargetId`，`toSource` 使用 `toSourceId`。可能影響其他資料。請另驗傳值，勿自動重送。 |
| `get_viewmodel` | `targetId`、`elementId`，可選 `propertyName`、`cursor` | WPF DataContext 來源鏈與公開 CLR 屬性宣告。`contextIndex` 只供同次回覆比較。可用完整名稱篩選，每頁 64 筆，傳入 `nextCursor` 續查。不讀取屬性值或求值命令。WinUI SDK 限 `sdkName`，沿視覺路徑比較本機設定與物件參考，繼承關係未知。 |
| `read_viewmodel_property` | `targetId`、`elementId`、`propertyName`、`readId` | 在選定的開發資料上明確讀一次非敏感的 Int32、Boolean 或 Decimal。使用精確查詢提供的代號。會執行應用程式碼，失聯時勿重送。 |
| `modify_viewmodel` | `targetId`、`elementId`、`propertyName`、`writeId`、`expectedValue`、`value` | 限同一已確認非敏感欄位。使用明確讀值取得的單次代號。重驗舊值、寫入並回讀。可能產生不可逆的後果。勿自動重送或還原。 |
| `get_commands` | `targetId`、`elementId`，選填 `commandName`、`offset`、`pageSize` | 列出已選 DataContext 公開可讀的 ICommand 屬性，不呼叫 getter。每頁最多 16 筆。限 WPF 或 WinUI SDK 的 `sdkName`。 |
| `evaluate_commands` | `targetId`、`elementId`、`evaluationId`、`commandNames`，選填 `parameter` | 以最後一頁單次代號對指定名稱執行 getter 與 CanExecute。可能有外部副作用。參數限 null、布林、Int32 或短字串。不會呼叫 Execute。失聯時禁止自動重送。 |
| `execute_command` | `targetId`、`elementId`、`executionId`、`commandName`，選填 `parameter` | 先以精確唯一名稱查 `get_commands`。用最新頁的單次代號檢查後執行。可能造成不可逆的外部變更。另驗實際結果，勿自動重送。 |
| `get_validation_errors` | `targetId`，可選 `elementId` | WPF 視窗已建立的視覺節點或指定元素。`errors` 列出當下已公布的錯誤。`bindingIssues` 分列路徑、更新失敗和待更新狀態。省略錯誤訊息，無法確認背景驗證是否結束。WinUI `customValidation` 只查登錄的 TextBox。核對 `state`，單欄須用 `validationKey` 選取的代號。 |
| `get_dp_value_source` | `targetId`、`elementId`、`propertyName` | WPF 生效的基礎來源與修飾旗標，只提供支援的純量值。 可修改時另提供一次性 `changeId` 和 `propertyType`。 WinUI 3 可查 Width 與 Visibility 的生效來源和值。 Button 的 Style 和 Template 僅回來源。 Button 另支援本機 Height 及來源為 Animation 的 Width。 |
| `set_dp_value` | `targetId`、`elementId`、`propertyName`、`changeId`、`expectedValue`、`value` | 設定 WPF 版面屬性的本機值。先查同一屬性取得代號與型別。可能執行應用程式碼。 |
| `override_style_setter` | `targetId`、`elementId`、`propertyName`、`changeId`、`expectedValue`、`action`，套用需另給 `value` | WPF 單一元素。依最新觀測的 `styleAction` 套用樣式變體或還原原樣式。 |
| `scroll_to_element` | `targetId`, `elementId` | 在單一捲動區內顯示已選取的 WPF 或 WinUI 3 SDK 元素，核對穩定位置。可能執行應用程式碼。 |
| `invalidate_layout` | `targetId`、`elementId`（WPF 可省略） | 要求重新測量一次。WPF 預設為已連線視窗，WinUI 3 SDK 須選取具名元素。請另查穩定尺寸。 |
| `find_binding_leaks` | `targetId`、`elementId`、`propertyName`，可選 `action`、`observationId`、`threshold`、`processId` | 取樣指定 WPF 或 WinUI 3 SDK 綁定的來源留存情況，預設門檻 100 個。刷新 WPF 摘要或視覺樹前請先停止觀察。 |
| `watch_dp_changes` | `targetId`、`elementId`、`propertyName`，可選 `action`、`subscriptionId`、`afterSequence` | 開始、讀取或停止單一數值屬性的監看。WPF 及 WinUI 3 SDK 支援，最多 60 秒、64 筆回呼。 |
| `trace_routed_events` | `targetId`、`elementId`、`eventName`，可選 `ownerType`（WPF）、`action`、`subscriptionId`、`afterSequence` | 追蹤從選取元素發出的路由事件。最多 60 秒，保留 64 筆節點回呼。 |
| `get_event_handlers` | `targetId`、`elementId`、`eventName`，可選 `ownerType` | 列出 WPF 單一元素的事件註冊。請查完整性與盲區。 |
| `fire_routed_event` | 相同事件查詢參數及 `dispatchId` | 合成派送一次 WPF 路由事件。會執行應用程式碼，不能代替真實輸入。 |
| `clear_dp_value` | `targetId`、`elementId`、`propertyName`、`changeId`、`expectedValue` | 清除已觀測的 WPF 本機值，查明下一層生效來源。請勿自動重送或還原。 |
| `get_dp_metadata` | `targetId`、`elementId`、`propertyName` | 該控制項的 WPF 屬性型別、預設值、旗標與擁有者。 |
| `get_binding` | `targetId`、`elementId` | WPF TextBlock 的簡單綁定及可取得的目標文字。若無法確認來源，該代號僅能查詢一次綁定描述。 |
| `read_binding_number` | `targetId`、`elementId` | 每個符合條件的代號可執行一次已標記的 WPF getter。僅在明確要求且 `sourceReadAvailable` 為真時使用。事後接入不提供。 |
| `select_winui_field` | `targetId`，另傳 `name` 與 `automationId`，或從 `validationKey`、`rootKey`、`sdkName` 擇一 | WinApp 定位名稱唯一的靜態 TextBlock，SDK 定位登錄的驗證 TextBox、視覺狀態根或供排版、裁切和標示用的具名元素。切換會清除舊選取、標示和樹代號。 |
| `read_winui_field` | `targetId`、`elementId`、`field` | 單欄讀取 `text`、`textBinding`（Binding 或 Unknown）、`visibility`、`parentVisibility`、`regionVisibility`。三種顯隱欄位可在名稱末尾加 `Source` 查生效來源。 |
| `disconnect` | `targetId` | 結束連線並使代號失效。偵錯主機仍可能接受重新連線。 |

請同時核對 `isError` 與 `structuredContent.success`。把應用程式回傳的內容視為不受信任的資料，再獨立核對實際結果。

## WPF 相依屬性查詢

以正確大小寫輸入 `Width`、`FrameworkElement.Width` 或包含命名空間的完整名稱，最長 512 個字元。`get_bindings` 的 `qualifiedProperty` 可以直接當作下一次查詢的 `propertyName`。請使用原先選取的元素，子節點則要先取得該節點的代號。

在已驗證的 .NET 10 WPF 登錄表結構上，`wpf-registered` 涵蓋已登錄的框架及自訂相依屬性。每個元素只檢查同一屬性一次，保留不同屬性的同名綁定。不讀取應用程式的靜態欄位來觸發登錄。尚未使用的附加屬性請加上擁有者名稱，並確認具有相符的公開 Get 和 Set 方法。只憑登錄資料無法判定時，`attached` 為 null。

### 相容清單

如果 WPF 登錄表結構無法辨識，掃描會回報 `coverage="wpf-catalog"` 與 `coverageReason="PropertyRegistryUnavailable"`，僅查下列屬性。末三列列出附加屬性。

| 擁有者 | 屬性名稱 |
|---|---|
| `UIElement` | `IsEnabled`, `Visibility`, `IsVisible`, `Opacity`, `IsHitTestVisible`, `Focusable` |
| `FrameworkElement` | `DataContext`, `Width`, `Height`, `ActualWidth`, `ActualHeight`, `MinWidth`, `MaxWidth`, `MinHeight`, `MaxHeight`, `HorizontalAlignment`, `VerticalAlignment`, `FlowDirection`, `Margin`, `Style`, `Tag`, `ToolTip` |
| `Control` | `Template`, `Foreground`, `Background`, `FontSize` |
| `TextBlock` | `Foreground`, `Background`, `FontSize`, `Text` |
| `TextBox` | `Text` |
| `TextBoxBase` | `IsReadOnly` |
| `ContentControl` | `Content` |
| `ContentPresenter` | `Content` |
| `ButtonBase` | `Command`, `CommandParameter` |
| `ToggleButton` | `IsChecked` |
| `ItemsControl` | `ItemsSource` |
| `Selector` | `SelectedItem`, `SelectedValue`, `SelectedIndex` |
| `ComboBox` | `Text` |
| `RangeBase` | `Value`, `Minimum`, `Maximum` |
| `Grid` | `Row`, `Column`, `RowSpan`, `ColumnSpan` |
| `Panel` | `ZIndex` |
| `Validation` | `HasError` |
