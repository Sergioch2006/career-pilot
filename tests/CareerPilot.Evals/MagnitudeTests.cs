using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CareerPilot.Evals;

public class MagnitudeTests
{
    [Fact]
    public void Magnitude_ResolvesWithoutApiKey_AndCostsZero()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var options = Microsoft.Extensions.Options.Options.Create(new AiOptions());
        var factory = new AiProviderFactory(options, services, NullLoggerFactory.Instance);

        Assert.NotNull(factory.GetClientByProvider("Magnitude"));
        Assert.Equal(0m, factory.EstimateCost("Magnitude", 1_000_000, 1_000_000));
        // Magnitude segue primario nas tarefas locais; fallback e pago (decisao 28/12/2026).
        Assert.Equal("DeepSeek", new AiTaskRoutingOptions().Fallback);
        Assert.DoesNotContain("Magnitude", new AiTaskRoutingOptions().FallbackChain);
        Assert.Equal("Magnitude", new AiTaskRoutingOptions().EvalGates);
    }

    [Fact]
    public async Task ReasoningEffortWrapper_SetsLowByDefault_AndRespectsExplicit()
    {
        var capture = new CapturingChatClient();
        var client = new ReasoningEffortChatClient(capture, ReasoningEffort.Low);

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "oi")]);
        Assert.Equal(ReasoningEffort.Low, capture.LastOptions?.Reasoning?.Effort);

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "oi")],
            new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High } });
        Assert.Equal(ReasoningEffort.High, capture.LastOptions?.Reasoning?.Effort);
    }

    [Fact]
    public void RuntimeProfile_DefaultsLocal_AndCloudIsExplicit()
    {
        Assert.True(new RuntimeOptions().IsLocal);
        Assert.True(new RuntimeOptions { Profile = "Cloud" }.IsCloud);
        Assert.True(new RuntimeOptions { Profile = "cloud" }.IsCloud);
    }

    private sealed class CapturingChatClient : IChatClient
    {
        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            yield return new ChatResponseUpdate(ChatRole.Assistant, "ok");
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
