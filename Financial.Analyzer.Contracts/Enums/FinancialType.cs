namespace Financial.Analyzer.Contracts.Enums
{
    /// <summary>
    /// Define a classificação financeira auxiliar associada a cada lançamento de extrato.
    /// </summary>
    public enum FinancialType
    {
        Ignore = 0,
        ExtraDebit = 1,
        SupermarketDebit = 2,
        PharmacyDebit = 3,
        UnknownCredit = 4,
        UnknownDebit = 5
    }
}
