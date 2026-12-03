namespace Financial.Analyzer.Contracts.Models
{
    /// <summary>
    /// Contrato unificado de resposta dos endpoints de processamento de extratos (Etapa 1 e Etapa 2).
    /// Substitui as antigas classes duplicadas StatementResponse (API) e StatementResult (Web).
    /// </summary>
    public class StatementResponse
    {
        public List<SpendingData> SpendingDataList { get; set; } = new();
        public List<FinancialDashboard> Dashboard { get; set; } = new();
        public CsvImportAudit? ImportAudit { get; set; }
        public List<SuggestedExpenseRule> SuggestedRules { get; set; } = new();

        /// <summary>
        /// Nome sugerido do arquivo Excel gerado para download direto no navegador.
        /// </summary>
        public string FileName { get; set; } = string.Empty;

        /// <summary>
        /// Mantido por retrocompatibilidade; quando gerado em memória contém o mesmo valor de <see cref="FileName"/>.
        /// </summary>
        public string FilePath { get; set; } = string.Empty;

        /// <summary>
        /// Conteúdo binário da planilha .xlsx codificado em Base64.
        /// </summary>
        public string FileBase64 { get; set; } = string.Empty;

        /// <summary>
        /// Quando preenchido, indica que a etapa de IA degradou para fallback local e informa o motivo.
        /// </summary>
        public string? AiFallbackReason { get; set; }
    }
}
