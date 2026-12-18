using KnowledgeBase.Agent.Research.Errors;
using KnowledgeBase.Agent.Research.Models;
using KnowledgeBase.Agent.Wiki;

namespace KnowledgeBase.Agent.Research.Queries;

/// <summary>The results of a topic's last search that wait to be triaged.</summary>
/// <param name="Slug">The topic's slug, as the Topics page lists it.</param>
public record GetTopicResultsQuery(string Slug);

/// <summary>What reading a topic's results waiting for triage can fail with.</summary>
internal union GetTopicResultsFailure(ValidationError, ResearchStoreError);

internal sealed class GetTopicResultsQueryHandler(IResearchStore store, WikiPaths wikiPaths)
{
    public async Task<Result<Maybe<ResearchBatch>, GetTopicResultsFailure>> Handle(
        GetTopicResultsQuery request,
        CancellationToken cancellationToken) => await TopicSlugs
        .Resolve(request.Slug, wikiPaths)
        .MapError(GetTopicResultsFailure (error) => error)
        .Bind(topic => store
            .ReadPendingBatchAsync(topic, cancellationToken)
            .MapError(GetTopicResultsFailure (error) => error));
}
