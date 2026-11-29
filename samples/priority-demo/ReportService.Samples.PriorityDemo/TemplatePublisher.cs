using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ReportService.Samples.PriorityDemo;

/// <summary>One file of a package, as a publication record declares it.</summary>
/// <param name="Path">The package-relative path, with <c>/</c> separators.</param>
/// <param name="Size">The file's size in bytes.</param>
/// <param name="Sha256">The file's SHA-256, lower-case hexadecimal.</param>
internal sealed record PackageFile(string Path, long Size, string Sha256);

/// <summary>A package the source now holds, or already held with the same bytes.</summary>
/// <param name="TemplateId">The template identifier the package declares.</param>
/// <param name="Version">The version the package declares.</param>
/// <param name="Owner">The consumer the package declares as its owner.</param>
/// <param name="FileCount">How many files the package holds.</param>
/// <param name="TotalSize">The files' size in bytes.</param>
/// <param name="Published">True when this run copied the package, false when it already existed.</param>
internal sealed record PublishedTemplate(string TemplateId, string Version, string Owner, int FileCount, long TotalSize, bool Published);

/// <summary>
/// Publishes a template package into the local template source the composition
/// mounts: <c>&lt;root&gt;/template-source/&lt;id&gt;/files/&lt;version&gt;/...</c> and
/// <c>&lt;root&gt;/template-source/&lt;id&gt;/published/&lt;version&gt;/&lt;descriptor-sha256&gt;.json</c>.
/// A file's package-relative path stays logical in the publication record, while
/// each of its segments is stored under the source's key encoding: a segment that
/// reads as one stays as it is, every other becomes <c>h-</c> and the first 32
/// hexadecimal characters of its SHA-256. The publication is idempotent; a version
/// that is already published with other bytes is refused, because the source never
/// republishes a version.
/// </summary>
internal sealed partial class TemplatePublisher(string sourceRoot, string consumer)
{
    private const string ClassDirectoryName = "template-source";
    private const string DescriptorVersion = "1.0";
    private const string HashedPrefix = "h-";
    private const int HashedHexLength = 32;

    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    };

    /// <summary>The root of the source class the packages are written below.</summary>
    public string TemplateSourceClassRoot => Path.Combine(sourceRoot, ClassDirectoryName);

    /// <summary>Publishes one package, or answers that its version already exists with the same bytes.</summary>
    /// <param name="packageDirectory">The directory that holds the package's files.</param>
    /// <param name="expectedTemplateId">The template identifier the run expects.</param>
    /// <param name="expectedVersion">The version the run publishes and requests.</param>
    /// <exception cref="DemoException">The package, its owner or its publication contradicts the run.</exception>
    public PublishedTemplate Publish(string packageDirectory, string expectedTemplateId, string expectedVersion)
    {
        if (!Directory.Exists(packageDirectory))
        {
            throw new DemoException($"The template package directory {packageDirectory} does not exist; pass --batch-template-dir or --small-template-dir.");
        }

        var manifest = ReadManifest(packageDirectory);
        var templateId = manifest.GetValueOrDefault("id")
            ?? throw new DemoException($"The package at {packageDirectory} declares no template id in template.yaml.");
        var version = manifest.GetValueOrDefault("version")
            ?? throw new DemoException($"The package at {packageDirectory} declares no version in template.yaml.");
        var owner = manifest.GetValueOrDefault("owner")
            ?? throw new DemoException($"The package at {packageDirectory} declares no owner in template.yaml.");

        if (!string.Equals(templateId, expectedTemplateId, StringComparison.Ordinal))
        {
            throw new DemoException($"The package at {packageDirectory} declares template '{templateId}', but the run expects '{expectedTemplateId}'.");
        }

        if (!string.Equals(version, expectedVersion, StringComparison.Ordinal))
        {
            throw new DemoException($"The package at {packageDirectory} declares version {version}, but the run publishes and requests {expectedVersion}; pass --template-version {version} or another package.");
        }

        if (!string.Equals(owner, consumer, StringComparison.Ordinal))
        {
            throw new DemoException(
                $"template {templateId} {version} is owned by '{owner}', but --consumer is '{consumer}'. " +
                $"A version taken by another consumer is refused as if it did not exist; publish a package owned by {consumer} or declare the owner's consumer.");
        }

        var files = EnumerateFiles(packageDirectory);
        if (files.Count == 0)
        {
            throw new DemoException($"The package at {packageDirectory} holds no files to publish.");
        }

        var totalSize = files.Sum(static file => file.Size);
        var descriptor = DescriptorBytes(templateId, version, files, totalSize);
        var descriptorSha256 = Convert.ToHexStringLower(SHA256.HashData(descriptor));
        var templateDirectory = Path.Combine(TemplateSourceClassRoot, templateId);
        var publishedDirectory = Path.Combine(templateDirectory, "published", version);

        if (Directory.Exists(publishedDirectory))
        {
            var existingRecords = Directory.GetFiles(publishedDirectory, "*.json");
            if (existingRecords.Length > 0)
            {
                var sameBytes = existingRecords.Length == 1
                    && string.Equals(Path.GetFileNameWithoutExtension(existingRecords[0]), descriptorSha256, StringComparison.Ordinal);
                if (sameBytes)
                {
                    return new PublishedTemplate(templateId, version, owner, files.Count, totalSize, Published: false);
                }

                throw new DemoException(
                    $"template {templateId} {version} is already published under {publishedDirectory} with different bytes ({DescribeDifference(existingRecords[0], files, totalSize)}). " +
                    "The template source never republishes a version with different bytes; publish this package under a new --template-version.");
            }
        }

        var filesDirectory = Path.Combine(templateDirectory, "files", version);
        foreach (var file in files)
        {
            var source = Path.Combine(packageDirectory, file.Path.Replace('/', Path.DirectorySeparatorChar));
            var destination = Path.Combine(filesDirectory, EncodedKeyPath(file.Path));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, overwrite: true);
        }

        Directory.CreateDirectory(publishedDirectory);
        File.WriteAllBytes(Path.Combine(publishedDirectory, descriptorSha256 + ".json"), descriptor);
        return new PublishedTemplate(templateId, version, owner, files.Count, totalSize, Published: true);
    }

    /// <summary>Reads the members of the package manifest this sample needs.</summary>
    private static Dictionary<string, string> ReadManifest(string packageDirectory)
    {
        var path = Path.Combine(packageDirectory, "template.yaml");
        if (!File.Exists(path))
        {
            throw new DemoException($"The package at {packageDirectory} has no template.yaml.");
        }

        var members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0 || char.IsWhiteSpace(line[0]) || line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOf(':', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            var name = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length >= 2
                && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value[1..^1];
            }

            members[name] = value;
        }

        return members;
    }

    /// <summary>Enumerates the package's files, recursively, without build folders, sorted by path.</summary>
    private static List<PackageFile> EnumerateFiles(string packageDirectory)
    {
        var files = new List<PackageFile>();
        foreach (var path in Directory.EnumerateFiles(packageDirectory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(packageDirectory, path).Replace('\\', '/');
            var segments = relative.Split('/');
            if (segments.Any(static segment => segment is "bin" or "obj"))
            {
                continue;
            }

            using var stream = File.OpenRead(path);
            files.Add(new PackageFile(relative, stream.Length, Convert.ToHexStringLower(SHA256.HashData(stream))));
        }

        files.Sort(static (left, right) => string.CompareOrdinal(left.Path, right.Path));
        return files;
    }

    /// <summary>The on-disk key path of a logical package path: every segment encoded.</summary>
    /// <param name="logicalPath">The package-relative path, with <c>/</c> separators.</param>
    private static string EncodedKeyPath(string logicalPath) =>
        string.Join(Path.DirectorySeparatorChar, logicalPath.Split('/').Select(EncodeSegment));

    /// <summary>
    /// The source's key segment of one logical segment: a segment that reads as one
    /// (the source's pattern, and a first dot-segment that is not a Windows device
    /// name) stays as it is; every other becomes <c>h-</c> and the first 32
    /// hexadecimal characters of its SHA-256.
    /// </summary>
    /// <param name="segment">One segment of a logical package path.</param>
    private static string EncodeSegment(string segment)
    {
        var firstDotSegment = segment.Split('.')[0];
        return RawSegment().IsMatch(segment) && !DeviceNames.Contains(firstDotSegment)
            ? segment
            : HashedPrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(segment)))[..HashedHexLength];
    }

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9._-]{0,30}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex RawSegment();

    /// <summary>Builds the publication record's compact UTF-8 bytes, its files sorted by path.</summary>
    private static byte[] DescriptorBytes(string templateId, string version, List<PackageFile> files, long totalSize)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("descriptorVersion", DescriptorVersion);
            writer.WriteString("templateId", templateId);
            writer.WriteString("version", version);
            writer.WriteStartArray("files");
            foreach (var file in files)
            {
                writer.WriteStartObject();
                writer.WriteString("path", file.Path);
                writer.WriteNumber("size", file.Size);
                writer.WriteString("sha256", file.Sha256);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteNumber("fileCount", files.Count);
            writer.WriteNumber("totalSize", totalSize);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>Names how the already-published record differs from the package being published.</summary>
    private static string DescribeDifference(string existingPath, List<PackageFile> files, long totalSize)
    {
        try
        {
            using var existing = JsonDocument.Parse(File.ReadAllBytes(existingPath));
            var root = existing.RootElement;
            var published = new Dictionary<string, (long Size, string Sha256)>(StringComparer.Ordinal);
            if (root.TryGetProperty("files", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in entries.EnumerateArray())
                {
                    if (entry.TryGetProperty("path", out var path)
                        && entry.TryGetProperty("size", out var size)
                        && entry.TryGetProperty("sha256", out var sha256)
                        && path.GetString() is { } name
                        && size.TryGetInt64(out var bytes)
                        && sha256.GetString() is { } hash)
                    {
                        published[name] = (bytes, hash);
                    }
                }
            }

            foreach (var file in files)
            {
                if (!published.TryGetValue(file.Path, out var entry))
                {
                    return $"the published version does not hold '{file.Path}'";
                }

                if (entry.Size != file.Size || !string.Equals(entry.Sha256, file.Sha256, StringComparison.Ordinal))
                {
                    return string.Create(
                        CultureInfo.InvariantCulture,
                        $"'{file.Path}' differs: published {entry.Size} bytes / {entry.Sha256}, this package {file.Size} bytes / {file.Sha256}");
                }
            }

            var extra = published.Keys.FirstOrDefault(name => files.TrueForAll(file => !string.Equals(file.Path, name, StringComparison.Ordinal)));
            if (extra is not null)
            {
                return $"the published version holds '{extra}', which this package does not";
            }

            if (!root.TryGetProperty("totalSize", out var publishedTotal) || !publishedTotal.TryGetInt64(out var publishedSize) || publishedSize != totalSize)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the published total size differs from this package's {totalSize} bytes");
            }

            return "the records declare the same files but different bytes";
        }
        catch (JsonException)
        {
            return $"the existing record {Path.GetFileName(existingPath)} cannot be read";
        }
    }
}
