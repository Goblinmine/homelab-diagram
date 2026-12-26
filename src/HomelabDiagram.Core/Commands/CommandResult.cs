using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

public sealed record CommandResult
{
    public Project? Project { get; init; }
    /// <summary>Why it was refused; null when it worked.</summary>
    public ErrorText? Reason { get; init; }
    /// <summary><see cref="Reason"/> in English, for assistants and logs; the editor shows the translated one.</summary>
    public string? Error => Reason?.ToString();
    /// <summary>Ids created by the command (node, cable, port), so callers can select or report them.</summary>
    public IReadOnlyList<string> Created { get; init; } = [];
    public bool Ok => Reason is null;

    public static CommandResult Success(Project p, params string[] created) => new() { Project = p, Created = created };
    public static CommandResult Fail(ErrorText reason) => new() { Reason = reason };
}

public sealed class CommandException(ErrorText reason) : Exception(reason.ToString()), IExplained
{
    public ErrorText Reason { get; } = reason;
}
