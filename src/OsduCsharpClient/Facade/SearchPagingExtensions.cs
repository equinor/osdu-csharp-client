using System.Runtime.CompilerServices;
using Equinor.OsduCsharpClient.Search;
using Equinor.OsduCsharpClient.Search.Models;

namespace Equinor.OsduCsharpClient.Facade;

/// <summary>Pages through Search results with <c>POST /query_with_cursor</c>.</summary>
public static class SearchPagingExtensions
{
    /// <summary>The largest page the Search service returns, and the default here.</summary>
    public const int MaxPageSize = 1000;

    /// <summary>
    /// Streams every hit for <paramref name="request"/>, fetching the next page only when the
    /// caller has consumed the current one.
    /// </summary>
    /// <param name="search">The Search client, usually <see cref="OsduClient.Search"/>.</param>
    /// <param name="request">
    /// The query. <c>Limit</c> is the page size, not a total, and defaults to
    /// <see cref="MaxPageSize"/>. Set <c>Cursor</c> to resume from an earlier page.
    /// The instance is not modified.
    /// </param>
    /// <param name="searchAfter">Use the service's search-after paging instead of scroll.</param>
    /// <param name="cancellationToken">Cancels the enumeration and any request in flight.</param>
    public static async IAsyncEnumerable<CursorQueryResponse_results> QueryAllAsync(
        this SearchClient search,
        CursorQueryRequest request,
        bool searchAfter = false,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(request);

        var page = Copy(request);
        page.Limit ??= MaxPageSize;

        while (true)
        {
            var response = await search.Query_with_cursor.PostAsync(
                page,
                config =>
                {
                    if (searchAfter) config.QueryParameters.SearchAfter = true;
                },
                cancellationToken).ConfigureAwait(false);

            if (response?.Results is not { Count: > 0 } results) yield break;

            foreach (var hit in results)
                yield return hit;

            // The cursor may legitimately be the same on every page, so an unchanged
            // value is not a sign that paging is stuck.
            if (string.IsNullOrEmpty(response.Cursor)) yield break;
            page.Cursor = response.Cursor;
        }
    }

    /// <summary>
    /// Copies the request so paging does not change the caller's instance. Generated models
    /// have no clone; a unit test fails if regeneration adds a property that is missing here.
    /// </summary>
    internal static CursorQueryRequest Copy(CursorQueryRequest source) => new()
    {
        AdditionalData = new Dictionary<string, object>(source.AdditionalData),
        Cursor = source.Cursor,
        ExcludedFields = source.ExcludedFields,
        HighlightedFields = source.HighlightedFields,
        Kind = source.Kind,
        Limit = source.Limit,
        Query = source.Query,
        QueryAsOwner = source.QueryAsOwner,
        ReturnedFields = source.ReturnedFields,
        Sort = source.Sort,
        SpatialFilter = source.SpatialFilter,
        SuggestPhrase = source.SuggestPhrase,
        TrackTotalCount = source.TrackTotalCount,
    };
}
