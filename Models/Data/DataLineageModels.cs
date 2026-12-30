namespace MIS.KPI.Models.Data;

public sealed class LineageNode
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Type { get; set; } = "";
    public string Status { get; set; } = "ready";
}

public sealed class LineageEdge
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Label { get; set; } = "";
}

public sealed class DataLineageGraph
{
    public List<LineageNode> Nodes { get; set; } = new();
    public List<LineageEdge> Edges { get; set; } = new();
    public string? DbConnectionError { get; set; }
}
