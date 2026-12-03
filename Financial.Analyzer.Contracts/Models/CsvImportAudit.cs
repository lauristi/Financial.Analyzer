namespace Financial.Analyzer.Contracts.Models
{
    /// <summary>
    /// Consolida a auditoria de leitura dos extratos CSV para que o usuário tenha total transparência
    /// sobre linhas importadas, linhas ignoradas por regra (ex.: saldos) e eventuais erros de formato.
    /// </summary>
    public class CsvImportAudit
    {
        public int TotalFilesProcessed { get; set; }
        public int TotalTransactionsImported { get; set; }
        public int TotalIgnoredRows { get; set; }
        public int TotalErrorRows { get; set; }
        public int TotalPossibleDuplicates { get; set; }
        public List<CsvFileAuditSummary> FileSummaries { get; set; } = new();
    }

    /// <summary>
    /// Resumo individual de auditoria para cada arquivo CSV enviado na importação.
    /// </summary>
    public class CsvFileAuditSummary
    {
        public string FileName { get; set; } = string.Empty;
        public string DetectedBank { get; set; } = string.Empty;
        public bool IsSupported { get; set; } = true;
        public int ImportedCount { get; set; }
        public int IgnoredCount { get; set; }
        public List<CsvLineIssue> Errors { get; set; } = new();
    }

    /// <summary>
    /// Detalha uma linha específica de CSV que não pôde ser interpretada corretamente.
    /// </summary>
    public class CsvLineIssue
    {
        public int LineNumber { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string RawContent { get; set; } = string.Empty;
    }
}
