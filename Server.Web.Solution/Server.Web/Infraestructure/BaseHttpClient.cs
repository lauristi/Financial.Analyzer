using Core.HttpHandleResults.Responses;
using System.Text.Json;

namespace Server.Web.Infrastructure
{
    /// <summary>
    /// Classe base para clientes HTTP tipados do Front-end.
    /// Desserializa de maneira uniforme o contrato único <see cref="GenericResponseEnvelope{T}"/>
    /// (incluindo <see cref="GenericApiErrorResponse"/> em ErrorDetails para códigos 4xx e 500).
    /// </summary>
    public abstract class BaseHttpClient
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        protected readonly HttpClient _http;

        protected BaseHttpClient(HttpClient http)
        {
            _http = http;
        }

        protected async Task<GenericResponseEnvelope<T>> HandleResponse<T>(HttpResponseMessage response)
        {
            try
            {
                string rawBody = await response.Content.ReadAsStringAsync();

                if (string.IsNullOrWhiteSpace(rawBody))
                {
                    return GenericResponseEnvelope<T>.Failure(
                        message: $"O servidor retornou uma resposta vazia (HTTP {(int)response.StatusCode}).",
                        errorCode: $"HTTP_{(int)response.StatusCode}");
                }

                // Tanto 2xx quanto 4xx/500 retornam GenericResponseEnvelope<T> (com ErrorDetails em falhas)
                var envelope = JsonSerializer.Deserialize<GenericResponseEnvelope<T>>(rawBody, JsonOptions);

                if (envelope != null)
                {
                    return envelope;
                }

                return GenericResponseEnvelope<T>.Failure(
                    message: $"Não foi possível interpretar a resposta do servidor (HTTP {(int)response.StatusCode}).",
                    errorCode: "INVALID_ENVELOPE");
            }
            catch (JsonException jsonEx)
            {
                // Fallback para respostas não-JSON (ex.: página HTML de erro 502/504 de proxy Nginx)
                return GenericResponseEnvelope<T>.Failure(
                    message: $"Resposta inesperada do servidor (HTTP {(int)response.StatusCode}).",
                    errorCode: "NON_JSON_RESPONSE",
                    technicalDetail: jsonEx.Message);
            }
            catch (Exception ex)
            {
                return GenericResponseEnvelope<T>.Failure(
                    message: $"Erro de comunicação com a API: {ex.Message}",
                    errorCode: "HTTP_COMMUNICATION_ERROR",
                    technicalDetail: ex.ToString());
            }
        }
    }
}
