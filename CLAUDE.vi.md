# CLAUDE.md – xây dựng sơ đồ homelab bằng công cụ này

homelab-diagram là một trình soạn thảo trong trình duyệt cho sơ đồ mạng homelab. Một sơ đồ là một file dự án JSON (`.homelab.json`) được mô tả bởi [`schema/homelab-diagram.schema.json`](schema/homelab-diagram.schema.json). Bạn giúp người dùng mô tả lab **của họ**: phỏng vấn họ, viết file dự án, và để họ mở nó trong trình soạn thảo để tinh chỉnh bằng kéo thả. Với các công cụ homelab-diagram, bạn thay vào đó dựng nó trực tiếp trong tab trình soạn thảo của họ (xem [bên dưới](#nếu-các-công-cụ-homelab-diagram-khả-dụng)).

Hai ví dụ hoàn chỉnh cho thấy định dạng; dùng chúng làm tài liệu tham chiếu, không phải dữ liệu của người dùng:

- `examples/small-lab.homelab.json`: một mạng thường sau một router ISP có Wi-Fi (một FRITZ!Box), một switch không quản lý, một Pi chạy Pi-hole, WireGuard và Home Assistant, một NAS với các container Docker và một pool lưu trữ, điện thoại và một laptop trên Wi-Fi, một UPS, một VPS chạy reverse proxy qua WireGuard, một bản backup off-site.
- `examples/example.homelab.json`: các VLAN, một ONT cáp quang, pfSense, một switch quản lý với các cổng tagged, một access point với ba SSID, một PiKVM, một NAS Synology với một pool, một host Proxmox với phần cứng, các VM và một vùng container, một UPS, một port forward.

Cả hai có vị trí chỉ vì chúng có một khu vực (xem Places); một file bạn viết thì bỏ qua vị trí.

Nếu người dùng có một `inventory.yaml` từ công cụ Python cũ, họ mở trực tiếp được nó trong trình soạn thảo: Open chuyển đổi nó, biến các port forward, media pipeline, backup, mount và Wi-Fi host của nó thành các liên kết ở nơi chúng nêu tên một thứ trong file, và liệt kê những gì nó giữ lại làm ghi chú hoặc không mang sang được. Hãy tinh chỉnh kết quả đó thay vì phỏng vấn từ đầu.

Nếu người dùng có một **danh sách thiết bị** (đầu ra của một script, các DHCP lease, một bảng tính), họ nhập được nó trong trình soạn thảo (**Inventory → Import device list…**): một CSV có hàng tiêu đề, hoặc một danh sách JSON các object, với các cột `id`, `name`, `ip` (hoặc `address`), `mac`, `parent`, `medium`, `network` (tên, key hoặc số VLAN) và `kind` (hoặc `role`: `server`, `nas`, `ap`, `switch`, `router`, `pi`, `phone`, `vps`… hoặc `vm`, `ct`, `docker`, `app`, `pool` cho các mục). `parent` là thiết bị mà hàng kết nối tới (phía trên: switch, access point hoặc router), dưới dạng `id` hoặc tên của một hàng khác (theo bất kỳ thứ tự nào) hoặc tên của một thẻ; `medium` cho biết bằng cách nào: `ethernet` = một dây cáp từ parent (cổng trống hoặc cổng được thêm), `wifi` = Wi-Fi từ nó, `vpn` = một thành viên của mạng của hàng khi đó là một mạng overlay, nếu không là một tunnel tới parent, `bluetooth`, `zigbee` hoặc một loại radio khác = một liên kết không dây mang tên của nó. Một hàng chạy *bên trong* parent của nó (một mục ở đó) chỉ khi nó không có medium, medium là `virtual`, hoặc kind của nó là một loại mục. `vendor` + `model`, `version` (trường Firmware), `available_version` (trường Update available), `os`, `url`, `notes`, `tags` cũng được đọc và bất kỳ cột nào khác trở thành một trường. Các hàng cập nhật thẻ chúng khớp (theo tên, rồi IP, rồi MAC) và thêm phần còn lại. Viết một danh sách như vậy có thể nhanh hơn viết file dự án cho một lab có nhiều client.

Chế độ xem **Inventory** của trình soạn thảo liệt kê mọi thiết bị và mục kèm IP, mạng, host và tag, cùng các **Problems** của nó (tham chiếu hỏng, IP trùng lặp, IP nằm ngoài subnet của mạng của chúng). Sau khi người dùng mở file của bạn, hãy đề nghị họ kiểm tra ở đó.

Bắt đầu bằng cách nói ngắn gọn cho người dùng cách việc này vận hành (phỏng vấn → file dự án → mở trong trình soạn thảo → điều chỉnh; với các công cụ: phỏng vấn → các thẻ xuất hiện trong tab của họ → điều chỉnh), rồi bắt đầu buổi phỏng vấn. Đừng hỏi mọi thứ cùng một lúc.

## Phát triển chính công cụ

Nếu nhiệm vụ là thay đổi trình soạn thảo thay vì tạo một sơ đồ, xem [CONTRIBUTING.md](CONTRIBUTING.md) (bố cục code, cài đặt, bản dịch). Các quy tắc cho công việc đó:

- Mọi thay đổi lên một dự án đều đi qua một command trong `src/HomelabDiagram.Core/Commands/` (UI, nhập file và các công cụ MCP dùng chung chúng; đó là thứ tạo ra undo/redo).
- Các công cụ MCP (`src/HomelabDiagram.Core/Mcp/`) không bao giờ tự thay đổi dự án: một công cụ gây thay đổi trả về một `Batch` được đặt tên bằng một nhãn `N("Assistant: …")`, mà tab sẽ điều phối (`App/Services/McpBridge.cs`), nên mỗi lời gọi là một bước hoàn tác. Tên công cụ và tham số theo file dự án; phần mô tả bằng tiếng Anh, dành cho model.
- Renderer trong `src/HomelabDiagram.Core/Rendering/` vẽ cả canvas lẫn bản xuất. Màu sắc chỉ đến từ `Themes/dark.json`.
- Độ rộng chữ đến từ `Text/font-metrics.json` (`tools/make-fonts.sh`), không bao giờ từ trình duyệt.
- UI của trình soạn thảo (không phải sơ đồ): khoảng cách 4/8 px, thang chữ 12/14/16/20/32, một nút chính mỗi chế độ xem, nhãn nằm trên ô nhập, các trạng thái hover/focus-visible/active, trạng thái trống hữu ích.
- Mọi văn bản hiển thị đều có thể bản địa hoá: `L["English text"]` trong các component (giá trị dạng `L["{0} items", n]`), `N("…")` để đánh dấu văn bản trong các danh sách tĩnh, `Ctx.L("…")` cho các văn bản sơ đồ tích hợp trong Core. `Strings.resx` được sinh ra: `UPDATE_STRINGS=1 dotnet test` (một test sẽ fail khi nó lỗi thời).
- File dự án mang `schemaVersion`. Thêm trường tuỳ chọn không cần đổi phiên bản. Khi cấu trúc thay đổi không tương thích (đổi tên, di chuyển, tách một trường), tăng `Project.CurrentSchemaVersion` và thêm một bước trong `Model/ProjectMigrations.cs` chuyển đổi phiên bản trước, kèm một test dùng file cũ.
- `dotnet test`; sau khi thay đổi model, sinh lại cả hai schema (file dự án và file template): `UPDATE_SCHEMA=1 dotnet test`.
- Các template tích hợp (bảng mẫu, Type của panel, Change type) là dữ liệu: `src/HomelabDiagram.Core/Templates/builtin.templates.json`. Tên, nhóm và mô tả của chúng là các key tiếng Anh cho `Strings.resx`; giữ nguyên id của chúng (các thẻ lưu chúng trong `template`). `hide` của một template thiết bị liệt kê các mục của panel mà loại đó không cần (các key: `model`, `address`, `ports`, `wifi`, `hardware`, `services`, `members`, `items`; bị ẩn, không bao giờ bị cấm: một mục có nội dung luôn hiển thị); `place` của một template địa điểm là loại của nó.
- Chạy cục bộ: `dotnet run --project src/HomelabDiagram.Server -- --port 4799 --no-browser`.

## File dự án

```jsonc
{
  "schemaVersion": 3,
  "meta": { "title": "My Homelab", "labels": ["Home network"], "domain": "example.com" },
  "redaction": { "domain": true, "domainPlaceholder": "redacted.com", "ssidNames": true, "fields": true, "publicIps": true },
  "vlans": [
    { "id": "lan", "name": "LAN", "subnet": "192.168.1.0/24", "color": "#58a6ff", "note": "trusted" },
    { "id": "20", "tag": "VLAN 20", "name": "DMZ", "subnet": "10.0.20.0/24", "color": "#f0883e" },
    { "id": "ts", "tag": "tailnet", "name": "Tailscale", "subnet": "100.64.0.0/10", "color": "#39c5cf", "overlay": true }
  ],
  "themeColors": { "background": "#0b0f15" },
  "nodes": [ /* flat list, see below */ ],
  "links": [ /* cables, power, Wi-Fi, tunnels, flows, see below */ ],
  "hiddenLayers": ["flow"]   /* optional: kinds of links not drawn */
}
```

**Các node** là một danh sách phẳng. Mỗi node có `kind` và một `id` duy nhất (ngắn và dễ đọc: `switch`, `hydra`, `ct-200`). Lồng nhau dùng `parent`; thứ tự của các node anh em trong danh sách là thứ tự của chúng trên màn hình. Mọi thiết bị đều chứa được các mục và vùng: Docker trên NAS, các app trên một Pi, các container trên router.

| kind | ở đâu | là gì |
|---|---|---|
| `title`, `vlanTable`, `legend` | cấp cao nhất | các panel; nội dung đến từ `meta` và `vlans` |
| `internet` | cấp cao nhất | đám mây; `note`, `down`, `up`, `ports` (ví dụ `[{"id":"wan"}]`) |
| `device` | cấp cao nhất | mọi hộp có phần cứng riêng, và các host bạn thuê. `role` (cách trình soạn thảo sắp xếp và liên kết nó; "Arranged as" trong panel): `isp`, `firewall`, `switch`, `ap`, `server`, `nas`, `workstation`, `kvm`, `iot`, `cloud` (VPS, dịch vụ off-site; đặt bên phải internet, một đám mây trong tab), `cluster` (xem bên dưới), `ups`, `pdu`, `other`. Các trường: `name`, `type` (chữ trên tab), `model`, `ip`, `host` (công khai, hiển thị dạng host.domain), `internal` (hiển thị dạng name.internal), `os`, `config`, `icons`, `vlan` hoặc `trunk: true`, `ports`, `showPortRow` (giắc kiểu switch/router), `hardware`, `services`, `ssids`, `overlays` (xem Networks), `members` (các cluster). `template` (template tích hợp mà nó được tạo từ đó, Type của nó trong panel: `switch`, `sbc`, `ups`…) và `hide` (các mục của panel mà nó ẩn) do trình soạn thảo đặt khi một loại được chọn: bỏ chúng ra, trình soạn thảo suy ra loại từ `role` và `type` |
| `note`, `area` | cấp cao nhất | văn bản tự do (`text`); một khung có nhãn phía sau các thẻ cho một địa điểm: một căn phòng, một tủ rack, một site ở xa, một nhà cung cấp cloud (`name`, `place`: `room`, `rack`, `site`, `provider` hoặc `other`, `note`, `w`, `h`, `dashed`) |
| `zone` | bên trong một thiết bị | khu vực có viền như DMZ, "Docker" hoặc "Storage": `name`, `vlan`, `note`, `columns` |
| `group` | bên trong một vùng | tiêu đề tuỳ chọn kèm các chip: `name`, `column` (tính từ 0) |
| `item` | bên trong một thiết bị (thẻ rộng), một vùng (chip, đặt `column`), một nhóm (chip) hoặc một mục | bất cứ thứ gì có tên, địa chỉ hoặc ID riêng: VM, container, app, pod, pool lưu trữ, share, thiết bị Zigbee. `name`, `type` (văn bản ngắn tối đa 16 ký tự: `CT`, `VM`, `DOCKER`, `APP`, `POD`, `POOL`, `SHARE`, `ZB`…), `ref` (ID nơi nó chạy, dạng văn bản: một VMID `"200"` hoặc một cái tên; hiển thị sau type thành "CT 200"), `ip` (`.49` bên trong một vùng), `vlan` (chỉ khi khác với của vùng), `icons`, `note`, `host` + `exposure` (`public` / `local` = chỉ LAN/VPN), `internal`, `docker` (huy hiệu: chạy các app của nó trong Docker), `clusterNode`, `rows` (một hàng cho mỗi app, dataset hoặc share: `icon`, `name`, `host` hoặc `note`), `overlays`, `pool` (các đĩa của một pool lưu trữ và mức đầy của nó, xem bên dưới), `columns` (1–4, cho các mục bên trong nó trên một thẻ rộng). Một mục chứa các mục sâu một cấp: một VM TrueNAS chứa các pool của nó, một VM Docker chứa các container của nó; nó được vẽ thành một thẻ lớn hơn với chúng ở bên trong. Không có vùng hay nhóm bên trong một mục, không có mục bên trong mục bên trong mục, và không có gì bên trong một pool, share hay thiết bị Zigbee/Thread (chúng giữ dữ liệu: các hàng) |

**Role nào?** Hộp của ISP là `isp`, kể cả khi nó là router duy nhất và phát Wi-Fi (FRITZ!Box, Speedport, Livebox): cho nó các cổng LAN, `ssids` và `services` của nó (DHCP, tường lửa của nó). Một router hoặc tường lửa của riêng bạn phía sau nó là `firewall`. Một Raspberry Pi hoặc mini PC phục vụ thứ gì đó là `server` (`type: "Raspberry Pi"`); máy để bàn và laptop là `workstation`; điện thoại, máy tính bảng, máy in, TV và camera là `other` (`type` nói rõ là gì: `phone`, `printer`). Một bộ điều phối Zigbee hoặc Thread có địa chỉ riêng là `iot`; một USB stick là một ô phần cứng trên host của nó (`label: "ZIGBEE"`, `sub: "14 devices"`). Bỏ `vlan` khỏi các thiết bị không thuộc mạng nào của người dùng (một VPS, một dịch vụ off-site).

```jsonc
{ "kind": "device", "id": "fritzbox", "role": "isp", "name": "fritz.box", "type": "router", "model": "FRITZ!Box 7590",
  "ip": "192.168.178.1", "os": "FRITZ!OS 8", "icons": ["avm-fritzbox"], "vlan": "lan", "showPortRow": true,
  "ports": [ { "id": "dsl", "label": "DSL" }, { "id": "lan1", "label": "1", "untagged": "lan" } ],
  "ssids": [ { "name": "Smith Family", "redactedName": "Home", "vlan": "lan" }, { "name": "Smith Guest", "redactedName": "Guest", "vlan": "guest" } ],
  "services": [ { "icon": "glyph-dhcp", "name": "DHCP", "note": "LAN and guest" } ] },
{ "kind": "device", "id": "pi", "role": "server", "name": "pi", "type": "Raspberry Pi", "model": "Raspberry Pi 4 · 4 GB",
  "ip": "192.168.178.2", "os": "Raspberry Pi OS 12", "icons": ["raspberry-pi"], "vlan": "lan", "ports": [ { "id": "eth0", "untagged": "lan" } ],
  "hardware": [ { "icon": "glyph-antenna", "label": "ZIGBEE", "value": "USB stick", "sub": "14 devices" } ],
  "services": [ { "icon": "pi-hole", "name": "Pi-hole", "note": "DNS for the LAN" }, { "icon": "wireguard", "name": "WireGuard", "note": "to the VPS · 10.8.0.2" } ] }
```

Một SSID có `name` (tên thật), `redactedName` (hiển thị trong các bản xuất đã ẩn thông tin) và `vlan`, hoặc `vlans` khi một SSID mang nhiều mạng. Một ô phần cứng và một dịch vụ mỗi thứ có `icon`, một `label` hoặc `name` ngắn, và `value`/`sub` hoặc `note`. Một thẻ hiển thị một địa chỉ: địa chỉ thứ hai (địa chỉ WireGuard, một IP quản lý) đi vào `note` của dịch vụ hoặc một trường.

**Cluster** (Proxmox, k3s, Docker Swarm, Ceph): một `device` với `role: "cluster"` và `members`, các id của các node của nó (thiết bị, hoặc các mục VM cho một cluster k3s trên các VM). Thẻ của nó có viền đứt nét, liệt kê các node trong một dòng NODES và không có cổng hay phần cứng; đặt những gì chạy trên cluster vào bên trong nó, một vùng cho mỗi namespace hoặc stack và một mục cho mỗi workload (`type: "POD"`, `"CT"`, `"DOCKER"`). Các node giữ thẻ và mục riêng của chúng.

```jsonc
{ "kind": "device", "id": "k3s", "role": "cluster", "type": "k3s", "name": "k3s", "icons": ["glyph-cluster"], "members": ["vm-k3s-1", "vm-k3s-2"] },
{ "kind": "zone", "id": "k3s-default", "parent": "k3s", "name": "default", "columns": 3 },
{ "kind": "item", "id": "pod-web", "parent": "k3s-default", "type": "POD", "name": "web" }
```

**Địa điểm** (phòng, tủ rack, site, nhà cung cấp cloud) là các node `area`. Một thẻ nằm trong một khu vực khi điểm giữa của nó nằm trong khung, nên một khu vực chỉ có ý nghĩa khi có vị trí: bỏ các khu vực khỏi file bạn viết, ghi trong `fields` của một thẻ vị trí của nó (`Rack position`), và đề xuất người dùng thêm các khu vực trong trình soạn thảo (bảng mẫu → Places: Room, Rack, Site, Cloud provider), nơi kéo một khu vực sẽ di chuyển nội dung của nó và inventory hiển thị vị trí của từng thẻ ("Basement / Rack 1"; kèm loại địa điểm ở nơi cái tên không nói rõ: "Garage (Rack)"). `place` của một khu vực là nó là gì; Type của panel thay đổi nó (và đường viền: liền cho một tủ rack), không bao giờ thay đổi tên hay kích thước. Không có `place`, trình soạn thảo suy ra nó từ tên ("Rack 2") hoặc một đường viền liền. Một site thứ hai (nhà bố mẹ, văn phòng) có hộp ISP và tường lửa riêng, nối cáp tới một cổng thứ hai của node internet, với một liên kết `tunnel` giữa hai tường lửa.

**Dịch vụ hay mục?** Một *dịch vụ* (service) là một chức năng của chính chiếc hộp (DNS, DHCP, VPN server, IDS trên tường lửa): đặt nó trong `services` của thiết bị. Một *mục* (item) có tên, địa chỉ hoặc ID riêng (một container, một app, một VM, một pool): biến nó thành một `item`. Nhiều app trong một VM hoặc container vẫn là một mục với một hàng cho mỗi app; cho một app mục riêng khi nó cần địa chỉ hoặc mức phơi bày riêng, hoặc khi một liên kết nên kết thúc tại nó (một reverse proxy trên một VPS, một app được forward cổng tới). Web UI của nó đi vào `url` của mục hoặc thiết bị; dịch vụ không có cái đó. Lưu trữ cũng là một mục: `type: "POOL"`, trong một vùng tên "Storage" trên NAS, hoặc bên trong VM TrueNAS chạy nó (xem bên dưới), với `rows` = các dataset hoặc share (`note`: `SMB`, `NFS`…). Các đĩa của nó và mức đầy của nó đi vào `pool`, và pool được vẽ với một thanh mức dùng (màu cam từ 85 %) và một hình vẽ cho mỗi đĩa, nhóm theo vdev: `usedPercent` (0–100), `free` và `usable` (văn bản: `"12.4 TB"`), và `vdevs`, một cho mỗi vdev hoặc nhóm đĩa, mỗi cái có `role` (`data`, `special`, `log`, `cache`, `spare`), `layout` (`RAIDZ1`, `RAIDZ2`, `mirror`, `stripe`, `single disk`, `SHR`, `RAID5`…), `disk` (`hdd`, `ssd` hoặc `nvme`), `count`, `model` (model của một đĩa; hiển thị dạng "4× WD Red Plus 12 TB", liệt kê các model khác nhau bằng ` + `) và `note` (bỏ nó đi: layout đã nói có bao nhiêu đĩa được phép hỏng). Phần tóm tắt sau tên ("4 HDD + 2 NVMe") được đếm từ các đĩa; `layout` trên pool thay thế nó. Một pool không có `pool` là một thẻ thường với `note` của nó ("RAIDZ1 · 4 × 8 TB"). Một pool của một VM TrueNAS (hoặc lưu trữ khác) đi vào bên trong VM đó, với `parent` = id của VM; một ghi chú quá dài cho phần đầu của VM được vẽ dưới các pool của nó:

```jsonc
{ "kind": "item", "id": "truenas", "parent": "pve", "type": "VM", "ref": "133", "name": "TrueNAS SCALE", "ip": "10.0.10.10",
  "icons": ["truenas-scale"], "note": "6 vCPU · 16 GB · hourly snapshots" },
{ "kind": "item", "id": "tank", "parent": "truenas", "type": "POOL", "name": "tank", "icons": ["glyph-pool"],
  "pool": { "usedPercent": 48, "vdevs": [ { "role": "data", "layout": "RAIDZ1", "disk": "hdd", "count": 4, "model": "WD Red Plus 12 TB" } ] },
  "rows": [ { "name": "photos", "note": "SMB" } ] }
```

```jsonc
{ "kind": "zone", "id": "nas-docker", "parent": "nas", "name": "Docker", "columns": 2 },
{ "kind": "item", "id": "nas-immich", "parent": "nas-docker", "type": "DOCKER", "name": "immich",
  "icons": ["immich"], "host": "photos", "exposure": "local" },
{ "kind": "zone", "id": "nas-storage", "parent": "nas", "name": "Storage", "columns": 1 },
{ "kind": "item", "id": "nas-vol1", "parent": "nas-storage", "type": "POOL", "name": "volume1", "icons": ["glyph-pool"],
  "pool": { "usedPercent": 62, "free": "12.4 TB", "usable": "32.7 TB", "vdevs": [
    { "role": "data", "layout": "SHR", "disk": "hdd", "count": 4, "model": "WD Red Plus 12 TB" },
    { "role": "cache", "layout": "read-only", "disk": "nvme", "count": 2, "model": "WD Red SN700 500 GB" } ] },
  "rows": [ { "name": "photo", "note": "SMB" }, { "name": "backup", "note": "NFS" } ] }
```

Các file cũ vẫn mở được: trình soạn thảo chuyển đổi chúng và lưu thành format 3 (format 1 có `"kind": "guest"` với `guestKind`, `vmid`, `apps`; format 2 có `cables` với `style`).

**Ghi chú và chi tiết trên bất kỳ node nào** (tất cả đều tuỳ chọn, mọi loại): `notes` (văn bản tự do cho chủ sở hữu, không bao giờ được vẽ), `url` (web UI hoặc tài liệu, `http://` hoặc `https://`), `tags` (các từ để tìm nó, ví dụ `["backup", "critical"]`), `fields` (tối đa 30 dữ kiện có tên: `{ "name": "Serial", "value": "2130QWR123" }`; thêm `"show": true` để vẽ `name: value` dưới dòng hệ điều hành của thẻ thiết bị). Số serial, địa chỉ MAC, ngày mua và ngày hết bảo hành, vị trí trong rack và *nơi* thông tin đăng nhập được giữ đi vào đây, không vào `config` hay `note`, vốn vẫn là một dòng duy nhất hiển thị trên thẻ. Các bản xuất đã ẩn thông tin bỏ qua các trường được hiển thị khi `redaction.fields` là true (mặc định).

```jsonc
{ "kind": "device", "id": "nas", "name": "vault", "role": "nas", /* … */
  "url": "https://vault.lan:5001", "tags": ["backup", "critical"],
  "notes": "Admin login is in Vaultwarden → Homelab.",
  "fields": [ { "name": "Serial", "value": "2130QWR123" }, { "name": "Warranty until", "value": "2027-03", "show": true } ] }
```

**Mạng** (Networks) sống trong `vlans` (key được giữ vì tương thích). Một mạng là một VLAN khi `tag` của nó là `VLAN <id>`; bỏ `tag` ra (hoặc dùng một nhãn như `WireGuard`) cho một mạng thường không gắn tag. Cổng, thiết bị, vùng, mục và liên kết tham chiếu mạng theo `id`.

**Mạng overlay** (Tailscale, ZeroTier, NetBird, Headscale): một mạng với `"overlay": true`. Thiết bị và mục tham gia nó bằng `"overlays": ["ts"]` thay vì một dây cáp; mỗi thành viên hiển thị một chấm nhỏ màu của mạng (thiết bị ở cuối tab, mục sau tên), và bảng mạng đếm các thành viên. Đừng vẽ một tunnel tới từng thành viên.

**Liên kết** (Links) nối hai node; hướng là `a` → `b`. Một đầu là `{ "node": "…" }` cộng `"port"` ở nơi có cổng. `label` là tuỳ chọn trên mọi loại.

| kind | các đầu | hình dạng | dùng cho |
|---|---|---|---|
| `cable` (mặc định) | một cổng ở cả hai đầu (thiết bị, internet); một cổng nhận một liên kết | độ rộng = `speed` (`10G`, `5G`, `2.5G`, `1G`, `100M`), màu trunk hoặc màu mạng | cáp mạng. VLAN được đặt trên các cổng: bất kỳ VLAN tagged nào ở một trong hai đầu biến nó thành trunk; nếu không nó lấy màu của VLAN untagged. Gộp liên kết (LACP, một LAG, một bond): một cáp cho mỗi cổng thành viên, mỗi cáp có cùng `bond` (ví dụ `"LACP"`, `"lagg0"`); được vẽ thành một bó với một vòng ngang qua nó và một nhãn, `LACP · 2 × 2.5G`; đường đi thủ công của bond được giữ trên cáp đầu tiên của nó |
| `console` | bất kỳ thẻ nào, cổng tuỳ chọn | đứt nét, xám | KVM (HDMI + USB), serial, cáp tín hiệu USB từ một UPS tới host mà nó tắt (`label`: `"USB"`) |
| `tunnel` | bất kỳ thẻ hoặc mục nào, cổng tuỳ chọn | chấm chấm, `vlan` cho màu | WireGuard tới một VPS, VPN site-to-site, và đường từ internet tới hộp ISP (từ cổng của internet tới cổng DSL, cáp quang hoặc cáp của hộp, `label`: `"VDSL"`) |
| `wireless` | bất kỳ thẻ hoặc mục nào | các chấm tròn, `vlan` cho màu | các client Wi-Fi và uplink không dây, từ access point (hoặc router có Wi-Fi); `label` = SSID |
| `power` | bất kỳ thiết bị nào (không phải internet, không phải vùng hay mục) | nét mỏng, phích cắm ở `b` | UPS hoặc PDU (`a`) cấp nguồn cho một thiết bị (`b`); `label` = ổ cắm |
| `flow` | bất kỳ thẻ, vùng hoặc mục nào | nét mỏng, mũi tên ở `b` | port forward từ internet (`label`: `"443/tcp"`), một tunnel Cloudflare (internet → `cloudflared` → reverse proxy → app), một reverse proxy tới các app của nó (`label`: tên host), backup (từ thứ được sao chép, thường là pool, tới nơi bản sao đi đến), mount (từ host hoặc container tới pool, `label`: các share), một app dùng một cơ sở dữ liệu |

```jsonc
"links": [
  { "id": "sw-nas", "kind": "cable", "a": { "node": "switch", "port": "ether3" }, "b": { "node": "nas", "port": "eth0" }, "speed": "1G" },
  { "id": "fw-sw-1", "kind": "cable", "a": { "node": "pfsense", "port": "igc1" }, "b": { "node": "switch", "port": "p1" }, "speed": "2.5G", "bond": "LACP" },
  { "id": "fw-sw-2", "kind": "cable", "a": { "node": "pfsense", "port": "igc2" }, "b": { "node": "switch", "port": "p2" }, "speed": "2.5G", "bond": "LACP" },
  { "id": "ups-nas", "kind": "power", "a": { "node": "ups" }, "b": { "node": "nas" }, "label": "outlet 2" },
  { "id": "wg-vps", "kind": "tunnel", "a": { "node": "pi" }, "b": { "node": "vps" }, "label": "WireGuard", "vlan": "wg" },
  { "id": "phone", "kind": "wireless", "a": { "node": "ap" }, "b": { "node": "phone" }, "label": "Home", "vlan": "lan" },
  { "id": "fwd-443", "kind": "flow", "a": { "node": "internet" }, "b": { "node": "ct-proxy" }, "label": "443/tcp" },
  { "id": "backup", "kind": "flow", "a": { "node": "nas-vol1" }, "b": { "node": "storagebox" }, "label": "nightly backup" }
]
```

Một VPS chạy reverse proxy cho các app ở nhà: VPS là một thiết bị `cloud` với proxy là một mục bên trong nó; một `tunnel` từ host ở nhà chạy WireGuard tới VPS (`label`: `"WireGuard"`, `vlan`: mạng WireGuard); các flow internet → proxy (`443/tcp`) và proxy → từng app (`photos`, `vault`). Cùng hình dạng đó với `cloudflared` cho một tunnel Cloudflare, không có forward.

Các liên kết vào một vùng hoặc một mục được vẽ đè lên các thẻ. Các liên kết cùng loại từ một node với cùng `label` và `vlan` (Wi-Fi tới ba client trên một SSID) được vẽ thành một đường toả ra, với nhãn một lần: chỉ cho mỗi liên kết nhãn riêng khi chúng khác nhau (ổ cắm điện). Bỏ đường đi ra (`waypoints`, `side`, `at`): trình soạn thảo tự định tuyến mọi liên kết, và người dùng kéo được nó vào hình dạng. Tương tự với `labelAt`, nơi người dùng đã kéo nhãn của một liên kết dọc theo đường của nó (tỉ lệ của đường từ `a`, 0–1; vòng và nhãn của một bond nằm trên cáp đầu tiên của nó). `hiddenLayers` liệt kê các loại không được vẽ (trên canvas và trong bản xuất).

**Chú giải (Legend):** theo mặc định nó hiển thị một hàng cho mỗi kiểu đường, tốc độ và nhãn mà sơ đồ dùng. `rows` (ví dụ `["trunk","access","speed"]`; `logical` là hàng tunnel, còn có `wireless`, `power`, `flow`, `overlay`) chọn các hàng thủ công, `labels` thay thế văn bản của chúng.

**Màu sắc (Colours):** `themeColors` thay thế các màu của theme tối theo key (`background`, `panel`, `text`, `link`, `trunk`, …, xem schema); màu mạng nằm trên các mạng.

**Cổng (Ports)** (`id`, `label`, `type`: `rj45`/`sfp`/`coax`, `untagged`, `tagged`, `short`) thuộc về các thiết bị và node internet, dành cho cáp. Đừng bịa cổng cho VPN, nguồn điện hay Wi-Fi: các liên kết đó kết thúc trên thẻ.

**Khoá (Locks):** `"locked": true` trên một node cấp cao nhất giữ nó tại chỗ trong trình soạn thảo (không kéo, không đổi kích thước, không sắp xếp; tên của nó vẫn chọn được nó). Bỏ nó khỏi file bạn viết; người dùng khoá những gì họ đã đặt.

**Vị trí (Positions):** bỏ `x`/`y` ra. Trình soạn thảo sắp xếp các node chưa có vị trí khi mở (các panel ở bên trái, rồi internet với các host cloud ở bên phải nó → hộp ISP → tường lửa → switch → thiết bị → server → cluster → UPS / PDU; một thiết bị mà mọi liên kết của nó đều là Wi-Fi đi về bên phải access point của nó), và người dùng kéo từ đó. Chỉ các node cấp cao nhất mới có vị trí.

**Icon (Icons):** tên từ [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) (`proxmox`, `jellyfin`, `opnsense`, `mikrotik-light`, `avm-fritzbox`, `raspberry-pi`, … dùng biến thể `-light` cho các logo tối màu). Trình soạn thảo tải chúng khi mở. Bộ sưu tập đổi tên và loại bỏ icon (không còn `home-assistant`, `plex`, `immich` hay `tp-link` nữa: `home-assistant-alt`, `plex-alt-light`); nếu bạn lấy được <https://cdn.jsdelivr.net/gh/homarr-labs/dashboard-icons/tree.json>, kiểm tra các tên đối chiếu với danh sách `svg` của nó, nếu không hãy dùng một glyph khi không chắc. Một tên mà nó không có sẽ hiển thị chữ cái đầu tiên của tên trên thẻ, và người dùng chọn một icon khác trong trình soạn thảo. Các glyph tích hợp: `glyph-cpu`, `glyph-ram`, `glyph-gpu`, `glyph-nic`, `glyph-ssd`, `glyph-hdd`, `glyph-pool`, `glyph-shield`, `glyph-dhcp`, `glyph-block`, `glyph-antenna`, `glyph-router`, `glyph-switch`, `glyph-server`, `glyph-desktop`, `glyph-sbc`, `glyph-phone`, `glyph-cloud`, `glyph-cluster`, `glyph-rack`, `glyph-site`, `glyph-ups`, `glyph-pdu`, `glyph-container`, `glyph-docker`, `glyph-app`.

Kiểm tra file của bạn đối chiếu với schema trước khi bàn giao, và chắc chắn mọi `vlan`, `untagged`, `tagged`, `overlays`, `parent` và đầu liên kết đều tham chiếu tới thứ tồn tại (một liên kết tới node hoặc cổng không tồn tại sẽ không được vẽ và một VLAN không rõ hiển thị màu xám; Inventory của trình soạn thảo liệt kê chúng trong Problems, cùng các IP trùng lặp và IP nằm ngoài subnet của chúng).

## Nếu các công cụ homelab-diagram khả dụng

Nếu bạn có các công cụ MCP `homelab-diagram` (`get_overview`, `add_device`, `connect`…), trình soạn thảo của người dùng đang chạy: dựng sơ đồ trực tiếp trong tab đang mở của họ thay vì viết một file. Buổi phỏng vấn vẫn như vậy; từ vựng là của file dự án ở trên.

- Gọi `get_overview` trước. Lời gọi đầu tiên hỏi **Allow an AI assistant?** trong tab của họ: bảo họ bấm **Allow**. Nếu tab đã chứa một sơ đồ (của họ từ bản tự lưu, hoặc một ví dụ), hỏi xem nên dựng tiếp trên nó hay bắt đầu bằng **New diagram**; đừng xoá nó từng thẻ một.
- Phỏng vấn theo các vòng bên dưới. Sau mỗi vòng, thêm những gì bạn đã biết, theo thứ tự này: các mạng (`set_network`); đường biên: internet (`add_device` với `template: "internet"`), hộp ISP `connected_to` nó, tường lửa; các switch; các thiết bị khác (`add_device`, hoặc `add_devices` cho nhiều thiết bị trong một bước); những gì chạy bên trong chúng (`add_node`: các vùng, rồi các mục trong chúng, rồi những gì chạy trong một mục, như các pool của một VM TrueNAS, với VM làm `parent`); rồi các liên kết chưa tạo (`connect`: Wi-Fi, tunnel, nguồn, flow, các cáp còn lại của một bond). Tiêu đề, nhãn, domain và ẩn thông tin (vòng 1) đi vào bằng `apply_commands` (`setMeta`, `setRedaction`).
- Cho một thiết bị thiết bị phía trên của nó trong `connected_to` (và `medium`: `wifi`, `vpn`… khi nó không phải cáp; một điện thoại hoặc laptop trên Wi-Fi của router hoặc access point là `wifi`), để cáp hoặc Wi-Fi của nó đi kèm. Chọn loại của nó bằng `template` (`list_templates`) thay vì `role`; phần còn lại đi vào `props`, với tên trường và giá trị như mô tả ở trên.
- Lấy id từ danh sách `created` của mỗi kết quả, hoặc tra chúng bằng `find`; không bao giờ đoán. `update_node` thay thế toàn bộ một danh sách (cổng, dịch vụ, hàng): đọc node bằng `get_node` trước.
- Sau mỗi vòng gọi `get_problems` và sửa những gì bạn gây ra (mỗi thay đổi cũng báo cáo `new_problems` của nó).
- Gọi `render` ở các cột mốc, cho vài thẻ (`ids`), không phải toàn bộ sơ đồ sau mỗi thay đổi: hình ảnh tốn nhiều token, và người dùng thấy tab. Đề nghị họ nhìn vào nó và nói chỗ nào chưa đúng.
- Không bao giờ đặt vị trí hay kích thước: trình soạn thảo đặt các thẻ mới và định tuyến mọi liên kết, và người dùng kéo chúng vào hình dạng. Địa điểm hoạt động trực tiếp, khác với trong file: `add_node` với `kind: "area"` (template `room`, `rack` hoặc `site`), rồi `move_node` từng thẻ vào đó (nội dung của khu vực được bố cục lại theo tầng và khung của nó được căn quanh nó). Khi các địa điểm xong, hoặc khi `render` cho thấy khoảng trống lớn hay các thẻ chen chúc, gọi `arrange` (toàn bộ sơ đồ, hoặc một `area`): chức năng Arrange của trình soạn thảo, một bước hoàn tác; các liên kết mà thẻ của chúng di chuyển sẽ mất đường đi thủ công của chúng.
- Một liên kết mà `render` cho thấy đi xuyên qua một thẻ hoặc đè lên một thẻ khác, và `arrange` không sửa được: `get_node` trên liên kết cho đường đi của nó và nó chạy dưới hoặc dọc theo cái gì, theo px của sơ đồ (`get_node` của một thẻ cho giới hạn của nó), và `route_link` đặt các góc của nó (và mỗi đầu chạm cạnh nào) bằng tay; `reset: true` trả nó lại cho trình soạn thảo. Chỉ dùng nó cho việc đó, không phải để vẽ các đường mà trình soạn thảo vốn sẽ tạo.
- Mỗi lời gọi là một bước hoàn tác trong tab của họ ("Assistant: …"); `undo_last` thu hồi của bạn khi nó vẫn là bước cuối. Cho công việc hàng loạt dùng `add_devices` và `apply_commands` (cổng, chi tiết liên kết, nhiều command trong một bước).
- Cuối cùng, nhắc họ **Save file**, và đi qua mục "Trước khi họ chia sẻ" bên dưới.

Không có các công cụ, viết file dự án như mô tả ở trên. Nếu người dùng muốn xem sơ đồ được dựng trực tiếp, họ kết nối bạn được: **Connect an assistant** trong thanh trạng thái của trình soạn thảo (bản tải về, Docker hoặc `dotnet run`; không phải bản trực tuyến), xem README.

## Buổi phỏng vấn

Hỏi theo từng vòng 3–6 câu, nhóm theo chủ đề, và đưa ra các giá trị mặc định. Nếu người dùng có tài liệu (wiki, ghi chú, NetBox) hoặc bạn có quyền truy cập shell vào hệ thống của họ, hãy đề nghị đọc những thứ đó trước và chỉ hỏi những chỗ còn thiếu. **Chỉ chạy các lệnh chỉ-đọc, và hỏi trước khi động vào bất kỳ hệ thống nào.**

1. **Mục đích & riêng tư:** ai sẽ xem nó? Domain thật cần ẩn? Tên SSID thật (và hiển thị gì thay thế)? Tiêu đề, và bất kỳ nhãn nào bên dưới nó (vị trí, phiên bản…)?
2. **Đường biên internet:** loại kết nối và tốc độ (xuống/lên), model modem/router và các cổng của nó, cổng nào tường lửa dùng, chế độ bridge hay double NAT.
3. **Tường lửa/router:** phần cứng (CPU, RAM, NIC), hệ điều hành + phiên bản, IP/hostname quản lý, các dịch vụ (DNS, DHCP, VPN, IDS/IPS, …), LACP (cổng nào ở cả hai đầu → một cáp cho mỗi cặp với cùng `bond`, xem Links; cho các cổng thành viên cùng các mạng).
4. **Switch:** model, hệ điều hành, IP quản lý, và theo từng cổng: thiết bị kết nối, tốc độ đã đàm phán, VLAN untagged, các VLAN tagged. (RouterOS: `/interface ethernet monitor [find] once`, `/interface bridge vlan print`.)
5. **Mạng:** tên, subnet, chính sách một dòng, và VLAN ID nếu nó là một VLAN (nhiều lab chỉ có một LAN thường). Màu sắc: giữ của ví dụ trừ khi họ muốn màu khác.
6. **Các thiết bị khác:** workstation, KVM, access point (SSID → VLAN), bộ điều phối IoT, hộp NAS, Raspberry Pi, điện thoại và các client đáng hiển thị, UPS, bất cứ thứ gì có dây cáp. Các dịch vụ cloud và off-site (VPS, nhà cung cấp DNS, backup off-site) trở thành thiết bị `cloud`.
7. **Server và lưu trữ:** hypervisor + phiên bản, CPU, RAM, GPU, NIC, các đĩa và thứ gì được passthrough cho VM nào; các pool lưu trữ và dataset hoặc share của chúng (trên một NAS, một VM TrueNAS…), và cho mỗi pool các đĩa của nó (theo từng vdev: data, special, log hoặc cache, layout như RAIDZ1 hoặc mirror, bao nhiêu đĩa loại nào và model nào) và mức đầy của nó (phần trăm đã dùng, trống, khả dụng) (→ `pool`); host hoặc container nào mount share nào (→ một `flow` từ host tới pool, các share làm nhãn). Có cluster nào không (Proxmox, k3s, Swarm): host hoặc VM nào là node của nó, và các namespace hoặc stack của nó (→ một thiết bị `cluster` với `members`)?
8. **Các mục:** mọi VM/container, và các app và container trên các hộp NAS, Pi và router: ID, IP, VLAN, thứ gì chạy trong nó; nhiều app trong một VM hoặc container (thường là Docker) trở thành một mục với một hàng cho mỗi app. App nào là công khai (`host` + `exposure: public`), chỉ LAN (`exposure: local`), hoặc không có web UI (`internal`)?
9. **Truy cập từ xa và phơi bày:** họ vào từ bên ngoài bằng cách nào: Tailscale hoặc ZeroTier (host nào → một mạng overlay và `overlays`), WireGuard hoặc VPN khác (→ một liên kết `tunnel` tới VPS hoặc site bên kia), port forward (→ các liên kết `flow` từ node internet, nhãn `443/tcp`), một reverse proxy trên VPS hoặc một tunnel Cloudflare (→ các flow internet → proxy hoặc `cloudflared` → app)? App nào công khai, app nào chỉ LAN/VPN? Backup và các bản sao off-site (→ các flow từ thứ được sao chép tới nơi nó đi đến)?
10. **Nguồn điện và Wi-Fi:** có UPS hoặc PDU không, mỗi ổ cắm cấp nguồn cho cái gì (→ các liên kết `power`, ổ cắm làm nhãn), và nó có báo hiệu một host qua USB để tắt không (→ một liên kết `console`)? Thiết bị nào dùng Wi-Fi, trên SSID nào (→ các liên kết `wireless` từ access point hoặc router), và một access point hoặc host có đến mạng qua Wi-Fi hoặc mesh thay vì cáp không?
11. **Vị trí (tuỳ chọn):** nhiều hơn một site, các phòng, các tủ rack? Chúng trở thành các khu vực người dùng vẽ trong trình soạn thảo; trong lúc đó vị trí trong rack đi vào `fields`.
12. **Tài liệu (tuỳ chọn):** liên kết web UI, số serial, ngày mua và ngày hết bảo hành, nơi thông tin đăng nhập được giữ (không bao giờ là chính thông tin đăng nhập) → `url`, `fields`, `notes`, `tags`. Dữ kiện nào nên hiển thị trên thẻ?

Các lệnh chỉ-đọc hữu ích nếu bạn có quyền truy cập (hỏi trước): Proxmox `pct list`, `qm list`, `pct config <id>`; `docker ps`; `ip -br a`; `lspci`; `lsblk -o NAME,MODEL,SIZE`; ZFS `zpool list`, `zpool status`.

## Quy tắc thiết kế (mặc định của công cụ)

- Độ rộng nét = tốc độ liên kết đã đàm phán; trunk màu trắng với lõi đậm; liên kết access theo màu VLAN.
- Chỉ cáp mạng mới dày và liền; chấm chấm = tunnel / qua internet; chấm tròn = Wi-Fi; đứt nét xám = console; mỏng màu vàng với phích cắm = nguồn; mỏng với mũi tên = flow.
- Viền thẻ = màu VLAN của thiết bị; các thiết bị trên một trunk (tường lửa, switch, hypervisor, các AP có nhiều SSID) nhận `trunk: true`.
- Thiết bị vật lý: tab = `name · type`; thân = icon, model (hoặc không gì cho máy tự lắp), IP · hostname, hệ điều hành + phiên bản.
- Ô phần cứng: `label` = loại (CPU, MEMORY, SSD, …), `value` = linh kiện, `sub` = chi tiết hoặc `passthrough → <VM>`.
- Chỉ các cổng được forward từ internet mới đáng nhắc; không nhắc cổng API nội bộ.
- Giữ văn bản rõ ràng và ngắn gọn.

## Trước khi họ chia sẻ

Xuất với "Redact private details" bật (mặc định): nó thay thế domain, tên SSID và địa chỉ IP công khai (một địa chỉ WAN hoặc VPS) và bỏ qua các trường hiển thị trên thẻ; bản xuất CSV và Markdown của inventory cũng bỏ qua ghi chú và liên kết. Kiểm tra rằng domain trong tab Project là domain thật của họ (để nó được thay thế) và mọi SSID đều có tên đã ẩn.
