# Bloco 3 — Importação em Lote por Upload de PDF de Prova e Gabarito Oficial — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Permitir upload de PDF de prova objetiva e PDF de gabarito oficial (ou PDF único contendo ambos) em `/questoes`, com validação síncrona de PDF/texto, extração e classificação por IA em segundo plano (`JobKind.ImportExamPdf`), conferência literal contra a prova e determinística contra `OfficialAnswerKey`, limpeza automática de arquivos temporários em estados terminais e compatibilidade total com a edição do Bloco 2, sem novas migrations.

**Architecture:** `OfficialAnswerKey` ganha suporte retrocompatível a cabeçalhos multi-cargo numerados (`001 - CARGO`) e prefixados (`OPÇÃO`/`PROVA`/`CADERNO`). `ExamPdfImportService` (`Application/AI`) concentra validação rápida de upload (`%PDF-`, tamanho <= 15 MB, detecção de duplicação entre os dois arquivos, ausência de texto/OCR `422` e isolamento do gabarito), gravação temporária em `INoticeFileStorage`, particionamento em blocos de até 8.000 caracteres compatíveis com `max_output_tokens = 8000`, verificação literal + `OfficialAnswerKey.Matches`, checkpoints atômicos e limpeza pós-commit em `Completed`/`Partial`. `QuestionsController` expõe `POST /api/questions/import-pdf` (`32 MB` + `client_max_body_size 32m` no Nginx) e o Angular adiciona a subaba **Importar prova (PDF)** e o acompanhamento no `JobsPanel`.

**Tech Stack:** C# / .NET 10 / ASP.NET Core MVC / Entity Framework Core / PdfPig / xUnit / Angular 21 / TypeScript estrito / Vitest / Nginx.

**Spec:** `docs/superpowers/specs/2027-01-02-importacao-prova-pdf-design.md`

## Global Constraints

- Backend em projeto único `backend/EstudaConcursos.Api.csproj`; respeitar `ArchitectureTests` (`Domain` isolado; `Application` sem `IFormFile`, EF Core, ASP.NET Core ou `Microsoft.Extensions.*`; interfaces em `Application/Abstractions` sem `DbSet`/`IQueryable`).
- Preservar todas as rotas existentes; `POST /api/questions/import-pdf` herda `AuthenticatedController` (autenticação + CSRF), usa `[EnableRateLimiting("ai")]`, `[RequestSizeLimit(32 * 1024 * 1024)]` e é registrada em `ControllerRoutesTests.cs`.
- Enum `JobKind`: acrescentar `ImportExamPdf = 12` ao final sem renumerar anteriores; zero migration (`dotnet ef migrations has-pending-model-changes` limpo).
- Manter `IPdfTextExtractor` (`250 páginas / 200.000 chars`) e `IAiClient`/`OpenAiClient` (`max_output_tokens = 8000` em modo API key e `Ai:ReasoningEffort`) intactos.
- Nunca persistir questão cujo gabarito não tenha sido confirmado por `OfficialAnswerKey.Matches(...)` ou cujo enunciado/alternativas não constem literalmente no PDF da prova.
- Nunca expor conteúdo dos PDFs ou gabaritos nos logs ou no `Result` público do job; manter `QuestionOrigin.PreviousExam`.
- Manter `frontend/nginx.conf` em `client_max_body_size 32m;`.

## Review Focus

1. **PDF único com prosa numerada (`"1. A Constituição..."`, `"2) É correto..."`) + gabarito no final (ou sem gabarito):** `ExtractAnswerKeySection` isola apenas o trecho a partir do cabeçalho `"GABARIT"`, evitando falsos positivos (rejeita `422` se não houver gabarito) e falsos negativos (não colide com o texto da prova) — coberto na Task 2.
2. **Gabarito multi-cargo VUNESP (`001 - GUARDA CIVIL MUNICIPAL`, `002 - AGENTE...`) com > 45.000 caracteres e linhas `01 - C` / `10 - ANULADA`:** `OfficialAnswerKey` não confunde linhas de resposta com cabeçalhos, casa `001 - GUARDA CIVIL MUNICIPAL` com `Booklet = "Guarda Civil Municipal"`, e `SelectAnswerKeyPromptText` recorta a janela do cargo informado no prompt — coberto nas Tasks 1 e 2.
3. **Ciclo de vida dos arquivos temporários:** falha em `Enqueue` (`429`) remove imediatamente os PDFs gravados; `Failed` no worker **preserva** os PDFs para **Tentar novamente**; `Completed` e `Partial` removem os PDFs em limpeza best-effort pós-commit — coberto na Task 2.
4. **Compatibilidade com Bloco 2:** questão `PreviousExam` importada de PDF sem `SourceUrl` (`null`) pode ser editada e reativada via `PUT /api/questions/{id}` e pelo painel **Revisar e editar** em `questions.html` mantendo obrigatória a confirmação do gabarito oficial — coberto nas Tasks 1 e 4.
5. **Upload client-side e proteção de estado em `/questoes`:** valida extensão `.pdf` e limite de 15 MB antes de enviar, bloqueia cliques duplicados com `aria-busy`, descarta confirmação se o concurso mudar durante o envio e atualiza `JobsPanel` e banco ao importar — coberto na Task 4.

