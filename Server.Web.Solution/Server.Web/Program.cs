using Blazored.LocalStorage;
using Financial.Analyzer.Contracts.Constants;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using NLog.Extensions.Logging;
using Server.Web.Components;
using Server.Web.Service.Interface;
using Server.Web.Services.Interfaces;
using System.Globalization;

var builder = WebApplication.CreateBuilder(args);

#region 1. Configurações de Infraestrutura (Logging, Variáveis e Kestrel)

builder.Logging.AddNLog();

builder.Configuration.AddEnvironmentVariables();

var configuration = builder.Configuration;

// Resolve a URL base da API tratando strings vazias ("") vindas do appsettings.json base
string apiBaseAddress = new[]
{
    configuration["WEB_ConnectionSettings:ApiBaseAddress"],
    configuration["ConnectionSettings:ApiBaseAddress"],
    "http://localhost:5020"
}.First(v => !string.IsNullOrWhiteSpace(v))!;

int bindPort = int.TryParse(configuration["ConnectionSettings:BindPort"], out int parsedPort) && parsedPort > 0
    ? parsedPort
    : 5021;

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(bindPort);
});

if (!builder.Environment.IsDevelopment())
{
    builder.WebHost.UseStaticWebAssets();
}

#endregion 1. Configurações de Infraestrutura

#region 2. Injeção de Dependências (Blazor, Typed HttpClient e Serviços)

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Limite de mensagens SignalR alinhado à constante compartilhada de upload (20 MB)
builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(options =>
{
    options.MaximumReceiveMessageSize = FinancialDomainConstants.MaxUploadFileSizeBytes;
});

// Typed HttpClient gerenciado por IHttpClientFactory (evita exaustão de sockets e respeita renovação de DNS)
builder.Services.AddHttpClient<IFinancialService, FinancialService>(client =>
{
    client.BaseAddress = new Uri(apiBaseAddress);
    // Timeout estendido para acomodar processamento em lote de modelos de IA locais (ex.: DeepSeek)
    client.Timeout = TimeSpan.FromMinutes(3);
});

// Cliente nomeado para o Simulador de Erros (diagnóstico)
builder.Services.AddHttpClient("FinancialApi", client =>
{
    client.BaseAddress = new Uri(apiBaseAddress);
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddScoped<IFileService, FileService>();
builder.Services.AddScoped<IAlertService, AlertService>();
builder.Services.AddBlazoredLocalStorage();

#endregion 2. Injeção de Dependências

var app = builder.Build();

#region 3. Pipeline de Requisições HTTP

// Headers de Proxy (Nginx/Docker) aplicados no início do pipeline
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

// Cultura pt-BR consistente para formatação monetária (R$) e datas
var supportedCultures = new[] { new CultureInfo("pt-BR") };
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("pt-BR"),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures
});

CultureInfo.DefaultThreadCurrentCulture = supportedCultures[0];
CultureInfo.DefaultThreadCurrentUICulture = supportedCultures[0];

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

#endregion 3. Pipeline de Requisições HTTP

app.Run();
