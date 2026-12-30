using System.Collections.Concurrent;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

// Only the one type: the namespace has a Type of its own, which would clash with System.Type.
using Effort = Anthropic.Models.Messages.Effort;

namespace KnowledgeBase.Agent.Agents;

/// <summary>
/// An agent's chat client that sends each request to the provider, and with the effort, the agent is on at that moment,
/// so a choice made on the settings page applies from the agent's next request without a restart. A client is created
/// the first time the agent uses that combination.
/// </summary>
internal sealed class ProviderSwitchingChatClient(
    string agentName,
    IOptionsMonitor<AgentModelOptions> agentOptions,
    Func<AgentModelOptions, IChatClient> createClient)
    : IChatClient
{
    private readonly ConcurrentDictionary<(ModelProvider Provider, Effort? Effort), Lazy<IChatClient>> _clients = new();

    private IChatClient Current
    {
        get
        {
            AgentModelOptions options = agentOptions.Get(agentName);
            // Only Anthropic's client is built with the effort, so changing it leaves a local model's client alone.
            Effort? effort = options.Provider == ModelProvider.Anthropic ? options.Effort : null;
            return _clients
                .GetOrAdd((options.Provider, effort), _ => new Lazy<IChatClient>(() => createClient(options)))
                .Value;
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Current.GetResponseAsync(messages, options, cancellationToken);

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Current.GetStreamingResponseAsync(messages, options, cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this)
            ? this
            : Current.GetService(serviceType, serviceKey);

    public void Dispose()
    {
        foreach (Lazy<IChatClient> client in _clients.Values.Where(client => client.IsValueCreated))
        {
            client.Value.Dispose();
        }
    }
}
