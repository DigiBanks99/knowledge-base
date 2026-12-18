using System.Text.Json;

using KnowledgeBase.Agent.Common;
using KnowledgeBase.Agent.Research.Errors;
using KnowledgeBase.Agent.Research.Models;
using KnowledgeBase.Agent.Wiki;

using Microsoft.Extensions.Options;

namespace KnowledgeBase.Agent.Research;

internal sealed class ResearchStore(IOptions<WikiConfigurationSettings> settings) : IResearchStore, IDisposable
{
    private readonly string _denyListPath = settings.Value.DenyListPath;
    private readonly string _topicsDirectory = settings.Value.ResearchTopicsDirectory;
    private readonly string _curationRequestsDirectory = settings.Value.CurationRequestsDirectory;
    private readonly string _curationFailedDirectory = settings.Value.CurationFailedDirectory;
    private readonly string _pendingBatchesDirectory = settings.Value.PendingBatchesDirectory;
    private readonly string _awaitingBatchesDirectory = settings.Value.AwaitingBatchesDirectory;
    private readonly string _completedBatchesDirectory = settings.Value.CompletedBatchesDirectory;
    private readonly string _blockedDomainsPath = settings.Value.BlockedDomainsPath;
    private readonly SemaphoreSlim _denyListLock = new(1, 1);

    // One lock for topics and their curation requests, so pruning a topic never races a request being merged for it.
    private readonly SemaphoreSlim _topicsLock = new(1, 1);

    public void Dispose()
    {
        _denyListLock.Dispose();
        _topicsLock.Dispose();
    }

    // Writes replace the file whole, so a read never sees half of one and needs no lock.
    public Task<Result<DenyList, ResearchStoreError>> ReadDenyListAsync(CancellationToken cancellationToken) =>
        ReadAsync(cancellationToken);

    public async Task<Result<DenyList, TError>> UpdateDenyListAsync<TError>(
        Func<DenyList, Result<DenyList, TError>> update,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken)
    {
        await _denyListLock.WaitAsync(cancellationToken);
        try
        {
            Result<DenyList, ResearchStoreError> current = await ReadAsync(cancellationToken);
            if (current.IsFailure)
            {
                return Result.Failure<DenyList, TError>(storeFailed(current.Error));
            }

            // An update that changed nothing returns the same instance; rewriting it would only wake the UI.
            Result<DenyList, TError> updated = update(current.Value);
            return updated.IsFailure || ReferenceEquals(updated.Value, current.Value)
                ? updated
                : (await WriteAsync(updated.Value, cancellationToken)).MapError(storeFailed);
        }
        finally
        {
            _denyListLock.Release();
        }
    }

    public Task<Result<IReadOnlyList<ResearchTopic>, ResearchStoreError>> ListTopicsAsync(CancellationToken cancellationToken) =>
        ReadAllAsync<ResearchTopic>(_topicsDirectory, cancellationToken);

