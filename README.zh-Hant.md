[English](README.md) | [Tiếng Việt](README.vi.md) | [简体中文](README.zh.md) | **繁體中文** | [العربية](README.ar.md)

<div align="center">

# homelab-diagram

**為你的 homelab 繪製網路拓撲圖，它懂得什麼是交換器連接埠、VLAN 和 Proxmox 容器。**

描述你的實驗室（或讓 AI 代勞），再用拖放微調拓撲圖。在瀏覽器中執行，資料始終留在你手中。

<p>
  <img alt="狀態：早期預覽" src="https://img.shields.io/badge/status-early%20preview-E8A33D?style=flat-square&labelColor=0f172a">
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-3b82f6?style=flat-square&logo=dotnet&labelColor=0f172a">
  <img alt="Windows、Linux、macOS" src="https://img.shields.io/badge/runs%20on-Windows%20%C2%B7%20Linux%20%C2%B7%20macOS-3b82f6?style=flat-square&labelColor=0f172a">
  <a href="LICENSE"><img alt="MIT 授權" src="https://img.shields.io/badge/license-MIT-3b82f6?style=flat-square&labelColor=0f172a"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/discussions"><img alt="Discussions" src="https://img.shields.io/github/discussions/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
</p>

**[線上試用](https://goblinmine.github.io/homelab-diagram/)** · [下一版預覽](https://goblinmine.github.io/homelab-diagram/next/) · [快速開始](#快速開始) · [三種繪圖方式](#三種繪圖方式) · [你的資料](#資料留在你手中) · [發展藍圖](#發展藍圖) · [使用編輯器](https://github.com/Goblinmine/homelab-diagram/wiki)（英文） · [參與貢獻](CONTRIBUTING.md)（英文）

<br>

<img src="docs/example.png" alt="用編輯器製作的 homelab 拓撲圖：網際網路、ISP 路由器、防火牆、具有 VLAN 連接埠的交換器、各種裝置，以及一台 Proxmox 伺服器與其虛擬機器和容器" width="100%">

</div>

<br>

<h3 align="center">三種繪圖方式</h3>

<table>
  <tr>
    <td align="center" width="33%">
      <b>手動繪製</b><br>
      <sub>從元件面板拖出交換器、路由器、伺服器和虛擬機器，連接連接埠，設定網路和 VLAN。纜線會自動佈線。</sub>
    </td>
    <td align="center" width="33%">
      <b>借助 AI</b><br>
      <sub>AI 會詢問你實驗室的情況並寫好專案檔案（<a href="CLAUDE.md"><code>CLAUDE.md</code></a> 會告訴它怎麼做）。開啟檔案，編輯器就會排列好一切。也可以<a href="#連接-ai-助理mcp">透過 MCP 連接它</a>，看著它在你的分頁中繪製拓撲圖。</sub>
    </td>
    <td align="center" width="33%">
      <b>利用現有資料</b><br>
      <sub><b>開啟</b>可讀取原始指令碼的舊 <code>inventory.yaml</code>；<b>匯入裝置清單</b>可讀取來自掃描結果、DHCP 租約或試算表的 CSV 或 JSON。</sub>
    </td>
  </tr>
</table>

<h3 align="center">專為網路打造，不只是方框和箭頭</h3>

<p align="center">
  交換器有真實的連接埠列，並顯示每個連接埠所屬的網路。線寬表示連結速度，主幹連結與存取連結外觀不同，<br>
  卡片採用其網路的顏色。任何裝置都能容納硬體、虛擬機器、容器、應用程式、儲存池，以及 DMZ 之類的分區。
</p>

<p align="center">
  從「網路」群組新增<b>配線架</b>，每個插孔可連接兩條纜線。從上半部拖曳可連接交換器側（S），
  從下半部拖曳可連接裝置側（D），也可以將兩側分成兩列顯示。<br>
  在<b>插孔顏色</b>中，可以選擇 VLAN、整個插孔使用自訂顏色，或正面自訂、背面依 VLAN。
  自訂顏色在 S 連接埠上設定。纜線顏色維持不變。
</p>

<p align="center">
  <img src="docs/editor.png" alt="編輯器：左側是元件面板，中間是拓撲圖，右側是交換器的連接埠表" width="100%">
</p>

<h3 align="center">記錄整個實驗室，而不只是機櫃</h3>

<p align="center">
  Wi-Fi 用戶端、WireGuard 通道、Tailscale 網路、UPS 供電、電力線轉接器、LACP 聚合、連接埠轉送和備份工作都有各自的線條樣式。<br>
  叢集會列出其節點；房間、機櫃和據點容納畫在其中的內容。每張卡片都能保存備註、連結、標籤、序號和保固日期。<br>
  <b>清單</b>檢視列出每台裝置和每個應用程式及其 IP、網路和位置，可依你的喜好分組，並為每一項提供詳細資訊窗格；在那裡輸入你的裝置，拓撲圖會自動排列並接線。它可以批次編輯，匯出 CSV 或 Markdown，並指出重複的 IP 和失效的連結。
</p>

<h3 align="center">需要時有結構，想要時有自由</h3>

<p align="center">
  卡片可以拖到任何位置。虛擬機器和容器在裝置內自動分欄排列，所以新增第 40 個容器時不必重新整理其餘 39 個。<br>
  按兩下重新命名，按右鍵開啟操作選單，支援複製和貼上，一切都能復原。備註、區域和自訂值可以補足內建功能沒有涵蓋的內容。
</p>

<p align="center">
  <img src="docs/img/editing.png" alt="卡片的右鍵選單，包含重新命名、建立複本、複製、貼上和刪除" width="520">
</p>

<h3 align="center">放心分享</h3>

<p align="center">
  匯出 PNG 或 SVG 時會替換你的真實網域和 Wi-Fi 名稱，可直接用於 Reddit、Wiki 或你的文件。
</p>

<p align="center">
  <img src="docs/img/export.png" alt="匯出對話方塊，包含格式、解析度和遮蔽隱私資訊的選項" width="400">
</p>

<br>

## 快速開始

**在瀏覽器中：** 開啟 **[goblinmine.github.io/homelab-diagram](https://goblinmine.github.io/homelab-diagram/)**，即最新正式版。無須安裝；一切都在你的瀏覽器中執行，拓撲圖也只儲存在那裡，絕不會儲存到伺服器上。需要 Chrome 或 Edge 137、Firefox 131、Safari 18.4（iOS 和 iPadOS 18.4）或更新版本；較舊的瀏覽器會顯示缺少哪些功能，而不會開啟編輯器。

**下一版預覽：** [goblinmine.github.io/homelab-diagram/next](https://goblinmine.github.io/homelab-diagram/next/) 會在每次變更後從 `main` 建置，讓你搶先體驗即將推出的內容。預覽版可能會出問題。它的拓撲圖與正式版分開儲存，首次啟動時可以開啟你現有拓撲圖的副本。

**在你自己的網頁伺服器上：** 每個[正式版](https://github.com/Goblinmine/homelab-diagram/releases)都提供靜態網站形式的編輯器 `homelab-diagram-vX.Y.Z-web.zip`。任何網頁伺服器都能託管它；其中的 `README.txt` 說明了如何部署在子路徑下。

**使用 Docker：** 適用於 NAS、樹莓派或任何 Docker 主機，請見下文的[使用 Docker 自行託管](#使用-docker-自行託管)。

**在你的電腦上：** 從[最新正式版](https://github.com/Goblinmine/homelab-diagram/releases/latest)下載適合你系統的 zip，解壓縮後執行其中的啟動指令碼。無須安裝，也不需要 .NET。

| 系統 | Zip | 啟動方式 |
|---|---|---|
| Windows | `homelab-diagram-vX.Y.Z-win-x64.zip` | 按兩下 `start.bat` |
| macOS，Apple 晶片（M1 及更新） | `…-osx-arm64.zip` | 按兩下 `start.command` |
| macOS，Intel | `…-osx-x64.zip` | 按兩下 `start.command` |
| Linux | `…-linux-x64.zip`，或 `…-linux-arm64.zip`（64 位元 Raspberry Pi OS、ARM） | 在終端機中執行 `./start.sh` |

一個小型本機伺服器會在 `http://127.0.0.1:4780` 啟動，並在瀏覽器中開啟編輯器。點選**載入範例實驗室**可以查看完整拓撲圖的構成方式，點選**從你的裝置清單開始**可以輸入你自己的實驗室，也可以從空白拓撲圖開始。關閉分頁後，伺服器會在大約 10 秒後自動停止。

這個應用程式沒有憑證簽章，因此 Windows 和 macOS 會在首次啟動時詢問一次。**Windows**（「Windows 已保護您的電腦」）：**其他資訊** → **仍要執行**。**macOS** 首次會拒絕執行 `start.command`：在 macOS 15 及更新版本上按一下**完成**，然後前往**系統設定 → 隱私權與安全性 → 強制打開**；在較舊版本上以右鍵點選 `start.command` → **打開**。詳情請見 zip 中的 `README.txt`。

**從原始碼執行，** 需要 [.NET 11 SDK](https://dotnet.microsoft.com/download)：

```bash
git clone https://github.com/Goblinmine/homelab-diagram.git
cd homelab-diagram
dotnet run --project src/HomelabDiagram.Server
```

**選項**（寫在啟動指令碼之後，使用 `dotnet run` 時寫在 `--` 之後）：`--port 5000` 使用固定連接埠，`--no-browser` 不開啟瀏覽器。`--hosted --port 8080` 將其作為區域網路伺服器執行：它會監聽所有位址，分頁關閉後仍繼續執行，其他裝置透過 `http://<server>:8080` 開啟。透過一般 `http://` 存取時，瀏覽器不允許編輯器讀取剪貼簿或顯示儲存對話方塊；放在具備 HTTPS 的反向代理之後則可以（請見[使用 Docker 自行託管](#使用-docker-自行託管)）。

編輯器的操作方法（新增裝置、連接連接埠、鍵盤快速鍵）請見 **[使用編輯器](https://github.com/Goblinmine/homelab-diagram/wiki)** （英文）。在應用程式中按 <kbd>?</kbd> 可查看快速鍵一覽。

### 使用 Docker 自行託管

v0.3.0 之後的正式版也提供適用於 `linux/amd64` 和 `linux/arm64`（執行 64 位元系統的樹莓派）的 Docker 映像檔：`ghcr.io/goblinmine/homelab-diagram`。它在連接埠 8080 上提供編輯器：

```bash
docker run -d --name homelab-diagram -p 8080:8080 --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

然後開啟 `http://<your-server>:8080`。使用 Docker Compose 時，寫入 `compose.yaml`（或你現有的 stack）：

```yaml
services:
  homelab-diagram:
    image: ghcr.io/goblinmine/homelab-diagram:latest
    ports:
      - "8080:8080"   # another port on the host: "9000:8080"
    restart: unless-stopped
```

**更新：** 執行 `docker compose pull && docker compose up -d`，或執行 `docker pull ghcr.io/goblinmine/homelab-diagram:latest` 後重新建立容器。除了 `latest`，你也可以固定某個版本（`X.Y.Z`），或跟隨某個次要版本的修正（`X.Y`）。

**拓撲圖儲存在各自的瀏覽器中。** 伺服器只負責提供編輯器：它不儲存任何內容，沒有帳號，也不需要磁碟區。每位訪客的拓撲圖都自動儲存在自己的瀏覽器中，以及他們儲存的 `.homelab.json` 檔案中，因此請備份這些檔案，而不是容器。每個位址都有各自的自動儲存：從 `http://nas:8080` 切換到 `https://diagram.example.com` 之前，請先將拓撲圖儲存為檔案，再到新位址開啟。容器以非 root 使用者執行，也支援 `--read-only`。

**HTTPS 和反向代理：** 像其他網頁應用程式一樣，將它放在 Caddy、Traefik、nginx 或 Nginx Proxy Manager 之後，並指向連接埠 8080；部署在（子）網域根路徑（`https://diagram.example.com/`）時，容器無須任何設定。部署在子路徑（`https://example.com/diagram/`）時，請設定 `HOMELAB_BASE_PATH=/diagram`；無論代理保留或移除前綴都能正常運作。其他裝置也可以透過一般 `http://` 存取，但有兩項功能瀏覽器只允許在 HTTPS 下使用（或在伺服器本機以 `localhost` 存取）：**從剪貼簿開啟專案**無法讀取剪貼簿（請將 JSON 儲存為檔案再開啟），Chrome 和 Edge 會直接下載儲存的檔案，而不詢問儲存位置。

### 連接 AI 助理（MCP）

Claude Code 之類的 AI 助理可以透過 MCP（Model Context Protocol）處理編輯器分頁中開啟的拓撲圖。它會詢問你實驗室的情況，並在你眼前新增網路、裝置、虛擬機器、纜線和 Wi-Fi 連結；你可以同時把卡片拖到合適的位置。它還能讀取拓撲圖、尋找卡片、列出其中的問題，並查看拓撲圖的圖片。

這需要編輯器自帶的伺服器：下載版、Docker 或 `dotnet run`。線上版沒有伺服器，因此不支援 MCP。

**Claude Code：** 啟動編輯器，然後執行一次：

```bash
claude mcp add --transport http homelab-diagram http://127.0.0.1:4780/mcp
```

加上 `--scope user` 可在所有資料夾中使用，而不僅限於執行指令的資料夾。然後啟動 Claude Code，說「幫我製作 homelab 的拓撲圖」。編輯器狀態列中的**連線助理**會顯示包含你的編輯器位址的指令和**複製**按鈕。如果連接埠 4780 已被占用，伺服器會使用其他連接埠，並在啟動時輸出其 MCP 位址；如果希望位址保持不變，請使用固定連接埠啟動（`--port 4790`）。

**Claude Desktop** 以及其他以啟動程式而非 HTTP 連線的用戶端：伺服器為它們提供了橋接模式。在 `claude_desktop_config.json` 中：

```json
{
  "mcpServers": {
    "homelab-diagram": {
      "command": "/full/path/to/homelab-diagram/HomelabDiagram.Server",
      "args": ["--mcp-stdio", "--url", "http://127.0.0.1:4780/mcp"]
    }
  }
}
```

其中的指令是你解壓縮的資料夾中的伺服器程式（在 Windows 上是 `HomelabDiagram.Server.exe`，資料夾之間以 `\\` 分隔）；**連線助理**會顯示帶有實際路徑的設定供你複製。在 Claude Desktop 中，透過 **Settings → Developer → Edit Config** 開啟該檔案（macOS `~/Library/Application Support/Claude/`，Windows `%APPDATA%\Claude\`，Linux `~/.config/Claude/`）；保留其中已有的伺服器，然後完全結束 Claude Desktop 並重新啟動。橋接只負責轉送呼叫：請照常啟動編輯器，並保持其分頁開啟。

**一切由你掌控。** 助理首次使用拓撲圖時，分頁會詢問**允許 AI 助理嗎？** 點選**允許**後，狀態列會顯示**助理已連線**和**斷開連線**；重新載入或關閉分頁也會結束連線。助理的每次變更都是一個復原步驟（「助理：新增裝置 nas」），可以用狀態列中的**復原**或 <kbd>Ctrl</kbd>+<kbd>Z</kbd> 復原。如果沒有開啟編輯器分頁，助理會收到提示，請你開啟編輯器；MCP 不會讓本機伺服器保持執行，關閉分頁後它仍會停止。更多內容請見[使用編輯器](https://github.com/Goblinmine/homelab-diagram/wiki/AI-assistant)（英文）。

**在託管伺服器或 Docker 上，** MCP 預設關閉，除非你在 `HOMELAB_MCP_TOKEN` 中設定至少 16 個字元的權杖（可用 `openssl rand -hex 24` 產生）：

```bash
docker run -d --name homelab-diagram -p 8080:8080 -e HOMELAB_MCP_TOKEN=paste-your-token-here --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

使用 Compose 時，將 `HOMELAB_MCP_TOKEN: "<your token>"` 寫在 `environment:` 下。記錄隨後會顯示 `MCP at /mcp with the token`。用戶端以標頭傳送權杖：`claude mcp add --transport http homelab-diagram https://diagram.example.com/mcp --header "Authorization: Bearer <your token>"`；對於 Claude Desktop，`--url` 是伺服器的位址，並將 `"env": { "HOMELAB_MCP_TOKEN": "<your token>" }` 寫在 `args` 旁邊。每個瀏覽器需要先在**連線助理**中輸入一次權杖，其分頁才會接受呼叫。所有人使用的是同一個權杖，因此這適合你獨自使用的伺服器，或與你信任的人共用的伺服器。在反向代理之後，分頁透過 WebSocket 與伺服器通訊：Caddy 和 Traefik 會直接轉送，在 Nginx Proxy Manager 中請開啟 **Websockets Support**。

### 透過指令碼匯出

伺服器不需要瀏覽器就能將專案檔案轉換為圖片。**此功能預設關閉，** 因為使用時拓撲圖會傳送到伺服器。若要開啟，請在啟動伺服器時設定 `HOMELAB_EXPORT_API=true`（Docker：`-e HOMELAB_EXPORT_API=true`，或寫在 Compose 的 `environment:` 下）。然後執行：

```bash
curl --fail-with-body --data-binary @lab.homelab.json "http://nas:8080/api/export" -o lab.png
```

| 選項 | |
|---|---|
| `format` | `png`（預設）或 `svg` |
| `scale` | 僅限 PNG：`0.1` 到 `8`，預設 `1.6` |
| `redacted` | `true`（預設）像編輯器匯出時一樣遮蔽隱私資訊；`false` 則顯示它們 |

例如 `/api/export?format=svg&redacted=false`。伺服器在記憶體中繪製圖片，不儲存任何內容，並會下載檔案中引用但未包含的圖示。被省略的內容會列在回應的 `X-Export-Warning` 標頭中。舊的 `inventory.yaml` 也可以使用。一個檔案最多可包含 3000 個卡片和項目以及 3000 條連結，繪製時間超過 30 秒的圖片會被中止。

此功能沒有登入驗證：任何能存取伺服器的人都可以使用，因此請只在你自己的網路中開啟。透過一般 `http://` 傳輸時，檔案不會加密。

## 資料留在你手中

- 編輯器在你的瀏覽器中執行，線上版也是如此。拓撲圖自動儲存在瀏覽器以及你儲存的 `.homelab.json` 檔案中，不會上傳到任何地方。
- 本機版的伺服器只在 `127.0.0.1` 上提供應用程式（除非使用 `--hosted` 啟動），並在你關閉分頁後停止。Docker 映像檔向你的網路提供應用程式並持續執行；它同樣不儲存任何內容，拓撲圖儲存在每位訪客的瀏覽器中。
- 除非你開啟預設關閉的[匯出 API](#透過指令碼匯出)，否則不會有任何拓撲圖傳送到伺服器。開啟後，伺服器會收到你的指令碼傳送的檔案，但不會儲存它們。
- 唯一的外部請求是服務圖示：在你選擇圖示時從 [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) CDN 取得，之後儲存在你的專案檔案中。
- 匯出時可以隱藏你的網域和 Wi-Fi 名稱（預設開啟）。
- 透過 MCP 連線的 AI 助理在你於編輯器分頁中點選**允許**之前看不到任何內容。之後，它讀取的內容（拓撲圖原樣，包含真實名稱和位址）會傳送給該助理的供應商，就像你在其聊天中輸入的內容一樣。編輯器本身不會將其傳送到任何地方：助理的程式與你的伺服器通訊，伺服器再將每次呼叫轉送到你的分頁。拓撲圖仍像之前一樣儲存在你的瀏覽器和檔案中。

## 發展藍圖

計畫中的功能和已知問題請見 [issues](https://github.com/Goblinmine/homelab-diagram/issues)。

想法和意見請先在 [Discussions](https://github.com/Goblinmine/homelab-diagram/discussions) 中提出；達成共識後，想法會成為 issue。專案的標誌和名稱在 [#10](https://github.com/Goblinmine/homelab-diagram/discussions/10) 中討論。發現 bug？請建立 issue，並附上重現步驟。

最初的 Python 指令碼（`build.py` + `inventory.yaml`）仍保留在 [`legacy`](https://github.com/Goblinmine/homelab-diagram/tree/legacy) 分支上。

<details>
<summary><b>開發</b></summary>
<br>

```bash
dotnet test                                        # all tests
dotnet run --project src/HomelabDiagram.Server -- --port 4799 --no-browser
scripts/publish.sh linux-x64                       # → dist/homelab-diagram-v<version>-linux-x64.zip
docker buildx build -t homelab-diagram .           # the Docker image (BuildKit), then: docker run -p 8080:8080 homelab-diagram
```

程式碼結構、變更規則以及如何新增翻譯：[CONTRIBUTING.md](CONTRIBUTING.md)（英文）。

</details>

部分翻譯由 AI 產生；[歡迎指正](CONTRIBUTING.md#translations)。

## 背景

這個專案最初是我為自己的 homelab 繪製網路拓撲圖的指令碼，我曾把那張圖發布在 r/homelab 上。它是在 Claude Code 中與 Claude 一起完成的。貼文引起許多關注後，指令碼變成了這個編輯器，讓其他人的實驗室不用改程式碼也能使用。

## 授權

程式碼和內建圖示採用 MIT 授權，請見 [LICENSE](LICENSE)。

- 服務圖示來自 [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons)，視需要下載。各標誌屬於其所屬專案。
- 內附的 [Fira Sans 和 Fira Code](https://github.com/mozilla/Fira) 字型採用 SIL Open Font License（授權條款位於 `src/HomelabDiagram.App/wwwroot/fonts/`）。
- 匯出 API 使用 [SkiaSharp 和 HarfBuzzSharp](https://github.com/mono/SkiaSharp) 以及 [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia)（MIT）繪製 PNG。
