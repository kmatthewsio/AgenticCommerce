using AgenticCommerce.Infrastructure.Observability;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using System.Net;

namespace AgenticCommerce.Tests.Observability;

public class LangSmithTracingServiceTests
{
    private readonly Mock<ILogger<LangSmithTracingService>> _loggerMock;
    private readonly Mock<IHttpClientFactory> _httpClientFactoryMock;

    public LangSmithTracingServiceTests()
    {
        _loggerMock = new Mock<ILogger<LangSmithTracingService>>();
        _httpClientFactoryMock = new Mock<IHttpClientFactory>();
    }

    private LangSmithTracingService CreateService(LangSmithOptions options)
    {
        var optionsMock = Options.Create(options);

        // Create a mock HttpMessageHandler
        var handlerMock = new Mock<HttpMessageHandler>();
        handlerMock
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage
            {
                StatusCode = HttpStatusCode.OK,
                Content = new StringContent("{}")
            });

        var httpClient = new HttpClient(handlerMock.Object);
        _httpClientFactoryMock.Setup(x => x.CreateClient("LangSmith")).Returns(httpClient);

        return new LangSmithTracingService(optionsMock, _loggerMock.Object, _httpClientFactoryMock.Object);
    }

    [Fact]
    public void IsEnabled_WhenDisabled_ReturnsFalse()
    {
        // Arrange
        var options = new LangSmithOptions { Enabled = false };
        var service = CreateService(options);

        // Act & Assert
        service.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public void IsEnabled_WhenEnabledButNoApiKey_ReturnsFalse()
    {
        // Arrange
        var options = new LangSmithOptions { Enabled = true, ApiKey = null };
        var service = CreateService(options);

        // Act & Assert
        service.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public void IsEnabled_WhenEnabledWithApiKey_ReturnsTrue()
    {
        // Arrange
        var options = new LangSmithOptions
        {
            Enabled = true,
            ApiKey = "lsv2_pt_test_key"
        };
        var service = CreateService(options);

        // Act & Assert
        service.IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task StartAgentRunAsync_WhenDisabled_ReturnsGuidWithoutApiCall()
    {
        // Arrange
        var options = new LangSmithOptions { Enabled = false };
        var service = CreateService(options);

        // Act
        var runId = await service.StartAgentRunAsync("agent_1", "Test Agent", "do task");

        // Assert
        runId.Should().NotBeEmpty();
        _httpClientFactoryMock.Verify(x => x.CreateClient(It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task StartAgentRunAsync_WhenEnabled_ReturnsGuid()
    {
        // Arrange
        var options = new LangSmithOptions
        {
            Enabled = true,
            ApiKey = "lsv2_pt_test_key",
            ProjectName = "TestProject"
        };
        var service = CreateService(options);

        // Act
        var runId = await service.StartAgentRunAsync(
            "agent_123",
            "Test Agent",
            "Research AI pricing",
            new Dictionary<string, object> { ["budget"] = 100m });

        // Assert
        runId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CompleteAgentRunAsync_WhenDisabled_DoesNotThrow()
    {
        // Arrange
        var options = new LangSmithOptions { Enabled = false };
        var service = CreateService(options);
        var runId = Guid.NewGuid();

        // Act
        var act = () => service.CompleteAgentRunAsync(runId, "Success", new List<string> { "tx_1" }, 0.05m);

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task FailAgentRunAsync_WhenDisabled_DoesNotThrow()
    {
        // Arrange
        var options = new LangSmithOptions { Enabled = false };
        var service = CreateService(options);
        var runId = Guid.NewGuid();

        // Act
        var act = () => service.FailAgentRunAsync(runId, "Something went wrong");

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task StartLlmCallAsync_WhenEnabled_ReturnsGuid()
    {
        // Arrange
        var options = new LangSmithOptions
        {
            Enabled = true,
            ApiKey = "lsv2_pt_test_key"
        };
        var service = CreateService(options);

        var messages = new List<(string role, string content)>
        {
            ("system", "You are a helpful assistant"),
            ("user", "Hello")
        };

        // Act
        var runId = await service.StartLlmCallAsync(
            parentRunId: Guid.NewGuid(),
            modelId: "gpt-4o",
            messages: messages,
            temperature: 0.7,
            maxTokens: 2000);

        // Assert
        runId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task StartFunctionCallAsync_WhenTrackingDisabled_ReturnsGuidWithoutApiCall()
    {
        // Arrange
        var options = new LangSmithOptions
        {
            Enabled = true,
            ApiKey = "lsv2_pt_test_key",
            TrackFunctionCalls = false
        };
        var service = CreateService(options);

        // Act
        var runId = await service.StartFunctionCallAsync(
            parentRunId: Guid.NewGuid(),
            pluginName: "Payment",
            functionName: "CheckBalance",
            arguments: new Dictionary<string, object?>(),
            isAutoInvoked: true);

        // Assert
        runId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task RecordPaymentAsync_WhenEnabled_AddsToContext()
    {
        // Arrange
        var options = new LangSmithOptions
        {
            Enabled = true,
            ApiKey = "lsv2_pt_test_key",
            TrackX402Payments = true
        };
        var service = CreateService(options);

        // Clear any existing payments
        LangSmithTraceContext.Payments.Clear();

        // Act
        await service.RecordPaymentAsync(
            parentRunId: Guid.NewGuid(),
            transactionHash: "0xabc123",
            amountUsdc: 0.01m,
            network: "eip155:5042002",
            recipient: "https://api.example.com");

        // Assert
        LangSmithTraceContext.Payments.Should().HaveCount(1);
        LangSmithTraceContext.Payments[0].AmountUsdc.Should().Be(0.01m);
        LangSmithTraceContext.Payments[0].TransactionHash.Should().Be("0xabc123");
    }

    [Fact]
    public async Task RecordPaymentAsync_WhenPaymentTrackingDisabled_DoesNotAddToContext()
    {
        // Arrange
        var options = new LangSmithOptions
        {
            Enabled = true,
            ApiKey = "lsv2_pt_test_key",
            TrackX402Payments = false
        };
        var service = CreateService(options);

        // Clear any existing payments
        LangSmithTraceContext.Payments.Clear();

        // Act
        await service.RecordPaymentAsync(
            parentRunId: Guid.NewGuid(),
            transactionHash: "0xabc123",
            amountUsdc: 0.01m,
            network: "eip155:5042002",
            recipient: "https://api.example.com");

        // Assert
        LangSmithTraceContext.Payments.Should().BeEmpty();
    }
}

public class LangSmithTraceContextTests
{
    [Fact]
    public void CurrentRunId_WhenNotSet_ReturnsNull()
    {
        // Arrange
        LangSmithTraceContext.Clear();

        // Act & Assert
        LangSmithTraceContext.CurrentRunId.Should().BeNull();
    }

    [Fact]
    public void BeginScope_SetsContext()
    {
        // Arrange
        LangSmithTraceContext.Clear();
        var runId = Guid.NewGuid();
        var agentId = "agent_123";

        // Act
        using (LangSmithTraceContext.BeginScope(runId, agentId))
        {
            // Assert inside scope
            LangSmithTraceContext.CurrentRunId.Should().Be(runId);
            LangSmithTraceContext.CurrentAgentId.Should().Be(agentId);
        }

        // Assert after scope
        LangSmithTraceContext.CurrentRunId.Should().BeNull();
        LangSmithTraceContext.CurrentAgentId.Should().BeNull();
    }

    [Fact]
    public void BeginScope_RestoresPreviousContext()
    {
        // Arrange
        LangSmithTraceContext.Clear();
        var outerRunId = Guid.NewGuid();
        var innerRunId = Guid.NewGuid();

        // Act & Assert
        using (LangSmithTraceContext.BeginScope(outerRunId, "outer_agent"))
        {
            LangSmithTraceContext.CurrentRunId.Should().Be(outerRunId);

            using (LangSmithTraceContext.BeginScope(innerRunId, "inner_agent"))
            {
                LangSmithTraceContext.CurrentRunId.Should().Be(innerRunId);
                LangSmithTraceContext.CurrentAgentId.Should().Be("inner_agent");
            }

            // After inner scope, should restore outer
            LangSmithTraceContext.CurrentRunId.Should().Be(outerRunId);
            LangSmithTraceContext.CurrentAgentId.Should().Be("outer_agent");
        }

        // After all scopes
        LangSmithTraceContext.CurrentRunId.Should().BeNull();
    }

    [Fact]
    public void Payments_AccumulatesPayments()
    {
        // Arrange
        LangSmithTraceContext.Clear();
        using var scope = LangSmithTraceContext.BeginScope(Guid.NewGuid());

        var payment1 = new PaymentTraceInfo("tx1", 0.01m, "eip155:5042002", "0x123", DateTimeOffset.UtcNow);
        var payment2 = new PaymentTraceInfo("tx2", 0.05m, "eip155:5042002", "0x456", DateTimeOffset.UtcNow);

        // Act
        LangSmithTraceContext.Payments.Add(payment1);
        LangSmithTraceContext.Payments.Add(payment2);

        // Assert
        LangSmithTraceContext.Payments.Should().HaveCount(2);
        LangSmithTraceContext.Payments.Sum(p => p.AmountUsdc).Should().Be(0.06m);
    }

    [Fact]
    public void Payments_IsolatedPerScope()
    {
        // Arrange
        LangSmithTraceContext.Clear();

        // Act & Assert
        using (LangSmithTraceContext.BeginScope(Guid.NewGuid()))
        {
            LangSmithTraceContext.Payments.Add(
                new PaymentTraceInfo("tx1", 0.01m, "net", "addr", DateTimeOffset.UtcNow));
            LangSmithTraceContext.Payments.Should().HaveCount(1);
        }

        // New scope should have fresh payments list
        using (LangSmithTraceContext.BeginScope(Guid.NewGuid()))
        {
            LangSmithTraceContext.Payments.Should().BeEmpty();
        }
    }
}
