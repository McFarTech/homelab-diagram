using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Layout;

/// <summary>Where a cable may attach to a port, in the node's local coordinates.</summary>
public sealed record PortAnchor(string PortId, Pt Top, Pt Bottom, bool OnRow)
{
    /// <summary>Local x range a cable may enter the top edge at (edge ports slide towards their peer). Null = fixed.</summary>
    public (double Min, double Max)? SlideTop { get; init; }
    /// <summary>Same for the bottom edge.</summary>
    public (double Min, double Max)? SlideBottom { get; init; }
    /// <summary>Local y of the top of the jack, for a port on a port row (the second of two rows is lower).</summary>
    public double JackY { get; init; }
    /// <summary>Local x of the middle of the jack, for a port on a port row.</summary>
    public double JackX { get; init; }
    /// <summary>Width of the jack, for a port on a port row.</summary>
    public double JackW { get; init; }
    /// <summary>Nothing is drawn under the port row, so a cable from below may be drawn up into the jack.</summary>
    public bool LeadBelow { get; init; }

    /// <summary>
    /// For a cable that meets the card at the edge <paramref name="fromAbove"/>: the way on from that edge into the middle of
    /// the jack, in local coordinates, as pieces drawn one by one (none from below when the card has more under the row). Straight in from the jack's own side, with breaks where it
    /// would cross the port's number, its VLAN marks or the name under it; from the other row's side, along the gap beside
    /// its column, then into the jack. Null for ports that aren't on a port row.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Pt>>? Lead(bool fromAbove)
    {
        if (!OnRow || JackW <= 0 || (!fromAbove && !LeadBelow)) return null;
        var at = fromAbove ? Top : Bottom;
        var mid = new Pt(JackX, JackY + 18);
        if (Math.Abs(at.X - JackX) >= 1) return [[at, new Pt(at.X, mid.Y), mid]];
        var skip = fromAbove
            ? new (double Lo, double Hi)[] { (JackY - 19, JackY - 2) }                  // the port's number
            : new (double Lo, double Hi)[] { (JackY + 38, JackY + 52), (JackY + 62, JackY + 79) };   // VLAN marks, the name under the jack
        var (lo, hi) = (Math.Min(at.Y, mid.Y), Math.Max(at.Y, mid.Y));
        var pieces = new List<IReadOnlyList<Pt>>();
        var y = lo;
        foreach (var (sLo, sHi) in skip.Where(s => s.Hi > lo && s.Lo < hi).OrderBy(s => s.Lo))
        {
            if (sLo > y) pieces.Add([new Pt(JackX, y), new Pt(JackX, sLo)]);
            y = Math.Max(y, sHi);
        }
        if (hi > y) pieces.Add([new Pt(JackX, y), new Pt(JackX, hi)]);
        return pieces;
    }
}

/// <summary>An insert position inside a container: draw the marker at <see cref="Y"/>, insert at child <see cref="Index"/>.</summary>
public readonly record struct Slot(double Y, int Index);

/// <summary>
/// Clickable / droppable part of a node (local coordinates): a nested node (zone, group, guest), a
/// drop area (a zone column, a device's guest list) or a tile that can be dragged within its list (a service, a hardware part).
/// </summary>
public sealed record HitRegion(string Id, string Kind, Rect Rect)
{
    /// <summary>Container regions: where children can be dropped.</summary>
    public IReadOnlyList<Slot> Slots { get; init; } = [];
    /// <summary>Zone column number for kind "zoneColumn".</summary>
    public int Column { get; init; } = -1;
    /// <summary>The node that owns the slots (container id).</summary>
    public string? Container { get; init; }
    /// <summary>Child kinds the slots accept, space separated ("group guest").</summary>
    public string? Accepts { get; init; }
    /// <summary>A device's service or hardware tile (kind "service" / "hardware", <see cref="Container"/> = the device): its
    /// place in the device's list. -1 for other regions.</summary>
    public int Index { get; init; } = -1;

    public bool Takes(string kind) => Accepts is not null && Accepts.Split(' ').Contains(kind);
}

/// <summary>Laid-out top-level node: its size, drawing, port anchors and nested regions, all local to (X, Y).</summary>
public sealed class NodeLayout
{
    public required Node Node { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required SvgEl Element { get; init; }
    public Dictionary<string, PortAnchor> Ports { get; init; } = [];
    public List<HitRegion> Regions { get; init; } = [];
    /// <summary>Body top (below a folder tab); cables from above end here.</summary>
    public double BodyTop { get; init; }
    /// <summary>Width of the folder tab on the top-left edge (devices; 0 = none): links without a port touch the top edge right of it.</summary>
    public double TabW { get; init; }
    /// <summary>Where the node's name is drawn (local): a card's tab, an area's or a note's name, the internet's name. A click
    /// there still selects a locked node. Null for the panels without one (title, network table, legend).</summary>
    public Rect? Name { get; init; }

    public double X => Node.X ?? 0;
    public double Y => Node.Y ?? 0;
    public Rect Bounds => new(X, Y, Width, Height);

    /// <summary>Same layout for a node that only moved.</summary>
    public NodeLayout WithNode(Node n) => new()
    {
        Node = n,
        Width = Width,
        Height = Height,
        Element = Element,
        Ports = Ports,
        Regions = Regions,
        BodyTop = BodyTop,
        TabW = TabW,
        Name = Name,
    };

    public Pt Abs(Pt local) => new(local.X + X, local.Y + Y);
    public Rect Abs(Rect local) => local.Offset(X, Y);
}
