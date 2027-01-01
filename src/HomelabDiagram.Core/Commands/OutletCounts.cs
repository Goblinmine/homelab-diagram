using System.Collections.Immutable;
using HomelabDiagram.Core.Model;

namespace HomelabDiagram.Core.Commands;

/// <summary>The count editor includes the gaps between saved ranges. A null title means ungrouped.</summary>
public sealed record OutletCount(string? Title, int Count)
{
    public static ImmutableList<OutletCount> Rows(DeviceNode device)
    {
        var rows = ImmutableList.CreateBuilder<OutletCount>();
        var first = 1;
        foreach (var group in (device.OutletGroups ?? []).OrderBy(g => g.First))
        {
            if (group.First > first) rows.Add(new(null, group.First - first));
            rows.Add(new(group.Title, group.Last - group.First + 1));
            first = group.Last + 1;
        }
        if (first <= device.Outlets || rows.All(r => r.Title is not null))
            rows.Add(new(null, device.Outlets - first + 1));
        return rows.ToImmutable();
    }

    public static DeviceNode ApplyTo(DeviceNode device, IEnumerable<OutletCount> rows)
    {
        var groups = ImmutableList.CreateBuilder<OutletGroup>();
        var total = 0;
        foreach (var row in rows)
        {
            if (row.Title is not null) groups.Add(new(row.Title, total + 1, total + row.Count));
            total += row.Count;
        }
        return device with { OutletCount = total, OutletGroups = groups.Count == 0 ? null : groups.ToImmutable() };
    }

    public static DeviceNode AddGroup(DeviceNode device, string title, int count)
    {
        var rows = Rows(device).ToBuilder();
        var remaining = count;
        // Insert at the first gap and use existing ungrouped outlets before increasing the total.
        var index = rows.FindIndex(r => r.Title is null);
        for (var i = index; i < rows.Count && remaining > 0; i++)
        {
            if (rows[i].Title is not null) continue;
            var used = Math.Min(rows[i].Count, remaining);
            rows[i] = new(null, rows[i].Count - used);
            remaining -= used;
        }
        rows.Insert(index, new(title, count));
        return ApplyTo(device, rows);
    }
}
