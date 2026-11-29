# homelab-diagram

A browser editor for homelab network diagrams. It's like draw.io, but it knows what a switch port, a VLAN, a trunk and a Proxmox container are. An AI can write the diagram for you, and you fine-tune it by drag and drop.

![Example diagram](docs/example.png)

![The editor](docs/editor.png)

> **Status:** early version of the rewrite (branch `web-editor`). The original Python tool (`build.py` + `inventory.yaml`) is kept in [`legacy/`](legacy/README.md) until this editor can do everything it could.

## Features

- **Real network parts:** ISP box, firewall, switch with a port row, access point with SSIDs, servers with hardware tiles, VMs/containers, zones such as a DMZ, and a VLAN table and legend.
- **Cables go port to port** and carry their link speed: **line width = speed**, trunks (tagged VLANs) are a light cable with a dark core, and access links use the VLAN colour. Dotted means logical/over the internet, dashed means a console link.
- **Networks per port**: plain networks or VLANs (untagged and tagged), shown as ticks under the jack. Card borders take the device's network colour.
- **Drag and drop:** positions are stored, so your manual layout sticks. Chips inside a server flow into columns automatically; drag them to reorder or move them between groups.
- **Undo/redo** for everything, plus autosave in the browser; New/Open ask before replacing unsaved changes.
- **Legend that fits:** shows only what your diagram uses (including its link speeds); rows and texts can be changed.
- **Your colours:** every theme colour can be changed per project (Project tab → Colours).
- **Ready for translation:** all UI texts live in `Strings.resx`; add `Strings.<lang>.resx` and an entry in `Languages.cs`.
- **Export to SVG or PNG** with the fonts embedded, and **redaction** (your domain and SSID names hidden), so the image is safe to post.
- **Service icons** from [dashboard-icons](https://github.com/homarr-labs/dashboard-icons), picked in the editor and saved inside the project file.
- **Plain JSON project files** (`.homelab.json`) with a published [JSON Schema](schema/homelab-diagram.schema.json), so any AI can write one.

## Quick start

### Download (no install)

Download the zip for your OS from the releases, extract it and start it:

| OS | Start |
|---|---|
| Windows | double-click `start.bat` |
| Linux | `./start.sh` |
| macOS | double-click `start.command` (first time: right-click → Open, the app isn't signed) |

A small local server starts on `http://127.0.0.1:4780` and opens your browser. Your diagram stays in your browser (autosave) and in the files you save. Close the tab and the server stops by itself about 10 seconds later (a reload doesn't stop it).

Options: `--port 5000` (fixed port), `--no-browser`, `--hosted` (run as a public server: no auto-shutdown, listens on the configured URLs).

### From source

Requires the [.NET 11 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/Goblinmine/homelab-diagram.git && cd homelab-diagram
git checkout web-editor
dotnet run --project src/HomelabDiagram.Server        # opens http://127.0.0.1:4780
dotnet test                                           # tests
scripts/publish.sh linux-x64                          # → dist/homelab-diagram-<version>-linux-x64.zip
```

## Using the editor

- **Add:** drag an item from the palette onto the canvas, or click it. VMs/containers, groups and zones go *into* a server: drop them onto it.
- **Select and edit:** click a card, chip or cable. The panel on the right edits it. The VLANs tab manages your networks; the Project tab holds the title, your domain and the redaction settings.
- **Connect:** drag from a free port (a jack on a port row, or the dot on a card's top edge) to another free port. Set the speed and the VLANs of both ends in the panel.
- **Move:** drag cards (they snap to the grid and align with other cards); drag a cable's horizontal part to re-route it. Hold Alt to drag without snapping.
- **Select:** click, Shift+click to add, or drag a box on empty canvas. Double-click (or F2) renames in place; right-click opens a menu with the actions for that item.
- **Resize:** drag the handles of a selected card, area or zone (a zone's handle changes its number of columns).
- **Navigate:** scroll to pan, Ctrl/⌘ + scroll to zoom, hold Space (or the middle mouse button) and drag to pan. Ctrl+0 fits the diagram.
- **Keys:** Ctrl+Z / Ctrl+Shift+Z undo/redo, Ctrl+C / X / V copy, cut, paste (also between tabs), Ctrl+D duplicate, Delete removes, arrows nudge (Shift = bigger steps), Ctrl+S saves, Ctrl+O opens, Ctrl+E exports.
- **Panels:** drag a panel's inner edge to resize it; collapse the palette to icons, hide the properties panel from the toolbar.

## Using it with an AI

The project file is plain JSON, described by [`schema/homelab-diagram.schema.json`](schema/homelab-diagram.schema.json). [`CLAUDE.md`](CLAUDE.md) tells an AI agent how to interview you about your lab and write the file. Positions are optional: open the file in the editor and it arranges everything, then you fine-tune.

Open this repo in [Claude Code](https://claude.com/claude-code) and say *"help me make a diagram of my homelab"*. Other agents can use `CLAUDE.md` and the schema the same way.

Planned: an MCP connection, so the AI edits the open diagram live.

## How it is built

```mermaid
flowchart LR
    UI["Editor UI<br/>(Blazor WebAssembly)"] -->|commands| CORE["Core<br/>model · commands · undo"]
    FILE[".homelab.json"] -->|commands| CORE
    CORE --> LAYOUT["layout + routing"] --> RENDER["SVG renderer"]
    RENDER --> CANVAS["canvas"]
    RENDER --> EXPORT["SVG / PNG export"]
```

- `src/HomelabDiagram.Core`: the model, the command layer (every change is a command, which gives undo/redo), layout, cable routing, the renderer and the SVG export. No UI dependency; the editor and the export use the same renderer.
- `src/HomelabDiagram.App`: the Blazor WebAssembly editor.
- `src/HomelabDiagram.Server`: a small ASP.NET Core host that serves the app and stops when the last tab closes.
- `tools/make-fonts.sh`: rebuilds the bundled Fira font subsets and the text metrics used for layout.

## Contributing

Issues and pull requests are welcome. Run `dotnet test`. If you change the model, regenerate the schema with `UPDATE_SCHEMA=1 dotnet test`. For visual changes, include a screenshot.

## Background

This started as the Python script behind the network diagram of the author's own homelab, posted on r/homelab, built together with Claude in Claude Code. The web editor replaces it so that other labs work without editing code.

## Credits & license

- Code and the glyph icons: MIT, see [LICENSE](LICENSE).
- Service icons: [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons), downloaded on demand; the logos belong to their projects.
- Fonts: [Fira Sans / Fira Code](https://github.com/mozilla/Fira), SIL Open Font License (bundled as subsets, licences in `src/HomelabDiagram.App/wwwroot/fonts/`).
