using Anthropic.Models.Messages;

using KnowledgeBase.Agent.Agents;
using KnowledgeBase.Agent.Agents.Commands;
using KnowledgeBase.Agent.Agents.Errors;
using KnowledgeBase.Agent.Agents.Models;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeBase.Agent.Tests.Agents.Commands;

public sealed class SetAgentEffortCommandHandlerTests : IDisposable
{
    private readonly IAgentProviderOverrides _providers = Substitute.For<IAgentProviderOverrides>();
    private readonly IAgentEffortOverrides _overrides = Substitute.For<IAgentEffortOverrides>();
    private readonly ConfigurationManager _configuration = new();
    private readonly SetAgentEffortCommandHandler _handler;

    public SetAgentEffortCommandHandlerTests()
    {
        _providers.Defaults.Returns(KnownAgents.All.ToDictionary(agent => agent, _ => ModelProvider.Anthropic));
        _providers.Overrides.Returns(new Dictionary<string, ModelProvider>());
        _overrides.Defaults.Returns(new Dictionary<string, Effort> { [KnownAgents.Librarian] = Effort.Low });
        _overrides.Overrides.Returns(new Dictionary<string, Effort>());
        _handler = new SetAgentEffortCommandHandler(NullLogger<SetAgentEffortCommandHandler>.Instance, _providers, _overrides, _configuration);
    }

    public void Dispose() => _configuration.Dispose();

    [Test]
    public void TheAuthorRaisesAnAgentsEffort()
    {
        _overrides
            .When(overrides => overrides.Set(KnownAgents.Librarian, Effort.High))
            .Do(_ => _overrides.Overrides.Returns(new Dictionary<string, Effort> { [KnownAgents.Librarian] = Effort.High }));

        Result<AgentProviderSetting, SetAgentEffortFailure> result = _handler.Handle(new SetAgentEffortCommand("librarian", Effort.High));

        ItShouldKeepTheChoice();
        ItShouldReturnTheAgentWithItsNewEffort();

        void ItShouldKeepTheChoice() => _overrides.Received(1).Set(KnownAgents.Librarian, Effort.High);

        void ItShouldReturnTheAgentWithItsNewEffort() => result.Value.ShouldSatisfyAllConditions(
            setting => setting.Agent.ShouldBe(KnownAgents.Librarian),
            setting => setting.Effort.ShouldBe(Effort.High),
            setting => setting.DefaultEffort.ShouldBe(Effort.Low));
    }

    [Test]
    public void TheAuthorChoosesTheDefaultEffort()
    {
        _handler.Handle(new SetAgentEffortCommand(KnownAgents.Librarian, Effort.Low));

        ItShouldClearTheChoice();

        void ItShouldClearTheChoice() => _overrides.Received(1).Set(KnownAgents.Librarian, null);
    }

    [Test]
    public void TheAuthorChoosesAnEffortForAnAgentWithoutADefault()
    {
        _handler.Handle(new SetAgentEffortCommand(KnownAgents.Editor, Effort.Low));

        ItShouldKeepTheChoice();

        void ItShouldKeepTheChoice() => _overrides.Received(1).Set(KnownAgents.Editor, Effort.Low);
    }

    [Test]
    public void TheAuthorLeavesTheEffortToTheModelAgain()
    {
        Result<AgentProviderSetting, SetAgentEffortFailure> result = _handler.Handle(new SetAgentEffortCommand(KnownAgents.Editor, null));

        ItShouldClearTheChoice();
        ItShouldReturnTheAgentWithoutAnEffort();

        void ItShouldClearTheChoice() => _overrides.Received(1).Set(KnownAgents.Editor, null);

        void ItShouldReturnTheAgentWithoutAnEffort() => result.Value.Effort.ShouldBeNull();
    }

    [Test]
    public void TheAuthorChoosesAnEffortForAnUnknownAgent()
    {
        Result<AgentProviderSetting, SetAgentEffortFailure> result = _handler.Handle(new SetAgentEffortCommand("Scribe", Effort.Low));

        ItShouldBeNotFound();
        ItShouldChangeNothing();

        void ItShouldBeNotFound() => result.Error.Error.ShouldBeOfType<UnknownAgentError>();

        void ItShouldChangeNothing() => _overrides.DidNotReceiveWithAnyArgs().Set(default!, default);
    }

    [Test]
    public void TheAuthorChoosesAnEffortThatDoesNotExist()
    {
        Result<AgentProviderSetting, SetAgentEffortFailure> result = _handler.Handle(new SetAgentEffortCommand(KnownAgents.Librarian, (Effort)42));

        ItShouldBeRefused();
        ItShouldChangeNothing();

        void ItShouldBeRefused() => result.Error.Error.ShouldBeOfType<ValidationError>().Code.ShouldBe("EffortInvalid");

        void ItShouldChangeNothing() => _overrides.DidNotReceiveWithAnyArgs().Set(default!, default);
    }
}
