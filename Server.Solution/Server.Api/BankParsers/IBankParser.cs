using Server.Api.Models;
using System.Text;

namespace Server.Api.Parsers
{
    /// <summary>
    /// Contrato extensível para parsers de extratos bancários em CSV.
    /// Cada banco encapsula seu próprio encoding, detecção de cabeçalho e regra de competência,
    /// permitindo adicionar novos bancos apenas registrando uma nova classe no container de DI.
    /// </summary>
    public interface IBankParser
    {
        /// <summary>
        /// Código canônico do banco (ex.: "BB", "Nubank", "Itau").
        /// </summary>
        string BankCode { get; }

        /// <summary>
        /// Codificação esperada do arquivo CSV exportado pelo banco (ex.: ISO-8859-1 ou UTF-8).
        /// </summary>
        Encoding FileEncoding { get; }

        /// <summary>
        /// Deslocamento em meses aplicado ao nome do arquivo Excel de competência (ex.: +1 para BB, 0 padrão).
        /// </summary>
        int CompetencyMonthOffset { get; }

        /// <summary>
        /// Verifica se a assinatura do cabeçalho pertence a este banco.
        /// </summary>
        bool CanParse(string headerLine);

        /// <summary>
        /// Lê todas as linhas de dados após o cabeçalho e retorna transações + relatório de auditoria.
        /// </summary>
        Task<BankParseResult> ParseAsync(
            StreamReader reader,
            string headerLine,
            string fileName,
            CancellationToken cancellationToken = default);
    }
}
