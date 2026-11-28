using Microsoft.Extensions.Configuration;
using ReportService.AppHost;

namespace ReportService.AppHost.Tests;

/// <summary>
/// The page-code plugin settings of the local composition: what they give the render and
/// merge workers (one read-only mount, the same ordered assembly paths) and every setting
/// they refuse, each refusal naming the setting. Files only under a temporary directory.
/// </summary>
public sealed class PageCodePluginsTests : IDisposable
{
    private const string DirectoryKey = PageCodePlugins.DirectorySetting;
    private const string AssembliesKey = PageCodePlugins.AssembliesSetting;

    private readonly string _root;

    public PageCodePluginsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "page-code-plugins-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "qrcoder"));
        Directory.CreateDirectory(Path.Combine(_root, "a", "b"));
        File.WriteAllText(Path.Combine(_root, "qrcoder", "X.dll"), "x");
        File.WriteAllText(Path.Combine(_root, "a", "b", "X.dll"), "x");
        File.WriteAllText(Path.Combine(_root, "Y.dll"), "y");
    }

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void NothingIsHandedOverByDefault() =>
        Assert.Null(PageCodePlugins.Read(Configuration(), translateForEngine: false));

    [Fact]
    public void OneAssemblyGivesTheMountAndOneVariable()
    {
        var plugins = PageCodePlugins.Read(Configuration((DirectoryKey, _root), (AssembliesKey + ":0", "qrcoder/X.dll")), translateForEngine: false)!;

        Assert.Equal(Path.GetFullPath(_root), plugins.MountSource);
        Assert.Equal([("PageCodes__Assemblies__0", "/opt/reportservice/page-codes/qrcoder/X.dll")], plugins.Environment);
    }

    [Fact]
    public void TwoAssembliesKeepTheirOrderInIndexedAndInListForm()
    {
        var indexed = PageCodePlugins.Read(
            Configuration((DirectoryKey, _root), (AssembliesKey + ":0", "Y.dll"), (AssembliesKey + ":1", "qrcoder/X.dll")),
            translateForEngine: false)!;
        var listed = PageCodePlugins.Read(Configuration((DirectoryKey, _root), (AssembliesKey, "Y.dll; qrcoder/X.dll")), translateForEngine: false)!;

        string[] expected = ["/opt/reportservice/page-codes/Y.dll", "/opt/reportservice/page-codes/qrcoder/X.dll"];
        Assert.Equal(expected, indexed.AssemblyPaths);
        Assert.Equal(expected, listed.AssemblyPaths);
        Assert.Equal(["PageCodes__Assemblies__0", "PageCodes__Assemblies__1"], indexed.Environment.Select(item => item.Name));
    }

    [Theory]
    [InlineData("qrcoder\\X.dll", "/opt/reportservice/page-codes/qrcoder/X.dll")]
    [InlineData("a\\b/X.dll", "/opt/reportservice/page-codes/a/b/X.dll")]
    public void WindowsAndMixedSeparatorsAreNormalisedForTheContainer(string entry, string expected)
    {
        var plugins = PageCodePlugins.Read(Configuration((DirectoryKey, _root), (AssembliesKey + ":0", entry)), translateForEngine: false)!;

        Assert.Equal([expected], plugins.AssemblyPaths);
    }

    [Fact]
    public void TheMountSourceTakesTheEngineFormOnlyWhenAsked()
    {
        var configuration = Configuration((DirectoryKey, _root), (AssembliesKey + ":0", "Y.dll"));
        var full = Path.GetFullPath(_root);

        Assert.Equal(full, PageCodePlugins.Read(configuration, translateForEngine: false)!.MountSource);
        Assert.Equal(SharedStorageRoot.ToEnginePath(full), PageCodePlugins.Read(configuration, translateForEngine: true)!.MountSource);
    }

    [Fact]
    public void AssembliesWithoutADirectoryAreRefused() =>
        AssertRefused(DirectoryKey, (AssembliesKey + ":0", "Y.dll"));

    [Fact]
    public void ADirectoryWithoutAssembliesIsRefused() =>
        AssertRefused(AssembliesKey, (DirectoryKey, _root));

    [Fact]
    public void AMissingDirectoryIsRefused() =>
        AssertRefused(DirectoryKey, (DirectoryKey, Path.Combine(_root, "absent")), (AssembliesKey + ":0", "Y.dll"));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEmptyOrBlankIndexedEntryIsRefused(string entry) =>
        AssertRefused(AssembliesKey, (DirectoryKey, _root), (AssembliesKey + ":0", entry));

    [Fact]
    public void AnEmptySegmentOfAListIsRefused() =>
        AssertRefused(AssembliesKey, (DirectoryKey, _root), (AssembliesKey, "Y.dll;;qrcoder/X.dll"));

    [Theory]
    [InlineData("/x.dll")]
    [InlineData("\\x.dll")]
    [InlineData("C:\\x.dll")]
    [InlineData("C:/x.dll")]
    [InlineData("C:x.dll")]
    [InlineData("\\\\host\\share\\x.dll")]
    public void ARootedEntryIsRefused(string entry) =>
        AssertRefused(AssembliesKey, (DirectoryKey, _root), (AssembliesKey + ":0", entry));

    [Theory]
    [InlineData("../x.dll")]
    [InlineData("a\\..\\x.dll")]
    public void AnEntryThatLeavesTheDirectoryIsRefused(string entry) =>
        AssertRefused(AssembliesKey, (DirectoryKey, _root), (AssembliesKey + ":0", entry));

    [Theory]
    [InlineData("qrcoder/X.dll", "qrcoder\\X.dll")]
    [InlineData("qrcoder/X.dll", "QRCODER/x.dll")]
    public void AnEntryListedTwiceIsRefused(string first, string second) =>
        AssertRefused(AssembliesKey, (DirectoryKey, _root), (AssembliesKey + ":0", first), (AssembliesKey + ":1", second));

    [Fact]
    public void AMissingFileIsRefused() =>
        AssertRefused(AssembliesKey, (DirectoryKey, _root), (AssembliesKey + ":0", "qrcoder/Absent.dll"));

    private static void AssertRefused(string setting, params (string Key, string Value)[] values)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => PageCodePlugins.Read(Configuration(values), translateForEngine: false));
        Assert.Contains($"'{setting}'", failure.Message, StringComparison.Ordinal);
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(value.Key, value.Value)))
            .Build();
}
