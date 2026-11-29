using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ReportService.Samples.PriorityDemo;

/// <summary>
/// One run of the demo: publish the two packages, upload the batch and N
/// one-page datasets, submit the batch at its class, wait until it is
/// rendering, send the N one-page job requests together at their class, follow
/// every job, download the N + 1 PDFs into the current directory and print the
/// verdict. Exit code 0 means every one-page report succeeded while the batch
/// was still running; 1 a service or demo failure; 2 a usage error.
/// </summary>
internal static class Program
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan NoPageHintAfter = TimeSpan.FromMinutes(2);
    private const int MaxConcurrentSubmissions = 4;
    private const string BatchTag = "BAT";
    private const string BatchPdfName = "big-low.pdf";

    /// <summary>Runs one demo and returns its exit code.</summary>
    /// <param name="args">The process arguments.</param>
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        if (Array.Exists(args, static argument => argument is "--help" or "-h"))
        {
            Console.WriteLine(Options.Usage);
            return 0;
        }

        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (UsageException exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine(Options.Usage);
            return 2;
        }

        using var timeout = new CancellationTokenSource(options.Timeout);
        try
        {
            await RunAsync(options, timeout.Token).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            Console.Error.WriteLine($"The run exceeded --timeout {Format(options.Timeout)} before every job finished.");
            return 1;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("A request did not answer in time; retry the run.");
            return 1;
        }
        catch (DemoException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (HttpRequestException exception)
        {
            Console.Error.WriteLine($"The API at {options.ApiBase} could not be reached: {exception.Message}");
            return 1;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"The demo could not read or write a file: {exception.Message}");
            return 1;
        }
        catch (UnauthorizedAccessException exception)
        {
            Console.Error.WriteLine($"The demo is not allowed to read or write a file: {exception.Message}");
            return 1;
        }
    }

    private static async Task RunAsync(Options options, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var timeline = new Timeline(clock);
        PrintHeader(options);

        var publisher = new TemplatePublisher(options.TemplateSource, options.Consumer);
        var batchPackage = Publish(timeline, publisher, options.BatchTemplateDirectory, options.BatchTemplate, options.TemplateVersion);
        var onePagePackage = Publish(timeline, publisher, options.SmallTemplateDirectory, options.SmallTemplate, options.TemplateVersion);

        using var client = new ApiClient(options.ApiBase, options.Consumer);
        await CheckHealthAsync(client, timeline, options, cancellationToken).ConfigureAwait(false);

        var context = new RunContext(options, client, timeline, batchPackage, onePagePackage);
        var runId = InvoiceData.CreateRunId();
        var batchData = InvoiceData.GenerateBatch(options.BatchTemplateDirectory, options.Invoices, options.DataDirectory, runId);
        timeline.Note(string.Create(
            CultureInfo.InvariantCulture,
            $"{BatchTag} data {batchData.RecordCount} records, {batchData.SizeBytes} bytes, sha256 {batchData.Sha256}, kept at {batchData.Path}"));
        var onePageData = new GeneratedDataset[options.SmallReports];
        for (var index = 1; index <= options.SmallReports; index++)
        {
            onePageData[index - 1] = InvoiceData.GenerateOnePage(options.SmallTemplateDirectory, index, options.DataDirectory, runId);
            timeline.Note(string.Create(
                CultureInfo.InvariantCulture,
                $"SM{index} data {onePageData[index - 1].RecordCount} record, {onePageData[index - 1].SizeBytes} bytes, sha256 {onePageData[index - 1].Sha256}, kept at {onePageData[index - 1].Path}"));
        }

        var batchUpload = await UploadAsync(context, BatchTag, batchData, cancellationToken).ConfigureAwait(false);
        var onePageUploads = new string[options.SmallReports];
        for (var index = 1; index <= options.SmallReports; index++)
        {
            onePageUploads[index - 1] = await UploadAsync(
                context,
                string.Create(CultureInfo.InvariantCulture, $"SM{index}"),
                onePageData[index - 1],
                cancellationToken).ConfigureAwait(false);
        }

        var batch = await SubmitAsync(context, BatchTag, batchUpload, options.BigPriority, cancellationToken).ConfigureAwait(false);
        var batchStopwatch = Stopwatch.StartNew();
        timeline.Note($"{BatchTag} submitted report job {batch.ReportJobId} at priority {options.BigPriority}");
        await WaitForBatchRenderingAsync(context, batch, cancellationToken).ConfigureAwait(false);

        var smalls = await SubmitOnePageReportsAsync(context, onePageUploads, cancellationToken).ConfigureAwait(false);
        var outcome = await FollowAllAsync(context, batch, smalls, batchStopwatch, cancellationToken).ConfigureAwait(false);

        PrintSummary(context, outcome);
    }

    private static void PrintHeader(Options options)
    {
        Console.WriteLine("Priority demo — a low-priority invoice batch and N normal-priority one-page reports submitted together");
        Console.WriteLine($"  API:         {options.ApiBase}");
        Console.WriteLine($"  consumer:    {options.Consumer}");
        Console.WriteLine($"  templates:   {options.BatchTemplate} {options.TemplateVersion} (batch), {options.SmallTemplate} {options.TemplateVersion} (one page)");
        Console.WriteLine($"  invoices:    {options.Invoices}");
        Console.WriteLine($"  one-page:    {options.SmallReports}");
        Console.WriteLine($"  priorities:  batch {options.BigPriority}, one page {options.SmallPriority}");
        Console.WriteLine($"  data:        {options.DataDirectory}");
        Console.WriteLine($"  output:      {options.OutputDirectory}");
        Console.WriteLine($"  source:      {options.TemplateSource}");
        Console.WriteLine($"  composition: {options.CompositionCommandForRun}");
        Console.WriteLine();
    }

    private static PublishedTemplate Publish(Timeline timeline, TemplatePublisher publisher, string directory, string templateId, string version)
    {
        var package = publisher.Publish(directory, templateId, version);
        timeline.Note(package.Published
            ? string.Create(CultureInfo.InvariantCulture, $"template {package.TemplateId} {package.Version} published to {publisher.TemplateSourceClassRoot} ({package.FileCount} files, {package.TotalSize} bytes, owner {package.Owner})")
            : $"template {package.TemplateId} {package.Version} already published — skipped");
        return package;
    }

    private static async Task CheckHealthAsync(ApiClient client, Timeline timeline, Options options, CancellationToken cancellationToken)
    {
        try
        {
            await client.CheckHealthAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DemoException exception)
        {
            throw new DemoException(
                $"{exception.Message}{Environment.NewLine}" +
                $"Start the local composition with:{Environment.NewLine}  {options.CompositionCommandForRun}{Environment.NewLine}" +
                "and read the endpoint the Aspire dashboard shows for the \"api\" resource.");
        }

        timeline.Note($"API answered /health at {options.ApiBase}");
    }

    private static async Task<string> UploadAsync(RunContext context, string tag, GeneratedDataset data, CancellationToken cancellationToken)
    {
        var upload = await context.Client.OpenUploadAsync(cancellationToken).ConfigureAwait(false);
        if (upload.UploadId.Length == 0)
        {
            throw new DemoException($"Opening an upload for {tag} was accepted but named no upload.");
        }

        context.Timeline.Note($"{tag} upload {upload.UploadId} opened");
        await context.Client.UploadContentAsync(upload.UploadId, data.Path, cancellationToken).ConfigureAwait(false);
        context.Timeline.Note(string.Create(
            CultureInfo.InvariantCulture,
            $"{tag} upload {upload.UploadId} content streamed, {data.SizeBytes} bytes"));
        await context.Client.CompleteUploadAsync(upload.UploadId, data.Sha256, cancellationToken).ConfigureAwait(false);
        var ready = await context.Client.WaitForUploadReadyAsync(upload.UploadId, cancellationToken).ConfigureAwait(false);
        context.Timeline.Note($"{tag} upload {ready.UploadId} {ready.Status}");
        return ready.UploadId;
    }

    private static async Task<JobStatus> SubmitAsync(RunContext context, string tag, string uploadId, string priority, CancellationToken cancellationToken)
    {
        var package = tag == BatchTag ? context.Batch : context.OnePage;
        var accepted = await context.Client.CreateJobAsync(package.TemplateId, package.Version, uploadId, priority, cancellationToken).ConfigureAwait(false);
        return new JobStatus { ReportJobId = accepted.ReportJobId, Status = accepted.Status };
    }

    private static async Task<JobStatus> WaitForBatchRenderingAsync(RunContext context, JobStatus batch, CancellationToken cancellationToken)
    {
        var noPagesSince = (TimeSpan?)null;
        var noPagesHinted = false;
        var agingWarned = false;
        while (true)
        {
            batch = await context.Client.GetJobAsync(batch.ReportJobId, cancellationToken).ConfigureAwait(false);
            context.Timeline.Report(BatchTag, batch);
            WarnAging(context, batch, ref agingWarned);
            if (IsTerminal(batch.Status))
            {
                throw JobFailure(context, BatchTag, batch);
            }

            if (IsRenderingWithBlocks(batch))
            {
                return batch;
            }

            HintNoPages(context, batch, ref noPagesSince, ref noPagesHinted);
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<SmallJob[]> SubmitOnePageReportsAsync(RunContext context, IReadOnlyList<string> uploads, CancellationToken cancellationToken)
    {
        using var gate = new SemaphoreSlim(MaxConcurrentSubmissions);
        var submissions = new Task<SmallJob>[uploads.Count];
        for (var index = 1; index <= uploads.Count; index++)
        {
            submissions[index - 1] = SubmitOnePageReportAsync(context, index, uploads[index - 1], gate, cancellationToken);
        }

        return await Task.WhenAll(submissions).ConfigureAwait(false);
    }

    private static async Task<SmallJob> SubmitOnePageReportAsync(
        RunContext context,
        int index,
        string uploadId,
        SemaphoreSlim gate,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var accepted = await context.Client.CreateJobAsync(
                context.OnePage.TemplateId,
                context.OnePage.Version,
                uploadId,
                context.Options.SmallPriority,
                cancellationToken).ConfigureAwait(false);
            var job = new SmallJob(index, accepted.ReportJobId, new JobStatus { ReportJobId = accepted.ReportJobId, Status = accepted.Status }, stopwatch);
            context.Timeline.Note($"{job.Tag} submitted report job {job.JobId} at priority {context.Options.SmallPriority}");
            return job;
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<DemoOutcome> FollowAllAsync(
        RunContext context,
        JobStatus batch,
        SmallJob[] smalls,
        Stopwatch batchStopwatch,
        CancellationToken cancellationToken)
    {
        JobStatus? batchAtLastSuccess = null;
        var batchElapsed = (TimeSpan?)null;
        string[]? stillRunningAtBatchEnd = null;
        string? lastSucceededTag = null;
        string? batchPdfPath = null;
        long batchPdfSize = 0;
        var agingWarned = false;

        while (true)
        {
            if (batchElapsed is null)
            {
                batch = await context.Client.GetJobAsync(batch.ReportJobId, cancellationToken).ConfigureAwait(false);
                context.Timeline.Report(BatchTag, batch);
                WarnAging(context, batch, ref agingWarned);
            }

            var pendingBefore = smalls.Where(static job => !job.IsTerminal).ToArray();
            string? succeededThisCycle = null;
            if (pendingBefore.Length > 0)
            {
                var statuses = await Task.WhenAll(pendingBefore.Select(job => context.Client.GetJobAsync(job.JobId, cancellationToken))).ConfigureAwait(false);
                for (var position = 0; position < pendingBefore.Length; position++)
                {
                    var job = pendingBefore[position];
                    job.Last = statuses[position];
                    context.Timeline.Report(job.Tag, job.Last);
                    if (job.Succeeded && job.Elapsed is null)
                    {
                        job.Elapsed = job.Stopwatch.Elapsed;
                        succeededThisCycle = job.Tag;
                        var (path, size) = await DownloadAsync(
                            context,
                            job.Tag,
                            job.Last,
                            string.Create(CultureInfo.InvariantCulture, $"small-normal-{job.Index}.pdf"),
                            cancellationToken).ConfigureAwait(false);
                        job.PdfPath = path;
                        job.PdfSize = size;
                    }
                }
            }

            foreach (var job in smalls)
            {
                if (job.Last.Status is "failed" or "cancelled")
                {
                    throw JobFailure(context, job.Tag, job.Last);
                }
            }

            if (batch.Status is "failed" or "cancelled")
            {
                throw JobFailure(context, BatchTag, batch);
            }

            if (batchElapsed is null && IsTerminal(batch.Status))
            {
                batchElapsed = batchStopwatch.Elapsed;
                stillRunningAtBatchEnd = pendingBefore.Select(static job => job.Tag).ToArray();
            }

            if (batchAtLastSuccess is null && succeededThisCycle is not null && smalls.All(static job => job.Succeeded))
            {
                lastSucceededTag = succeededThisCycle;
                batchAtLastSuccess = await context.Client.GetJobAsync(batch.ReportJobId, cancellationToken).ConfigureAwait(false);
                batch = batchAtLastSuccess;
                context.Timeline.Report(BatchTag, batch);
                context.Timeline.Note($"{lastSucceededTag} succeeded last while {BatchTag} was {Describe(batch)}");
            }

            if (string.Equals(batch.Status, "succeeded", StringComparison.Ordinal) && batchPdfPath is null)
            {
                (batchPdfPath, batchPdfSize) = await DownloadAsync(context, BatchTag, batch, BatchPdfName, cancellationToken).ConfigureAwait(false);
            }

            if (IsTerminal(batch.Status) && smalls.All(static job => job.IsTerminal))
            {
                break;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        batchElapsed ??= batchStopwatch.Elapsed;
        if (batchAtLastSuccess is null || lastSucceededTag is null)
        {
            throw new DemoException("The run ended without observing the last one-page report succeed; the timeline above is the evidence.");
        }

        if (!string.Equals(batchAtLastSuccess.Status, "running", StringComparison.Ordinal))
        {
            var pending = stillRunningAtBatchEnd is { Length: > 0 }
                ? $" Still running when the batch ended, as last observed: {string.Join(", ", stillRunningAtBatchEnd)}."
                : string.Empty;
            throw new DemoException(
                $"{BatchTag} ended before the last one-page report: when {lastSucceededTag} succeeded last, {BatchTag} was {Describe(batchAtLastSuccess)}.{pending} " +
                "The demo did not show the isolation; rerun with fewer --small-reports or a larger --invoices.");
        }

        if (batchPdfPath is null)
        {
            throw new DemoException("The batch ended succeeded but its PDF was not downloaded; the timeline above is the evidence.");
        }

        return new DemoOutcome(batch, smalls, batchAtLastSuccess, batchElapsed.Value, lastSucceededTag, batchPdfPath, batchPdfSize);
    }

    private static async Task<(string Path, long Size)> DownloadAsync(RunContext context, string tag, JobStatus job, string fileName, CancellationToken cancellationToken)
    {
        var output = job.Outputs.FirstOrDefault(static entry =>
            string.Equals(entry.Format, "pdf", StringComparison.Ordinal) && string.Equals(entry.Status, "succeeded", StringComparison.Ordinal))
            ?? throw new DemoException($"The {tag} job {job.ReportJobId} ended succeeded but published no succeeded pdf output.");
        var artifactId = output.ArtifactId
            ?? throw new DemoException($"The {tag} job {job.ReportJobId} succeeded but its pdf output names no artifact.");

        var path = Path.GetFullPath(Path.Combine(context.Options.OutputDirectory, fileName));
        Directory.CreateDirectory(context.Options.OutputDirectory);
        var existed = File.Exists(path);
        var size = await context.Client.DownloadArtifactAsync(job.ReportJobId, artifactId, path, cancellationToken).ConfigureAwait(false);
        context.Timeline.Note(string.Create(
            CultureInfo.InvariantCulture,
            $"{tag} PDF written to {path} ({size} bytes{(existed ? ", overwritten" : string.Empty)})"));
        return (path, size);
    }

    private static void PrintSummary(RunContext context, DemoOutcome outcome)
    {
        var batch = outcome.Batch;
        Console.WriteLine();
        Console.WriteLine("Files written");
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {outcome.BatchPdfPath} ({outcome.BatchPdfSize} bytes)"));
        foreach (var job in outcome.Smalls)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {job.PdfPath} ({job.PdfSize} bytes)"));
        }

        Console.WriteLine();
        Console.WriteLine("Summary");
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {BatchTag}  declared {batch.Priority.Declared ?? "?"}, effective {batch.Priority.Effective ?? "?"}  acceptance-to-success {Format(outcome.BatchElapsed)}  {outcome.BatchPdfPath} ({outcome.BatchPdfSize} bytes)"));
        foreach (var job in outcome.Smalls)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {job.Tag}  declared {job.Last.Priority.Declared ?? "?"}, effective {job.Last.Priority.Effective ?? "?"}  acceptance-to-success {Format(job.Elapsed ?? TimeSpan.Zero)}  {job.PdfPath} ({job.PdfSize} bytes)"));
        }

        var last = outcome.LastSucceededTag;
        Console.WriteLine($"  Every one-page report ended succeeded; the last to finish ({last}) completed while {BatchTag} was {Describe(outcome.BatchAtLastSuccess)}.");
        var take = outcome.Smalls
            .Select(job => (job.Tag, Duration: context.Timeline.StageDuration(job.Tag, "resolving")))
            .FirstOrDefault(static entry => entry.Duration is not null);
        Console.WriteLine(take.Duration is { } duration
            ? string.Create(CultureInfo.InvariantCulture, $"  {take.Tag} resolving stage observed at {Format(duration)}; a first run's first one-page job carries the invoice-qr take, and the other one-page jobs reuse the taken version (a second run is faster).")
            : "  No one-page job's resolving stage was long enough to observe at the 500 ms polling; a first run's first one-page job carries the invoice-qr take, and the other one-page jobs reuse the taken version (a second run is faster).");
        Console.WriteLine("  Verdict: PASS — every one-page normal report left while the low batch was still rendering.");
    }

    private static void WarnAging(RunContext context, JobStatus batch, ref bool warned)
    {
        if (warned || batch.Priority.Effective is not { } effective
            || string.Equals(effective, context.Options.BigPriority, StringComparison.Ordinal))
        {
            return;
        }

        warned = true;
        context.Timeline.Note(
            $"{BatchTag} effective priority became {effective}, not {context.Options.BigPriority}: the composition's aging wait elapsed and promoted the batch; " +
            "a clean demo starts with --Priority:Aging:Wait=00:30:00.");
    }

    private static void HintNoPages(RunContext context, JobStatus batch, ref TimeSpan? since, ref bool hinted)
    {
        var noPages = IsRenderingWithBlocks(batch) && (batch.Progress.PagesGenerated ?? 0) == 0;
        if (!noPages)
        {
            since = null;
            return;
        }

        since ??= context.Timeline.Now;
        if (hinted || context.Timeline.Now - since < NoPageHintAfter)
        {
            return;
        }

        hinted = true;
        context.Timeline.Note(
            $"{BatchTag} has rendered no page for two minutes while blocks are offered: the composition may have no low-class worker; " +
            "start it with --Composition:PriorityClassWorkers=true. The run continues until --timeout.");
    }

    private static DemoException JobFailure(RunContext context, string tag, JobStatus job)
    {
        var message = new StringBuilder();
        message.Append(string.Create(
            CultureInfo.InvariantCulture,
            $"{tag} job {job.ReportJobId} ended {job.Status}"));
        if (job.ErrorCode is { Length: > 0 } code)
        {
            message.Append($" ({code})");
        }

        message.Append(job.ErrorMessage is { Length: > 0 } detail ? $": {detail}" : ".");

        if (string.Equals(job.ErrorCode, "OUTPUT_LIMIT_EXCEEDED", StringComparison.Ordinal))
        {
            message.Append(
                " The example document capacity is 10,000 pages / 37,748,736 bytes and the local composition's merge worker runs with 512 MiB; " +
                "retry with a smaller --invoices (for example --invoices 3000).");
        }

        if (job.ErrorCode is "TEMPLATE_NOT_FOUND" or "TEMPLATE_INVALID" or "TEMPLATE_SOURCE_UNAVAILABLE" or "UNSUPPORTED_CAPABILITY")
        {
            var package = tag == BatchTag ? context.Batch : context.OnePage;
            message.Append(string.Create(
                CultureInfo.InvariantCulture,
                $" The job requested template {package.TemplateId} {package.Version}, owned by {package.Owner}; the sample published to {Path.Combine(context.Options.TemplateSource, "template-source")}."));
        }

        return new DemoException(message.ToString());
    }

    private static bool IsRenderingWithBlocks(JobStatus job) =>
        string.Equals(job.Status, "running", StringComparison.Ordinal)
        && string.Equals(job.Stage, "rendering-pdf", StringComparison.Ordinal)
        && (job.Progress.BlocksTotal ?? 0) > 0;

    private static bool IsTerminal(string status) => status is "succeeded" or "failed" or "cancelled";

    private static string Describe(JobStatus job) => string.Create(
        CultureInfo.InvariantCulture,
        $"{job.Status}/{job.Stage ?? "-"} blocks {Invariant(job.Progress.BlocksCompleted)}/{Invariant(job.Progress.BlocksTotal)}, pages {Invariant(job.Progress.PagesGenerated)}");

    private static string Invariant(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private static string Format(TimeSpan value) => value.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);

    /// <summary>One run's fixed context: its options, the client, the timeline and the two published packages.</summary>
    private sealed record RunContext(
        Options Options,
        ApiClient Client,
        Timeline Timeline,
        PublishedTemplate Batch,
        PublishedTemplate OnePage);

    /// <summary>One one-page job: its index, its tag, its identifier, its stopwatch and its last status.</summary>
    private sealed class SmallJob
    {
        public SmallJob(int index, string jobId, JobStatus accepted, Stopwatch stopwatch)
        {
            Index = index;
            Tag = string.Create(CultureInfo.InvariantCulture, $"SM{index}");
            JobId = jobId;
            Last = accepted;
            Stopwatch = stopwatch;
        }

        public int Index { get; }

        public string Tag { get; }

        public string JobId { get; }

        public JobStatus Last { get; set; }

        public Stopwatch Stopwatch { get; }

        public TimeSpan? Elapsed { get; set; }

        public string? PdfPath { get; set; }

        public long PdfSize { get; set; }

        public bool IsTerminal => Last.Status is "succeeded" or "failed" or "cancelled";

        public bool Succeeded => string.Equals(Last.Status, "succeeded", StringComparison.Ordinal);
    }

    /// <summary>What one run observed: the batch, the one-page jobs, the batch when the last one succeeded, the batch's time and the PDFs it wrote.</summary>
    private sealed record DemoOutcome(
        JobStatus Batch,
        SmallJob[] Smalls,
        JobStatus BatchAtLastSuccess,
        TimeSpan BatchElapsed,
        string LastSucceededTag,
        string BatchPdfPath,
        long BatchPdfSize);
}
