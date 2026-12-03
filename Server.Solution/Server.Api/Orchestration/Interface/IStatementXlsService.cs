using Financial.Analyzer.Contracts.Models;
using Server.Api.Models;

namespace Server.Api.Orchestration.Interface
{
    /// <summary>
    /// Responsável pela leitura e geração 100% em memória (stateless) das planilhas Excel
    /// da Etapa 1 (Pré-Planilha) e da Etapa 2 (Planilha Final + aba de novas regras sugeridas).
    /// </summary>
    public interface IStatementXlsService
    {
        Task<StatementResponse> CreatePreFormatedExcelAsync(
            StatementResponse statementResponse,
            CancellationToken cancellationToken = default);

        Task<List<SpendingData>> ReadReviewedPreFormExcelAsync(
            UploadedFileContent file,
            CancellationToken cancellationToken = default);

        Task<StatementResponse> CreateFinalExcelAsync(
            StatementResponse statementResponse,
            CancellationToken cancellationToken = default);
    }
}
