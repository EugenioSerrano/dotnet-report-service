using Microsoft.Extensions.Configuration;

namespace ReportService.AppHost;

/// <summary>
/// The page-code plugins the local composition hands to the workers that use page codes:
/// one host directory holding the plugins' publish outputs, mounted read-only into every
/// render worker and every merge worker at <see cref="ContainerPath"/>, and the assemblies
/// to load from it, given to each of those workers as the same
/// <c>PageCodes__Assemblies__N</c> values. The worker that takes a template and the worker
/// that assembles a document therefore always register the same generators.
/// <list type="bullet">
/// <item><c>PageCodes:Plugins:Directory</c> - the host directory;</item>
/// <item><c>PageCodes:Plugins:Assemblies</c> (indexed, or one <c>;</c>/<c>,</c>-separated value) -
/// assembly paths relative to that directory, with <c>/</c> or <c>\</c> separators.</item>
/// </list>
/// With neither setting the composition hands over nothing.
/// </summary>
/// <param name="MountSource">The directory as the container engine must be given it for the mount.</param>
/// <param name="AssemblyPaths">The assemblies as the workers see them, in the configured order.</param>
internal sealed record PageCodePlugins(string MountSource, IReadOnlyList<string> AssemblyPaths)
{
    /// <summary>The setting that names the host directory.</summary>
    public const string DirectorySetting = "PageCodes:Plugins:Directory";

    /// <summary>The setting that lists the assemblies, relative to the directory.</summary>
    public const string AssembliesSetting = "PageCodes:Plugins:Assemblies";

    /// <summary>Where the workers see the directory.</summary>
    public const string ContainerPath = "/opt/reportservice/page-codes";

    /// <summary>The environment the workers are given: one <c>PageCodes__Assemblies__N</c> per assembly.</summary>
    public IEnumerable<(string Name, string Value)> Environment =>
        AssemblyPaths.Select((path, index) => ($"PageCodes__Assemblies__{index}", path));

    /// <summary>
    /// Reads the settings, asking the container engine what it is only when there is a
    /// directory to mount: on a Windows host whose engine is not Docker Desktop the mount
    /// source is given in the engine's own form, as for the shared storage root.
    /// </summary>
    /// <param name="configuration">The composition's configuration.</param>
    /// <param name="cancellationToken">Stops the engine query.</param>
    /// <returns>The plugins, or <see langword="null"/> when none are configured.</returns>
    public static async Task<PageCodePlugins?> DescribeAsync(IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!IsConfigured(configuration))
        {
            return null;
        }

        var translate = OperatingSystem.IsWindows() && !await SharedStorageRoot.IsDockerDesktopAsync(cancellationToken);
        return Read(configuration, translate);
    }

    /// <summary>Reads and checks the settings.</summary>
    /// <param name="configuration">The composition's configuration.</param>
    /// <param name="translateForEngine">Whether the mount source is given in a WSL-hosted engine's form.</param>
    /// <returns>The plugins, or <see langword="null"/> when none are configured.</returns>
    /// <exception cref="InvalidOperationException">A setting cannot be used; the message names it.</exception>
    public static PageCodePlugins? Read(IConfiguration configuration, bool translateForEngine)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!IsConfigured(configuration))
        {
            return null;
        }

        var directory = configuration[DirectorySetting];
        var entries = Entries(configuration.GetSection(AssembliesSetting)).ToList();
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw Refusal(DirectorySetting, $"'{AssembliesSetting}' lists page-code assemblies but no directory is given");
        }

        if (entries.Count == 0)
        {
            throw Refusal(AssembliesSetting, $"'{DirectorySetting}' is given but no page-code assembly is listed");
        }

        var fullDirectory = Path.GetFullPath(directory);
        if (!Directory.Exists(fullDirectory))
        {
            throw Refusal(DirectorySetting, $"the directory '{directory}' does not exist");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        foreach (var entry in entries)
        {
            var trimmed = entry.Trim();
            if (trimmed.Length == 0)
            {
                throw Refusal(AssembliesSetting, "an entry is empty");
            }

            if (IsRooted(trimmed))
            {
                throw Refusal(AssembliesSetting, $"the entry '{trimmed}' is not relative to the directory");
            }

            var normalized = trimmed.Replace('\\', '/');
            if (normalized.Split('/').Contains("..", StringComparer.Ordinal))
            {
                throw Refusal(AssembliesSetting, $"the entry '{trimmed}' leaves the directory");
            }

            if (!seen.Add(normalized))
            {
                throw Refusal(AssembliesSetting, $"the entry '{trimmed}' is listed twice");
            }

            var hostFile = Path.Combine(fullDirectory, normalized.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(hostFile))
            {
                throw Refusal(AssembliesSetting, $"the entry '{trimmed}' does not exist under '{directory}'");
            }

            paths.Add(ContainerPath + "/" + normalized);
        }

        var mountSource = translateForEngine ? SharedStorageRoot.ToEnginePath(fullDirectory) : fullDirectory;
        return new PageCodePlugins(mountSource, paths);
    }

    private static bool IsConfigured(IConfiguration configuration)
    {
        var assemblies = configuration.GetSection(AssembliesSetting);
        return configuration[DirectorySetting] is not null
            || assemblies.Value is not null
            || assemblies.GetChildren().Any();
    }

    // Judged on the text itself, whatever the host: a leading separator, a drive
    // (rooted or drive-relative) and a UNC path all leave the directory.
    private static bool IsRooted(string entry) =>
        entry[0] is '/' or '\\'
        || (entry.Length >= 2 && char.IsAsciiLetter(entry[0]) && entry[1] == ':');

    private static IEnumerable<string> Entries(IConfigurationSection section)
    {
        if (section.Value is not null)
        {
            foreach (var item in section.Value.Split([';', ',']))
            {
                yield return item;
            }
        }

        foreach (var child in section.GetChildren())
        {
            yield return child.Value ?? string.Empty;
        }
    }

    private static InvalidOperationException Refusal(string setting, string problem) =>
        new($"The composition setting '{setting}' cannot be used: {problem}.");
}
