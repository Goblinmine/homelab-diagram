# homelab-diagram

[English](README.md) | [Tiếng Việt](README.vi.md)

Turn a YAML description of your homelab into a detailed network diagram (SVG + PNG): internet edge, firewall, switch ports with their VLANs, cables drawn by link speed, devices, servers with their hardware, VMs/containers, storage pools and what's open to the internet.

![Example output](docs/example.png)

## Features

- **One YAML file** (`inventory.yaml`) holds everything the picture shows: VLANs, devices, switch ports, port forwards, hardware, VMs/containers, pools.
- **Switch ports with VLANs**: tall bar = untagged, short bars = tagged.
- **Line width = negotiated link speed** (10G / 2.5G / 1G / 100M); trunks are a light cable with a dark core (inverted in light mode).
- **Device cards** with name, type, model, IP · hostname and OS; card border in the VLAN color.
- **Hypervisor view**: hardware tiles, VMs/CTs, DMZ groups with ID/IP/hostname, multi-app containers as one card with a row per app, storage pools with disks, vdevs and usage.
- **Redaction built in**: by default your real domain and SSID names are replaced, so the PNG is safe to post publicly.
- **Optional NetBox import** to fill the facts from your existing documentation.

### A closer look

| | |
|---|---|
| ![Internet edge, firewall and switch](docs/img/edge.png) | ![Networks table and legend](docs/img/legend.png) |
| **Edge chain:** ISP router with its real ports, firewall hardware and services, every switch port with its VLANs | **Networks and legend:** VLAN table with subnets and policy, and what every line style means |
| ![Storage pools](docs/img/storage.png) | ![Media pipeline](docs/img/pipeline.png) |
| **Storage:** pools with disks, vdevs, usage and redundancy | **Explainer panel:** a flow worth showing, here how a request ends up in Jellyfin |

![Devices under the switch](docs/img/devices.png)
**Devices:** folder-tab cards with model, IP · hostname and OS; line width and speed tag show the negotiated link speed.

![DMZ containers](docs/img/guests.png)
**Guests:** VMs/containers grouped by purpose, with ID, IP and hostname; multi-app containers get a row per app.

## How it works

```mermaid
flowchart LR
    NB[("NetBox<br/>optional")] -.->|"netbox_inventory.py"| INV
    INV["inventory.yaml<br/>what is in your lab"] --> BUILD["build.py<br/>layout + drawing"]
    ICONS["icons/<br/>fetch_icons.py"] --> BUILD
    BUILD --> SVG["out/homelab.svg"]
    SVG -->|"rsvg-convert"| PNG["out/homelab.png<br/>redacted, safe to post"]
```

## Quick start

Requirements: Python 3.11+, **rsvg-convert** (librsvg) and the fonts **Fira Sans** and **Fira Code**.