---

### Task 1: Extensão retrocompatível de `OfficialAnswerKey` e suporte a `SourceUrl` opcional no Bloco 2

**Files:**
- Modify: `backend/Application/AI/OfficialAnswerKey.cs`
- Modify: `backend/Application/Questions/QuestionService.cs`
- Modify: `tests/EstudaConcursos.Tests/OfficialAnswerKeyTests.cs`
- Modify: `tests/EstudaConcursos.Tests/QuestionManagementTests.cs`

**Interfaces:**
- Consumes: `OfficialAnswerKey.Matches`, `QuestionService.Update`.
- Produces:
  - `OfficialAnswerKey.Matches` suportando cabeçalhos `^\d{2,4}\s*[-–:]\s*(?!(?:[A-F]\*?|ANULAD[AO]|X|\*)$)[A-Z]{2,}` e `^(?:OPCAO|PROVA|CADERNO)\s+[\w\d]+\s*[-–:]\s*.+` além de `CARGO:` e `TIPO <n>`.
  - `QuestionService.Update` permitindo `SourceUrl` nulo/vazio em `PreviousExam` quando `question.SourceUrl` já for `null` (validando HTTPS sempre que informado e exigindo preenchimento quando `question.SourceUrl` já existia).

- [ ] **Step 1: Escrever testes falhando em `OfficialAnswerKeyTests.cs` e `QuestionManagementTests.cs`**

Adicionar em `OfficialAnswerKeyTests.cs`:
```csharp
// 1. VUNESP multi-cargo com "001 - Guarda Civil Municipal" e "002 - Agente Administrativo",
//    incluindo linhas "01 - C" e "10 - ANULADA":
//    - Matches retorna true para 001 com AnswerSection="001 - Guarda Civil Municipal" e Booklet="Guarda Civil Municipal";
//    - Matches retorna false para AnswerSection="01 - C" ou "10 - ANULADA" (não são cabeçalhos!);
//    - Matches retorna false sem AnswerSection (numeração repetida ambígua);
//    - Matches aceita "OPÇÃO 001 - Analista de Tecnologia" e "CADERNO A - Analista de Tecnologia".
```
Adicionar em `QuestionManagementTests.cs`:
```csharp
// 2. Review Focus #4: PreviousExam salvo com SourceUrl = null (como importação de PDF)
//    pode ser editado e reativado via Update com SourceUrl = null e OfficialAnswerConfirmed = true,
//    continua rejeitando URL não-HTTPS quando preenchida e continua exigindo SourceUrl quando já havia URL.
```

- [ ] **Step 2: Rodar os testes no sandbox para confirmar falha (RED)**

Run (sandbox): `$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter "FullyQualifiedName~OfficialAnswerKeyTests|FullyQualifiedName~QuestionManagementTests" --verbosity minimal`
Expected: FAIL nos novos casos.

- [ ] **Step 3: Implementar extensão em `OfficialAnswerKey.cs` e ajuste em `QuestionService.cs`**

- Em `OfficialAnswerKey.cs`:
  - Estender `IsHeading(string line)` para aceitar `CARGO:`, `.+\bTIPO\s+\d+\b`, `^\d{2,4}\s*[-–:]\s*(?!(?:[A-F]\*?|ANULAD[AO]|X|\*)$)[A-Z]{2,}` e `^(?:OPCAO|PROVA|CADERNO)\s+[A-Z0-9]+\s*[-–:]\s*\S+`.
  - Em `Matches`, ao calcular `identity` a partir de `heading`, remover prefixos opcionais `^CARGO\s*:\s*`, `^(?:OPCAO|PROVA|CADERNO)\s+[A-Z0-9]+\s*[-–:]\s*`, ou `^\d{2,4}\s*[-–:]\s*` antes de remover o sufixo `\s*[-–:]?\s*\bTIPO\s+\d+\b.*$`.
