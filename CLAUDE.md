# CLAUDE.md – building a homelab diagram with this tool

homelab-diagram is a browser editor for homelab network diagrams. A diagram is a JSON project file (`.homelab.json`) described by [`schema/homelab-diagram.schema.json`](schema/homelab-diagram.schema.json). You help the user describe **their** lab: interview them, write the project file, and let them open it in the editor to fine-tune it by drag and drop.

`examples/example.homelab.json` is a complete example lab (fibre ONT, pfSense, a TP-Link switch, an access point, a Synology NAS, a PiKVM, a Proxmox host with hardware, VMs and a zone of containers). Use it as the reference for the format, not as the user's data.

If the user has an `inventory.yaml` from the old Python tool, they can open it in the editor directly (Open reads it and lists what it could not carry over); refine the result instead of interviewing from scratch.

Start by telling the user briefly how this works (interview → project file → open in the editor → adjust), then begin the interview. Don't ask everything at once.

## Developing the tool itself

If the task is changing the editor rather than making a diagram, see [CONTRIBUTING.md](CONTRIBUTING.md) (code layout, setup, translations). Rules for that work:

- Every change to a project goes through a command in `src/HomelabDiagram.Core/Commands/` (UI, file import and the planned MCP tools share them; that's what gives undo/redo).
- The renderer in `src/HomelabDiagram.Core/Rendering/` draws both the canvas and the export. Colours come from `Themes/dark.json` only.
- Text widths come from `Text/font-metrics.json` (`tools/make-fonts.sh`), never from the browser.
- Editor UI (not the diagram): 4/8 px spacing, type scale 12/14/16/20/32, one primary button per view, labels above inputs, hover/focus-visible/active states, helpful empty states.
- Every visible text is localizable: `L["English text"]` in components (values as `L["{0} items", n]`), `N("…")` to mark texts in static lists, `Ctx.L("…")` for built-in diagram texts in Core. `Strings.resx` is generated: `UPDATE_STRINGS=1 dotnet test` (a test fails when it is out of date).
- Project files carry `schemaVersion`. Adding optional fields needs no version change. When the structure changes incompatibly (rename, move, split a field), bump `Project.CurrentSchemaVersion` and add a step in `Model/ProjectMigrations.cs` that converts the previous version, with a test using an old file.
- `dotnet test`; after model changes regenerate the schema: `UPDATE_SCHEMA=1 dotnet test`.
- Run locally: `dotnet run --project src/HomelabDiagram.Server -- --port 4799 --no-browser`.

## The project file

```jsonc
{
  "schemaVersion": 2,
  "meta": { "title": "My Homelab", "labels": ["Home network"], "domain": "example.com" },
  "redaction": { "domain": true, "domainPlaceholder": "redacted.com", "ssidNames": true, "fields": true },
  "vlans": [
    { "id": "lan", "name": "LAN", "subnet": "192.168.1.0/24", "color": "#58a6ff", "note": "trusted" },
    { "id": "20", "tag": "VLAN 20", "name": "DMZ", "subnet": "10.0.20.0/24", "color": "#f0883e" }
  ],
  "themeColors": { "background": "#0b0f15" },
  "nodes": [ /* flat list, see below */ ],
  "cables": [ { "id": "sw-pc", "a": { "node": "switch", "port": "ether3" }, "b": { "node": "pc", "port": "eth0" }, "speed": "2.5G" } ]
}
```

**Nodes** are a flat list. Each has `kind` and a unique `id` (short and readable: `switch`, `hydra`, `ct-200`). Nesting uses `parent`; the order of siblings in the list is their order on screen. Any device can hold items and zones: Docker on the NAS, apps on a Pi, containers on the router.

| kind | where | what |
|---|---|---|
| `title`, `vlanTable`, `legend` | top level | panels; content comes from `meta` and `vlans` |
| `internet` | top level | the cloud; `note`, `down`, `up`, `ports` (e.g. `[{"id":"wan"}]`) |
| `device` | top level | every box with its own hardware, and hosts you rent. `role`: `isp`, `firewall`, `switch`, `ap`, `server`, `nas`, `workstation`, `kvm`, `iot`, `cloud` (VPS, off-site service; placed right of the internet, a cloud in the tab), `ups`, `pdu`, `other`. Fields: `name`, `type` (tab text), `model`, `ip`, `host` (public, shown as host.domain), `internal` (shown as name.internal), `os`, `config`, `icons`, `vlan` or `trunk: true`, `ports`, `showPortRow` (switch/router style jacks), `hardware`, `services`, `ssids` |
| `zone` | inside a device | bordered area such as the DMZ, "Docker" or "Storage": `name`, `vlan`, `note`, `columns` |
| `group` | inside a zone | optional heading with chips: `name`, `column` (0-based) |
| `item` | inside a device (wide card), a zone (chip, set `column`) or a group (chip) | anything with its own name, address or ID: VM, container, app, pod, storage pool, share, Zigbee device. `name`, `type` (short text up to 16 characters: `CT`, `VM`, `DOCKER`, `APP`, `POD`, `POOL`, `SHARE`, `ZB`…), `ref` (the ID where it runs, text: a VMID `"200"` or a name; shown after the type as "CT 200"), `ip` (`.49` inside a zone), `vlan` (only when it differs from the zone's), `icons`, `note`, `host` + `exposure` (`public` / `local` = LAN/VPN only), `internal`, `docker` (badge: runs its apps in Docker), `clusterNode`, `rows` (one row per app, dataset or share: `icon`, `name`, `host` or `note`). No item inside an item |

**Service or item?** A *service* is a function of the box itself (DNS, DHCP, VPN server, IDS on the firewall): put it in the device's `services`. An *item* has its own name, address or ID (a container, an app, a VM, a pool): make it an `item`. Several apps in one VM or container stay one item with a row each; give an app its own item when it needs its own address or exposure. Storage is an item too: `type: "POOL"`, `note: "RAIDZ1 · 4 × 8 TB"`, `rows` = datasets or shares (`note`: `SMB`, `NFS`…), in a zone named "Storage":

```jsonc
{ "kind": "zone", "id": "nas-docker", "parent": "nas", "name": "Docker", "columns": 2 },
{ "kind": "item", "id": "nas-immich", "parent": "nas-docker", "type": "DOCKER", "name": "immich",
  "icons": ["immich"], "host": "photos", "exposure": "local" },
{ "kind": "zone", "id": "nas-storage", "parent": "nas", "name": "Storage", "columns": 1 },
{ "kind": "item", "id": "nas-vol1", "parent": "nas-storage", "type": "POOL", "name": "volume1",
  "note": "SHR · 4 × 8 TB", "icons": ["glyph-pool"],
  "rows": [ { "name": "photo", "note": "SMB" }, { "name": "backup", "note": "NFS" } ] }
```

Files in format 1 (`"kind": "guest"` with `guestKind`, `vmid`, `apps`) still open: the editor converts them and saves format 2.

**Notes and details on any node** (all optional, all kinds): `notes` (free text for the owner, never drawn), `url` (web UI or docs, `http://` or `https://`), `tags` (words to find it by, e.g. `["backup", "critical"]`), `fields` (at most 30 named facts: `{ "name": "Serial", "value": "2130QWR123" }`; add `"show": true` to draw `name: value` under the OS line of a device card). Serials, MAC addresses, purchase and warranty dates, rack positions and *where* the credentials are kept go here, not into `config` or `note`, which stay the one line shown on the card. Redacted exports leave shown fields out while `redaction.fields` is true (the default).

```jsonc
{ "kind": "device", "id": "nas", "name": "vault", "role": "nas", /* … */
  "url": "https://vault.lan:5001", "tags": ["backup", "critical"],
  "notes": "Admin login is in Vaultwarden → Homelab.",
  "fields": [ { "name": "Serial", "value": "2130QWR123" }, { "name": "Warranty until", "value": "2027-03", "show": true } ] }
```

**Networks** live in `vlans` (the key is kept for compatibility). A network is a VLAN when its `tag` is `VLAN <id>`; leave `tag` out (or use a label such as `WireGuard`) for a plain network without tagging. Ports, devices, zones and items refer to networks by `id`.

**Legend:** by default it shows a row for every line style, speed and label the diagram uses. `rows` (e.g. `["trunk","access","speed"]`) picks rows by hand, `labels` replaces their text.

**Colours:** `themeColors` replaces colours of the dark theme by key (`background`, `panel`, `text`, `link`, `trunk`, …, see the schema); network colours are on the networks.

**Ports** (`id`, `label`, `type`: `rj45`/`sfp`/`coax`, `untagged`, `tagged`, `short`) belong to devices and the internet node. A cable connects two ports, each port takes at most one cable. VLANs are set on the ports: any tagged VLAN on either end makes the cable a trunk; otherwise it takes the untagged VLAN's colour. `speed`: `10G`, `5G`, `2.5G`, `1G`, `100M`. `style`: `physical` (default), `logical` (over the internet), `console` (KVM). `label` is optional (e.g. "LACP · dual 2.5G").

**Positions:** leave `x`/`y` out. The editor arranges unplaced nodes on open (panels left, then internet with the cloud hosts to its right → ISP box → firewall → switch → devices → servers → UPS / PDU), and the user drags from there. Only top-level nodes ever have positions.

**Icons:** names from [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) (`proxmox`, `jellyfin`, `opnsense`, `mikrotik-light`, … use the `-light` variant for dark logos). The editor downloads them on open. Built-in glyphs: `glyph-cpu`, `glyph-ram`, `glyph-gpu`, `glyph-nic`, `glyph-ssd`, `glyph-hdd`, `glyph-pool`, `glyph-shield`, `glyph-dhcp`, `glyph-block`, `glyph-antenna`, `glyph-router`, `glyph-switch`, `glyph-server`, `glyph-desktop`, `glyph-sbc`, `glyph-phone`, `glyph-cloud`, `glyph-ups`, `glyph-pdu`, `glyph-container`, `glyph-docker`, `glyph-app`.

Check your file against the schema before handing it over, and make sure every `vlan`, `untagged`, `tagged`, `parent` and cable end refers to something that exists (opening a file does not check references yet: a cable to a missing port is simply not drawn, and an unknown VLAN shows grey).

## The interview

Ask in rounds of 3–6 questions, grouped by topic, and offer defaults. If the user has documentation (wiki, notes, NetBox) or you have shell access to their systems, offer to read that first and only ask for the gaps. **Only run read-only commands, and ask before touching any system.**

1. **Purpose & privacy:** who will see it? Real domain to hide? Real SSID names (and what to show instead)? Title, and any labels under it (location, version…)?
2. **Internet edge:** connection type and speed (down/up), modem/router model and its ports, which port the firewall uses, bridge mode or double NAT.
3. **Firewall/router:** hardware (CPU, RAM, NICs), OS + version, management IP/hostname, services (DNS, DHCP, VPN, IDS/IPS, …), LACP.
4. **Switch(es):** model, OS, management IP, and per port: connected device, negotiated speed, untagged VLAN, tagged VLANs. (RouterOS: `/interface ethernet monitor [find] once`, `/interface bridge vlan print`.)
5. **Networks:** name, subnet, one-line policy, and the VLAN ID if it is a VLAN (many labs have just one plain LAN). Colours: keep the example's unless they want others.
6. **Other devices:** workstations, KVM, access points (SSIDs → VLANs), IoT coordinators, NAS boxes, Raspberry Pis, phones and clients worth showing, UPS, anything with a cable. Cloud and off-site services (VPS, DNS provider, off-site backup) become `cloud` devices.
7. **Server(s) and storage:** hypervisor + version, CPU, RAM, GPU, NICs, disks and what is passed through to which VM; storage pools and their datasets or shares (on a NAS, a TrueNAS VM…).
8. **Items:** every VM/container, and the apps and containers on NAS boxes, Pis and routers: ID, IP, VLAN, what runs in it; several apps in one VM or container (often Docker) become one item with a row per app. Which apps are public (`host` + `exposure: public`), LAN-only (`exposure: local`), or have no web UI (`internal`)?
9. **Documentation (optional):** web UI links, serials, purchase and warranty dates, rack positions, where credentials are kept (never the credentials themselves) → `url`, `fields`, `notes`, `tags`. Which facts should be shown on the card?

Useful read-only commands if you have access (ask first): Proxmox `pct list`, `qm list`, `pct config <id>`; `docker ps`; `ip -br a`; `lspci`; `lsblk -o NAME,MODEL,SIZE`.

## Design rules (defaults of the tool)

- Line width = negotiated link speed; trunks white with a dark core; access links in the VLAN colour.
- Only physical cables are solid; dotted = logical/over the internet; dashed grey = console.
- Card border = the device's VLAN colour; devices on a trunk (firewall, switch, hypervisor, APs with several SSIDs) get `trunk: true`.
- Physical devices: tab = `name · type`; body = icon, model (or nothing for self-built), IP · hostname, OS + version.
- Hardware tiles: `label` = type (CPU, MEMORY, SSD, …), `value` = the part, `sub` = details or `passthrough → <VM>`.
- Only ports forwarded from the internet are worth mentioning; no internal API ports.
- Keep text plain and short.

## Before they share it

Export with "Redact private details" on (the default). Check that the domain in the Project tab is their real one (so it gets replaced) and that every SSID has a redacted name.
