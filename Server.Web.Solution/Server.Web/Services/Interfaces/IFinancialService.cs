using Core.HttpHandleResults.Responses;
using Financial.Analyzer.Contracts.Models;

namespace Server.Web.Services.Interfaces
{
    /// <summary>
    /// Contrato do cliente HTTP responsável pelas operações financeiras junto à Server.Api.
    /// </summary>
    public interface IFinancialService
    {
        Task<GenericResponseEnvelope<StatementResponse>> ProcessStatementAsync(MultipartFormDataContent content, bool useAi = false);

        Task<GenericResponseEnvelope<StatementResponse>> UploadExcelAsync(MultipartFormDataContent content);

        Task<GenericResponseEnvelope<string>> UploadExpensesAsync(MultipartFormDataContent content);

        Task<GenericResponseEnvelope<byte[]>> DownloadExpensesAsync();
    }
}
