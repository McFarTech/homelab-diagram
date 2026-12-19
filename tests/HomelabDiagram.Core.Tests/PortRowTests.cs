using System.Globalization;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;
using HomelabDiagram.Core.Text;

namespace HomelabDiagram.Core.Tests;

/// <summary>The names under the jacks of a port row: they never run into each other, and a name cut short is whole in the tooltip.</summary>
public class PortRowTests
{
    private static Project Example() => ProjectJson.Deserialize(File.ReadAllText(Repo.Path_("examples", "example.homelab.json")));

    private sealed record Label(double Left, double Right, string Text, string? Title);

    private static IEnumerable<SvgEl> All(SvgEl e) => [e, .. (e.Children ?? []).SelectMany(All)];

    private static string? Attr(SvgEl e, string name) => e.Attrs.FirstOrDefault(a => a.Key == name).Value;

    /// <summary>The name under each jack of a card, in the row's order.</summary>
    private static List<Label> Labels(Project p, string id)
    {
        var card = NodeRenderer.Render(new RenderContext(p), p.Find(id)!).Element;
        return [.. All(card).Where(e => e.Tag == "g" && Attr(e, "class") == "jack").Select(jack =>
        {
            var text = jack.Children!.Last(c => c.Tag == "text" && Attr(c, "font-size") == "10.5");
            var cx = double.Parse(Attr(text, "x")!, CultureInfo.InvariantCulture);
            var w = TextMetrics.Width(text.Text, 10.5, 500);
            return new Label(cx - w / 2, cx + w / 2, text.Text!, jack.Children!.FirstOrDefault(c => c.Tag == "title")?.Text);
        })];
    }

    private static void NoneOverlap(List<Label> labels)
    {
        for (var i = 1; i < labels.Count; i++)
            Assert.True(labels[i - 1].Right <= labels[i].Left,
                $"“{labels[i - 1].Text}” ends at {labels[i - 1].Right:0.#}, after “{labels[i].Text}” starts at {labels[i].Left:0.#}");
    }

    /// <summary>A switch with a port row, and a device with a long name on each given port (null: the port stays free).</summary>
    private static Project Switch(params string?[] names)
    {
        var p = new Project { Meta = new Meta { Title = "Test" } };
        p = p.Run(new AddNode
        {
            Node = new DeviceNode
            {
                Id = "sw",
                Role = "switch",
                Name = "Switch",
                ShowPortRow = true,
                X = 0,
                Y = 0,
                Ports = [.. names.Select((_, i) => new Port { Id = $"p{i + 1}", Label = $"{i + 1}" })],
            },
        });
        for (var i = 0; i < names.Length; i++)
        {
            if (names[i] is not { } name) continue;
            p = p.Run(
                new AddNode { Node = new DeviceNode { Id = $"d{i}", Name = name, X = i * 300, Y = 400, Ports = [new Port { Id = "eth0" }] } },
                new Connect { Link = new Link { Id = $"c{i}", A = new("sw", $"p{i + 1}"), B = new($"d{i}", "eth0") } });
        }
        return p;
    }

    [Fact]
    public void No_two_port_names_overlap_in_the_example_lab()
    {
        var p = Example();
        var rows = p.Nodes.OfType<DeviceNode>().Where(n => n.ShowPortRow && n.Ports.Count > 1).ToList();
        Assert.NotEmpty(rows);
        foreach (var n in rows) NoneOverlap(Labels(p, n.Id));
    }

    [Fact]
    public void Long_names_on_neighbouring_ports_are_cut_short_and_whole_in_the_tooltip()
    {
        string[] names = ["Maple Gateway", "Studio Wi-Fi Access Point", "Automation Hub", "Living Room TV",
            "Office Printer Laser", "Garage Door Controller", "Backup NAS Synology", "Kitchen Display"];
        var labels = Labels(Switch(names), "sw");
        Assert.Equal(8, labels.Count);
        NoneOverlap(labels);
        for (var i = 0; i < names.Length; i++)
        {
            if (labels[i].Text == names[i]) continue;
            Assert.EndsWith("…", labels[i].Text);
            Assert.Equal($"{i + 1}: {names[i]}", labels[i].Title);
        }
        Assert.Contains(labels, l => l.Title is not null);
    }

    [Fact]
    public void A_long_name_between_free_ports_uses_their_room()
    {
        const string name = "Studio Wi-Fi";
        var between = Labels(Switch(null, name, null), "sw");
        NoneOverlap(between);
        Assert.Equal(name, between[1].Text);
        Assert.Null(between[1].Title);
        // beside another long name it gets only its share of the row
        var crowded = Labels(Switch("Maple Gateway", name, "Automation Hub"), "sw");
        NoneOverlap(crowded);
        Assert.EndsWith("…", crowded[1].Text);
    }

