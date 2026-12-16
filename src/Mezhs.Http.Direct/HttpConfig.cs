using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mezhs.Http.Direct;

public sealed class HttpClientConfig
{
    public const string DefaultConfigFileName = "http.config.json";

    public string NetworkLogDatabasePath { get; init; } = "http-network.sqlite";
    public bool EnableNetworkLogging { get; init; } = true;
    public int MaxCapturedRequestBodyBytes { get; init; } = 262_144;
    public int MaxCapturedResponseBodyBytes { get; init; } = 1_048_576;
    public int DefaultInactivityTimeoutSeconds { get; init; } = 1800;
    public int DefaultOperationTimeoutSeconds { get; init; } = 120;
    public int DefaultRequestTimeoutSeconds { get; init; } = 300;
    public int MaxHeaderMetadataBytes { get; init; } = 65_536;
    public int MaxExecuteResultBytes { get; init; } = 1_048_576;
    public string? ElectronServiceDirectory { get; init; }
    public string? ElectronExecutablePath { get; init; }
    public string? DiscoveryDirectory { get; init; }
    public string[] RedactHeaders { get; init; } =
    [
        "authorization",
        "proxy-authorization",
        "cookie",
        "set-cookie",
        "x-api-key",
        "x-auth-token",
        "x-csrf-token",
        "x-xsrf-token",
        "x-electronhttp-token",
        "x-electronhttp-request",
        "x-electronhttp-response"
    ];
    public string[] RedactQueryParameters { get; init; } =
    [
        "token",
        "access_token",
        "refresh_token",
        "id_token",
        "code",
        "secret",
        "key",
        "api_key",
        "apikey",
        "password",
        "passwd",
        "auth",
        "signature",
        "sig",
        "x-amz-signature",
        "x-amz-credential",
        "x-amz-security-token"
    ];
    public string[] SensitiveBodyFields { get; init; } =
    [
        "password",
        "passwd",
        "secret",
        "token",
        "access_token",
        "refresh_token",
        "id_token",
        "api_key",
        "apikey",
        "client_secret",
        "authorization"
    ];

    [JsonIgnore]
    public string BaseDirectory { get; set; } = AppContext.BaseDirectory;

    [JsonIgnore]
    public string? ConfigFilePath { get; set; }

    public string ResolvePath(string? relativeOrAbsolutePath, string fallbackRelative)
    {
        var candidate = string.IsNullOrWhiteSpace(relativeOrAbsolutePath)
            ? fallbackRelative
            : relativeOrAbsolutePath;
        return Path.IsPathRooted(candidate)
            ? Path.GetFullPath(candidate)
            : Path.GetFullPath(Path.Combine(BaseDirectory, candidate));
    }

    public string ResolveNetworkLogDatabasePath() =>
        ResolvePath(NetworkLogDatabasePath, "http-network.sqlite");

    public string ResolveDiscoveryDirectory() =>
        ResolvePath(DiscoveryDirectory, Path.Combine("data", "electron-http"));
}

public static class HttpConfigLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true
    };

    public static HttpClientConfig Load(string? explicitConfigPath = null, string? fallbackSearchDirectory = null)
    {
        var resolvedPath = ResolveConfigFilePath(explicitConfigPath, fallbackSearchDirectory);
        if (resolvedPath is null || !File.Exists(resolvedPath))
        {
            var baseDir = resolvedPath is not null
                ? Path.GetDirectoryName(resolvedPath)!
                : Path.GetFullPath(fallbackSearchDirectory ?? AppContext.BaseDirectory);
            return new HttpClientConfig { BaseDirectory = baseDir };
        }

        var json = File.ReadAllText(resolvedPath);
        var loaded = JsonSerializer.Deserialize<HttpClientConfig>(json, JsonOptions)
            ?? new HttpClientConfig();
        loaded.BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(resolvedPath))!;
        loaded.ConfigFilePath = Path.GetFullPath(resolvedPath);
        Validate(loaded);
        return loaded;
    }

    public static string? ResolveConfigFilePath(string? explicitConfigPath = null, string? fallbackSearchDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitConfigPath))
            return Path.GetFullPath(explicitConfigPath);

        var envPath = Environment.GetEnvironmentVariable("ELECTRONHTTP_CONFIG");
        if (!string.IsNullOrWhiteSpace(envPath))
            return Path.GetFullPath(envPath);

        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(fallbackSearchDirectory))
            candidates.Add(Path.Combine(Path.GetFullPath(fallbackSearchDirectory), HttpClientConfig.DefaultConfigFileName));

        candidates.Add(Path.Combine(AppContext.BaseDirectory, HttpClientConfig.DefaultConfigFileName));

        var assemblyDir = Path.GetDirectoryName(typeof(HttpConfigLoader).Assembly.Location);
        if (!string.IsNullOrWhiteSpace(assemblyDir))
            candidates.Add(Path.Combine(assemblyDir, HttpClientConfig.DefaultConfigFileName));

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return candidates.FirstOrDefault();
    }

    private static void Validate(HttpClientConfig config)
    {
        if (config.MaxCapturedRequestBodyBytes < 0)
            throw new InvalidOperationException("MaxCapturedRequestBodyBytes must be non-negative.");
        if (config.MaxCapturedResponseBodyBytes < 0)
            throw new InvalidOperationException("MaxCapturedResponseBodyBytes must be non-negative.");
        if (config.DefaultInactivityTimeoutSeconds <= 0)
            throw new InvalidOperationException("DefaultInactivityTimeoutSeconds must be positive.");
        if (config.DefaultOperationTimeoutSeconds <= 0)
            throw new InvalidOperationException("DefaultOperationTimeoutSeconds must be positive.");
        if (config.DefaultRequestTimeoutSeconds <= 0)
            throw new InvalidOperationException("DefaultRequestTimeoutSeconds must be positive.");
        if (config.MaxHeaderMetadataBytes <= 0)
            throw new InvalidOperationException("MaxHeaderMetadataBytes must be positive.");
        if (config.MaxExecuteResultBytes <= 0)
            throw new InvalidOperationException("MaxExecuteResultBytes must be positive.");
    }
}
