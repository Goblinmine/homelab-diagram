[English](README.md) | **Tiếng Việt** | [简体中文](README.zh.md) | [繁體中文](README.zh-Hant.md) | [العربية](README.ar.md)

<div align="center">

# homelab-diagram

**Sơ đồ mạng cho homelab của bạn — hiểu rõ cổng switch, VLAN và container Proxmox là gì.**

Mô tả lab của bạn (hoặc để AI làm thay), rồi tinh chỉnh sơ đồ bằng kéo thả. Chạy ngay trong trình duyệt của bạn, dữ liệu của bạn ở lại với bạn.

<p>
  <img alt="Trạng thái: xem trước sớm" src="https://img.shields.io/badge/status-early%20preview-E8A33D?style=flat-square&labelColor=0f172a">
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-3b82f6?style=flat-square&logo=dotnet&labelColor=0f172a">
  <img alt="Windows, Linux, macOS" src="https://img.shields.io/badge/runs%20on-Windows%20%C2%B7%20Linux%20%C2%B7%20macOS-3b82f6?style=flat-square&labelColor=0f172a">
  <a href="LICENSE"><img alt="Giấy phép MIT" src="https://img.shields.io/badge/license-MIT-3b82f6?style=flat-square&labelColor=0f172a"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/discussions"><img alt="Discussions" src="https://img.shields.io/github/discussions/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
</p>

