using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

public sealed record CommandResult
{
    public Project? Project { get; init; }
    public string? Error { get; init; }
    /// <summary>Ids created by the command (node, cable, port), so callers can select or report them.</summary>
    public IReadOnlyList<string> Created { get; init; } = [];
    public bool Ok => Error is null;

    public static CommandResult Success(Project p, params string[] created) => new() { Project = p, Created = created };
    public static CommandResult Fail(string error) => new() { Error = error };
}

public sealed class CommandException(string message) : Exception(message);
