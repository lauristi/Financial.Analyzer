using Financial.Analyzer.Contracts.Models;

namespace Server.Api.Models
{
    /// <summary>
    /// Resultado estruturado do parsing de um único arquivo CSV bancário.
    /// Carrega tanto as transações extraídas quanto o relatório de auditoria (linhas ignoradas e erros).
    /// </summary>
    public class BankParseResult
    {
        public List<TransactionModel> Transactions { get; set; } = new();
        public CsvFileAuditSummary Audit { get; set; } = new();
    }
}
