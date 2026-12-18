using KnowledgeBase.Agent.Research;
using KnowledgeBase.Agent.Research.Errors;
using KnowledgeBase.Agent.Research.Models;

namespace KnowledgeBase.Agent.Tests.Research;

/// <summary>
/// An <see cref="IResearchStore"/> substitute that holds research state in memory, applying updates as the real store
/// does. It forwards to an <see cref="InMemoryResearchStore"/>, so a test can still check calls with
/// <c>Received</c> or override one with <c>Returns</c>.
/// </summary>
internal static class FakeResearchStore
{
    public static IResearchStore Holding(DenyList initial, out Func<DenyList> current)
    {
        ResearchTopics topics = new() { DenyList = initial };
        current = () => topics.DenyList;
        return Holding(topics);
    }

    public static IResearchStore Holding(ResearchTopics topics) =>
        Substitute.ForTypeForwardingTo<IResearchStore, InMemoryResearchStore>(topics);
}

/// <summary>An <see cref="IResearchStore"/> over a <see cref="ResearchTopics"/>, which never fails on its own.</summary>
internal sealed class InMemoryResearchStore(ResearchTopics topics) : IResearchStore
{
    public Task<Result<DenyList, ResearchStoreError>> ReadDenyListAsync(CancellationToken cancellationToken) =>
        Succeed(topics.DenyList);

    public Task<Result<DenyList, TError>> UpdateDenyListAsync<TError>(
        Func<DenyList, Result<DenyList, TError>> update,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken)
    {
        Result<DenyList, TError> updated = update(topics.DenyList);
        if (updated.IsSuccess)
        {
            topics.DenyList = updated.Value;
        }

        return Task.FromResult(updated);
    }

    public Task<Result<IReadOnlyList<ResearchTopic>, ResearchStoreError>> ListTopicsAsync(CancellationToken cancellationToken) =>
        Succeed<IReadOnlyList<ResearchTopic>>([.. topics.Topics.Values]);

    public Task<Result<Maybe<ResearchTopic>, TError>> UpdateTopicAsync<TError>(
        string topic,
        Func<Maybe<ResearchTopic>, Result<Maybe<ResearchTopic>, TError>> update,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken)
    {
        Result<Maybe<ResearchTopic>, TError> updated = update(Maybe.From(topics.Topics.GetValueOrDefault(topic)));
        if (updated.IsSuccess && updated.Value.HasValue)
        {
            topics.Topics[topic] = updated.Value.Value;
        }
        else if (updated.IsSuccess)
        {
            topics.Topics.Remove(topic);
            topics.CurationRequests.Remove(topic);
            topics.FailedCurations.Remove(topic);
            topics.PendingBatches.Remove(topic);
            topics.AwaitingBatches.Remove(topic);
        }

        return Task.FromResult(updated);
    }

    public Task<Result<IReadOnlyList<CurationRequest>, ResearchStoreError>> ListCurationRequestsAsync(CancellationToken cancellationToken) =>
        Succeed<IReadOnlyList<CurationRequest>>([.. topics.CurationRequests.Values]);

    public Task<Result<CurationRequest, ResearchStoreError>> RequestCurationAsync(CurationRequest request, CancellationToken cancellationToken)
    {
        CurationRequest merged = topics.CurationRequests.TryGetValue(request.Topic, out CurationRequest? waiting)
            ? waiting.Merge(request)
            : request;
        topics.CurationRequests[request.Topic] = merged;
        return Succeed(merged);
    }

    public Task<UnitResult<ResearchStoreError>> CompleteCurationAsync(CurationRequest curated, CancellationToken cancellationToken)
    {
        RemoveUnlessChanged(curated);
        topics.FailedCurations.Remove(curated.Topic);
        return Done();
    }

    public Task<UnitResult<ResearchStoreError>> FailCurationAsync(FailedCuration failure, CancellationToken cancellationToken)
    {
        topics.FailedCurations[failure.Request.Topic] = failure;
        RemoveUnlessChanged(failure.Request);
        return Done();
    }

