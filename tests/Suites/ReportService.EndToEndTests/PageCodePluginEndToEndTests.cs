using System.Globalization;
using System.Text;
using ReportService.Pdf.PageCodes.Hosting;
using ReportService.Pdf.Verification;
using ReportService.Pdf.Verification.PageCodes;

namespace ReportService.EndToEndTests;

/// <summary>
/// The sample QR page-code generator supplied to the whole local composition as a
/// plugin: its publish output, built with this project, is the plugin directory the
/// composition mounts into the render worker (which takes the template and proves the
/// code on its sample) and the merge worker (which draws it), with the same assembly
/// path for both. A multi-block job publishes one PDF in which every page carries
/// exactly one code object, inside the declared area, whose content is the QR
/// generator's content for the value the declared source gives on that page. The
/// expected content is computed here by loading the same publish output through the
/// product's own plugin loader, independently of the workers, and the value from the
/// template's identity, the page's position and the running header. The merge worker
/// reports the generator as a configured one, every page coded, no failure.
/// </summary>
[Trait("Requires", "printing")]
public sealed class PageCodePluginEndToEndTests : IDisposable
{
    private const string Generator = "qrcoder-qr";
    private const string PluginFolder = "page-code-plugins";
    private const string PluginAssembly = "qrcoder/ReportService.Samples.PageCodes.QrCoder.dll";
    private const string Header = "Statement";

    private static readonly TimeSpan JobDeadline = TimeSpan.FromMinutes(30);

    // Right of the narrowed table, inside the margins, clear of the numbering area; square for a QR.
    private static readonly PageCodeRectangle CodeArea = new(170, 20, 25, 25);

    private static readonly Dictionary<string, string> Options = new(StringComparer.Ordinal) { ["errorCorrection"] = "M" };

    private static readonly string PluginDirectory = Path.Combine(AppContext.BaseDirectory, PluginFolder);

    private readonly MultiBlockStage _stage = new(
        packageTransform: WithPageCode,
        compositionArguments:
        [
            "--PageCodes:Plugins:Directory=" + PluginDirectory,
            "--PageCodes:Plugins:Assemblies:0=" + PluginAssembly,
        ]);

    /// <inheritdoc />
    public void Dispose() => _stage.Dispose();

    [Fact]
    public async Task EveryPageCarriesTheQrCodeOfThePluginLoadedByBothWorkers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Assert.True(
            File.Exists(Path.Combine(PluginDirectory, PluginAssembly)),
            "the sample's publish output is not beside the tests: the build that publishes it has not run");

        await using var composition = await _stage.StartAsync(cancellationToken);
        await _stage.TakeTemplateAsync(composition, cancellationToken);

        var uploadId = await _stage.SeedConfirmingUploadAsync(composition, cancellationToken, null);
        var reportJobId = await _stage.SubmitAsync(composition, uploadId, cancellationToken);
        await _stage.CompleteUploadAsync(composition, uploadId, cancellationToken);
        var ended = await _stage.WaitForEndAsync(composition, reportJobId, cancellationToken, JobDeadline);

        Assert.Equal("SUCCEEDED", ended.Status);
        Assert.Equal("SUCCEEDED", ended.OutputStatus);
        Assert.Null(ended.OutputErrorCode);
        var path = await _stage.DownloadAsync(
            composition,
            ended.ObjectKey!,
            ended.SizeBytes!.Value,
            ended.Sha256!,
            "page-code-plugin.pdf",
            cancellationToken);
        var reading = PdfWordReader.ReadDocument(path, MultiBlockStage.Margins);
        var partition = await _stage.ReadPartitionAsync(composition, reportJobId, cancellationToken);
        Assert.True(partition.BlockCount >= 2, "the snapshot partitions into several blocks");

        AssertCodes(reading);

        var log = await MultiBlockStage.ReadWorkerLogAsync(composition.App, "merge-worker", cancellationToken);
        Assert.Contains(log, line =>
            line.Contains("page codes: generator=" + Generator, StringComparison.Ordinal)
            && line.Contains("origin=configured", StringComparison.Ordinal)
            && line.Contains(string.Create(CultureInfo.InvariantCulture, $"pages={reading.Pages.Count} "), StringComparison.Ordinal)
            && line.Contains("failures=0", StringComparison.Ordinal));
    }

    private void AssertCodes(PdfDocumentReading reading)
    {
        var registered = Assert.Single(
            PageCodeRegistration.Load(Path.Combine(PluginDirectory, PluginAssembly)),
            candidate => candidate.Generator.Name == Generator);
        var total = reading.Pages.Count;
        var region = CodeArea.Region;
        foreach (var page in reading.Pages)
        {
            var value = string.Create(
                CultureInfo.InvariantCulture,
                $"{_stage.TemplateId}|{page.Number}/{total}|{Header}");
            var expected = registered.Generator.Generate(value, Options, CodeArea.Size).Content!;

            var form = Assert.Single(page.Graphics!.Forms, candidate =>
                candidate.BoundingBox is { Count: 4 } box
                && Math.Abs(box[2] - region.WidthPt) < 0.05
                && Math.Abs(box[3] - region.HeightPt) < 0.05);
            Assert.Equal(expected, form.Content);
            var drawing = Assert.Single(page.Graphics.Drawings, candidate => candidate.Name == form.Name);
            Assert.Equal(region.LeftPt, drawing.Matrix[4], 1);
            Assert.Equal(page.Page.Height - region.TopPt - region.HeightPt, drawing.Matrix[5], 1);
            Assert.Empty(PageCodeText.Inside(page.Page, region));
        }
    }

    // The stage's own package, with the table narrowed to leave a column for the code
    // inside the right margin and the per-page code declared on the plugin's QR generator.
    private static Dictionary<string, byte[]> WithPageCode(Dictionary<string, byte[]> files)
    {
        var styles = Encoding.UTF8.GetString(files["html/styles.css"]);
        files["html/styles.css"] = Encoding.UTF8.GetBytes(
            styles + "\ntable.items { width: 150mm; }\n.document-header { width: 150mm; }\n");

        var manifest = Encoding.UTF8.GetString(files["template.yaml"]);
        var newline = manifest.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = manifest.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var pdf = lines.FindIndex(line => string.Equals(line.Trim(), "pdf:", StringComparison.Ordinal));
        var indent = new string(' ', lines[pdf].Length - lines[pdf].TrimStart().Length + 2);
        lines.InsertRange(pdf + 1,
        [
            indent + "pageCode:",
            indent + "  generator: " + Generator,
            indent + "  options: { errorCorrection: \"M\" }",
            indent + "  area: { leftMm: 170, topMm: 20, widthMm: 25, heightMm: 25 }",
            indent + "  source:",
            indent + "    value: \"{template.id}|{page.number}/{page.total}|{match}\"",
            indent + "    match: { pattern: \"" + Header + "\", maxLength: 9 }",
        ]);
        files["template.yaml"] = Encoding.UTF8.GetBytes(string.Join(newline, lines));
        return files;
    }
}