**[Dùng thử trực tuyến](https://goblinmine.github.io/homelab-diagram/)** · [Bản xem trước của phiên bản tiếp theo](https://goblinmine.github.io/homelab-diagram/next/) · [Bắt đầu](#bắt-đầu) · [Ba cách để có sơ đồ của bạn](#ba-cách-để-có-sơ-đồ-của-bạn) · [Dữ liệu của bạn](#dữ-liệu-của-bạn-ở-lại-với-bạn) · [Lộ trình](#lộ-trình) · [Dùng trình soạn thảo](https://github.com/Goblinmine/homelab-diagram/wiki) · [Đóng góp](CONTRIBUTING.md)

<br>

<img src="docs/example.png" alt="Một sơ đồ homelab làm bằng trình soạn thảo: internet, router của ISP, tường lửa, switch với các cổng VLAN, các thiết bị, và một server Proxmox với các VM và container của nó" width="100%">

</div>

<br>

<h3 align="center">Ba cách để có sơ đồ của bạn</h3>

<table>
  <tr>
    <td align="center" width="33%">
      <b>Thủ công</b><br>
      <sub>Kéo switch, router, server và VM từ bảng mẫu, nối các cổng, đặt mạng và VLAN. Dây cáp tự định tuyến.</sub>
    </td>
    <td align="center" width="33%">
      <b>Với AI</b><br>
      <sub>Một AI phỏng vấn bạn về lab của bạn và viết file dự án (<a href="CLAUDE.md"><code>CLAUDE.md</code></a> hướng dẫn nó cách làm). Mở file và trình soạn thảo sắp xếp mọi thứ. Hoặc <a href="#kết-nối-trợ-lý-ai-mcp">kết nối nó qua MCP</a> và xem nó dựng sơ đồ ngay trong tab của bạn.</sub>
    </td>
    <td align="center" width="33%">
      <b>Từ những gì bạn đã có</b><br>
      <sub><b>Open</b> đọc một file <code>inventory.yaml</code> cũ từ script gốc; <b>Import device list</b> nhận một CSV hoặc JSON từ một lần quét, các DHCP lease hoặc một bảng tính.</sub>
    </td>
  </tr>
</table>

<h3 align="center">Sinh ra cho mạng, không chỉ là hộp và mũi tên</h3>

<p align="center">
  Switch có hàng cổng thật với mạng của từng cổng. Độ dày nét vẽ thể hiện tốc độ liên kết, trunk trông khác liên kết access,<br>
  và các thẻ mang màu của mạng của chúng. Mọi thiết bị đều chứa được phần cứng, VM, container, app, pool lưu trữ và các vùng như DMZ.
</p>

<p align="center">
  Thêm một <b>Patch panel</b> từ nhóm Mạng để nối hai cáp cho mỗi giắc cắm. Kéo từ nửa trên cho phía switch (S)
  và nửa dưới cho phía thiết bị (D), hoặc hiển thị hai phía thành hai hàng riêng.<br>
  Trong <b>Màu giắc cắm</b>, chọn VLAN, một màu tùy chỉnh cho toàn bộ giắc cắm, hoặc mặt trước tùy chỉnh và mặt sau theo VLAN.
  Đặt màu tùy chỉnh trên các cổng S. Màu cáp giữ nguyên.
</p>

<p align="center">
  <img src="docs/editor.png" alt="Trình soạn thảo: bảng mẫu ở bên trái, sơ đồ ở giữa, bảng cổng của một switch ở bên phải" width="100%">
</p>

<h3 align="center">Ghi chép toàn bộ lab, không chỉ tủ rack</h3>

<p align="center">
  Các máy khách Wi-Fi, tunnel WireGuard, mạng Tailscale, nguồn UPS, bộ chuyển đổi powerline, bond LACP, port forward và các job backup đều có kiểu đường riêng của chúng.<br>
  Cluster liệt kê các node của chúng; phòng, tủ rack và site chứa những gì được vẽ bên trong chúng. Mọi thẻ đều giữ ghi chú, liên kết, tag, số serial và ngày hết bảo hành.<br>
  Chế độ xem <b>Inventory</b> liệt kê mọi thiết bị và app kèm IP, mạng và vị trí của chúng, nhóm theo cách bạn muốn, với một khung chi tiết cho từng mục; nhập thiết bị của bạn ở đó và sơ đồ sẽ tự sắp xếp và nối cáp cho chúng. Nó sửa nhiều mục cùng lúc, xuất CSV hoặc Markdown, và chỉ ra các IP trùng lặp cùng các liên kết hỏng.
</p>

<h3 align="center">Có cấu trúc ở nơi cần thiết, tự do ở nơi bạn muốn</h3>

<p align="center">
  Thẻ đi đến bất cứ đâu bạn kéo thả. VM và container chảy thành các cột bên trong thiết bị của chúng, nên container thứ 40 không có nghĩa là phải dọn dẹp 39 cái còn lại.<br>
  Nhấp đúp để đổi tên, nhấp chuột phải để thao tác, sao chép và dán, hoàn tác mọi thứ. Ghi chú, khu vực và các giá trị tuỳ chỉnh bao quát những gì các phần có sẵn không có.
</p>

<p align="center">
  <img src="docs/img/editing.png" alt="Menu chuột phải trên một thẻ với đổi tên, nhân bản, sao chép, dán và xoá" width="520">
</p>

<h3 align="center">An toàn để chia sẻ</h3>

<p align="center">
  Xuất một PNG hoặc SVG với domain thật và tên Wi-Fi của bạn đã được thay thế, sẵn sàng cho Reddit, một wiki hoặc tài liệu của bạn.
</p>

<p align="center">
  <img src="docs/img/export.png" alt="Hộp thoại xuất với định dạng, độ phân giải và tuỳ chọn ẩn thông tin riêng tư" width="400">
</p>

<br>

## Bắt đầu

**Trong trình duyệt:** mở **[goblinmine.github.io/homelab-diagram](https://goblinmine.github.io/homelab-diagram/)**, bản phát hành mới nhất. Không cần cài đặt; mọi thứ chạy trong trình duyệt của bạn và sơ đồ của bạn chỉ được lưu ở đó, không bao giờ lưu trên server. Cần Chrome hoặc Edge 137, Firefox 131 hoặc Safari 18.4 (iOS và iPadOS 18.4) trở lên; trình duyệt cũ hơn sẽ hiển thị những gì còn thiếu thay vì mở trình soạn thảo.

**Bản xem trước của phiên bản tiếp theo:** [goblinmine.github.io/homelab-diagram/next](https://goblinmine.github.io/homelab-diagram/next/) được build từ `main` sau mỗi thay đổi, để bạn dùng thử những gì sắp ra. Ở đó có thể có lỗi. Nó giữ các sơ đồ tách biệt với bản phát hành và có thể mở một bản sao sơ đồ của bạn trong lần chạy đầu tiên.

**Trên web server của riêng bạn:** mỗi [bản phát hành](https://github.com/Goblinmine/homelab-diagram/releases) đều có trình soạn thảo dạng một site tĩnh, `homelab-diagram-vX.Y.Z-web.zip`. Bất kỳ web server nào cũng host được; file `README.txt` bên trong hướng dẫn cách phục vụ nó dưới một đường dẫn con.

**Với Docker:** trên một NAS, một Pi hoặc bất kỳ Docker host nào, xem [Tự host bằng Docker](#tự-host-bằng-docker) bên dưới.

**Trên máy tính của bạn:** tải file zip cho hệ thống của bạn từ [bản phát hành mới nhất](https://github.com/Goblinmine/homelab-diagram/releases/latest), giải nén và chạy script trong đó. Không cần cài đặt, không cần .NET.

| Hệ thống | File zip | Khởi động |
|---|---|---|
| Windows | `homelab-diagram-vX.Y.Z-win-x64.zip` | nhấp đúp `start.bat` |
| macOS, Apple silicon (M1 trở đi) | `…-osx-arm64.zip` | nhấp đúp `start.command` |
| macOS, Intel | `…-osx-x64.zip` | nhấp đúp `start.command` |
| Linux | `…-linux-x64.zip`, hoặc `…-linux-arm64.zip` (Raspberry Pi OS 64-bit, ARM) | `./start.sh` trong một terminal |

Một server cục bộ nhỏ khởi động tại `http://127.0.0.1:4780` và mở trình soạn thảo trong trình duyệt của bạn. Bấm **Load example lab** để xem một sơ đồ hoàn chỉnh được dựng ra sao, **Start with a list of your devices** để nhập lab của riêng bạn, hoặc bắt đầu với một sơ đồ trống. Khi bạn đóng tab, server tự dừng sau khoảng 10 giây.

Ứng dụng không được ký bằng chứng chỉ, nên Windows và macOS sẽ hỏi một lần ở lần khởi động đầu tiên. **Windows** ("Windows protected your PC"): **More info** → **Run anyway**. **macOS** từ chối `start.command` ở lần đầu: trên macOS 15 trở đi bấm **Done**, rồi **System Settings → Privacy & Security → Open Anyway**; trên các bản cũ hơn nhấp chuột phải vào `start.command` → **Open**. File `README.txt` trong file zip có chi tiết.

**Từ mã nguồn,** với [.NET 11 SDK](https://dotnet.microsoft.com/download):

```bash
git clone https://github.com/Goblinmine/homelab-diagram.git
cd homelab-diagram
dotnet run --project src/HomelabDiagram.Server
```

**Tuỳ chọn** (sau script khởi động, hoặc sau `--` với `dotnet run`): `--port 5000` dùng một cổng cố định, `--no-browser` không mở trình duyệt. `--hosted --port 8080` chạy nó như một server cho LAN của bạn: nó lắng nghe trên mọi địa chỉ và tiếp tục chạy khi các tab đóng, và các thiết bị khác mở nó tại `http://<server>:8080`. Qua `http://` thuần, trình duyệt không cho trình soạn thảo đọc clipboard hay hiện hộp thoại lưu file; sau một reverse proxy có HTTPS thì được (xem [Tự host bằng Docker](#tự-host-bằng-docker)).

Cách làm việc trong trình soạn thảo (thêm thiết bị, nối cổng, phím tắt) nằm trong **[Dùng trình soạn thảo](https://github.com/Goblinmine/homelab-diagram/wiki)**. Trong ứng dụng, nhấn <kbd>?</kbd> để xem tổng quan bàn phím.

### Tự host bằng Docker

Các bản phát hành sau v0.3.0 cũng có dạng một Docker image cho `linux/amd64` và `linux/arm64` (một Raspberry Pi với hệ điều hành 64-bit): `ghcr.io/goblinmine/homelab-diagram`. Nó phục vụ trình soạn thảo trên cổng 8080:

```bash
docker run -d --name homelab-diagram -p 8080:8080 --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

Rồi mở `http://<your-server>:8080`. Với Docker Compose, trong một `compose.yaml` (hoặc stack hiện có của bạn):

```yaml
services:
  homelab-diagram:
    image: ghcr.io/goblinmine/homelab-diagram:latest
    ports:
      - "8080:8080"   # another port on the host: "9000:8080"
    restart: unless-stopped
```

**Cập nhật:** `docker compose pull && docker compose up -d`, hoặc `docker pull ghcr.io/goblinmine/homelab-diagram:latest` và tạo lại container. Thay vì `latest` bạn có thể ghim một phiên bản (`X.Y.Z`) hoặc theo các bản sửa của một phiên bản minor (`X.Y`).

**Sơ đồ của bạn ở lại trong từng trình duyệt.** Server chỉ phát trình soạn thảo: nó không lưu trữ gì, không có tài khoản và không cần volume. Sơ đồ của mỗi người truy cập được tự động lưu trong trình duyệt của chính họ và trong các file `.homelab.json` họ lưu, vì vậy hãy sao lưu các file đó, không phải container. Mỗi địa chỉ có bản tự lưu riêng: trước khi bạn chuyển từ `http://nas:8080` sang `https://diagram.example.com`, hãy lưu sơ đồ của bạn thành file và mở nó ở đó. Container chạy với người dùng không phải root và cũng chạy được với `--read-only`.

**HTTPS và reverse proxy:** đặt nó sau Caddy, Traefik, nginx hoặc Nginx Proxy Manager như mọi web app khác, trỏ vào cổng 8080; không cần cấu hình gì trong container khi phục vụ ở gốc của một (sub)domain (`https://diagram.example.com/`). Với một đường dẫn con (`https://example.com/diagram/`), hãy đặt `HOMELAB_BASE_PATH=/diagram`; nó hoạt động dù proxy của bạn chuyển tiếp hay cắt bỏ tiền tố. `http://` thuần từ các thiết bị khác cũng chạy, với hai thứ trình duyệt chỉ cho phép qua HTTPS (hoặc trên chính server dưới dạng `localhost`): **Open project from clipboard** không đọc được clipboard (hãy lưu JSON thành file và mở nó), và Chrome cùng Edge tải các file đã lưu xuống thay vì hỏi nơi lưu chúng.

### Kết nối trợ lý AI (MCP)

Một trợ lý AI như Claude Code có thể làm việc trên sơ đồ đang mở trong tab trình soạn thảo của bạn, qua MCP (Model Context Protocol). Nó hỏi về lab của bạn và thêm các mạng, thiết bị, VM, dây cáp và liên kết Wi-Fi trong khi bạn quan sát; bạn kéo các thẻ vào đúng vị trí trong lúc nó làm. Nó cũng đọc được sơ đồ, tìm thẻ, liệt kê các vấn đề của nó và xem một hình ảnh của nó.

Việc này cần server của chính trình soạn thảo: bản tải về, Docker hoặc `dotnet run`. Bản trực tuyến không có server, nên nó không có MCP.

**Claude Code:** khởi động trình soạn thảo, rồi chạy một lần:

```bash
claude mcp add --transport http homelab-diagram http://127.0.0.1:4780/mcp
```

Thêm `--scope user` để có nó trong mọi thư mục, không chỉ thư mục bạn chạy lệnh. Rồi khởi động Claude Code và nói *"help me make a diagram of my homelab"*. Mục **Connect an assistant** trong thanh trạng thái của trình soạn thảo hiển thị lệnh kèm địa chỉ trình soạn thảo của bạn và một nút **Copy**. Khi cổng 4780 đã bị chiếm, server dùng một cổng khác và in địa chỉ MCP của nó khi khởi động; hãy khởi động với một cổng cố định (`--port 4790`) nếu bạn muốn địa chỉ không đổi.

**Claude Desktop** và các client khác khởi động một chương trình thay vì kết nối qua HTTP: server có chế độ cầu nối cho chúng. Trong `claude_desktop_config.json`:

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

Lệnh đó là server trong thư mục bạn đã giải nén (trên Windows là `HomelabDiagram.Server.exe`, với `\\` giữa các thư mục); **Connect an assistant** hiển thị mục này với đường dẫn thật để sao chép. Claude Desktop mở file tại **Settings → Developer → Edit Config** (macOS `~/Library/Application Support/Claude/`, Windows `%APPDATA%\Claude\`, Linux `~/.config/Claude/`); giữ nguyên các server đã liệt kê ở đó, rồi thoát hẳn Claude Desktop và khởi động lại. Cầu nối chỉ chuyển tiếp các lời gọi: khởi động trình soạn thảo như thường lệ và giữ tab của nó mở.

**Bạn vẫn nắm quyền kiểm soát.** Lần đầu trợ lý dùng sơ đồ, tab sẽ hỏi **Allow an AI assistant?** Sau khi **Allow**, thanh trạng thái hiện **Assistant connected** cùng **Disconnect**; tải lại hoặc đóng tab cũng kết thúc phiên. Mỗi thay đổi trợ lý thực hiện là một bước hoàn tác ("Assistant: add device nas"), với **Undo** trong thanh trạng thái và <kbd>Ctrl</kbd>+<kbd>Z</kbd>. Khi không có tab trình soạn thảo nào mở, trợ lý được báo hãy yêu cầu bạn mở trình soạn thảo; MCP không giữ server cục bộ chạy, nó vẫn dừng khi bạn đóng tab. Xem thêm trong [Dùng trình soạn thảo](https://github.com/Goblinmine/homelab-diagram/wiki/AI-assistant).

**Trên một server được host hoặc Docker,** MCP tắt trừ khi bạn đặt một token ít nhất 16 ký tự (`openssl rand -hex 24` tạo một cái) trong `HOMELAB_MCP_TOKEN`:

```bash
docker run -d --name homelab-diagram -p 8080:8080 -e HOMELAB_MCP_TOKEN=paste-your-token-here --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

Với Compose, đặt `HOMELAB_MCP_TOKEN: "<your token>"` dưới `environment:`. Log sau đó ghi `MCP at /mcp with the token`. Các client gửi token dưới dạng một header: `claude mcp add --transport http homelab-diagram https://diagram.example.com/mcp --header "Authorization: Bearer <your token>"`; với Claude Desktop, `--url` là địa chỉ của server và `"env": { "HOMELAB_MCP_TOKEN": "<your token>" }` đi cạnh `args`. Mỗi trình duyệt nhập token một lần trong **Connect an assistant** trước khi tab của nó nhận các lời gọi. Token là như nhau cho mọi người có nó, nên việc này dành cho một server bạn dùng một mình hoặc chia sẻ với những người bạn tin cậy. Sau một reverse proxy, tab nói chuyện với server qua một WebSocket: Caddy và Traefik chuyển tiếp nó, trong Nginx Proxy Manager bật **Websockets Support**.

### Xuất từ một script

Server có thể chuyển một file dự án thành hình ảnh mà không cần trình duyệt. **Tính năng này tắt theo mặc định,** vì khi dùng, sơ đồ được gửi đến server. Để bật, hãy khởi động server với `HOMELAB_EXPORT_API=true` (Docker: `-e HOMELAB_EXPORT_API=true`, hoặc dưới `environment:` trong Compose). Sau đó:

```bash
curl --fail-with-body --data-binary @lab.homelab.json "http://nas:8080/api/export" -o lab.png
```

| Tùy chọn | |
|---|---|
| `format` | `png` (mặc định) hoặc `svg` |
| `scale` | chỉ cho PNG: `0.1` đến `8`, mặc định `1.6` |
| `redacted` | `true` (mặc định) ẩn thông tin riêng tư như khi xuất từ trình soạn thảo; `false` hiển thị chúng |

Ví dụ `/api/export?format=svg&redacted=false`. Server vẽ hình ảnh trong bộ nhớ, không lưu trữ gì, và tải về các icon mà file nhắc đến nhưng không chứa. Những gì phải bỏ qua được ghi trong header `X-Export-Warning` của phản hồi. Một file `inventory.yaml` cũ cũng dùng được. Một file có thể có tối đa 3000 thẻ và mục cùng 3000 liên kết, và hình ảnh nào mất hơn 30 giây để vẽ sẽ bị dừng.

Không có đăng nhập: bất kỳ ai truy cập được server đều dùng được tính năng này, nên chỉ bật nó trong mạng của riêng bạn. Qua `http://` thuần, file được truyền đi không mã hóa.

## Dữ liệu của bạn ở lại với bạn

- Trình soạn thảo chạy trong trình duyệt của bạn, kể cả ở bản trực tuyến. Sơ đồ của bạn được tự động lưu trong trình duyệt và trong các file `.homelab.json` bạn lưu; nó không được tải lên bất cứ đâu.
- Server của bản cục bộ chỉ phục vụ ứng dụng trên `127.0.0.1` (trừ khi bạn khởi động với `--hosted`) và dừng khi bạn đóng tab. Docker image phục vụ nó cho mạng của bạn và tiếp tục chạy; nó cũng không lưu trữ gì, và các sơ đồ ở lại trong trình duyệt của từng người truy cập.
- Không có gì gửi sơ đồ đến server trừ khi bạn bật [API xuất](#xuất-từ-một-script), vốn tắt theo mặc định. Khi đó server nhận các file mà script của bạn gửi đến và không lưu file nào.
- Các yêu cầu ra bên ngoài duy nhất là các icon dịch vụ, được lấy từ CDN [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) khi bạn chọn chúng. Sau đó chúng được lưu trong file dự án của bạn.
- Các bản xuất có thể ẩn domain và tên Wi-Fi của bạn (bật theo mặc định).
- Một trợ lý AI kết nối qua MCP không thấy gì cho đến khi bạn bấm **Allow** trong tab trình soạn thảo. Sau đó, những gì nó đọc (sơ đồ nguyên trạng, với tên và địa chỉ thật) đi đến nhà cung cấp của trợ lý đó, như mọi thứ bạn gõ vào khung chat của nó. Bản thân trình soạn thảo không gửi nó đi đâu cả: chương trình của trợ lý nói chuyện với server của bạn, server chuyển mỗi lời gọi đến tab của bạn. Sơ đồ ở lại trong trình duyệt và các file của bạn như trước.

## Lộ trình

Các tính năng đã lên kế hoạch và các vấn đề đã biết nằm trong [issues](https://github.com/Goblinmine/homelab-diagram/issues).

Ý tưởng và góp ý bắt đầu tại [Discussions](https://github.com/Goblinmine/homelab-diagram/discussions); khi đã được thống nhất, ý tưởng sẽ trở thành issue. Logo và tên của dự án được thảo luận tại [#10](https://github.com/Goblinmine/homelab-diagram/discussions/10). Bạn phát hiện lỗi? Hãy mở issue kèm các bước tái hiện.

Script Python gốc (`build.py` + `inventory.yaml`) vẫn còn trên branch [`legacy`](https://github.com/Goblinmine/homelab-diagram/tree/legacy).

<details>
<summary><b>Phát triển</b></summary>
<br>

```bash
dotnet test                                        # all tests
dotnet run --project src/HomelabDiagram.Server -- --port 4799 --no-browser
scripts/publish.sh linux-x64                       # → dist/homelab-diagram-v<version>-linux-x64.zip
docker buildx build -t homelab-diagram .           # the Docker image (BuildKit), then: docker run -p 8080:8080 homelab-diagram
```

Cách code được tổ chức, các quy tắc cho thay đổi, và cách thêm một bản dịch: [CONTRIBUTING.md](CONTRIBUTING.md).

</details>

Các bản dịch được tạo một phần bằng AI; [rất hoan nghênh các chỉnh sửa](CONTRIBUTING.md#translations).

## Bối cảnh

Dự án này khởi đầu là script đứng sau sơ đồ mạng homelab của chính tôi, mà tôi đã đăng trên r/homelab. Nó được xây dựng cùng Claude trong Claude Code. Sau khi bài đăng nhận được nhiều sự quan tâm, script trở thành trình soạn thảo này, để các lab khác dùng được mà không cần sửa code.

## Giấy phép

Code và các icon tích hợp được cấp phép MIT, xem [LICENSE](LICENSE).

- Các icon dịch vụ đến từ [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons) và được tải khi cần. Các logo thuộc về các dự án của chúng.
- Các font [Fira Sans và Fira Code](https://github.com/mozilla/Fira) được đóng gói theo SIL Open Font License (giấy phép nằm trong `src/HomelabDiagram.App/wwwroot/fonts/`).
- API xuất vẽ PNG bằng [SkiaSharp và HarfBuzzSharp](https://github.com/mono/SkiaSharp) và [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia) (MIT).
