using Core.HttpHandleResults.Middlewares;
using Core.IA.Agente.Extensions;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.OpenApi;
using OfficeOpenXml;
using Server.Api.Infrastructure;
using Server.Api.Infrastructure.Interface;
using Server.Api.Orchestration;
using Server.Api.Orchestration.Contracts;
using Server.Api.Orchestration.Interface;
using Server.Api.Parsers;
using Server.Api.Services;
using Server.Api.Services.Interfaces;
using System.Globalization;

var builder = WebApplication.CreateBuilder(args);

// Registro de provedor para suporte a codificações legadas (ex.: ISO-8859-1 em CSVs do Banco do Brasil)
System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

#region 01. Configurações de Infraestrutura, Segredos e Host

builder.Logging.ClearProviders();
builder.Logging.AddConsole();

// Carrega segredos locais (opcional) e sobrescreve com variáveis de ambiente (.env / Docker / Jenkins)
builder.Configuration
    .AddJsonFile("appsettings.Secrets.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

// Configura licença EPPlus 8+ a partir da configuração (evita hardcode nominal no código-fonte)
string epplusLicense = builder.Configuration["EPPlus:ExcelPackage:License"] ?? "NonCommercialPersonal:FinancialAnalyzer";
string licenseOwner = epplusLicense.Contains(':') ? epplusLicense.Split(':', 2)[1] : epplusLicense;
ExcelPackage.License.SetNonCommercialPersonal(string.IsNullOrWhiteSpace(licenseOwner) ? "FinancialAnalyzer" : licenseOwner);

string appRootPath = builder.Environment.ContentRootPath;
int bindPort = int.TryParse(builder.Configuration["ConnectionSettings:BindPort"], out int parsedPort) && parsedPort > 0
    ? parsedPort
    : 5020;

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(bindPort);
});

if (!builder.Environment.IsDevelopment())
{
    builder.WebHost.UseStaticWebAssets();
}

#endregion 01. Configurações de Infraestrutura, Segredos e Host

#region 02. Parsers de Extratos Bancários (Extensível via DI)

// Para adicionar um novo banco, basta criar uma classe herdando de BaseBankCsvParser e registrá-la aqui.
builder.Services.AddScoped<IBankParser, BbBankParser>();
builder.Services.AddScoped<IBankParser, BbNewLayoutBankParser>();
builder.Services.AddScoped<IBankParser, NubankParser>();
builder.Services.AddScoped<BankParserFactory>();

#endregion 02. Parsers de Extratos Bancários

#region 03. Serviços de Domínio e Orquestração

builder.Services.AddScoped<IDataSanitizerService, DataSanitizerService>();
builder.Services.AddScoped<IExpenseService>(_ => new ExpenseService(appRootPath));
builder.Services.AddScoped<IStatementService, StatementService>();
builder.Services.AddScoped<IFinancialIntelligenceService, FinancialIntelligenceService>();
builder.Services.AddScoped<IStatementXlsService, StatementXlsService>();
builder.Services.AddScoped<IFinancialOrchestrator, FinancialOrchestrator>();

#endregion 03. Serviços de Domínio e Orquestração

#region 04. Motor de IA Compartilhado (Core.Ai.Agent)

// Registra opções AiSettings, HttpClient gerenciado, drivers, fábrica e IAiCoreAgentService
builder.Services.AddAiAgentConfiguration(builder.Configuration);

#endregion 04. Motor de IA Compartilhado

#region 05. Controladores, JSON e OpenAPI/Swagger

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = null;
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Financial Analyzer API",
        Version = "v1",
        Description = "API para processamento de extratos bancários CSV, categorização híbrida e geração de planilhas Excel."
    });

    options.ResolveConflictingActions(apiDescriptions => apiDescriptions.First());
});

#endregion 05. Controladores, JSON e OpenAPI/Swagger

var app = builder.Build();

#region 06. Pipeline de Middlewares HTTP

// 1. Headers de Proxy Reverso (Nginx/Docker) devem ser aplicados antes de qualquer outro middleware
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

// 2. Malha global de exceções (padroniza HTTP 500 em GenericResponseEnvelope<object>)
app.UseMiddleware<GlobalExceptionMiddleware>();

// 3. Cultura pt-BR
var supportedCultures = new[] { new CultureInfo("pt-BR") };
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("pt-BR"),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures
});

CultureInfo.DefaultThreadCurrentCulture = supportedCultures[0];
CultureInfo.DefaultThreadCurrentUICulture = supportedCultures[0];

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Financial Analyzer V1");
    c.RoutePrefix = "swagger";
});

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger/index.html"))
    .ExcludeFromDescription();

#endregion 06. Pipeline de Middlewares HTTP

app.Run();
