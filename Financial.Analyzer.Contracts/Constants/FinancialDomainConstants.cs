namespace Financial.Analyzer.Contracts.Constants
{
    /// <summary>
    /// Constantes de domínio compartilhadas entre Back-end e Front-end.
    /// Evita "strings mágicas" espalhadas nas regras de categorização, score, alertas e uploads.
    /// </summary>
    public static class FinancialDomainConstants
    {
        // --- Categorias Especiais ---
        public const string PendingCategory = "???";
        public const string UncategorizedLabel = "Sem categoria";
        public const string InternalTransferCategory = "MOVIMENTACAO INTERNA";
        public const string CreditCategory = "CREDITO";

        // --- Níveis de Score de Impacto Financeiro ---
        public const string ScoreLow = "BAIXO";
        public const string ScoreMedium = "MÉDIO";
        public const string ScoreHigh = "ALTO";

        public const decimal LowScoreMaxValue = 50m;
        public const decimal MediumScoreMaxValue = 150m;

        // --- Rótulos de Origem da Classificação (Rastreabilidade) ---
        public const string SourceRuleLocal = "Regra Local (Planilha)";
        public const string SourceRuleAi = "Usando Serviço de I.A.";
        public const string SourceRulePending = "Pendente de Classificação";
        public const string SourceRuleManual = "Revisão Manual";

        // --- Limites e Formatos Compartilhados ---
        public const long MaxUploadFileSizeBytes = 20 * 1024 * 1024; // 20 MB
        public const double LowAiConfidenceThreshold = 0.6;
        public const string DefaultDateFormat = "dd/MM/yyyy";
        public const string DefaultExpensesFileName = "expenses.xlsx";
    }
}
