using System.Runtime.CompilerServices;
using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using CareerPilot.Api.Telemetry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CareerPilot.Evals;

public class AiProviderFactoryTests
{
    [Fact]
    public void GetClientForTask_EvalGates_ShouldResolveOllamaWithZeroCost()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var options = Microsoft.Extensions.Options.Options.Create(new AiOptions
        {
            Providers = new Dictionary<string, AiProviderConfig>(StringComparer.OrdinalIgnoreCase)
            {
                ["Ollama"] = new AiProviderConfig
                {
                    Type = "Ollama",
                    Model = "llama3.2",
                    Endpoint = "http://localhost:11434/v1",
                    InputCostPerMillion = 0m,
                    OutputCostPerMillion = 0m
                }
            },
            TaskRouting = new AiTaskRoutingOptions
            {
                EvalGates = "Ollama",
                Fallback = "Ollama",
                FallbackChain = ["Ollama"]
            }
        });

        var factory = new AiProviderFactory(options, services, NullLoggerFactory.Instance);

        var evalClient = factory.GetClientForTask(AiTaskType.EvalGates);
        var ollamaDirect = factory.GetClientByProvider("Ollama");

        Assert.NotNull(evalClient);
        Assert.IsType<ResilientChatClient>(evalClient);
        Assert.NotNull(ollamaDirect);
        Assert.Equal(0m, factory.EstimateCost("Ollama", 500_000, 250_000));
    }

    [Fact]
    public async Task ResilientChatClient_WhenPrimaryFailsAndOllamaOffline_ShouldFallbackToNextHealthyProvider()
    {
        var failingRemote = new OutageChatClient("DeepSeek HTTP 503");
        var offlineOllama = new OutageChatClient("Connection refused localhost:11434");
        var healthyGoogle = new StubSuccessChatClient("{\"status\":\"ok\"}");

        var client = new ResilientChatClient(
            failingRemote,
            "DeepSeek",
            "deepseek-chat",
            [
                new ChatClientTarget("Ollama", "llama3.2", offlineOllama),
                new ChatClientTarget("Google", "gemini-3.8-flash", healthyGoogle)
            ],
            (provider, inTok, outTok) => provider == "Ollama" ? 0m : 0.0005m,
            NullLogger<ResilientChatClient>.Instance);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "ping")]);

        Assert.Equal("{\"status\":\"ok\"}", response.Text);
        Assert.Equal("Google", response.AdditionalProperties?[ResilientChatClient.ProviderKey]?.ToString());
        Assert.Equal("gemini-3.8-flash", response.AdditionalProperties?[ResilientChatClient.ModelKey]?.ToString());
        Assert.Equal(true, response.AdditionalProperties?[ResilientChatClient.UsedFallbackKey]);
    }

    [Fact]
    public async Task ResilientChatClient_WhenRemoteFailsAndOllamaHealthy_ShouldRecordOllamaZeroCost()
    {
        var failingRemote = new OutageChatClient("DeepSeek HTTP 429");
        var healthyOllama = new StubSuccessChatClient("{\"ok\":true}", inputTokens: 1000, outputTokens: 500);

        var client = new ResilientChatClient(
            failingRemote,
            "DeepSeek",
            "deepseek-chat",
            [new ChatClientTarget("Ollama", "llama3.2", healthyOllama)],
            (provider, _, _) => provider == "Ollama" ? 0m : 0.001m,
            NullLogger<ResilientChatClient>.Instance);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "ping")]);

        Assert.Equal("Ollama", response.AdditionalProperties?[ResilientChatClient.ProviderKey]?.ToString());
        Assert.Equal("llama3.2", response.AdditionalProperties?[ResilientChatClient.ModelKey]?.ToString());
        Assert.Equal(true, response.AdditionalProperties?[ResilientChatClient.UsedFallbackKey]);
        Assert.Equal(0m, response.AdditionalProperties?[ResilientChatClient.EstimatedCostKey]);
    }


    [Fact]
    public async Task EnableThinkingChatClient_ShouldSetEnableThinkingFalse()
    {
        var capturing = new CapturingChatClient();
        var client = new EnableThinkingChatClient(capturing, enableThinking: false);

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "ping")],
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json });

        Assert.NotNull(capturing.LastOptions?.RawRepresentationFactory);
        var raw = capturing.LastOptions!.RawRepresentationFactory!(capturing)
            as OpenAI.Chat.ChatCompletionOptions;
        Assert.NotNull(raw);
