# Proficy IGS (Industrial Gateway Server) OPC UA + .NET 8 用戶端教學

IGS = Velotic（原 GE Vernova）Proficy **Industrial Gateway Server**，是 iFIX 隨附的通訊伺服器，核心為 Kepware KEPServerEX 引擎，內建 OPC UA Server。

本文分兩部分：
1. 取得 iFIX 免費試用版（內含 IGS）、安裝，並設定 IGS 的 OPC UA Server、安全策略與憑證信任。
2. 使用本資料夾的 .NET 8 主控台程式 `IgsOpcUaClient`，以 **Basic256Sha256 / SignAndEncrypt** + 帳密連線，瀏覽、讀取、寫入 tag。

> 資料確認日期：2026-12-08。試用版資訊取自 Velotic 官方試用頁。GE/Velotic 的 IGS 線上說明目前無法公開讀取，OPC UA 設定畫面依 Kepware「OPC UA Configuration Manager」手冊（IGS 使用同一套工具）撰寫；若你的畫面名稱略有不同，以實際畫面為準，並以 IGS 安裝後內附的說明檔（Help）為最終依據。

---

## 第一部分：安裝 iFIX 試用版（含 IGS）並設定 OPC UA

### 1. 申請與下載

1. 開啟 <https://www.velotic.com/products/proficy/ifix/free-ifix-hmi-scada-software-trial>，填寫表單。
2. 稍後會收到 Email，內含**一次性下載連結**（錯過可在頁面上 Request a new link）。下載檔很大（數 GB），請預留空間與時間。
3. 單一安裝程式內含試用版：**iFIX、Industrial Gateway Server (IGS)**、Proficy Historian、Operations Hub。本教學只需要 iFIX 與 IGS。

**試用限制**：iFIX 試用版每次執行限 **2 小時**，到時重新啟動即可，可重複使用。IGS 未授權時同樣以示範模式運作，會定時停止 Runtime，到時在系統匣重新啟動即可。

### 2. 安裝

下載的 `iFIX.iso` 在檔案總管按右鍵 → **掛接**（例如掛成 `E:\`）。光碟內容：

| 路徑 | 用途 |
|---|---|
| `E:\launcher.exe` | 整合安裝程式（iFIX、IGS、Historian…一起裝） |
| `E:\IGS\IGSsetup-7.71.271.0-Release.exe` | **只裝 IGS**（本教學只需要這個） |
| `E:\iFIX\Setup\setup.exe` | 只裝 iFIX |

**方式 A：只裝 IGS（建議，最快）**
1. 對 `E:\IGS\IGSsetup-7.71.271.0-Release.exe` 按右鍵 → **以系統管理員身分執行**。
2. 依精靈：接受授權 → 安裝路徑保持預設 `C:\Program Files (x86)\Proficy\Industrial Gateway Server` → 安裝類型選 Typical（預設已含 OPC UA、OPC Quick Client 與常用驅動）。
3. 若要求設定 **Administrator 密碼**，請記下來（OPC UA 帳密登入會用到）。
4. 完成後右下角系統匣會出現 IGS Administration 圖示，桌面也會有 IGS Configuration 捷徑。

**方式 B：整合安裝（要用 iFIX 畫面時）**
1. 以系統管理員執行 `E:\launcher.exe`。
2. 套件選 **SCADA Stand-Alone Server**，產品清單中保留 **SCADA (iFIX)** 與 **Industrial Gateway Server [IGS]**；Historian 不需要可取消。
3. 依畫面完成安裝並重新開機。

### 3. 建立模擬 tag（不需真實 PLC）

1. 在系統匣 IGS 圖示按右鍵 → **Configuration**，開啟 IGS 組態程式。
2. 若預設專案已有 **Simulation Examples** 之類的範例 Channel，可直接使用。否則自己建立：
   - 按 **Click to add a channel**，Driver 選 **Simulator**（若清單沒有，改選 **Memory Based** 或 **Advanced Simulator**，tag 位址請用新增 tag 視窗的位址提示按鈕查詢格式），名稱 `Channel1`。
   - 在 Channel1 下按 **Click to add a device**，名稱 `Device1`。
   - 在 Device1 下新增 tag：
     - `Counter`：Address `R0001`，Data Type `Word`（或 Short），Client Access `Read/Write`
     - `Message`：Address `S001`，Data Type `String`，Client Access `Read/Write`
3. 儲存專案（File → Save）。

對應的 OPC UA NodeId 通常是：`ns=2;s=Channel1.Device1.Counter`。實際 ns 數字以用戶端程式印出的 Namespace 表或 `browse` 結果為準。

### 4. 啟用 OPC UA Server

在 IGS Configuration 程式：**Project → Properties**（Property Editor）→ **OPC UA** 頁：

| 設定 | 建議 |
|---|---|
| Server Interface → **Enable** | **Yes** |
| Client Sessions → **Allow anonymous login** | 保持 **No**（預設），改用帳密登入 |
| Max. connections | 預設 128 即可 |

### 5. 設定端點與安全策略

系統匣 IGS 圖示按右鍵 → **OPC UA Configuration**（OPC UA Configuration Manager）→ **Server Endpoints** 分頁：

1. 選取現有端點按 **Edit...**（或 **Add...** 新增）。
2. **Network Adapter**：只在本機測試可選 Localhost only 或 Default；要給別台電腦連選 Default 或指定網卡。
3. **Port Number**：IGS 7.71 實測預設為 **49310**（Kepware 為 49320），請以畫面上顯示的為準（端點格式 `opc.tcp://<電腦名稱>:<port>`）。
4. **Security Policies**：勾選 **Basic256Sha256**，Message Mode 選 **Sign and Encrypt**。建議不要勾選 **None**。
5. 按 OK，確認端點已勾選 **Enable**。
6. 系統匣 IGS 圖示按右鍵 → **Reinitialize**，讓設定生效。

