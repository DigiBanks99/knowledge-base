using KnowledgeBase.Agent.Research.Errors;
using KnowledgeBase.Agent.Research.Models;

namespace KnowledgeBase.Agent.Research;

/// <summary>The research state kept under the <c>research/</c> directory of the wiki root.</summary>
/// <remarks>
/// A method that takes an update or check fails with the caller's own error type, <c>TError</c>, so a
/// handler's error union can say exactly what it refuses with. <c>storeFailed</c> turns the store's own failure into
/// that type; for a union with a <see cref="ResearchStoreError"/> case it is <c>error =&gt; error</c>.
/// </remarks>
internal interface IResearchStore
{
    /// <summary>The deny-list, or an empty one when none has been written yet.</summary>
    Task<Result<DenyList, ResearchStoreError>> ReadDenyListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads, changes and writes the deny-list as one step, so concurrent changes (a fact document being recorded while
    /// the author toggles an entry) never lose each other. Nothing is written when <paramref name="update"/> fails.
    /// </summary>
    Task<Result<DenyList, TError>> UpdateDenyListAsync<TError>(
        Func<DenyList, Result<DenyList, TError>> update,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken);

    /// <summary>Every topic with research state, skipping any whose file cannot be read.</summary>
    Task<Result<IReadOnlyList<ResearchTopic>, ResearchStoreError>> ListTopicsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads, changes and writes a topic's state as one step. <paramref name="update"/> receives the current state
    /// (none for an unknown topic) and returns the new one; returning none prunes the topic, including any curation
    /// request waiting for it or failed. Nothing is written when <paramref name="update"/> fails.
    /// </summary>
    /// <param name="topic">The topic's wiki path, such as <c>projects/foo</c>.</param>
    Task<Result<Maybe<ResearchTopic>, TError>> UpdateTopicAsync<TError>(
        string topic,
        Func<Maybe<ResearchTopic>, Result<Maybe<ResearchTopic>, TError>> update,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken);

    /// <summary>The curation requests waiting for the Pleb.</summary>
    Task<Result<IReadOnlyList<CurationRequest>, ResearchStoreError>> ListCurationRequestsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Queues a curation request for a topic, merging it into one already waiting for the same topic, so a burst of
    /// changes becomes one curation. Returns the request as it now waits.
    /// </summary>
    Task<Result<CurationRequest, ResearchStoreError>> RequestCurationAsync(CurationRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Removes a curated request and any earlier failure of its topic. A request that changed while it was being
    /// curated (the topic changed again) stays waiting, so the newer changes are curated too.
    /// </summary>
    Task<UnitResult<ResearchStoreError>> CompleteCurationAsync(CurationRequest curated, CancellationToken cancellationToken);

    /// <summary>
    /// Records a curation that failed in the failed folder and removes its request, unless the request changed while
    /// it was being curated, in which case the newer request stays waiting.
    /// </summary>
    Task<UnitResult<ResearchStoreError>> FailCurationAsync(FailedCuration failure, CancellationToken cancellationToken);

    /// <summary>
    /// Drops any curation request waiting for the topic and any failure recorded for it, for a topic whose brief and
    /// queries the author set by hand.
    /// </summary>
    Task<UnitResult<ResearchStoreError>> CancelCurationAsync(string topic, CancellationToken cancellationToken);

    /// <summary>The curations that failed, at most one per topic.</summary>
    Task<Result<IReadOnlyList<FailedCuration>, ResearchStoreError>> ListFailedCurationsAsync(CancellationToken cancellationToken);

    /// <summary>A topic's state, or none for an unknown topic.</summary>
    Task<Result<Maybe<ResearchTopic>, ResearchStoreError>> ReadTopicAsync(string topic, CancellationToken cancellationToken);

    /// <summary>
    /// The topics with a batch in flight, waiting for triage or awaiting ingestion, from the batch files' names, so a
    /// batch that cannot be read still counts as in flight.
    /// </summary>
    Task<Result<IReadOnlySet<string>, ResearchStoreError>> ListTopicsInFlightAsync(CancellationToken cancellationToken);

    /// <summary>The batches waiting for triage, at most one per topic, skipping any that cannot be read.</summary>
    Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListPendingBatchesAsync(CancellationToken cancellationToken);

    /// <summary>The topic's batch waiting for triage, or none.</summary>
    Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> ReadPendingBatchAsync(string topic, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a search's batch for triage, unless the topic has been pruned meanwhile, in which case nothing is
    /// written and none is returned.
    /// </summary>
    Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> WritePendingBatchAsync(ResearchBatch batch, CancellationToken cancellationToken);

    /// <summary>
    /// Reads, changes and writes the topic's pending batch as one step, so each fetched page is kept as soon as it is
    /// fetched. None, with nothing written, when the topic has no pending batch (it was pruned meanwhile).
    /// </summary>
    Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> UpdatePendingBatchAsync(
        string topic,
        Func<ResearchBatch, ResearchBatch> update,
        CancellationToken cancellationToken);

    /// <summary>
    /// Moves the topic's pending batch to awaiting, recording the note its kept results were written to. None, with
    /// nothing moved, when the topic has no pending batch (it was pruned meanwhile).
    /// </summary>
    Task<Result<Maybe<AwaitingBatch>, ResearchStoreError>> AwaitBatchAsync(
        string topic,
        string noteFile,
        DateTimeOffset notedAt,
        CancellationToken cancellationToken);

    /// <summary>
    /// Moves the topic's pending batch to completed, for a batch with nothing kept. None, with nothing moved, when the
    /// topic has no pending batch. Like every completed batch, it keeps no search engine's snippet or title.
    /// </summary>
    Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> CompleteBatchAsync(string topic, CancellationToken cancellationToken);

    /// <summary>The batches awaiting the ThreadWeaver's outcome, at most one per topic, skipping any that cannot be read.</summary>
    Task<Result<IReadOnlyList<AwaitingBatch>, ResearchStoreError>> ListAwaitingBatchesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Moves the topic's awaiting batch to completed with its outcome, so the filing rate can be read later. None, with
    /// nothing moved, when the topic has no awaiting batch. Like every completed batch, it keeps no search engine's
    /// snippet or title.
    /// </summary>
    Task<Result<Maybe<ResearchBatch>, ResearchStoreError>> CompleteAwaitingBatchAsync(
        string topic,
        IngestionOutcome outcome,
        DateTimeOffset resolvedAt,
        CancellationToken cancellationToken);

    /// <summary>
    /// The topic's batches, pending, awaiting and completed (until pruned), newest search first, skipping any that
    /// cannot be read.
    /// </summary>
    Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListTopicBatchesAsync(string topic, CancellationToken cancellationToken);

    /// <summary>
    /// Every topic's pending and awaiting batch, and the completed batches written since <paramref name="since"/>,
    /// skipping any that cannot be read.
    /// </summary>
    Task<Result<IReadOnlyList<ResearchBatch>, ResearchStoreError>> ListRecentBatchesAsync(DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>
    /// Sets or clears the author's mark on one result of the topic's batch searched at <paramref name="searchedAt"/>,
    /// wherever the batch now is, and nothing else. A completed batch keeps its age, so marking it never delays its
    /// pruning. None, with nothing written, when there is no such batch or result; <paramref name="check"/>'s error, with
    /// nothing written, when it refuses the result as it is when marked.
    /// </summary>
    Task<Result<Maybe<BatchResult>, TError>> MarkResultAsync<TError>(
        string topic,
        DateTimeOffset searchedAt,
        string url,
        ResultMark? mark,
        Func<BatchResult, UnitResult<TError>> check,
        Func<ResearchStoreError, TError> storeFailed,
        CancellationToken cancellationToken);

    /// <summary>Deletes the completed batches written before <paramref name="olderThan"/>, and says how many.</summary>
    Task<Result<int, ResearchStoreError>> PruneCompletedBatchesAsync(DateTimeOffset olderThan, CancellationToken cancellationToken);

    /// <summary>The domains the author blocked, or none when none have been written yet.</summary>
    Task<Result<BlockedDomains, ResearchStoreError>> ReadBlockedDomainsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The store's updates for background work, whose failures are only logged and so are any <see cref="Error"/>.
/// </summary>
internal static class ResearchStoreExtensions
{
    extension(IResearchStore store)
    {
        public Task<Result<DenyList, Error>> UpdateDenyListAsync(
            Func<DenyList, Result<DenyList, Error>> update,
            CancellationToken cancellationToken) =>
            store.UpdateDenyListAsync(update, Error (error) => error, cancellationToken);

        public Task<Result<Maybe<ResearchTopic>, Error>> UpdateTopicAsync(
            string topic,
            Func<Maybe<ResearchTopic>, Result<Maybe<ResearchTopic>, Error>> update,
            CancellationToken cancellationToken) =>
            store.UpdateTopicAsync(topic, update, Error (error) => error, cancellationToken);
    }
}
