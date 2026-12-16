using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// A narrow extension-only input endpoint. No arbitrary paths, destinations or
// Google credentials are accepted. Ordinary cross-origin web pages stay blocked.
internal static class ExtensionCapture
{
    private const int MaxBatchBytes = 8 * 1024 * 1024;
    public static bool Allowed(HttpRequest request)
    {
        if (!HttpMethods.IsPost(request.Method) || request.Path != "/api/extension/upload" ||
            request.Headers["X-Inception-Extension"].ToString() != "1") return false;
        var origin = request.Headers["Origin"].ToString();
        return origin.Length == 0 || Regex.IsMatch(origin, @"\Achrome-extension://[a-p]{32}\z", RegexOptions.CultureInvariant);
    }

    public static Task<IResult> Upload(HttpRequest request, string? batchId, DriveFiles drive, FileTransfers transfers, CancellationToken ct)
    {
        if (!Allowed(request)) return Task.FromResult<IResult>(Results.StatusCode(403));
        if (!Guid.TryParseExact(batchId, "D", out var id) || batchId != id.ToString("D"))
            throw new ArgumentException("Invalid batch ID.");
        if (!string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/x-ndjson", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected application/x-ndjson.");
        if (request.ContentLength > MaxBatchBytes) throw new ArgumentException("Batch exceeds 8 MiB.");
        return transfers.Run("extension:" + batchId, async () =>
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[65536];
            int read;
            while ((read = await request.Body.ReadAsync(chunk.AsMemory(), ct)) != 0)
            {
                if (buffer.Length + read > MaxBatchBytes) throw new ArgumentException("Batch exceeds 8 MiB.");
                buffer.Write(chunk, 0, read);
            }
            var bytes = buffer.ToArray();
            var count = Validate(bytes);
            // UploadTrace already verifies MD5 and byte count and recognises an
            // identical retry with the same filename. Input folder only.
            var driveId = await drive.UploadTrace($"extension-{batchId}.jsonl", bytes, ct);
            return Results.Ok(new { batchId, count, driveId });
        }, ct);
    }

    private static bool ValidUrl(string? address) => address is { Length: > 0 and <= 8192 } &&
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme is "http" or "https") &&
        uri.HostNameType == UriHostNameType.Dns && !uri.IsLoopback && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo);
    private static bool ValidText(string? content) => !string.IsNullOrWhiteSpace(content) && content.Length <= 150000;

    private static int Validate(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes, writable: false), new UTF8Encoding(false, true), false);
        var count = 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = JsonDocument.Parse(line);
            var row = json.RootElement;
            if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Any(p => p.Name is not ("url" or "classification" or "confirmedClassification" or "text" or "applyUrl")) ||
                row.EnumerateObject().Select(p=>p.Name).Distinct().Count()!=row.EnumerateObject().Count() ||
                (row.TryGetProperty("applyUrl", out var apply) && apply.ValueKind != JsonValueKind.Null &&
                    (apply.ValueKind != JsonValueKind.String || !ValidUrl(apply.GetString()))) ||
                !row.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String ||
                !ValidUrl(url.GetString()) ||
                !row.TryGetProperty("classification", out var label) || label.ValueKind != JsonValueKind.String || label.GetString() != "Unclassified" ||
                !row.TryGetProperty("confirmedClassification", out var confirmed) || confirmed.ValueKind != JsonValueKind.Null ||
                !row.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String ||
                !ValidText(text.GetString()))
                throw new ArgumentException($"Invalid capture record at line {count + 1}.");
            count++;
        }
        if (count == 0) throw new ArgumentException("Empty capture batch.");
        return count;
    }
}
