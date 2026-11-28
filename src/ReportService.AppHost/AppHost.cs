using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReportService.AppHost;
using ReportService.Migrations;

// The end-to-end level prepares the render worker image once for the whole run,
// before any composition starts: this switch is that one preparation. The
// composition itself is not started and no resource of it is created.
var prepareOnly = args.Contains(RenderWorkerImage.PrepareOnlyArgument, StringComparer.Ordinal);
var builder = DistributedApplication.CreateBuilder(
    args.Where(argument => !string.Equals(
        argument, RenderWorkerImage.PrepareOnlyArgument, StringComparison.Ordinal)).ToArray());

if (prepareOnly)
{
    // The process exits after the preparation; the factory is not disposed.
    var logging = LoggerFactory.Create(options => options.AddSimpleConsole(console => console.SingleLine = true));
    using var services = new ServiceCollection().AddSingleton<ILoggerFactory>(logging).BuildServiceProvider();
    var renderImage = await RenderWorkerImage.DescribeAsync(builder.AppHostDirectory);
    await RenderWorkerImage.PrepareAsync(renderImage, services, CancellationToken.None);
    var mergeImage = await MergeWorkerImage.DescribeAsync(builder.AppHostDirectory);
    await MergeWorkerImage.PrepareAsync(mergeImage, services, CancellationToken.None);
    return;
}

// The dependency images are pinned in one file, shared with the integration tests.
var pins = CompositionPins.Read(builder.AppHostDirectory);

// The application role's password: generated per composition start, held as a
// secret parameter and never stored.
var metadataPassword = builder.AddParameter(
    "metadata-db-password",
    Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),
    publishValueAsDefault: false,
    secret: true);

// Metadata database (PostgreSQL 18). Ephemeral: no data volume. The server keeps
// its own bootstrap superuser, which only it and this composition's own health
// checks use; the init script creates the application role and the database it
// owns before anything connects for work.
var postgres = builder.AddPostgres("postgres")
    .WithImage(pins.Database.Image, pins.Database.Tag)
    .WithInitFiles(Path.Combine(builder.AppHostDirectory, "postgres-init"))
    .WithEnvironment("REPORTSERVICE_DB_PASSWORD", metadataPassword);
var metadataDb = postgres.AddDatabase("reportservice"); // the init script already created it; the server ignores the duplicate

// What every product process receives: the application role only, never the
// server's bootstrap superuser.
var metadataConnection = ReferenceExpression.Create(
    $"Host={postgres.Resource.Host};Port={postgres.Resource.Port};Username=reportservice;Password={metadataPassword.Resource};Database=reportservice");

// The one-shot migrator: applies the embedded scripts and exits. The processes
// that use the database start only after it succeeded.
var migrations = builder.AddProject<Projects.ReportService_Migrations>("migrations")
    .WithEnvironment("ConnectionStrings__reportservice", metadataConnection)
    .WaitFor(metadataDb);
// Distributed cache (Valkey 9.1, Redis protocol).
var cache = builder.AddValkey("cache")
    .WithImage(pins.Cache.Image, pins.Cache.Tag);

// Temporal development server (official CLI image).
var temporal = builder.AddContainer("temporal", pins.WorkflowEngine.Image, pins.WorkflowEngine.Tag)
    .WithArgs("server", "start-dev", "--ip", "0.0.0.0")
    .WithEndpoint(targetPort: 7233, name: "grpc")
    .WithHttpEndpoint(targetPort: 8233, name: "ui")
    .WithHttpHealthCheck("/", endpointName: "ui");
var temporalGrpc = temporal.GetEndpoint("grpc");

// Render worker: the Linux image built by the .NET SDK on the PDF base image.
// Before any resource starts, the image is prepared (see RenderWorkerImage).
var renderWorkerImage = await RenderWorkerImage.DescribeAsync(builder.AppHostDirectory);
var mergeWorkerImage = await MergeWorkerImage.DescribeAsync(builder.AppHostDirectory);
var imagePrepared = string.Equals(
    Environment.GetEnvironmentVariable(RenderWorkerImage.PreparedVariable),
    "true",
    StringComparison.OrdinalIgnoreCase);
var mergeImagePrepared = string.Equals(
    Environment.GetEnvironmentVariable(MergeWorkerImage.PreparedVariable),
    "true",
    StringComparison.OrdinalIgnoreCase);
if (builder.ExecutionContext.IsRunMode)
{
    builder.OnBeforeStart((@event, cancellationToken) => imagePrepared
        ? RenderWorkerImage.UsePreparedAsync(renderWorkerImage, @event.Services, cancellationToken)
        : RenderWorkerImage.PrepareAsync(renderWorkerImage, @event.Services, cancellationToken));
    builder.OnBeforeStart((@event, cancellationToken) => mergeImagePrepared
        ? MergeWorkerImage.UsePreparedAsync(mergeWorkerImage, @event.Services, cancellationToken)
        : MergeWorkerImage.PrepareAsync(mergeWorkerImage, @event.Services, cancellationToken));
}

