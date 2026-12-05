# Using the editor

[← Back to the README](../README.md)

The editor has three parts: the **sidebar** on the left, the **canvas** in the middle (your diagram), and the **properties panel** on the right. The sidebar has two tabs: **Add** (the palette: things you can add) and **Outline** (everything in your diagram as a list you can search). The properties panel has three tabs: Selection, Networks and Project.

## Build your diagram

**Add things.** Drag an entry from the palette onto the canvas, or click it: a click puts it on a free spot outside the rooms, racks and sites, in the order internet → ISP box → firewall → switch → devices → servers → UPS / PDU (below the card before it, or next to one of its kind; a cloud host or service goes next to the internet), and scrolls it into view. With an area selected, a click puts it into that area. Everything under **Inside a device** (containers, VMs, Docker containers, apps, storage pools, zones and groups) goes *into* a device: drop it onto any device, a zone or a group (the places that take it are outlined while you drag, the one under the pointer lights up), or select the device and click it. With only one server or NAS (or, for a group, one zone) a click is enough. Something new is selected and its name is ready to type over: type it and press <kbd>Enter</kbd>, or <kbd>Esc</kbd> to keep the default.

**Items in any box.** A VM, a container, an app, a pod or a storage pool is an *item*: a chip in a zone or a group, or a wide card directly in its device. Any device can hold items and zones: Docker on the NAS, Pi-hole on a Raspberry Pi, a container on the router. Use a zone to keep things apart, e.g. "Docker" and "Storage" on a NAS. An item's **Type** (CT, VM, DOCKER, APP, POOL… or your own) and **ID** (a VMID or a name) are shown together as "CT 149", or the type alone without an ID; an item without an icon shows its type's symbol. **Apps** list several apps in one container or VM, **Datasets and shares** those of a pool; the panel only offers what fits the type (a pool has no public host, a Docker container doesn't "run Docker"). **Add container or app** (panel or right-click menu) adds a container (CT) to a server and a Docker container anywhere else. Rule of thumb: what the box does itself (DNS, DHCP, VPN server) is a **service** on the device; what has its own name, address or ID is an item.

**Storage pools.** A pool (Type POOL) has two more sections in the panel. **Usage**: how full it is in percent (the bar under the name, orange from 85 %), the free and usable space as you want them shown ("44.2 TiB"), and a **Summary** after the name, counted from the disks when you leave it empty ("7 HDD + 2 SSD"). **Disks**: one entry per vdev or disk group, with its **Role** (data, special, log, cache, spare…), **Layout** (RAIDZ1, mirror, stripe, single disk, SHR, RAID5… or your own), **Disk type** (HDD, SSD or NVMe), how many **Disks**, their **Model** and a **Note**. Each disk is drawn on the pool, grouped by vdev, with "data · RAIDZ1", "7× Seagate Exos 16 TB" and, without a note, how many disks may fail ("1 disk may fail", "no redundancy"; told from the layout). **Add vdev** starts with a mirror of two hard disks, then copies the last entry, so a pool of several mirrors is quick to add. The disks wrap to the next line where the pool is narrow (a chip in a zone column); its datasets and shares follow below them. A pool without disks or usage looks like any other item, with its note.

**Set up your networks first.** In the **Networks** tab, add your LAN and any other networks. A network can be a VLAN (give it a VLAN ID) or a plain network without tagging. Networks give cables, ports and cards their colour. While there is only one network, the tab offers to use it for every port and card that has none yet (the internet side, ISP box and WAN ports, is left out). While there are no networks at all, a cable's panel and a device's port table also have an **Add LAN and use it here** button: on a cable it puts the LAN on both ends, in the port table on every port of the device (and the port at the other end of its cable), the WAN side left out.

**Connect ports.** Drag from a free port to another free port: a jack on a port row, or the dot on a card's edge (shown when you point at or select the card). You can also drop the cable anywhere on a card: it goes into the card's first free port, or a new port when all are taken. **Connect to…** in the panel does the same with lists, starting at the first free port. Clicking a jack (without dragging) selects the port: it is outlined on the card, and its row opens in the port table. Then set the cable's link speed in the panel, and the networks of both ends. If either end carries tagged VLANs, the cable becomes a trunk.

**Link anything else.** Not every connection is a network cable. Select a card, zone or chip: a small dot appears on its right edge. Drag it onto another card or chip, and pick what it is in the short menu:

| Kind | Drawn as | For |
|---|---|---|
| **Network cable** | solid, as thick as its speed | between two cards (devices, the internet): it takes a free port at each end, or adds one (`eth0` on a card without ports), in one undo step; rename the ports later in the port table |
| **Power** | thin yellow line, a plug at the powered end | a UPS or PDU feeding a device (the line always runs from the UPS); between devices only, so the menu leaves it out for a chip or the internet |
| **Wi-Fi** | round dots in the network's colour | Wi-Fi clients and wireless uplinks; put the SSID in the label |
| **Tunnel / VPN** | dotted line in the network's colour | WireGuard to a VPS, a site-to-site VPN |
| **Flow / depends on** | thin line with an arrow | port forwards from the internet ("443/tcp"), a Cloudflare tunnel (internet → cloudflared → reverse proxy → app), backups, an app using a database |

The menu starts on what fits: from or to a zone or chip a Flow; between two cards Power when one is a UPS or PDU, Tunnel when one is a cloud host, Wi-Fi when one is an access point (or a router, and the other card has no free port), else a Network cable. A new Wi-Fi link takes the network of the router or access point (its SSID's, when it has one network for all of them). <kbd>Enter</kbd> takes it, the arrow keys pick another. Apart from cables, these links need no ports: they end on the card or chip itself, and a card can have any number of them. Links into a chip are drawn over the cards and reach it from the side, through the gap beside its column. Links of one kind from one card with the same label and network (Wi-Fi to several clients on one SSID) share one line that fans out near the clients, with the label once. **Connect to…** in the panel of a card, zone or chip does the same with lists. In the link's panel you set its label, its network (the colour of a tunnel or Wi-Fi link), **Reverse direction** for flows and power, and its kind (switching to Network cable plugs both ends into ports, as above).

**Link aggregation (LACP).** Two or more cables between the same two devices used as one link (a LAG, a bond): select one and click **Bond with another cable** in its panel. That adds a second cable between the same devices, in a free port of the same kind next to each end (or a new port), with the same speed and port networks, in one undo step. The cables of a bond are drawn as one bundle: tightly side by side, with a ring across them and one label for all, such as `LACP · 2 × 2.5G` (their speeds added up when they differ), on the bundle's longest straight stretch; the legend explains the ring. Near a card that shows its port row each cable branches off to its own port without turning back, in an order that keeps them from crossing where the ports allow it (a cable whose lane lines up with its port goes straight in; dragging the bundle snaps to that). On a card without its port row the bundle enters side by side at one point.

A bond is one link in the editor. Clicking any of its cables selects the bond: all its cables light up, **Delete** removes them all, and its panel shows the bond's name, its speed (for every cable), a **Members** list with each cable's port on both cards (pick another free port there), **Remove from bond** and **Delete cable** per cable, **Add a cable to the bond**, the networks of its ports on each card, **Reset route**, **Split bond** (every cable a plain cable again) and **Delete bond**; each change is one undo step, and a card's list of links shows the bond once. A bond has one route: dragging a stretch or a corner of any of its cables moves the whole bundle, and removing a corner works on the bundle too. On a card that shows its port row, every cable's end has a handle: drag it onto another port of the card to re-plug that cable (it stays in the bond), or onto another card (it leaves the bond; undo brings it back). On a card without its port row the bond has one end handle: drag it along the card to move where the bundle meets it. In the file, a bond is the cables with the same `bond` text between the same two devices, and its hand-made route is kept on the first of them (the others' `waypoints` are not used); **Problems** lists a cable whose bond has no other cable between its two devices.

**Move a label.** Drag a link's label along its line (the pointer shows a move cursor over it): it stays on the line, beside an upright stretch or across a level one, and never sits in a card (dragged into one, it stops at the nearest free place on the line). For a bond the ring and its label move together along the bundle; for links drawn as one line that fans out, the shared label moves. The label keeps its place as a share of the line's length when the route or the cards change. Each drag is one undo step; **Reset label position** (right-click the label or the line, or in the link's panel) puts it back where the editor places it.

**Re-plug a link.** Select a cable or link and drag one of its ends (the round handles) onto another port, card or chip: it is plugged in there, with its speed, networks, label and kind. A cable dropped on a card takes its first free port, or a new one. Over its own card, a cable's end slides along the edge instead. The link's panel has both ends as lists too, with the port.

**Layers.** **Layers** in the toolbar has a switch for every kind of link in the diagram: hide the flows to see the cabling, or the power links for a clean network picture. Hidden kinds are left out of exports too and get no legend row; the export dialog has the same switches. The number on the button says how many kinds are hidden. The setting is saved with the project.

**Overlay networks.** Tailscale, ZeroTier and other mesh VPNs connect hosts without a cable of their own. Add the network in the **Networks** tab and tick **Overlay network**; then tick it under **Member of** in each device's or item's panel. Members get a small dot in the network's colour (at the end of a card's tab, after a chip's name), the network table counts them, and the outline finds them by the network's name.

**Edit.** Click a card, chip or link and change it in the panel on the right. Double-click (or <kbd>F2</kbd>) renames it on the canvas. Right-click opens a menu with the actions for that item.

**Type.** A device's and a place's panel start with **Type**: what it is (Switch, Single-board PC, UPS, Rack…). Click it (or **Change type…** in the right-click menu) to turn it into another kind of the same: an "Other device" into a single-board PC or a NAS, a room into a rack. Type to find a type; <kbd>Enter</kbd> takes the best match. For a device it sets the text in the tab, the port row, the icon (an icon you picked yourself stays) and the options the panel shows; the name, addresses, ports and their cables, everything inside and your notes stay. For a place it sets what it is called (the panel, the outline, the inventory's **Location**) and its border (solid for a rack); its name and size stay. The card remembers its type from then on; a card from an older file shows the type the editor tells from it, and nothing is saved until you pick one. An item's **Type** is a list with **Custom…** (LXC, Jail); a type from the list also brings its icon, unless you picked one.

**Show all options.** A type hides the parts of the panel that kind doesn't need: a switch has no Wi-Fi and nothing running inside, a UPS no hardware, a cluster no model, ports or hardware. A hidden part that holds something still shows (a UPS that runs a container shows it). **Show all options** at the end of the panel shows them all for this card (closed again for the next one), and holds **Arranged as**: where new files and Arrange put the card and which links it suggests (power from a UPS, Wi-Fi from an access point). The type sets it; pick another or type your own (camera), which is arranged as Other. Nothing is forbidden: you can still drop a container on a UPS.

**Room for a growing card.** When a card gets bigger (a new type with a port row, items dropped in, more parts), the cards it would now cover move out of the way: down when it grew downward, right when it grew sideways, and so on for the cards they then reach. It is part of the same step, so one <kbd>Ctrl</kbd>+<kbd>Z</kbd> undoes both. Cards that already overlapped stay where they are.

**Move to another device.** Drag a chip, an item card or a zone onto another device (or into another zone or group) to move it there, or use **Move to…** (panel or right-click menu): a list of every place that can take it, with a search box; <kbd>Enter</kbd> picks the first match. The status bar says where it went and offers Undo.

**Ports.** A device's ports are a table: label, network and what's connected. The network in the row is the port's own (untagged, access) network, also on a trunk. A port that carries tagged VLANs shows how many next to it (**+3**; hover it for their names). That badge, or the arrow, opens the details: type, text under the jack, the tagged VLANs (only networks with a VLAN ID can be tagged), **Move up** and **Delete port**. **Add ports** adds several at once, for example 8 × RJ45 numbered 9–16.

**Delete ports.** Click a port on the card (a jack, or the dot of a port on the card's edge) or its row in the port table to select it; <kbd>Shift</kbd>+ or <kbd>Ctrl</kbd>+click adds more ports of the same card, or takes one out. <kbd>Delete</kbd> then deletes the selected ports and the cables plugged into them, in one undo step, and the status bar says what went ("Deleted port 3 and its cable to atlas"); a cable that was in a bond leaves it, and the other ports keep their labels and order. Right-click a port for **Delete port** (or **Delete 3 ports** when it is one of several selected). <kbd>Esc</kbd> lets go of the ports and keeps the card selected (<kbd>Delete</kbd> then deletes the card), as does a click elsewhere on it. A locked card's ports can be selected and deleted too.

**Wi-Fi.** Any device can list the Wi-Fi names (SSIDs) it broadcasts, each with its network: an access point, but also a router or ISP box with Wi-Fi built in. Open **Wi-Fi** in its panel (already open on an access point). The card lists them under its header; redacted exports show each SSID's redacted name, or its network's name.

**Addresses from the network.** When a device's network (or the network of an item outside a zone) has a subnet, its **IP address** field has two parts: the network part, filled in from the subnet (`192.168.1.`), and the part you type (`25`). The split is after the numbers the subnet fixes in full: a /24 leaves one number to type, a /16 or a /22 two (`10.0.` + `4.25`), a /10 such as Tailscale's `100.64.0.0/10` three (`100.` + `64.1.2`). Typing or pasting a whole address into either part takes it as it is; the full address is what is saved. Without a subnet, for IPv6, or for an address outside the subnet, the field is one plain field (and says when the address is outside its network).

**Renumber a network.** Change the network part (say `192.168.1.` to `10.0.1.`) and the device moves there at once; below the field the editor asks: **Renumber LAN (12 addresses)** gives the network the new subnet and moves every address in it along, host part kept (`192.168.1.25` → `10.0.1.25`, also on devices without a network and on chips in zones with a full address; a chip's short `.49` follows by itself). It is one step: one <kbd>Ctrl</kbd>+<kbd>Z</kbd> puts back the subnet and every address, this device's too. **Only this device** keeps the change to this device alone, as does ignoring the question, changing anything else or selecting something else; the inventory's **Problems** then lists the address as outside its network. Changing the subnet's size and DHCP ranges is not part of it.

**Addresses inside a zone.** An item in a zone needs only the last part of its IP (`.49`); the zone's network completes it. Without an IP, the chip shows a numeric ID as the last part (`.201` for CT 201), and the IP field says so; type an address to use another one.

**Your own values.** Lists such as Arranged as, link speed, hardware kind and item type have a **Custom…** entry for anything that isn't in the list. **Note** (free text) covers the rest.

**Places: rooms, racks, sites.** The palette's **Places** group adds frames drawn behind cards: **Room**, **Rack** (solid border), **Site** (another place with its own internet, such as your parents' house) and **Cloud provider** (hosts rented from Hetzner, AWS…). A card is inside an area when its middle is: drag it in (the frame grows to hold it, and what is beside the area makes room), select the area and click a palette entry (a quick way to fill a rack), or make the frame bigger around it. Areas nest (a rack in a room in a site). Dragging an area moves what is inside it; hold <kbd>Alt</kbd> to move the frame alone. While you drag a card over another area, its frame lights up. The area's **Type** says what kind of place it is (Room, Rack, Site, Cloud provider or Area); changing it changes the name shown for it and its border, never its name or size. The area's panel lists what is inside, the outline lists the cards under their area, and the inventory's **Location** column says where each card is ("Basement / Rack 1"; "Garage (Rack)" where the name doesn't say the kind; an item is where its host is). Search finds cards by the area's name.

**Clusters.** A **Cluster** card (Compute group, or **Type** → Cluster on a server) stands for a Proxmox, k3s or Swarm cluster. Its border is dashed and it has no ports or hardware of its own. In its panel, tick its **Nodes**: the hosts or VMs it runs on (search by name, IP or type; <kbd>Enter</kbd> adds the first match). They show as the card's NODES line. Put what runs on the cluster inside it: a zone per namespace or stack, an item per workload (Add container adds a pod, a CT in a Proxmox cluster, a Docker container in Swarm). Deleting a node takes it off the cluster. In the inventory, a cluster's **Runs on** lists its nodes, and the **Cluster** column shows which cluster a node belongs to.

**Notes and details.** Every card, chip, zone and panel has a closed **Notes and details** row at the top of its panel. Open it for things you want to keep with the diagram but not on it:

- **Notes:** free text, e.g. where the admin login is kept. Never drawn.
- **Link:** the web interface or documentation (`http://` or `https://`); **Open** opens it in a new tab. An SVG exported without redaction links the card's title to it.
- **Tags:** words to find things by in the outline, such as `backup` or `critical`. Type one and press <kbd>Enter</kbd>; tags used elsewhere are suggested.
- **Fields:** named facts such as Serial, MAC, Purchased, Warranty until, Credentials in or Rack position (suggested; any name works). On a device, tick **On card** to draw `name: value` under the OS line. Redacted exports leave those lines out (Project tab → **Hide card fields when redacted**).

**Icons.** Service icons (Proxmox, Jellyfin, UniFi…) come from the [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) collection. Pick them with **Add icon…**; a chosen icon is stored in your project file. Drag icons to change their order.

## Arrange

- **Move:** drag cards. They snap to an 8 px grid and align with other cards. Hold <kbd>Alt</kbd> to drag without snapping. Arrow keys nudge the selection (<kbd>Shift</kbd> for bigger steps).
- **Inside a device:** items flow into the zone's columns. Drag a chip to reorder it or move it to another column or group, or onto another device to move it there.
- **Resize:** drag the handles of a selected card, area or zone. A zone's handle changes its number of columns. An area (room, rack, site) has handles on all four sides and corners: grown or shrunk from the left or the top, only the frame moves, the cards in it stay where they are; one <kbd>Ctrl</kbd>+<kbd>Z</kbd> puts it back.
- **Cables and links** route themselves around cards. Drag a stretch or a corner of a selected one to give it your own route; right-click it to add a bend. While you drag, it snaps to a 4 px grid, and lines up exactly with the link's own ports, its other corners and the ports of cards nearby when it comes within a few pixels of one (a thin guide line shows it); hold <kbd>Alt</kbd> to drag without snapping. Dragging a corner in line with the next one merges them. To remove a corner, double-click it, click it (it fills in) and press <kbd>Delete</kbd>, or right-click it and choose **Remove corner**; the stretches beside it join up straight, in one undo step. A line keeps the corners it needs to get from one port to the other. **Reset route** in the link's panel, or **More → Reset all link routes**, goes back to the automatic route.
- **More → Arrange everything automatically** lays out the whole diagram from scratch. What is in an area stays in it: the cards outside any area come first, then each area with its content arranged inside, the frame fitted around it.
- **Lock** a card, area, note or panel when it is where you want it: right-click it → **Lock**, the **Lock** button in its panel, the lock at the end of its row in the outline, or <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd> (with several selected, **Locked** under **Edit them together**). A locked one shows a small lock next to its name (in the editor only, never in an export) and can't be dragged, resized, nudged or caught by a box selection or <kbd>Ctrl</kbd>+<kbd>A</kbd>; arranging, making room and dragging an area leave it where it is (a locked card in a dragged area stays put, and a locked area keeps its size). A click on its body goes through to what is behind or on it: a cable, a card in a locked area, the empty canvas (so a box selection can start on a locked area). Its name still selects it (a card's tab, an area's or note's name, the lock of the title, network table and legend), and so do the outline and the inventory; its panel says it is locked and has **Unlock**. What is inside it stays editable: select and drag its items, zones and chips, draw cables from its ports and route its cables. Delete still deletes it. One <kbd>Ctrl</kbd>+<kbd>Z</kbd> undoes a lock.

## Find things: the outline

The **Outline** tab lists every node as it is nested in your diagram: cards grouped into Places (each area with the cards inside it), Edge, Network, Devices, Servers and storage, Notes, and Panels, with zones, groups and items under their device.

- <kbd>Ctrl</kbd>+<kbd>F</kbd> opens it (also from the collapsed sidebar) and puts the cursor in **Find**. The search looks at names, ids, IP addresses (a chip's `.49` counts as its full address in the zone's network), hostnames, type, model, tags, field values, item rows, services, hardware, overlay networks and an item's **Reachable from** (`public` finds what the internet reaches; `local`, `LAN` or `VPN` what is only reachable from there). Every word must match. Rows around a match are shown for context; the count says how many matched.
- <kbd>Enter</kbd> selects the first match and shows it; a click on any row does the same (<kbd>Shift</kbd>+click adds to the selection). The canvas glides to it and zooms in when it was too far out to read.
- <kbd>↓</kbd> moves from the search into the list; <kbd>↑</kbd>/<kbd>↓</kbd>, <kbd>Home</kbd>/<kbd>End</kbd> move, <kbd>←</kbd>/<kbd>→</kbd> fold and unfold, <kbd>Enter</kbd> selects. <kbd>Esc</kbd> in the search clears it.
- **Drag a row** onto another to move a zone, group or item before or after it, or onto a device, zone or group to put it inside (the row lights up where it will go). Dropped next to a chip in another column, it takes that column. One <kbd>Ctrl</kbd>+<kbd>Z</kbd> puts it back.
- Selecting something on the canvas unfolds the outline down to it.

## The inventory: your lab as a list

**Inventory** in the toolbar (next to **Diagram**) shows every device, the internet and every item (VM, container, app, pool…) as a table: name, type, IP, hostname, network, what it runs on, location and tags. The type is what the editor calls it (NAS, Docker container, Cloud host / service), or a device's own tab text when that isn't its template's, with a capital first letter (Off-site backup, IP-KVM; the card's tab keeps it as typed). It is the same project, not a copy: what you change in one view is in the other, and the selection is shared.

The list opens for reading. **Edit** (then **Done**, or <kbd>Esc</kbd>) switches to editing: changing cells, ticking rows, adding devices.

**Reading**

- **Click a row** (or move to it with <kbd>↑</kbd> <kbd>↓</kbd>, <kbd>Home</kbd>, <kbd>End</kbd>) and the properties panel shows everything about it: IP, hostname, network with its subnet, model, OS, link (opens in a new tab), where it runs or is drawn, cluster, power, tags, fields and notes; its ports with the network and what each one is connected to; what runs on it; its other links (Wi-Fi, tunnels, flows, power, console). Click a name there to go to that row. **Show in diagram** switches to the diagram with it selected and in view (also the target icon at the end of each row), **Edit** starts editing at its row, **Copy IP** copies its address. <kbd>Esc</kbd> closes the details. A properties panel you hid (the toolbar button next to **Export image**) stays hidden when you click rows, so the table keeps its room; <kbd>Enter</kbd> or a double-click on a row shows it again with that row's details. On a narrow window, where the panel floats over the list, it comes with every row you click.
- **Columns:** the IP of a chip is its full address (`.49` completed with its network's subnet); the network is the item's own or its zone's (shown lighter), plus overlay networks such as Tailscale. **Location** (when the diagram has areas) is the room, rack or site the card is drawn in. **Columns** adds ID, Cluster (the clusters a host or VM is a node of), Connected to (the other ends of its links), Powered by (power links, with the outlet), Model, OS, Public host, Exposure (an item's Reachable from: Public or LAN / VPN), Local name, Link, Notes, and a column for every field name you use (Serial, Rack position…).
- **Group** by network (in the order of your networks, with their colour), location, host (the devices first, then each host's VMs, containers and apps under its name) or type. Each heading shows how many rows it has. Your choice of grouping, columns and sort is remembered in this browser.
- **Sort** by clicking a column header: ascending, descending, then back to the diagram's order (top to bottom, each host followed by its items). IP addresses sort by number. Grouped, the rows are sorted within each group.
- **Filter** (<kbd>Ctrl</kbd>+<kbd>F</kbd>, also while editing) works like the outline's search, and also finds devices and items by their network's name (`SERVERS`). <kbd>↓</kbd> in the filter goes to the rows. A row you edit so that it no longer matches stays where it is, dimmed, until you change the filter, sort the table or leave the inventory.
- **Problems:** the strip above the table shows how many there are (⚠ 2 problems); click it for the list: broken references (a link to a card or port that isn't there, a member of a missing overlay network, an unknown network or parent), IP addresses used by more than one device or item (an app on its host's address doesn't count), and addresses outside their network's subnet. Click one to go to its row. The table never moves for them. The **Inventory** button shows how many there are, so a file with problems says so when you open it.
- **⋯** holds **Import a device list…** (below) and **Export the list…** (also **Export list** in the toolbar, <kbd>Ctrl</kbd>+<kbd>E</kbd>): the shown columns as CSV (spreadsheets, scripts) or Markdown (a table to paste into a wiki), saved as a file or copied. With a filter on, choose the shown rows or all. **Redact private details** (on by default) replaces your domain and public IP addresses and leaves out notes, links and fields.

**Editing**

- **Change a cell:** double-click it, click the cell that has the keyboard once more, or move to it and press <kbd>Enter</kbd> or <kbd>F2</kbd>, or just start typing (the edit starts with that character). <kbd>Enter</kbd> saves, <kbd>Esc</kbd> goes back, <kbd>Tab</kbd> saves and goes on to the next cell that can be changed (<kbd>Shift</kbd>+<kbd>Tab</kbd> back); after the last one it goes to the add row. Name, IP, ID, tags (comma-separated), model, OS, public host, local name, link and fields are text. Network, type, exposure, **Connected to** (a device: a cable to a free port of the chosen card, or Wi-Fi when it is an access point) and **Runs on** (an item: moves it there) are lists: type to narrow them, <kbd>↑</kbd> <kbd>↓</kbd> move the choice without taking it, <kbd>Enter</kbd> or a click takes it. The network list offers **New network “…”** for a name it doesn't know. A chip's short `.49` address stays short while the new address is in the same subnet. Cells worked out from the diagram (location, hostname, power) say where to change them.
- Every change is one step: the status bar says what changed ("Set IP of nas to 10.0.0.5.") with **Undo**, and <kbd>Ctrl</kbd>+<kbd>Z</kbd> undoes it.
- **Tick rows** with their box, <kbd>Space</kbd> or <kbd>Ctrl</kbd>+click; <kbd>Shift</kbd>+click (or <kbd>Shift</kbd>+<kbd>↑</kbd> <kbd>↓</kbd>) ticks a range, the box in the header (or <kbd>Ctrl</kbd>+<kbd>A</kbd>) every shown row. Only rows you can see stay ticked: a filter that hides a row takes its tick away. The strip above the table then offers **Delete** (also <kbd>Delete</kbd>; one undo brings them all back), **Set network…**, **Add tag…** and **Edit them together…** (the form in the properties panel, below). <kbd>Esc</kbd> clears the ticks, a second <kbd>Esc</kbd> stops editing.
- The properties panel shows the full form of the row you click, as on the canvas.

### Add devices as a list

The quickest way to start a diagram of your own lab: **Start with a list of your devices** on the empty canvas (or **Add devices** in an empty inventory, or the add row at the foot of the list while editing). Each device needs a name; the rest is optional:

- **Type**: a list of the device types (Firewall, Switch, Access point, NAS, Server, Phone / client…). Left empty, the name decides when it says what it is (`core-switch`, `nas01`, `pfsense`, `ap-hall`, `pixel`), else it is an Other device; the field shows the guess. A printer, camera or TV (`printer-office`, `cam-door`, `tv-living`) is an Other device with that word on its tab.
- **IP** and **Network** (a network you have, or a new one by name).
- **Connected to**: the device it hangs off (the switch, the access point, the router). It gets a network cable on a free port at each end, Wi-Fi from an access point (for phones and clients, also from a router with Wi-Fi), or a tunnel to a cloud host. The line under the form says which before you add.

<kbd>Enter</kbd> in any field adds the device (in a list that is open, the first <kbd>Enter</kbd> takes the choice) and starts the next one, keeping network and **Connected to**, so a switch and everything on it go in one after another. Each device is one undo step. It is made from the same template as the palette's (with its ports) and placed in the diagram near the device it is connected to, beside the others on it; the first ones of a new diagram go right of its title and network table. Back on **Diagram** (or with **Show in diagram**), the view fits once so you see what you added.

### Edit several at once

Select several cards, chips or rows (on the canvas, in the outline or in the inventory) and the properties panel offers **Edit them together**: put them on a network, make them members of an overlay network (or take them out), set where the items among them are reachable from (the internet, or LAN / VPN only), add or remove a tag, set or remove one field, change their type (when they are all devices or all items). Each change is one step: one <kbd>Ctrl</kbd>+<kbd>Z</kbd> undoes it for all of them.

### Import a device list

**Import a device list…** (the inventory's **⋯** menu or its empty state, or **More → Import a device list**) reads a CSV file with a header row, or a JSON list of objects (also inside an object, as `{ "devices": [ … ] }`), from a script, a collector, a router's DHCP table or a spreadsheet:

| Column | What it does |
|---|---|
| `id` | the row's key in the list, for other rows' `parent` |
| `name` | the card's name (also `hostname`) |
| `ip` | its IP address (also `address`) |
| `mac` | kept as the field MAC |
| `parent` | the device it is connected to (upstream: the switch, access point or router it hangs off), or, without a medium, the device it runs on. Another row's `id` or name (the rows can be in any order), else a card of the diagram by name or key |
| `medium` | how it reaches its parent, see below. Without a parent, `wifi` links it to the access point that sends its network, and `vpn` makes it a member of the overlay network |
| `network` | a network's name, key or VLAN number; networks the diagram doesn't have yet are added |
| `kind` | what it is (also `role`): `server`, `nas`, `ap`, `switch`, `router`, `pi`, `phone`, `vps`… for a device; `vm`, `ct`/`lxc`, `docker`, `app`, `pod`, `pool` for an item; anything else becomes the tab text (`printer`). Without a kind, a name such as `printer-office`, `cam-door` or `tv-living` gives the tab text (printer, camera, tv) |

What a row with a `parent` becomes:

| `medium` | Result |
|---|---|
| `ethernet` | a device with a network cable from its parent: a free port at each end, or a new one (never the parent's WAN port) |
| `wifi` | a device with a Wi-Fi link from its parent, labelled with the parent's SSID |
| `vpn`, `wireguard`, `tailscale`… | a member of the row's network when that is an overlay network (Tailscale); else a tunnel from its parent |
| `usb`, `serial`, `hdmi` | a device with a console link from its parent |
| `bluetooth`, `zigbee` or anything else | a device with a wireless link from its parent, labelled with the medium |
| none or `virtual` (or the kind is an item type: `vm`, `ct`, `docker`…) | an item running on the parent, in its zone for that type (the zone that holds that type already, or one named like it: "Docker", "Storage" for a pool); an item that moved follows it |

`vendor` and `model` (together the card's model, "Ubiquiti U6 Lite"), `version` (the field Firmware), `available_version` (the field Update available, while it is newer), `os`, `url`, `notes` and `tags` (comma-separated) are read too; any other column becomes a field (`Serial`, `Rack position`…). A row finds its card by name, then IP, then MAC, and updates it; rows that find none are added. A row that matches a card gets the link to its parent too, unless they are linked that way already, so importing the same list again adds nothing. A row that could mean several cards (two cards with its name, and no IP or MAC to tell them apart) is skipped. New devices go where they belong: on Wi-Fi only, right of the access point in its row, or in a row below it when that is much nearer (never left of it); on an overlay network only, next to its other members; anything else at the end of its row (never into the column of the title and legend). Before anything changes, the summary lists every row under Updated, New, Skipped and Already up to date: how it found its card (by name, IP or MAC), what changes, what a new card is, the link it gets from its parent ("cable from Core Switch, port 3") or where it goes as an item, and why a row was skipped. The import is one undo step. Afterwards the diagram is fitted to the view when a card it added would be outside it; rows that only update cards leave the view as it is.

## Select and navigate

- Click selects, <kbd>Shift</kbd>+click adds to the selection, dragging on empty canvas selects with a box. <kbd>Ctrl</kbd>+<kbd>A</kbd> selects everything.
- Scroll to pan, <kbd>Ctrl</kbd> (or <kbd>⌘</kbd>) + scroll to zoom (about 10 % per notch; a trackpad pinch zooms too). Hold <kbd>Space</kbd> or the middle mouse button and drag to pan. <kbd>Ctrl</kbd>+<kbd>0</kbd> fits the diagram.
- The panels can be resized by dragging their inner edge. The sidebar collapses to the palette's icons (plus a search button that opens the outline), and the toolbar button next to **Export image** hides the properties panel. When the window gets too narrow for the canvas (also while you resize it), the sidebar folds to icons by itself; on even narrower windows the properties panel floats over the canvas and shows while something is selected. Your own choice wins: unfold the sidebar on a narrow window and it stays unfolded there. <kbd>Ctrl</kbd>+<kbd>F</kbd> unfolds it just for the search; the next resize folds it again. On narrow windows the toolbar shows icons instead of some labels; hover them for the name.
- **New diagram** starts at 100 % with the title in the top-left corner. <kbd>Ctrl</kbd>+<kbd>0</kbd> fits the diagram, up to 100 %.

## Keyboard

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>Z</kbd> / <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Z</kbd> | Undo / redo |
| <kbd>Ctrl</kbd>+<kbd>C</kbd> / <kbd>X</kbd> / <kbd>V</kbd> | Copy, cut, paste (also between browser tabs) |
| <kbd>Ctrl</kbd>+<kbd>D</kbd> | Duplicate |
| <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>L</kbd> | Lock or unlock the selection |
| <kbd>Delete</kbd> | Delete (the status bar offers Undo); with ports selected, those ports and their cables |
| <kbd>Esc</kbd> | Close a dialog or menu; otherwise let go of the selected ports, then clear the selection |
| <kbd>F2</kbd> | Rename |
| <kbd>Ctrl</kbd>+<kbd>F</kbd> | Search the outline (in the inventory: filter it) |
| <kbd>Ctrl</kbd>+<kbd>S</kbd> / <kbd>Ctrl</kbd>+<kbd>O</kbd> | Save / open a project file |
| <kbd>Ctrl</kbd>+<kbd>E</kbd> | Export an image (in the inventory: export the list) |
| <kbd>?</kbd> | Keyboard overview in the app |

In a text field, <kbd>Ctrl</kbd>+<kbd>Z</kbd> undoes your typing; <kbd>Ctrl</kbd>+<kbd>S</kbd> and <kbd>Ctrl</kbd>+<kbd>F</kbd> still work. In a list, a checkbox or a colour picker, undo, redo, save and search act on the diagram (choose from a list, press <kbd>Ctrl</kbd>+<kbd>Z</kbd>, and the choice is undone); the other keys stay with the control, and <kbd>Delete</kbd> never deletes the selected card from there.

## Project settings

The **Project** tab holds:

- the title and optional labels under it (a location, a version…)
- your domain: public hostnames are shown as `host.your-domain`
- the redaction settings: hide the domain, SSID names, the fields shown on cards and public IP addresses (a WAN or VPS address becomes `x.x.x.x`; private, Tailscale and example addresses stay)
- the theme colours (under **Theme colours**): every colour can be changed, and reset
- the editor language

The **legend** shows a row for everything your diagram uses, including only the link speeds that occur. Select it to choose rows by hand or change their text.

## Save, open, export

- **Autosave:** your diagram is saved in the browser automatically. **Save file** writes a `.homelab.json` project file, which you can open again, keep in git, or give to an AI.
- **Examples:** the empty canvas and **More** offer two: **Load example lab** (VLANs, pfSense, a managed switch, a NAS with a storage pool and a Proxmox host full of containers, a UPS, a port forward, a Basement area) and **Load small lab** (one network behind a FRITZ!Box, Wi-Fi clients, a Pi, a NAS with Docker, a UPS, a VPS reached over WireGuard and an off-site backup). Change them freely: they are copies.
- **Replacing unsaved work:** New, Open and the examples ask before they replace changes that aren't saved to a file.
- **Export image:** a PNG (1×, 1.6× or 2×) or an SVG, with the fonts embedded. **Redact private details** (on by default) replaces your domain, Wi-Fi names and public IP addresses (also in link labels: a Wi-Fi link labelled with an SSID shows its redacted name) and leaves out the fields shown on cards, so the image is safe to post. Notes, links and tags are never drawn. **Redacted preview** in the toolbar shows that on the canvas.
- **More → Copy project as JSON / Open project from clipboard:** move a diagram to or from an AI chat.
- **Version and preview:** the foot of **More** shows the editor's version and links to the [preview of the next version](https://goblinmine.github.io/homelab-diagram/next/), built from `main` after every change. The preview has a **Preview** pill in the top bar and keeps its diagrams apart from the release version: on its first start it offers **Open a copy of your diagram from the release version**, and the original stays as it is.

### Coming from the old Python tool

**Open** also reads the `inventory.yaml` of the original script (`legacy` branch). The cables are worked out from the switch port list, and the editor arranges everything. Guests become items; apps listed on a Pi, a NAS or a laptop become an item each (in an "Apps" zone when there are many); storage pools and volumes become pool items in a "Storage" zone of the device they are on (a TrueNAS VM's pools go to its host), with their disk groups as the pool's disks ("data · RAIDZ1" as role and layout) and the used text as how full they are; cloud services become cloud hosts next to the internet; a cluster section (a name with its own list of nodes) becomes a cluster card with those nodes. Containers listed under `stacks:`, or on a host whose type or OS names Docker, become Docker items. Hosts marked `tailscale: true` (or with a tailnet address), and devices listed under a tailnet section (`tailnet.devices`), become members of a Tailscale overlay network (the file's own Tailscale network when it has one). What the old file describes in words becomes links where it names something in the file:

- **port forwards** (and `public_routes`): a Flow from the internet to the container, app, service or device they point to (by name, an app's row, a host name, "CT 154" or an IP address), labelled with the ports (`80, 443/tcp`); what a forward is for goes into the target's notes
- **the media pipeline**: Flows between its steps, in order (request → indexers → download → share → player); a share is the storage pool it lives on, and who mounts a share gets a Flow to it
- **backups**: Flows from step to step, or from a job's source to its target
- **mounts** of a host: a Flow from the host to the pool with the shares as its label
- **LACP** (two switch ports to the firewall): one bond of two cables
- **`link: wifi`** (with an SSID): a Wi-Fi link from the access point or router that sends it; **`link: wired`** or **`connection: "router lan2"`**: a cable to that device and port (or the only switch or router); a mesh access point or a host whose uplink is wireless: a Wi-Fi link from the router

What names nothing (or several things) stays in a note or a field. The report says how many links it made of each kind, which steps or forwards it kept and why, and what else to check: link speeds (the old file has none) and the ports of hosts it cabled. **Layers** hides a kind of link if the diagram gets busy. Save the result as a `.homelab.json`.

**Older project files.** A `.homelab.json` saved by an earlier version (file format 1 with "guests", format 2 with "cables") opens without a message and looks the same; saving writes format 3.

## Working with an AI

An AI can write a project file that you open, or, connected over MCP, change the diagram in your tab while you watch (below).

The project file is plain JSON, described by the [JSON Schema](../schema/homelab-diagram.schema.json). [`CLAUDE.md`](../CLAUDE.md) tells an AI agent how to interview you about your lab and write the file. Positions are optional: open the file and the editor arranges everything.

With [Claude Code](https://claude.com/claude-code), open this repository and say *"help me make a diagram of my homelab"*. Other agents can use `CLAUDE.md` and the schema the same way. Icons named in the file are downloaded when you open it; a name the icon collection doesn't have shows the name's first letter on the card: click the card and pick another icon.

### Let an AI assistant edit the diagram

An assistant that speaks MCP (Model Context Protocol), such as Claude Code, can read and change the diagram open in your tab: it asks about your lab and adds networks, devices, VMs, cables and Wi-Fi links one round at a time, and you drag the cards into shape as it goes. It needs the editor's own server (the download, Docker or `dotnet run`); the online version has none, so its status bar has no **Connect an assistant**.

- **Connect:** **Connect an assistant** in the status bar shows the command that adds the editor to Claude Code, with this editor's address, and **Copy**: `claude mcp add --transport http homelab-diagram http://127.0.0.1:4780/mcp` (another port when the server had to pick one). Run it once in a terminal; Claude Code keeps it. **Other assistants** gives the address for any MCP client that connects over HTTP. Claude Desktop starts a program instead: the [README](../README.md#connect-an-ai-assistant-mcp) has its entry.
- **Allow:** the first time the assistant uses the diagram, the tab asks **Allow an AI assistant?** (with the assistant's name, when it gives one). **Allow** lets it read and change this diagram until you click **Disconnect**, reload or close the tab; nothing is remembered after that. **Not now** turns it away, and it is told not to try again until you ask. Without an answer the question closes after a minute. What the assistant reads (the diagram as it is, not redacted) goes to its provider.
- **While it works:** the status bar shows **Assistant connected** (**Assistant working…** during a call) and **Disconnect**; after **Disconnect** its next call asks again. Each change is one undo step named after what it did ("Assistant: add device nas", "Assistant: connect nas to switch"): the status bar says it with **Undo**, and <kbd>Ctrl</kbd>+<kbd>Z</kbd> undoes it like any other step. The assistant can take back its own last step, never one of yours. Cards it adds are placed as when you add them and brought into view. You can keep working meanwhile; while you drag something, its change waits a moment for you to let go (then the assistant tries again). Its changes are autosaved like yours; save the file as usual.
- **Several tabs:** its calls go to the tab where you clicked **Allow**; when none has, to the tab you used last, which asks.
- **When it can't reach the diagram:** with no editor tab open, the assistant is told to ask you to open the editor. MCP doesn't keep the local server running: it stops about 10 seconds after the last tab closes, as always. A browser may pause a tab in the background; then the assistant asks you to bring the editor tab to the front.
- **A hosted server or Docker** offers MCP only with a token (`HOMELAB_MCP_TOKEN`, see the [README](../README.md#connect-an-ai-assistant-mcp)); without it there is no **Connect an assistant**. The command in the dialog then has a place for the token, which the assistant's program sends with every call, and each browser enters it once in the dialog before its tab takes calls.
