namespace Financial.Analyzer.Contracts.Models
{
    /// <summary>
    /// Representa uma nova regra sugerida para incorporação futura na planilha expenses.xlsx,
    /// gerada a partir de descrições categorizadas manualmente (ou via IA) ainda ausentes no catálogo.
    /// </summary>
    public class SuggestedExpenseRule
    {
        public string Origin { get; set; } = string.Empty;
        public string Group { get; set; } = string.Empty;
        public string SubGroup { get; set; } = string.Empty;
        public int Occurrences { get; set; }
    }
}
