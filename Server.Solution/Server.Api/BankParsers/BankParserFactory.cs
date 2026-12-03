namespace Server.Api.Parsers
{
    /// <summary>
    /// Resolve o parser bancário adequado a partir do cabeçalho CSV e fornece metadados por banco
    /// (como deslocamento de competência), evitando condicionais fixas em serviços consumidores.
    /// </summary>
    public class BankParserFactory
    {
        private readonly IEnumerable<IBankParser> _parsers;

        public BankParserFactory(IEnumerable<IBankParser> parsers)
        {
            _parsers = parsers ?? throw new ArgumentNullException(nameof(parsers));
        }

        public IBankParser? TryGetParser(string headerLine)
            => _parsers.FirstOrDefault(p => p.CanParse(headerLine));

        public IBankParser GetParser(string headerLine)
            => TryGetParser(headerLine)
               ?? throw new NotSupportedException("Formato de extrato bancário não suportado.");

        public int GetCompetencyMonthOffset(string? bankCode)
        {
            if (string.IsNullOrWhiteSpace(bankCode))
                return 0;

            var parser = _parsers.FirstOrDefault(p =>
                p.BankCode.Equals(bankCode.Trim(), StringComparison.OrdinalIgnoreCase));

            return parser?.CompetencyMonthOffset ?? 0;
        }
    }
}