    [Fact]
    public void Two_rows_put_the_odd_ports_on_top_and_the_even_ports_straight_below_and_cables_run_into_the_middle_of_their_jack()
    {
        string?[] names = ["Maple Gateway", "Studio Wi-Fi Access Point", "Automation Hub", "Living Room TV", null, "Garage Door Controller", "Backup NAS"];
        var one = Switch(names);
        var p = one.Run(new SetNodeProps { Id = "sw", Props = new System.Text.Json.Nodes.JsonObject { ["portRows"] = 2 } });
        var single = NodeRenderer.Render(new RenderContext(one), one.Find("sw")!);
        var layout = NodeRenderer.Render(new RenderContext(p), p.Find("sw")!);

        var top = layout.Ports["p1"].JackY;
        for (var i = 0; i < names.Length; i++)
        {
            var a = layout.Ports[$"p{i + 1}"];
            Assert.True(a.OnRow);
            Assert.Equal(i % 2 == 0 ? top : top + DeviceRenderer.RowPitch, a.JackY);
        }
        // the lower jack sits straight under the upper one; their cables meet the card apart
        var (upper, lower) = (layout.Ports["p1"], layout.Ports["p2"]);
        Assert.Equal(upper.JackX, lower.JackX);
        Assert.True(lower.JackX < layout.Ports["p3"].JackX);
        foreach (var xs in new[] { layout.Ports.Values.Select(a => a.Top.X).ToList(), layout.Ports.Values.Select(a => a.Bottom.X).ToList() })
            Assert.Equal(xs.Count, xs.Distinct().Count());
        // from its own side a cable meets the edge right over (under) the jack; from the other side it meets it in the gap
        // beside the column, between this jack and the next column's
        Assert.Equal(upper.JackX, upper.Top.X);
        Assert.Equal(lower.JackX, lower.Bottom.X);
        Assert.True(lower.Top.X > lower.JackX + lower.JackW / 2 && lower.Top.X < layout.Ports["p3"].JackX - layout.Ports["p3"].JackW / 2);
        Assert.True(upper.Bottom.X < upper.JackX - upper.JackW / 2);
        // every lead ends in the middle of its jack
        foreach (var a in new[] { upper, lower })
            foreach (var fromAbove in new[] { true, false })
                Assert.Contains(new Pt(a.JackX, a.JackY + 18), a.Lead(fromAbove)!.SelectMany(piece => piece));
        // from the other row's side: one piece, down the gap, then into the jack
        var down = Assert.Single(lower.Lead(true)!);
        Assert.Equal(lower.Top, down[0]);
        Assert.Equal(new Pt(lower.Top.X, lower.JackY + 18), down[1]);
        // from its own side: straight in, broken where it would cross the port's number
        var straight = upper.Lead(true)!;
        Assert.Equal(2, straight.Count);
        Assert.All(straight.SelectMany(piece => piece), q => Assert.Equal(upper.JackX, q.X));
        Assert.DoesNotContain(straight, piece => piece.Min(q => q.Y) < upper.JackY - 7 && piece.Max(q => q.Y) > upper.JackY - 7);
        // one row: straight in from either side
        Assert.All(single.Ports.Values, a => Assert.All(a.Lead(true)!.Concat(a.Lead(false)!).SelectMany(piece => piece), q => Assert.Equal(a.JackX, q.X)));
        // the card is taller for the second row and narrower than one row of seven
        Assert.True(layout.Height >= single.Height + DeviceRenderer.RowPitch - 1);
        Assert.True(layout.Width < single.Width);
        // names in each row keep clear of each other
        var labels = Labels(p, "sw");
        NoneOverlap(labels.Take(4).ToList());
        NoneOverlap(labels.Skip(4).ToList());
    }

    [Fact]
    public void Port_rows_other_than_one_or_two_are_refused()
    {
        var p = Switch("a", "b");
        Assert.ThrowsAny<Exception>(() => p.Run(new SetNodeProps { Id = "sw", Props = new System.Text.Json.Nodes.JsonObject { ["portRows"] = 3 } }));
    }

    [Fact]
    public void Hardware_tiles_go_side_by_side_with_columns()
    {
        var p = Switch("a");
        var parts = new System.Text.Json.Nodes.JsonArray(
            new System.Text.Json.Nodes.JsonObject { ["label"] = "Serial Number", ["value"] = "14B10C9A6V7935" },
            new System.Text.Json.Nodes.JsonObject { ["label"] = "Firmware", ["value"] = "V02" },
            new System.Text.Json.Nodes.JsonObject { ["label"] = "PSU", ["value"] = "internal" });
        p = p.Run(new SetNodeProps { Id = "sw", Props = new System.Text.Json.Nodes.JsonObject { ["hardware"] = parts } });
        var down = NodeRenderer.Render(new RenderContext(p), p.Find("sw")!);
        var across = p.Run(new SetNodeProps { Id = "sw", Props = new System.Text.Json.Nodes.JsonObject { ["hardwareColumns"] = 3 } });
        var side = NodeRenderer.Render(new RenderContext(across), across.Find("sw")!);

        Rect TileOf(NodeLayout l, int i) => l.Regions.Single(r => r.Kind == "hardware" && r.Index == i).Rect;
        // one below the other by default; with 3 columns all on one line, left to right, and the card is shorter
        Assert.True(TileOf(down, 1).Y > TileOf(down, 0).Y);
        Assert.Equal(TileOf(side, 0).Y, TileOf(side, 2).Y);
        Assert.True(TileOf(side, 0).X < TileOf(side, 1).X && TileOf(side, 1).X < TileOf(side, 2).X);
        Assert.True(side.Height < down.Height);
        // a cable from below runs into the jack too, behind the tiles: none of its pieces crosses one
        foreach (var card in new[] { down, side })
        {
            var a = card.Ports["p1"];
            var lead = a.Lead(false)!;
            Assert.Contains(new Pt(a.JackX, a.JackY + 18), lead.SelectMany(q => q));
            foreach (var tile in card.Regions.Where(r => r.Kind == "hardware").Select(r => r.Rect).Where(r => r.X < a.JackX + 2 && r.Right > a.JackX - 2))
                Assert.DoesNotContain(lead, piece => piece.Min(q => q.Y) < tile.Bottom && piece.Max(q => q.Y) > tile.Y);
        }
    }
}