// The engine address as each consumer reaches it: a container resolves it on the
// composition's container network (temporal:7233), a host process on the host.
var temporalAddress = ReferenceExpression.Create($"{temporalGrpc.Property(EndpointProperty.HostAndPort)}");

// Object storage: one directory shared by the three processes (see SharedStorageRoot).
// The host processes use the host path; the PDF worker sees the same directory mounted
// at /data/storage. The development diagnostics that prove the sharing are switched on here.
var storage = await SharedStorageRoot.DescribeAsync(renderWorkerImage.RepositoryRoot);

// The template source's own directory (see TemplateSourceRoot): the class a publisher owns,
// which the host processes do not read and the PDF worker sees mounted read-only.
var templateSource = await TemplateSourceRoot.DescribeAsync(renderWorkerImage.RepositoryRoot);
if (builder.ExecutionContext.IsRunMode)
{
    Directory.CreateDirectory(storage.HostPath);
    Directory.CreateDirectory(templateSource.HostPath);
}

// Where the PDF worker sends its telemetry: the dashboard this composition starts
// secures its OTLP receiver on the address the launch profile names, and a container
// reaches the host — not its loopback — through the host-reachable name below. A
// deployment that knows its own OTLP address sets Telemetry:OtlpEndpoint instead and
// the variable below takes that value. Without either, the worker exports nowhere.
var renderWorkerOtlpEndpoint = builder.Configuration["Telemetry:OtlpEndpoint"]
    ?? TelemetryAddress.ContainerReachable(builder.Configuration["ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL"]);

// PDF worker: connects to the engine on the PDF rendering queue; ready once Chromium
// launched and the engine answers. It uses no metadata record yet, so it has no
// database setting and no database check.
IResourceBuilder<ContainerResource> AddRenderWorker(string name) => builder.AddContainer(name, renderWorkerImage.Repository, renderWorkerImage.Tag)
    .WithImagePullPolicy(ImagePullPolicy.Never)
    // The watchdog's remedy: a worker it stopped is replaced by the runtime. The policy is
    // expressed here as a container runtime argument (still supported on Aspire 17.0.0); a
    // deployment that runs the image elsewhere declares the same policy itself.
    .WithContainerRuntimeArgs("--restart=always")
    .WithEnvironment("Temporal__Address", temporalAddress)
    .WithEnvironment("Temporal__Namespace", "default")
    .WithBindMount(storage.MountSource, SharedStorageRoot.ContainerPath, isReadOnly: false)
    .WithBindMount(templateSource.MountSource, TemplateSourceRoot.ContainerPath, isReadOnly: true)
    .WithEnvironment("Storage__Provider", SharedStorageRoot.Provider)
    .WithEnvironment("Storage__Filesystem__Root", SharedStorageRoot.ContainerPath)
    .WithEnvironment("Storage__Filesystem__CreateIfMissing", "false")
    .WithEnvironment("TemplateSource__Store__Filesystem__Root", TemplateSourceRoot.ContainerPath)
    .WithEnvironment("TemplateSource__Store__Filesystem__CreateIfMissing", "false")
    .WithEnvironment("Storage__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__ExportIntervalMilliseconds", "2000")
    .WithEnvironment("ConnectionStrings__reportservice", metadataConnection)
    .WithEnvironment("Database__ExpectedSchemaVersion", MigrationCatalog.ExpectedVersion)
    .WithHttpEndpoint(targetPort: 8080, name: "http")
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WaitFor(temporal)
    .WaitForCompletion(migrations);

// The render worker of the normal class - the composition's one render worker by default. A
// run that exercises priority classes asks for one more per class (below): capacity per class is
// dedicated, so every class needs a process serving it.
var renderWorker = AddRenderWorker("render-worker");
var renderWorkers = new List<IResourceBuilder<ContainerResource>> { renderWorker };

// The template source the worker reads is its own root of the composition, mounted into the
// worker read-only; the one other setting it takes from here is the bound of a by-name
// resolution, which the composition documents and gives the process the same value of.
var templateSourceResolveDeadline = builder.Configuration["TemplateSource:ResolveDeadline"] ?? "00:04:00";

