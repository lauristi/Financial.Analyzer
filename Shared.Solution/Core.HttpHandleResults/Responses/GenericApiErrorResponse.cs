namespace Core.HttpHandleResults.Responses
{
    /// <summary>
    /// Classe de detalhes estruturados de erro retornada dentro de <see cref="GenericResponseEnvelope{T}.ErrorDetails"/>.
    /// Centraliza contexto de diagnóstico (Title, ErrorCode, TraceId, Timestamp e TechnicalDetail)
    /// para facilitar o tratamento padronizado no Front-end e a auditoria em logs.
    /// </summary>
    public class GenericApiErrorResponse
    {
        public bool Success { get; } = false;

        /// <summary>
        /// Título resumido da categoria do erro (ex.: "Erro Interno de Servidor", "Regra de Negócio").
        /// </summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// Mensagem legível voltada ao usuário final.
        /// </summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// Código estável para decisões programáticas no Front-end (ex.: "NO_FILES", "INTERNAL_SERVER_ERROR").
        /// </summary>
        public string ErrorCode { get; set; } = string.Empty;

        /// <summary>
        /// Identificador de correlação da requisição HTTP (HttpContext.TraceIdentifier) para rastreamento em logs.
        /// </summary>
        public string TraceId { get; set; } = string.Empty;

        /// <summary>
        /// Carimbo de data/hora UTC em que o erro foi registrado.
        /// </summary>
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Lista de erros detalhados (ex.: múltiplas validações de formulário ou linhas inválidas).
        /// </summary>
        public List<string> Errors { get; set; } = new();

        /// <summary>
        /// StackTrace ou detalhe técnico. Deve ser preenchido apenas em ambiente de Desenvolvimento.
        /// </summary>
        public string? TechnicalDetail { get; set; }
    }
}
