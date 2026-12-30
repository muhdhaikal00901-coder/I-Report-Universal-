using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Data;

/// <summary>
/// One recorded attempt at a SharePoint / OneDrive sync.
///
/// Sync history used to live only in SharePointSyncState, which is a
/// singleton held in memory. That meant every restart erased the record of
/// what had been pulled in and when - so "the sync has been failing since
/// Tuesday" was unanswerable, and System health could only ever describe the
/// current process's own lifetime. A scheduled job whose history disappears
/// on restart is a job nobody can audit.
///
/// Rows are written by SharePointSyncService.RunAsync for both manual and
/// scheduled runs, and read by the System health page. The in-memory state
/// is kept as well: it still holds the per-file version markers that let a
/// scheduled run skip unchanged files, which is a different question from
/// "what happened and when".
/// </summary>
public class SyncRunEntity
{
    [Key]
    public int Id { get; set; }

    public DateTime StartedUtc { get; set; }

    public DateTime FinishedUtc { get; set; }

    /// <summary>"Manual", "Scheduled" or "Test".</summary>
    [MaxLength(20)]
    public string Trigger { get; set; } = "Manual";

    /// <summary>Who pressed the button. Blank for a scheduled run.</summary>
    [MaxLength(200)]
    public string RunBy { get; set; } = "";

    public bool Success { get; set; }

    /// <summary>True when every source was already up to date.</summary>
    public bool Skipped { get; set; }

    /// <summary>How many sources were considered in this run.</summary>
    public int SourceCount { get; set; }

    public int RowsImported { get; set; }

    public int WarningCount { get; set; }

    /// <summary>
    /// The outcome in words - the same sentence shown on screen. Capped
    /// generously rather than tightly: a failure message naming three broken
    /// links is exactly the row somebody will need months later.
    /// </summary>
    [MaxLength(2000)]
    public string Message { get; set; } = "";
}
