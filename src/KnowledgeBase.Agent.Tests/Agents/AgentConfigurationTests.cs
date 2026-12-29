using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

using Anthropic;
using Anthropic.Models.Messages;

using KnowledgeBase.Agent.Agents;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

using OpenAI;

namespace KnowledgeBase.Agent.Tests.Agents;

public sealed class AgentConfigurationTests
{
    private readonly CapturingHandler _handler = new("""
        {"id":"chatcmpl-1","object":"chat.completion","created":0,"model":"qwen",
         "choices":[{"index":0,"message":{"role":"assistant","content":"Yes."},"finish_reason":"stop"}]}
        """);
    private readonly IChatClient _chatClient;

    public AgentConfigurationTests()
    {
        OpenAIClient client = new(new ApiKeyCredential("unused"), new OpenAIClientOptions
        {
            Endpoint = new Uri("http://model-server.test/v1"),
            Transport = new HttpClientPipelineTransport(new HttpClient(_handler)),
        });
        _chatClient = client.GetChatClient("qwen").AsIChatClient();
    }

    [Test]
    public async Task AnAgentIsConfiguredWithoutThinking()
    {
        await AgentConfiguration.WithoutThinking(_chatClient).GetResponseAsync("Is this news?");

        ItShouldAskTheChatTemplateNotToThink();

        void ItShouldAskTheChatTemplateNotToThink() =>
            (_handler.Request?["chat_template_kwargs"]?["enable_thinking"]?.GetValue<bool>()).ShouldBe(false);
    }

    [Test]
    public async Task AnAgentIsConfiguredWithThinking()
    {
        await _chatClient.GetResponseAsync("Is this news?");

        ItShouldLeaveTheChatTemplateAlone();

        void ItShouldLeaveTheChatTemplateAlone() => _handler.Request!.AsObject().ContainsKey("chat_template_kwargs").ShouldBeFalse();
    }

    [Test]
    public async Task AnAnthropicAgentIsConfiguredWithLowEffort()
    {
        CapturingHandler handler = new("""
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-haiku-5-5",
             "content":[{"type":"text","text":"Yes."}],"stop_reason":"end_turn","stop_sequence":null,
             "usage":{"input_tokens":1,"output_tokens":1}}
            """);
        AnthropicClient client = new() { ApiKey = "unused", HttpClient = new HttpClient(handler) };
        IChatClient chatClient = client.AsIChatClient("claude-haiku-5-5", 1024);

        ChatOptions options = new()
        {
            Instructions = "You are the Librarian.",
            Tools = [AIFunctionFactory.Create(() => "", "ReadFile")],
        };

        await AgentConfiguration.WithEffort(chatClient, "claude-haiku-5-5", 1024, Effort.Low)
            .GetResponseAsync("Is this news?", options);

        ItShouldAskForLowEffort();
        ItShouldKeepTheModelAndItsLimit();
        ItShouldKeepTheRestOfTheRequest();

        void ItShouldAskForLowEffort() =>
            (handler.Request?["output_config"]?["effort"]?.GetValue<string>()).ShouldBe("low");

        void ItShouldKeepTheModelAndItsLimit()
        {
            (handler.Request?["model"]?.GetValue<string>()).ShouldBe("claude-haiku-5-5");
            (handler.Request?["max_tokens"]?.GetValue<int>()).ShouldBe(1024);
        }

        void ItShouldKeepTheRestOfTheRequest()
        {
            string request = handler.Request!.ToJsonString();
            request.ShouldContain("Is this news?");
            request.ShouldContain("You are the Librarian.");
            request.ShouldContain("ReadFile");
        }
    }

    [Test]
    [Arguments("low", Effort.Low)]
    [Arguments("XHigh", Effort.Xhigh)]
    [Arguments("", null)]
    public void AnEffortIsConfigured(string value, Effort? effort)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Effort"] = value, ["Instructions"] = "Answer." })
            .Build();

        AgentModelOptions options = configuration.Get<AgentModelOptions>()!;

        ItShouldReadTheEffort();

        void ItShouldReadTheEffort() => options.Effort.ShouldBe(effort);
    }

    /// <summary>Answers every request with a canned reply, keeping the last request body.</summary>
    private sealed class CapturingHandler(string reply) : HttpMessageHandler
    {
        public JsonNode? Request { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(reply, Encoding.UTF8, "application/json"),
            };
        }
    }
}
