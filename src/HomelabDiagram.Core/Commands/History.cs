using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>
/// Current project plus undo/redo snapshots. Projects are immutable, so a snapshot is just a reference.
/// <see cref="Preview"/> shows a change without recording it (during a drag); <see cref="Commit"/> records it as one step.
/// </summary>
public sealed class History(Project initial, int limit = 200)
{
    private readonly LinkedList<(Project Before, string Label, IReadOnlyList<string> Args)> _undo = new();
    private readonly Stack<(Project After, string Label, IReadOnlyList<string> Args)> _redo = new();
    private Project? _previewBase;

    public Project Current { get; private set; } = initial;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoLabel => _undo.Last?.Value.Label;
    public string? RedoLabel => _redo.Count > 0 ? _redo.Peek().Label : null;

    /// <summary>The values for {0}, {1}… in <see cref="UndoLabel"/> (<see cref="Command.LabelArgs"/>).</summary>
    public IReadOnlyList<string> UndoArgs => _undo.Last?.Value.Args ?? [];
    public IReadOnlyList<string> RedoArgs => _redo.Count > 0 ? _redo.Peek().Args : [];
    public bool InPreview => _previewBase is not null;

    /// <summary>The project a preview started from (what <see cref="Commit"/> applies its command to); else the current one.</summary>
    public Project Base => _previewBase ?? Current;

    public event Action? Changed;

    public CommandResult Dispatch(Command c)
    {
        CancelPreview(raise: false);
        var r = c.Apply(Current);
        if (r.Ok && !ReferenceEquals(r.Project, Current))
        {
            Push(Current, c);
            Current = r.Project!;
            Changed?.Invoke();
        }
        return r;
    }

    /// <summary>Apply on top of the state before the preview started; not recorded.</summary>
    public CommandResult Preview(Command c)
    {
        _previewBase ??= Current;
        var r = c.Apply(_previewBase);
        if (r.Ok)
        {
            Current = r.Project!;
            Changed?.Invoke();
        }
        return r;
    }

    /// <summary>End a preview: record the final command as one undo step.</summary>
    public CommandResult Commit(Command c)
    {
        var start = _previewBase ?? Current;
        _previewBase = null;
        var r = c.Apply(start);
        if (r.Ok)
        {
            if (!ReferenceEquals(r.Project, start)) Push(start, c);
            Current = r.Project!;
        }
        else Current = start;
        Changed?.Invoke();
        return r;
    }

    public void CancelPreview() => CancelPreview(raise: true);

    private void CancelPreview(bool raise)
    {
        if (_previewBase is null) return;
        Current = _previewBase;
        _previewBase = null;
        if (raise) Changed?.Invoke();
    }

    public void Undo()
    {
        CancelPreview(raise: false);
        if (_undo.Last is not { } last) return;
        _undo.RemoveLast();
        _redo.Push((Current, last.Value.Label, last.Value.Args));
        Current = last.Value.Before;
        Changed?.Invoke();
    }

    public void Redo()
    {
        CancelPreview(raise: false);
        if (_redo.Count == 0) return;
        var (after, label, args) = _redo.Pop();
        _undo.AddLast((Current, label, args));
        Current = after;
        Changed?.Invoke();
    }

    /// <summary>Replace the whole project (open file, new): clears history.</summary>
    public void Reset(Project p)
    {
        _previewBase = null;
        _undo.Clear();
        _redo.Clear();
        Current = p;
        Changed?.Invoke();
    }

    private void Push(Project before, Command c)
    {
        _undo.AddLast((before, c.Label, c.LabelArgs));
        if (_undo.Count > limit) _undo.RemoveFirst();
        _redo.Clear();
    }
}
