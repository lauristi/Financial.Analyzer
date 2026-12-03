using Financial.Analyzer.Contracts.Enums;

namespace Financial.Analyzer.Contracts.Models
{
    /// <summary>
    /// Modelo unificado de transação processada trafegado entre a API e o Front-end Blazor.
    /// Inclui metadados de categorização local, inferência por IA e detecção de duplicidades.
    /// </summary>
    public class SpendingData
    {
        public string? Date { get; set; }
        public string? Subject { get; set; }
        public decimal Value { get; set; }

        public bool IsCredit { get; set; }
        public FinancialType FinancialType { get; set; }

        public string? Category { get; set; }
        public string? CategoryOwner { get; set; }
        public string? Bank { get; set; }
        public string? Score { get; set; }

        // --- Metadados de Rastreabilidade, I.A. e Auditoria ---

        /// <summary>
        /// Indica a origem da classificação (Planilha local, IA, Revisão Manual ou Fallback).
        /// </summary>
        public string? SourceRule { get; set; }

        /// <summary>
        /// Indica se o item foi categorizado pela Inteligência Artificial.
        /// </summary>
        public bool ProcessedByIA { get; set; }

        /// <summary>
        /// Grau de confiança informado pelo modelo de IA (faixa 0.0 a 1.0).
        /// </summary>
        public double? ConfidenceLevel { get; set; }

        /// <summary>
        /// Justificativa curta da IA ou motivo de fallback para facilitar a revisão humana.
        /// </summary>
        public string? IAExplanation { get; set; }

        /// <summary>
        /// Sinaliza potencial lançamento duplicado encontrado ao consolidar múltiplos extratos CSV.
        /// </summary>
        public bool IsPossibleDuplicate { get; set; }
    }
}