### 6. 帳號

`Allow anonymous login` 為 No 時，用戶端要以帳密登入：
- 可用 **Administrator** 加上安裝時設定的密碼。
- 或在系統匣 IGS 圖示按右鍵 → **Settings → User Manager** 新增專用帳號，並給予讀寫權限。

### 7. 憑證信任（雙向）

**(a) IGS 信任用戶端**
1. 先執行一次用戶端程式（見第二部分），程式會在 `pki\own\certs` 產生用戶端公開憑證（`.der`）。
2. 系統匣 IGS 圖示按右鍵 → **OPC UA Configuration** → **Trusted Clients** 分頁 → **Import...**，選上述 `.der` 檔。
   - 若用戶端連線被拒後，清單中已出現該憑證但帶有紅色 X（Rejected），選取後按 **Trust** 即可。
3. 系統匣 IGS 圖示按右鍵 → **Reinitialize**。

**(b) 用戶端信任 IGS**
- 第一次連線時程式會顯示 IGS 伺服器憑證的 Thumbprint 並拒絕。可在 **OPC UA Configuration → Instance Certificates → Export server certificate** 匯出伺服器憑證比對，確認無誤後加上 `--trust-server` 執行一次，程式會把它存到 `pki\trusted`，之後就不必再加。
- 或手動把匯出的伺服器憑證（.der）放到 `pki\trusted\certs`。

> 在 Instance Certificates 按 Reissue 重新產生伺服器憑證後，用戶端要重新信任新憑證。

---

## 第二部分：.NET 8 用戶端 `IgsOpcUaClient`

### 環境

- .NET 8 SDK
- NuGet 套件 `OPCFoundation.NetStandard.Opc.Ua.Client` **1.5.378.196**。最新的 2.0.x 只支援 .NET 10/11 與 .NET Framework 4.8，所以 .NET 8 使用 1.5.378 版本線。

### 版本資訊

| 項目 | 版本 / 設定 |
|---|---|
| 用戶端 SDK | OPC Foundation UA .NET Standard（`OPCFoundation.NetStandard.Opc.Ua.Client` 1.5.378.196） |
| OPC UA 規格 | 1.05（SDK 對應版本） |
| 執行環境 | .NET 8（`net8.0`），SDK 8.0.428 |
| 傳輸協定 | `opc.tcp`（UA TCP 二進位） |
| 安全原則 | Basic256Sha256 + SignAndEncrypt，帳密登入（UserName token） |
| 測試伺服器 | Proficy Industrial Gateway Server (IGS) 7.71.271.0，端點 `opc.tcp://localhost:49310` |
| 測試結果 | 2026-12-08 瀏覽、讀取、寫入皆成功 |

> IGS 7.71 端實作的 OPC UA 規格版本未在官方資料中確認；1.05 用戶端可向下相容較舊版本的伺服器，實測連線與讀寫正常。

### 設定 `IgsOpcUaClient/appsettings.json`

```json
{
  "EndpointUrl": "opc.tcp://localhost:49310",
  "SecurityPolicy": "Basic256Sha256",
  "SecurityMode": "SignAndEncrypt",
  "Username": "Administrator",
  "Password": "",
  "PkiRoot": "pki",
  "AutoAcceptServerCertificate": false
}
```

- `EndpointUrl`：連接埠改成 Server Endpoints 畫面顯示的值。
- `Password`：填入 IGS Administrator 密碼（或 User Manager 中帳號的密碼）。
- 也可用環境變數覆寫：`IGS_ENDPOINT_URL`、`IGS_USERNAME`、`IGS_PASSWORD`、`IGS_PKI_ROOT`。

### 編譯

在 `D:\deploy\IGS_OPCUA` 目錄（有 `IGS_OPCUA.sln`）直接執行：

```powershell
dotnet build
```