    public async Task<Result<Maybe<ResearchTopic>, TError>> UpdateTopicAsync<TError>(
        string topic,
        Func<Maybe<ResearchTopic>, Result<Maybe<ResearchTopic>, TError>> update,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken)
    {
        string topicPath = TopicFilePath(_topicsDirectory, topic);
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            Result<Maybe<ResearchTopic>, ResearchStoreError> current = await ReadDocumentAsync<ResearchTopic>(topicPath, cancellationToken);
            if (current.IsFailure)
            {
                return Result.Failure<Maybe<ResearchTopic>, TError>(storeFailed(current.Error));
            }

            Result<Maybe<ResearchTopic>, TError> updated = update(current.Value);
            if (updated.IsFailure || Equals(updated.Value, current.Value))
            {
                return updated;
            }

            Result<Maybe<ResearchTopic>, ResearchStoreError> written = updated.Value.HasValue
                ? await WriteDocumentAsync(topicPath, updated.Value.Value, cancellationToken).Map(document => Maybe.From(document))
                : Delete(topicPath)
                    .Bind(() => Delete(TopicFilePath(_curationRequestsDirectory, topic)))
                    .Bind(() => Delete(TopicFilePath(_curationFailedDirectory, topic)))
                    .Bind(() => Delete(TopicFilePath(_pendingBatchesDirectory, topic)))
                    .Map(() => Maybe<ResearchTopic>.None);
            return written.MapError(storeFailed);
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public Task<Result<IReadOnlyList<CurationRequest>, ResearchStoreError>> ListCurationRequestsAsync(CancellationToken cancellationToken) =>
        ReadAllAsync<CurationRequest>(_curationRequestsDirectory, cancellationToken);

    public async Task<Result<CurationRequest, ResearchStoreError>> RequestCurationAsync(
        CurationRequest request,
        CancellationToken cancellationToken)
    {
        string requestPath = TopicFilePath(_curationRequestsDirectory, request.Topic);
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            return await ReadDocumentAsync<CurationRequest>(requestPath, cancellationToken)
                .Map(waiting => waiting.HasValue ? waiting.Value.Merge(request) : request)
                .Bind(merged => WriteDocumentAsync(requestPath, merged, cancellationToken));
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public async Task<UnitResult<ResearchStoreError>> CompleteCurationAsync(CurationRequest curated, CancellationToken cancellationToken)
    {
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            return await RemoveRequestUnlessChangedAsync(curated, cancellationToken)
                .Bind(() => Delete(TopicFilePath(_curationFailedDirectory, curated.Topic)));
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public async Task<UnitResult<ResearchStoreError>> FailCurationAsync(FailedCuration failure, CancellationToken cancellationToken)
    {
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            Result<FailedCuration, ResearchStoreError> written = await WriteDocumentAsync(
                TopicFilePath(_curationFailedDirectory, failure.Request.Topic),
                failure,
                cancellationToken);
            return written.IsFailure
                ? written.Error
                : await RemoveRequestUnlessChangedAsync(failure.Request, cancellationToken);
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public async Task<UnitResult<ResearchStoreError>> CancelCurationAsync(string topic, CancellationToken cancellationToken)
    {
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            return Delete(TopicFilePath(_curationRequestsDirectory, topic))
                .Bind(() => Delete(TopicFilePath(_curationFailedDirectory, topic)));
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public Task<Result<IReadOnlyList<FailedCuration>, ResearchStoreError>> ListFailedCurationsAsync(CancellationToken cancellationToken) =>
        ReadAllAsync<FailedCuration>(_curationFailedDirectory, cancellationToken);

    public Task<Result<Maybe<ResearchTopic>, ResearchStoreError>> ReadTopicAsync(string topic, CancellationToken cancellationToken) =>
        ReadDocumentAsync<ResearchTopic>(TopicFilePath(_topicsDirectory, topic), cancellationToken);

    public Task<Result<IReadOnlySet<string>, ResearchStoreError>> ListTopicsInFlightAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlySet<string> topics = new[] { _pendingBatchesDirectory, _awaitingBatchesDirectory }
                .Where(Directory.Exists)
                .SelectMany(directory => Directory.EnumerateFiles(directory, "*.json"))
                .Select(filePath => TopicPaths.FromSlug(Path.GetFileNameWithoutExtension(filePath)))
                .Choose()
                .ToHashSet(StringComparer.Ordinal);
            return Task.FromResult(Result.Success<IReadOnlySet<string>, ResearchStoreError>(topics));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(Result.Failure<IReadOnlySet<string>, ResearchStoreError>(new ResearchStoreError(_pendingBatchesDirectory, ex.Message)));
        }
    }

    public Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListPendingBatchesAsync(CancellationToken cancellationToken) =>
        ReadAllAsync<ResearchBatch>(_pendingBatchesDirectory, cancellationToken);

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> ReadPendingBatchAsync(string topic, CancellationToken cancellationToken) =>
        ReadDocumentAsync<ResearchBatch>(TopicFilePath(_pendingBatchesDirectory, topic), cancellationToken);

    public async Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> WritePendingBatchAsync(
        ResearchBatch batch,
        CancellationToken cancellationToken)
    {
        // Under the topics lock, so a topic pruned while it was being searched never gets an orphaned batch.
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(TopicFilePath(_topicsDirectory, batch.Topic)))
            {
                return Maybe<ResearchBatch>.None;
            }

            return await WriteDocumentAsync(TopicFilePath(_pendingBatchesDirectory, batch.Topic), batch, cancellationToken)
                .Map(written => Maybe.From(written));
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public async Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> UpdatePendingBatchAsync(
        string topic,
        Func<ResearchBatch, ResearchBatch> update,
        CancellationToken cancellationToken)
    {
        // Under the topics lock, so a batch pruned with its topic is never written back.
        string batchPath = TopicFilePath(_pendingBatchesDirectory, topic);
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            Result<Maybe<ResearchBatch>, ResearchStoreError> current = await ReadDocumentAsync<ResearchBatch>(batchPath, cancellationToken);
            if (current.IsFailure || current.Value.HasNoValue)
            {
                return current;
            }

            return await WriteDocumentAsync(batchPath, update(current.Value.Value), cancellationToken)
                .Map(written => Maybe.From(written));
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public async Task<Result<Maybe<AwaitingBatch>, ResearchStoreError>> AwaitBatchAsync(
        string topic,
        string noteFile,
        DateTimeOffset notedAt,
        CancellationToken cancellationToken)
    {
        // The awaiting file is written before the pending one is removed, so a crash between them leaves the batch in
        // both places (resolved as pending again, which writes the same note) rather than in neither.
        string pendingPath = TopicFilePath(_pendingBatchesDirectory, topic);
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            Result<Maybe<ResearchBatch>, ResearchStoreError> pending = await ReadDocumentAsync<ResearchBatch>(pendingPath, cancellationToken);
            if (pending.IsFailure || pending.Value.HasNoValue)
            {
                return pending.IsFailure ? pending.Error : Maybe<AwaitingBatch>.None;
            }

            return await WriteDocumentAsync(
                    TopicFilePath(_awaitingBatchesDirectory, topic),
                    new AwaitingBatch(pending.Value.Value, noteFile, notedAt),
                    cancellationToken)
                .Bind(written => Delete(pendingPath).Map(() => Maybe.From(written)));
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> CompleteBatchAsync(string topic, CancellationToken cancellationToken) =>
        MoveToCompletedAsync<ResearchBatch>(TopicFilePath(_pendingBatchesDirectory, topic), topic, batch => batch, cancellationToken);

    public async Task<Result<IReadOnlyList<AwaitingBatch>, ResearchStoreError>> ListAwaitingBatchesAsync(CancellationToken cancellationToken) =>
        await ReadAllAsync<AwaitingBatch>(_awaitingBatchesDirectory, cancellationToken)
            .Map(IReadOnlyList<AwaitingBatch> (awaiting) => [.. awaiting.Where(batch => batch.Batch is not null && batch.NoteFile is not null)]);

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> CompleteAwaitingBatchAsync(
        string topic,
        IngestionOutcome outcome,
        DateTimeOffset resolvedAt,
        CancellationToken cancellationToken) =>
        MoveToCompletedAsync(
            TopicFilePath(_awaitingBatchesDirectory, topic),
            topic,
            (AwaitingBatch awaiting) => awaiting.Batch with { Outcome = outcome, ResolvedAt = resolvedAt },
            cancellationToken);

    public async Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListTopicBatchesAsync(string topic, CancellationToken cancellationToken)
    {
        try
        {
            // Another topic's slug can start with this one's, so the prefix only narrows the files; the topic decides.
            string completedPrefix = $"{TopicPaths.Slug(topic)}-";
            IEnumerable<string> completed = Directory.Exists(_completedBatchesDirectory)
                ? Directory.EnumerateFiles(_completedBatchesDirectory, $"{completedPrefix}*.json")
                : [];
            IReadOnlyList<ResearchBatch> batches = await ReadBatchesAsync(
                [TopicFilePath(_pendingBatchesDirectory, topic), TopicFilePath(_awaitingBatchesDirectory, topic), .. completed],
                cancellationToken);
            // A crash while a batch moves on leaves it in two folders; the first copy read is the one a mark goes to.
            return Result.Success<IReadOnlyList<ResearchBatch>, ResearchStoreError>(
            [
                .. batches
                    .Where(batch => batch.Topic == topic)
                    .DistinctBy(batch => batch.SearchedAt)
                    .OrderByDescending(batch => batch.SearchedAt)
            ]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(_completedBatchesDirectory, ex.Message);
        }
    }

    public async Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListRecentBatchesAsync(
        DateTimeOffset since,
        CancellationToken cancellationToken)
    {
        try
        {
            IEnumerable<string> inFlight = new[] { _pendingBatchesDirectory, _awaitingBatchesDirectory }
                .Where(Directory.Exists)
                .SelectMany(directory => Directory.EnumerateFiles(directory, "*.json"));
            // The file's own age, as pruning judges it: a completed batch is written when it completes.
            IEnumerable<string> completed = Directory.Exists(_completedBatchesDirectory)
                ? Directory.EnumerateFiles(_completedBatchesDirectory, "*.json")
                    .Where(filePath => File.GetLastWriteTimeUtc(filePath) >= since.UtcDateTime)
                : [];
            return Result.Success<IReadOnlyList<ResearchBatch>, ResearchStoreError>(await ReadBatchesAsync([.. inFlight, .. completed], cancellationToken));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(_completedBatchesDirectory, ex.Message);
        }
    }

    public async Task<Result<Maybe<BatchResult>, TError>> MarkResultAsync<TError>(
        string topic,
        DateTimeOffset searchedAt,
        string url,
        ResultMark? mark,
        Func<BatchResult, UnitResult<TError>> check,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken)
    {
        // Under the topics lock, so a mark never races triage updating the batch or the batch moving on.
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            string pendingPath = TopicFilePath(_pendingBatchesDirectory, topic);
            Result<Maybe<ResearchBatch>, ResearchStoreError> pending = await ReadDocumentAsync<ResearchBatch>(pendingPath, cancellationToken);
            if (pending.IsFailure)
            {
                return StoreFailed(pending.Error);
            }

            if (pending.Value.HasValue && pending.Value.Value.SearchedAt == searchedAt)
            {
                return await MarkAsync(pendingPath, pending.Value.Value, batch => batch, (_, marked) => marked);
            }

            string awaitingPath = TopicFilePath(_awaitingBatchesDirectory, topic);
            Result<Maybe<AwaitingBatch>, ResearchStoreError> awaiting = await ReadDocumentAsync<AwaitingBatch>(awaitingPath, cancellationToken);
            if (awaiting.IsFailure)
            {
                return StoreFailed(awaiting.Error);
            }

            if (awaiting.Value is { HasValue: true, Value.Batch: { } awaitingBatch } && awaitingBatch.SearchedAt == searchedAt)
            {
                return await MarkAsync(awaitingPath, awaiting.Value.Value, waiting => waiting.Batch, (waiting, marked) => waiting with { Batch = marked });
            }

            string completedPath = CompletedFilePath(topic, searchedAt);
            Result<Maybe<ResearchBatch>, ResearchStoreError> completed = await ReadDocumentAsync<ResearchBatch>(completedPath, cancellationToken);
            if (completed.IsFailure || completed.Value.HasNoValue || completed.Value.Value.Topic != topic)
            {
                return completed.IsFailure ? StoreFailed(completed.Error) : Maybe<BatchResult>.None;
            }

            DateTime writtenAt = File.GetLastWriteTimeUtc(completedPath);
            Result<Maybe<BatchResult>, TError> marked = await MarkAsync(completedPath, completed.Value.Value, batch => batch, (_, batch) => batch);
            if (marked.IsSuccess && marked.Value.HasValue)
            {
                KeepAge(completedPath, writtenAt);
            }

            return marked;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return StoreFailed(new ResearchStoreError(_completedBatchesDirectory, ex.Message));
        }
        finally
        {
            _topicsLock.Release();
        }

        Result<Maybe<BatchResult>, TError> StoreFailed(ResearchStoreError error) =>
            Result.Failure<Maybe<BatchResult>, TError>(storeFailed(error));

        async Task<Result<Maybe<BatchResult>, TError>> MarkAsync<TDocument>(
            string filePath,
            TDocument document,
            Func<TDocument, ResearchBatch> batchOf,
            Func<TDocument, ResearchBatch, TDocument> withBatch)
        {
            ResearchBatch batch = batchOf(document);
            BatchResult? result = batch.Results.FirstOrDefault(candidate => candidate.Url == url);
            if (result is null)
            {
                return Maybe<BatchResult>.None;
            }

            UnitResult<TError> allowed = check(result);
            if (allowed.IsFailure)
            {
                return Result.Failure<Maybe<BatchResult>, TError>(allowed.Error);
            }

            BatchResult marked = result with { Mark = mark };
            ResearchBatch changed = batch with
            {
                Results = [.. batch.Results.Select(candidate => ReferenceEquals(candidate, result) ? marked : candidate)]
            };
            return (await WriteDocumentAsync(filePath, withBatch(document, changed), cancellationToken))
                .Map(_ => Maybe.From(marked))
                .MapError(storeFailed);
        }
    }

    public async Task<Result<int, ResearchStoreError>> PruneCompletedBatchesAsync(DateTimeOffset olderThan, CancellationToken cancellationToken)
    {
        // Under the topics lock, so a batch being completed is never pruned half-written.
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            if (!Directory.Exists(_completedBatchesDirectory))
            {
                return 0;
            }

            int pruned = 0;
            foreach (string filePath in Directory.EnumerateFiles(_completedBatchesDirectory, "*.json"))
            {
                // The file's own age, not the batch's search time: a batch may wait days for its outcome.
                if (File.GetLastWriteTimeUtc(filePath) >= olderThan.UtcDateTime)
                {
                    continue;
                }

                UnitResult<ResearchStoreError> deleted = Delete(filePath);
                if (deleted.IsFailure)
                {
                    return deleted.Error;
                }

                pruned++;
            }

            return pruned;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(_completedBatchesDirectory, ex.Message);
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    /// <summary>A corrupt list is an error rather than none, so blocked domains are never fetched by mistake.</summary>
    public async Task<Result<BlockedDomains, ResearchStoreError>> ReadBlockedDomainsAsync(CancellationToken cancellationToken) =>
        await ReadDocumentAsync<BlockedDomains>(_blockedDomainsPath, cancellationToken)
            .Bind(read => read.HasValue && read.Value.Blocked is null
                ? Result.Failure<BlockedDomains, ResearchStoreError>(new ResearchStoreError(_blockedDomainsPath, "the domain list has no blocked array."))
                : Result.Success<BlockedDomains, ResearchStoreError>(read.GetValueOrDefault(BlockedDomains.None)));

    /// <summary>
    /// Writes a pending or awaiting batch, without its search engines' text, to the completed folder and removes it from
    /// where it was. The completed file is written before the source is removed, so a crash between them leaves the batch
    /// in both places rather than neither.
    /// </summary>
    private async Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> MoveToCompletedAsync<TSource>(
        string sourcePath,
        string topic,
        Func<TSource, ResearchBatch> batchOf,
        CancellationToken cancellationToken)
        where TSource : class
    {
        await _topicsLock.WaitAsync(cancellationToken);
        try
        {
            Result<Maybe<TSource>, ResearchStoreError> source = await ReadDocumentAsync<TSource>(sourcePath, cancellationToken);
            if (source.IsFailure || source.Value.HasNoValue)
            {
                return source.IsFailure ? source.Error : Maybe<ResearchBatch>.None;
            }

            // Search engines' text is stripped at the move itself, so no completed batch ever holds it.
            ResearchBatch batch = batchOf(source.Value.Value).WithoutSearchText();
            return await WriteDocumentAsync(CompletedFilePath(topic, batch.SearchedAt), batch, cancellationToken)
                .Bind(written => Delete(sourcePath).Map(() => Maybe.From(written)));
        }
        finally
        {
            _topicsLock.Release();
        }
    }

    /// <summary>Called under the topics lock, so no request can be merged between the read and the delete.</summary>
    private async Task<UnitResult<ResearchStoreError>> RemoveRequestUnlessChangedAsync(CurationRequest handled, CancellationToken cancellationToken)
    {
        string requestPath = TopicFilePath(_curationRequestsDirectory, handled.Topic);
        Result<Maybe<CurationRequest>, ResearchStoreError> waiting = await ReadDocumentAsync<CurationRequest>(requestPath, cancellationToken);
        if (waiting.IsFailure)
        {
            return waiting.Error;
        }

        return waiting.Value.HasValue && waiting.Value.Value.IsSameAs(handled)
            ? Delete(requestPath)
            : UnitResult.Success<ResearchStoreError>();
    }

    private static string TopicFilePath(string directory, string topic) =>
        Path.Combine(directory, $"{TopicPaths.Slug(topic)}.json");

    /// <summary>
    /// Pruning goes by a completed batch's file age, so a mark gives the file back the age it had. The mark is already
    /// written, so failing to (a scanner holding the file) only delays pruning and is not worth failing the mark for.
    /// </summary>
    private static void KeepAge(string filePath, DateTime writtenAt)
    {
        try
        {
            File.SetLastWriteTimeUtc(filePath, writtenAt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The batch is pruned a little later than it would have been.
        }
    }

    private string CompletedFilePath(string topic, DateTimeOffset searchedAt) =>
        Path.Combine(_completedBatchesDirectory, $"{TopicPaths.Slug(topic)}-{searchedAt.UtcDateTime:yyyyMMdd-HHmmss}.json");

    /// <summary>
    /// The batches in <paramref name="filePaths"/>, pending or completed ones as they are and awaiting ones unwrapped,
    /// skipping any file that is missing, being replaced or corrupt.
    /// </summary>
    private static async Task<IReadOnlyList<ResearchBatch>> ReadBatchesAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken)
    {
        List<ResearchBatch> batches = [];
        foreach (string filePath in filePaths)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(filePath, cancellationToken));
                ResearchBatch? batch = document.RootElement.TryGetProperty("batch", out JsonElement awaiting)
                    ? awaiting.Deserialize<ResearchBatch>(JsonFileStore.Options)
                    : document.RootElement.Deserialize<ResearchBatch>(JsonFileStore.Options);
                if (batch is { Topic: not null, Results: not null })
                {
                    batches.Add(batch);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // A batch that is gone, being replaced or corrupt is skipped rather than failing the whole listing.
            }
        }

        return batches;
    }

    /// <summary>
    /// A corrupt deny-list is an error rather than an empty list: reading it as empty would let denied names into
    /// queries, and the next change would overwrite every entry.
    /// </summary>
    private async Task<Result<DenyList, ResearchStoreError>> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            DenyList? denyList = await JsonFileStore.ReadAsync<DenyList>(_denyListPath, cancellationToken);
            return denyList switch
            {
                null => DenyList.Empty,
                { Entries: null } => new ResearchStoreError(_denyListPath, "the deny-list has no entries array."),
                _ => denyList
            };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(_denyListPath, ex.Message);
        }
    }

    private async Task<Result<DenyList, ResearchStoreError>> WriteAsync(DenyList denyList, CancellationToken cancellationToken) =>
        await WriteDocumentAsync(_denyListPath, denyList, cancellationToken);

    private static async Task<Result<IReadOnlyList<T>, ResearchStoreError>> ReadAllAsync<T>(
        string directory,
        CancellationToken cancellationToken)
    {
        try
        {
            return Directory.Exists(directory)
                ? Result.Success<IReadOnlyList<T>, ResearchStoreError>(await JsonFileStore.ReadAllAsync<T>(directory, cancellationToken))
                : Result.Success<IReadOnlyList<T>, ResearchStoreError>([]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(directory, ex.Message);
        }
    }

    /// <summary>A document that cannot be read is an error, so an update never overwrites state it could not see.</summary>
    private static async Task<Result<Maybe<T>, ResearchStoreError>> ReadDocumentAsync<T>(string filePath, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return Maybe.From(await JsonFileStore.ReadAsync<T>(filePath, cancellationToken));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(filePath, ex.Message);
        }
    }

    private static async Task<Result<T, ResearchStoreError>> WriteDocumentAsync<T>(string filePath, T document, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await JsonFileStore.WriteAsync(filePath, document, cancellationToken);
            return document;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(filePath, ex.Message);
        }
    }

    private static UnitResult<ResearchStoreError> Delete(string filePath)
    {
        try
        {
            // File.Delete ignores a missing file but not a missing folder, and the curation folders may not exist yet.
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }

            return UnitResult.Success<ResearchStoreError>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ResearchStoreError(filePath, ex.Message);
        }
    }
}
