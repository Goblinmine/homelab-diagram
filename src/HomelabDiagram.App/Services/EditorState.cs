using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Import;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.App.Services;

/// <summary>What is selected: nodes (any depth), one cable, or several (<see cref="Cables"/>).</summary>
public sealed record Selection(IReadOnlySet<string> Nodes, string? Cable)
{
    public static readonly Selection Empty = new(new HashSet<string>(), null);
    /// <summary>Two or more links selected together, in the order they were picked; <see cref="Cable"/> is null then. A bond is
    /// in it once, as one of its cables.</summary>
    public IReadOnlyList<string> Cables { get; init; } = [];
    public bool IsEmpty => Nodes.Count == 0 && Cable is null && Cables.Count == 0;

    /// <summary>These links: none, one or several.</summary>
    public static Selection OfCables(IReadOnlyList<string> ids) =>
        ids.Count > 1 ? Empty with { Cables = ids } : new(new HashSet<string>(), ids.Count == 1 ? ids[0] : null);
    public string? Single => Nodes.Count == 1 ? Nodes.First() : null;
}

// Drafts survive a change of selection, but never enter project files or undo history.
internal sealed record ConnectionDraft(ImmutableList<DeviceConnection> Entries, int Index, DeviceConnection Entry, string Port);

/// <summary>
/// The open project: undo history, current layout, selection and the redaction preview.
/// Every change goes through <see cref="Dispatch"/> (or Preview/Commit for drags).
/// </summary>
public sealed class EditorState
{
    internal Dictionary<string, ConnectionDraft> ConnectionDrafts { get; } = new();
    private readonly LayoutCache _cache = new();
    private static readonly ConditionalWeakTable<SvgEl, string> Markup = new();

    public History History { get; private set; } = new(new Project());
    public Project Project => History.Current;
    private DiagramLayout? _layout;
    /// <summary>The diagram laid out and routed. Behind the inventory it is worked out only when something asks for it (the
    /// canvas coming back), so editing the list doesn't route every link after each change.</summary>
    public DiagramLayout Layout => _layout ??= _cache.Build(Project, Options);
    public Selection Selection { get; private set; } = Selection.Empty;
    public bool RedactedPreview { get; private set; }
    public string? FileName { get; set; }
    public string? LastError { get; private set; }
    public int Version { get; private set; }

    /// <summary>Raised after every change (project, selection, preview mode).</summary>
    public event Action? Changed;
    /// <summary>Raised when the project itself changed (for autosave).</summary>
    public event Action? ProjectChanged;

    private readonly Func<string, string> _localize;
    private readonly Microsoft.Extensions.Localization.IStringLocalizer<Resources.Strings> L;

    public EditorState(Microsoft.Extensions.Localization.IStringLocalizer<Resources.Strings> l)
    {
        L = l;
        _localize = s => l[s];
        History.Changed += OnHistoryChanged;
        Relayout();
    }

    public RenderOptions Options => new() { Editor = true, Redacted = RedactedPreview, Localize = _localize };

    /// <summary>Options for an export (same language as the UI).</summary>
    public RenderOptions ExportOptions(bool redacted) => new() { Editor = false, Redacted = redacted, Localize = _localize };

    public static string MarkupOf(SvgEl el) => Markup.GetValue(el, e => e.ToMarkup());

    /// <summary>"diagram" (the canvas) or "inventory" (the table of every device and item).</summary>
    public string View { get; private set; } = "diagram";
    public bool InInventory => View == "inventory";

    public void SetView(string view)
    {
        if (view == View) return;
        View = view;
        // a hint about the other view ("Runs on comes from…") is out of place now; a message with Undo stays
        if (!InfoUndoable) LastInfo = null;
        Changed?.Invoke();
    }

    /// <summary>The inventory is in edit mode (cells, checkboxes, the add row); else it is a list to read, and the properties
    /// panel shows the selected row's details instead of its form.</summary>
    public bool InventoryEditing { get; private set; }

    public void SetInventoryEditing(bool on)
    {
        if (on == InventoryEditing) return;
        InventoryEditing = on;
        Changed?.Invoke();
    }