> **Windows 11「智慧型應用程式控制」(Smart App Control, SAC)**：若執行時出現「應用程式控制原則已封鎖此檔案」(0x800711C7)，代表 SAC 封鎖了未簽章的自建程式（`IgsOpcUaClient.exe/.dll`）及套件附帶但未簽章的 `BitFaster.Caching.dll`。SAC 沒有例外清單，可行做法：
> 1. 測試時暫時關閉 SAC，測完再開回來：Windows 安全性 → 應用程式與瀏覽器控制 → 智慧型應用程式控制設定。2026 年 4 月起的 Windows 11 更新已可隨時開關、不必重灌（但「評估模式」回不去）。
> 2. 保持 SAC 開啟、改用受信任的程式碼簽章（Microsoft Trusted Root Program 內 CA 的憑證，或 Azure Artifact Signing），每次編譯後對所有未簽章的 .exe/.dll 簽章。自簽憑證無效。

### 使用

先切到輸出目錄（`pki` 憑證資料夾會建立在這裡）：

```powershell
cd D:\deploy\IGS_OPCUA\IgsOpcUaClient\bin\Debug\net8.0
```

列出伺服器端點（不需登入，確認有 Basic256Sha256 / SignAndEncrypt）：

```powershell
.\IgsOpcUaClient.exe endpoints
```

第一次連線並信任伺服器憑證（之後到 IGS 的 Trusted Clients 信任用戶端憑證並 Reinitialize，再執行一次）：

```powershell
.\IgsOpcUaClient.exe browse --trust-server
```

瀏覽 Objects 底下三層，找到 tag 的 NodeId：

```powershell
.\IgsOpcUaClient.exe browse i=85 3
```

讀取：

```powershell
.\IgsOpcUaClient.exe read "ns=2;s=Channel1.Device1.Counter" "ns=2;s=Channel1.Device1.Message"
```

寫入（程式會依 tag 目前的型別自動轉換）：

```powershell
.\IgsOpcUaClient.exe write "ns=2;s=Channel1.Device1.Counter" 123
```

> 實測（IGS 7.71.271，2026-12-08）：Simulator 驅動的 `R` 位址（如 R0001）會自動遞增，寫入 123 後回讀可能已變成 124；`K` 位址（如 K0001）是固定值，寫入後回讀相同。

### 程式重點

- 以 `ApplicationInstance.CheckApplicationInstanceCertificatesAsync` 建立 / 載入用戶端自簽憑證（`pki/own`）。
- 從 Discovery 取得端點，**只挑** `Basic256Sha256 + SignAndEncrypt`；伺服器沒提供就直接報錯，不會退回 None。
- 伺服器憑證預設不自動接受；未信任的憑證會存到 `pki/rejected`，需人工確認或加 `--trust-server`。
- 帳密以 `UserIdentity(username, password)` 登入（密碼在加密通道內傳送）。
- 寫入只帶 Value，不帶時間戳。

### 常見錯誤

| 錯誤 | 原因 / 處理 |
|---|---|
| `SocketException` 拒絕連線 | IGS Runtime 未啟動、OPC UA 未 Enable，或連接埠不對 |
| 找不到 Basic256Sha256/SignAndEncrypt 端點 | Server Endpoints 沒勾該安全策略，或改完沒 Reinitialize |
| `BadSecurityChecksFailed` / `BadCertificateUntrusted` | IGS 還沒信任用戶端憑證：Trusted Clients → Import 或 Trust，再 Reinitialize |
| 程式提示伺服器憑證未受信任 | 加 `--trust-server`，或手動放到 `pki\trusted\certs` |
| `BadIdentityTokenRejected` / `BadUserAccessDenied`（登入時） | 帳密錯誤，或帳號在 User Manager 中被停用 |
| `BadNodeIdUnknown` | NodeId 錯誤，先用 `browse` 找正確路徑 |
| `BadUserAccessDenied` / `BadNotWritable`（寫入時） | 帳號沒寫入權限，或 tag 的 Client Access 是 Read Only |
| 執行一段時間後斷線 | 試用 / 示範模式時間到，重新啟動 Runtime |

### 參考資料

- [iFIX 免費試用（Velotic，內含 IGS）](https://www.velotic.com/products/proficy/ifix/free-ifix-hmi-scada-software-trial)
- [Kepware OPC UA Configuration Manager 手冊](https://cdn.kepware-opc.cz/downloads/KEPServerEX/Kepware_OPC-UA-Configuration-Manager-Manual.pdf)
- [Connect to Industrial Gateway OPC Server（EMQX Neuron 文件，含 IGS 托盤選單與 Reinitialize 步驟）](https://docs.emqx.com/en/emqx-neuron/latest/configuration/south-devices/opc-ua/igs.html)
- [OPCFoundation.NetStandard.Opc.Ua.Client (NuGet)](https://www.nuget.org/packages/OPCFoundation.NetStandard.Opc.Ua.Client/)
