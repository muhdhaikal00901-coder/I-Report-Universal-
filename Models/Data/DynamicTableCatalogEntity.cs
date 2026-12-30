using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Data;

public class DynamicTableCatalogEntity
{
    [Key]
    public int Id { get; set; }
    public string SheetName { get; set; } = "";
    public string TableName { get; set; } = "";
    public string ColumnsCsv { get; set; } = "";
    public int RowCount { get; set; }
    public DateTime ImportedAtUtc { get; set; }
}
