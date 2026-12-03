using Core.HttpHandleResults.Responses;
using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Microsoft.AspNetCore.Mvc;
using Server.Api.Constants;
using Server.Api.Models;
using Server.Api.Orchestration.Interface;
using Server.Api.Services.Interfaces;

namespace Server.Api.Controllers
{
    /// <summary>
    /// Controlador responsável pelos endpoints de processamento de extratos bancários e gestão de expenses.xlsx.
    /// Atua apenas como adaptador HTTP (converte IFormFile em Stream e encapsula o retorno no envelope padrão).
    /// </summary>
    [ApiController]
    public class StatementController : ControllerBase
    {
        private readonly IFinancialOrchestrator _orchestrator;
        private readonly IExpenseService _expenseService;

        public StatementController(
            IFinancialOrchestrator orchestrator,
            IExpenseService expenseService)
        {
            _orchestrator = orchestrator;
            _expenseService = expenseService;
        }

        /// <summary>
        /// Etapa 1: Recebe um ou mais extratos CSV bancários e devolve a Pré-Planilha + Dashboard + Auditoria.
        /// O parâmetro <paramref name="useAi"/> (padrão false) controla se os itens pendentes serão enviados à IA.
        /// </summary>
        [HttpPost(ApiRoutes.Statement.ProcessCsv)]
        public async Task<IActionResult> ProcessCsv(
            List<IFormFile> files,
            [FromQuery] bool useAi = false,
            CancellationToken cancellationToken = default)
        {
            if (files == null || files.Count == 0)
            {
                return BadRequest(GenericResponseEnvelope<StatementResponse>.Failure(
                    message: "Nenhum arquivo CSV foi enviado.",
                    errorCode: "NO_FILES",
                    title: "Validação de Upload"));
            }

            var uploadedFiles = new List<UploadedFileContent>(files.Count);
            try
            {
                foreach (var formFile in files.Where(f => f.Length > 0))
                {
                    uploadedFiles.Add(new UploadedFileContent(formFile.FileName, formFile.OpenReadStream()));
                }

                var result = await _orchestrator.ExecuteOrchestrationAsync(uploadedFiles, useAi, cancellationToken);

                string message = !useAi
                    ? "Extratos processados com sucesso (regras locais)."
                    : string.IsNullOrWhiteSpace(result.AiFallbackReason)
                        ? "Extratos processados com sucesso (regras locais + IA)."
                        : "Extratos processados com regras locais (IA em modo fallback).";

                return Ok(GenericResponseEnvelope<StatementResponse>.Success(message, result));
            }
            finally
            {
                foreach (var uploaded in uploadedFiles)
                {
                    uploaded.Dispose();
                }
            }
        }

        /// <summary>
        /// Etapa 2: Recebe a Pré-Planilha (.xlsx) revisada pelo usuário e devolve a Planilha Final + Dashboard + Regras Sugeridas.
        /// </summary>
        [HttpPost(ApiRoutes.Statement.ProcessXls)]
        public async Task<IActionResult> ProcessXls(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest(GenericResponseEnvelope<StatementResponse>.Failure(
                    message: "Arquivo de pré-planilha inválido ou vazio.",
                    errorCode: "FILE_EMPTY",
                    title: "Validação de Upload"));
            }

            using var uploaded = new UploadedFileContent(file.FileName, file.OpenReadStream());
            var result = await _orchestrator.ExecuteFinalExcelOrchestrationAsync(uploaded, cancellationToken);

            return Ok(GenericResponseEnvelope<StatementResponse>.Success(
                message: "Planilha final gerada com sucesso.",
                value: result));
        }

        /// <summary>
        /// Atualiza o catálogo local de regras conhecidas (Archives/expenses.xlsx).
        /// </summary>
        [HttpPost(ApiRoutes.Statement.UploadExpenses)]
        public async Task<IActionResult> UploadExpenses(IFormFile? file, CancellationToken cancellationToken)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest(GenericResponseEnvelope<string>.Failure(
                    message: "Arquivo de despesas inválido ou vazio.",
                    errorCode: "FILE_EMPTY",
                    title: "Validação de Upload"));
            }

            using var uploaded = new UploadedFileContent(file.FileName, file.OpenReadStream());
            await _expenseService.SaveFileAsync(uploaded, cancellationToken);

            return Ok(GenericResponseEnvelope<string>.Success(
                $"{FinancialDomainConstants.DefaultExpensesFileName} atualizado com sucesso no servidor."));
        }

        /// <summary>
        /// Permite baixar a planilha expenses.xlsx vigente no servidor para edição rápida e reenvio.
        /// </summary>
        [HttpGet(ApiRoutes.Statement.DownloadExpenses)]
        public async Task<IActionResult> DownloadExpenses(CancellationToken cancellationToken)
        {
            byte[]? bytes = await _expenseService.GetRawFileAsync(cancellationToken);

            if (bytes == null || bytes.Length == 0)
            {
                return NotFound(GenericResponseEnvelope<string>.Failure(
                    message: $"O arquivo {FinancialDomainConstants.DefaultExpensesFileName} ainda não foi enviado ao servidor.",
                    errorCode: "EXPENSES_NOT_FOUND",
                    title: "Catálogo Não Encontrado"));
            }

            return File(bytes, ExcelLayoutConstants.ExcelContentType, FinancialDomainConstants.DefaultExpensesFileName);
        }
    }
}