    private Project? _rowsFor, _problemsFor, _areasFor;
    private IReadOnlyList<InventoryRow> _rows = [];
    private IReadOnlyList<Problem> _problems = [];
    private AreaMap _areas = AreaMap.Empty;

    /// <summary>The inventory's rows for the current project (worked out once per change).</summary>
    public IReadOnlyList<InventoryRow> InventoryRows
    {
        get
        {
            if (!ReferenceEquals(_rowsFor, Project)) (_rows, _rowsFor) = (Inventory.Rows(Project, Areas, s => L[s].Value), Project);
            return _rows;
        }
    }

    /// <summary>Which area (room, rack, site) each card is in, by where it is drawn (worked out once per change).</summary>
    public AreaMap Areas
    {
        get
        {
            if (!ReferenceEquals(_areasFor, Project))
                (_areas, _areasFor) = (Project.TopLevel.Any(n => n is AreaNode) ? HomelabDiagram.Core.Layout.Areas.Of(Project, CardBounds()) : AreaMap.Empty, Project);
            return _areas;
        }
    }

    /// <summary>What search finds a node by besides its own texts: the names of the areas it is in ("Rack 1").</summary>
    public IEnumerable<string?> AreaTerms(Node n) =>
        Areas.IsEmpty ? [] : Areas.Chain(DiagramLayout.TopLevelOf(Project, n.Id)).Select(a => a.Name);

    /// <summary>Ids of the areas a node is drawn in (its card's), innermost last; empty when there are none.</summary>
    public IEnumerable<string> AreasAround(string id) =>
        Areas.IsEmpty ? [] : Areas.Chain(DiagramLayout.TopLevelOf(Project, id)).Select(a => a.Id);

    /// <summary>Broken references, duplicate IPs and IPs outside their subnet in the current project (worked out once per change).</summary>
    public IReadOnlyList<Problem> Problems
    {
        get
        {
            if (!ReferenceEquals(_problemsFor, Project)) (_problems, _problemsFor) = (HomelabDiagram.Core.Model.Problems.Check(Project), Project);
            return _problems;
        }
    }

    /// <summary>A problem's text in the editor's language, with its values filled in.</summary>
    public string Describe(Problem p) => L[p.Text, [.. p.Args]];

    /// <summary>Why something was refused, in the editor's language.</summary>
    public string Describe(ErrorText e)
    {
        if (e.Args.Count == 0) return L[e.Text];
        try { return L[e.Text, [.. e.Args.Select(a => a is ErrorText inner ? Describe(inner) : a)]]; }
        catch (FormatException) { return e.ToString(); }
    }

    /// <summary>What an import reports, in the editor's language.</summary>
    public string Describe(ImportWarning w) => L[w.Text, w.Cause is { } cause ? [.. w.Args[..^1], Describe(cause)] : w.Args];

    /// <summary>An exception's message, in the editor's language when it is one of ours.</summary>
    public string Describe(Exception e) => e is IExplained ours ? Describe(ours.Reason) : e.Message;

    private void OnHistoryChanged()
    {
        LastInfo = null;
        InfoUndoable = false;
        Relayout();
        AfterLayout();
    }

    private void AfterLayout()
    {
        PruneSelection();
        foreach (var id in ConnectionDrafts.Keys)
            if (Project.Find(id) is not DeviceNode) ConnectionDrafts.Remove(id);
        Version++;
        ProjectChanged?.Invoke();
        Changed?.Invoke();
    }

    private void Relayout() => _layout = InInventory ? null : _cache.Build(Project, Options);

    /// <summary>The cards' rectangles as drawn now: from the layout, or (behind the inventory) the cards alone, unrouted.</summary>
    public Dictionary<string, Rect> CardBounds() =>
        (_layout?.Nodes ?? _cache.Nodes(Project, Options)).ToDictionary(kv => kv.Key, kv => kv.Value.Bounds);

    /// <summary>The theme as drawn (with the project's colour overrides), without laying out the diagram.</summary>
    public HomelabDiagram.Core.Themes.Theme Theme =>
        _layout?.Ctx.Theme ?? HomelabDiagram.Core.Themes.Theme.Load(Project.Theme).With(Project.ThemeColors);

