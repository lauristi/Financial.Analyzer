using Financial.Analyzer.Contracts.Models;
using Server.Api.Models;

namespace Server.Api.Orchestration.Interface
{
    /// <summary>
    /// Processa múltiplos arquivos CSV bancários selecionando o parser apropriado pelo cabeçalho
    /// e devolve a lista unificada de transações juntamente com o relatório de auditoria.
    /// </summary>
    public interface IStatementService
    {
        Task<(List<TransactionModel> Transactions, CsvImportAudit Audit)> ProcessCsvFilesAsync(
            IReadOnlyList<UploadedFileContent> files,
            CancellationToken cancellationToken = default);
    }
}
