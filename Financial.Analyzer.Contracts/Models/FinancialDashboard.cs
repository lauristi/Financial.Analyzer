namespace Financial.Analyzer.Contracts.Models
{
    /// <summary>
    /// Representa o consolidado financeiro agrupado por categoria para exibição no Dashboard.
    /// </summary>
    public class FinancialDashboard
    {
        public string Category { get; set; } = string.Empty;
        public decimal Total { get; set; }
        public int TransactionCount { get; set; }
    }
}
