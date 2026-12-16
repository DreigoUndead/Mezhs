using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mezhs.Http.Direct;

public sealed class HttpRedactor
{
    public const string RedactedMarker = "[REDACTED]";

    private readonly HashSet<string> _sensitiveHeaders;
    private readonly HashSet<string> _sensitiveQueryParams;
    private readonly HashSet<string> _sensitiveBodyFields;

    public HttpRedactor(HttpClientConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _sensitiveHeaders = new HashSet<string>(config.RedactHeaders ?? [], StringComparer.OrdinalIgnoreCase);
        _sensitiveQueryParams = new HashSet<string>(config.RedactQueryParameters ?? [], StringComparer.OrdinalIgnoreCase);
        _sensitiveBodyFields = new HashSet<string>(config.SensitiveBodyFields ?? [], StringComparer.OrdinalIgnoreCase);
    }

    public bool IsSensitiveHeader(string name) =>
        _sensitiveHeaders.Contains(name);

    public string RedactUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return url;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return RedactRawQueryText(url);

        var builder = new UriBuilder(uri);
        if (!string.IsNullOrEmpty(builder.UserName) || !string.IsNullOrEmpty(builder.Password))
        {
            if (!string.IsNullOrEmpty(builder.UserName))
                builder.UserName = RedactedMarker;
            if (!string.IsNullOrEmpty(builder.Password))
                builder.Password = RedactedMarker;
        }

        if (!string.IsNullOrEmpty(uri.Query) && uri.Query.Length > 1)
        {
            var rawQuery = uri.Query[1..];
            builder.Query = RedactQueryString(rawQuery);
        }

        return builder.Uri.ToString();
    }

    public string? RedactHeadersJson(IReadOnlyDictionary<string, string[]>? headers)
    {
        if (headers is null || headers.Count == 0)
            return null;

        var sanitized = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in headers)
        {
            if (_sensitiveHeaders.Contains(name))
            {
                sanitized[name] = [RedactedMarker];
            }
            else
            {
                sanitized[name] = values.Select(RedactHeaderValue).ToArray();
            }
        }

        return JsonSerializer.Serialize(sanitized);
    }

    public (byte[]? Bytes, bool Redacted) RedactBodyPreview(byte[]? bytes, string? contentType)
    {
        if (bytes is null || bytes.Length == 0)
            return (bytes, false);

        var mediaType = ExtractMediaType(contentType);
        if (mediaType is null)
            return (bytes, false);

        if (mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var node = JsonNode.Parse(bytes);
                if (node is not null && RedactJsonNode(node))
                {
                    var sanitized = Encoding.UTF8.GetBytes(node.ToJsonString());
                    return (sanitized, true);
                }
            }
            catch
            {
                // Keep raw preview if not valid JSON; avoid crashing on truncated body.
            }
        }
        else if (string.Equals(mediaType, "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var text = Encoding.UTF8.GetString(bytes);
                var redactedText = RedactQueryString(text, out var changed);
                if (changed)
                    return (Encoding.UTF8.GetBytes(redactedText), true);
            }
            catch
            {
                // Ignore invalid UTF-8 in partial capture.
            }
        }

        return (bytes, false);
    }

    public string SanitizeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return string.Empty;

        var result = message;
        // Strip inline URL query credentials if a message embeds an HTTP URL.
        var idx = 0;
        while ((idx = result.IndexOf("http", idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = idx;
            while (end < result.Length && !char.IsWhiteSpace(result[end]) && result[end] is not '"' and not '\'' and not ')')
                end++;
            var candidate = result[idx..end];
            if (Uri.TryCreate(candidate, UriKind.Absolute, out _))
            {
                var safe = RedactUrl(candidate);
                result = string.Concat(result.AsSpan(0, idx), safe, result.AsSpan(end));
                idx += safe.Length;
            }
            else
            {
                idx = end;
            }
        }
        return result;
    }

    private string RedactHeaderValue(string value)
    {
        if (string.IsNullOrEmpty(value))
            return value;
        if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            return RedactedMarker;
        return value;
    }

    private string RedactRawQueryText(string text)
    {
        var qIndex = text.IndexOf('?');
        if (qIndex < 0)
            return text;
        return string.Concat(text.AsSpan(0, qIndex + 1), RedactQueryString(text[(qIndex + 1)..]));
    }

    private string RedactQueryString(string rawQuery) => RedactQueryString(rawQuery, out _);

    private string RedactQueryString(string rawQuery, out bool changed)
    {
        changed = false;
        if (string.IsNullOrEmpty(rawQuery))
            return rawQuery;

        var parts = rawQuery.Split('&');
        for (var i = 0; i < parts.Length; i++)
        {
            var eq = parts[i].IndexOf('=');
            var rawKey = eq >= 0 ? parts[i][..eq] : parts[i];
            string decodedKey;
            try { decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' ')); }
            catch { decodedKey = rawKey; }

            if (_sensitiveQueryParams.Contains(decodedKey) || _sensitiveBodyFields.Contains(decodedKey))
            {
                parts[i] = eq >= 0 ? $"{rawKey}={RedactedMarker}" : $"{rawKey}={RedactedMarker}";
                changed = true;
            }
        }
        return string.Join('&', parts);
    }

    private bool RedactJsonNode(JsonNode node)
    {
        var modified = false;
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(k => k.Key).ToArray())
                {
                    if (_sensitiveBodyFields.Contains(key))
                    {
                        obj[key] = RedactedMarker;
                        modified = true;
                    }
                    else if (obj[key] is not null && RedactJsonNode(obj[key]!))
                    {
                        modified = true;
                    }
                }
                break;
            case JsonArray arr:
                foreach (var item in arr)
                {
                    if (item is not null && RedactJsonNode(item))
                        modified = true;
                }
                break;
        }
        return modified;
    }

    private static string? ExtractMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return null;
        var semi = contentType.IndexOf(';');
        return (semi >= 0 ? contentType[..semi] : contentType).Trim();
    }
}
