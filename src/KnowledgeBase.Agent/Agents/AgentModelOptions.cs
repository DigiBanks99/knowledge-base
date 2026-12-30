using Anthropic.Models.Messages;

namespace KnowledgeBase.Agent.Agents;

public enum ModelProvider
{
    Anthropic,
    OpenAICompatible
}

/// <summary>
/// The model settings of one agent, bound from the configuration section named after the agent. The model itself is
/// the provider's (<see cref="AnthropicOptions"/>, <see cref="OpenAICompatibleOptions"/>), so an agent can switch
/// provider while the app runs.
/// </summary>
public sealed class AgentModelOptions
{
    /// <summary>
    /// The provider the agent runs on. The deployment configures a default; a choice made on the settings page
    /// overrides it (see <see cref="AgentProviderOverrides"/>).
    /// </summary>
    public ModelProvider Provider { get; init; } = ModelProvider.Anthropic;

    /// <summary>
    /// The most tokens one Anthropic response may hold. A tool call's arguments count towards it, and a call cut off
    /// at the limit reaches the tool with arguments missing, so this is well above the client's default of 4096.
    /// </summary>
    public int MaxOutputTokens { get; init; } = 16384;

    /// <summary>
    /// Whether the model may reason ("think") before it answers. Only the OpenAI-compatible provider uses it: when
    /// <c>false</c>, each request asks the server's chat template to skip reasoning, so a small local model answers
    /// directly instead of spending minutes and context on hidden reasoning. Anthropic agents ignore it.
    /// </summary>
    public bool EnableThinking { get; init; } = true;

    /// <summary>
    /// How much the model spends on a response: <c>low</c>, <c>medium</c>, <c>high</c>, <c>xhigh</c> or <c>max</c>.
    /// <c>null</c> (or an empty value) leaves the model's default. Only the Anthropic provider uses it. The deployment
    /// configures a default; a choice made on the settings page overrides it (see <see cref="AgentEffortOverrides"/>).
    /// </summary>
    public Effort? Effort { get; init; }

    public required string Instructions { get; init; }
}

/// <summary>The Anthropic API, shared by every agent whose provider is <see cref="ModelProvider.Anthropic"/>.</summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    public string? ApiKey { get; init; }

    public string Model { get; init; } = "claude-haiku-5-5";
}

/// <summary>
/// A server with an OpenAI-compatible chat completions API, such as llama.cpp's llama-server, shared by every agent
/// whose provider is <see cref="ModelProvider.OpenAICompatible"/>.
/// </summary>
public sealed class OpenAICompatibleOptions
{
    public const string SectionName = "OpenAICompatible";

    /// <summary>The base address of the API, including the version segment, e.g. <c>http://localhost:8080/v1</c>.</summary>
    public Uri? Endpoint { get; init; }

    /// <summary>
    /// The model name. A llama.cpp server running a single model answers with that model whatever name is sent; one in
    /// router mode (several models) routes chat and tokenize requests by it, so it must match a preset's name there.
    /// </summary>
    public string Model { get; init; } = "Qwen3.5-4B-MTP-GGUF:UD-Q4_K_XL";

    /// <summary>The key the server was started with (llama-server's <c>--api-key</c>), if any.</summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// How long a single completion may take. Local models on a CPU can spend minutes reading a long prompt, so this
    /// is far longer than the client's default.
    /// </summary>
    public TimeSpan NetworkTimeout { get; init; } = TimeSpan.FromMinutes(10);
}
