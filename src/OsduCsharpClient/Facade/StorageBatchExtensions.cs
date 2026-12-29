using Equinor.OsduCsharpClient.Storage;
using Equinor.OsduCsharpClient.Storage.Models;

namespace Equinor.OsduCsharpClient.Facade;

/// <summary>Fetches any number of Storage records with <c>POST /query/records</c>.</summary>
public static class StorageBatchExtensions
{
    /// <summary>The most record ids the Storage service accepts in one request.</summary>
    public const int MaxRecordsPerRequest = 100;

    /// <summary>
    /// Fetches records by id, splitting the ids into requests of
    /// <see cref="MaxRecordsPerRequest"/> and running several at a time.
    /// </summary>
    /// <param name="storage">The Storage client, usually <see cref="OsduClient.Storage"/>.</param>
    /// <param name="recordIds">The record ids. An empty sequence sends no request.</param>
    /// <param name="attributes">Optional <c>data</c> attributes to return, as in the service's own request.</param>
    /// <param name="maxConcurrency">How many requests may run at the same time.</param>
    /// <param name="cancellationToken">Cancels the requests in flight.</param>
    /// <returns>
    /// The combined response, in request order. Check <c>InvalidRecords</c> and
    /// <c>RetryRecords</c>: the service reports ids it could not return there and does not fail.
    /// </returns>
    /// <remarks>If one request fails, the others are cancelled and its exception is thrown.</remarks>
    public static async Task<MultiRecordInfo> GetRecordsAsync(
        this StorageClient storage,
        IEnumerable<string> recordIds,
        IReadOnlyCollection<string>? attributes = null,
        int maxConcurrency = 4,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(recordIds);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrency, 1);

        var batches = recordIds.Chunk(MaxRecordsPerRequest).ToArray();
        var responses = new MultiRecordInfo?[batches.Length];

        await Parallel.ForAsync(
            0, batches.Length,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = maxConcurrency,
                CancellationToken = cancellationToken,
            },
            async (index, ct) => responses[index] = await storage.Query.Records.PostAsync(
                new MultiRecordIds
                {
                    Records = [.. batches[index]],
                    Attributes = attributes is null ? null : [.. attributes],
                },
                cancellationToken: ct).ConfigureAwait(false)).ConfigureAwait(false);

        return new MultiRecordInfo
        {
            Records = [.. responses.SelectMany(r => r?.Records ?? [])],
            InvalidRecords = [.. responses.SelectMany(r => r?.InvalidRecords ?? [])],
            RetryRecords = [.. responses.SelectMany(r => r?.RetryRecords ?? [])],
        };
    }
}
