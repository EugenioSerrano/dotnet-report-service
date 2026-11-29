using System.Globalization;

namespace ReportService.Samples.PriorityDemo;

/// <summary>
/// The sample's options, parsed from the command line. A usage error throws
/// <see cref="UsageException"/>; the entry point answers it with exit code 2.
/// </summary>
/// <param name="ApiBase">The API endpoint, normalized so relative paths resolve below it.</param>
/// <param name="Consumer">The declared consumer every request carries.</param>
/// <param name="Invoices">How many invoice-batch records the batch carries.</param>
/// <param name="SmallReports">How many one-page jobs are submitted together.</param>
/// <param name="BatchTemplate">The template identifier of the batch.</param>
/// <param name="SmallTemplate">The template identifier of the one-page reports.</param>
/// <param name="TemplateVersion">The version published to the source and requested by both jobs.</param>
/// <param name="TemplateSource">The local template-source root the composition mounts.</param>
/// <param name="BatchTemplateDirectory">The batch package that is published.</param>
/// <param name="SmallTemplateDirectory">The one-page package that is published.</param>
/// <param name="DataDirectory">Where the generated data files are written and kept.</param>
/// <param name="OutputDirectory">Where the PDFs are written as each job succeeds.</param>
/// <param name="BigPriority">The class the batch is submitted at.</param>
/// <param name="SmallPriority">The class the one-page reports are submitted at.</param>
/// <param name="Timeout">The whole-run timeout.</param>
/// <param name="RepositoryRoot">The repository root the defaults were derived from, when one was found.</param>
internal sealed record Options(
    Uri ApiBase,
    string Consumer,
    int Invoices,
    int SmallReports,
    string BatchTemplate,
    string SmallTemplate,
    string TemplateVersion,
    string TemplateSource,
    string BatchTemplateDirectory,
    string SmallTemplateDirectory,
    string DataDirectory,
    string OutputDirectory,
    string BigPriority,
    string SmallPriority,
    TimeSpan Timeout,
    string? RepositoryRoot)
{
    /// <summary>The consumer the local composition's registry declares.</summary>
    public const string DefaultConsumer = "dev-consumer";

    /// <summary>The safe default the local merge worker's memory limit allows.</summary>
    public const int DefaultInvoices = 5000;

    /// <summary>The fewest records that still span more than one block of the data contract.</summary>
    public const int MinimumInvoices = 2001;

    /// <summary>The example document capacity of the local composition.</summary>
    public const int MaximumInvoices = 10000;

    /// <summary>How many one-page jobs the demo submits together by default.</summary>
    public const int DefaultSmallReports = 3;

    /// <summary>The fewest one-page jobs a run may submit.</summary>
    public const int MinimumSmallReports = 1;

    /// <summary>The most one-page jobs a run may submit.</summary>
    public const int MaximumSmallReports = 10;

    /// <summary>The version both sample packages carry.</summary>
    public const string DefaultTemplateVersion = "1.0.0";

    /// <summary>The batch package's template identifier.</summary>
    public const string DefaultBatchTemplate = "invoice-batch";

    /// <summary>The one-page package's template identifier.</summary>
    public const string DefaultSmallTemplate = "invoice-qr";

    /// <summary>How the local composition is started for the demo.</summary>
    public const string CompositionCommand =
        "dotnet run --project src/ReportService.AppHost -- --Composition:PriorityClassWorkers=true --Priority:Aging:Wait=00:30:00";

    /// <summary>The example's folder, relative to the repository root.</summary>
    public const string ExampleRelativePath = "samples/priority-demo";

    /// <summary>The usage block printed for <c>--help</c> and for a usage error.</summary>
    public const string Usage = """
        Priority demo: a large low-priority invoice batch and N normal-priority one-page
        reports submitted together, each with its own data, all rendered by a local
        composition with one render and one merge worker per priority class. The N + 1
        published PDFs land in the example's output directory.

        Usage:
          ReportService.Samples.PriorityDemo --api <URI> [options]

        Options:
          --api <URI>                  The endpoint the Aspire dashboard shows for the "api"
                                       resource; http:// or https:// (required).
          --consumer <ID>              The declared consumer; must match the templates' owner
                                       (default dev-consumer; every job uses it).
          --invoices <N>               Invoice-batch records, 2001 to 10000 (default 5000).
          --small-reports <M>          One-page jobs submitted together, 1 to 10 (default 3).
          --batch-template <ID>        The batch template identifier (default invoice-batch).
          --small-template <ID>        The one-page template identifier (default invoice-qr).
          --template-version <VERSION> The version published and requested (default 1.0.0).
          --template-source <DIR>      The local template-source root the composition mounts
                                       (default <repository>/.template-source).
          --batch-template-dir <DIR>   The batch package to publish
                                       (default <example>/templates/invoice-batch).
          --small-template-dir <DIR>   The one-page package to publish
                                       (default <example>/templates/invoice-qr).
          --data-dir <DIR>             Where the generated data files are written and kept
                                       (default <example>/data).
          --output <DIR>               Where the PDFs are written as each job succeeds
                                       (default <example>/output).
          --big-priority <CLASS>       The batch's priority: low, normal or high (default low).
          --small-priority <CLASS>     The one-page reports' priority: low, normal or high
                                       (default normal).
          --timeout <HH:MM:SS>         The whole-run timeout (default 00:30:00).
          --help, -h                   Print this usage block and exit.

        The example lives in samples/priority-demo/: its own template packages under
        templates/, the generated data it keeps under data/, and the N + 1 PDFs written to
        output/ as each job succeeds. A run from any directory writes them there; every
        option above can be overridden.

        Start the local composition with one render and one merge worker per class, and
        with an aging wait long enough that the batch stays on its declared class:

          dotnet run --project src/ReportService.AppHost -- --Composition:PriorityClassWorkers=true --Priority:Aging:Wait=00:30:00

        Exit codes: 0 the demo passed, 1 a service or demo failure, 2 invalid arguments.
        """;

    /// <summary>
    /// Parses the command line. The repository root is discovered by walking up from
    /// the application's base directory (the sample's own checkout) and then from the
    /// current directory.
    /// </summary>
    /// <param name="args">The process arguments.</param>
    /// <exception cref="UsageException">The arguments are not a valid run.</exception>
    public static Options Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"Unexpected argument '{argument}'.");
            }

            if (!KnownOptions.Contains(argument))
            {
                throw new UsageException($"Unknown option '{argument}'.");
            }

            if (index + 1 >= args.Length)
            {
                throw new UsageException($"Option '{argument}' needs a value.");
            }

            if (!values.TryAdd(argument, args[++index]))
            {
                throw new UsageException($"Option '{argument}' is given more than once.");
            }
        }

        var root = FindRepositoryRoot();
        var exampleRoot = root is not null ? Path.Combine(root, "samples", "priority-demo") : null;
        var api = ParseApi(Get(values, "--api") ?? throw new UsageException(
            "The API endpoint is required: --api <URI> (the endpoint the Aspire dashboard shows for the 'api' resource)."));
        var consumer = Get(values, "--consumer") ?? DefaultConsumer;
        if (consumer.Length == 0)
        {
            throw new UsageException("--consumer must not be empty.");
        }

        var invoices = ParseInvoices(Get(values, "--invoices"));
        var smallReports = ParseSmallReports(Get(values, "--small-reports"));
        var batchTemplate = NonEmpty(values, "--batch-template", DefaultBatchTemplate);
        var smallTemplate = NonEmpty(values, "--small-template", DefaultSmallTemplate);
        var templateVersion = NonEmpty(values, "--template-version", DefaultTemplateVersion);
        var templateSource = ParsePath(Get(values, "--template-source")
            ?? (root is not null ? Path.Combine(root, ".template-source") : null)
            ?? throw new UsageException(RequiredDefaultsMessage));
        var batchTemplateDirectory = ParsePath(Get(values, "--batch-template-dir")
            ?? (exampleRoot is not null ? Path.Combine(exampleRoot, "templates", "invoice-batch") : null)
            ?? throw new UsageException(RequiredDefaultsMessage));
        var smallTemplateDirectory = ParsePath(Get(values, "--small-template-dir")
            ?? (exampleRoot is not null ? Path.Combine(exampleRoot, "templates", "invoice-qr") : null)
            ?? throw new UsageException(RequiredDefaultsMessage));
        var dataDirectory = ParsePath(Get(values, "--data-dir")
            ?? (exampleRoot is not null ? Path.Combine(exampleRoot, "data") : null)
            ?? throw new UsageException(RequiredDefaultsMessage));
        var outputDirectory = ParsePath(Get(values, "--output")
            ?? (exampleRoot is not null ? Path.Combine(exampleRoot, "output") : null)
            ?? throw new UsageException(RequiredDefaultsMessage));
        var bigPriority = ParsePriority(values, "--big-priority", "low");
        var smallPriority = ParsePriority(values, "--small-priority", "normal");
        var timeout = ParseTimeout(Get(values, "--timeout"));

        return new Options(
            api,
            consumer,
            invoices,
            smallReports,
            batchTemplate,
            smallTemplate,
            templateVersion,
            templateSource,
            batchTemplateDirectory,
            smallTemplateDirectory,
            dataDirectory,
            outputDirectory,
            bigPriority,
            smallPriority,
            timeout,
            root);
    }

    /// <summary>The composition command with the project path this run can resolve.</summary>
    public string CompositionCommandForRun => RepositoryRoot is null
        ? CompositionCommand
        : $"dotnet run --project \"{Path.Combine(RepositoryRoot, "src", "ReportService.AppHost")}\" -- --Composition:PriorityClassWorkers=true --Priority:Aging:Wait=00:30:00";

    /// <summary>
    /// Returns the nearest ancestor of the application directory (the sample's own
    /// checkout), then of the current directory, that holds the solution file.
    /// </summary>
    public static string? FindRepositoryRoot()
    {
        const string SolutionFileName = "dotnet-report-service.slnx";
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
                {
                    return directory.FullName;
                }
            }
        }

        return null;
    }

    private const string RequiredDefaultsMessage =
        "No folder containing dotnet-report-service.slnx was found above the application directory or the current directory, so the example's defaults cannot be derived; pass --template-source, --batch-template-dir, --small-template-dir, --data-dir and --output.";

    private static readonly HashSet<string> KnownOptions = new(StringComparer.Ordinal)
    {
        "--api",
        "--consumer",
        "--invoices",
        "--small-reports",
        "--batch-template",
        "--small-template",
        "--template-version",
        "--template-source",
        "--batch-template-dir",
        "--small-template-dir",
        "--data-dir",
        "--output",
        "--big-priority",
        "--small-priority",
        "--timeout",
    };

    private static string? Get(IReadOnlyDictionary<string, string> values, string name) =>
        values.TryGetValue(name, out var value) ? value : null;

    private static string NonEmpty(IReadOnlyDictionary<string, string> values, string name, string fallback)
    {
        var value = Get(values, name) ?? fallback;
        return value.Length > 0 ? value : throw new UsageException($"{name} must not be empty.");
    }

    private static string ParsePath(string value) => Path.GetFullPath(value);

    private static Uri ParseApi(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new UsageException($"--api must be an absolute http:// or https:// URI, not '{value}'.");
        }

        var normalized = value.EndsWith('/') ? value : value + "/";
        return new Uri(normalized, UriKind.Absolute);
    }

    private static int ParseInvoices(string? value)
    {
        if (value is null)
        {
            return DefaultInvoices;
        }

        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var invoices))
        {
            throw new UsageException($"--invoices must be a whole number between {MinimumInvoices} and {MaximumInvoices}, not '{value}'.");
        }

        if (invoices > MaximumInvoices)
        {
            throw new UsageException(
                $"--invoices {value} is refused: this deployment's example document capacity is {MaximumInvoices:N0} pages " +
                "(DocumentCapacity.Example) and the local composition's merge worker runs with a 512 MiB limit, which the measured " +
                $"{MaximumInvoices:N0}-page synthetic assembly already fills with 389 MiB. Use --invoices {DefaultInvoices} (the default) " +
                $"or at most {MaximumInvoices}.");
        }

        if (invoices < MinimumInvoices)
        {
            throw new UsageException(
                $"--invoices {value} is refused: the demo needs at least {MinimumInvoices} records, because the data contract's block " +
                $"holds at most 2,000 records and the batch must span more than one block to still be rendering when the one-page " +
                "report is submitted.");
        }

        return invoices;
    }

    private static int ParseSmallReports(string? value)
    {
        if (value is null)
        {
            return DefaultSmallReports;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var smallReports)
            && smallReports is >= MinimumSmallReports and <= MaximumSmallReports
            ? smallReports
            : throw new UsageException(
                $"--small-reports must be a whole number between {MinimumSmallReports} and {MaximumSmallReports}, not '{value}'.");
    }

    private static string ParsePriority(IReadOnlyDictionary<string, string> values, string name, string fallback)
    {
        var value = Get(values, name) ?? fallback;
        return value is "low" or "normal" or "high"
            ? value
            : throw new UsageException($"{name} must be low, normal or high, not '{value}'.");
    }

    private static TimeSpan ParseTimeout(string? value)
    {
        if (value is null)
        {
            return TimeSpan.FromMinutes(30);
        }

        return TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var timeout) && timeout > TimeSpan.Zero
            ? timeout
            : throw new UsageException($"--timeout must be a positive HH:MM:SS duration, not '{value}'.");
    }
}

