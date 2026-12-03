namespace Core.Ai.Agent.Models
{
    /// <summary>
    /// Classifica de forma determinística a causa de falha no processamento por IA,
    /// permitindo que a camada chamadora (ex.: Orquestrador) aplique o fallback adequado
    /// sem depender de parsing frágil de mensagens de texto.
    /// </summary>
    public enum AiFailureReason
    {
        None = 0,
        Timeout = 1,
        ConfigurationError = 2,
        DeserializationError = 3,
        ProviderError = 4,
        Unavailable = 5
    }

    /// <summary>
    /// Envelope genérico e autossuficiente para padronização de retornos da biblioteca Core.Ai.Agent.
    /// </summary>
    public class AiAgentResponse<T> where T : class
    {
        public bool IsSuccess { get; set; }

        public string ErrorMessage { get; set; } = string.Empty;

        public AiFailureReason FailureReason { get; set; } = AiFailureReason.None;

        /// <summary>
        /// Atalho conveniente para verificar se a falha decorreu de estouro de tempo limite.
        /// </summary>
        public bool IsTimeout => FailureReason == AiFailureReason.Timeout;

        /// <summary>
        /// Indica que o motor de IA foi detectado como offline/indisponível antes do envio do lote (fail-fast).
        /// </summary>
        public bool IsUnavailable => FailureReason == AiFailureReason.Unavailable;

        public IEnumerable<T> Data { get; set; } = new List<T>();
    }
}
