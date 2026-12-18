using System.Collections.Concurrent;

using KnowledgeBase.Agent.Research.Errors;
using KnowledgeBase.Agent.Research.Models;
using KnowledgeBase.Agent.Runs.Models;

namespace KnowledgeBase.Agent.Research.Search;

/// <summary>What one search of a topic found.</summary>
/// <param name="Found">How many results the sources returned.</param>
/// <param name="Kept">How many survived the filters and wait in the topic's batch.</param>
public sealed record TopicSearchOutcome(string Topic, int Found, int Kept);

/// <summary>
/// What searching a topic can fail with: refused as it stands, a source that could not be searched (or, as an
/// <see cref="AggregateError"/> of them, every source), or the store.
/// </summary>
internal union TopicSearchFailure(
    TopicBeingSearchedError,
    TopicNotFoundError,
    TopicMutedError,
    TopicNeedsReviewError,
    TopicNotCuratedError,
    BatchInFlightError,
    SearchSourceError,
    AggregateError,
    ResearchStoreError);

/// <summary>
/// Searches one topic: every query against every configured source, the results filtered, the kept ones written as
/// the topic's pending batch and the topic marked searched. Plain code, no model. Every search that runs is recorded
/// as a run, whether it kept something, nothing or failed, so the topic's history shows research happening.
/// </summary>
internal sealed class TopicSearch(
    ILogger<TopicSearch> logger,
    IResearchStore store,
    IEnumerable<ISearchSource> sources,
    ISearchRunLog searchRunLog,
    TimeProvider timeProvider)
{
    // A topic is searched by one caller at a time, so the cycle and the author's "research now" never both write its
    // batch. Other topics are not held up, so "research now" answers while a cycle runs.
    private readonly ConcurrentDictionary<string, byte> _searching = new(StringComparer.Ordinal);

    /// <summary>
    /// The topic's state is read afresh, so a topic muted, pruned or searched since it was chosen is refused rather
    /// than searched again. A refused search sends nothing anywhere, so it is not recorded.
    /// </summary>
    public async Task<Result<TopicSearchOutcome, TopicSearchFailure>> SearchAsync(
        string topic,
        SearchStart start,
        CancellationToken cancellationToken)
    {
        if (!_searching.TryAdd(topic, 0))
        {
            return (TopicSearchFailure)new TopicBeingSearchedError(topic);
        }

        try
        {
            return await store
                .ReadTopicAsync(topic, cancellationToken)
                .MapError(TopicSearchFailure (error) => error)
                .Bind(current => current.ToResult<ResearchTopic, TopicSearchFailure>(new TopicNotFoundError(topic)))
                .Ensure(current => !current.Muted, TopicSearchFailure (current) => new TopicMutedError(current.Path))
                .Ensure(current => !current.NeedsReview, TopicSearchFailure (current) => new TopicNeedsReviewError(current.Path))
                .Ensure(current => current.Queries.Count > 0, TopicSearchFailure (current) => new TopicNotCuratedError(current.Path))
                .Bind(async current => await store
                    .ListTopicsInFlightAsync(cancellationToken)
                    .MapError(TopicSearchFailure (error) => error)
                    .Ensure(inFlight => !inFlight.Contains(current.Path), TopicSearchFailure (_) => new BatchInFlightError(current.Path))
                    .Map(_ => current))
                .Bind(async current => await store
                    .ReadBlockedDomainsAsync(cancellationToken)
                    .MapError(TopicSearchFailure (error) => error)
                    .Bind(blocked => SearchAndRecordAsync(current, blocked, start, cancellationToken)));
        }
        finally
        {
            _searching.TryRemove(topic, out _);
        }
    }

    private async Task<Result<TopicSearchOutcome, TopicSearchFailure>> SearchAndRecordAsync(
        ResearchTopic topic,
        BlockedDomains blockedDomains,
        SearchStart start,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        string runId = SearchRuns.NewId(now);
        IReadOnlyList<SourceCall> calls = await AskAsync(topic, topic.LastSearchedAt ?? now - ResultFilter.FirstSearchWindow, cancellationToken);
        SearchAttempt attempt = await SearchAsync(topic, blockedDomains, start, calls, runId, now, cancellationToken);

        DateTimeOffset completedAt = timeProvider.GetUtcNow();
        AgentRun run = attempt is { Outcome.IsSuccess: true, Filtered: { } filtered }
            ? SearchRuns.Searched(runId, topic.Path, start, now, completedAt, calls, filtered)
            : SearchRuns.Failed(runId, topic.Path, start, now, completedAt, calls, attempt.Filtered, attempt.BatchWritten, attempt.Outcome.Error.Error);
        // By now the search is done and stored; a request cancelled meanwhile must not leave it unrecorded.
        await searchRunLog.RecordAsync(run, CancellationToken.None);
        return attempt.Outcome;
    }

    /// <summary>
    /// The search itself. Once the filters have run, the search is recorded as running before its batch is written, so
    /// the batch never names a run that does not exist and a fetch can add to it at once.
    /// </summary>
    private async Task<SearchAttempt> SearchAsync(
        ResearchTopic topic,
        BlockedDomains blockedDomains,
        SearchStart start,
        IReadOnlyList<SourceCall> calls,
        string runId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        Result<bool, TopicSearchFailure> complete = Completeness(topic, calls);
        if (complete.IsFailure)
        {
            return new SearchAttempt(complete.Error, null, false);
        }

        (string Query, SearchResult Result)[] found =
        [
            .. calls
                .Where(call => call.Answer.IsSuccess)
                .SelectMany(call => call.Answer.Value.Results.Select(result => (call.Query, result)))
        ];
        FilteredResults filtered = ResultFilter.Apply(found, topic, blockedDomains, now);
        TopicSearchOutcome outcome = new(topic.Path, found.Length, filtered.Kept.Count);

        // The batch is written before the topic is marked searched: a restart in between leaves a batch waiting, never
        // results recorded as seen with nowhere to be judged.
        if (filtered.Kept.Count > 0)
        {
            await searchRunLog.RecordAsync(SearchRuns.Running(runId, topic.Path, start, now, calls), cancellationToken);
            Result<Maybe<ResearchBatch>, ResearchStoreError> written = await store.WritePendingBatchAsync(
                new ResearchBatch(topic.Path, now, filtered.Kept, runId),
                cancellationToken);
            if (written.IsFailure)
            {
                return new SearchAttempt((TopicSearchFailure)written.Error, filtered, false);
            }

            if (written.Value.HasNoValue)
            {
                return new SearchAttempt((TopicSearchFailure)new TopicNotFoundError(topic.Path), filtered, false);
            }
        }

        // A search some sources failed is not counted as one: the next still asks them for everything since the last
        // complete search, while what was seen this time is still skipped.
        Result<TopicSearchOutcome, TopicSearchFailure> searched = await store
            .UpdateTopicAsync<TopicSearchFailure>(
                topic.Path,
                current => current.HasValue
                    ? Maybe.From(complete.Value ? current.Value.Searched(now, filtered.Seen) : current.Value.Saw(now, filtered.Seen))
                    : (TopicSearchFailure)new TopicNotFoundError(topic.Path),
                error => error,
                cancellationToken)
            .Map(_ => outcome)
            .Tap(result => logger.TopicSearched(
                result.Topic,
                result.Found,
                DescribeSources(calls),
                filtered.Blocked,
                filtered.AlreadySeen,
                filtered.TooOld,
                result.Kept));
        return new SearchAttempt(searched, filtered, filtered.Kept.Count > 0);
    }

    /// <summary>What each source returned, so a search that kept nothing shows whether a source found nothing or its results were filtered.</summary>
    private static string DescribeSources(IReadOnlyList<SourceCall> calls) =>
        string.Join(
            "; ",
            calls.GroupBy(call => call.Source).Select(group =>
                $"{group.Key}: {group.Sum(call => call.Answer.IsSuccess ? call.Answer.Value.Results.Count : 0)} results from {group.Count(call => call.Answer.IsSuccess)} of {group.Count()} queries"));

    /// <summary>Every query goes to every configured source at once, in query order.</summary>
    private async Task<IReadOnlyList<SourceCall>> AskAsync(ResearchTopic topic, DateTimeOffset since, CancellationToken cancellationToken)
    {
        ISearchSource[] configured = [.. sources.Where(source => source.IsConfigured)];
        return await Task.WhenAll(topic.Queries.SelectMany(query => configured.Select(async source =>
        {
            Result<SearchAnswer, SearchSourceError> answer = await source.SearchAsync(query, since, cancellationToken);
            return new SourceCall(query, source.Name, answer, timeProvider.GetUtcNow());
        })));
    }

    /// <summary>
    /// Whether every source call answered. A call that failed is logged and the others are still used; the search only
    /// fails when every call did, as then nothing is known and the topic should stay due.
    /// </summary>
    private Result<bool, TopicSearchFailure> Completeness(ResearchTopic topic, IReadOnlyList<SourceCall> calls)
    {
        if (calls.Count == 0)
        {
            return (TopicSearchFailure)new SearchSourceError("Research", "no search source is configured.");
        }

        SearchSourceError[] errors = [.. calls.Where(call => call.Answer.IsFailure).Select(call => call.Answer.Error)];
        foreach (SearchSourceError error in errors)
        {
            logger.SearchSourceFailed(topic.Path, error);
        }

        // One line per source for the whole topic; each query's gaps are on the run.
        foreach (IGrouping<string, EngineFailure> gaps in calls
            .Where(call => call.Answer.IsSuccess)
            .SelectMany(call => call.Answer.Value.Unanswered.Select(failure => (call.Source, failure)))
            .GroupBy(gap => gap.Source, gap => gap.failure))
        {
            logger.SearchEnginesUnanswered(topic.Path, gaps.Key, string.Join(", ", gaps.Distinct()));
        }

        if (errors.Length == calls.Count)
        {
            return errors.Length == 1 ? (TopicSearchFailure)errors[0] : (TopicSearchFailure)new AggregateError(errors);
        }

        return errors.Length == 0;
    }

    /// <summary>How a search ended, what the filters made of its results if it got that far, and whether its batch was written.</summary>
    private sealed record SearchAttempt(Result<TopicSearchOutcome, TopicSearchFailure> Outcome, FilteredResults? Filtered, bool BatchWritten);
}
