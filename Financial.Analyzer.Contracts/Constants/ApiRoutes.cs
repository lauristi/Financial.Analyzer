namespace Financial.Analyzer.Contracts.Constants
{
    /// <summary>
    /// Centraliza todas as rotas HTTP da API para evitar duplicação de strings entre Controllers e o cliente Web.
    /// Qualquer alteração de rota aqui reflete automaticamente em ambos os projetos em tempo de compilação.
    /// </summary>
    public static class ApiRoutes
    {
        public static class Statement
        {
            public const string ProcessCsv = "api/statement/processCsv";
            public const string ProcessXls = "api/statement/processXls";
            public const string UploadExpenses = "api/statement/uploadExpenses";
            public const string DownloadExpenses = "api/statement/downloadExpenses";
        }

        public static class ErrorSimulator
        {
            public const string Base = "api/ErrorSimulator";
        }
    }
}
