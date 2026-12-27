[English](README.md) | [Tiếng Việt](README.vi.md) | **简体中文** | [繁體中文](README.zh-Hant.md) | [العربية](README.ar.md)

<div align="center">

# homelab-diagram

**为你的 homelab 绘制网络拓扑图，它懂得什么是交换机端口、VLAN 和 Proxmox 容器。**

描述你的实验室（或者让 AI 来做），再通过拖放微调拓扑图。在浏览器中运行，数据始终留在你手中。

<p>
  <img alt="状态：早期预览" src="https://img.shields.io/badge/status-early%20preview-E8A33D?style=flat-square&labelColor=0f172a">
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-3b82f6?style=flat-square&logo=dotnet&labelColor=0f172a">
  <img alt="Windows、Linux、macOS" src="https://img.shields.io/badge/runs%20on-Windows%20%C2%B7%20Linux%20%C2%B7%20macOS-3b82f6?style=flat-square&labelColor=0f172a">
  <a href="LICENSE"><img alt="MIT 许可证" src="https://img.shields.io/badge/license-MIT-3b82f6?style=flat-square&labelColor=0f172a"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/discussions"><img alt="Discussions" src="https://img.shields.io/github/discussions/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
</p>

**[在线试用](https://goblinmine.github.io/homelab-diagram/)** · [下一版本预览](https://goblinmine.github.io/homelab-diagram/next/) · [快速开始](#快速开始) · [三种绘图方式](#三种绘图方式) · [你的数据](#数据留在你手中) · [路线图](#路线图) · [使用编辑器](https://github.com/Goblinmine/homelab-diagram/wiki)（英文） · [参与贡献](CONTRIBUTING.md)（英文）

<br>

<img src="docs/example.png" alt="用编辑器制作的 homelab 拓扑图：互联网、运营商路由器、防火墙、带 VLAN 端口的交换机、各种设备，以及一台 Proxmox 服务器及其虚拟机和容器" width="100%">

</div>

<br>

<h3 align="center">三种绘图方式</h3>

<table>
  <tr>
    <td align="center" width="33%">
      <b>手动绘制</b><br>
      <sub>从组件面板拖出交换机、路由器、服务器和虚拟机，连接端口，设置网络和 VLAN。线缆会自动布线。</sub>
    </td>
    <td align="center" width="33%">
      <b>借助 AI</b><br>
      <sub>AI 会询问你实验室的情况并写好项目文件（<a href="CLAUDE.md"><code>CLAUDE.md</code></a> 会告诉它怎么做）。打开文件，编辑器会排列好一切。也可以<a href="#连接-ai-助手mcp">通过 MCP 连接它</a>，看着它在你的标签页中绘制拓扑图。</sub>
    </td>
    <td align="center" width="33%">
      <b>利用现有资料</b><br>
      <sub><b>打开</b>可读取原始脚本的旧 <code>inventory.yaml</code>；<b>导入设备列表</b>可读取来自扫描结果、DHCP 租约或电子表格的 CSV 或 JSON。</sub>
    </td>
  </tr>
</table>

<h3 align="center">专为网络而生，不只是方框和箭头</h3>

<p align="center">
  交换机有真实的端口行，并显示每个端口所属的网络。线宽表示链路速度，中继链路与接入链路外观不同，<br>
  卡片采用其网络的颜色。任何设备都可以容纳硬件、虚拟机、容器、应用、存储池，以及 DMZ 之类的分区。
</p>

<p align="center">
  从“网络”分组中添加<b>配线架</b>，每个插孔可连接两条线缆。从上半部分拖动可连接交换机侧（S），
  从下半部分拖动可连接设备侧（D），也可以将两侧分成两行显示。<br>
  在<b>插孔颜色</b>中，可以选择 VLAN、整个插孔使用自定义颜色，或正面自定义、背面按 VLAN。
  自定义颜色在 S 端口上设置。线缆颜色保持不变。
</p>

<p align="center">
  <img src="docs/editor.png" alt="编辑器：左侧是组件面板，中间是拓扑图，右侧是交换机的端口表" width="100%">
</p>

<h3 align="center">记录整个实验室，而不只是机柜</h3>

<p align="center">
  Wi-Fi 客户端、WireGuard 隧道、Tailscale 网络、UPS 供电、电力线适配器、LACP 聚合、端口转发和备份任务都有各自的线条样式。<br>
  集群会列出其节点；房间、机柜和站点容纳画在其中的内容。每张卡片都可以保存备注、链接、标签、序列号和保修日期。<br>
  <b>设备清单</b>视图列出每台设备和每个应用及其 IP、网络和位置，可按你的喜好分组，并为每一项提供详情窗格；在那里输入你的设备，拓扑图会自动排列并连线。它可以批量编辑，导出 CSV 或 Markdown，并指出重复的 IP 和失效的链路。
</p>

<h3 align="center">需要时有结构，想要时有自由</h3>

<p align="center">
  卡片可以拖到任何位置。虚拟机和容器在设备内自动分列排布，所以添加第 40 个容器时不必重新整理其余 39 个。<br>
  双击重命名，右键打开操作菜单，支持复制和粘贴，一切都可撤销。备注、区域和自定义值可以补足内置功能没有涵盖的内容。
</p>

<p align="center">
  <img src="docs/img/editing.png" alt="卡片的右键菜单，包含重命名、创建副本、复制、粘贴和删除" width="520">
</p>

<h3 align="center">放心分享</h3>

<p align="center">
  导出 PNG 或 SVG 时会替换你的真实域名和 Wi-Fi 名称，可直接用于 Reddit、Wiki 或你的文档。
</p>

<p align="center">
  <img src="docs/img/export.png" alt="导出对话框，包含格式、分辨率和隐去隐私细节的选项" width="400">
</p>

<br>

## 快速开始

**在浏览器中：** 打开 **[goblinmine.github.io/homelab-diagram](https://goblinmine.github.io/homelab-diagram/)**，即最新发行版。无需安装；一切都在你的浏览器中运行，拓扑图也只保存在那里，绝不会保存到服务器上。需要 Chrome 或 Edge 137、Firefox 131、Safari 18.4（iOS 和 iPadOS 18.4）或更高版本；较旧的浏览器会显示缺少哪些功能，而不会打开编辑器。

**下一版本预览：** [goblinmine.github.io/homelab-diagram/next](https://goblinmine.github.io/homelab-diagram/next/) 在每次更改后从 `main` 构建，让你提前体验即将推出的内容。预览版可能会出问题。它的拓扑图与发行版分开保存，首次启动时可以打开你现有拓扑图的副本。

**在你自己的 Web 服务器上：** 每个[发行版](https://github.com/Goblinmine/homelab-diagram/releases)都提供静态站点形式的编辑器 `homelab-diagram-vX.Y.Z-web.zip`。任何 Web 服务器都可以托管它；其中的 `README.txt` 说明了如何部署在子路径下。

**使用 Docker：** 适用于 NAS、树莓派或任何 Docker 主机，参见下文的[使用 Docker 自托管](#使用-docker-自托管)。

**在你的电脑上：** 从[最新发行版](https://github.com/Goblinmine/homelab-diagram/releases/latest)下载适合你系统的 zip，解压后运行其中的启动脚本。无需安装，也不需要 .NET。

| 系统 | Zip | 启动方式 |
|---|---|---|
| Windows | `homelab-diagram-vX.Y.Z-win-x64.zip` | 双击 `start.bat` |
| macOS，Apple 芯片（M1 及更新） | `…-osx-arm64.zip` | 双击 `start.command` |
| macOS，Intel | `…-osx-x64.zip` | 双击 `start.command` |
| Linux | `…-linux-x64.zip`，或 `…-linux-arm64.zip`（64 位 Raspberry Pi OS、ARM） | 在终端中运行 `./start.sh` |

一个小型本地服务器会在 `http://127.0.0.1:4780` 启动，并在浏览器中打开编辑器。点击**加载示例实验室**可以查看完整拓扑图是如何构成的，点击**从你的设备列表开始**可以输入你自己的实验室，也可以从空白拓扑图开始。关闭标签页后，服务器会在大约 10 秒后自动停止。

该应用没有证书签名，因此 Windows 和 macOS 会在首次启动时询问一次。**Windows**（“Windows 已保护你的电脑”）：**更多信息** → **仍要运行**。**macOS** 首次会拒绝运行 `start.command`：在 macOS 15 及更高版本上点击**完成**，然后前往**系统设置 → 隐私与安全性 → 仍要打开**；在较旧版本上右键点击 `start.command` → **打开**。详情见 zip 中的 `README.txt`。

**从源代码运行，** 需要 [.NET 11 SDK](https://dotnet.microsoft.com/download)：

```bash
git clone https://github.com/Goblinmine/homelab-diagram.git
cd homelab-diagram
dotnet run --project src/HomelabDiagram.Server
```

**选项**（写在启动脚本之后，使用 `dotnet run` 时写在 `--` 之后）：`--port 5000` 使用固定端口，`--no-browser` 不打开浏览器。`--hosted --port 8080` 将其作为局域网服务器运行：它监听所有地址，标签页关闭后仍继续运行，其他设备通过 `http://<server>:8080` 打开。通过普通 `http://` 访问时，浏览器不允许编辑器读取剪贴板或显示保存对话框；放在带 HTTPS 的反向代理之后则可以（参见[使用 Docker 自托管](#使用-docker-自托管)）。

编辑器的操作方法（添加设备、连接端口、键盘快捷键）见 **[使用编辑器](https://github.com/Goblinmine/homelab-diagram/wiki)** （英文）。在应用中按 <kbd>?</kbd> 可查看快捷键一览。

### 使用 Docker 自托管

v0.3.0 之后的发行版还提供适用于 `linux/amd64` 和 `linux/arm64`（运行 64 位系统的树莓派）的 Docker 镜像：`ghcr.io/goblinmine/homelab-diagram`。它在端口 8080 上提供编辑器：

```bash
docker run -d --name homelab-diagram -p 8080:8080 --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

然后打开 `http://<your-server>:8080`。使用 Docker Compose 时，写入 `compose.yaml`（或你现有的 stack）：

```yaml
services:
  homelab-diagram:
    image: ghcr.io/goblinmine/homelab-diagram:latest
    ports:
      - "8080:8080"   # another port on the host: "9000:8080"
    restart: unless-stopped
```

**更新：** 运行 `docker compose pull && docker compose up -d`，或运行 `docker pull ghcr.io/goblinmine/homelab-diagram:latest` 后重新创建容器。除 `latest` 外，你也可以固定某个版本（`X.Y.Z`），或跟随某个次要版本的修复（`X.Y`）。

**拓扑图保存在各自的浏览器中。** 服务器只负责提供编辑器：它不存储任何内容，没有账户，也不需要卷。每位访问者的拓扑图都自动保存在自己的浏览器中，以及他们保存的 `.homelab.json` 文件中，因此请备份这些文件，而不是容器。每个地址都有各自的自动保存：从 `http://nas:8080` 切换到 `https://diagram.example.com` 之前，请先将拓扑图保存为文件，再到新地址打开。容器以非 root 用户运行，也支持 `--read-only`。

**HTTPS 和反向代理：** 像其他 Web 应用一样，将它放在 Caddy、Traefik、nginx 或 Nginx Proxy Manager 之后，并指向端口 8080；部署在（子）域名根路径（`https://diagram.example.com/`）时，容器无需任何配置。部署在子路径（`https://example.com/diagram/`）时，请设置 `HOMELAB_BASE_PATH=/diagram`；无论代理保留还是去掉前缀都能正常工作。其他设备也可以通过普通 `http://` 访问，但有两项功能浏览器只允许在 HTTPS 下使用（或在服务器本机以 `localhost` 访问）：**从剪贴板打开项目**无法读取剪贴板（请将 JSON 保存为文件再打开），Chrome 和 Edge 会直接下载保存的文件，而不询问保存位置。

### 连接 AI 助手（MCP）

Claude Code 之类的 AI 助手可以通过 MCP（Model Context Protocol）处理编辑器标签页中打开的拓扑图。它会询问你实验室的情况，并在你眼前添加网络、设备、虚拟机、线缆和 Wi-Fi 链路；你可以同时把卡片拖到合适的位置。它还可以读取拓扑图、查找卡片、列出其中的问题，并查看拓扑图的图片。

这需要编辑器自带的服务器：下载版、Docker 或 `dotnet run`。在线版没有服务器，因此不支持 MCP。

**Claude Code：** 启动编辑器，然后运行一次：

```bash
claude mcp add --transport http homelab-diagram http://127.0.0.1:4780/mcp
```

加上 `--scope user` 可在所有文件夹中使用，而不仅限于运行命令的文件夹。然后启动 Claude Code，说“帮我制作 homelab 的拓扑图”。编辑器状态栏中的**连接助手**会显示包含你的编辑器地址的命令和**复制**按钮。如果端口 4780 已被占用，服务器会使用其他端口，并在启动时输出其 MCP 地址；如果希望地址保持不变，请使用固定端口启动（`--port 4790`）。

**Claude Desktop** 以及其他通过启动程序而非 HTTP 连接的客户端：服务器为它们提供了桥接模式。在 `claude_desktop_config.json` 中：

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

其中的命令是你解压的文件夹中的服务器程序（在 Windows 上是 `HomelabDiagram.Server.exe`，文件夹之间用 `\\` 分隔）；**连接助手**会显示带有实际路径的配置供你复制。在 Claude Desktop 中，通过 **Settings → Developer → Edit Config** 打开该文件（macOS `~/Library/Application Support/Claude/`，Windows `%APPDATA%\Claude\`，Linux `~/.config/Claude/`）；保留其中已有的服务器，然后完全退出 Claude Desktop 并重新启动。桥接只负责转发调用：请照常启动编辑器，并保持其标签页打开。

**一切由你掌控。** 助手首次使用拓扑图时，标签页会询问**允许 AI 助手吗？** 点击**允许**后，状态栏会显示**助手已连接**和**断开连接**；重新加载或关闭标签页也会结束连接。助手的每次更改都是一个撤销步骤（“助手：添加设备 nas”），可以用状态栏中的**撤销**或 <kbd>Ctrl</kbd>+<kbd>Z</kbd> 撤销。如果没有打开编辑器标签页，助手会收到提示，请你打开编辑器；MCP 不会让本地服务器保持运行，关闭标签页后它仍会停止。更多内容见[使用编辑器](https://github.com/Goblinmine/homelab-diagram/wiki/AI-assistant)（英文）。

**在托管服务器或 Docker 上，** MCP 默认关闭，除非你在 `HOMELAB_MCP_TOKEN` 中设置至少 16 个字符的令牌（可用 `openssl rand -hex 24` 生成）：

```bash
docker run -d --name homelab-diagram -p 8080:8080 -e HOMELAB_MCP_TOKEN=paste-your-token-here --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

使用 Compose 时，将 `HOMELAB_MCP_TOKEN: "<your token>"` 写在 `environment:` 下。日志随后会显示 `MCP at /mcp with the token`。客户端以请求头发送令牌：`claude mcp add --transport http homelab-diagram https://diagram.example.com/mcp --header "Authorization: Bearer <your token>"`；对于 Claude Desktop，`--url` 是服务器的地址，并将 `"env": { "HOMELAB_MCP_TOKEN": "<your token>" }` 写在 `args` 旁边。每个浏览器需要先在**连接助手**中输入一次令牌，其标签页才会接受调用。所有人使用的是同一个令牌，因此这适合你独自使用的服务器，或与你信任的人共用的服务器。在反向代理之后，标签页通过 WebSocket 与服务器通信：Caddy 和 Traefik 会直接转发，在 Nginx Proxy Manager 中请开启 **Websockets Support**。

### 通过脚本导出

服务器无需浏览器即可将项目文件转换为图片。**此功能默认关闭，** 因为使用时拓扑图会发送到服务器。要开启它，请在启动服务器时设置 `HOMELAB_EXPORT_API=true`（Docker：`-e HOMELAB_EXPORT_API=true`，或写在 Compose 的 `environment:` 下）。然后运行：

```bash
curl --fail-with-body --data-binary @lab.homelab.json "http://nas:8080/api/export" -o lab.png
```

| 选项 | |
|---|---|
| `format` | `png`（默认）或 `svg` |
| `scale` | 仅限 PNG：`0.1` 到 `8`，默认 `1.6` |
| `redacted` | `true`（默认）像编辑器导出时一样隐去隐私细节；`false` 则显示它们 |

例如 `/api/export?format=svg&redacted=false`。服务器在内存中绘制图片，不存储任何内容，并会下载文件中引用但未包含的图标。被省略的内容会列在响应的 `X-Export-Warning` 头中。旧的 `inventory.yaml` 也可以使用。一个文件最多可包含 3000 个卡片和条目以及 3000 条链路，绘制时间超过 30 秒的图片会被中止。

此功能没有登录验证：任何能访问服务器的人都可以使用，因此请只在你自己的网络中开启。通过普通 `http://` 传输时，文件不会加密。

## 数据留在你手中

- 编辑器在你的浏览器中运行，在线版也是如此。拓扑图自动保存在浏览器以及你保存的 `.homelab.json` 文件中，不会上传到任何地方。
- 本地版的服务器只在 `127.0.0.1` 上提供应用（除非使用 `--hosted` 启动），并在你关闭标签页后停止。Docker 镜像向你的网络提供应用并持续运行；它同样不存储任何内容，拓扑图保存在每位访问者的浏览器中。
- 除非你开启默认关闭的[导出 API](#通过脚本导出)，否则不会有任何拓扑图发送到服务器。开启后，服务器会收到你的脚本发送的文件，但不会存储它们。
- 唯一的外部请求是服务图标：在你选择图标时从 [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) CDN 获取，之后保存在你的项目文件中。
- 导出时可以隐藏你的域名和 Wi-Fi 名称（默认开启）。
- 通过 MCP 连接的 AI 助手在你于编辑器标签页中点击**允许**之前看不到任何内容。之后，它读取的内容（拓扑图原样，包含真实名称和地址）会发送给该助手的提供商，就像你在其聊天中输入的内容一样。编辑器本身不会将其发送到任何地方：助手的程序与你的服务器通信，服务器再将每次调用转发到你的标签页。拓扑图仍像之前一样保存在你的浏览器和文件中。

## 路线图

计划中的功能和已知问题见 [issues](https://github.com/Goblinmine/homelab-diagram/issues)。

想法和反馈请先在 [Discussions](https://github.com/Goblinmine/homelab-diagram/discussions) 中提出；达成共识后，想法会成为 issue。项目的徽标和名称在 [#10](https://github.com/Goblinmine/homelab-diagram/discussions/10) 中讨论。发现 bug？请创建 issue，并附上重现步骤。

最初的 Python 脚本（`build.py` + `inventory.yaml`）仍保留在 [`legacy`](https://github.com/Goblinmine/homelab-diagram/tree/legacy) 分支上。

<details>
<summary><b>开发</b></summary>
<br>

```bash
dotnet test                                        # all tests
dotnet run --project src/HomelabDiagram.Server -- --port 4799 --no-browser
scripts/publish.sh linux-x64                       # → dist/homelab-diagram-v<version>-linux-x64.zip
docker buildx build -t homelab-diagram .           # the Docker image (BuildKit), then: docker run -p 8080:8080 homelab-diagram
```

代码结构、更改规则以及如何添加翻译：[CONTRIBUTING.md](CONTRIBUTING.md)（英文）。

</details>

部分翻译由 AI 生成；[欢迎指正](CONTRIBUTING.md#translations)。

## 背景

这个项目最初是我为自己的 homelab 绘制网络拓扑图的脚本，我曾把那张图发布在 r/homelab 上。它是在 Claude Code 中与 Claude 一起完成的。帖子引起了很多关注后，脚本变成了这个编辑器，让其他人的实验室不用改代码也能使用。

## 许可证

代码和内置图标采用 MIT 许可证，参见 [LICENSE](LICENSE)。

- 服务图标来自 [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons)，按需下载。各徽标归其所属项目所有。
- 内附的 [Fira Sans 和 Fira Code](https://github.com/mozilla/Fira) 字体采用 SIL Open Font License（许可证位于 `src/HomelabDiagram.App/wwwroot/fonts/`）。
- 导出 API 使用 [SkiaSharp 和 HarfBuzzSharp](https://github.com/mono/SkiaSharp) 以及 [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia)（MIT）绘制 PNG。