- Em `QuestionService.cs` (`Update`, bloco `PreviousExam`):
  - Se `!string.IsNullOrWhiteSpace(input.SourceUrl)` → `nextSourceUrl = Guard.HttpUrl(input.SourceUrl)`.
  - Senão se `question.SourceUrl is not null` → `nextSourceUrl = Guard.HttpUrl("")` (mantém erro 400 exigindo URL HTTPS para questões que já tinham fonte web).
  - Senão → `nextSourceUrl = null`.

- [ ] **Step 4: Rodar os testes no sandbox para confirmar verde (GREEN)**

Run (sandbox): `$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter "FullyQualifiedName~OfficialAnswerKeyTests|FullyQualifiedName~UpdateEnforcesPreviousExam|FullyQualifiedName~ArchitectureTests" --verbosity minimal`
Expected: PASS em todos.

- [ ] **Step 5: Commit**

```powershell
git add backend/Application/AI/OfficialAnswerKey.cs backend/Application/Questions/QuestionService.cs tests/EstudaConcursos.Tests/OfficialAnswerKeyTests.cs tests/EstudaConcursos.Tests/QuestionManagementTests.cs
git commit -m "feat(questions): extend OfficialAnswerKey multi-cargo headers and allow null SourceUrl on PDF-imported PreviousExam updates"
```

---

### Task 2: Serviço `ExamPdfImportService` — validação, isolamento do gabarito, chunking e processamento com checkpoints

**Files:**
- Modify: `backend/Domain/Enums/JobKind.cs`
- Create: `backend/Application/AI/ExamPdfImportService.cs`
- Modify: `backend/Application/AI/AiWorkflows.cs`
- Modify: `backend/Configuration/ServiceCollectionExtensions.cs`
- Create: `tests/EstudaConcursos.Tests/ExamPdfImportTests.cs`

**Interfaces:**
- Consumes: `OfficialAnswerKey.Matches`, `QuestionService.Save`, `IQuestionRepository.FindByFingerprintAsync`, `INoticeRepository.FindAsync`, `TopicService`, `JobService`, `INoticeFileStorage`, `IPdfTextExtractor`, `IAiClient`, `IUnitOfWork`.
- Produces:
  - Em `Domain/Enums/JobKind.cs`: `ImportExamPdf = 12` (no final do enum).
  - Em `Application/AI/ExamPdfImportService.cs`:
    - `public sealed record ExamPdfFileUpload(string FileName, long Length, Stream Content);`
    - `public sealed record ExamPdfImportInput(Guid ContestId, Guid? TopicId, string Board, string Exam, string Role, int? Year, string? SourceUrl, bool OfficialAnswerConfirmed, ExamPdfFileUpload ExamFile, ExamPdfFileUpload? AnswerKeyFile);`
    - `public sealed record ExamPdfImportPayload(Guid ContestId, Guid? TopicId, string Board, string Exam, string Role, int? Year, string? SourceUrl, string ExamFileName, string ExamStorageName, string? AnswerFileName, string? AnswerStorageName);`
    - `public sealed record ExtractedPdfExamQuestion(int Number, string Statement, string[] Alternatives, int CorrectIndex, string Booklet, string AnswerSection, int Year, string[] TopicIds, string TopicEvidence);`
    - `public sealed record ExtractedPdfExamBatch(ExtractedPdfExamQuestion[] Questions);`
    - `public sealed class ExamPdfImportService(...)`:
      - `public Task<JobResponse> Enqueue(string userId, ExamPdfImportInput input, CancellationToken ct)`
      - `public Task Process(BackgroundJob job, CancellationToken ct)`
      - Helpers internos/públicos testáveis: `ExtractAnswerKeySection`, `LooksLikeAnswerKey`, `BuildPageChunks`, `SelectAnswerKeyPromptText`, `StatementMatchesPdf`.

- [ ] **Step 1: Escrever testes unitários falhando em `tests/EstudaConcursos.Tests/ExamPdfImportTests.cs`**

