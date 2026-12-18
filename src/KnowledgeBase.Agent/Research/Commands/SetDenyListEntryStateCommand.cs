using System.ComponentModel;

using KnowledgeBase.Agent.Research.Errors;
using KnowledgeBase.Agent.Research.Models;

namespace KnowledgeBase.Agent.Research.Commands;

/// <summary>The author's decision to deny or allow a name in search queries.</summary>
public record SetDenyListEntryStateCommand(
    [property: Description("The entry's name, as the deny-list spells it (case and word separators do not matter).")]
    string Name,
    DenyListState State);

/// <summary>What setting a deny-list entry's state can fail with.</summary>
internal union SetDenyListEntryStateFailure(ValidationError, DenyListEntryNotFoundError, ResearchStoreError);

internal sealed class SetDenyListEntryStateCommandHandler(
    ILogger<SetDenyListEntryStateCommandHandler> logger,
    IResearchStore store)
{
    public async Task<Result<DenyListEntry, SetDenyListEntryStateFailure>> Handle(
        SetDenyListEntryStateCommand request,
        CancellationToken cancellationToken) => await Result
        .SuccessIf<SetDenyListEntryStateCommand, ValidationError>(
            !string.IsNullOrWhiteSpace(request.Name),
            request,
            new ValidationError("DenyListNameRequired", "The name of the deny-list entry is required."))
        // Pending is classification's doubt, never a decision.
        .Ensure(
            command => command.State is DenyListState.Denied or DenyListState.Allowed,
            new ValidationError("DenyListStateInvalid", "A name can only be denied or allowed."))
        .MapError(SetDenyListEntryStateFailure (error) => error)
        .Bind(_ => store.UpdateDenyListAsync<SetDenyListEntryStateFailure>(
            denyList => denyList.WithManual(request.Name, request.State).MapError(SetDenyListEntryStateFailure (error) => error),
            error => error,
            cancellationToken))
        .Map(denyList => denyList.Find(request.Name)!)
        .Tap(entry => logger.DenyListEntrySet(entry.Name, entry.State));
}
