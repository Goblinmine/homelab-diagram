# Using the editor

[← Back to the README](../README.md)

The editor has three parts: the **palette** on the left (things you can add), the **canvas** in the middle (your diagram), and the **properties panel** on the right. It has three tabs: Selection, Networks and Project.

## Build your diagram

**Add things.** Drag an item from the palette onto the canvas, or click it: a click puts it on a free spot, in the order internet → ISP box → firewall → switch → devices → servers (below the card before it, or next to one of its kind), and scrolls it into view. VMs and containers, groups and zones go *into* a server: drop them onto the server, a zone or a group (it lights up while you drag), or select the server and click them. With only one server (or, for a group, one zone) a click is enough. A new item is selected and its name is ready to type over: type it and press <kbd>Enter</kbd>, or <kbd>Esc</kbd> to keep the default.

**Set up your networks first.** In the **Networks** tab, add your LAN and any other networks. A network can be a VLAN (give it a VLAN ID) or a plain network without tagging. Networks give cables, ports and cards their colour. While there is only one network, the tab offers to use it for every port and card that has none yet (the internet side, ISP box and WAN ports, is left out). A cable or port without networks also has an **Add LAN and use it here** button.

**Connect ports.** Drag from a free port to another free port: a jack on a port row, or the dot on a card's edge (shown when you point at or select the card). You can also drop the cable anywhere on a card: it goes into the card's first free port, or a new port when all are taken. **Connect to…** in the panel does the same with lists, starting at the first free port. Clicking a jack (without dragging) opens that port in the port table. Then set the cable's link speed in the panel, and the networks of both ends. If either end carries tagged VLANs, the cable becomes a trunk.

**Edit.** Click a card, chip or cable and change it in the panel on the right. Double-click (or <kbd>F2</kbd>) renames it on the canvas. Right-click opens a menu with the actions for that item.

**Ports.** A device's ports are a table: label, network and what's connected. The arrow opens the details (type, tagged VLANs, text under the jack). **Add ports** adds several at once, for example 8 × RJ45 numbered 9–16.

**Your own values.** Lists such as role, link speed, hardware kind and VM/container kind have a **Custom…** entry for anything that isn't in the list. **Note** (free text) and **Area** (a labelled frame drawn behind cards, such as "Rack 1") cover the rest.

**Icons.** Service icons (Proxmox, Jellyfin, UniFi…) come from the [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) collection. Pick them with **Add icon…**; a chosen icon is stored in your project file. Drag icons to change their order.

## Arrange

- **Move:** drag cards. They snap to an 8 px grid and align with other cards. Hold <kbd>Alt</kbd> to drag without snapping. Arrow keys nudge the selection (<kbd>Shift</kbd> for bigger steps).
- **Inside a server:** VMs and containers flow into the zone's columns. Drag a chip to reorder it or move it to another column or group.
- **Resize:** drag the handles of a selected card, area or zone. A zone's handle changes its number of columns.
- **Cables** route themselves around cards. Drag a cable's horizontal part to give it your own route. **More → Reset all cable routes** undoes that.
- **More → Arrange everything automatically** lays out the whole diagram from scratch.

## Select and navigate

- Click selects, <kbd>Shift</kbd>+click adds to the selection, dragging on empty canvas selects with a box. <kbd>Ctrl</kbd>+<kbd>A</kbd> selects everything.
- Scroll to pan, <kbd>Ctrl</kbd> (or <kbd>⌘</kbd>) + scroll to zoom (about 10 % per notch; a trackpad pinch zooms too). Hold <kbd>Space</kbd> or the middle mouse button and drag to pan. <kbd>Ctrl</kbd>+<kbd>0</kbd> fits the diagram.
- The panels can be resized by dragging their inner edge. The palette collapses to icons, and the toolbar button next to **Export image** hides the properties panel. When the window gets too narrow for the canvas (also while you resize it), the palette folds to icons by itself; on even narrower windows the properties panel floats over the canvas and shows while something is selected. Your own choice wins: unfold the palette on a narrow window and it stays unfolded there. On narrow windows the toolbar shows icons instead of some labels; hover them for the name.
- **New diagram** starts at 100 % with the title in the top-left corner. <kbd>Ctrl</kbd>+<kbd>0</kbd> fits the diagram, up to 100 %.

## Keyboard

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>Z</kbd> / <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Z</kbd> | Undo / redo |
| <kbd>Ctrl</kbd>+<kbd>C</kbd> / <kbd>X</kbd> / <kbd>V</kbd> | Copy, cut, paste (also between browser tabs) |
| <kbd>Ctrl</kbd>+<kbd>D</kbd> | Duplicate |
| <kbd>Delete</kbd> | Delete (the status bar offers Undo) |
| <kbd>Esc</kbd> | Close a dialog or menu; otherwise clear the selection |
| <kbd>F2</kbd> | Rename |
| <kbd>Ctrl</kbd>+<kbd>S</kbd> / <kbd>Ctrl</kbd>+<kbd>O</kbd> | Save / open a project file |
| <kbd>Ctrl</kbd>+<kbd>E</kbd> | Export an image |
| <kbd>?</kbd> | Keyboard overview in the app |

## Project settings

The **Project** tab holds:

- the title and optional labels under it (a location, a version…)
- your domain: public hostnames are shown as `host.your-domain`
- the redaction settings
- the theme colours (under **Theme colours**): every colour can be changed, and reset
- the editor language

The **legend** shows a row for everything your diagram uses, including only the link speeds that occur. Select it to choose rows by hand or change their text.

## Save, open, export

- **Autosave:** your diagram is saved in the browser automatically. **Save file** writes a `.homelab.json` project file, which you can open again, keep in git, or give to an AI.
- **Replacing unsaved work:** New, Open and Load example ask before they replace changes that aren't saved to a file.
- **Export image:** a PNG (1×, 1.6× or 2×) or an SVG, with the fonts embedded. **Redact private details** (on by default) replaces your domain and Wi-Fi names, so the image is safe to post. **Redacted preview** in the toolbar shows that on the canvas.
- **More → Copy project as JSON / Open project from clipboard:** move a diagram to or from an AI chat.

### Coming from the old Python tool

**Open** also reads the `inventory.yaml` of the original script (`legacy` branch). The cables are worked out from the switch port list, and the editor arranges everything. A short report lists what to check afterwards: link speeds (the old file has none), and the port forwards, cloud services, storage pools and media pipeline, which come in as notes until they get their own panels. Save the result as a `.homelab.json`.

## Working with an AI

The project file is plain JSON, described by the [JSON Schema](../schema/homelab-diagram.schema.json). [`CLAUDE.md`](../CLAUDE.md) tells an AI agent how to interview you about your lab and write the file. Positions are optional: open the file and the editor arranges everything.

With [Claude Code](https://claude.com/claude-code), open this repository and say *"help me make a diagram of my homelab"*. Other agents can use `CLAUDE.md` and the schema the same way. Icons named in the file are downloaded when you open it.
