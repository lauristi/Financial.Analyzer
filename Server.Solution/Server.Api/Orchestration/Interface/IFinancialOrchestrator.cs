using Financial.Analyzer.Contracts.Models;
using Server.Api.Models;

namespace Server.Api.Orchestration.Interface
{
    /// <summary>
    /// Orquestrador principal das duas etapas do fluxo Human-in-the-Loop:
    /// Etapa 1 (CSVs bancários -> Pré-Planilha) e Etapa 2 (Pré-Planilha revisada -> Planilha Final).
    /// </summary>
    public interface IFinancialOrchestrator
    {
        Task<StatementResponse> ExecuteOrchestrationAsync(
            IReadOnlyList<UploadedFileContent> files,
            bool useAi = false,
            CancellationToken cancellationToken = default);

        Task<StatementResponse> ExecuteFinalExcelOrchestrationAsync(
            UploadedFileContent reviewedExcelFile,
            CancellationToken cancellationToken = default);
    }
}
