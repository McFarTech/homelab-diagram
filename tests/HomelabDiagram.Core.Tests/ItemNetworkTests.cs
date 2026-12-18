using System.Text.Json.Nodes;
using HomelabDiagram.Core.Commands;
using HomelabDiagram.Core.Export;
using HomelabDiagram.Core.Layout;
using HomelabDiagram.Core.Model;
using HomelabDiagram.Core.Rendering;

namespace HomelabDiagram.Core.Tests;

/// <summary>An item's other networks: a firewall VM's interfaces, a line each on its card.</summary>
public class ItemNetworkTests
{
    /// <summary>The small lab with a firewall VM directly on the server (a wide card), on the LAN.</summary>
    private static Project Lab() => TestData.Small().Run(
        new AddVlan { Vlan = new Vlan { Id = "30", Tag = "VLAN 30", Name = "IoT", Subnet = "10.0.30.0/24", Color = "#3fb950" } },
        new AddNode { Node = new ItemNode { Id = "fw", Parent = "srv", Name = "OPNsense", Type = "VM", Ref = "100", Ip = "192.168.1.1", Vlan = "10" } });

    private static JsonArray Nets(params (string Vlan, string? Ip, string? Note)[] nets) =>
        [.. nets.Select(n => (JsonNode)new JsonObject { ["vlan"] = n.Vlan, ["ip"] = n.Ip, ["note"] = n.Note })];

    private static Rect CardOf(Project p, string id) =>
        new LayoutCache().Build(p, new RenderOptions { Editor = true }).Nodes["srv"].Regions.First(r => r.Id == id && r.Kind == "item").Rect;

    [Fact]
    public void Networks_round_trip_and_stay_out_of_the_file_when_unset()
    {
        Assert.DoesNotContain("\"networks\"", ProjectJson.Serialize(Lab()));
        var p = Lab().Run(new SetNodeProps { Id = "fw", Props = new JsonObject { ["networks"] = Nets(("20", "10.0.20.1", "igc1"), ("30", "10.0.30.1", null)) } });
        var back = ProjectJson.Deserialize(ProjectJson.Serialize(p)).Find<ItemNode>("fw")!;
        Assert.Equal(new[] { "20", "30" }, back.Networks.Select(n => n.Vlan));
        Assert.Equal(("10.0.20.1", "igc1"), (back.Networks[0].Ip, back.Networks[0].Note));
    }

    [Fact]
    public void The_card_draws_a_line_per_network_and_grows_for_them()
    {
        var before = CardOf(Lab(), "fw");
        var p = Lab().Run(new SetNodeProps { Id = "fw", Props = new JsonObject { ["networks"] = Nets(("20", "10.0.20.1", "igc1"), ("30", "10.0.30.1", null)) } });
        Assert.Equal(before.H + 8 + 2 * 21, CardOf(p, "fw").H);
        var svg = SvgExporter.Export(p, new ExportOptions { Redacted = false });
        Assert.Contains("VLAN 20 · DMZ", svg);
        Assert.Contains("VLAN 30 · IoT", svg);
        Assert.Contains("10.0.20.1", svg);
        Assert.Contains("igc1", svg);
    }

    [Fact]
    public void An_unknown_network_is_refused_and_deleting_a_network_takes_its_line()
    {
        var bad = new SetNodeProps { Id = "fw", Props = new JsonObject { ["networks"] = Nets(("nope", "10.9.9.1", null)) } }.Apply(Lab());
        Assert.False(bad.Ok);
        var p = Lab().Run(
            new SetNodeProps { Id = "fw", Props = new JsonObject { ["networks"] = Nets(("20", "10.0.20.1", null), ("30", "10.0.30.1", null)) } },
            new RemoveVlan { Id = "20" });
        Assert.Equal(new[] { "30" }, p.Find<ItemNode>("fw")!.Networks.Select(n => n.Vlan));
    }

    [Fact]
    public void An_address_outside_its_network_is_a_problem()
    {
        var p = Lab().Run(new SetNodeProps { Id = "fw", Props = new JsonObject { ["networks"] = Nets(("30", "10.0.31.1", null)) } });
        Assert.Contains(Problems.OutsideSubnet(p), x => x.Node == "fw" && x.Message.Contains("10.0.31.1"));
        var ok = Lab().Run(new SetNodeProps { Id = "fw", Props = new JsonObject { ["networks"] = Nets(("30", "10.0.30.1", null)) } });
        Assert.DoesNotContain(Problems.OutsideSubnet(ok), x => x.Node == "fw");
    }
}
