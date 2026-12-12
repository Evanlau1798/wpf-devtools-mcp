# 如何驗證診斷結果

[English](../diagnosis.md)

## 查詢執行中的 WPF 偵錯視窗

請依[原始碼建置說明](https://github.com/Evanlau1798/wpf-devtools-mcp#try-the-wpf-source-build)，用 `Start-WpfDebugApp.ps1` 啟動您自己的本機 .NET 10 WPF 偵錯程式，或在指定視窗啟用 SDK。偵錯啟動會在該子程序載入檢查器，只開放主視窗。這條路徑適用於相依於已安裝框架、未開啟最佳化的開發建置。已啟動且沒有開啟診斷的程式無法直接連線。

工具是否需要確認由 MCP 主機決定，DevTools 不會另外彈窗。SDK 會核對實際 Server 執行檔路徑及 Windows 使用者工作階段。能以您的身分執行該 Server 的其他用戶端，也能查詢已啟用的視窗。

1. 呼叫 `connect()`。一個視窗直接取得 `targetId`。收到 `AmbiguousTarget` 時，依已知的程序 ID 和視窗控制代碼比對，60 秒內用 `connect(choiceId)` 指定。無法分辨就停止。候選不包含視窗標題或程式路徑。
2. 呼叫 `get_ui_summary(targetId)`，依按鈕名稱與位置區分同名項目。每次重新取得摘要，舊元素代號就會失效。摘要若被截斷，無法斷言其他按鈕不存在。
3. 呼叫 `get_interaction_readiness(targetId, elementId)`，查看按鈕和祖先的有效值與屬性來源。只有子項被強制轉值的資訊，無法確定原因。命令仍未求值。
4. 呼叫 `disconnect(targetId)` 結束連線。每條連線最多 30 分鐘。要停止接受新連線，請關閉視窗。整合 SDK 的程式也能由開發者取消監聽。

## 卡片已啟用，操作卻沒有反應

呼叫 `get_ui_summary(targetId, kind="commands")`，可找到直接綁定命令的 WPF ButtonBase 控制項，包括沒有名稱的卡片。依控制項型別與視覺樹位置辨識目標。位置只適用於當次摘要，若仍無法分辨就停止。

用這份摘要中的元素代號查 `get_interaction_readiness`，會多回傳命令綁定狀態、可辨識的簡單路徑，以及命令是否存在。卡片即使已啟用，仍可能同時出現 `PathError` 與 `hasCommand=false`。請比對程式碼裡的資料上下文與綁定路徑。查詢不回傳標題與命令參數，也不呼叫 `CanExecute` 或 `Execute`。修正後仍須另行驗證實際導覽結果。

## 修正後回到原本的欄位

WPF 先呼叫 `get_ui_summary(targetId, kind="boundText")`，再對具名且有綁定的 TextBlock 執行 `get_binding(targetId, elementId)`。先前的按鈕代號會失效。切換資料列後請重新定位。SDK 最多回傳 256 個字元的目標文字，只在受信任且資料適合提供給 Agent 的開發程式中啟用。

`bindingStatus` 與 `bindingPath` 描述當下的簡單綁定。遇到 `PathError` 要對照程式碼宣告，中途物件為空也可能出現相同現象。檢查器不會逐層讀取來源或重新執行 getter。`visibleText` 是通過版面檢查的目標值，仍需獨立核對實際顯示。裁切、文字省略、非作用中或不支援的欄位可能回傳 null，請先查看 `textState`。

綁定為 `Active` 時，畫面仍可能停在舊文字。讓使用者或測試端逐次操作，每次都回讀文字並核對預期狀態。單次觀察無法證明有發出變更通知。

### 選用的來源比對

只有在任務需要比較畫面值和資料來源時，才查看最新 `get_binding` 回覆中的 `sourceReadAvailable`。開發程式必須已用 `[InspectableNumber]` 標示該公開的 `int` 或 `decimal` 屬性。僅適用於快速且無副作用的 getter。不支援未標示的屬性或任意指定成員。

若可用，請在一分鐘內呼叫 `read_binding_number(targetId, elementId)`。這個工具**會在 UI 執行緒執行應用程式碼**。每個元素代號只可嘗試一次，getter 擲出例外也會消耗這次機會。取消無法撤回已開始的 getter。請勿自動重試。基本綁定查詢仍可使用。

### 確認修正結果

同樣是明細金額不見了，WPF 可能是資料綁定路徑拼錯，WinUI 3 可能是金額顯示後上層容器才收合。只看一塊空白，無法分辨原因。

另外取得修改與重建許可後，重新選取修正版的程序。用兩筆不同訂單、相鄰欄位及一個應保持隱藏的欄位交叉核對，確認資料真的出現在正確的那一列。沿用舊元素代號或只確認建置成功，都不足以驗收。

[回到平台進度](index.md)