Cobrir todos os cenários da spec e dos Review Focus #1, #2, #3:
```csharp
// 1. Enqueue validações síncronas:
//    - OfficialAnswerConfirmed == false -> 400
//    - arquivo não-PDF / sem assinatura %PDF- / > 15MB -> 400
//    - ExamFile e AnswerKeyFile idênticos (mesmo SHA-256) -> 400
//    - PDF escaneado sem texto (< 40 chars na prova ou < 10 no gabarito) -> 422 mencionando OCR
//    - PDF único sem seção GABARIT -> 422 (Review Focus #1)
//    - AnswerKeyFile separado contendo apenas prosa sem gabarito -> 422
//    - ContestId de outro usuário -> 404; TopicId de outro concurso -> 400; classificação automática sem temas -> 409; IA não configurada -> 503
//    - Falha no Enqueue (ex.: 429 com 3 jobs ativos) remove os PDFs gravados em INoticeFileStorage (Review Focus #3).
// 2. Process (2 PDFs + classificação automática e tema fixo):
//    - Importa questões literais confirmadas em OfficialAnswerKey como QuestionOrigin.PreviousExam com SourceReference esperado e SourceUrl opcional;
//    - Rejeita: enunciado/alternativa inventado (statement_not_in_pdf), anulada ou resposta errada (answer_key_mismatch),
//      tema inexistente ou evidência ausente (no_matching_topic), conflito com questão existente de outra banca/gabarito (conflict_existing);
//    - Contabiliza duplicata idêntica já salva no concurso em `duplicates` sem somar em `imported`;
//    - Status Completed quando rejected==0 e Partial quando imported>0 && rejected>0; limpa arquivos temporários pós-commit em Completed e Partial (Review Focus #3).
// 3. Process (PDF único com prosa numerada "1. A Constituição..." e "2) É correto..." + gabarito na última página):
//    - Isola o gabarito a partir de GABARIT, importa corretamente sem falso conflito (Review Focus #1).
// 4. Process (múltiplos blocos com sobreposição + retomada de checkpoint após falha + preservação de arquivos em Failed):
//    - Não duplica questão na fronteira entre blocos;
//    - Falha na 2ª chamada de IA mantém status Failed e PRESERVA arquivos no storage (Review Focus #3);
//    - Nova tentativa retoma do checkpoint sem refazer o bloco 1 nem duplicar questões já salvas.
// 5. SelectAnswerKeyPromptText com gabarito multi-cargo VUNESP > 45.000 chars recorta a janela contendo o cargo solicitado (Review Focus #2).
```

- [ ] **Step 2: Rodar os testes no sandbox para confirmar falha (RED)**

Run (sandbox): `$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter FullyQualifiedName~ExamPdfImportTests --verbosity minimal`
Expected: FAIL (tipos `JobKind.ImportExamPdf` e `ExamPdfImportService` não existem).

- [ ] **Step 3: Implementar `JobKind.ImportExamPdf`, `ExamPdfImportService.cs`, despacho em `AiWorkflows.cs` e DI**

- Adicionar `ImportExamPdf` ao final de `backend/Domain/Enums/JobKind.cs`.
- Criar `backend/Application/AI/ExamPdfImportService.cs` implementando:
  - `Enqueue`: validações descritas na seção 5.1 da spec (incluindo SHA-256 distinto entre prova e gabarito, extração de texto em memória com `IPdfTextExtractor`, `ExtractAnswerKeySection` para PDF único, `LooksLikeAnswerKey` para gabarito separado, rollback de arquivos no storage se `jobService.Enqueue` lançar exceção).
  - `Process`:
    - Extrai páginas dos arquivos armazenados; isola `fullAnswerText` via `ExtractAnswerKeySection` quando `AnswerStorageName == null`; constrói blocos de até 8.000 chars (com sobreposição de 1 página/até 2.000 chars, máximo 40 blocos) excluindo páginas exclusivas do gabarito quando PDF único.
    - Seleciona janela de até 45.000 chars de `fullAnswerText` focada em `payload.Role` via `SelectAnswerKeyPromptText`.
    - Chama `ai.Structured<ExtractedPdfExamBatch>(..., search: false)` por bloco e persiste `checkpoint.Pending`.
    - Verifica cada candidata com todas as 6 travas determinísticas da seção 5.3 da spec (deduplicação por número aceito, estrutura, literalidade de alternativas e enunciado/parágrafos no PDF da prova, `OfficialAnswerKey.Matches`, validação de temas + evidência literal no modo automático, e `FindByFingerprintAsync` + `QuestionService.Save(..., commit: false)`).
    - Persiste questão + avanço do checkpoint + resultado público (`imported`, `duplicates`, `rejected`, `extractedCandidates`, `chunksProcessed`, `totalChunks`, `rejectionReasons`, `message`) atomicamente sob o `LeaseId` do worker.
    - Após commit de `Completed` ou `Partial`, executa limpeza best-effort dos arquivos no `INoticeFileStorage` (sem apagar em `Failed`).
