using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ReportService.Samples.PriorityDemo;

/// <summary>
/// The client of the approved v1 contract: every request carries the declared
/// consumer in <c>X-Consumer-Id</c>, the upload session is opened, streamed and
/// confirmed, the job is created with its priority, polled and its PDF is
/// downloaded. A refusal is turned into one message that names the service's
/// stable code and detail, never a stack trace and never a value of the data.
/// </summary>
internal sealed class ApiClient : IDisposable
{
    private const string ConsumerHeader = "X-Consumer-Id";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    /// <summary>Creates the client over the endpoint the composition's dashboard shows.</summary>
    /// <param name="baseAddress">The API's base address, with its trailing slash.</param>
    /// <param name="consumer">The declared consumer every request carries.</param>
    public ApiClient(Uri baseAddress, string consumer)
    {
        _http = new HttpClient
        {
            BaseAddress = baseAddress,
            Timeout = TimeSpan.FromSeconds(100),
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation(ConsumerHeader, consumer);
    }

    /// <summary>The API's base address, as the client reaches it.</summary>
    public Uri BaseAddress => _http.BaseAddress!;

    /// <summary>Answers the API's health endpoint; a refusal or an unreachable endpoint throws.</summary>
    /// <param name="cancellationToken">The run's cancellation.</param>
    public async Task CheckHealthAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "health");
        using var response = await SendAsync("the health check", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync("The health check", response, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Opens an upload session for the <c>header-items-v1</c> profile.</summary>
    /// <param name="cancellationToken">The run's cancellation.</param>
    public async Task<UploadStatus> OpenUploadAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/uploads")
        {
            Content = JsonContent.Create(new { profile = InvoiceData.Profile, mode = "API_STREAM" }, options: Json),
        };
        using var response = await SendAsync("opening an upload", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync("Opening the upload", response, cancellationToken).ConfigureAwait(false);
        }

        return await ReadAsync<UploadStatus>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Streams one data file into its upload session.</summary>
    /// <param name="uploadId">The session's identifier.</param>
    /// <param name="path">The file to stream.</param>
    /// <param name="cancellationToken">The run's cancellation.</param>
    public async Task UploadContentAsync(string uploadId, string path, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        using var content = new StreamContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            $"api/v1/uploads/{Uri.EscapeDataString(uploadId)}/content")
        {
            Content = content,
        };
        using var response = await SendAsync($"streaming the data into upload {uploadId}", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync($"Streaming the data into upload {uploadId}", response, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Confirms the upload with the SHA-256 of the uncompressed data it holds.</summary>
    /// <param name="uploadId">The session's identifier.</param>
    /// <param name="sha256">The data's SHA-256, lower-case hexadecimal.</param>
    /// <param name="cancellationToken">The run's cancellation.</param>
    public async Task CompleteUploadAsync(string uploadId, string sha256, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/v1/uploads/{Uri.EscapeDataString(uploadId)}/complete")
        {
            Content = JsonContent.Create(new { sha256 }, options: Json),
        };
        using var response = await SendAsync($"confirming upload {uploadId}", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync($"Confirming upload {uploadId}", response, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until the upload is <c>ready</c>; a rejected or expired upload throws.</summary>
    /// <param name="uploadId">The session's identifier.</param>
    /// <param name="cancellationToken">The run's cancellation.</param>
    public async Task<UploadStatus> WaitForUploadReadyAsync(string uploadId, CancellationToken cancellationToken)
    {
        while (true)
        {
            var status = await GetUploadAsync(uploadId, cancellationToken).ConfigureAwait(false);
            switch (status.Status)
            {
                case "ready":
                    return status;
                case "rejected":
                    throw new DemoException(
                        $"The upload {uploadId} was rejected ({status.RejectionCode ?? "no code"})" +
                        (status.RejectionReason is { Length: > 0 } reason ? $": {reason}" : "."));
                case "expired":
                    throw new DemoException($"The upload {uploadId} expired before it was verified; open a new run.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Creates one report job and returns its identifier.</summary>
    /// <param name="templateId">The template identifier.</param>
    /// <param name="templateVersion">The exact version the package was published as.</param>
    /// <param name="uploadId">The ready upload that holds the job's data.</param>
    /// <param name="priority">The declared priority class.</param>
    /// <param name="cancellationToken">The run's cancellation.</param>
    public async Task<JobAccepted> CreateJobAsync(
        string templateId,
        string templateVersion,
        string uploadId,
        string priority,
        CancellationToken cancellationToken)
    {
        var body = new
        {
            template = new { id = templateId, version = templateVersion },
            data = new { uploadId, profile = InvoiceData.Profile },
            outputs = new[] { "pdf" },
            priority,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/report-jobs")
        {
            Content = JsonContent.Create(body, options: Json),
        };
        using var response = await SendAsync($"submitting a report job for template {templateId} {templateVersion}", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync($"Submitting the report job for template {templateId} {templateVersion}", response, cancellationToken).ConfigureAwait(false);
        }

        var accepted = await ReadAsync<JobAccepted>(response, cancellationToken).ConfigureAwait(false);
        return accepted.ReportJobId.Length == 0
            ? throw new DemoException($"The submission for template {templateId} {templateVersion} was accepted but named no report job.")
            : accepted;
    }

    /// <summary>Reads a job's status projection.</summary>
    /// <param name="reportJobId">The job's identifier.</param>
    /// <param name="cancellationToken">The run's cancellation.</param>
    public async Task<JobStatus> GetJobAsync(string reportJobId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/v1/report-jobs/{Uri.EscapeDataString(reportJobId)}");
        using var response = await SendAsync($"reading job {reportJobId}", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync($"Reading job {reportJobId}", response, cancellationToken).ConfigureAwait(false);
        }

        return await ReadAsync<JobStatus>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Downloads a published artifact to <paramref name="destination"/>, overwriting a file of the same name.</summary>
    /// <param name="reportJobId">The job the file belongs to.</param>
    /// <param name="artifactId">The file's identifier.</param>
    /// <param name="destination">The absolute path the bytes are written to.</param>
    /// <param name="cancellationToken">The run's cancellation.</param>
    /// <returns>How many bytes were written.</returns>
    public async Task<long> DownloadArtifactAsync(string reportJobId, string artifactId, string destination, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/v1/report-jobs/{Uri.EscapeDataString(reportJobId)}/artifacts/{Uri.EscapeDataString(artifactId)}/download");
        using var response = await SendAsync($"downloading a file of job {reportJobId}", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync($"Downloading a file of job {reportJobId}", response, cancellationToken).ConfigureAwait(false);
        }

        await using var file = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        return file.Length;
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    private async Task<UploadStatus> GetUploadAsync(string uploadId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/v1/uploads/{Uri.EscapeDataString(uploadId)}");
        using var response = await SendAsync($"reading upload {uploadId}", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await RefusedAsync($"Reading upload {uploadId}", response, cancellationToken).ConfigureAwait(false);
        }

        return await ReadAsync<UploadStatus>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(string operation, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new DemoException($"The API at {BaseAddress} did not answer while {operation}: {exception.Message}");
        }
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new DemoException($"The API answered {response.RequestMessage?.RequestUri} with no body.");
        }
        catch (JsonException exception)
        {
            throw new DemoException($"The API answered {response.RequestMessage?.RequestUri} with a body this demo cannot read: {exception.Message}");
        }
    }

    private static async Task<DemoException> RefusedAsync(string operation, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        ProblemDetails? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
        }
        catch (NotSupportedException)
        {
        }

        var code = problem?.Code ?? string.Create(CultureInfo.InvariantCulture, $"HTTP {(int)response.StatusCode}");
        return problem?.Detail is { Length: > 0 } detail
            ? new DemoException($"{operation} was refused ({code}): {detail}")
            : new DemoException($"{operation} was refused ({code}).");
    }
}
