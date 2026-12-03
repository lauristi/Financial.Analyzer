using Core.Ai.Agent.Models;
using Core.Ai.Agent.Protocols;
using Core.Ai.Agent.Services;
using Core.HttpHandleResults.Middlewares;
using Core.HttpHandleResults.Responses;
using Core.IA.Agente.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Server.Web.Infrastructure;
using System.Net;
using System.Text;
using Xunit;

namespace Financial.Analyzer.Tests;

public class HttpEnvelopeAndAiAgentTests
{
    [Fact]
    public async Task GlobalExceptionMiddleware_ShouldProduceUnifiedEnvelope_ReadableByBaseHttpClient()
    {
        var middleware = new GlobalExceptionMiddleware(
            next: _ => throw new InvalidOperationException("Falha simulada interna"),
            logger: NullLogger<GlobalExceptionMiddleware>.Instance,
            env: new FakeHostEnvironment(Environments.Production));

        var httpContext = new DefaultHttpContext
        {
            TraceIdentifier = "TRACE-TEST-001"
        };
        httpContext.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(httpContext);

        httpContext.Response.Body.Position = 0;
        string rawJson = await new StreamReader(httpContext.Response.Body).ReadToEndAsync();

        using var httpResponse = new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
        };

        var testClient = new TestableBaseHttpClient();
        var envelope = await testClient.InvokeHandleResponse<string>(httpResponse);

        Assert.False(envelope.IsSuccess);
        Assert.Equal("INTERNAL_SERVER_ERROR", envelope.ErrorCode);
        Assert.NotNull(envelope.ErrorDetails);
        Assert.Equal("TRACE-TEST-001", envelope.ErrorDetails!.TraceId);
        Assert.Equal("Erro Interno de Servidor", envelope.ErrorDetails.Title);
        Assert.Null(envelope.ErrorDetails.TechnicalDetail);
    }

    [Fact]
    public async Task AiCoreAgentService_ShouldResolveProfileByName_AndStripMarkdownJsonFences()
    {
        var localProtocol = new FakeProtocolClient("Ollama", AiDeploymentMode.Local, "[]");
        var cloudProtocol = new FakeProtocolClient(
            "Gemini",
            AiDeploymentMode.Cloud,
            "```json\n[{\"SuggestedCategory\":\"MERCADO\",\"ConfidenceLevel\":0.92,\"Reasoning\":\"Supermercado\"}]\n```");

        var settings = new AiSettings
        {
            ActiveProfile = "QwenLocal",
            Profiles = new Dictionary<string, AiModelProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["QwenLocal"] = new()
                {
                    Deployment = AiDeploymentMode.Local,
                    Protocol = "Ollama",
                    Model = "qwen2.5-coder:7b",
                    LocalTuning = new LocalGpuTuning { NumCtx = 4096 }
                },
                ["GeminiFlash"] = new()
                {
                    Deployment = AiDeploymentMode.Cloud,
                    Protocol = "Gemini",
                    ApiKey = "test-key",
                    Model = "gemini-1.5-flash"
                }
            }
        };

        var service = new AiCoreAgentService(
            Options.Create(settings),
            new IAiProtocolClient[] { localProtocol, cloudProtocol },
            NullLogger<AiCoreAgentService>.Instance);

        // Solicita explicitamente o perfil Cloud sobrescrevendo o ActiveProfile Local
        var response = await service.ProcessBatchAsync<string, SampleAiResult>(
            inputs: new[] { "SUPERMERCADO TESTE" },
            systemPrompt: "Classifique",
            textExtractor: x => x,
            profileName: "GeminiFlash");

        Assert.True(response.IsSuccess);
        Assert.Equal(AiFailureReason.None, response.FailureReason);
        Assert.Single(response.Data);
        Assert.Equal("MERCADO", response.Data.First().SuggestedCategory);
        Assert.Equal(1, cloudProtocol.SendCalls);
        Assert.Equal(0, localProtocol.SendCalls);
    }

    [Fact]
    public async Task AiCoreAgentService_ShouldSupportLegacySettingsAndFailFastWhenUnavailable()
    {
        var offlineOllama = new FakeProtocolClient("Ollama", AiDeploymentMode.Local, "[]", isAvailable: false);

        // Formato legado (appsettings.Secrets.json antigo) deve ser resolvido automaticamente com NumCtx=4096
        var legacySettings = new AiSettings
        {
            Provider = "DeepSeekLocal",
            DeepSeekLocal = new DeepSeekLocalSettings
            {
                Uri = "http://192.168.0.220:11434",
                Model = "deepseek-r1:8b",
                TimeoutSeconds = 90
            }
        };

        var (resolvedName, resolvedProfile) = legacySettings.ResolveProfile();
        Assert.Equal("DeepSeekLocal", resolvedName);
        Assert.Equal(AiDeploymentMode.Local, resolvedProfile.Deployment);
        Assert.Equal("Ollama", resolvedProfile.Protocol);
        Assert.Equal(4096, resolvedProfile.LocalTuning.NumCtx);

        var service = new AiCoreAgentService(
            Options.Create(legacySettings),
            new IAiProtocolClient[] { offlineOllama },
            NullLogger<AiCoreAgentService>.Instance);

        var response = await service.ProcessBatchAsync<string, SampleAiResult>(
            inputs: new[] { "SUPERMERCADO TESTE" },
            systemPrompt: "Classifique",
            textExtractor: x => x);

        Assert.False(response.IsSuccess);
        Assert.True(response.IsUnavailable);
        Assert.Equal(AiFailureReason.Unavailable, response.FailureReason);
        Assert.Equal(0, offlineOllama.SendCalls);
    }

    private sealed class TestableBaseHttpClient : BaseHttpClient
    {
        public TestableBaseHttpClient() : base(new HttpClient()) { }
        public Task<GenericResponseEnvelope<T>> InvokeHandleResponse<T>(HttpResponseMessage response)
            => HandleResponse<T>(response);
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public FakeHostEnvironment(string envName) => EnvironmentName = envName;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "TestHost";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeProtocolClient : IAiProtocolClient
    {
        private readonly string _response;
        private readonly bool _isAvailable;

        public string ProtocolName { get; }
        public AiDeploymentMode DeploymentMode { get; }
        public int SendCalls { get; private set; }

        public FakeProtocolClient(string protocolName, AiDeploymentMode deploymentMode, string response, bool isAvailable = true)
        {
            ProtocolName = protocolName;
            DeploymentMode = deploymentMode;
            _response = response;
            _isAvailable = isAvailable;
        }

        public Task<bool> IsAvailableAsync(AiModelProfile profile, CancellationToken cancellationToken = default)
            => Task.FromResult(_isAvailable);

        public Task<string> SendPromptAsync(AiModelProfile profile, string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        {
            SendCalls++;
            return Task.FromResult(_response);
        }
    }

    private sealed class SampleAiResult
    {
        public string? SuggestedCategory { get; set; }
        public double ConfidenceLevel { get; set; }
        public string? Reasoning { get; set; }
    }
}
