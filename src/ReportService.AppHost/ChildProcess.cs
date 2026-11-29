using System.Diagnostics;
using System.Text;

namespace ReportService.AppHost;

/// <summary>
/// The start info of a child whose streams the AppHost reads: both redirected,
/// no shell, and decoded as UTF-8 on both streams (BUG-067).
/// </summary>
internal static class ChildProcess
{
    /// <summary>The start info of <paramref name="fileName"/>, run in <paramref name="workingDirectory"/>.</summary>
    public static ProcessStartInfo StartInfo(string fileName, string? workingDirectory = null) => new(fileName)
    {
        WorkingDirectory = workingDirectory ?? string.Empty,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
    };
}
