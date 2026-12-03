using System.Globalization;

namespace Server.Api.Infrastructure.Interface
{
    /// <summary>
    /// Utilitário centralizado para normalização textual (comparações insensíveis a acento/caixa)
    /// e conversão segura de valores monetários provenientes de diferentes bancos.
    /// </summary>
    public interface IDataSanitizerService
    {
        /// <summary>
        /// Remove acentos, normaliza espaços e converte para maiúsculas.
        /// Ideal para comparar descrições bancárias, cabeçalhos CSV e regras da planilha expenses.xlsx.
        /// </summary>
        string NormalizeForComparison(string? text);

        /// <summary>
        /// Converte strings monetárias (ex.: "-1.250,50", "1250.50", "150,00-", "R$ 89,90") em <see cref="decimal"/>
        /// preservando o sinal original e respeitando a cultura prioritária informada pelo parser do banco.
        /// </summary>
        bool TryParseDecimal(string? rawValue, CultureInfo primaryCulture, out decimal result);
    }
}