- Em `AiWorkflows.cs`, acrescentar `ExamPdfImportService? examPdfImport = null` ao construtor e `case JobKind.ImportExamPdf: await (examPdfImport ?? throw new AppException(503, "Importação de prova por PDF indisponível.")).Process(job, ct); break;`.
- Em `ServiceCollectionExtensions.cs`, registrar `services.AddScoped<ExamPdfImportService>();`.

- [ ] **Step 4: Rodar os testes de Task 2 + arquitetura no sandbox (GREEN)**

Run (sandbox): `$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter "FullyQualifiedName~ExamPdfImportTests|FullyQualifiedName~OfficialAnswerKeyTests|FullyQualifiedName~ArchitectureTests" --verbosity minimal`
Expected: PASS em todos.

- [ ] **Step 5: Commit**

```powershell
git add backend/Domain/Enums/JobKind.cs backend/Application/AI/ExamPdfImportService.cs backend/Application/AI/AiWorkflows.cs backend/Configuration/ServiceCollectionExtensions.cs tests/EstudaConcursos.Tests/ExamPdfImportTests.cs
git commit -m "feat(questions): add ExamPdfImportService with deterministic answer-key verification and checkpoints"
```

---

### Task 3: Endpoint multipart `POST /api/questions/import-pdf` e ajuste do Nginx (`32m`)

**Files:**
- Create: `backend/Controllers/Requests/ImportExamPdfRequest.cs`
- Modify: `backend/Controllers/QuestionsController.cs`
- Modify: `frontend/nginx.conf`
- Modify: `tests/EstudaConcursos.Tests/ControllerRoutesTests.cs`
- Modify: `tests/EstudaConcursos.Tests/ExamPdfImportTests.cs`

**Interfaces:**
- Consumes (da Task 2): `ExamPdfImportService.Enqueue`, `ExamPdfImportInput`, `ExamPdfFileUpload`.
- Produces:
  - `POST /api/questions/import-pdf` (`multipart/form-data`, limite `32 MB`, rate limit `"ai"`, autenticação + CSRF, retorna `202 Accepted` com `JobResponse`).
  - `client_max_body_size 32m;` em `frontend/nginx.conf`.

- [ ] **Step 1: Atualizar `ControllerRoutesTests.cs` e adicionar teste HTTP multipart em `ExamPdfImportTests.cs`**

Adicionar `"POST /api/questions/import-pdf"` em `ControllerRoutesTests.cs` e teste `HttpImportPdfValidatesMultipartCsrfOwnershipAndEnqueuesJob` em `ExamPdfImportTests.cs` (construindo dois PDFs sintéticos mínimos legíveis pelo `PdfPig` real, validando `401` anônimo, `400` sem CSRF, `404` para concurso de outro usuário, `422` para PDF sem texto e `202 Accepted` com `kind: "ImportExamPdf"` para envio válido).

- [ ] **Step 2: Rodar `ControllerRoutesTests` no sandbox para confirmar falha (RED)**

Run (sandbox): `$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter FullyQualifiedName~ControllerRoutesTests --verbosity minimal`
Expected: FAIL (`POST /api/questions/import-pdf` ausente).

- [ ] **Step 3: Criar `ImportExamPdfRequest.cs`, adicionar ação em `QuestionsController.cs` e atualizar `frontend/nginx.conf`**

- Criar `backend/Controllers/Requests/ImportExamPdfRequest.cs` com os campos da seção 5.1.
- Em `backend/Controllers/QuestionsController.cs`, injetar `ExamPdfImportService examPdfImport` e adicionar `[HttpPost("import-pdf")]` com `[Consumes("multipart/form-data")]`, `[RequestSizeLimit(32 * 1024 * 1024)]` e `[EnableRateLimiting("ai")]`, abrindo `ExamFile` (e `AnswerKeyFile` quando presente) e delegando para `examPdfImport.Enqueue(...)`.
- Atualizar `client_max_body_size 16m;` → `client_max_body_size 32m;` em `frontend/nginx.conf`.