#pragma warning disable SCME0001 // Patch experimental do SDK OpenAI
        Assert.True(raw!.Patch.TryGetValue("$.enable_thinking"u8, out bool enableThinking));
#pragma warning restore SCME0001
        Assert.False(enableThinking);
        Assert.NotNull(capturing.LastOptions.ResponseFormat);
    }

    [Fact]
    public void AtsRouting_DefaultsToQwenAtsWithHeliumFallbackFirst()
    {
        var routing = new AiTaskRoutingOptions();
        Assert.Equal("QwenAts", routing.AtsResumeGenerator);
        // Cadeia final (eval de 28/12/2026): Helium minimal -> qwen-plus ->
        // DeepSeek, sem o Google generico no fim.
        Assert.Equal(["GoogleHelium", "Qwen", "DeepSeek"], routing.AtsFallbackChain);
        Assert.Equal("Qwen", routing.MarketResearch);
        Assert.Equal("Google", routing.InterviewGuide);
    }

    [Fact]
    public async Task GeminiThinkingLevelChatClient_ShouldSetThinkingLevelMinimal()
    {
        var capturing = new CapturingChatClient();
        var client = new GeminiThinkingLevelChatClient(
            capturing, Mscc.GenerativeAI.Types.ThinkingLevel.Minimal);

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "ping")],
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json });

        Assert.NotNull(capturing.LastOptions?.RawRepresentationFactory);
        var request = capturing.LastOptions!.RawRepresentationFactory!(capturing)
            as Mscc.GenerativeAI.Types.GenerateContentRequest;
        Assert.NotNull(request);
        Assert.Equal(
            Mscc.GenerativeAI.Types.ThinkingLevel.Minimal,
            request!.GenerationConfig?.ThinkingConfig?.ThinkingLevel);
        Assert.NotNull(capturing.LastOptions.ResponseFormat);
    }

    [Fact]
    public void EstimateCost_Helium_UsesHeliumRates()
    {
        // gemini-helium: US$ 1.50/M entrada, US$ 7.50/M saida.
        Assert.Equal(0.0276m, CareerPilotTelemetry.EstimateCostUsd(
            "GoogleHelium", "gemini-helium", 12_000, 1_280));
        // Google generico (guia de entrevista) segue nas taxas flash.
        Assert.Equal(0.0012m, CareerPilotTelemetry.EstimateCostUsd(
            "Google", "gemini-3.8-flash", 12_000, 1_000));
    }

    [Fact]
    public void EstimateCost_Qwen4Ats_UsesNewModelRates()
    {
        // qwen4-35b-a3b: US$ 0.06/M entrada, US$ 0.36/M saida.
        Assert.Equal(0.0012m, CareerPilotTelemetry.EstimateCostUsd(
            "QwenAts", "qwen4-35b-a3b", 10_000, 1_666));
        // qwen-plus segue 0.40/1.20.
        Assert.Equal(0.0056m, CareerPilotTelemetry.EstimateCostUsd(
            "Qwen", "qwen-plus", 10_000, 1_333));
    }

    private sealed class CapturingChatClient : IChatClient
    {
        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class OutageChatClient : IChatClient
    {
        private readonly string _reason;

        public OutageChatClient(string reason) => _reason = reason;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new HttpRequestException(_reason);

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubSuccessChatClient : IChatClient
    {
        private readonly string _text;
        private readonly long _inTokens;
        private readonly long _outTokens;

        public StubSuccessChatClient(string text, long inputTokens = 100, long outputTokens = 50)
        {
            _text = text;
            _inTokens = inputTokens;
            _outTokens = outputTokens;
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _text))
            {
                Usage = new UsageDetails
                {
                    InputTokenCount = _inTokens,
                    OutputTokenCount = _outTokens,
                    TotalTokenCount = _inTokens + _outTokens
                }
            });

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