    public Task<UnitResult<ResearchStoreError>> CancelCurationAsync(string topic, CancellationToken cancellationToken)
    {
        topics.CurationRequests.Remove(topic);
        topics.FailedCurations.Remove(topic);
        return Done();
    }

    public Task<Result<IReadOnlyList<FailedCuration>, ResearchStoreError>> ListFailedCurationsAsync(CancellationToken cancellationToken) =>
        Succeed<IReadOnlyList<FailedCuration>>([.. topics.FailedCurations.Values]);

    public Task<Result<Maybe<ResearchTopic>, ResearchStoreError>> ReadTopicAsync(string topic, CancellationToken cancellationToken) =>
        Succeed(Maybe.From(topics.Topics.GetValueOrDefault(topic)));

    public Task<Result<IReadOnlySet<string>, ResearchStoreError>> ListTopicsInFlightAsync(CancellationToken cancellationToken) =>
        Succeed<IReadOnlySet<string>>(topics.PendingBatches.Keys.Concat(topics.AwaitingBatches.Keys).ToHashSet(StringComparer.Ordinal));

    public Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListPendingBatchesAsync(CancellationToken cancellationToken) =>
        Succeed<IReadOnlyList<ResearchBatch>>([.. topics.PendingBatches.Values]);

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> ReadPendingBatchAsync(string topic, CancellationToken cancellationToken) =>
        Succeed(Maybe.From(topics.PendingBatches.GetValueOrDefault(topic)));

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> WritePendingBatchAsync(ResearchBatch batch, CancellationToken cancellationToken)
    {
        if (!topics.Topics.ContainsKey(batch.Topic))
        {
            return Succeed(Maybe<ResearchBatch>.None);
        }

        topics.PendingBatches[batch.Topic] = batch;
        return Succeed(Maybe.From(batch));
    }

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> UpdatePendingBatchAsync(
        string topic,
        Func<ResearchBatch, ResearchBatch> update,
        CancellationToken cancellationToken)
    {
        if (!topics.PendingBatches.TryGetValue(topic, out ResearchBatch? batch))
        {
            return Succeed(Maybe<ResearchBatch>.None);
        }

        ResearchBatch updated = update(batch);
        topics.PendingBatches[topic] = updated;
        return Succeed(Maybe.From(updated));
    }

    public Task<Result<Maybe<AwaitingBatch>, ResearchStoreError>> AwaitBatchAsync(
        string topic,
        string noteFile,
        DateTimeOffset notedAt,
        CancellationToken cancellationToken)
    {
        if (!topics.PendingBatches.Remove(topic, out ResearchBatch? batch))
        {
            return Succeed(Maybe<AwaitingBatch>.None);
        }

        AwaitingBatch awaiting = new(batch, noteFile, notedAt);
        topics.AwaitingBatches[topic] = awaiting;
        return Succeed(Maybe.From(awaiting));
    }

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> CompleteBatchAsync(string topic, CancellationToken cancellationToken)
    {
        if (!topics.PendingBatches.Remove(topic, out ResearchBatch? batch))
        {
            return Succeed(Maybe<ResearchBatch>.None);
        }

        topics.CompletedBatches.Add(batch);
        return Succeed(Maybe.From(batch));
    }

    public Task<Result<IReadOnlyList<AwaitingBatch>, ResearchStoreError>> ListAwaitingBatchesAsync(CancellationToken cancellationToken) =>
        Succeed<IReadOnlyList<AwaitingBatch>>([.. topics.AwaitingBatches.Values]);

    public Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> CompleteAwaitingBatchAsync(
        string topic,
        IngestionOutcome outcome,
        DateTimeOffset resolvedAt,
        CancellationToken cancellationToken)
    {
        if (!topics.AwaitingBatches.Remove(topic, out AwaitingBatch? awaiting))
        {
            return Succeed(Maybe<ResearchBatch>.None);
        }

        ResearchBatch completed = awaiting.Batch with { Outcome = outcome, ResolvedAt = resolvedAt };
        topics.CompletedBatches.Add(completed);
        return Succeed(Maybe.From(completed));
    }