- [ ] **Step 4: Rodar `ControllerRoutesTests`, `ArchitectureTests` e checagem EF no sandbox (GREEN)**

Run (sandbox): `$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter "FullyQualifiedName~ControllerRoutesTests|FullyQualifiedName~ArchitectureTests" --verbosity minimal`
Run (sandbox): `$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; dotnet ef migrations has-pending-model-changes --project backend/EstudaConcursos.Api.csproj --no-build`
Expected: PASS e `No changes have been made to the model since the last migration.` *(O teste HTTP completo rodará junto com toda a suíte na Task 5.)*

- [ ] **Step 5: Commit**

```powershell
git add backend/Controllers/Requests/ImportExamPdfRequest.cs backend/Controllers/QuestionsController.cs frontend/nginx.conf tests/EstudaConcursos.Tests/ControllerRoutesTests.cs tests/EstudaConcursos.Tests/ExamPdfImportTests.cs
git commit -m "feat(api): add multipart POST /api/questions/import-pdf endpoint and raise nginx body limit to 32m"
```

---

### Task 4: Frontend — Subaba "Importar prova (PDF)", suporte no `JobsPanel` e `editSourceUrl` opcional

**Files:**
- Modify: `frontend/src/app/core/models.ts`
- Modify: `frontend/src/app/shared/jobs.ts`
- Modify: `frontend/src/app/shared/jobs.html`
- Modify: `frontend/src/app/shared/jobs.spec.ts`
- Modify: `frontend/src/app/features/questions.ts`
- Modify: `frontend/src/app/features/questions.html`
- Modify: `frontend/src/app/features/questions.css`
- Modify: `frontend/src/app/features/questions.spec.ts`

**Interfaces:**
- Consumes (das Tasks 1–3): `POST /api/questions/import-pdf`, `JobKind.ImportExamPdf`, `PUT /api/questions/{id}` aceitando `sourceUrl: null` em `PreviousExam` sem URL prévia.
- Produces: subaba `import-pdf` em `QuestionsPage`, exibição de progresso/métricas/rejeições de `ImportExamPdf` em `JobsPanel` e edição compatível no Bloco 2.

- [ ] **Step 1: Atualizar `models.ts` e escrever testes falhando em `questions.spec.ts` e `jobs.spec.ts`**

