namespace MIS.KPI.Models.Relations;

public sealed class GlobalRelationPageViewModel
{
    public DatabaseConnectionCreateViewModel Connection { get; set; } = new();
    public RelationCreateViewModel Relation { get; set; } = new();
    public List<DatabaseConnectionEntity> Connections { get; set; } = new();
    public List<GlobalRelationListItem> Relations { get; set; } = new();
}
