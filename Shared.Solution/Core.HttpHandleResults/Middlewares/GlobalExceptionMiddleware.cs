using Core.HttpHandleResults.Responses;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text.Json;

namespace Core.HttpHandleResults.Middlewares
{
    /// <summary>
    /// Middleware global para captura de exceções não tratadas no pipeline ASP.NET Core.
    /// Garante que qualquer falha inesperada seja convertida para o mesmo contrato único
    /// (<see cref="GenericResponseEnvelope{T}"/> com <see cref="GenericApiErrorResponse"/> em ErrorDetails),
    /// evitando vazamento de detalhes internos em produção.
    /// </summary>
    public class GlobalExceptionMiddleware
    {
        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            PropertyNamingPolicy = null // Mantém PascalCase consistente com os Controllers da solução
        };

        private readonly RequestDelegate _next;
        private readonly ILogger<GlobalExceptionMiddleware> _logger;
        private readonly IHostEnvironment _env;

        public GlobalExceptionMiddleware(
            RequestDelegate next,
            ILogger<GlobalExceptionMiddleware> logger,
            IHostEnvironment env)
        {
            _next = next;
            _logger = logger;
            _env = env;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch (Exception ex)
            {
                // Registra a exceção completa nos logs do servidor com o TraceIdentifier da requisição
                _logger.LogError(ex, "Exceção não tratada capturada pelo GlobalExceptionMiddleware. TraceId: {TraceId}", context.TraceIdentifier);

                await HandleExceptionAsync(context, ex);
            }
        }

        private async Task HandleExceptionAsync(HttpContext context, Exception exception)
        {
            context.Response.ContentType = "application/json";
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;

            // Encapsula os detalhes de erro dentro do envelope padrão para leitura única no Front-end
            var errorDetails = new GenericApiErrorResponse
            {
                Title = "Erro Interno de Servidor",
                Message = "Ocorreu um erro inesperado no sistema. Por favor, tente novamente mais tarde.",
                ErrorCode = "INTERNAL_SERVER_ERROR",
                TraceId = context.TraceIdentifier,
                Timestamp = DateTime.UtcNow,
                // Em Produção o StackTrace é omitido por segurança
                TechnicalDetail = _env.IsDevelopment() ? exception.ToString() : null
            };

            var envelope = GenericResponseEnvelope<object>.Failure(errorDetails);
            var json = JsonSerializer.Serialize(envelope, SerializerOptions);

            await context.Response.WriteAsync(json);
        }
    }
}
