namespace CjmApply.Core.Models;

public sealed class JobRecord
{
    public string LinkedInJobId { get; set; } = "";
    public string JobTitle { get; set; } = "";
    public string Company { get; set; } = "";
    public string? Location { get; set; }
    public bool Viewed { get; set; }
    public string? PostedDateText { get; set; }
    public DateOnly? PostedDate { get; set; }
    public bool IsTopApplicant { get; set; }
    public string? ApplyUrl { get; set; }
    public string? CompensationText { get; set; }
    public string? CompSpecified { get; set; }
    /// <summary>Parsed annual USD low (from JD or CompensationText).</summary>
    public int? CompMin { get; set; }
    /// <summary>Parsed annual USD high (from JD or CompensationText).</summary>
    public int? CompMax { get; set; }
    public string? ResumeUsed { get; set; }
    public bool Applied { get; set; }
    public DateTime? AppliedAt { get; set; }
    public bool Ignored { get; set; }
    public DateTime? IgnoredAt { get; set; }
    /// <summary>Why the row was ignored (e.g. agent title triage).</summary>
    public string? IgnoredReason { get; set; }
    /// <summary>Who ignored the row: agent or user.</summary>
    public string? IgnoredBy { get; set; }
    public int? Rating { get; set; }
    /// <summary>Manual 1-100 score (Job Grid).</summary>
    public int? CmScore { get; set; }
    public bool Remote { get; set; }
    public int ApplyCount { get; set; }
    public string? JobDescription { get; set; }
    /// <summary>Untrimmed JD as captured; <see cref="JobDescription"/> holds the trimmed copy.</summary>
    public string? JobDescriptionRaw { get; set; }
    public DateTime? JobDescriptionCapturedAt { get; set; }
    public string? RawPaste { get; set; }
    /// <summary>Debug/source capture from Save open job description (header text used for Apps/posted/remote).</summary>
    public string? RawPasteJd { get; set; }
    /// <summary>Monotonic id assigned to every job touched by one Import Jobs call.</summary>
    public int? ImportBatchId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool ExistsInDatabase { get; set; }
}