// Merge worker: the Linux image on the platform's ASP.NET Core runtime image, no browser
// and no PDF base. It assembles one output at a time on its own queue, mounts the object
// store read-write (it writes the assembled PDF and reads the parts and the taken package),
// and runs under the architecture's 512 MiB memory limit. The interruption seam is given
// only when the run asks for it (the restart case), never in a normal run.
IResourceBuilder<ContainerResource> AddMergeWorker(string name) => builder.AddContainer(name, mergeWorkerImage.Repository, mergeWorkerImage.Tag)
    .WithImagePullPolicy(ImagePullPolicy.Never)
    .WithContainerRuntimeArgs("--restart=always")
    .WithContainerRuntimeArgs("--memory=512m")
    .WithEnvironment("Temporal__Address", temporalAddress)
    .WithEnvironment("Temporal__Namespace", "default")
    .WithBindMount(storage.MountSource, SharedStorageRoot.ContainerPath, isReadOnly: false)
    .WithEnvironment("Storage__Provider", SharedStorageRoot.Provider)
    .WithEnvironment("Storage__Filesystem__Root", SharedStorageRoot.ContainerPath)
    .WithEnvironment("Storage__Filesystem__CreateIfMissing", "false")
    .WithEnvironment("Storage__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__ExportIntervalMilliseconds", "2000")
    .WithEnvironment("ConnectionStrings__reportservice", metadataConnection)
    .WithEnvironment("Database__ExpectedSchemaVersion", MigrationCatalog.ExpectedVersion)
    .WithHttpEndpoint(targetPort: 8080, name: "http")
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WaitFor(temporal)
    .WaitForCompletion(migrations);
var mergeWorker = AddMergeWorker("merge-worker");
var mergeWorkers = new List<IResourceBuilder<ContainerResource>> { mergeWorker };

// The high and low classes' render and merge workers, only when the run asks for them: every
// other run keeps the composition's one render and one merge worker, which serve the normal
// class - the queue every job without a priority uses.
if (bool.TryParse(builder.Configuration["Composition:PriorityClassWorkers"], out var priorityClassWorkers) && priorityClassWorkers)
{
    foreach (var servedClass in new[] { "high", "low" })
    {
        renderWorkers.Add(AddRenderWorker("render-worker-" + servedClass).WithEnvironment("Priority__ServedClass", servedClass));
        mergeWorkers.Add(AddMergeWorker("merge-worker-" + servedClass).WithEnvironment("Priority__ServedClass", servedClass));
    }
}

foreach (var worker in renderWorkers)
{
    worker.WithEnvironment("TemplateSource__ResolveDeadline", templateSourceResolveDeadline);
}

if (renderWorkerOtlpEndpoint is { Length: > 0 })
{
    foreach (var worker in renderWorkers.Concat(mergeWorkers))
    {
        worker.WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", renderWorkerOtlpEndpoint);
    }
}

if (Environment.GetEnvironmentVariable("REPORTSERVICE_ASSEMBLY_INTERRUPT_AFTER_BATCH") is { Length: > 0 } interruptAfterBatch)
{
    mergeWorker.WithEnvironment("REPORTSERVICE_ASSEMBLY_INTERRUPT_AFTER_BATCH", interruptAfterBatch);
}

// The page-code generators are one setting for the two workers that use them: the render
// worker takes a template that declares a code and the merge worker draws it, so a
// generator registered in one and not the other would be a defect of the composition. The
// composition registers none by default; it enables the product's library-free reference
// generator only when its own configuration asks for it (the end-to-end page-code case).
if (bool.TryParse(builder.Configuration["PageCodes:ReferenceGrid:Enabled"], out var referenceGrid) && referenceGrid)
{
    foreach (var worker in renderWorkers.Concat(mergeWorkers))
    {
        worker.WithEnvironment("PageCodes__ReferenceGrid__Enabled", "true");
    }
}

// A deployment's own generators reach both workers the same way: the composition mounts
// the plugin directory it is given read-only into every render and merge worker and gives
// each of them the same assembly paths (see PageCodePlugins). Nothing is mounted by default.
if (await PageCodePlugins.DescribeAsync(builder.Configuration) is { } pageCodePlugins)
{
    foreach (var worker in renderWorkers.Concat(mergeWorkers))
    {
        worker.WithBindMount(pageCodePlugins.MountSource, PageCodePlugins.ContainerPath, isReadOnly: true);
        foreach (var (name, value) in pageCodePlugins.Environment)
        {
            worker.WithEnvironment(name, value);
        }
    }
}

// Orchestration worker: a host process on the orchestration and data queues; ready once
// the engine answers and the metadata database is at the version the code expects.
// One stored-size limit is given to both the API and this worker: a body accepted by
// one and refused by the other would be a defect of the composition, not of a process.
var maxStoredBytes = builder.Configuration["Uploads:MaxStoredBytes"] ?? "4294967296";

// The verification deadline of a confirmed upload is one value for the whole composition:
// the API records it at the confirmation, and the worker gives the verification the same
// span as its schedule-to-close, so the engine stops retrying when the upload's own
// deadline passes.
var verificationDeadline = builder.Configuration["Uploads:VerificationDeadline"] ?? "06:00:00";

