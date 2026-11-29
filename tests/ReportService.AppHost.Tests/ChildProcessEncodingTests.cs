using System.Diagnostics;
using System.Reflection;
using System.Text;
using ReportService.AppHost;

namespace ReportService.AppHost.Tests;

/// <summary>
/// The AppHost decodes its child processes' UTF-8 output correctly (BUG-067). The
/// start-info factory is the one place a child is configured; these facts prove its
/// explicit UTF-8 decoding on both streams and that a real child writing the UTF-8
/// bytes <c>E2 96 A0</c> (the black square <c>■</c>) is collected as that glyph, not
/// as the OEM mis-decode <c>Γûá</c>. Hermetic — a file read and a local child process
/// only, no container, network or Aspire runtime.
/// </summary>
public sealed class ChildProcessEncodingTests
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(30);

    private static readonly string FlooderDll =
        typeof(ChildProcessEncodingTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "StreamFlooderDll")
            .Value
        ?? throw new InvalidOperationException("The StreamFlooderDll assembly metadata is missing or empty.");

    /// <summary>
    /// The deterministic red: the factory must set both encodings explicitly, so the
    /// decoding does not depend on the platform's or the test host's console default.
    /// </summary>
    [Fact]
    public void StartInfoDecodesBothStreamsAsUtf8()
    {
        var startInfo = ChildProcess.StartInfo("dotnet");

        Assert.Equal(Encoding.UTF8, startInfo.StandardOutputEncoding);
        Assert.Equal(Encoding.UTF8, startInfo.StandardErrorEncoding);
        Assert.True(startInfo.RedirectStandardOutput);
        Assert.True(startInfo.RedirectStandardError);
        Assert.False(startInfo.UseShellExecute);
    }

    [Fact]
    public async Task CollectsTheUtf8GlyphFromStandardOutput()
    {
        var (stdOut, stdErr) = await RunFlooderAsync("--stdout-hex", "E296A0");

        Assert.Equal("■", stdOut);
        Assert.Equal(string.Empty, stdErr);
    }

    [Fact]
    public async Task CollectsTheUtf8GlyphFromStandardError()
    {
        var (stdOut, stdErr) = await RunFlooderAsync("--stderr-hex", "E296A0");

        Assert.Equal(string.Empty, stdOut);
        Assert.Equal("■", stdErr);
    }

    private static async Task<(string StdOut, string StdErr)> RunFlooderAsync(string option, string value)
    {
        Assert.True(File.Exists(FlooderDll), $"The flooder binary was not found at {FlooderDll}.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var startInfo = ChildProcess.StartInfo("dotnet");
        startInfo.ArgumentList.Add(FlooderDll);
        startInfo.ArgumentList.Add(option);
        startInfo.ArgumentList.Add(value);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the flooder.");
        var drain = SharedStorageRoot.DrainToExitAsync(process, cancellationToken);

        var finished = await Task.WhenAny(drain, Task.Delay(DrainTimeout, cancellationToken));
        if (finished != drain)
        {
            process.Kill(entireProcessTree: true);
            await Observe(drain);
            Assert.Fail($"The flooder drain did not complete within {DrainTimeout.TotalSeconds:F0}s.");
        }

        var captured = await drain;
        Assert.Equal(0, process.ExitCode);
        return captured;
    }

    private static async Task Observe(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A killed child may fault the drain or complete with partial content;
            // awaiting it here observes the task so it never faults unobserved.
        }
    }
}