    public Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListTopicBatchesAsync(string topic, CancellationToken cancellationToken) =>
        Succeed<IReadOnlyList<ResearchBatch>>(
            [.. topics.AllBatches().Where(batch => batch.Topic == topic).OrderByDescending(batch => batch.SearchedAt)]);

    // The fake has no file ages, so a completed batch counts as written when it was resolved, or else searched.
    public Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListRecentBatchesAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        Succeed<IReadOnlyList<ResearchBatch>>(
        [
            .. topics.PendingBatches.Values,
            .. topics.AwaitingBatches.Values.Select(awaiting => awaiting.Batch),
            .. topics.CompletedBatches.Where(batch => (batch.ResolvedAt ?? batch.SearchedAt) >= since)
        ]);

    public Task<Result<Maybe<BatchResult>, TError>> MarkResultAsync<TError>(
        string topic,
        DateTimeOffset searchedAt,
        string url,
        ResultMark? mark,
        Func<BatchResult, UnitResult<TError>> check,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken)
    {
        if (topics.PendingBatches.TryGetValue(topic, out ResearchBatch? pending) && pending.SearchedAt == searchedAt)
        {
            return Task.FromResult(Marked(pending, changed => topics.PendingBatches[topic] = changed));
        }

        if (topics.AwaitingBatches.TryGetValue(topic, out AwaitingBatch? awaiting) && awaiting.Batch.SearchedAt == searchedAt)
        {
            return Task.FromResult(Marked(awaiting.Batch, changed => topics.AwaitingBatches[topic] = awaiting with { Batch = changed }));
        }

        int index = topics.CompletedBatches.FindIndex(batch => batch.Topic == topic && batch.SearchedAt == searchedAt);
        return Task.FromResult(index < 0
            ? Result.Success<Maybe<BatchResult>, TError>(Maybe<BatchResult>.None)
            : Marked(topics.CompletedBatches[index], changed => topics.CompletedBatches[index] = changed));

        Result<Maybe<BatchResult>, TError> Marked(ResearchBatch batch, Action<ResearchBatch> write)
        {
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
            write(batch with { Results = [.. batch.Results.Select(candidate => ReferenceEquals(candidate, result) ? marked : candidate)] });
            return Maybe.From(marked);
        }
    }

    public Task<Result<int, ResearchStoreError>> PruneCompletedBatchesAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        Succeed(0);

    public Task<Result<BlockedDomains, ResearchStoreError>> ReadBlockedDomainsAsync(CancellationToken cancellationToken) =>
        Succeed(topics.BlockedDomains);

    private static Task<Result<T, ResearchStoreError>> Succeed<T>(T value) =>
        Task.FromResult(Result.Success<T, ResearchStoreError>(value));

    private static Task<UnitResult<ResearchStoreError>> Done() => Task.FromResult(UnitResult.Success<ResearchStoreError>());

    private void RemoveUnlessChanged(CurationRequest handled)
    {
        if (topics.CurationRequests.TryGetValue(handled.Topic, out CurationRequest? waiting) && waiting.IsSameAs(handled))
        {
            topics.CurationRequests.Remove(handled.Topic);
        }
    }
}

/// <summary>
/// The topics, curation requests, batches, deny-list and blocked domains a <see cref="FakeResearchStore"/>
/// holds, keyed by topic.
/// </summary>
internal sealed class ResearchTopics
{
    public Dictionary<string, ResearchTopic> Topics { get; } = [];
    public Dictionary<string, CurationRequest> CurationRequests { get; } = [];
    public Dictionary<string, FailedCuration> FailedCurations { get; } = [];
    public DenyList DenyList { get; set; } = DenyList.Empty;
    public Dictionary<string, ResearchBatch> PendingBatches { get; } = [];
    public Dictionary<string, AwaitingBatch> AwaitingBatches { get; } = [];
    public List<ResearchBatch> CompletedBatches { get; } = [];
    public BlockedDomains BlockedDomains { get; set; } = BlockedDomains.None;

    public IEnumerable<ResearchBatch> AllBatches() =>
        [.. PendingBatches.Values, .. AwaitingBatches.Values.Select(awaiting => awaiting.Batch), .. CompletedBatches];
}
