# Financial Analyzer — Intelligent Statement Processor

O **Financial Analyzer** é uma solução em **.NET 8 (C#)** voltada à consolidação, auditoria e categorização de extratos bancários em `.csv` provenientes de múltiplas instituições financeiras, com geração de relatórios formatados em Excel (`.xlsx`), interface web em **Blazor Interactive Server** e suporte opcional a **Inteligência Artificial (Local e Cloud)**.

O projeto combina uso real em ambiente de *homelab* (Docker + Jenkins) com boas práticas de arquitetura backend, extensibilidade e clareza de código para manutenção e estudo.

![Interface Principal do Financial Analyzer](docs/images/dashboard-principal.jpg)

---

## 1. Como o Software Funciona (Fluxo *Human-in-the-Loop*)

Em vez de impor telas complexas de CRUD ou um banco de dados adicional para regras simples, o sistema adota um fluxo direto em **2 etapas**, mantendo o controle humano no centro da decisão financeira:

1. **Etapa 1 — Importação de Extratos (`.csv`):**
   - O usuário envia um ou mais extratos bancários (ex.: Banco do Brasil e Nubank simultaneamente).
   - O motor detecta automaticamente o banco, a codificação (`UTF-8` ou `ISO-8859-1`) e o layout pelo cabeçalho do CSV.
   - Aplica as regras determinísticas da planilha catálogo **`expenses.xlsx`** (mapeando descrições para `Grupo` e `SubGrupo`), sinaliza potenciais duplicidades e, **somente se o switch `Análise por I.A. (Experimental)` estiver ativado**, consulta a IA para sugerir categorias aos lançamentos pendentes (`???`).
   - Gera e baixa instantaneamente a **Pré-Planilha** (`.xlsx`) em memória, atualizando o Dashboard **Consolidado** e a aba de **Auditoria**.
2. **Revisão Humana:**
   - O usuário revisa no Excel apenas os itens pendentes, ajustes de grupo/dono e eventuais alertas de duplicidade.
3. **Etapa 2 — Consolidação Final (`.xlsx`):**
   - Ao reenviar a pré-planilha revisada, o sistema recalcula o Dashboard consolidado, gera a **Planilha Final** agrupada por categoria com subtotais dinâmicos (`=SUM(...)`) em ordem cronológica real e adiciona a aba **`Novas Regras Sugeridas`** pronta para copiar e colar em `expenses.xlsx`.

---

## 2. Arquitetura da Solução

```mermaid
flowchart LR
    subgraph Web ["Server.Web (Blazor Interactive Server)"]
        UI["StatementOrchestratorPage<br/>FileUploadCard • Dashboard • Auditoria"]
        FS["FinancialService (Typed HttpClient)"]
        BHC["BaseHttpClient"]
        UI --> FS --> BHC
    end

    subgraph Contracts ["Financial.Analyzer.Contracts (net8.0)"]
        DTO["DTOs, Enums e Constantes Compartilhadas"]
    end

    subgraph Shared ["Shared.Solution (Bibliotecas Compartilhadas)"]
        HTTP["Core.HttpHandleResults<br/>GenericResponseEnvelope&lt;T&gt; + ErrorDetails<br/>GlobalExceptionMiddleware"]
        AI["Core.Ai.Agent (Hub Universal)<br/>Protocols/Local (Ollama) • Protocols/Cloud (Gemini, OpenAI)"]
    end

    subgraph Api ["Server.Api (ASP.NET Core Web API)"]
        CTRL["StatementController / ErrorSimulatorController"]
        ORCH["FinancialOrchestrator"]
        PARSERS["BankParsers (BaseBankCsvParser RFC 4180)"]
        INTEL["FinancialIntelligenceService"]
        XLS["StatementXlsService (EPPlus em memória)"]
        CTRL --> ORCH
        ORCH --> PARSERS
        ORCH --> INTEL
        ORCH --> XLS
        INTEL --> AI
    end

    Web --> Contracts
    Api --> Contracts
    Web --> HTTP
    Api --> HTTP
    BHC -- "HTTP + GenericResponseEnvelope&lt;T&gt;" --> CTRL
```

### Projetos da Solução

| Projeto | Responsabilidade |
| :--- | :--- |
| **`Server.Api`** | Web API ASP.NET Core (`.NET 8`) com Swagger/OpenAPI, motor extensível de parsers CSV, classificação híbrida, auditoria de importação e geração stateless de planilhas via EPPlus. |
| **`Server.Web`** | Frontend Blazor Server com Design System *Soft Slate*, `IHttpClientFactory` (Typed Client), componente unificado de upload, Toasts canceláveis e separação entre **Consolidado** e **Auditoria**. |
| **`Financial.Analyzer.Contracts`** | Contratos compartilhados (`StatementResponse`, `SpendingData`, `FinancialDashboard`, `CsvImportAudit`, `SuggestedExpenseRule`), `ApiRoutes`, `BankCodes` e `FinancialDomainConstants` — eliminando *schema drift* entre Back-end e Front-end. |
| **`Shared.Solution/Core.HttpHandleResults`** | Biblioteca reutilizada em múltiplos projetos que padroniza o transporte HTTP em um único envelope (`GenericResponseEnvelope<T>` + `GenericApiErrorResponse ErrorDetails`) tanto para respostas `2xx`/`4xx` quanto para exceções `500` via `GlobalExceptionMiddleware`. |
| **`Shared.Solution/Core.Ai.Agent`** | Hub universal de IA orientado a perfis declarativos com divisão explícita entre modelos **Locais** (Ollama) e **Cloud** (Gemini e OpenAI/GPT via API Key). |
| **`Financial.Analyzer.Tests`** | Suíte de testes automatizados (**xUnit**, 18 testes) cobrindo parsers RFC 4180, detecção decimal, fluxo completo *Human-in-the-Loop*, envelope HTTP + Middleware e resolução/fail-fast de perfis de IA. |

---

## 3. Decisões de Engenharia e Otimizações Direcionadas pelo Usuário

Diversas decisões arquiteturais do projeto nasceram de requisitos práticos de uso real, priorizando **simplicidade sustentável** sobre complexidade acidental:

- **Catálogo `expenses.xlsx` em vez de Banco de Dados + CRUD:** mantido intencionalmente em planilha para permitir edição e atualização ultrarrápida diretamente no Excel, complementado agora por escrita atômica (`SemaphoreSlim` + `.tmp`), botão **"Baixar atual"** na interface e aba automática **`Novas Regras Sugeridas`** na planilha final para retroalimentar o catálogo sem esforço.
- **Exceções pontuais sem poluir o motor de regras:** casos específicos (como cobranças de mesmo valor/estabelecimento que pertencem a grupos diferentes) são sinalizados de forma **não destrutiva** (`Duplicata?`) para ajuste humano na pré-planilha, preservando o motor de regras limpo.
- **IA sob demanda (`Análise por I.A. (Experimental)` desligada por padrão):** a análise por IA é controlada por um switch `On/Off` (padrão `Off`), garantindo processamento instantâneo (< 1s) quando o usuário deseja apenas regras locais e acionando o modelo somente quando solicitado.
- **Biblioteca `Shared.Solution` como contrato multi-projetos:** `Core.HttpHandleResults` mantém retrocompatibilidade de campos na raiz ao mesmo tempo em que unifica `ErrorDetails` (`Title`, `TraceId`, `ErrorCode`, `TechnicalDetail`), garantindo leitura única em qualquer Front-end.
- **Relatórios stateless em memória com identidade visual pastel:** tanto a Pré-Planilha quanto a Planilha Final são geradas 100% em `MemoryStream` (eliminando condições de corrida em disco) e seguem a mesma paleta pastel suave da interface web, separando visualmente cabeçalhos financeiros, metadados de IA e colunas de rastreabilidade.

---

## 4. Extensibilidade de Bancos e Parsing Confiável de CSV

O motor de ingestão foi projetado sobre duas prioridades mandatórias: **confiabilidade nas linhas financeiras** e **facilidade para suportar novos bancos**.

- **Leitor RFC 4180 próprio (`CsvLineParser`):** preserva delimitadores dentro de campos entre aspas (ex.: `"PAGAMENTO PIX - LOJA A, LTDA"` e `"- 2.410,30"`).
- **Detecção determinística de separador decimal (`DataSanitizerService`):** distingue `,` e `.` sem confundir centavos brasileiros (`"25,00"`) com separadores de milhar.
- **Detecção automática de codificação (`StatementService`):** valida `UTF-8` estrito e aplica fallback automático para o encoding do banco (`ISO-8859-1`), evitando acentos corrompidos.
- **Auditoria linha a linha (`CsvImportAudit`):** nenhuma linha falha silenciosamente — linhas informativas conhecidas (`"Saldo Anterior"`, `"Saldo do dia"`, `"S A L D O"`) são contabilizadas como ignoradas e eventuais linhas malformadas são reportadas com número de linha e motivo na aba **Auditoria**.
- **Suporte simultâneo aos dois layouts do Banco do Brasil + Nubank:**
  - `BbBankParser` (layout clássico do BB);
  - `BbNewLayoutBankParser` (novo layout do BB com `Lançamento` + `Detalhes`, recompostos como `"{Lançamento} - {Detalhes}"` para 100% de compatibilidade com `expenses.xlsx` e filtro de `"Saldo do dia"`);
  - `NubankParser` (fatura de cartão com `InvertSign = true`, convertendo compras positivas em saídas negativas).

### Como adicionar um novo banco (em 1 classe)

Basta herdar de `BaseBankCsvParser` e registrar a classe em `Server.Api/Program.cs`:

```csharp
public sealed class ItauParser : BaseBankCsvParser
{
    public ItauParser(IDataSanitizerService sanitizer) : base(sanitizer) { }

    public override string BankCode => "Itau";
    protected override string[] DateFormats => new[] { "dd/MM/yyyy" };
    protected override CultureInfo NumberCulture => new("pt-BR");
    protected override string[] RequiredHeaderColumns => new[] { "data", "lancamento", "valor" };
    protected override string[] DateColumnAliases => new[] { "data" };
    protected override string[] DescriptionColumnAliases => new[] { "lancamento" };
    protected override string[] ValueColumnAliases => new[] { "valor" };
}
```

---

## 5. Hub Universal de Inteligência Artificial (`Core.Ai.Agent`)

A biblioteca compartilhada `Core.Ai.Agent` foi simplificada para atuar como um *hub* agnóstico orientado a **Perfis + Protocolos**, sem dependência de pacotes pesados de terceiros:

- **Divisão explícita `Local` vs. `Cloud`:**
  - `Protocols/Local/OllamaProtocolClient`: comunicação HTTP pura (`/api/tags` + `/api/chat`) para qualquer modelo hospedado localmente (ex.: `deepseek-r1:8b`, `qwen2.5-coder:7b`, `phi3:mini`).
  - `Protocols/Cloud/GeminiProtocolClient` e `OpenAiProtocolClient`: integração na nuvem via `ApiKey` (Google Gemini e OpenAI/GPT ou APIs OpenAI-compatible).
- **Otimizações de performance comprovadas em GPU local de 6 GB VRAM:**
  - **Tuning de janela de contexto (`LocalTuning.NumCtx = 4096`):** impede que o Ollama pré-aloque 64K+ tokens de KV-Cache (o que elevava o consumo para **15,36 GB**, forçando 61% do modelo para a CPU e causando timeouts de 90s). Com `num_ctx = 4096`, a alocação caiu para **5,58 GB (100% na VRAM)**, acelerando a avaliação do prompt em **52x** e reduzindo o processamento real de **91,3 s (timeout)** para **~26,9 s com sucesso real** (`deepseek-r1:8b`) ou **~5–8 s** (`qwen2.5-coder:7b`).
  - **Deduplicação de lote antes da inferência:** descrições repetidas são agrupadas antes do envio à IA (ex.: 35 transações pendentes → 22 descrições únicas) e o resultado é replicado para todas as ocorrências iguais.
  - **Health-check *fail-fast* (2–3s):** verifica disponibilidade do servidor e presença do modelo instalado antes de enviar o lote, aplicando degradação graciosa imediata caso o provedor esteja offline.

---

## 6. Configuração, Execução Local e Deploy

### Pré-requisitos
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Docker (opcional, para execução em containers / homelab)

### Configuração de Segredos e Ambiente
1. Copie [.env.example](.env.example) para `.env` (ignorado pelo Git) ou configure `Server.Solution/Server.Api/appsettings.Secrets.json` (também ignorado pelo Git) com seus perfis `Local`/`Cloud` e licença do EPPlus.
2. Nunca versione arquivos `.env`, `appsettings.Secrets.json` ou extratos reais da pasta `Archives/`.

### Executar Testes Unitários e Build
```powershell
dotnet test Financial.Analyzer/Financial.Analyzer.sln
```

### Executar Localmente
- **API + Swagger:** `http://localhost:5020/swagger`
- **Interface Blazor:** `http://localhost:5021`

```powershell
dotnet run --project Server.Solution/Server.Api/Server.Api.csproj
dotnet run --project Server.Web.Solution/Server.Web/Server.Web.csproj
```

### Deploy via Docker e Jenkins (Homelab)
O repositório inclui builds *multi-stage* em [Dockerfile](Dockerfile) (porta `5020`, `USER app` UID `1654`, volume `/app/Archives`) e [Dockerfile.web](Dockerfile.web) (porta `5021`, `USER app`), orquestrados pelo [Jenkinsfile](Jenkinsfile) com comunicação interna via DNS Docker (`http://financial-api:5020`).

---

*Desenvolvido em .NET 8 por LaurisTI.*
