using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Microsoft.AspNetCore.Components;

namespace Server.Web.Components.Shared;

public partial class FinancialDashboardComponent : ComponentBase
{
    [Parameter]
    public List<FinancialDashboard> Data { get; set; } = new();

    [Parameter]
    public List<SpendingData> Transactions { get; set; } = new();

    protected decimal TotalCredits => Transactions.Where(x => x.Value > 0).Sum(x => x.Value);
    protected decimal TotalDebits => Transactions.Where(x => x.Value < 0).Sum(x => Math.Abs(x.Value));
    protected decimal NetBalance => TotalCredits - TotalDebits;

    protected int PendingCount => Transactions.Count(x =>
        string.IsNullOrWhiteSpace(x.Category) || x.Category == FinancialDomainConstants.PendingCategory);

    protected int AiClassifiedCount => Transactions.Count(x => x.ProcessedByIA);

    private decimal MaxAbsTotal => Data.Count > 0
        ? Math.Max(1m, Data.Sum(x => Math.Abs(x.Total)))
        : 1m;

    protected double GetSharePercent(FinancialDashboard item)
    {
        if (MaxAbsTotal <= 0)
            return 0;

        return (double)(Math.Abs(item.Total) / MaxAbsTotal * 100m);
    }

    protected static string GetCategoryTone(FinancialDashboard item)
    {
        string cat = item.Category?.ToUpperInvariant().Trim() ?? string.Empty;

        if (cat == FinancialDomainConstants.PendingCategory || cat == "SEM CATEGORIA")
            return "tone-warning";

        if (cat.Contains("CREDITO") || cat.Contains("CRÉDITO") || item.Total > 0)
            return "tone-success";

        if (cat.Contains("INTERNA"))
            return "tone-amber";

        if (cat.Contains("RESGATE") || cat.Contains("SAQUE"))
            return "tone-danger";

        return "tone-primary";
    }
}
