# CLAUDE.md – building a homelab diagram with this tool

homelab-diagram is a browser editor for homelab network diagrams. A diagram is a JSON project file (`.homelab.json`) described by [`schema/homelab-diagram.schema.json`](schema/homelab-diagram.schema.json). You help the user describe **their** lab: interview them, write the project file, and let them open it in the editor to fine-tune it by drag and drop. With the homelab-diagram tools you build it live in their editor tab instead (see [below](#if-the-homelab-diagram-tools-are-available)).

Two complete examples show the format; use them as the reference, not as the user's data:

- `examples/small-lab.homelab.json`: one plain network behind an ISP router with Wi-Fi (a FRITZ!Box), an unmanaged switch, a Pi with Pi-hole, WireGuard and Home Assistant, a NAS with Docker containers and a storage pool, phones and a laptop on Wi-Fi, a UPS, a VPS running the reverse proxy over WireGuard, an off-site backup.
- `examples/example.homelab.json`: VLANs, a fibre ONT, pfSense, a managed switch with tagged ports, an access point with three SSIDs, a PiKVM, a Synology NAS with a pool, a Proxmox host with hardware, VMs and a zone of containers, a UPS, a port forward.

Both have positions only because they have an area (see Places); a file you write leaves positions out.

If the user has an `inventory.yaml` from the old Python tool, they can open it in the editor directly: Open converts it, turns its port forwards, media pipeline, backups, mounts and Wi-Fi hosts into links where they name something in the file, and lists what it kept as notes or could not carry over. Refine the result instead of interviewing from scratch.

If the user has a **device list** (a script's output, DHCP leases, a spreadsheet), they can import it in the editor (**Inventory → Import device list…**): a CSV with a header row, or a JSON list of objects, with the columns `id`, `name`, `ip` (or `address`), `dhcp` (yes/no; `DHCP` as the `ip` means yes), `mac`, `parent`, `medium`, `network` (name, key or VLAN number) and `kind` (or `role`: `server`, `nas`, `ap`, `switch`, `router`, `pi`, `phone`, `vps`… or `vm`, `ct`, `docker`, `app`, `pool` for items). `parent` is the device the row is connected to (upstream: the switch, access point or router), as another row's `id` or name (in any order) or a card's name; `medium` says how: `ethernet` = a cable from the parent (free or added ports), `wifi` = Wi-Fi from it, `vpn` = a member of the row's network when that is an overlay network, else a tunnel to the parent, `powerline` (or `dlan`) = a powerline link from the parent (both must be devices), `bluetooth`, `zigbee` or another radio = a wireless link named after it, and the key or name of one of the project's link types (checked first) = a link of that type. A row runs *inside* its parent (an item there) only when it has no medium, the medium is `virtual`, or its kind is an item type. `vendor` + `model`, `version` (field Firmware), `available_version` (field Update available), `os`, `url`, `notes`, `tags` are read too and any other column becomes a field. Rows update the card they match (by name, then IP, then MAC) and add the rest. Writing such a list can be quicker than writing the project file for a lab with many clients.

The editor's **Inventory** view lists every device and item with IP, network, host and tags, and its **Problems** (broken references, duplicate IPs, IPs outside their network's subnet). After the user opens your file, ask them to check it there.

Start by telling the user briefly how this works (interview → project file → open in the editor → adjust; with the tools: interview → cards appear in their tab → adjust), then begin the interview. Don't ask everything at once.

## Developing the tool itself

If the task is changing the editor rather than making a diagram, see [CONTRIBUTING.md](CONTRIBUTING.md) (code layout, setup, translations). Rules for that work:

- Every change to a project goes through a command in `src/HomelabDiagram.Core/Commands/` (UI, file import and the MCP tools share them; that's what gives undo/redo).
- The MCP tools (`src/HomelabDiagram.Core/Mcp/`) never change the project themselves: a changing tool returns one `Batch` named with an `N("Assistant: …")` label, which the tab dispatches (`App/Services/McpBridge.cs`), so each call is one undo step. Tool and argument names follow the project file; descriptions are English, for the model.
- The renderer in `src/HomelabDiagram.Core/Rendering/` draws both the canvas and the export. Colours come from `Themes/dark.json` only.
- Text widths come from `Text/font-metrics.json` (`tools/make-fonts.sh`), never from the browser.
- Editor UI (not the diagram): 4/8 px spacing, type scale 12/14/16/20/32, one primary button per view, labels above inputs, hover/focus-visible/active states, helpful empty states.
- Every visible text is localizable: `L["English text"]` in components (values as `L["{0} items", n]`), `N("…")` to mark texts in static lists, `Err("no port {0}", name)` when a command refuses something a user can meet (`Misuse($"…")`, English only, when just a script or assistant can cause it), `Ctx.L("…")` for built-in diagram texts in Core. `Strings.resx` is generated: `UPDATE_STRINGS=1 dotnet test` (a test fails when it is out of date).
- Translations (`Strings.<lang>.resx`): before translating a text, look up where it is used, and reuse the file's terms for the same thing. Don't reword existing translations unless the English changed or they are clearly wrong.
- Project files carry `schemaVersion`. Adding optional fields needs no version change. When the structure changes incompatibly (rename, move, split a field), bump `Project.CurrentSchemaVersion` and add a step in `Model/ProjectMigrations.cs` that converts the previous version, with a test using an old file.
- `dotnet test`; after model changes regenerate both schemas (project file and template file): `UPDATE_SCHEMA=1 dotnet test`.
- The built-in templates (palette, the panel's Type, Change type) are data: `src/HomelabDiagram.Core/Templates/builtin.templates.json`. Their names, groups and descriptions are English keys for `Strings.resx`; keep their ids (cards store them in `template`). A device template's `hide` lists the panel sections that kind doesn't need (keys: `model`, `address`, `connections`, `ports`, `wifi`, `hardware`, `services`, `members`, `items`; hidden, never forbidden: a section with content always shows); a place template's `place` is its kind.
- Run locally: `dotnet run --project src/HomelabDiagram.Server -- --port 4799 --no-browser`.

## The project file

```jsonc
{
  "schemaVersion": 3,
  "meta": { "title": "My Homelab", "labels": ["Home network"], "domain": "example.com", "localDomain": "lan" }, /* localDomain: optional, what local names end with; default "internal". More public domains: "otherDomains": ["router.dyndns.org"] */
  "redaction": { "domain": true, "domainPlaceholder": "redacted.com", "ssidNames": true, "fields": true, "publicIps": true },
  "vlans": [
    { "id": "lan", "name": "LAN", "subnet": "192.168.1.0/24", "color": "#58a6ff", "note": "trusted", "dhcp": true },
    { "id": "20", "tag": "VLAN 20", "name": "DMZ", "subnet": "10.0.20.0/24", "color": "#f0883e" },
    { "id": "ts", "tag": "tailnet", "name": "Tailscale", "subnet": "100.64.0.0/10", "color": "#39c5cf", "overlay": true }
  ],
  "themeColors": { "background": "#0b0f15" },
  "nodes": [ /* flat list, see below */ ],
  "links": [ /* cables, power, Wi-Fi, tunnels, flows, see below */ ],
  "linkTypes": [ /* optional: the user's own kinds of link, see Links */ ],
  "portTypes": [ /* optional: the user's own kinds of port with a picture, see Ports */ ],
  "ssids": [ { "id": "home", "name": "Smith Family", "redactedName": "Home", "vlan": "lan" } ], /* optional: the Wi-Fi names, see below */
  "hiddenLayers": ["flow"],   /* optional: kinds of links not drawn */
  "hiddenLinkTypes": ["audio"] /* optional: link types not drawn */
}
```

**Nodes** are a flat list. Each has `kind` and a unique `id` (short and readable: `switch`, `hydra`, `ct-200`). Nesting uses `parent`; the order of siblings in the list is their order on screen. Any device can hold items and zones: Docker on the NAS, apps on a Pi, containers on the router.

| kind | where | what |
|---|---|---|
| `title`, `vlanTable`, `legend` | top level | panels; content comes from `meta` and `vlans` |
| `internet` | top level | the cloud; `note`, `down`, `up`, `ports` (e.g. `[{"id":"wan"}]`) |
| `device` | top level | every box with its own hardware, and hosts you rent. `role` (how the editor arranges and links it; "Arranged as" in the panel): `isp`, `firewall`, `switch`, `ap`, `server`, `nas`, `workstation`, `kvm`, `iot`, `cloud` (VPS, off-site service; placed right of the internet, a cloud in the tab), `cluster` (see below), `ups`, `pdu`, `other`. Fields: `name`, `type` (tab text), `model`, `ip` (the address alone), `dhcp: true` (gets its address by DHCP; add `ip` only for a reserved or known address, never the text "DHCP"), `interfaces` (its other addresses, see below), `host` (public, shown as host.domain; a full name under another domain ends with a dot: `"router.dyndns.org."`, shown as it is), `internal` (the local name, shown with `meta.localDomain`: name.internal by default), `os`, `config`, `icons`, `vlan` or `trunk: true`, `ports`, `showPortRow` (switch/router style jacks; a port's `side: "bottom"` puts its jack at the bottom of the card, under the hardware and services: a firewall's LAN ports cabled down to the switch), `portRows` (`2`: the port row in two rows, for a 24- or 48-port switch) with `portOrder` (`columns`, the default: 1 above 2, odd ports on top; `rows`: the first half on top, 1–24 above 25–48; each run of one port type, such as the SFP ports at the end, fills its own columns) and `portRowSides` (`true`: links from the upper row leave the card at the top, links from the lower row at the bottom, so each shows its row; a link to a card on the other side goes around the card, so set it only when the user asks), `hardware`, `services`, `serviceColumns` (1–4: how many services side by side, 1 = one below the other; left out = up to 3), `itemsAt` (where its zones and items go: left out = beside the hardware and services; `belowServices` = under the services, hardware a column on the left; `below` = under both), `ssids`, `overlays` (see Networks), `members` (clusters). `template` (the built-in template it was made from, its Type in the panel: `switch`, `sbc`, `ups`…) and `hide` (panel sections it hides) are set by the editor when a type is picked: leave them out, the editor tells the type from `role` and `type` |
| `note`, `area` | top level | free text (`text`); a labelled frame behind cards for a place: a room, a rack, a remote site, a cloud provider (`name`, `place`: `room`, `rack`, `site`, `provider` or `other`, `note`, `w`, `h`, `dashed`) |
| `card` | top level | a card of the user's own for what the network's cards don't show (see Cards): `name` (the title), `note` (the line under it), `text`, `rows`, `footer`, `direction`; its boxes are items with the card as `parent` |
| `zone` | inside a device | bordered area such as the DMZ, "Docker" or "Storage": `name`, `vlan`, `note`, `columns` |
| `group` | inside a zone | optional heading with chips: `name`, `column` (0-based) |
| `item` | inside a device (wide card), a zone (chip, set `column`), a group (chip) or an item | anything with its own name, address or ID: VM, container, app, pod, storage pool, share, Zigbee device. `name`, `type` (short text up to 16 characters: `CT`, `VM`, `DOCKER`, `APP`, `POD`, `POOL`, `SHARE`, `ZB`…), `ref` (the ID where it runs, text: a VMID `"200"` or a name; shown after the type as "CT 200"), `ip` (`.49` inside a zone), `dhcp` (as on a device), `vlan` (only when it differs from the zone's), `icons`, `note`, `host` + `exposure` (`public` / `local` = LAN/VPN only), `internal`, `docker` (badge: runs its apps in Docker), `clusterNode`, `rows` (one row per app, dataset or share: `icon`, `name`, `host` or `note`), `interfaces`, `overlays`, `pool` (a storage pool's disks and how full it is, see below), `columns` (1–4, for the items inside it on a wide card). An item holds items one level deep: a TrueNAS VM its pools, a Docker VM its containers; it is drawn as a bigger card with them inside. No zones or groups inside an item, no item inside an item inside an item, and nothing inside a pool, share or Zigbee/Thread device (they hold data: rows) |

**Which role?** The ISP's box is `isp`, also when it is the only router and sends the Wi-Fi (FRITZ!Box, Speedport, Livebox): give it its LAN ports, `ssids` and `services` (DHCP, its firewall). A router or firewall of your own behind it is `firewall`. A Raspberry Pi or mini PC that serves something is `server` (`type: "Raspberry Pi"`); desktops and laptops are `workstation`; phones, tablets, printers, TVs and cameras are `other` (`type` says what: `phone`, `printer`). A Zigbee or Thread coordinator with its own address is `iot`; a USB stick is a hardware tile on its host (`label: "ZIGBEE"`, `sub: "14 devices"`). Leave `vlan` off devices that are in none of the user's networks (a VPS, an off-site service).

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

An SSID has `name` (the real one), `redactedName` (shown in redacted exports) and `vlan`, or `vlans` when one SSID carries several networks. The SSIDs are defined once, in the project's `ssids`, each with an `id` as well; a device lists the ones it broadcasts: `"ssids": [ { "id": "home" } ]`. Name and network come from the project's list, and the editor writes them into the device's entry too. A device's entry with a `name` and no `id`, as above, also works: the editor adds it to the list on open, once per name and network. A hardware tile and a service each have `icon`, a short `label` or `name`, and `value`/`sub` or `note`; they are drawn in the order of their list (the user can drag them into another order). `ip` is the address where the card is reached. Its other addresses go into `interfaces`, on devices and items alike, one line each on the card: a second network card, a firewall's VLAN interfaces, a management port (BMC), a WireGuard address. Each has `name` (`eth1`, `igc1.20`, `wg0`), `ip` (the address alone) and/or `dhcp: true`, `vlan` (the network's `id`: its colour) and `internal` (a local name of its own): `"interfaces": [ { "name": "eth1", "ip": "10.0.20.5", "vlan": "20" } ]`. Don't repeat the main address there. An interface isn't tied to a port: give both the same name.

**Clusters** (Proxmox, k3s, Docker Swarm, Ceph): a `device` with `role: "cluster"` and `members`, the ids of its nodes (devices, or VM items for a k3s cluster on VMs). Its card is dashed, lists the nodes in a NODES line and has no ports or hardware; put what runs on the cluster inside it, a zone per namespace or stack and an item per workload (`type: "POD"`, `"CT"`, `"DOCKER"`). The nodes keep their own cards and items.

```jsonc
{ "kind": "device", "id": "k3s", "role": "cluster", "type": "k3s", "name": "k3s", "icons": ["glyph-cluster"], "members": ["vm-k3s-1", "vm-k3s-2"] },
{ "kind": "zone", "id": "k3s-default", "parent": "k3s", "name": "default", "columns": 3 },
{ "kind": "item", "id": "pod-web", "parent": "k3s-default", "type": "POD", "name": "web" }
```

**Places** (rooms, racks, sites, cloud providers) are `area` nodes. A card is in an area when its middle is inside the frame, so an area only means something with positions: leave areas out of a file you write, note in a card's `fields` where it is (`Rack position`), and suggest the user adds the areas in the editor (palette → Places: Room, Rack, Site, Cloud provider), where dragging an area moves its content and the inventory shows each card's location ("Basement / Rack 1"; with the kind of place where the name doesn't say it: "Garage (Rack)"). An area's `place` is what it is; the panel's Type changes it (and the border: solid for a rack), never the name or size. Without `place` the editor tells it from the name ("Rack 2") or a solid border. A second site (parents' house, office) has its own ISP box and firewall, cabled to a second port of the internet node, with a `tunnel` link between the two firewalls.

**Cards** of the user's own hold what the network's cards don't show: the port forwards ("Open to the internet"), a media pipeline, where the backups go, a checklist. A `card` has `name` (title), `note` (a line under it), `text` (free text, line breaks kept), `rows` (a table: `key` in monospace such as the port, `name`, `note`, `icon`, `badges` such as `["TCP", "UDP"]`) and `footer`. Boxes with arrows between them (who connects to whom, and why) are items with the card as `parent`: `name`, `type`, `ref`, `note`, `icons`, `rows`, `vlan` (its colour), `border` (`dashed`, or `dotted` for what is outside the lab: the users, the indexer sites) and `of` (the id of the device or item it stands for: it shows that one's name, icons, type and note where it leaves them out, so a box with only `of` follows the real container); each arrow is a `flow` link between two boxes, `label` = why. Leave `cell` out (the editor lays the boxes out along the arrows, `direction` `down` or `right`, and the user drags them). Boxes are not in the inventory. A port forward still gets its `flow` from the internet to the app as well; give the card only when the user wants the list.

```jsonc
{ "kind": "card", "id": "forwards", "name": "Open to the internet", "note": "port forwards on OPNsense",
  "rows": [ { "key": "80, 443", "name": "Traefik", "note": "every *.example.com site", "badges": ["TCP", "UDP"] },
            { "key": "51820", "name": "WireGuard", "note": "remote access", "badges": ["UDP"] } ] },
{ "kind": "card", "id": "media", "name": "Media pipeline", "note": "arrow = who opens the connection" },
{ "kind": "item", "id": "media-users", "parent": "media", "name": "users", "note": "browser · TV app", "border": "dotted" },
{ "kind": "item", "id": "media-seerr", "parent": "media", "name": "", "of": "ct-seerr" },
{ "kind": "item", "id": "media-arrs", "parent": "media", "name": "*arr apps", "type": "CT", "ref": "154",
  "rows": [ { "icon": "sonarr", "name": "Sonarr" }, { "icon": "radarr", "name": "Radarr" } ] }
/* links: { "kind": "flow", "a": { "node": "media-users" }, "b": { "node": "media-seerr" }, "label": "request" }, … */
```

**Service or item?** A *service* is a function of the box itself (DNS, DHCP, VPN server, IDS on the firewall): put it in the device's `services`. An *item* has its own name, address or ID (a container, an app, a VM, a pool): make it an `item`. Several apps in one VM or container stay one item with a row each; give an app its own item when it needs its own address or exposure, or when a link should end on it (a reverse proxy on a VPS, an app a port is forwarded to). Its web UI goes into the item's or device's `url`; services have none. Storage is an item too: `type: "POOL"`, in a zone named "Storage" on the NAS, or inside the TrueNAS VM that runs it (see below), with `rows` = datasets or shares (`note`: `SMB`, `NFS`…). Its disks and how full it is go into `pool`, and the pool is drawn with a usage bar (orange from 85 %, or the pool's own `warnPercent`) and a drawing per disk, grouped by vdev: `usedPercent` (0–100), `free` and `usable` (text: `"12.4 TB"`), and `vdevs`, one per vdev or disk group, each with `role` (`data`, `special`, `log`, `cache`, `spare`), `layout` (`RAIDZ1`, `RAIDZ2`, `mirror`, `stripe`, `single disk`, `SHR`, `RAID5`…), `disk` (`hdd`, `ssd` or `nvme`), `count`, `model` (one disk's model; shown as "4× WD Red Plus 12 TB", list mixed models with ` + `) and `note` (leave it out: the layout says how many disks may fail). The summary after the name ("4 HDD + 2 NVMe") is counted from the disks; `layout` on the pool replaces it. A pool without `pool` is a plain card with its `note` ("RAIDZ1 · 4 × 8 TB"). A pool of a TrueNAS (or other storage) VM goes inside that VM, with `parent` = the VM's id; a note too long for the VM's header is drawn under its pools:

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

Older files still open: the editor converts them and saves format 3 (format 1 had `"kind": "guest"` with `guestKind`, `vmid`, `apps`; format 2 had `cables` with `style`).

**Device shortcuts** are optional. Set `connections` only for services the user asks for. For example, `"connections":[{"protocol":"ssh","username":"admin"},{"protocol":"https","name":"Console","port":8443,"path":"/ui"}]`. Protocols are `ssh`, `https`, `http`, `rdp`, `vnc`, `telnet`. Each entry can override the device address with `host` and the standard port with `port`. Otherwise the editor tries the IP, local name and public host in order. Use `username` only for SSH and `path` only for web links. Keep credentials out of project files. Setting the list replaces all shortcuts, so preserve existing entries when adding one. The saved `url` is independent.

**Notes and details on any node** (all optional, all kinds): `notes` (free text for the owner, never drawn), `url` (web UI or docs, `http://` or `https://`), `tags` (words to find it by, e.g. `["backup", "critical"]`), `fields` (at most 30 named facts: `{ "name": "Serial", "value": "2130QWR123" }`; add `"show": true` to draw `name: value` under the OS line of a device card). Serials, MAC addresses, purchase and warranty dates, rack positions and *where* the credentials are kept go here, not into `config` or `note`, which stay the one line shown on the card. Redacted exports leave shown fields out while `redaction.fields` is true (the default).

```jsonc
{ "kind": "device", "id": "nas", "name": "vault", "role": "nas", /* … */
  "url": "https://vault.lan:5001", "tags": ["backup", "critical"],
  "notes": "Admin login is in Vaultwarden → Homelab.",
  "fields": [ { "name": "Serial", "value": "2130QWR123" }, { "name": "Warranty until", "value": "2027-03", "show": true } ] }
```

**Networks** live in `vlans` (the key is kept for compatibility). A network is a VLAN when its `tag` is `VLAN <id>`; leave `tag` out (or use a label such as `WireGuard`) for a plain network without tagging. `"dhcp": true` when a DHCP server hands out addresses in it (shown in the network table; left out = not stated; it doesn't switch DHCP on for the devices). Ports, devices, zones, items and links refer to networks by `id`.

**Overlay networks** (Tailscale, ZeroTier, NetBird, Headscale): a network with `"overlay": true`. Devices and items join it with `"overlays": ["ts"]` instead of a cable; each member shows a small dot in the network's colour (devices at the end of the tab, items after the name), and the network table counts the members. Don't draw a tunnel to every member.

**Links** connect two nodes; direction is `a` → `b`. An end is `{ "node": "…" }` plus `"port"` where there is one. `label` is optional on every kind.

| kind | ends | looks | use it for |
|---|---|---|---|
| `cable` (default) | a port at both ends (devices, internet); a port takes one link | width = `speed` (`10G`, `5G`, `2.5G`, `1G`, `100M`), trunk or network colour | network cables. VLANs are set on the ports: any tagged VLAN on either end makes it a trunk; otherwise it takes the untagged VLAN's colour. Link aggregation (LACP, a LAG, a bond): one cable per member port, each with the same `bond` (e.g. `"LACP"`, `"lagg0"`); drawn as one bundle with a ring across it and one label, `LACP · 2 × 2.5G`; a hand-made route of the bond is kept on its first cable |
| `console` | any card, port optional | dashed grey, or the look of its `type` | KVM (HDMI + USB), serial, the USB signal cable from a UPS to the host it shuts down (`label`: `"USB"`); with `type`, a link of one of the project's link types |
| `tunnel` | any card or item, port optional | dotted, `vlan` gives the colour | WireGuard to a VPS, site-to-site VPN, and the line from the internet to the ISP box (from the internet's port to the box's DSL, fibre or cable port, `label`: `"VDSL"`) |
| `wireless` | any card or item | round dots, `vlan` gives the colour | Wi-Fi clients and wireless uplinks, from the access point (or router with Wi-Fi); `label` = the SSID |
| `powerline` | any device, port optional | dash-dot, `vlan` gives the colour | network over the mains wiring (PLC, dLAN, HomePlug): between two powerline adapters, each a card of its own (`role: "other"`, `type: "powerline adapter"`, `showPortRow: true`, one port `eth0` cabled to the router or device beside it), or, without adapter cards, between the two devices they join; `label` = the rate (`"600 Mbit/s"`), `vlan` = the network it carries |
| `power` | any device (not the internet, not a zone or item) | thin line, plug at `b` | UPS or PDU (`a`) feeding a device (`b`); for numbered jacks set `showPowerRow: true` and `outletCount` (1–48, default 8) on the supply and use e.g. `"a": {"node": "ups", "outlet": 2}`. Otherwise the outlet can go in `label`. |
| `flow` | any card, zone or item | thin line, arrow at `b` | port forwards from the internet (`label`: `"443/tcp"`), a Cloudflare tunnel (internet → `cloudflared` → reverse proxy → app), a reverse proxy to its apps (`label`: the host name), backups (from what is copied, often the pool, to where the copy goes), mounts (from the host or container to the pool, `label`: the shares), an app using a database |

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

A VPS that runs the reverse proxy for apps at home: the VPS is a `cloud` device with the proxy as an item inside it; a `tunnel` from the home host that runs WireGuard to the VPS (`label`: `"WireGuard"`, `vlan`: the WireGuard network); flows internet → proxy (`443/tcp`) and proxy → each app (`photos`, `vault`). The same shape with `cloudflared` for a Cloudflare tunnel, without the forward.

**Link types** are the user's own kinds of link (HDMI, USB, audio, a fieldbus), defined once in the project's `linkTypes` and drawn in their look: `id` (the key), `name` (in the menus, the legend and Layers), `color`, `pattern` (`solid`, `dashed`, `longDash`, `dotted`, `dashDot`), `width` (1–2.2) and the mark at each end, `start` and `end` (`none`, `arrow`, `dot`, `plug`). A link of a type is a `console` link with `"type": "<key>"`, so older versions draw it as a console link. Make one when the user names a connection the built-in kinds don't cover and they want it told apart in the legend; for a one-off, a console link with a `label` is enough. The user shares link and port types as one template file (Project tab → Share link and port types → Export to file…) and adds others' with Import.

```jsonc
"linkTypes": [ { "id": "hdmi", "name": "HDMI", "color": "#c678dd", "pattern": "solid", "width": 2, "end": "arrow" } ],
"links": [ { "id": "pc-monitor", "kind": "console", "type": "hdmi", "a": { "node": "pc" }, "b": { "node": "monitor" }, "label": "DP 1.4" } ]
```

Links into a zone or an item are drawn over the cards. Links of one kind (and link type) from one node with the same `label` and `vlan` (Wi-Fi to three clients on one SSID) are drawn as one line that fans out, with the label once: give each its own label only when they differ (power outlets). Leave the route out (`waypoints`, `side`, `at`): the editor routes every link, and the user can drag it into shape. The same for `labelAt`, where the user dragged a link's label along its line (the share of the line from `a`, 0–1; a bond's ring and label are on its first cable). `hiddenLayers` lists kinds that are not drawn (on the canvas and in exports), `hiddenLinkTypes` the keys of link types that are not drawn.

**Legend:** by default it shows a row for every line style, speed and label the diagram uses. `rows` (e.g. `["trunk","access","speed"]`; `logical` is the tunnel row, also `wireless`, `powerline`, `power`, `flow`, `overlay`, and `type:<key>` for a link type) picks rows by hand, `labels` replaces their text.

**Colours:** `themeColors` replaces colours of the dark theme by key (`background`, `panel`, `text`, `link`, `trunk`, …, see the schema); network colours are on the networks.

**Power outlet groups** are optional on a UPS or PDU with `showPowerRow`: `"outletGroups": [{"title": "Battery backup", "first": 1, "last": 4}, {"title": "Surge only", "first": 5, "last": 8}]`. Ranges are inclusive and cannot overlap. Outlets outside the ranges stay ungrouped.

**Ports** (`id`, `label`, `type`: `rj45`/`sfp`/`coax`/`other`, `portType`, `untagged`, `tagged`, `short`) belong to devices and the internet node, for cables. Don't invent ports for a VPN, power or Wi-Fi: those links end on the card.

**Port types** are the user's own kinds of port with a picture (HDMI, USB-C, an audio jack), defined in the project's `portTypes`: `id`, `name`, `width` (`narrow` 44 px, `normal` 48 px like RJ45, `wide` 60 px like SFP), `svg` (the opening as an SVG document, fitted into the jack; `currentColor` takes the theme's colour for openings) and `link` (what a link from such a port is: left out = a network cable; else a console link of the link type with that key, `"console"` for a plain one). A port of a type has `"portType": "<key>"` and `"type": "other"` (what older versions draw). Its links are console links port to port, drawn like cables (the jack's frame takes the link type's colour), or to a card without such a port. The editor ships no pictures: only use port types the project already has, or that the user gives you an SVG for; else leave ports out and link to the card.

**Locks:** `"locked": true` on a top-level node keeps it in place in the editor (no dragging, resizing, arranging; its name still selects it). Leave it out of a file you write; the user locks what they have placed.

**Positions:** leave `x`/`y` out. The editor arranges unplaced nodes on open (panels left, then internet with the cloud hosts to its right → ISP box → firewall → switch → devices → servers → clusters → UPS / PDU; a device whose links are all Wi-Fi goes right of its access point; cards of your own in a column right of the network), and the user drags from there. Only top-level nodes ever have positions.

**Icons:** names from [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) (`proxmox`, `jellyfin`, `opnsense`, `mikrotik-light`, `avm-fritzbox`, `raspberry-pi`, … use the `-light` variant for dark logos). The editor downloads them on open. The collection renames and drops icons (there is no `home-assistant`, `plex`, `immich` or `tp-link` any more: `home-assistant-alt`, `plex-alt-light`); if you can fetch <https://cdn.jsdelivr.net/gh/homarr-labs/dashboard-icons/tree.json>, check the names against its `svg` list, otherwise use a glyph when unsure. A name it doesn't have shows the first letter of the name on the card, and the user picks another icon in the editor. Names starting with `custom-` are the user's own images, embedded in the file's `icons`: keep them (and that map) when you rewrite a file. Built-in glyphs: `glyph-cpu`, `glyph-ram`, `glyph-gpu`, `glyph-nic`, `glyph-ssd`, `glyph-hdd`, `glyph-pool`, `glyph-shield`, `glyph-dhcp`, `glyph-block`, `glyph-antenna`, `glyph-router`, `glyph-switch`, `glyph-server`, `glyph-desktop`, `glyph-sbc`, `glyph-phone`, `glyph-cloud`, `glyph-cluster`, `glyph-rack`, `glyph-site`, `glyph-ups`, `glyph-pdu`, `glyph-plug` (a powerline adapter), `glyph-container`, `glyph-docker`, `glyph-app`; and `homelab-diagram`, this editor's own logo (for its container in a diagram).

Check your file against the schema before handing it over, and make sure every `vlan`, `untagged`, `tagged`, `overlays`, `parent` and link end refers to something that exists (a link to a missing node or port is not drawn and an unknown VLAN shows grey; the editor's Inventory lists them under Problems, with duplicate IPs and IPs outside their subnet).

## If the homelab-diagram tools are available

If you have the `homelab-diagram` MCP tools (`get_overview`, `add_device`, `connect`…), the user's editor is running: build the diagram live in their open tab instead of writing a file. The interview is the same; the vocabulary is the project file's above.

- Call `get_overview` first. The first call asks **Allow an AI assistant?** in their tab: tell them to click **Allow**. If the tab already holds a diagram (their own from the autosave, or an example), ask whether to build on it or to start with **New diagram**; don't delete it card by card.
- Interview in the rounds below. After each round, add what you learned, in this order: networks (`set_network`); the edge: the internet (`add_device` with `template: "internet"`), the ISP box `connected_to` it, the firewall; switches; other devices (`add_device`, or `add_devices` for many in one step); what runs inside them (`add_node`: zones (a zone without a name is named after what its device runs: "Docker", "Containers"), then the items in them, then what runs in an item, such as a TrueNAS VM's pools, with the VM as `parent`); then the links not made yet (`connect`: Wi-Fi, tunnels, powerline, power, flows, a bond's other cables; a link of one of the project's link types with `type`, after adding the type with `apply_commands` `addLinkType`). Title, labels, domain and redaction (round 1) go in with `apply_commands` (`setMeta`, `setRedaction`). A card (port forwards, a pipeline) last: `add_node` with `kind: "card"` (template `port-forwards` starts the "Open to the internet" card), its boxes with `add_node` `kind: "item"` and the card as `parent` (`of` in props for a box that stands for a container), then `connect` box to box.
- Give a device its upstream device in `connected_to` (and `medium`: `wifi`, `vpn`… when it isn't a cable; a phone or laptop on the router's or access point's Wi-Fi is `wifi`), so its cable or Wi-Fi comes with it. Pick its type with `template` (`list_templates`) rather than `role`; the rest goes into `props`, with the field names and values described above.
- Take ids from each result's `created` list, or look them up with `find`; never guess them. `update_node` replaces a list whole (ports, services, rows): read the node with `get_node` first.
- After each round call `get_problems` and fix what you caused (each change also reports its `new_problems`).
- Call `render` at milestones, for a few cards (`ids`), not the whole diagram after every change: images cost many tokens, and the user sees the tab. Ask them to look at it and say what is wrong.
- Leave positions to the editor: it places new cards and routes every link, and the user drags them into shape. When they ask for a certain layout ("the NAS left of the switch"), `place_cards` puts cards at a position. Never set sizes. Places work live, unlike in a file: `add_node` with `kind: "area"` (template `room`, `rack` or `site`), then `move_node` each card into it (the area's content is laid out again in tiers and its frame fitted round it). When the places are done, or when `render` shows big gaps or crowded cards, call `arrange` (the whole diagram, or one `area`): the editor's Arrange, one undo step; links whose cards moved lose their hand-made routes.
- A link that `render` shows through a card or on top of another, and that `arrange` doesn't fix: `get_node` on the link gives its route and what it runs under or along, in diagram px (a card's `get_node` gives its bounds), and `route_link` sets its corners (and which edge each end touches) by hand; `reset: true` gives it back to the editor. Use it for that only, not to draw routes the editor would make anyway.
- Each call is one undo step in their tab ("Assistant: …"); `undo_last` takes back yours while it is still the last one. For bulk work use `add_devices` and `apply_commands` (ports, link details, many commands in one step).
- At the end, remind them to **Save file**, and go through "Before they share it" below.

Without the tools, write the project file as described above. If the user would rather watch the diagram being built, they can connect you: **Connect an assistant** in the editor's status bar (the download, Docker or `dotnet run`; not the online version), see the README.

## The interview

Ask in rounds of 3–6 questions, grouped by topic, and offer defaults. If the user has documentation (wiki, notes, NetBox) or you have shell access to their systems, offer to read that first and only ask for the gaps. **Only run read-only commands, and ask before touching any system.**

1. **Purpose & privacy:** who will see it? Real domain to hide? What do local names end with (`.internal`, `.lan`, `.home.arpa`… → `localDomain`)? Real SSID names (and what to show instead)? Title, and any labels under it (location, version…)?
2. **Internet edge:** connection type and speed (down/up), modem/router model and its ports, which port the firewall uses, bridge mode or double NAT.
3. **Firewall/router:** hardware (CPU, RAM, NICs), OS + version, management IP/hostname, its address in each network (→ `interfaces`), services (DNS, DHCP, VPN, IDS/IPS, …), LACP (which ports on both ends → one cable per pair with the same `bond`, see Links; give the member ports the same networks).
4. **Switch(es):** model, OS, management IP, and per port: connected device, negotiated speed, untagged VLAN, tagged VLANs. (RouterOS: `/interface ethernet monitor [find] once`, `/interface bridge vlan print`.)
5. **Networks:** name, subnet, one-line policy, the VLAN ID if it is a VLAN (many labs have just one plain LAN), and whether it has a DHCP server. Colours: keep the example's unless they want others.
6. **Other devices:** workstations, KVM, access points (SSIDs → VLANs), IoT coordinators, NAS boxes, Raspberry Pis, phones and clients worth showing, UPS, anything with a cable. Cloud and off-site services (VPS, DNS provider, off-site backup) become `cloud` devices.
7. **Server(s) and storage:** hypervisor + version, CPU, RAM, GPU, NICs, disks and what is passed through to which VM; storage pools and their datasets or shares (on a NAS, a TrueNAS VM…), and for each pool its disks (per vdev: data, special, log or cache, the layout such as RAIDZ1 or mirror, how many disks of which kind and model) and how full it is (percent used, free, usable) (→ `pool`); which hosts or containers mount which shares (→ a `flow` from the host to the pool, the shares as label). Any cluster (Proxmox, k3s, Swarm): which hosts or VMs are its nodes, and its namespaces or stacks (→ a `cluster` device with `members`)?
8. **Items:** every VM/container, and the apps and containers on NAS boxes, Pis and routers: ID, IP, VLAN, what runs in it; several apps in one VM or container (often Docker) become one item with a row per app. Which apps are public (`host` + `exposure: public`), LAN-only (`exposure: local`), or have no web UI (`internal`)?
9. **Remote access and exposure:** how do they get in from outside: Tailscale or ZeroTier (which hosts → an overlay network and `overlays`), WireGuard or another VPN (→ a `tunnel` link to the VPS or the other site), port forwards (→ `flow` links from the internet node, labelled `443/tcp`; and, if they want the list on the diagram, an "Open to the internet" `card` with a row each), a reverse proxy on a VPS or a Cloudflare tunnel (→ flows internet → proxy or `cloudflared` → app)? Which apps are public, which LAN/VPN only? Backups and off-site copies (→ flows from what is copied to where it goes)? A media pipeline or another chain of apps they want explained (who asks whom, and why) → a `card` with boxes and flows (see Cards).
10. **Power and Wi-Fi:** is there a UPS or PDU, what does each outlet feed (→ `power` links, the outlet as label), and does it signal a host by USB to shut down (→ a `console` link)? Which devices are on Wi-Fi, on which SSID (→ `wireless` links from the access point or router), and does an access point or host reach the network over Wi-Fi or mesh rather than a cable?
11. **Locations (optional):** more than one site, rooms, racks? They become areas the user draws in the editor; meanwhile rack positions go into `fields`.
12. **Documentation (optional):** web UI links, serials, purchase and warranty dates, where credentials are kept (never the credentials themselves) → `url`, `fields`, `notes`, `tags`. Which facts should be shown on the card?

Useful read-only commands if you have access (ask first): Proxmox `pct list`, `qm list`, `pct config <id>`; `docker ps`; `ip -br a`; `lspci`; `lsblk -o NAME,MODEL,SIZE`; ZFS `zpool list`, `zpool status`.

## Design rules (defaults of the tool)

- Line width = negotiated link speed; trunks white with a dark core; access links in the VLAN colour.
- Only network cables are thick and solid; dotted = tunnel / over the internet; round dots = Wi-Fi; dash-dot = powerline; dashed grey = console; thin yellow with a plug = power; thin with an arrow = flow.
- Card border = the device's VLAN colour; devices on a trunk (firewall, switch, hypervisor, APs with several SSIDs) get `trunk: true`.
- Physical devices: tab = `name · type`; body = icon, model (or nothing for self-built), IP · hostname, OS + version.
- Hardware tiles: `label` = type (CPU, MEMORY, SSD, …), `value` = the part, `sub` = details or `passthrough → <VM>`.
- Only ports forwarded from the internet are worth mentioning; no internal API ports.
- Keep text plain and short.

## Before they share it

Export with "Redact private details" on (the default): it replaces the domain, SSID names and public IP addresses (a WAN or VPS address) and leaves out the fields shown on cards; the inventory's CSV and Markdown export also leave out notes and links. Check that the domain in the Project tab is their real one (so it gets replaced) and that every SSID has a redacted name.
