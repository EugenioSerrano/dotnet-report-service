namespace ReportService.Samples.PriorityDemo;

/// <summary>The upload session's status projection, as <c>GET /api/v1/uploads/{uploadId}</c> answers it.</summary>
internal sealed record UploadStatus
{
    /// <summary>The session's identifier.</summary>
    public string UploadId { get; init; } = string.Empty;

    /// <summary>The session's state: <c>created</c>, <c>uploading</c>, <c>verifying</c>, <c>ready</c>, <c>rejected</c> or <c>expired</c>.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>The stable code of a refused upload; null otherwise.</summary>
    public string? RejectionCode { get; init; }

    /// <summary>The plain reason a refused upload carries; null otherwise.</summary>
    public string? RejectionReason { get; init; }
}

/// <summary>The report job's status projection, as <c>GET /api/v1/report-jobs/{reportJobId}</c> answers it.</summary>
internal sealed record JobStatus
{
    /// <summary>The job's identifier.</summary>
    public string ReportJobId { get; init; } = string.Empty;

    /// <summary>Where the job is: queued, validating, partitioning, running, finalizing, succeeded, failed, cancelling or cancelled.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>The step the job is in while it runs; null when it is queued or has ended.</summary>
    public string? Stage { get; init; }

    /// <summary>The job's counted progress.</summary>
    public JobProgress Progress { get; init; } = new();

    /// <summary>One entry per requested output.</summary>
    public IReadOnlyList<JobOutput> Outputs { get; init; } = [];

    /// <summary>The stable code of the condition that ended a failed job; null otherwise.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>The message a failed job carries; null when the condition has none.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>When the job was accepted.</summary>
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>When the job entered its first step.</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>When the job ended.</summary>
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>The declared and effective priority class of the job.</summary>
    public JobPriority Priority { get; init; } = new();
}

/// <summary>A job's counted progress; a total is null until the job has counted it.</summary>
internal sealed record JobProgress
{
    /// <summary>How many records the job has read.</summary>
    public int? RecordsRead { get; init; }

    /// <summary>How many records the document holds; null until counted.</summary>
    public int? RecordsTotal { get; init; }

    /// <summary>How many blocks of the report are finished.</summary>
    public int? BlocksCompleted { get; init; }

    /// <summary>How many blocks the job was divided into; null until known.</summary>
    public int? BlocksTotal { get; init; }

    /// <summary>How many pages are finished.</summary>
    public int? PagesGenerated { get; init; }
}

/// <summary>One requested output of a job.</summary>
internal sealed record JobOutput
{
    /// <summary>The requested format, <c>pdf</c> in this demo.</summary>
    public string? Format { get; init; }

    /// <summary>The output's state: pending, running, succeeded, failed or cancelled.</summary>
    public string? Status { get; init; }

    /// <summary>The published file's identifier once it exists.</summary>
    public string? ArtifactId { get; init; }

    /// <summary>The stable code of a failed output.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>The plain message of a failed output.</summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>The job's declared priority and the class it is dispatched on.</summary>
internal sealed record JobPriority
{
    /// <summary>The priority the job was created with; it never changes.</summary>
    public string? Declared { get; init; }

    /// <summary>The class the job is dispatched on; a scheduling rule may move it.</summary>
    public string? Effective { get; init; }
}

/// <summary>The answer of <c>POST /api/v1/report-jobs</c>.</summary>
internal sealed record JobAccepted
{
    /// <summary>The created job's identifier.</summary>
    public string ReportJobId { get; init; } = string.Empty;

    /// <summary>The job's state at acceptance.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>The relative URL of the job's status read.</summary>
    public string? StatusUrl { get; init; }
}

/// <summary>An RFC 9457 problem document's members this sample reads.</summary>
internal sealed record ProblemDetails
{
    /// <summary>The stable condition code.</summary>
    public string? Code { get; init; }

    /// <summary>The service's plain description of the condition.</summary>
    public string? Detail { get; init; }
}
