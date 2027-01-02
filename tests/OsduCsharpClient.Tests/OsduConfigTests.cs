using Equinor.OsduCsharpClient.Facade;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace OsduCsharpClient.Tests;

public class OsduConfigTests
{
    [Fact]
    public void UrlFor_KnownService_ReturnsServerPlusEndpoint()
    {
        var config = MakeConfig("https://osdu.example.com");
        Assert.Equal("https://osdu.example.com/api/search/v2", config.UrlFor("search"));
        Assert.Equal("https://osdu.example.com/api/storage/v2", config.UrlFor("storage"));
        Assert.Equal("https://osdu.example.com/api/entitlements/v2", config.UrlFor("entitlements"));
    }

    [Fact]
    public void UrlFor_TrimsTrailingSlash()
    {
        var config = MakeConfig("https://osdu.example.com/");
        Assert.Equal("https://osdu.example.com/api/search/v2", config.UrlFor("search"));
    }

    [Fact]
    public void UrlFor_UnknownService_ThrowsOsduException()
    {
        var config = MakeConfig("https://osdu.example.com");
        Assert.Throws<OsduException>(() => config.UrlFor("nonexistent_service"));
    }

    [Fact]
    public void UrlFor_EndpointOverride_ReturnsOverride()
    {
        var config = MakeConfig("https://osdu.example.com") with
        {
            EndpointOverrides = new Dictionary<string, string>
            {
                ["search"] = "https://custom.example.com/search"
            }
        };
        Assert.Equal("https://custom.example.com/search", config.UrlFor("search"));
    }

    [Fact]
    public void ScopesArray_SplitsOnSpaces()
    {
        var config = MakeConfig("https://x.com") with
        {
            Scopes = "scope1 scope2 scope3"
        };
        Assert.Equal(["scope1", "scope2", "scope3"], config.ScopesArray);
    }

    [Fact]
    public void FromConfiguration_MissingSection_ThrowsOsduException()
    {
        var configuration = new ConfigurationBuilder().Build();
        Assert.Throws<OsduException>(() => OsduConfig.FromConfiguration(configuration));
    }

    [Fact]
    public void FromConfiguration_MissingRequiredValue_ThrowsOsduException()
    {
        // Core configuration requires a partition, not identity-provider settings.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Osdu:Server"] = "https://test.example.com",
                ["Osdu:Authority"] = "https://login.microsoftonline.com/tenant",
                ["Osdu:ClientId"] = "client-id",
            })
            .Build();

        var ex = Assert.Throws<OsduException>(() => OsduConfig.FromConfiguration(configuration));
        Assert.Contains("DataPartitionId", ex.Message);
    }

    [Fact]
    public void FromConfiguration_WithoutIdentitySettings_SupportsStaticTokens()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Osdu:Server"] = "https://test.example.com",
                ["Osdu:DataPartitionId"] = "test-partition",
            })
            .Build();

        var config = OsduConfig.FromConfiguration(configuration);
        using var client = new OsduClient(config,
            new Equinor.OsduCsharpClient.Facade.Auth.StaticTokenProvider("token"));

        Assert.NotNull(client.Search);
        Assert.Empty(config.ScopesArray);
        Assert.False(config.EnableReadRetries);
        Assert.Equal(3, config.RetryAttempts);
    }

    [Fact]
    public void FromConfiguration_NegativeRetryCount_IsRejected()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Osdu:Server"] = "https://test.example.com",
                ["Osdu:DataPartitionId"] = "test",
                ["Osdu:RetryAttempts"] = "-1",
            })
            .Build();
        Assert.Throws<OsduException>(() => OsduConfig.FromConfiguration(configuration));
    }

    [Fact]
    public void FromConfiguration_AllSet_BindsConfig()
    {
        // Single binding smoke test: custom section name, defaults override,
        // and the EndpointOverrides dictionary.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MyOsdu:Server"] = "https://test.example.com",
                ["MyOsdu:DataPartitionId"] = "test-partition",
                ["MyOsdu:Authority"] = "https://login.microsoftonline.com/tenant",
                ["MyOsdu:ClientId"] = "client-id",
                ["MyOsdu:Scopes"] = "https://test.example.com/.default",
                ["MyOsdu:TimeoutSeconds"] = "45",
                ["MyOsdu:EnableReadRetries"] = "true",
                ["MyOsdu:RetryAttempts"] = "2",
                ["MyOsdu:EndpointOverrides:search"] = "https://custom.example.com/search",
            })
            .Build();

        var config = OsduConfig.FromConfiguration(configuration, "MyOsdu");

        Assert.Equal("https://test.example.com", config.Server);
        Assert.Equal("test-partition", config.DataPartitionId);
        Assert.Equal(45.0, config.TimeoutSeconds);
        Assert.True(config.EnableReadRetries);
        Assert.Equal(2, config.RetryAttempts);
        Assert.Equal("https://custom.example.com/search", config.UrlFor("search"));
    }

    [Theory]
    [InlineData("TimeoutSeconds", "soon")]
    [InlineData("EnableReadRetries", "maybe")]
    [InlineData("RetryAttempts", "2.5")]
    [InlineData("Server", " ")]
    public void FromConfiguration_InvalidValue_NamesTheSetting(string key, string value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Osdu:Server"] = "https://test.example.com",
                ["Osdu:DataPartitionId"] = "test",
                [$"Osdu:{key}"] = value,
            })
            .Build();

        var ex = Assert.Throws<OsduException>(() => OsduConfig.FromConfiguration(configuration));
        Assert.Contains(key, ex.Message);
    }

    [Fact]
    public void FromConfiguration_BindsEveryProperty()
    {
        // The binding is hand-written, so a new setting that is not added there must fail here.
        var settable = typeof(OsduConfig).GetProperties().Where(p => p.SetMethod is not null).ToList();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settable.ToDictionary(
                p => p.PropertyType.IsInterface ? $"Osdu:{p.Name}:search" : $"Osdu:{p.Name}",
                p => (string?)(p.PropertyType == typeof(bool) ? "true"
                    : p.PropertyType == typeof(double) ? "12.5"
                    : p.PropertyType == typeof(int) ? "12"
                    : "set")))
            .Build();

        var config = OsduConfig.FromConfiguration(configuration);

        Assert.All(settable, p => Assert.Equal(
            p.PropertyType == typeof(bool) ? true
            : p.PropertyType == typeof(double) ? 12.5
            : p.PropertyType == typeof(int) ? 12
            : p.PropertyType.IsInterface ? new Dictionary<string, string> { ["search"] = "set" }
            : (object)"set",
            p.GetValue(config)));
    }

    private static OsduConfig MakeConfig(string server) => new()
    {
        Server = server,
        DataPartitionId = "test",
        Authority = "https://login.microsoftonline.com/tenant",
        ClientId = "client-id",
        Scopes = "https://example.com/.default",
    };
}
