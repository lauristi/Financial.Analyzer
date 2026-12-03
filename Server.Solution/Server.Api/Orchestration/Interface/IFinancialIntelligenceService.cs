using Financial.Analyzer.Contracts.Models;
using Server.Api.Models;

namespace Server.Api.Orchestration.Interface
{
    /// <summary>
    /// Concentra a inteligência de categorização local (expenses.xlsx), classificação probabilística via IA,
    /// detecção de duplicidades, cálculo do Dashboard e sugestão de novas regras.
    /// </summary>
    public interface IFinancialIntelligenceService
    {
        StatementResponse AnalyzeSpending(List<SpendingData> extractedTransactions, List<Expense> expenses);

        /// <summary>
        /// Identifica e sinaliza possíveis lançamentos duplicados em uma mesma importação.
        /// Retorna a quantidade de itens marcados como possível duplicata.
        /// </summary>
        int MarkPossibleDuplicates(List<SpendingData> spendingList);

        /// <summary>
        /// Envia itens ainda sem categoria para o serviço de IA e retorna a lista atualizada
        /// acompanhada de um eventual motivo de fallback (nulo quando a IA responder com sucesso).
        /// </summary>
        Task<(List<SpendingData> Items, string? FallbackReason)> AnalyzeSpendingUsingIAAsync(
            List<SpendingData> spendingList,
            CancellationToken cancellationToken = default);

        void GenerateDashboardTotals(StatementResponse processedData);

        /// <summary>
        /// Extrai sugestões de novas regras (Origem | Grupo | SubGrupo) a partir de lançamentos
        /// categorizados manualmente na pré-planilha que ainda não constam em expenses.xlsx.
        /// </summary>
        List<SuggestedExpenseRule> ExtractSuggestedRules(List<SpendingData> reviewedItems, List<Expense> existingExpenses);
    }
}
