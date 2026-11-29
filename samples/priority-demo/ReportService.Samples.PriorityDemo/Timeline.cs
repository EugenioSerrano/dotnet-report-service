using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ReportService.Samples.PriorityDemo;

/// <summary>
/// Owns the console timeline: a line per job whenever its status, stage,
/// priority, blocks or pages change, each line relative to the run's start and
/// tagged with a three-letter job name. It also times each stage it sees, so the
/// summary can report the one-page job's resolving step, which carries the
/// template's first-reference take.
/// </summary>
internal sealed class Timeline(Stopwatch clock)
{
    private readonly Dictionary<string, string> _lastLine = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StageTrace> _stages = new(StringComparer.Ordinal);

    /// <summary>Reports a job's state when it differs from the last line of its tag.</summary>
    /// <param name="tag">The job's three-letter tag, <c>BAT</c> or <c>ONE</c>.</param>
    /// <param name="job">The job's status projection.</param>
    public void Report(string tag, JobStatus job)
    {
        ObserveStage(tag, job.Stage);

        var line = new StringBuilder()
            .Append(tag)
            .Append("  ")
            .Append(job.Status)
            .Append('/')
            .Append(job.Stage ?? "-")
            .Append("  priority ")
            .Append(job.Priority.Declared ?? "?")
            .Append('/')
            .Append(job.Priority.Effective ?? "?")
            .Append("  blocks ")
            .Append(job.Progress.BlocksCompleted?.ToString(CultureInfo.InvariantCulture) ?? "-")
            .Append('/')
            .Append(job.Progress.BlocksTotal?.ToString(CultureInfo.InvariantCulture) ?? "?")
            .Append("  pages ")
            .Append(job.Progress.PagesGenerated?.ToString(CultureInfo.InvariantCulture) ?? "-")
            .ToString();

        if (job.ErrorCode is not null)
        {
            line += "  " + job.ErrorCode;
        }

        if (!string.Equals(_lastLine.GetValueOrDefault(tag), line, StringComparison.Ordinal))
        {
            _lastLine[tag] = line;
            Note(line);
        }
    }

    /// <summary>Prints one line with the run's elapsed time and no job tag.</summary>
    /// <param name="text">The line to print.</param>
    public void Note(string text) =>
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[{Elapsed}] {text}"));

    /// <summary>How long the job was observed in one stage, if the stage was observed.</summary>
    /// <param name="tag">The job's tag.</param>
    /// <param name="stage">The stage name the status projection reports.</param>
    public TimeSpan? StageDuration(string tag, string stage) =>
        _stages.TryGetValue(tag, out var trace) && trace.Durations.TryGetValue(stage, out var duration) ? duration : null;

    /// <summary>The run's elapsed time, as the timeline prints it.</summary>
    public TimeSpan Now => clock.Elapsed;

    /// <summary>Formats a duration as the timeline's relative time.</summary>
    /// <param name="elapsed">The duration to print.</param>
    public static string Format(TimeSpan elapsed) =>
        elapsed.ToString(@"mm\:ss\.fff", CultureInfo.InvariantCulture);

    private string Elapsed => Format(clock.Elapsed);

    private void ObserveStage(string tag, string? stage)
    {
        if (!_stages.TryGetValue(tag, out var trace))
        {
            trace = new StageTrace(stage, clock.Elapsed);
            _stages[tag] = trace;
            return;
        }

        if (string.Equals(trace.Stage, stage, StringComparison.Ordinal))
        {
            return;
        }

        if (trace.Stage is not null)
        {
            var duration = clock.Elapsed - trace.StartedAt;
            trace.Durations[trace.Stage] = trace.Durations.TryGetValue(trace.Stage, out var seen) ? seen + duration : duration;
        }

        trace.Stage = stage;
        trace.StartedAt = clock.Elapsed;
    }

    /// <summary>The stage a job is in and the instants the timeline has seen.</summary>
    private sealed class StageTrace(string? stage, TimeSpan startedAt)
    {
        public string? Stage { get; set; } = stage;

        public TimeSpan StartedAt { get; set; } = startedAt;

        public Dictionary<string, TimeSpan> Durations { get; } = new(StringComparer.Ordinal);
    }
}
