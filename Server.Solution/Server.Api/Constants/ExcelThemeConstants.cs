using System.Drawing;

namespace Server.Api.Constants
{
    /// <summary>
    /// Paleta visual em tons pastel (alinhada ao Design System Soft Slate da interface web)
    /// para estilização consistente da Pré-Planilha, Planilha Final e aba de Novas Regras Sugeridas.
    /// </summary>
    public static class ExcelThemeConstants
    {
        public const string FontFamily = "Segoe UI";
        public const float BaseFontSize = 10f;
        public const float HeaderFontSize = 10f;
        public const double HeaderRowHeight = 26;
        public const double DataRowHeight = 21;
        public const double GroupHeaderRowHeight = 24;
        // Formato numérico sem símbolo "R$" para manter colunas de valor compactas e limpas
        public const string CurrencyFormat = ExcelLayoutConstants.CurrencyNumberFormat;

        // --- Neutros / Base ---
        public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);      // Slate 900
        public static readonly Color TextSecondary = Color.FromArgb(71, 85, 105);   // Slate 600
        public static readonly Color TextMuted = Color.FromArgb(148, 163, 184);     // Slate 400
        public static readonly Color BorderSoft = Color.FromArgb(226, 232, 240);    // Slate 200
        public static readonly Color BorderHeader = Color.FromArgb(203, 213, 225);  // Slate 300
        public static readonly Color ZebraRowBg = Color.FromArgb(248, 250, 252);    // Slate 50

        // --- Cabeçalhos por Bloco Semântico (Pastel) ---
        public static readonly Color HeaderFinanceBg = Color.FromArgb(219, 234, 254);   // Blue 100
        public static readonly Color HeaderFinanceText = Color.FromArgb(30, 58, 138);   // Blue 900

        public static readonly Color HeaderAiBg = Color.FromArgb(237, 233, 254);        // Violet 100
        public static readonly Color HeaderAiText = Color.FromArgb(76, 29, 149);        // Violet 900

        public static readonly Color HeaderMetaBg = Color.FromArgb(241, 245, 249);      // Slate 100
        public static readonly Color HeaderMetaText = Color.FromArgb(51, 65, 85);       // Slate 700

        public static readonly Color HeaderRulesBg = Color.FromArgb(209, 250, 229);     // Emerald 100
        public static readonly Color HeaderRulesText = Color.FromArgb(6, 95, 70);       // Emerald 900

        // --- Células de IA ---
        public static readonly Color AiCellBg = Color.FromArgb(245, 243, 255);          // Violet 50
        public static readonly Color AiCellText = Color.FromArgb(91, 33, 182);          // Violet 800
        public static readonly Color AiLowConfText = Color.FromArgb(194, 65, 12);       // Orange 700

        // --- Créditos e Débitos ---
        public static readonly Color CreditBg = Color.FromArgb(236, 253, 245);          // Emerald 50
        public static readonly Color CreditText = Color.FromArgb(4, 120, 87);           // Emerald 700
        public static readonly Color DebitText = Color.FromArgb(185, 28, 28);           // Red 700

        // --- Scores (Pastel) ---
        public static readonly Color ScoreHighBg = Color.FromArgb(254, 226, 226);       // Red 100
        public static readonly Color ScoreHighText = Color.FromArgb(153, 27, 27);       // Red 800
        public static readonly Color ScoreMediumBg = Color.FromArgb(254, 243, 199);     // Amber 100
        public static readonly Color ScoreMediumText = Color.FromArgb(146, 64, 14);     // Amber 800
        public static readonly Color ScoreLowBg = Color.FromArgb(241, 245, 249);        // Slate 100
        public static readonly Color ScoreLowText = Color.FromArgb(71, 85, 105);        // Slate 600

        // --- Pendência (???) e Possível Duplicata ---
        public static readonly Color PendingBg = Color.FromArgb(254, 243, 199);         // Amber 100
        public static readonly Color PendingText = Color.FromArgb(146, 64, 14);         // Amber 800
        public static readonly Color DuplicateRowBg = Color.FromArgb(254, 249, 195);    // Yellow 100
        public static readonly Color DuplicateBadgeBg = Color.FromArgb(254, 240, 138);  // Yellow 200
        public static readonly Color DuplicateText = Color.FromArgb(133, 77, 14);       // Yellow 800

        // --- Planilha Final (Grupos e Totais) ---
        public static readonly Color FinalGroupHeaderBg = Color.FromArgb(224, 231, 255); // Indigo 100
        public static readonly Color FinalGroupHeaderText = Color.FromArgb(30, 41, 59);  // Slate 800
        public static readonly Color FinalSummaryBg = Color.FromArgb(241, 245, 249);     // Slate 100
        public static readonly Color FinalSummaryText = Color.FromArgb(15, 23, 42);      // Slate 900
    }
}