| OS | Install |
|---|---|
| Arch / CachyOS | `pacman -S librsvg ttf-fira-sans ttf-fira-code` |
| Debian / Ubuntu | `apt install librsvg2-bin fonts-firacode` plus Fira Sans |
| macOS | `brew install librsvg`, fonts from [mozilla/Fira](https://github.com/mozilla/Fira) (e.g. `brew install --cask font-fira-code font-fira-sans`) |

Then, with [uv](https://docs.astral.sh/uv/):

```bash
git clone --branch legacy https://github.com/Goblinmine/homelab-diagram.git && cd homelab-diagram
uv sync                         # creates .venv with PyYAML + Pillow from uv.lock
uv run fetch_icons.py           # downloads the service icons into icons/ (once)
uv run build.py                 # → out/homelab.svg + out/homelab.png (redacted)
```

Without uv, install PyYAML and Pillow (`python3-yaml python3-pil`, `python-yaml python-pillow`, or `pip install pyyaml pillow`) and use `python3` instead of `uv run`. Pillow is optional but makes label widths exact.

This renders the example lab. Edit `inventory.yaml` to describe yours.

## Usage

```bash
uv run build.py                          # redacted: out/homelab.svg + .png
uv run build.py --unredacted             # real domain/SSIDs: out/homelab-unredacted.svg + .png
uv run build.py --inventory other.yaml   # render a different inventory file
uv run build.py --dark                   # out/homelab-dark.svg + .png
uv run build.py --light                  # out/homelab-light.svg + .png
uv run build.py --light --unredacted     # out/homelab-light-unredacted.svg + .png
```

Without a theme flag, dark mode keeps the existing `homelab` output name. An explicit
`--dark` or `--light` adds the mode before `-unredacted`. Passing both is an error.
Themes change only colors and icon ink, not coordinates or labels.

## Configuration

### Content: `inventory.yaml`

Texts, IPs, VLANs and their colors, switch ports, devices, SSIDs, hardware, guests, DMZ groups, pools and port forwards all come from the inventory. Start from the shipped example and replace it with your lab; the optional fields for labs that differ from the example (ISP box you don't manage, VMs instead of CTs, cluster nodes, PPSK SSIDs, …) are listed in [`CLAUDE.md`](CLAUDE.md#optional-inventory-fields).

Icons: service icons come from [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons) via `fetch_icons.py` (add new ones to `ICON_MAP`). You can also drop your own SVG into `icons/` and use its file name in the inventory.

### Layout: `build.py`

The layout is hand-placed: `build.py` draws the SVG with absolute coordinates. If your lab has the same shape as the example, editing the inventory is enough. If it differs (no ISP router, more switch ports, a second server, other devices under the switch), you move positions in `build.py`. [`CLAUDE.md`](CLAUDE.md#what-is-generic-and-what-is-hardcoded) has a table of every hardcoded section and what to change there; `assert`s fail loudly when a panel overflows.

### Optional: fill the inventory from NetBox

If your lab is documented in [NetBox](https://netbox.dev), `netbox_inventory.py` can fill the facts in the inventory from it: VLAN names and subnets, device models, IPs and OS, the switch ports (cable peer, speed, untagged/tagged VLANs), server hardware from modules, and VM IDs, IPs and sizes. It only reads (GET requests), needs nothing besides PyYAML and is not used unless you run it.

Link entries in your inventory to NetBox with a `netbox:` key and leave out the fields NetBox should fill (or set them to `netbox`). Whatever you write yourself wins, so colors, notes, services, pools and the media pipeline stay hand-written:

```yaml
vlans:
  - {key: "10", netbox: 10, color: "#58a6ff", note: "trusted"}   # name, subnet, tag from VLAN 10
switch:
  netbox: "core-switch"           # model, ip, os from this NetBox device
  name: "MikroTik"
  type: "switch"
  internal: mikrotik
  ports: netbox                   # ports from its interfaces
terra:
  netbox: "pve1"
  hw: [netbox, {icon: glyph-nic, label: "NETWORK", value: "ConnectX-3 10G", sub: "SFP+"}]
  other_guests:
    unifi: {netbox: "unifi", kind: CT, vlan: "99", internal: unifi, name: "UniFi OS Server", icons: [unifi]}
```

```bash
export NETBOX_URL=https://netbox.example.com
export NETBOX_TOKEN=...            # or put it into ~/.netbox_token (see NETBOX_TOKEN_FILE)
uv run netbox_inventory.py        # inventory.yaml + NetBox → out/inventory-netbox.yaml
uv run build.py --inventory out/inventory-netbox.yaml
```

It prints what came from NetBox, where your written value differs from NetBox, and what it could not find (missing devices, VLANs on a port that are not in your table, VMs on the host without a card). `--base FILE` and `--out FILE` pick other files. The layout is still the one in `build.py`: if NetBox gives you a switch with 24 ports, the switch card has to grow, as with a hand-written inventory. The field mapping is in [`CLAUDE.md`](CLAUDE.md#optional-netbox-as-a-data-source).

## Using it with an AI agent

The easiest way to adapt the layout is to let an agent do it. [`CLAUDE.md`](CLAUDE.md) contains everything it needs: how the code is structured, which parts are hardcoded, the questions to ask about your network, the render-and-check loop and the design rules.

Open the repo in [Claude Code](https://claude.com/claude-code) and say something like *"help me make this diagram for my homelab"*. It interviews you (or reads your docs), writes `inventory.yaml`, adapts `build.py` and iterates on the render with you. Other agents can use the same file as context.

## Contributing

Issues and pull requests are welcome: bug reports, layout options that make more labs work without code changes, new inventory fields, importers for other sources, translations.

- Keep new inventory fields optional, so existing inventories render exactly as before, and document them in the optional-fields table in `CLAUDE.md`.
- Render the example (`uv run build.py`) before and after your change and look at the PNG; include a screenshot in the PR when the output changes.
- Translations live next to the original (`README.<lang>.md`, `CLAUDE.<lang>.md`); add your language to the language bar at the top.

## Background

This started as the script behind the network diagram of the author's own homelab, posted on r/homelab. It was built together with Claude in Claude Code: the author described what they wanted and gave feedback on every render (about 60 rounds), Claude wrote and changed the code.

## Credits & license

- Code and the glyph icons in `icons/`: MIT, see [LICENSE](LICENSE).
- Service icons: [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons), downloaded by `fetch_icons.py`, not part of this repo. The logos belong to their projects.
- Fonts: [Fira Sans / Fira Code](https://github.com/mozilla/Fira) (SIL Open Font License), not included.
