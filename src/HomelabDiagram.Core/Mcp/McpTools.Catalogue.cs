namespace HomelabDiagram.Core.Mcp;

// The tools as data: name, title, description (for the model) and the JSON Schema of the arguments. Names and argument names
// are the contract (WP2 implements them, the server lists them, the docs quote them): rename only with all three.
public static partial class McpTools
{
    private static McpTool Reader(string name, string title, string description, string schema) =>
        new(name, title, description, schema) { ReadOnly = true, Idempotent = true };

    private static McpTool Adder(string name, string title, string description, string schema) =>
        new(name, title, description, schema);

    private static McpTool Changer(string name, string title, string description, string schema) =>
        new(name, title, description, schema) { Destructive = true };

    private const string NoArgs = """{"type":"object","properties":{},"additionalProperties":false}""";

    private static List<McpTool> Catalogue() =>
    [
        // ------------------------------------------------------------------ reading
        Reader("get_overview", "Overview of the diagram",
            """
            Start here. The diagram's title and file, its networks (key, VLAN, subnet, policy), and an outline with one line per device, zone and item: id "name" · type · ip · network · → what it is linked to · location (room, rack), zones and items indented under the device they run on. Ends with the areas, counts and the number of problems. With under: only that device and what runs on it, or what is in that area.
            """,
            """
            {"type":"object","properties":{
              "under":{"type":"string","description":"Id of a device, zone or area: only it and what is in it."},
              "limit":{"type":"integer","minimum":1,"maximum":2000,"description":"Most outline lines (default 300); the rest is counted."}
            },"additionalProperties":false}
            """),

        Reader("find", "Find cards",
            """
            Finds devices, items, zones and areas by anything you remember about them: name, id, IP, hostname, type (NAS, VM, Docker, Rack), model, tag, a field's value, a service or app, a network, exposure (public, local, LAN, VPN) or the room or rack it is in. Every word must match (case-insensitive). Returns id, kind, name and what matched; networks too, by key, name or subnet. The other tools take ids: use this to turn a name into one.
            """,
            """
            {"type":"object","properties":{
              "query":{"type":"string","minLength":1,"description":"Words that must all match."},
              "limit":{"type":"integer","minimum":1,"maximum":200,"description":"Most hits (default 50)."}
            },"required":["query"],"additionalProperties":false}
            """),

        Reader("get_node", "Details of a card, link or network",
            """
            Everything about one node: its JSON as in the project file, what is inside it, its links (kind, ports, the other end), its free ports, where it is (room, rack) and where it is drawn (x, y, width × height in diagram px). Also takes a link's id (its JSON, ends and route as drawn: its corners in diagram px and the cards and links it runs under or on top of) or a network's key (its JSON and what uses it). Read it before update_node to see the current values, e.g. the whole ports or services list you are about to replace.
            """,
            """
            {"type":"object","properties":{
              "id":{"type":"string","description":"Id of a node or link, or a network's key."}
            },"required":["id"],"additionalProperties":false}
            """),

        Reader("list_templates", "List the types",
            """
            The built-in types (templates), grouped as in the editor's palette: id, name, what it makes (device role and tab text, item type, kind of place) and a one-line description. Pass an id as template to add_device, add_node and update_node: sbc for a Raspberry Pi or mini PC, nas, switch, ap, isp (the ISP's box, also with Wi-Fi), firewall, cloud (VPS, off-site service), ups; docker, vm, ct, app, pod, pool for items; room, rack, site for areas.
            """,
            NoArgs),

        Reader("get_problems", "List problems",
            """
            What the editor's Inventory lists under Problems: broken references (a network, port or card that doesn't exist), two cards with one IP, an IP outside its network's subnet, a bond with one cable. Each with its message and the node and link it is about. Call it after each round of changes and fix what you caused; changing tools also report the problems they brought in (new_problems).
            """,
            NoArgs),

        Reader("render", "Draw the diagram",
            """
            A PNG of the diagram as the editor draws it, or a close-up of some cards (ids: the part around those cards and the links between them, with a margin; whatever else lies there shows too). Use it at milestones to check the layout and what the user sees; not after every change (images cost many tokens, and the user watches the live tab). The answer says which part of the diagram (in diagram px) the image shows, for route_link. Big gaps or crowded cards: arrange.
            """,
            """
            {"type":"object","properties":{
              "ids":{"type":"array","items":{"type":"string"},"description":"Show the part around these cards (ids of top-level nodes or of nodes inside them, which count as their card); default the whole diagram."},
              "max_px":{"type":"integer","minimum":256,"maximum":4096,"default":1568,"description":"Longest side of the image in pixels."},
              "redacted":{"type":"boolean","default":false,"description":"Draw it as a redacted export: domain, SSID names and public IPs replaced, shown fields left out."}
            },"additionalProperties":false}
            """),

        // ------------------------------------------------------------------ changing
        Adder("add_device", "Add a device",
            """
            Adds one device (a box with its own hardware, or a host you rent) and places it beside its kind. template says what it is (list_templates; default: what the name suggests, nas01 → NAS, else Other device); template internet adds the internet cloud. network is a network's key, name or VLAN number (a new one is added). connected_to links it from its upstream the way the editor does: a cable into a free port at both ends (ports are added when none is free), Wi-Fi from an access point (and from a box with SSIDs to a phone or client), a tunnel to or from a cloud host, the internet's line (a tunnel into the box's WAN port), power from a UPS or PDU. medium says how it reaches connected_to when that guess is wrong, as in add_devices: wifi for a phone or laptop on the ISP box's or router's Wi-Fi, ethernet for a cable, vpn, powerline, bluetooth, zigbee, usb. Anything else goes into props, as in the project file. For many devices use add_devices.
            """,
            """
            {"type":"object","properties":{
              "name":{"type":"string","minLength":1,"description":"Its name, usually the hostname (shown in the card's tab)."},
              "template":{"type":"string","description":"A device template id: isp, firewall, cloud, switch, ap, server, nas, sbc, cluster, workstation, client, kvm, iot, device, ups, pdu; or internet for the internet cloud."},
              "ip":{"type":"string","description":"Its address (192.168.1.10). DHCP: it gets one by DHCP (the property dhcp)."},
              "network":{"type":"string","description":"Its network: key, name or VLAN number."},
              "connected_to":{"type":"string","description":"Id of the device it hangs off: switch, access point, router, the internet node (for the ISP box), a UPS, or the host it has a tunnel to."},
              "medium":{"type":"string","description":"How it reaches connected_to: ethernet (a cable), wifi, vpn (a tunnel; a member of an overlay network), powerline, bluetooth, zigbee or another radio, usb or serial (a console cable). Default: Wi-Fi from an access point and from a box with SSIDs to a phone or client, a tunnel to or from a cloud host, else a cable. Without connected_to, wifi links it from the access point that sends its network."},
              "props":{"type":"object","additionalProperties":true,"description":"More properties as in the project file: model, os, type, icons, vlan, trunk, ports, showPortRow, portRows (2 = the port row in two rows, as on a 24- or 48-port switch), portOrder (with two rows: columns = 1 above 2, the default; rows = the first half on top), portRowSides (with two rows: true = links leave at the top from the upper row, at the bottom from the lower), hardware, services, serviceColumns (1–4: services side by side; 1 = one below the other; default up to 3), ssids, overlays, members, dhcp, interfaces [{name, ip, dhcp, internal, vlan}] (its other addresses: a second NIC, a firewall's VLAN interfaces; ip is the main one), host (photos = photos.<domain>; end a full name with a dot), internal, config, connections (ordered device shortcuts with protocol ssh, https, http, rdp, vnc or telnet and optional name, host, port, username for ssh or path for web), url, notes, tags, fields. Never id, kind, parent, x or y."}
            },"required":["name"],"additionalProperties":false}
            """),

        Adder("add_devices", "Add or update many devices",
            """
            Adds or updates many devices and items in one step, like the editor's device-list import. A row updates the card with the same name, else IP, else MAC, and adds the rest. parent is what the row is connected to (upstream: switch, access point, router), with medium ethernet (a cable into free or added ports), wifi, vpn (a member of the row's overlay network, else a tunnel), powerline, bluetooth or zigbee; with no medium, medium virtual, or an item kind (vm, ct, docker, app, pod, pool) the row runs inside parent as an item. parent may name another row (by id or name, in any order) or a card. Other keys become fields. dry_run reports what would happen without changing anything.
            """,
            """
            {"type":"object","properties":{
              "rows":{"type":"array","minItems":1,"maxItems":500,"items":{"type":"object","properties":{
                "id":{"type":"string","description":"The row's key, for other rows' parent."},
                "name":{"type":"string"},
                "ip":{"type":"string"},
                "dhcp":{"type":"boolean","description":"Gets its address by DHCP; with an ip: a reserved one."},
                "mac":{"type":"string"},
                "parent":{"type":"string","description":"Upstream device, or the host it runs on: another row's id or name, or a card's id or name."},
                "medium":{"type":"string","description":"ethernet, wifi, vpn, powerline, bluetooth, zigbee or another radio; virtual or none = runs inside parent."},
                "network":{"type":"string","description":"A network's key, name or VLAN number; an overlay network makes it a member."},
                "kind":{"type":"string","description":"A device template or role (server, nas, ap, switch, router, pi, phone, vps…) or an item type (vm, ct, docker, app, pod, pool)."},
                "vendor":{"type":"string"},
                "model":{"type":"string"},
                "version":{"type":"string","description":"Firmware or software version (the field Firmware)."},
                "available_version":{"type":"string","description":"A newer version (the field Update available)."},
                "os":{"type":"string"},
                "url":{"type":"string"},
                "notes":{"type":"string"},
                "tags":{"type":["array","string"],"items":{"type":"string"}}
              },"additionalProperties":{"type":["string","number","boolean"]}}},
              "dry_run":{"type":"boolean","default":false,"description":"Only report what each row would do."}
            },"required":["rows"],"additionalProperties":false}
            """),

        Adder("add_node", "Add an item, zone, group, area, note or card",
            """
            Adds a node that is not a device. item: a VM, container, app, pod or storage pool, inside a device (a wide card), a zone or a group (a chip), or inside an item one level deep (a TrueNAS VM's pools, a Docker VM's containers: the VM is then drawn as a card with them inside). zone: a bordered area inside a device, such as DMZ, Docker or Storage. group: an optional heading inside a zone. area: a frame for a place (room, rack, site, cloud provider); in_area puts it into another one. note: free text. card: a card of the user's own for what the network's cards don't show: a title and a line under it (note), free text (text), a table of rows (the port forwards: key = the port, name = where it goes, note = what for, badges = TCP/UDP) and a footnote (footer); and boxes with arrows between them, such as a media pipeline (who connects to whom and why) or where the backups go: each box is an item with the card as parent, and each arrow a flow link between two boxes (connect, label = why). A box takes name, icons, type, ref, note, rows and border (dashed, or dotted for what is outside the lab: users, websites), or of = the id of the device or item it stands for, whose name, icon and note it shows while it leaves them out. The editor lays the boxes out along the arrows (the card's direction: down or right); don't set cell. Boxes are not in the inventory. template (list_templates) gives an item its type and icon, or an area its kind of place. Properties as in the project file go into props.
            """,
            """
            {"type":"object","properties":{
              "kind":{"type":"string","enum":["item","zone","group","area","note","card"]},
              "parent":{"type":"string","description":"Where it goes: a device (item, zone), a zone (group, item), a group (item), an item that isn't inside an item (item) or a card (item: a box). Not for area, note and card."},
              "in_area":{"type":"string","description":"For an area, note or card: the id of the area to put it in. Default: beside the diagram."},
              "template":{"type":"string","description":"vm, ct, docker, app, pod or pool for an item; zone; group; room, rack, site, provider or area for an area; note; card or port-forwards for a card."},
              "props":{"type":"object","additionalProperties":true,"description":"item: name, type (CT, VM, DOCKER, APP, POD, POOL, SHARE, ZB…; at most 16 characters), ref (VMID or name), ip (.49 inside a zone), vlan, icons, note, host, exposure (public or local), internal, interfaces [{name, ip, dhcp, internal, vlan}] (addresses besides ip), docker, clusterNode, rows [{icon, name, host or note}], column, columns (1–4: the items inside it side by side, on a wide card in a device), overlays; a POOL's disks and use: pool {usedPercent, warnPercent (the bar turns orange from here, default 85), free, usable, layout (summary, default counted from the disks), vdevs [{role (data, special, log, cache, spare), layout (RAIDZ1, mirror, stripe, single disk, SHR…), disk (hdd, ssd or nvme), count, model, note}]}, its datasets or shares as rows. zone: name, vlan, note, columns. group: name, column. area: name, place, note, dashed. note: text. card: name, note, text, rows [{key, icon, name, note, badges}], footer, direction (down or right). A box (item in a card): name, type, ref, note, icons, rows, vlan (its colour), border (dashed or dotted), of. All: url, notes, tags, fields."}
            },"required":["kind"],"additionalProperties":false}
            """),

        Changer("update_node", "Change a card",
            """
            Changes a node's properties, as in the project file (name, ip, model, os, vlan, trunk, ports, connections, services, hardware, ssids, rows, overlays, members, icons, a pool's disks and use in pool, url, notes, tags, fields…). Each key in props replaces the old value: a list or object is replaced whole, so send every port, service, row or the whole pool (read them with get_node first); null removes a property. serviceColumns (1–4) sets how many columns a device's services are drawn in (1: one below the other; null: up to 3); their order is the order of the services list. Ports that disappear take their cables with them. template changes what it is, as the editor's Type does (name, addresses, ports, cables and children stay). Moving it elsewhere is move_node.
            """,
            """
            {"type":"object","properties":{
              "id":{"type":"string"},
              "props":{"type":"object","additionalProperties":true,"description":"Properties to set; null removes one. Device connections replaces the entire ordered array of shortcuts (protocol ssh, https, http, rdp, vnc or telnet; optional name, host, port, username for ssh or path for web). Never id, kind, parent, x or y."},
              "template":{"type":"string","description":"A template id of the same kind (device, item, area) from list_templates."}
            },"required":["id"],"additionalProperties":false}
            """),

        Adder("connect", "Link two cards",
            """
            Adds a link from a to b. kind: cable (network cable, port to port; from_port/to_port default to a free port, or a new one), wireless (Wi-Fi from the access point or router to the client; label = the SSID), tunnel (WireGuard or site-to-site VPN, the internet line to the ISP box), power (from the UPS or PDU to what it feeds; label = the outlet), console (KVM, serial, a UPS's USB to the host it shuts down; with type = a link type key from get_overview, drawn in that link type's look: HDMI, USB, audio…), flow (data a → b: port forward from the internet, label 443/tcp; reverse proxy to an app, label = host name; backup from the pool to its target; mount from a host to a pool, label = the shares), powerline (network over the mains wiring between two devices, or two powerline adapter cards (template plc); label = the rate, e.g. 600 Mbit/s; network = what it carries). Default kind: what the editor picks for the two cards (the internet and a box: the tunnel into its WAN port). Wi-Fi, power and flows end on the card, without ports. Link aggregation: one connect per member cable, each with the same bond.
            """,
            """
            {"type":"object","properties":{
              "from":{"type":"string","description":"Id of end a: the upstream end of a cable, the access point, the UPS, where a flow starts."},
              "to":{"type":"string","description":"Id of end b."},
              "kind":{"type":"string","enum":["cable","wireless","tunnel","power","console","flow","powerline"]},
              "from_port":{"type":"string","description":"Port id on from. Without kind, a port of a port type that makes console links (get_overview lists port types) gives the link its kind and link type."},
              "to_port":{"type":"string","description":"Port id on to."},
              "speed":{"type":"string","description":"Cable speed: 10G, 5G, 2.5G, 1G (default) or 100M."},
              "label":{"type":"string"},
              "network":{"type":"string","description":"Network key. Wi-Fi, tunnels and powerline: the line's colour. Cable: the untagged network of both ports where they have none."},
              "bond":{"type":"string","description":"The bond's name (LACP, lagg0), the same on each of its cables."},
              "type":{"type":"string","description":"Key of one of the project's link types (get_overview lists them): a console link drawn in its look. Add a link type with apply_commands addLinkType."}
            },"required":["from","to"],"additionalProperties":false}
            """),

        Changer("set_network", "Add or change a network",
            """
            Adds a network (leave out id) or changes one (id = its key). A VLAN has a vlan number (its key defaults to that number, its tag to VLAN n); a plain LAN has none (many labs have just one). overlay makes it an overlay network (Tailscale, ZeroTier, NetBird): devices and items join with overlays: [key] instead of cables. Ports, devices, zones, items and links refer to networks by key.
            """,
            """
            {"type":"object","properties":{
              "id":{"type":"string","description":"Key of the network to change; leave out to add one."},
              "name":{"type":"string","description":"LAN, IoT, Guest, DMZ, Tailscale… Needed to add one."},
              "subnet":{"type":"string","description":"CIDR: 192.168.1.0/24."},
              "vlan":{"type":["integer","null"],"minimum":1,"maximum":4094,"description":"802.1Q VLAN ID; null makes it a plain network."},
              "tag":{"type":"string","description":"Text before the name for a network that isn't a VLAN (WireGuard, tailnet)."},
              "color":{"type":"string","pattern":"^#[0-9a-fA-F]{6}$"},
              "note":{"type":"string","description":"One-line policy for the network table (trusted; no internet; guests only)."},
              "overlay":{"type":"boolean"},
              "dhcp":{"type":"boolean","description":"A DHCP server hands out addresses in it."}
            },"additionalProperties":false}
            """),

        Changer("move_node", "Move into another container",
            """
            Moves an item, zone or group into another device, zone or group, or an item into an item (a pool into its TrueNAS VM; one level deep) (as the editor's Move to… does; it goes last there), or a top-level card into an area (room, rack, site) frame: the area's content is then laid out again in tiers (ISP box, firewall, switches, devices, servers) and its frame fitted round it, growing the areas around it. The editor picks its place there. After moving many cards, call arrange once.
            """,
            """
            {"type":"object","properties":{
              "id":{"type":"string"},
              "into":{"type":"string","description":"Id of a device (for an item or zone), a zone (group or item), a group (item), an item that isn't inside an item (item), or an area (a top-level card)."}
            },"required":["id","into"],"additionalProperties":false}
            """),

        Changer("arrange", "Arrange the diagram",
            """
            Lays the diagram out again, as the editor's Arrange does: the cards in tiers (internet and cloud hosts, ISP box, firewall, switches, devices, servers, clusters, UPS), the areas (rooms, racks, sites) packed round them without big gaps, each area's content in the same tiers with its frame fitted round it. With area: only what is in that area (the areas round it grow, or are arranged too when it no longer fits). Locked cards stay. Links with an end on a moved card lose their hand-made routes: the editor routes them again. Call it after adding areas and moving cards into them, or when render shows big gaps, cards far apart or links tangled. The answer says how much moved and the diagram's size before and after.
            """,
            """
            {"type":"object","properties":{
              "area":{"type":"string","description":"Id of an area (room, rack, site): arrange only its content. Default: the whole diagram."}
            },"additionalProperties":false}
            """),

        Changer("place_cards", "Place cards at a position",
            """
            Puts top-level cards at a position, as when the user drags them there: when they ask for a certain layout ("the NAS left of the switch"), or to fix a spot that arrange leaves wrong. Otherwise leave it to the editor, which places new cards and arranges the diagram. x and y are the card's top-left corner in diagram px (get_node gives cards' bounds in them, render the picture); leave 60 px or more between cards for the links. An area takes what is inside it along. A card whose middle is inside an area's frame belongs to that area. Cards cabled or linked get new routes, except routes made by hand. The answer warns when cards lie on top of each other.
            """,
            """
            {"type":"object","properties":{
              "cards":{"type":"array","minItems":1,"maxItems":200,"items":{"type":"object","properties":{
                "id":{"type":"string","description":"Id of a top-level card or area."},
                "x":{"type":"number","description":"Left edge, diagram px."},
                "y":{"type":"number","description":"Top edge, diagram px."}
              },"required":["id","x","y"],"additionalProperties":false}}
            },"required":["cards"],"additionalProperties":false}
            """),

        Changer("route_link", "Route a link by hand",
            """
            Sets the route of one link by hand, as when the user drags it, or gives it back to the editor (reset). Only to fix a route that looks wrong in render (through a card, on top of another link) and that arrange doesn't fix; the editor routes every link by itself. points are the corners in diagram px (get_node gives cards' bounds and a link's current route in them): from end a the line runs up or down to the first point's height and across to it, then the same to each next point, then across and up or down into end b. Give an orthogonal path's corners and it runs exactly through them. side_a and side_b pick the edge each end touches (top, bottom, left, right; a cable's port only top or bottom); an end slides along its edge to line up with the first or last point where it can. The answer gives the route as drawn and what it still runs under or on top of. A bond's cables follow its first cable: route that one.
            """,
            """
            {"type":"object","properties":{
              "id":{"type":"string","description":"The link's id."},
              "points":{"type":"array","maxItems":40,"items":{"type":"array","minItems":2,"maxItems":2,"items":{"type":"number"}},"description":"Corners [x, y] in diagram px, from end a to end b."},
              "side_a":{"type":"string","enum":["top","bottom","left","right"],"description":"The edge end a touches. Default: the one it touches now."},
              "side_b":{"type":"string","enum":["top","bottom","left","right"],"description":"The edge end b touches. Default: the one it touches now."},
              "reset":{"type":"boolean","description":"true: forget the hand-made route; the editor routes the link again."}
            },"required":["id"],"additionalProperties":false}
            """),

        Changer("remove", "Delete",
            """
            Deletes nodes (with everything inside them and their links), links, and networks (by key; what refers to them loses the reference), in one step.
            """,
            """
            {"type":"object","properties":{
              "ids":{"type":"array","minItems":1,"items":{"type":"string"},"description":"Ids of nodes and links, keys of networks."}
            },"required":["ids"],"additionalProperties":false}
            """),

        Changer("apply_commands", "Run editor commands",
            $$$"""
            Runs editor commands as one undo step, all or nothing: for what the other tools don't cover, such as ports, link details, project settings and layers. Each command is an object with op and that command's fields (camelCase; props as in update_node). Ops: {{{string.Join(", ", AllowedOps)}}}. Examples: {{{string.Join(" ", CommandExamples)}}}
            """,
            $$$"""
            {"type":"object","properties":{
              "commands":{"type":"array","minItems":1,"maxItems":200,"items":{"type":"object","properties":{
                "op":{"type":"string","enum":[{{{string.Join(",", AllowedOps.Select(o => $"\"{o}\""))}}}]}
              },"required":["op"],"additionalProperties":true}},
              "label":{"type":"string","description":"What the step does, for the undo menu (after Assistant: )."}
            },"required":["commands"],"additionalProperties":false}
            """),

        Changer("undo_last", "Undo the last assistant step",
            """
            Takes back the last change if it was made by a tool (its undo step starts with Assistant:). Refuses when the user changed something since, so it never undoes their work.
            """,
            NoArgs),
    ];
}
