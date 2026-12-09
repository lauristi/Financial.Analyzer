namespace Server.Api.Constants
{
    /// <summary>
    /// Centraliza nomes de pastas, abas, cabeçalhos, formatos e índices de coluna das planilhas Excel.
    /// Evita números mágicos espalhados entre escrita da Pré-Planilha e leitura/escrita da Planilha Final.
    /// </summary>
    public static class ExcelLayoutConstants
    {
        public const string ArchivesFolderName = "Archives";
        public const string PreFormFilePrefix = "preForm";
        public const string FinalFilePrefix = "final";
        public const string FallbackArchiveName = "00-MONTH.xlsx";

        public const string PreFormSheetName = "Lançamentos";
        public const string FinalSheetName = "Resumo de Gastos";
        public const string AllTransactionsSheetName = "Todos os Lançamentos";
        public const string SuggestedRulesSheetName = "Novas Regras Sugeridas";

        public const string DateDisplayFormat = "dd/MM/yyyy";
        public const string GroupTableNamePrefix = "Tbl_";
        public const string AllTransactionsTableName = "Tbl_TodosLancamentos";

        public const string CurrencyNumberFormat = "#,##0.00";
        public const string PercentNumberFormat = "0%";
        public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        public static readonly string[] AcceptedDateFormats =
        {
            "dd/MM/yyyy",
            "dd-MM-yyyy",
            "yyyy-MM-dd",
            "d/M/yyyy",
            "d-M-yyyy"
        };

        /// <summary>
        /// Índices base-1 das colunas da Pré-Planilha (gerada na Etapa 1 e reenviada na Etapa 2).
        /// </summary>
        public static class PreFormColumns
        {
            public const int Date = 1;
            public const int Bank = 2;
            public const int Subject = 3;
            public const int Category = 4;
            public const int CategoryOwner = 5;
            public const int Value = 6;
            public const int Score = 7;
            public const int SourceRule = 8;
            public const int ConfidenceLevel = 9;
            public const int IaExplanation = 10;
            public const int IsCredit = 11;
            public const int FinancialType = 12;
            public const int IsPossibleDuplicate = 13;

            public static readonly string[] VisibleHeaders =
            {
                "Data",
                "Banco",
                "Descrição",
                "Categoria",
                "Dono",
                "Valor",
                "Score",
                "Origem",
                "IA: Confiança",
                "IA: Justificativa",
                "Crédito?",
                "Tipo",
                "Duplicata?"
            };
        }

        /// <summary>
        /// Ordem fixa obrigatória dos grupos principais de despesas na Planilha Final
        /// (tanto no bloco de Resumo Totalizado quanto nos Grupos Abertos).
        /// </summary>
        public static readonly string[] PrimaryExpenseGroupOrder =
        {
            "CASA",
            "FARMACIA",
            "MERCADO",
            "PADARIA",
            "QUITANDA",
            "DIVA",
            "RICARDO"
        };

        /// <summary>
        /// Ordem fixa do segundo bloco de resumo (movimentações financeiras separadas das despesas).
        /// </summary>
        public static readonly string[] FinancialMovementGroupOrder =
        {
            "CREDITO",
            "SAQUE",
            "RESGATE"
        };

        /// <summary>
        /// Categorias consideradas receitas reais no totalizador "CRÉDITOS" do Bloco 1.
        /// Evita que compras ou pré-planilhas legadas com flag IsCredit incorreta inflem os créditos.
        /// </summary>
        public static readonly string[] CreditSummaryGroupKeys =
        {
            "CREDITO",
            "ALUGUEL"
        };

        /// <summary>
        /// Índices base-1 e rótulos das colunas da Planilha Final agrupada por categoria
        /// e da aba auxiliar "Todos os Lançamentos".
        /// </summary>
        public static class FinalColumns
        {
            public const int Date = 1;
            public const int Bank = 2;
            public const int Subject = 3;
            public const int Category = 4;
            public const int CategoryOwner = 5;
            public const int Value = 6;
            public const int Score = 7;

            public const string DateHeader = "DATA";
            public const string BankHeader = "BANCO";
            public const string SubjectHeader = "DESCRIÇÃO";
            public const string CategoryHeader = "CATEGORIA";
            public const string CategoryOwnerHeader = "DONO";
            public const string ValueHeader = "VALOR";
            public const string ScoreHeader = "SCORE";
        }
    }
}
