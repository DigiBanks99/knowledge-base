using KnowledgeBase.Agent.Research.Errors;
using KnowledgeBase.Agent.Research.Models;
using KnowledgeBase.Agent.Wiki;

namespace KnowledgeBase.Agent.Research.Commands;

/// <summary>The author's decision to stop (or resume) researching a topic, without moving it in the wiki.</summary>
/// <param name="Slug">The topic's slug, as the Topics page lists it.</param>
public record SetTopicMutedCommand(string Slug, bool Muted);

/// <summary>What muting or unmuting a topic can fail with.</summary>
internal union SetTopicMutedFailure(ValidationError, TopicNotFoundError, ResearchStoreError);

internal sealed class SetTopicMutedCommandHandler(
    ILogger<SetTopicMutedCommandHandler> logger,
    IResearchStore store,
    WikiPaths wikiPaths)
{
    public async Task<Result<ResearchTopic, SetTopicMutedFailure>> Handle(
        SetTopicMutedCommand request,
        CancellationToken cancellationToken) => await TopicSlugs
        .Resolve(request.Slug, wikiPaths)
        .MapError(SetTopicMutedFailure (error) => error)
        .Bind(topic => store
            .UpdateTopicAsync<SetTopicMutedFailure>(
                topic,
                current => current.HasValue
                    ? Maybe.From(current.Value with { Muted = request.Muted })
                    : (SetTopicMutedFailure)new TopicNotFoundError(topic),
                error => error,
                cancellationToken)
            .Map(updated => updated.Value))
        .Tap(topic => logger.TopicMuteSet(topic.Path, topic.Muted));
}