    public CommandResult Dispatch(Command c)
    {
        // a card the command makes bigger pushes the cards it now covers out of the way, in the same undo step
        if (!History.InPreview)
            c = MakeRoom.With(Project, c, Options, CardBounds());
        var r = History.Dispatch(c);
        LastError = r.Reason is { } why ? Describe(why) : null;
        if (!r.Ok) Changed?.Invoke();
        return r;
    }

    public CommandResult Preview(Command c) => History.Preview(c);
    /// <param name="makeRoom">
    /// Also make room as <see cref="Dispatch"/> does (a card dropped into an area grows its frame), in the same step. The
    /// cards' sizes are taken from the preview, so only for previews that move cards.
    /// </param>
    public CommandResult Commit(Command c, bool makeRoom = false)
    {
        if (makeRoom)
            c = MakeRoom.With(History.Base, c, Options, CardBounds());
        var r = History.Commit(c);
        LastError = r.Reason is { } why ? Describe(why) : null;
        return r;
    }
    public void CancelPreview() => History.CancelPreview();
    public void Undo() => History.Undo();
    public void Redo() => History.Redo();

    /// <summary>Open a project (file, autosave, example): places unplaced nodes, clears history. When it can't be placed or
    /// drawn this throws, and the project that was open stays as it was, with its undo steps.</summary>
    public void Load(Project p, string? fileName = null)
    {
        var next = new History(AutoPlace.Apply(p));
        var before = History;
        var previousLayout = _layout;
        History = next;
        _cache.Clear();
        try
        {
            // Check both views and the icon scan before committing. Ordinary problems remain editable.
            _ = Problems;
            _ = IconCollection.Used(Project).Count();
            _ = Inventory.Columns(Project);
            _layout = _cache.Build(Project, Options);
            _ = InventoryRows;
        }
        catch
        {
            History = before;
            _layout = previousLayout;
            _cache.Clear();
            throw;
        }
        // only now: the project before keeps its handler until the new one is drawn
        before.Changed -= OnHistoryChanged;
        next.Changed += OnHistoryChanged;
        ConnectionDrafts.Clear();
        FileName = fileName;
        Selection = Selection.Empty;
        LastInfo = null;
        InfoUndoable = false;
        AfterLayout();
    }

    /// <summary>Replace the project without an undo step and clear the history (used right after opening a file, e.g. to add downloaded icons).</summary>
    public void ReplaceSilently(Project p)
    {
        var h = History;
        h.Changed -= OnHistoryChanged;
        History = new History(p);
        History.Changed += OnHistoryChanged;
        OnHistoryChanged();
    }

    public void SetRedactedPreview(bool on)
    {
        RedactedPreview = on;
        _cache.Clear();
        Relayout();
        Version++;
        Changed?.Invoke();
    }

    /// <summary>Show a message in the status area without changing anything.</summary>
    public void Fail(string message)
    {
        LastError = message;
        LastInfo = null;
        Changed?.Invoke();
    }

    /// <summary>Short confirmation in the status area ("Project copied"); cleared by the next change.</summary>
    public string? LastInfo { get; private set; }

    /// <summary>The status message is about the last change: the status bar offers Undo next to it.</summary>
    public bool InfoUndoable { get; private set; }

    public void Notify(string message, bool undoable = false)
    {
        LastInfo = message;
        InfoUndoable = undoable;
        LastError = null;
        Changed?.Invoke();
    }

