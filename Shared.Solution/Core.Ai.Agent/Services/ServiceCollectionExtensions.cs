using Core.Ai.Agent.Protocols;
using Core.Ai.Agent.Protocols.Cloud;
using Core.Ai.Agent.Protocols.Local;
using Core.Ai.Agent.Services;
using Core.Ai.Agent.Services.Interfaces;
using Core.IA.Agente.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Core.IA.Agente.Extensions;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registra o Hub Universal Core.Ai.Agent no container de DI:
    /// - Configurações fortemente tipadas (<see cref="AiSettings"/>);
    /// - HttpClient compartilhado com SocketsHttpHandler (PooledConnectionLifetime = 2 min);
    /// - Protocolo Local (Ollama) e Protocolos Cloud (Gemini e OpenAI/GPT);
    /// - Serviço principal <see cref="IAiCoreAgentService"/>.
    /// </summary>
    public static IServiceCollection AddAiAgentConfiguration(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AiSettings>(configuration.GetSection(AiSettings.SectionName));

        // Um único HttpClient gerenciado pelo container com reciclagem periódica de conexões/DNS
        services.TryAddSingleton<SharedAiHttpClient>();

        // Protocolos Locais (GPU / rede local)
        services.AddScoped<IAiProtocolClient>(sp =>
            new OllamaProtocolClient(
                sp.GetRequiredService<SharedAiHttpClient>().Client,
                sp.GetRequiredService<ILogger<OllamaProtocolClient>>()));

        // Protocolos Cloud (API Key)
        services.AddScoped<IAiProtocolClient>(sp =>
            new GeminiProtocolClient(
                sp.GetRequiredService<SharedAiHttpClient>().Client,
                sp.GetRequiredService<ILogger<GeminiProtocolClient>>()));

        services.AddScoped<IAiProtocolClient>(sp =>
            new OpenAiProtocolClient(
                sp.GetRequiredService<SharedAiHttpClient>().Client,
                sp.GetRequiredService<ILogger<OpenAiProtocolClient>>()));

        services.TryAddScoped<IAiCoreAgentService, AiCoreAgentService>();

        return services;
    }

    private sealed class SharedAiHttpClient : IDisposable
    {
        public HttpClient Client { get; }

        public SharedAiHttpClient()
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            };

            Client = new HttpClient(handler, disposeHandler: true)
            {
                // Timeout controlado individualmente por perfil via CancellationTokenSource
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        public void Dispose() => Client.Dispose();
    }
}
