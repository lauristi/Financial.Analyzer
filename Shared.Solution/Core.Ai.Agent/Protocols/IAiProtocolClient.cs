using Core.IA.Agente.Configuration;

namespace Core.Ai.Agent.Protocols
{
    /// <summary>
    /// Contrato enxuto para clientes de protocolo de IA (Local: Ollama; Cloud: Gemini, OpenAI/GPT).
    /// Cada implementação cuida exclusivamente do formato de requisição/resposta do seu protocolo,
    /// consumindo as regras específicas do <see cref="AiModelProfile"/> recebido.
    /// </summary>
    public interface IAiProtocolClient
    {
        /// <summary>
        /// Nome do protocolo atendido (ex.: "Ollama", "Gemini", "OpenAI").
        /// </summary>
        string ProtocolName { get; }

        /// <summary>
        /// Indica se este protocolo opera localmente (GPU/rede local) ou na nuvem (API Key).
        /// </summary>
        AiDeploymentMode DeploymentMode { get; }

        /// <summary>
        /// Health-check rápido (fail-fast) para confirmar disponibilidade antes de enviar lotes.
        /// </summary>
        Task<bool> IsAvailableAsync(AiModelProfile profile, CancellationToken cancellationToken = default);

        /// <summary>
        /// Envia os prompts de sistema e usuário utilizando as configurações do perfil e devolve o texto retornado.
        /// </summary>
        Task<string> SendPromptAsync(
            AiModelProfile profile,
            string systemPrompt,
            string userPrompt,
            CancellationToken cancellationToken = default);
    }
}