    /// <summary>After a re-plug: "Plugged into switch p5." (the card, and the port the end went into: a cable dropped on a card
    /// takes its first free port), with Undo.</summary>
    public void NotifyPlugged(string linkId, string end)
    {
        if (Project.FindLink(linkId) is not { } link) return;
        var to = end == "a" ? link.A : link.B;
        var node = Project.Find(to.Node);
        var ports = node switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => [] };
        var port = to.Port is { } pid ? ports.FirstOrDefault(x => x.Id == pid) : null;
        var name = node is null ? to.Node : string.Join(" › ", Ancestors(to.Node).Reverse().Append(to.Node).Select(id => Project.Find(id)?.DisplayName ?? id));
        var jack = to.Outlet is { } number ? L["Outlet {0}", number].Value : port?.Label ?? port?.Id;
        Notify(jack is null ? L["Plugged into {0}.", name] : L["Plugged into {0} {1}.", name, jack], undoable: true);
    }

    public void ClearError()
    {
        LastError = null;
        Changed?.Invoke();
    }

    public void Select(Selection s)
    {
        if (s.Single is null || s.Single != Selection.Single) (FocusedPort, ConnectFor, _ports, FocusedTile) = (null, null, new HashSet<string>(), null);
        Selection = s;
        Changed?.Invoke();
    }

    /// <summary>A service or hardware tile clicked on the canvas: its entry opens in the device's panel. <c>Click</c> counts
    /// up with every click, so a second click on the same tile opens it again.</summary>
    public (string Node, string Kind, int Index, int Click)? FocusedTile { get; private set; }

    /// <summary>Select the device and open one of its services or hardware parts (<paramref name="kind"/> "service" or
    /// "hardware") in its panel.</summary>
    public void FocusTile(string node, string kind, int index)
    {
        if (Selection.Single != node) (FocusedPort, ConnectFor, _ports) = (null, null, new HashSet<string>());
        Selection = new Selection(new HashSet<string> { node }, null);
        FocusedTile = (node, kind, index, ++_tileClicks);
        Changed?.Invoke();
    }

    private int _tileClicks;

    /// <summary>Move a device's service or hardware part (<paramref name="kind"/> "service" or "hardware") from
    /// <paramref name="from"/> to before the one at <paramref name="to"/> (count = to the end), in one undo step. False when it
    /// stays where it is.</summary>
    public bool MoveTile(string node, string kind, int from, int to) =>
        Project.Find(node) is DeviceNode d && Edits.MoveTile(d, kind, from, to) is { } cmd && Dispatch(cmd).Ok;

    public void SelectNode(string id, bool add = false)
    {
        var set = add ? new HashSet<string>(Selection.Nodes) : [];
        if (add && set.Contains(id)) set.Remove(id); else set.Add(id);
        Select(new Selection(set, null));
    }

    public void SelectCable(string id) => Select(new Selection(new HashSet<string>(), id));

    /// <summary>Add a link to the selected ones, or take it out (Shift or Ctrl + click). Selected cards are let go of.</summary>
    public void ToggleCable(string id)
    {
        IReadOnlyList<string> now = Selection.Cable is { } one ? [one] : Selection.Cables;
        var rest = now.Where(c => !SameLink(c, id)).ToList();
        Select(Selection.OfCables(rest.Count < now.Count ? rest : [.. now, id]));
    }

    /// <summary>The same link, or two cables of one bond (which is one link to the user).</summary>
    private bool SameLink(string a, string b) => a == b || Bonds.For(Project, a)?.Members.Any(m => m.Id == b) == true;

    /// <summary>Several links are selected and this is one of them (or in a bond that is).</summary>
    public bool IsCableAmongSelected(string id) => Selection.Cables.Any(c => SameLink(c, id));

    /// <summary>The selected cables become one bond, which is selected then.</summary>
    public void BondSelection()
    {
        var ids = Selection.Cables;
        if (Connections.CanBond(Project, ids) && Dispatch(Connections.BondTogether(Project, ids)).Ok) SelectCable(ids[0]);
    }

    /// <summary>Port clicked on the canvas: its row opens in the port table.</summary>
    public string? FocusedPort { get; private set; }

    private IReadOnlySet<string> _ports = new HashSet<string>();

    /// <summary>
    /// Ports of the selected card that are selected themselves (clicked on the canvas or in its port table): Delete deletes
    /// them instead of the card, Esc lets go of them. Only those the card still has.
    /// </summary>
    public IReadOnlySet<string> SelectedPorts =>
        _ports.Count > 0 && Selection.Single is { } id && PortsOf(Project.Find(id)) is { } ports
            ? ports.Where(p => _ports.Contains(p.Id)).Select(p => p.Id).ToHashSet() : new HashSet<string>();

    /// <summary>
    /// Select a port (its card is selected with it). <paramref name="add"/> (Shift or Ctrl) adds it to the ports already
    /// selected on that card, or takes it out. <paramref name="reveal"/>: its row opens in the port table (a click on the canvas).
    /// </summary>
    public void SelectPort(string node, string port, bool add = false, bool reveal = true)
    {
        var set = add && Selection.Single == node ? new HashSet<string>(SelectedPorts) : [];
        if (!set.Remove(port)) set.Add(port);
        Selection = new Selection(new HashSet<string> { node }, null);
        _ports = set;
        ConnectFor = null;
        if (reveal && set.Contains(port)) FocusedPort = port;
        Changed?.Invoke();
    }

    private static IReadOnlyList<Port>? PortsOf(Node? n) => n switch { DeviceNode d => d.Ports, InternetNode i => i.Ports, _ => null };

    /// <summary>Let go of the selected ports; the card stays selected. False when none were selected.</summary>
    public bool ClearPorts()
    {
        if (_ports.Count == 0) return false;
        _ports = new HashSet<string>();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Delete ports of a card and the cables plugged into them (one undo step), and say what went, with Undo.</summary>
    public void DeletePorts(string node, IReadOnlyList<string> ports)
    {
        if (ports.Count == 0 || PortsOf(Project.Find(node)) is not { } all) return;
        var cables = Project.Links.Where(l => l.Kind == LinkKind.Cable && ports.Any(port => l.A.Matches(node, port) || l.B.Matches(node, port))).ToList();
        var label = ports.Count == 1 ? all.FirstOrDefault(x => x.Id == ports[0]) is { } one ? one.Label ?? one.Id : ports[0] : null;
        var peer = cables.Count == 1 && cables[0].Other(node) is { } o ? Project.Find(o.Node)?.DisplayName ?? o.Node : null;
        if (!Dispatch(Connections.DeletePorts(Project, node, ports)).Ok) return;
        _ports = new HashSet<string>();
        Notify(label is not null
            ? peer is not null ? L["Deleted port {0} and its cable to {1}.", label, peer] : L["Deleted port {0}.", label]
            : cables.Count == 0 ? L["Deleted {0} ports.", ports.Count]
            : cables.Count == 1 ? L["Deleted {0} ports and 1 cable.", ports.Count]
            : L["Deleted {0} ports and {1} cables.", ports.Count, cables.Count], undoable: true);
    }
    public void ClearSelection() => Select(Selection.Empty);

    /// <summary>"Connect to…" from the canvas: the node's panel opens its new-connection form.</summary>
    public string? ConnectFor { get; private set; }

    public void StartConnect(string node)
    {
        Selection = new Selection(new HashSet<string> { node }, null);
        (FocusedPort, ConnectFor, _ports) = (null, node, new HashSet<string>());
        Changed?.Invoke();
    }

    /// <summary>The open node dialog: "move" (Move to…) or "type" (Change type…) for a node, or null.</summary>
    public (string Kind, string NodeId)? NodeDialog { get; private set; }

    /// <summary>Open Move to… ("move") or Change type… ("type") for a node; it is selected too.</summary>
    public void OpenNodeDialog(string kind, string nodeId)
    {
        if (Project.Find(nodeId) is null) return;
        Selection = new Selection(new HashSet<string> { nodeId }, null);
        NodeDialog = (kind, nodeId);
        Changed?.Invoke();
    }

    public void CloseNodeDialog()
    {
        if (NodeDialog is null) return;
        NodeDialog = null;
        Changed?.Invoke();
    }

    /// <summary>True once when a "Connect to…" for this node is waiting (the form then opens).</summary>
    public bool TakeConnect(string node)
    {
        if (ConnectFor != node) return false;
        ConnectFor = null;
        return true;
    }

    private void PruneSelection()
    {
        var nodes = Selection.Nodes.Where(id => Project.Find(id) is not null).ToHashSet();
        // a link on a hidden layer is not drawn, so it can't stay selected
        var cable = Selection.Cable is { } c && Project.FindLink(c) is { } link && Project.Shows(link) ? c : null;
        if (nodes.Count != Selection.Nodes.Count || cable != Selection.Cable) Selection = new Selection(nodes, cable);
        if (Selection.Cables.Count == 0) return;
        // several links: the same, and cables that are one bond now (a redo, an assistant) count once
        var cables = new List<string>();
        foreach (var id in Selection.Cables)
            if (Project.FindLink(id) is { } l && Project.Shows(l) && !cables.Any(c => SameLink(c, id))) cables.Add(id);
        if (cables.Count != Selection.Cables.Count) Selection = Selection.OfCables(cables);
    }

    public void DeleteSelection()
    {
        // ports picked on the selected card go, not the card
        if (Selection.Single is { } owner && SelectedPorts is { Count: > 0 } picked)
        {
            DeletePorts(owner, [.. PortsOf(Project.Find(owner))!.Select(p => p.Id).Where(picked.Contains)]);
            return;
        }
        if (Selection.Cable is { } c)
        {
            // a cable of a bond stands for the bond: all its cables go
            if (Project.FindLink(c) is { } bonded && Bonds.For(Project, c) is { } bond)
            {
                if (Dispatch(Connections.DeleteBond(Project, bonded)).Ok) Notify(L["Deleted the bond and its {0} cables.", bond.Members.Count], undoable: true);
                return;
            }
            var wasCable = Project.FindLink(c)?.Kind == LinkKind.Cable;
            if (Dispatch(new Disconnect { Id = c }).Ok) Notify(wasCable ? L["Cable deleted."] : L["Link deleted."], undoable: true);
            return;
        }
        if (Selection.Cables is { Count: > 0 } several)
        {
            if (Dispatch(Connections.DeleteLinks(Project, several)).Ok) Notify(L["Deleted {0} links.", several.Count], undoable: true);
            return;
        }
        DeleteNodes(Selection.Nodes);
    }

    /// <summary>Delete nodes (one undo step) and say what went, with Undo. A node whose ancestor is among them goes with it.</summary>
    public void DeleteNodes(IReadOnlyCollection<string> nodes)
    {
        var ids = nodes.Where(id => Project.Find(id) is not null && !Ancestors(id).Any(nodes.Contains)).ToList();
        if (ids.Count == 0) return;
        // panels have no name of their own (DisplayName falls back to the id)
        var named = ids.Count == 1 && Project.Find(ids[0]) is { } one && one.DisplayName != one.Id ? one.DisplayName : null;
        var kinds = ids.Select(id => Project.Find(id)?.Kind).Distinct().ToList();
        if (!Dispatch(new Batch { Commands = [.. ids.Select(id => (Command)new RemoveNode { Id = id })], Name = "Delete" }).Ok) return;
        // devices are called devices, items items; a mix is counted without a noun
        Notify(named is not null ? L["Deleted “{0}”.", named]
            : kinds is ["device"] ? L["Deleted {0} devices.", ids.Count]
            : kinds is ["item"] ? ids.Count == 1 ? L["Deleted 1 item."] : L["Deleted {0} items.", ids.Count]
            : L["Deleted {0}.", ids.Count], undoable: true);
    }

    /// <summary>Lock or unlock the cards, areas, notes and panels among <paramref name="ids"/> (one undo step), and say so with Undo.</summary>
    public void SetLocked(IEnumerable<string> ids, bool locked)
    {
        if (Locks.Set(Project, ids, locked) is not { } cmd || !Dispatch(cmd).Ok) return;
        var one = cmd.Commands.Count == 1 ? cmd.NameArgs[0] : null;
        Notify(locked
            ? one is not null ? L["Locked “{0}”: it stays where it is. Click its name to select it.", one] : L["Locked {0} items: they stay where they are.", cmd.Commands.Count]
            : one is not null ? L["Unlocked “{0}”.", one] : L["Unlocked {0} items.", cmd.Commands.Count], undoable: true);
    }

    public IEnumerable<string> Ancestors(string id)
    {
        var n = Project.Find(id);
        while (n?.Parent is { } p)
        {
            yield return p;
            n = Project.Find(p);
        }
    }

    /// <summary>Rectangle of any node (nested ones included) in diagram coordinates.</summary>
    public Rect? RectOf(string id)
    {
        if (Layout.Nodes.TryGetValue(id, out var nl)) return nl.Bounds;
        var top = DiagramLayout.TopLevelOf(Project, id);
        if (!Layout.Nodes.TryGetValue(top, out var tl)) return null;
        var region = tl.Regions.FirstOrDefault(r => r.Id == id);
        return region is null ? null : tl.Abs(region.Rect);
    }
}