Em `models.ts`: acrescentar `'ImportExamPdf'` em `Job['kind']` e `chunksProcessed?: number; totalChunks?: number;` em `Job['result']`.
Em `jobs.spec.ts`:
- Exibe rótulo `'Importação de prova (PDF)'`, métricas de `imported` / `duplicates` / `rejected` / `chunksProcessed` / `totalChunks`, motivos em `app-generation-diagnostics` e emite `questionsSaved` quando `imported` aumenta no modo `'questions'`.
Em `questions.spec.ts`:
- Nova subaba `Importar prova (PDF)` envia `FormData` para `/questions/import-pdf` tanto em modo automático (sem `topicId`) quanto vinculado a um tema específico (`topicId`), bloqueia cliques repetidos com `aria-busy`, rejeita arquivo > 15 MB ou não-PDF antes de enviar e descarta confirmação se trocar de concurso durante o envio (Review Focus #5).
- Review Focus #4: abrir painel **Revisar e editar** para uma questão `PreviousExam` com `sourceUrl: null` NÃO exige preenchimento de `editSourceUrl` (`required === false`), permitindo salvar/reativar apenas com `editOfficialConfirmed = true`.

- [ ] **Step 2: Rodar `questions.spec.ts` e `jobs.spec.ts` no sandbox para confirmar falha (RED)**

Run (sandbox): `Set-Location frontend; npm test -- --include src/app/features/questions.spec.ts --include src/app/shared/jobs.spec.ts`
Expected: FAIL nos novos testes.

- [ ] **Step 3: Implementar `JobsPanel` e `QuestionsPage` (`import-pdf` + `editSourceUrl` opcional)**

- Em `frontend/src/app/shared/jobs.ts` e `jobs.html`:
  - Adicionar `ImportExamPdf: 'Importação de prova (PDF)'` em `kinds`.
  - Incluir `'ImportExamPdf'` na lista de kinds monitorados em `changed` no modo `'questions'`.
  - Renderizar resumo de métricas para `job.kind === 'ImportExamPdf'` (`imported` salvas, `duplicates` repetidas, `rejected` rejeitadas e `chunksProcessed`/`totalChunks` blocos) acima de `<app-generation-diagnostics>`.
- Em `frontend/src/app/features/questions.ts`, `questions.html`, `questions.css`:
  - Estender `tab` para `'list' | 'import' | 'import-pdf' | 'generate' | 'research'`.
  - Adicionar estado do upload de prova: `pdfExamFile`, `pdfAnswerFile`, `pdfAutoClassify = true`, `pdfTopicId = ''`, `pdfBoard = ''`, `pdfExam = ''`, `pdfRole = ''`, `pdfYear: number | null = null`, `pdfSourceUrl = ''`, `pdfConfirmed = false`, `pdfFileError = signal('')`, `private jobsPanel = viewChild(JobsPanel)`.
  - Handlers `onPdfFileSelected(kind: 'exam' | 'answer', event: Event)` validando extensão `.pdf` e tamanho `<= 15 * 1024 * 1024`, limpando arquivos ao trocar concurso ou após envio bem-sucedido.
  - Em `submitPdfImport(form: NgForm)`: monta `FormData` com `examFile`, `answerKeyFile` (se informado), `contestId`, `topicId` (somente se `!pdfAutoClassify`), `board`, `exam`, `role`, `year` (se informado), `sourceUrl` (se informado), `officialAnswerConfirmed`, envia para `POST /questions/import-pdf` com guarda de `contestId` + `busy()`, limpa campos no sucesso e chama `this.jobsPanel()?.load()`.
  - No editor do Bloco 2 (`questions.html`), ajustar `editSourceUrl` para `[required]="!!detail.sourceUrl"` e exibir `<span class="optional">opcional</span>` quando `!detail.sourceUrl`.

- [ ] **Step 4: Rodar toda a suíte do frontend e build de produção no sandbox (GREEN)**

Run (sandbox): `Set-Location frontend; npm test; if ($LASTEXITCODE -eq 0) { npm run build }`
Expected: PASS em todos os testes Angular e `ng build` sem erros.

- [ ] **Step 5: Commit**

```powershell
git add frontend/src/app/core/models.ts frontend/src/app/shared/jobs.ts frontend/src/app/shared/jobs.html frontend/src/app/shared/jobs.spec.ts frontend/src/app/features/questions.ts frontend/src/app/features/questions.html frontend/src/app/features/questions.css frontend/src/app/features/questions.spec.ts
git commit -m "feat(frontend): add exam PDF batch import tab and JobsPanel tracking"
```

---

### Task 5: Verificação final integrada e atualização da documentação

**Files:**
- Modify: `docs/ESPECIFICACOES.md`
- Modify: `docs/ARQUITETURA.md`

**Interfaces:**
- Consumes: todas as alterações das Tasks 1–4.
- Produces: documentação oficial atualizada com seção 41 e contagens reais verificadas.

- [ ] **Step 1: Executar todas as verificações automatizadas**

Run:
- `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --nologo --verbosity minimal` (suíte completa incluindo testes HTTP multipart)
- `dotnet ef migrations has-pending-model-changes --project backend/EstudaConcursos.Api.csproj --no-build`
- `npm test` e `npm run build` em `frontend`
Expected: todos os builds, testes e verificação EF verdes.

- [ ] **Step 2: Atualizar `docs/ESPECIFICACOES.md` e `docs/ARQUITETURA.md`**

- Acrescentar a seção **41. Importação em lote por upload de PDF de prova e gabarito oficial — 02/01/2027** em `docs/ESPECIFICACOES.md` com o escopo confirmado, isolamento do gabarito, extensão de cabeçalhos em `OfficialAnswerKey`, limpeza automática pós-commit, ajuste do Nginx (`32m`), compatibilidade de `SourceUrl` no editor e contagens reais de testes (registrando limites não executados).
- Atualizar `docs/ARQUITETURA.md` com `POST /api/questions/import-pdf`, `JobKind.ImportExamPdf=12`, `ExamPdfImportService`, `OfficialAnswerKey` e ausência de migrations.

- [ ] **Step 3: Commit da documentação**

```powershell
git add docs/ESPECIFICACOES.md docs/ARQUITETURA.md docs/superpowers/specs/2027-01-02-importacao-prova-pdf-design.md docs/superpowers/plans/2027-01-02-importacao-prova-pdf.md
git commit -m "docs: record exam PDF batch import specifications and architecture"
```
