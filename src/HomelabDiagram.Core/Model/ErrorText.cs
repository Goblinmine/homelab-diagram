using System.Globalization;

namespace HomelabDiagram.Core.Model;

/// <summary>
/// Why something was refused: an English text ("{0} has no port {1}") and its values apart, so the editor can show it in its
/// language; assistants, scripts and logs get the English one. A value can be an ErrorText itself. The strings test collects
/// the texts written as <c>Err("…")</c>, <c>new ErrorText("…")</c> and in the exceptions below.
/// </summary>
public sealed class ErrorText(string text, params object[] args)
{
    public string Text { get; } = text;
    public IReadOnlyList<object> Args { get; } = args;

    public override string ToString()
    {
        if (Args.Count == 0) return Text;
        try { return string.Format(CultureInfo.InvariantCulture, Text, [.. Args]); }
        catch (FormatException) { return Text; }   // a step's name comes from outside (apply_commands)
    }
}

/// <summary>An exception whose message the editor can translate.</summary>
public interface IExplained
{
    ErrorText Reason { get; }
}

/// <summary>The file is not a project this version can read.</summary>
public sealed class ProjectFileException(string text, params object[] args) : System.Text.Json.JsonException(new ErrorText(text, args).ToString()), IExplained
{
    public ErrorText Reason { get; } = new(text, args);
}

/// <summary>The file to import (an old inventory.yaml, a device list) can't be read.</summary>
public sealed class ImportException(string text, params object[] args) : FormatException(new ErrorText(text, args).ToString()), IExplained
{
    public ErrorText Reason { get; } = new(text, args);
}
