using MIS.KPI.Models.Data;

namespace MIS.KPI.Services.DataCatalog;

public sealed class DataLineageService
{
    private readonly DataCatalogService _catalog;

    public DataLineageService(DataCatalogService catalog)
    {
        _catalog = catalog;
    }

    public async Task<DataLineageGraph> BuildAsync()
    {
        var datasets = await _catalog.ListAsync();
        var graph = new DataLineageGraph();

        graph.Nodes.Add(new LineageNode
        {
            Id = "excel",
            Label = "Excel / SharePoint",
            Type = "source",
            Status = "ready"
        });

        graph.Nodes.Add(new LineageNode
        {
            Id = "import",
            Label = "Import Services",
            Type = "process",
            Status = "ready"
        });

        graph.Edges.Add(new LineageEdge
        {
            From = "excel",
            To = "import",
            Label = "Workbook"
        });

        foreach (var dataset in datasets)
        {
            var id = $"dataset-{dataset.Key}";

            graph.Nodes.Add(new LineageNode
            {
                Id = id,
                Label = dataset.Label,
                Type = dataset.Source.ToLowerInvariant(),
                Status = dataset.RowCount > 0 ? "ready" : "empty"
            });

            graph.Edges.Add(new LineageEdge
            {
                From = "import",
                To = id,
                Label = dataset.Source
            });
        }

        graph.Nodes.Add(new LineageNode
        {
            Id = "dashboard",
            Label = "MIS KPI Dashboard",
            Type = "presentation",
            Status = "ready"
        });

        foreach (var dataset in datasets)
        {
            graph.Edges.Add(new LineageEdge
            {
                From = $"dataset-{dataset.Key}",
                To = "dashboard",
                Label = "KPI / Report"
            });
        }

        return graph;
    }
}
