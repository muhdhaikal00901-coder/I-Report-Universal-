using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Support;

/// <summary>
/// One helpdesk / support ticket (workbook sheet: fact_helpdesk_ticket).
/// </summary>
public class HelpdeskTicketEntity
{
    [Key]
    public int Id { get; set; }

    public int TicketSeqNo { get; set; }
    public string TrackingId { get; set; } = "";
    public string CreatedDate { get; set; } = "";
    public string UpdatedDate { get; set; } = "";
    public string ResolvedDate { get; set; } = "";
    public string RequesterName { get; set; } = "";
    public string RequesterEmail { get; set; } = "";
    public string Category { get; set; } = "";
    public string Priority { get; set; } = "";
    public string Status { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";
    public string Owner { get; set; } = "";
    public string TimeWorked { get; set; } = "";
    public string ContactNo { get; set; } = "";
    public string Department { get; set; } = "";
    public string TicketPriorityExt { get; set; } = "";
    public string TicketGroupExt { get; set; } = "";
    public string TicketGroupCategoryExt { get; set; } = "";
    public string TicketGroupCategoryDetail { get; set; } = "";
    public string TicketUrl { get; set; } = "";
}
