using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Reports;

/// <summary>
/// One saved report customisation: the styling/edit state for a single
/// element on a single page. Stored server-side so an edit made by one user
/// is seen by everyone, unlike the browser-local version this replaces.
/// </summary>
public class ReportEditEntity
{
    [Key]
    public int Id { get; set; }

    /// <summary>Page path the element belongs to, e.g. /Dashboard/Main.</summary>
    [MaxLength(200)]
    public string PageKey { get; set; } = "";

    /// <summary>Element identity within that page (see report-editor.js idOf).</summary>
    [MaxLength(400)]
    public string ElementId { get; set; } = "";

    /// <summary>The edit itself, as the JSON blob the editor produces.</summary>
    public string PayloadJson { get; set; } = "";

    public DateTime UpdatedUtc { get; set; }

    [MaxLength(100)]
    public string UpdatedBy { get; set; } = "";
}
