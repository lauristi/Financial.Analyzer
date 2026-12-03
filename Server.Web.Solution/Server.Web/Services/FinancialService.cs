using Core.HttpHandleResults.Responses;
using Financial.Analyzer.Contracts.Constants;
using Financial.Analyzer.Contracts.Models;
using Server.Web.Infrastructure;
using Server.Web.Services.Interfaces;

/// <summary>
/// Typed HttpClient que encapsula as chamadas à Server.Api usando rotas centralizadas em <see cref="ApiRoutes"/>.
/// </summary>
public class FinancialService : BaseHttpClient, IFinancialService
{
    public FinancialService(HttpClient http) : base(http)
    {
    }

    public async Task<GenericResponseEnvelope<StatementResponse>> ProcessStatementAsync(MultipartFormDataContent content, bool useAi = false)
    {
        string route = $"{ApiRoutes.Statement.ProcessCsv}?useAi={useAi.ToString().ToLowerInvariant()}";
        using var response = await _http.PostAsync(route, content);
        return await HandleResponse<StatementResponse>(response);
    }

    public async Task<GenericResponseEnvelope<StatementResponse>> UploadExcelAsync(MultipartFormDataContent content)
    {
        using var response = await _http.PostAsync(ApiRoutes.Statement.ProcessXls, content);
        return await HandleResponse<StatementResponse>(response);
    }

    public async Task<GenericResponseEnvelope<string>> UploadExpensesAsync(MultipartFormDataContent content)
    {
        using var response = await _http.PostAsync(ApiRoutes.Statement.UploadExpenses, content);
        return await HandleResponse<string>(response);
    }

    public async Task<GenericResponseEnvelope<byte[]>> DownloadExpensesAsync()
    {
        try
        {
            using var response = await _http.GetAsync(ApiRoutes.Statement.DownloadExpenses);

            if (!response.IsSuccessStatusCode)
            {
                return await HandleResponse<byte[]>(response);
            }

            byte[] bytes = await response.Content.ReadAsByteArrayAsync();
            return GenericResponseEnvelope<byte[]>.Success("Planilha de despesas obtida com sucesso.", bytes);
        }
        catch (Exception ex)
        {
            return GenericResponseEnvelope<byte[]>.Failure(
                message: $"Falha ao baixar {FinancialDomainConstants.DefaultExpensesFileName}: {ex.Message}",
                errorCode: "DOWNLOAD_EXPENSES_ERROR");
        }
    }
}
