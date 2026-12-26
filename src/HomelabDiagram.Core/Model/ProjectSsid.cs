using System.Collections.Immutable;

namespace HomelabDiagram.Core.Model;

/// <summary>An SSID of the project (<see cref="Project.Ssids"/>), broadcast by any number of devices.</summary>
public sealed record ProjectSsid
{
    /// <summary>Key, named by a device's SSID in <see cref="Ssid.Id"/>.</summary>
    public required string Id { get; init; }
    public string Name { get; init; } = "";
    /// <summary>Shown instead of <see cref="Name"/> in redacted output.</summary>
    public string? RedactedName { get; init; }
    public string? Vlan { get; init; }
    /// <summary>PPSK: one SSID, the password picks the VLAN.</summary>
    public ImmutableList<string> Vlans { get; init; } = [];

    /// <summary>The entry of a device that broadcasts it.</summary>
    public Ssid OnDevice() => new() { Id = Id, Name = Name, RedactedName = RedactedName, Vlan = Vlan, Vlans = Vlans };

    /// <summary>The same Wi-Fi: name and networks (the redacted name may differ).</summary>
    public bool Is(Ssid s) => s.Name == Name && s.Vlan == Vlan && s.Vlans.SequenceEqual(Vlans);

    public bool SameAs(Ssid s) =>
        Is(s) && s.RedactedName == RedactedName;
}
