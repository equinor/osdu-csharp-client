using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Equinor.OsduCsharpClient.Facade;

/// <summary>
/// CSP-agnostic OSDU client configuration.
/// Bind from <see cref="IConfiguration"/> via <see cref="FromConfiguration"/>
/// (appsettings.json, environment variables, user secrets, …), or construct directly.
/// </summary>
public record OsduConfig
{
    /// <summary>Default configuration section name bound by <see cref="FromConfiguration"/>.</summary>
    public const string DefaultSectionName = "Osdu";


    [Required] public required string Server { get; init; }
    [Required] public required string DataPartitionId { get; init; }
    /// <summary>OAuth authority. Required only by the optional MSAL providers.</summary>
    public string Authority { get; init; } = string.Empty;
    /// <summary>OAuth client ID. Required only by the optional MSAL providers.</summary>
    public string ClientId { get; init; } = string.Empty;

    /// <summary>Space-separated OAuth scopes, e.g. <c>https://example.com/.default</c>.</summary>
    public string Scopes { get; init; } = string.Empty;

    public double TimeoutSeconds { get; init; } = 30.0;

    /// <summary>Opt in to retries of eligible read-only requests on HTTP 429, 503 and 504.</summary>
    public bool EnableReadRetries { get; init; }

    /// <summary>Maximum retries after the initial request, only when <see cref="EnableReadRetries"/> is true.</summary>
    [Range(0, int.MaxValue)]
    public int RetryAttempts { get; init; } = 3;

    /// <summary>
    /// Override the base URL for specific services. Keys match <see cref="ServiceSpec.Attr"/>
    /// (e.g. <c>"search"</c>). Values replace the full URL (server + endpoint).
    /// </summary>
    public IReadOnlyDictionary<string, string> EndpointOverrides { get; init; } =
        new Dictionary<string, string>();

    /// <summary>Returns the base URL for the given service attr name.</summary>
    public string UrlFor(string service)
    {
        if (EndpointOverrides.TryGetValue(service, out var overrideUrl))
            return overrideUrl;

        if (!ServiceRegistry.ByAttr.TryGetValue(service, out var spec))
            throw new OsduException($"Unknown service '{service}'. Check ServiceRegistry.");

        return $"{Server.TrimEnd('/')}{spec.DefaultEndpoint}";
    }

    /// <summary>Parses <see cref="Scopes"/> into an array for the token provider.</summary>
    public string[] ScopesArray =>
        Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Binds an <see cref="OsduConfig"/> from a configuration section (default
    /// <see cref="DefaultSectionName"/>). Works with any standard .NET
    /// configuration source — <c>appsettings.json</c>, environment variables
    /// (e.g. <c>Osdu__Server</c>), user secrets, command line, etc.
    /// </summary>
    /// <example>
    /// <code>
    /// // appsettings.json: { "Osdu": { "Server": "...", "DataPartitionId": "...", ... } }
    /// var config = OsduConfig.FromConfiguration(builder.Configuration);
    /// </code>
    /// </example>
    /// <param name="configuration">The configuration root or provider to bind from.</param>
    /// <param name="sectionName">Section to bind. Defaults to <see cref="DefaultSectionName"/>.</param>
    /// <exception cref="OsduException">If the section is missing or a required value is absent.</exception>
    public static OsduConfig FromConfiguration(
        IConfiguration configuration, string sectionName = DefaultSectionName)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(sectionName);
        if (!section.Exists())
            throw new OsduException($"Missing configuration section '{sectionName}'.");

        // Read by hand: reflection-based binding and validation do not work with trimming or
        // NativeAOT, and the binding source generator cannot set required and init members.
        var defaults = new OsduConfig { Server = string.Empty, DataPartitionId = string.Empty };
        var config = new OsduConfig
        {
            Server = Required(nameof(Server)),
            DataPartitionId = Required(nameof(DataPartitionId)),
            Authority = section[nameof(Authority)] ?? defaults.Authority,
            ClientId = section[nameof(ClientId)] ?? defaults.ClientId,
            Scopes = section[nameof(Scopes)] ?? defaults.Scopes,
            TimeoutSeconds = Parse(nameof(TimeoutSeconds), defaults.TimeoutSeconds),
            EnableReadRetries = section[nameof(EnableReadRetries)] is not { } retries
                ? defaults.EnableReadRetries
                : bool.TryParse(retries, out var enabled)
                    ? enabled
                    : throw Invalid($"'{retries}' is not a valid {nameof(EnableReadRetries)}."),
            RetryAttempts = Parse(nameof(RetryAttempts), defaults.RetryAttempts),
            EndpointOverrides = section.GetSection(nameof(EndpointOverrides)).GetChildren()
                .Where(child => child.Value is not null)
                .ToDictionary(child => child.Key, child => child.Value!),
        };

        if (config.RetryAttempts < 0)
            throw Invalid($"{nameof(RetryAttempts)} must not be negative.");

        return config;

        string Required(string key) =>
            section[key] is { } value && !string.IsNullOrWhiteSpace(value)
                ? value
                : throw Invalid($"The {key} field is required.");

        T Parse<T>(string key, T defaultValue) where T : ISpanParsable<T> =>
            section[key] is not { } value
                ? defaultValue
                : T.TryParse(value, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : throw Invalid($"'{value}' is not a valid {key}.");

        OsduException Invalid(string problem) =>
            new($"Invalid configuration in section '{sectionName}': {problem}");
    }
}
