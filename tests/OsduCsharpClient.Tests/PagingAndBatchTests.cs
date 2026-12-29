using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Equinor.OsduCsharpClient.Facade;
using Equinor.OsduCsharpClient.Search;
using Equinor.OsduCsharpClient.Search.Models;
using Equinor.OsduCsharpClient.Storage;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Xunit;

namespace OsduCsharpClient.Tests;

public class PagingAndBatchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CursorQueryRequest AnyKind() => new()
    {
        Kind = new() { CursorQueryRequestKindString = "*:*:*:*" },
    };

    [Fact]
    public async Task QueryAll_FollowsTheCursorUntilThereIsNone()
    {
        var bodies = new List<JsonNode>();
        var search = new SearchClient(Adapter((_, body) =>
        {
            lock (bodies) bodies.Add(body);
            return Json(bodies.Count switch
            {
                1 => """{"cursor":"same","results":[{"id":"a"},{"id":"b"}]}""",
                2 => """{"cursor":"same","results":[{"id":"c"}]}""",
                _ => """{"results":[{"id":"d"}]}""",
            });
        }));
        var request = AnyKind();

        var ids = new List<object>();
        await foreach (var hit in search.QueryAllAsync(request, cancellationToken: Ct))
            ids.Add(hit.AdditionalData["id"]);

        Assert.Equal(["a", "b", "c", "d"], ids);
        Assert.Equal([null, "same", "same"], bodies.Select(b => (string?)b["cursor"]));
        Assert.All(bodies, b => Assert.Equal(1000, (int)b["limit"]!));
        Assert.All(bodies, b => Assert.Equal("*:*:*:*", (string?)b["kind"]));
        Assert.Null(request.Cursor);
        Assert.Null(request.Limit);
    }

    [Fact]
    public async Task QueryAll_StopsAtAnEmptyPageThatStillHasACursor()
    {
        var calls = 0;
        var search = new SearchClient(Adapter((_, _) =>
            Json(++calls == 1
                ? """{"cursor":"c","results":[{"id":"a"}]}"""
                : """{"cursor":"c","results":[]}""")));

        Assert.Equal(1, await search.QueryAllAsync(AnyKind(), cancellationToken: Ct).CountAsync(Ct));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task QueryAll_DoesNotFetchPagesTheCallerNeverReads()
    {
        var calls = 0;
        var search = new SearchClient(Adapter((_, _) =>
        {
            calls++;
            return Json("""{"cursor":"c","results":[{"id":"a"},{"id":"b"}]}""");
        }));

        await foreach (var _ in search.QueryAllAsync(AnyKind(), cancellationToken: Ct).Take(2))
        {
        }

        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "?search_after=true")]
    public async Task QueryAll_SendsSearchAfterOnlyWhenAsked(bool searchAfter, string query)
    {
        Uri? uri = null;
        var search = new SearchClient(Adapter((request, _) =>
        {
            uri = request.RequestUri;
            return Json("""{"results":[]}""");
        }));

        await foreach (var _ in search.QueryAllAsync(AnyKind(), searchAfter, Ct))
        {
        }

        Assert.Equal(query, uri!.Query);
    }

    /// <summary>Fails when regeneration adds a request property that paging would drop.</summary>
    [Fact]
    public void QueryAll_CopiesEveryRequestProperty()
    {
        var source = new CursorQueryRequest();
        var properties = typeof(CursorQueryRequest).GetProperties();
        foreach (var property in properties)
        {
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            property.SetValue(source,
                type == typeof(string) ? "value"
                : type == typeof(int) ? 7
                : type == typeof(bool) ? true
                : type == typeof(IDictionary<string, object>) ? new Dictionary<string, object> { ["extra"] = 1 }
                : Activator.CreateInstance(type));
        }

        var copy = SearchPagingExtensions.Copy(source);

        Assert.All(properties, p => Assert.Equal(p.GetValue(source), p.GetValue(copy)));
    }

    [Fact]
    public async Task GetRecords_SplitsIdsAndCombinesResponsesInOrder()
    {
        var sizes = new List<int>();
        var storage = new StorageClient(Adapter((_, body) =>
        {
            var ids = body["records"]!.AsArray().Select(n => (string)n!).ToList();
            lock (sizes) sizes.Add(ids.Count);
            Assert.Equal("data.Name", (string?)body["attributes"]![0]);
            return Json(new JsonObject
            {
                ["records"] = new JsonArray([.. ids.Skip(2).Select(id => new JsonObject { ["id"] = id })]),
                ["invalidRecords"] = new JsonArray(ids[0]),
                ["retryRecords"] = new JsonArray(ids[1]),
            }.ToJsonString());
        }));
        var ids = Enumerable.Range(0, 250).Select(i => $"r{i:000}").ToList();

        var result = await storage.GetRecordsAsync(ids, ["data.Name"], cancellationToken: Ct);

        Assert.Equal([50, 100, 100], sizes.Order());
        Assert.Equal(["r000", "r100", "r200"], result.InvalidRecords!);
        Assert.Equal(["r001", "r101", "r201"], result.RetryRecords!);
        Assert.Equal(
            ids.Except(result.InvalidRecords!).Except(result.RetryRecords!),
            result.Records!.Select(r => r.Id!));
    }

    [Fact]
    public async Task GetRecords_SendsNothingForNoIds()
    {
        var storage = new StorageClient(Adapter((_, _) => throw new InvalidOperationException("no request expected")));

        Assert.Empty((await storage.GetRecordsAsync([], cancellationToken: Ct)).Records!);
    }

    [Fact]
    public async Task GetRecords_ThrowsWhenOneRequestFails()
    {
        var storage = new StorageClient(Adapter((_, body) =>
            (string?)body["records"]![0] == "r100"
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                }
                : Json("""{"records":[]}""")));

        var exception = await Assert.ThrowsAnyAsync<ApiException>(() => storage.GetRecordsAsync(
            Enumerable.Range(0, 250).Select(i => $"r{i:000}"), cancellationToken: Ct));

        Assert.Equal(403, exception.ResponseStatusCode);
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static HttpClientRequestAdapter Adapter(
        Func<HttpRequestMessage, JsonNode, HttpResponseMessage> responder) =>
        new(new AnonymousAuthenticationProvider(), httpClient: new HttpClient(new Handler(responder)))
        {
            BaseUrl = "https://example.com/api",
        };

    private sealed class Handler(Func<HttpRequestMessage, JsonNode, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct) =>
            responder(request, JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!);
    }
}
