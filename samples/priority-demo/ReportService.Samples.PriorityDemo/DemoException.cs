namespace ReportService.Samples.PriorityDemo;

/// <summary>Invalid command-line arguments; the entry point answers it with exit code 2.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>
/// A condition the sample reports with one clear message and exit code 1: an
/// unreachable API, a refused request, a rejected upload, a failed job or a
/// demo that did not show what it was asked to show. The message carries the
/// service's stable code and never a stack trace.
/// </summary>
internal sealed class DemoException(string message) : Exception(message);
