using ReportService.AppHost;

namespace ReportService.AppHost.Tests;

/// <summary>
/// The composition composes no distributed cache: its pins name only the
/// dependencies it starts, and its assembly carries no Valkey hosting
/// integration. Hermetic — a file read and reflection only, no container, no
/// network, no Aspire runtime.
/// </summary>
public sealed class CompositionDeclaresNoDistributedCacheTests
{
    /// <summary>
    /// The AppHost's own reader must read the repository's pins file without
    /// demanding an entry the composition no longer has.
    /// </summary>
    [Fact]
    public void ReadsTheRepositoryPinsForTheDependenciesTheCompositionStarts()
    {
        var pins = CompositionPins.Read(AppHostDirectory());

        Assert.False(string.IsNullOrWhiteSpace(pins.Database.Image));
        Assert.False(string.IsNullOrWhiteSpace(pins.Database.Tag));
        Assert.False(string.IsNullOrWhiteSpace(pins.WorkflowEngine.Image));
        Assert.False(string.IsNullOrWhiteSpace(pins.WorkflowEngine.Tag));
    }

    /// <summary>
    /// The removal's regression guard: a reintroduced <c>AddValkey</c> makes the
    /// AppHost reference the Valkey hosting integration again and fails here.
    /// </summary>
    [Fact]
    public void TheAppHostAssemblyDoesNotReferenceTheValkeyHostingIntegration()
    {
        var references = typeof(CompositionPins).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(
            references,
            reference => string.Equals(reference.Name, "Aspire.Hosting.Valkey", StringComparison.Ordinal));
    }

    private static string AppHostDirectory() => Path.Combine(
        RenderWorkerImage.ResolveRepositoryRoot(AppContext.BaseDirectory),
        "src",
        "ReportService.AppHost");
}
