using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Microsoft.AspNetCore.Components;

namespace Server.Web.Components.Shared;

public partial class TransactionPreviewComponent : ComponentBase
{
    [Parameter] public List<SpendingData> Transactions { get; set; } = new();
    [Parameter] public CsvImportAudit? ImportAudit { get; set; }
    [Parameter] public List<SuggestedExpenseRule> SuggestedRules { get; set; } = new();

    protected string ActiveFilter { get; set; } = "all";
    protected string SearchTerm { get; set; } = string.Empty;

    protected int PendingCount => Transactions.Count(IsPending);
    protected int AiCount => Transactions.Count(x => x.ProcessedByIA);
    protected int DuplicateCount => Transactions.Count(x => x.IsPossibleDuplicate);

    protected List<SpendingData> FilteredTransactions
    {
        get
        {
            IEnumerable<SpendingData> query = Transactions;

            query = ActiveFilter switch
            {
                "pending" => query.Where(IsPending),
                "ai" => query.Where(x => x.ProcessedByIA),
                "dup" => query.Where(x => x.IsPossibleDuplicate),
                _ => query
            };

            if (!string.IsNullOrWhiteSpace(SearchTerm))
            {
                string term = SearchTerm.Trim();
                query = query.Where(x =>
                    (x.Subject?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (x.Category?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (x.Bank?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            return query.ToList();
        }
    }

    private static bool IsPending(SpendingData item)
        => string.IsNullOrWhiteSpace(item.Category) || item.Category == FinancialDomainConstants.PendingCategory;
}
