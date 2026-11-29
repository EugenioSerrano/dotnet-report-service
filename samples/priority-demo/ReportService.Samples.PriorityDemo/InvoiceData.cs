using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace ReportService.Samples.PriorityDemo;

/// <summary>A data file the demo generated, with the size and hash the upload declares.</summary>
/// <param name="Path">The file's absolute path under the OS temp directory.</param>
/// <param name="RecordCount">How many invoice records the document holds.</param>
/// <param name="SizeBytes">The file's size in bytes.</param>
/// <param name="Sha256">The file's SHA-256, lower-case hexadecimal.</param>
internal sealed record GeneratedDataset(string Path, int RecordCount, long SizeBytes, string Sha256);

/// <summary>
/// Generates the two <c>header-items-v1</c> documents from the packages' own
/// <c>sample.json</c>, so the record shape is by construction the one each
/// template's schema admits. Each document is streamed once with
/// <see cref="Utf8JsonWriter"/> as compact UTF-8 without a BOM, to a fresh
/// directory under the OS temp directory; the sample never writes data beside
/// the PDFs.
/// </summary>
internal static class InvoiceData
{
    private const string ProfileName = "header-items-v1";
    private const string ContractVersion = "1.0";

    /// <summary>The data profile both uploads declare.</summary>
    public static string Profile => ProfileName;

    /// <summary>A run identifier that keeps both documents of one run together and their batch ids apart.</summary>
    public static string CreateRunId() =>
        DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];

    /// <summary>Writes the batch document: one cloned invoice per record, numbered and named.</summary>
    /// <param name="templateDirectory">The package whose <c>sample.json</c> supplies the record shape.</param>
    /// <param name="invoices">How many invoice records to write.</param>
    /// <param name="dataDirectory">The example's data directory; it is created when missing and the file is kept.</param>
    /// <param name="runId">The run identifier the batch id carries.</param>
    public static GeneratedDataset GenerateBatch(string templateDirectory, int invoices, string dataDirectory, string runId) =>
        Generate(
            templateDirectory,
            "batch-low.json",
            invoices,
            "A-0001",
            string.Create(CultureInfo.InvariantCulture, $"priority-demo-{runId}"),
            string.Create(CultureInfo.InvariantCulture, $"Priority demo — {invoices} invoices"),
            dataDirectory);

    /// <summary>Writes one one-page document: one cloned invoice from the small package's sample, distinct per index.</summary>
    /// <param name="templateDirectory">The one-page package whose <c>sample.json</c> supplies the record shape, QR included.</param>
    /// <param name="index">The one-page report's 1-based index; it makes the number, the customer and the batch id distinct.</param>
    /// <param name="dataDirectory">The example's data directory; it is created when missing and the file is kept.</param>
    /// <param name="runId">The run identifier the batch id carries.</param>
    public static GeneratedDataset GenerateOnePage(string templateDirectory, int index, string dataDirectory, string runId) =>
        Generate(
            templateDirectory,
            string.Create(CultureInfo.InvariantCulture, $"one-page-{index}.json"),
            1,
            "A-0002",
            string.Create(CultureInfo.InvariantCulture, $"priority-demo-small-{runId}-{index}"),
            string.Create(CultureInfo.InvariantCulture, $"Priority demo — one page {index}"),
            dataDirectory);

    private static GeneratedDataset Generate(
        string templateDirectory,
        string fileName,
        int recordCount,
        string numberPrefix,
        string batchId,
        string reportTitle,
        string dataDirectory)
    {
        var samplePath = Path.Combine(templateDirectory, "sample.json");
        if (!File.Exists(samplePath))
        {
            throw new DemoException($"The template package at {templateDirectory} has no sample.json to shape the demo data from.");
        }

        using var sample = JsonDocument.Parse(File.ReadAllBytes(samplePath));
        var root = sample.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("header", out var header)
            || header.ValueKind != JsonValueKind.Object
            || !header.TryGetProperty("issuer", out var issuer)
            || !root.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array
            || items.GetArrayLength() == 0)
        {
            throw new DemoException($"The sample.json of {templateDirectory} is not a header-items-v1 document with a header, an issuer and at least one invoice.");
        }

        var invoice = items[0];
        Directory.CreateDirectory(dataDirectory);
        var path = Path.Combine(dataDirectory, fileName);

        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("contractVersion", ContractVersion);
            writer.WritePropertyName("header");
            writer.WriteStartObject();
            writer.WriteString("batchId", batchId);
            writer.WriteString("reportTitle", reportTitle);
            writer.WritePropertyName("issuer");
            issuer.WriteTo(writer);
            writer.WriteString("currency", "ARS");
            writer.WriteString("generatedAt", DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            writer.WriteNumber("invoiceCount", recordCount);
            writer.WriteEndObject();
            writer.WritePropertyName("items");
            writer.WriteStartArray();
            for (var index = 1; index <= recordCount; index++)
            {
                WriteInvoice(writer, invoice, index, numberPrefix);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        var size = new FileInfo(path).Length;
        using var written = File.OpenRead(path);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(written));
        return new GeneratedDataset(path, recordCount, size, sha256);
    }

    /// <summary>Writes one invoice: the sample's record with its number, barcode value and customer name replaced.</summary>
    private static void WriteInvoice(Utf8JsonWriter writer, JsonElement invoice, int index, string numberPrefix)
    {
        var invoiceNumber = string.Create(CultureInfo.InvariantCulture, $"{numberPrefix}-{index:D8}");
        var customerName = string.Create(CultureInfo.InvariantCulture, $"Cliente {index:D5}");

        writer.WriteStartObject();
        foreach (var member in invoice.EnumerateObject())
        {
            switch (member.Name)
            {
                case "invoiceNumber":
                    writer.WriteString(member.Name, invoiceNumber);
                    break;
                case "barcode":
                    writer.WritePropertyName(member.Name);
                    WriteBarcode(writer, member.Value, invoiceNumber);
                    break;
                case "customer":
                    writer.WritePropertyName(member.Name);
                    WriteCustomer(writer, member.Value, customerName);
                    break;
                default:
                    writer.WritePropertyName(member.Name);
                    member.Value.WriteTo(writer);
                    break;
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteBarcode(Utf8JsonWriter writer, JsonElement barcode, string invoiceNumber)
    {
        if (barcode.ValueKind != JsonValueKind.Object)
        {
            barcode.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();
        foreach (var member in barcode.EnumerateObject())
        {
            if (member.NameEquals("value"))
            {
                writer.WriteString(member.Name, invoiceNumber);
            }
            else
            {
                writer.WritePropertyName(member.Name);
                member.Value.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteCustomer(Utf8JsonWriter writer, JsonElement customer, string customerName)
    {
        if (customer.ValueKind != JsonValueKind.Object)
        {
            customer.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();
        foreach (var member in customer.EnumerateObject())
        {
            if (member.NameEquals("name"))
            {
                writer.WriteString(member.Name, customerName);
            }
            else
            {
                writer.WritePropertyName(member.Name);
                member.Value.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }
}