// How long a published file stays downloadable. The development value is the example the
// retention question records; a run of the whole composition may state its own, which is what
// lets a case watch a file expire without waiting a week.
var outputRetention = builder.Configuration["Retention:Outputs"] ?? "7.00:00:00";
var orchestrationWorker = builder.AddProject<Projects.ReportService_Workers_Orchestration>("orchestration-worker")
    .WithEnvironment("Temporal__Address", temporalAddress)
    .WithEnvironment("Temporal__Namespace", "default")
    .WithEnvironment("Uploads__MaxStoredBytes", maxStoredBytes)
    .WithEnvironment("Uploads__VerificationDeadline", verificationDeadline)
    .WithEnvironment("Retention__Outputs", outputRetention)
    .WithEnvironment("Storage__Provider", SharedStorageRoot.Provider)
    .WithEnvironment("Storage__Filesystem__Root", storage.HostPath)
    .WithEnvironment("Storage__Filesystem__CreateIfMissing", "true")
    .WithEnvironment("Storage__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__ExportIntervalMilliseconds", "2000")
    .WithEnvironment("ConnectionStrings__reportservice", metadataConnection)
    .WithEnvironment("Database__ExpectedSchemaVersion", MigrationCatalog.ExpectedVersion)
    .WithHttpHealthCheck("/health")
    .WaitFor(temporal)
    .WaitForCompletion(migrations);

// API: holds no workflow-engine client and does not wait for the engine or the workers,
// so it starts and is ready while the engine is down. It waits for its own dependencies,
// among them the migrator's successful exit. It is given the orchestration worker's
// address so its development-only propagation check can call it.
var api = builder.AddProject<Projects.ReportService_Api>("api")
    .WithEnvironment("ConnectionStrings__reportservice", metadataConnection)
    .WithEnvironment("Database__ExpectedSchemaVersion", MigrationCatalog.ExpectedVersion)
    .WithEnvironment("Uploads__MaxStoredBytes", maxStoredBytes)
    .WithEnvironment("Uploads__VerificationDeadline", verificationDeadline)
    .WithReference(cache)
    .WithEnvironment("Storage__Provider", SharedStorageRoot.Provider)
    .WithEnvironment("Storage__Filesystem__Root", storage.HostPath)
    .WithEnvironment("Storage__Filesystem__CreateIfMissing", "true")
    .WithEnvironment("Storage__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__Enabled", "true")
    .WithEnvironment("Telemetry__Diagnostics__ExportIntervalMilliseconds", "2000")
    .WaitFor(cache)
    .WaitForCompletion(migrations)
    .WithHttpHealthCheck("/health")
    .WithReference(orchestrationWorker);

// The single-document capacity is one profile for every process that judges a document's
// size: the render worker's part commits, the merge worker's re-check, and the two processes
// that build the same job store. A value given to one and not the others would be a defect of
// the composition. The composition configures none by default - every process then runs the
// example profile - and forwards a capacity only when its own configuration states one (a run
// that sizes a document against a capacity of its own).
foreach (var setting in new[] { "MaximumPages", "MaximumPartBytes", "ProfileName" })
{
    if (builder.Configuration["DocumentCapacity:" + setting] is { Length: > 0 } capacityValue)
    {
        foreach (var worker in renderWorkers.Concat(mergeWorkers))
        {
            worker.WithEnvironment("DocumentCapacity__" + setting, capacityValue);
        }

        orchestrationWorker.WithEnvironment("DocumentCapacity__" + setting, capacityValue);
        api.WithEnvironment("DocumentCapacity__" + setting, capacityValue);
    }
}

// The aging wait and the pending-work sample interval, when the run states its own (the aging
// cases set a short wait); otherwise the orchestration worker's defaults apply.
if (builder.Configuration["Priority:Aging:Wait"] is { Length: > 0 } agingWait)
{
    orchestrationWorker.WithEnvironment("Priority__Aging__Wait", agingWait);
}

if (builder.Configuration["Telemetry:PendingWork:SampleInterval"] is { Length: > 0 } pendingWorkInterval)
{
    orchestrationWorker.WithEnvironment("Telemetry__PendingWork__SampleInterval", pendingWorkInterval);
}

// A consumer registry file other than the API's own (for example, one a test writes).
if (builder.Configuration["Consumers:File"] is { Length: > 0 } registryFile)
{
    api.WithEnvironment("Consumers__File", registryFile);
}

// A session lifetime other than the API's own (for example, one a test sets), so a
// short-lived session can be observed on the running service.
if (builder.Configuration["Uploads:SessionLifetime"] is { Length: > 0 } apiSessionLifetime)
{
    api.WithEnvironment("Uploads__SessionLifetime", apiSessionLifetime);
}

builder.Build().Run();
