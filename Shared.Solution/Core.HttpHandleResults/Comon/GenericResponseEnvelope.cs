namespace Core.HttpHandleResults.Responses
{
    /// <summary>
    /// Envelope único de transporte HTTP entre Back-end e Front-end compartilhado entre projetos.
    /// Carrega tanto o payload tipado (<typeparamref name="T"/>) quanto os detalhes estruturados
    /// de falha (<see cref="ErrorDetails"/>), garantindo desserialização previsível em respostas 2xx, 4xx e 500.
    /// </summary>
    public class GenericResponseEnvelope<T>
    {
        /// <summary>
        /// Indica se a operação foi concluída com sucesso.
        /// </summary>
        public bool IsSuccess { get; set; }

        /// <summary>
        /// Mensagem principal de retorno (sucesso ou resumo do erro).
        /// </summary>
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// Dados de retorno da operação em caso de sucesso (pode ser nulo em falhas ou comandos sem payload).
        /// </summary>
        public T? Value { get; set; }

        /// <summary>
        /// Código de erro na raiz mantido para retrocompatibilidade com projetos consumidores existentes.
        /// Em novas integrações, prefira consultar <see cref="ErrorDetails"/>.
        /// </summary>
        public string? ErrorCode { get; set; }

        /// <summary>
        /// Coleção de erros na raiz mantida para retrocompatibilidade com projetos consumidores existentes.
        /// </summary>
        public IEnumerable<string>? Errors { get; set; }

        /// <summary>
        /// Detalhes completos da falha (Title, TraceId, Timestamp, TechnicalDetail, Errors),
        /// preenchido automaticamente em falhas de negócio, validação e exceções do Middleware Global.
        /// </summary>
        public GenericApiErrorResponse? ErrorDetails { get; set; }

        /// <summary>
        /// Construtor sem parâmetros obrigatório para desserialização JSON (System.Text.Json).
        /// </summary>
        public GenericResponseEnvelope()
        {
        }

        /// <summary>
        /// Cria um envelope de sucesso contendo mensagem e dados opcionais.
        /// </summary>
        public static GenericResponseEnvelope<T> Success(string message, T? value = default)
            => new()
            {
                IsSuccess = true,
                Message = message,
                Value = value
            };

        /// <summary>
        /// Cria um envelope de falha sincronizando automaticamente os campos legados e <see cref="ErrorDetails"/>.
        /// </summary>
        public static GenericResponseEnvelope<T> Failure(
            string message,
            string? errorCode = null,
            IEnumerable<string>? errors = null,
            string? title = null,
            string? traceId = null,
            string? technicalDetail = null)
        {
            var errorList = errors?.ToList() ?? new List<string>();
            var resolvedCode = errorCode ?? string.Empty;

            return new GenericResponseEnvelope<T>
            {
                IsSuccess = false,
                Message = message,
                ErrorCode = errorCode,
                Errors = errorList.Count > 0 ? errorList : null,
                ErrorDetails = new GenericApiErrorResponse
                {
                    Title = string.IsNullOrWhiteSpace(title) ? "Erro na Operação" : title,
                    Message = message,
                    ErrorCode = resolvedCode,
                    TraceId = traceId ?? string.Empty,
                    Timestamp = DateTime.UtcNow,
                    Errors = errorList,
                    TechnicalDetail = technicalDetail
                }
            };
        }

        /// <summary>
        /// Cria um envelope de falha diretamente a partir de uma instância já preenchida de <see cref="GenericApiErrorResponse"/>.
        /// </summary>
        public static GenericResponseEnvelope<T> Failure(GenericApiErrorResponse errorDetails)
        {
            ArgumentNullException.ThrowIfNull(errorDetails);

            return new GenericResponseEnvelope<T>
            {
                IsSuccess = false,
                Message = errorDetails.Message,
                ErrorCode = string.IsNullOrWhiteSpace(errorDetails.ErrorCode) ? null : errorDetails.ErrorCode,
                Errors = errorDetails.Errors.Count > 0 ? errorDetails.Errors : null,
                ErrorDetails = errorDetails
            };
        }
    }
}
