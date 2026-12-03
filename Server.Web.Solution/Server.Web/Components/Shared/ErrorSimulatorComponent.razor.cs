using Financial.Analyzer.Contracts.Constants;
using Microsoft.AspNetCore.Components;
using System.Text.Json;

namespace Server.Web.Components.Shared;

public partial class ErrorSimulatorComponent : ComponentBase
{
    [Inject]
    protected IHttpClientFactory HttpClientFactory { get; set; } = default!;

    protected string ResponseJson { get; set; } = string.Empty;
    protected string LastStatusCode { get; set; } = string.Empty;

    protected async Task CallEndpointAsync(string endpoint)
    {
        ResponseJson = "Consultando endpoint de diagnóstico...";

        try
        {
            var client = HttpClientFactory.CreateClient("FinancialApi");
            using var response = await client.GetAsync($"{ApiRoutes.ErrorSimulator.Base}/{endpoint}");

            LastStatusCode = $"{(int)response.StatusCode} {response.StatusCode}";
            string rawContent = await response.Content.ReadAsStringAsync();

            // Formata o JSON para facilitar a inspeção visual durante estudos e debug
            try
            {
                using var doc = JsonDocument.Parse(rawContent);
                ResponseJson = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
            }
            catch
            {
                ResponseJson = rawContent;
            }
        }
        catch (HttpRequestException ex)
        {
            ResponseJson = $"Erro de conexão com a API: {ex.Message}";
            LastStatusCode = "Falha de Conexão";
        }
        catch (Exception ex)
        {
            ResponseJson = $"Erro inesperado: {ex.Message}";
            LastStatusCode = "Erro Interno";
        }
    }
}
