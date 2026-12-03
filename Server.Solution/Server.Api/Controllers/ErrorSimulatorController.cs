using Core.HttpHandleResults.Responses;
using Financial.Analyzer.Contracts.Constants;
using Microsoft.AspNetCore.Mvc;

namespace Server.Api.Controllers
{
    /// <summary>
    /// Controlador auxiliar de estudo e diagnóstico para validar o comportamento do
    /// <see cref="GenericResponseEnvelope{T}"/> e do Middleware Global de Exceções.
    /// </summary>
    [ApiController]
    [Route(ApiRoutes.ErrorSimulator.Base)]
    public class ErrorSimulatorController : ControllerBase
    {
        /// <summary>
        /// Simula uma exceção não tratada que será capturada pelo GlobalExceptionMiddleware (HTTP 500).
        /// </summary>
        [HttpGet("exception")]
        public IActionResult ThrowException()
        {
            throw new Exception("Erro fatal imprevisto simulado no servidor!");
        }

        /// <summary>
        /// Simula um erro de regra de negócio padronizado no envelope único (HTTP 400).
        /// </summary>
        [HttpGet("business-error")]
        public IActionResult GetBusinessError()
        {
            var envelope = GenericResponseEnvelope<string>.Failure(
                message: "Este item já foi processado.",
                errorCode: "ERR_ALREADY_PROCESSED",
                title: "Regra de Negócio",
                traceId: HttpContext.TraceIdentifier);

            return BadRequest(envelope);
        }

        /// <summary>
        /// Simula múltiplos erros de validação agrupados em ErrorDetails (HTTP 400).
        /// </summary>
        [HttpGet("validation-errors")]
        public IActionResult GetMultipleErrors()
        {
            var erros = new List<string>
            {
                "O campo Nome é obrigatório.",
                "O formato do E-mail está incorreto.",
                "A senha deve conter caracteres especiais."
            };

            var envelope = GenericResponseEnvelope<bool>.Failure(
                message: "Foram encontrados erros de validação.",
                errorCode: "VALIDATION_001",
                errors: erros,
                title: "Falha na Validação",
                traceId: HttpContext.TraceIdentifier);

            return BadRequest(envelope);
        }
    }
}
