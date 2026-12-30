using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Relations;

public sealed class DatabaseConnectionEntity
{
    [Key]
    public int Id { get; set; }

    [MaxLength(120)]
    public string Name { get; set; } = "";

    [MaxLength(40)]
    public string Provider { get; set; } = "SqlServer";

    public string ProtectedConnectionString { get; set; } = "";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class GlobalRelationEntity
{
    [Key]
    public int Id { get; set; }

    [MaxLength(150)]
    public string Name { get; set; } = "";

    [MaxLength(150)]
    public string GlobalTableName { get; set; } = "";

    [MaxLength(100)]
    public string CreatedBy { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<GlobalRelationEndpointEntity> Endpoints { get; set; } = new();
}

public sealed class GlobalRelationEndpointEntity
{
    [Key]
    public int Id { get; set; }

    public int GlobalRelationId { get; set; }
    public GlobalRelationEntity? GlobalRelation { get; set; }

    public int DatabaseConnectionId { get; set; }
    public DatabaseConnectionEntity? DatabaseConnection { get; set; }

    [MaxLength(80)]
    public string Alias { get; set; } = "";

    [MaxLength(128)]
    public string SchemaName { get; set; } = "dbo";

    [MaxLength(128)]
    public string TableName { get; set; } = "";

    [MaxLength(128)]
    public string KeyColumn { get; set; } = "";

    public int DisplayOrder { get; set; }
}

public sealed class DatabaseConnectionCreateViewModel
{
    [Required]
    [MaxLength(120)]
    public string Name { get; set; } = "";

    [Required]
    public string ConnectionString { get; set; } = "";
}

public sealed class RelationCreateViewModel
{
    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = "";

    [MinLength(2)]
    public List<RelationEndpointInputModel> Endpoints { get; set; } = new();
}

public sealed class RelationEndpointInputModel
{
    public int DatabaseConnectionId { get; set; }

    [Required]
    [MaxLength(80)]
    public string Alias { get; set; } = "";

    [Required]
    [MaxLength(128)]
    public string SchemaName { get; set; } = "dbo";

    [Required]
    [MaxLength(128)]
    public string TableName { get; set; } = "";

    [Required]
    [MaxLength(128)]
    public string KeyColumn { get; set; } = "";
}

public sealed class GlobalRelationListItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string GlobalTableName { get; set; } = "";
    public int EndpointCount { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = "";
}
