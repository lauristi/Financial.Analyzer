using Server.Api.Infrastructure.Interface;
using System.Globalization;
using System.Text;

namespace Server.Api.Infrastructure
{
    /// <summary>
    /// Implementação enxuta e determinística de higienização de textos e valores financeiros.
    /// Detecta explicitamente o separador decimal (',' vs '.') para nunca confundir vírgula decimal
    /// brasileira ("25,00") com separador de milhar americano (o que multiplicaria o valor por 100).
    /// </summary>
    public class DataSanitizerService : IDataSanitizerService
    {
        private static readonly CultureInfo PtBrCulture = new("pt-BR");

        private const NumberStyles MonetaryStyles =
            NumberStyles.AllowLeadingSign |
            NumberStyles.AllowTrailingSign |
            NumberStyles.AllowThousands |
            NumberStyles.AllowDecimalPoint |
            NumberStyles.AllowLeadingWhite |
            NumberStyles.AllowTrailingWhite;

        public string NormalizeForComparison(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            // Decompõe caracteres acentuados (FormD) e descarta marcas diacríticas (NonSpacingMark)
            string decomposed = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);

            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(c);
                }
            }

            string cleaned = sb.ToString().Normalize(NormalizationForm.FormC).Trim().ToUpperInvariant();
            return string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        public bool TryParseDecimal(string? rawValue, CultureInfo primaryCulture, out decimal result)
        {
            result = 0m;

            if (string.IsNullOrWhiteSpace(rawValue))
                return false;

            string cleaned = rawValue
                .Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("\"", string.Empty)
                .Replace(" ", string.Empty)
                .Trim();

            if (string.IsNullOrWhiteSpace(cleaned))
                return false;

            // Determina a cultura correta inspecionando os separadores presentes na string numérica
            CultureInfo detectedCulture = DetectMonetaryCulture(cleaned, primaryCulture);

            if (decimal.TryParse(cleaned, MonetaryStyles, detectedCulture, out result))
            {
                return true;
            }

            var fallbackCulture = detectedCulture.Name.Equals(PtBrCulture.Name, StringComparison.OrdinalIgnoreCase)
                ? CultureInfo.InvariantCulture
                : PtBrCulture;

            return decimal.TryParse(cleaned, MonetaryStyles, fallbackCulture, out result);
        }

        private static CultureInfo DetectMonetaryCulture(string value, CultureInfo primaryCulture)
        {
            // Remove sinais (+/-) nas extremidades apenas para medir a posição dos dígitos após o separador
            string digitsPart = value.Trim('+', '-');

            int lastComma = digitsPart.LastIndexOf(',');
            int lastDot = digitsPart.LastIndexOf('.');

            // Caso 1: contém ponto E vírgula -> o separador mais à direita é sempre o decimal
            if (lastComma >= 0 && lastDot >= 0)
            {
                return lastComma > lastDot ? PtBrCulture : CultureInfo.InvariantCulture;
            }

            // Caso 2: contém apenas vírgula (ex.: "25,00", "-1250,50", "1,500")
            if (lastComma >= 0)
            {
                int digitsAfterComma = digitsPart.Length - lastComma - 1;
                // 1 ou 2 casas após a vírgula são inequivocamente centavos no formato brasileiro (pt-BR)
                if (digitsAfterComma is 1 or 2)
                    return PtBrCulture;

                return primaryCulture;
            }

            // Caso 3: contém apenas ponto (ex.: "25.00", "-1250.50", "1.500")
            if (lastDot >= 0)
            {
                int digitsAfterDot = digitsPart.Length - lastDot - 1;
                // 1 ou 2 casas após o ponto são inequivocamente centavos no formato internacional (Invariant)
                if (digitsAfterDot is 1 or 2)
                    return CultureInfo.InvariantCulture;

                return primaryCulture;
            }

            return primaryCulture;
        }
    }
}
