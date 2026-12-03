using Core.Ai.Agent.Models;

namespace Core.Ai.Agent.Services.Interfaces
{
    /// <summary>
    /// Interface pública comum (Hub Universal) para consumo de modelos de IA Locais ou Cloud.
    /// O chamador informa apenas os dados de entrada, o prompt e (opcionalmente) o nome do perfil de modelo desejado.
    /// </summary>
    public interface IAiCoreAgentService
    {
        Task<AiAgentResponse<TOut>> ProcessBatchAsync<TIn, TOut>(
            IEnumerable<TIn> inputs,
            string systemPrompt,
            Func<TIn, string> textExtractor,
            CancellationToken cancellationToken = default,
            string? profileName = null) where TOut : class;
    }
}
