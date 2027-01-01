# Bloco 2 — Gestão do Banco de Questões e Fila de Revisão — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Adicionar busca textual (insensível a caixa e acentos), filtros por tema/origem/banca/status, fila de questões em revisão com visualização de relatos, edição versionada, alternância de disponibilidade e exclusão definitiva com preservação do histórico de sessões, sem novas tabelas ou migrations.

**Architecture:** `QuestionRepository` aplica filtros estruturais em SQL e normalização `StudyRules.Normalize` para busca textual/banca portátil entre PostgreSQL e SQLite. `QuestionService` concentra regras de resumo, detalhe com `QuestionReports`, edição versionada (`Version++`, recomputação de `Fingerprint`, imutabilidade de `Origin`/`ContestId` e de `SourceReference`/`SourceUrl` em `AiGenerated`, exigência de confirmação oficial em `PreviousExam`), alternância de disponibilidade e exclusão definitiva. No frontend Angular 21, `Api` ganha `delete()`, e `QuestionsPage` recebe barra de filtros, atalho **Em revisão (N)** e painel completo de revisão/edição com exclusão em dois passos.

**Tech Stack:** C# / .NET 10 / ASP.NET Core MVC / Entity Framework Core (PostgreSQL + SQLite in-memory tests) / xUnit / Angular 21 / TypeScript estrito / Vitest.

**Spec:** `docs/superpowers/specs/2027-01-01-gestao-banco-questoes-design.md`

## Global Constraints

- Backend em projeto único `backend/EstudaConcursos.Api.csproj`; respeitar fronteiras de `ArchitectureTests` (`Domain` isolado; `Application` sem EF Core/ASP.NET Core/`Microsoft.Extensions.*`; interfaces em `Application/Abstractions` sem `DbSet` ou `IQueryable`).
- Preservar todas as rotas e contratos existentes; toda nova rota deve herdar `AuthenticatedController` (autenticação + CSRF em `POST`, `PUT`, `DELETE`) e ser registrada em `tests/EstudaConcursos.Tests/ControllerRoutesTests.cs`.
- Nenhuma migration ou alteração no modelo EF Core (`dotnet ef migrations has-pending-model-changes` deve confirmar zero pendências).
- Isolar estritamente por `UserId` e `ContestId` (incluindo `ContestId == null` para o acervo legado).
- Nunca expor `CorrectAlternativeId`, `Alternatives` ou `Rationale` na listagem `GET /api/questions` (evitar spoilers) nem antes da resposta nas rotas de estudo/simulados.
- Preservar `Origin`, `ContestId`, `Model`, `AnswerSourceUrl` como imutáveis na edição; em `AiGenerated`, preservar também `SourceReference` (versão do prompt) e `SourceUrl` como imutáveis.
- Limite de `Rationale` na edição manual: até **20.000** caracteres (alinhado à geração por IA).
- Nunca alterar snapshots de sessões/tentativas passadas ao editar ou excluir uma questão.
- Acessibilidade: `aria-busy`, `aria-pressed` nos filtros de status, proteção contra respostas atrasadas e confirmação em 2 passos na UI para exclusão (nunca `window.confirm`).

## Review Focus

1. **Busca `q` com termos como `"prompt"` ou `"review"` em questões `AiGenerated`:** não deve dar falso positivo pelo marcador interno `prompt:...` em `SourceReference` (pesquisar `SourceReference` somente em `PreviousExam`) — coberto na Task 1.
2. **Edição alterando quantidade de alternativas (ex.: 5 → 4 ou 4 → 5) e `CorrectIndex` em questão já respondida em sessões passadas:** persistência limpa sem erro de concorrência ou alternativas órfãs, `CorrectAlternativeId` apontando para a nova posição correta, `Version++` e `StudyItem.Snapshot` histórico intacto — coberto na Task 2.
3. **Tentativa de sobrescrever `sourceUrl` ou `sourceReference` via `PUT /api/questions/{id}` em questão `AiGenerated`:** backend preserva os valores persistidos (`null` e `prompt:...`) sem perder `PromptVersion` — coberto na Task 2.
4. **Exclusão (`DELETE /api/questions/{id}`) de questão com respostas em sessões passadas e relatos em `QuestionReports`:** retorna `204`, remove questão/alternativas/relatos em cascata e preserva `GET /api/reporting/performance`, `GET /api/dashboard` e `GET /api/study/sessions/{id}` sem erros — coberto na Task 2.
5. **Reativação de `PreviousExam` em revisão na UI e respostas atrasadas ao trocar concurso ou abrir outra questão:** clicar em **Reativar** em uma `PreviousExam` abre o painel de revisão exigindo confirmação do gabarito oficial; respostas lentas de `/questions`, `/questions/summary` ou `/questions/{id}` não sobrescrevem o estado atual — coberto nas Tasks 3 e 4.

---

### Task 1: Busca, filtros e resumo do Banco de Questões no backend

**Files:**
- Modify: `backend/Application/Contracts/QuestionContracts.cs`
- Modify: `backend/Application/Abstractions/IQuestionRepository.cs`
- Modify: `backend/Infrastructure/Persistence/Repositories/QuestionRepository.cs`
- Modify: `backend/Application/Questions/QuestionService.cs`
- Modify: `backend/Controllers/QuestionsController.cs`
- Modify: `tests/EstudaConcursos.Tests/ControllerRoutesTests.cs`
- Create: `tests/EstudaConcursos.Tests/QuestionManagementTests.cs`

**Interfaces:**
- Consumes: `StudyRules.Normalize`, `TopicService.Expand`, `INoticeRepository.FindAsync`.
- Produces:
  - Em `QuestionContracts.cs`:
    - `public sealed record QuestionSummary(Guid Id, string Statement, QuestionOrigin Origin, string Board, string Exam, int? Year, string? SourceUrl, bool Available, Guid[] TopicIds, Guid? ContestId = null, int Version = 1, int ReportCount = 0);`
    - `public sealed record QuestionListFilter(int? Page = null, Guid? ContestId = null, string? Query = null, Guid? TopicId = null, QuestionOrigin? Origin = null, string? Board = null, string? Status = null);`
    - `public sealed record QuestionBankSummaryResponse(int Total, int Available, int InReview, int PreviousExam, int AiGenerated, IReadOnlyList<string> Boards);`
  - Em `IQuestionRepository`:
    - `Task<PageResponse<QuestionSummary>> ListAsync(string userId, int page, CancellationToken ct, Guid? contestId = null, IReadOnlyCollection<Guid>? topicIds = null, QuestionOrigin? origin = null, bool? available = null, string? query = null, string? board = null);`
    - `Task<QuestionBankSummaryResponse> GetSummaryAsync(string userId, CancellationToken ct, Guid? contestId = null);`
  - Em `QuestionService`:
    - Construtor retrocompatível: `public sealed class QuestionService(IQuestionRepository repository, ITopicRepository topics, IUnitOfWork unitOfWork, TopicService? topicService = null, INoticeRepository? notices = null)`
    - `public Task<PageResponse<QuestionSummary>> List(string userId, int? page, CancellationToken ct, Guid? contestId = null)` (preservado)
    - `public Task<PageResponse<QuestionSummary>> List(string userId, QuestionListFilter filter, CancellationToken ct)`
    - `public Task<QuestionBankSummaryResponse> Summary(string userId, Guid? contestId, CancellationToken ct)`
  - Em `QuestionsController`:
    - `GET /api/questions` (aceita `page`, `contestId`, `q`, `topicId`, `origin`, `board`, `status`)
    - `GET /api/questions/summary` (aceita `contestId`)

- [ ] **Step 1: Escrever testes falhando em `tests/EstudaConcursos.Tests/QuestionManagementTests.cs` e atualizar `ControllerRoutesTests.cs`**

Adicionar `"GET /api/questions/summary"` em `ControllerRoutesTests.cs` e criar `QuestionManagementTests.cs` cobrindo:
```csharp
// 1. Busca textual com `q` sem diferenciar caixa/acentos ("licitacao" encontra "Licitação"),
//    encontra por enunciado, concurso, banca e SourceReference de PreviousExam,
//    MAS NÃO dá falso positivo no marcador "prompt:questions-v5-batch-review" de AiGenerated (Review Focus #1).
// 2. Filtro por `topicId` expande pai -> filhos, rejeita tema/concurso de outro usuário com 404;
//    filtros combinados de `origin`, `board` e `status` ("all", "available", "review");
//    validação 400 para status inválido, origin inválido, query > 200 ou board > 150.
// 3. `QuestionSummary` traz `Version` e `ReportCount` corretos e resposta HTTP de `GET /api/questions`
//    NÃO expõe `correctAlternativeId` nem `rationale`.
// 4. `GET /api/questions/summary` retorna Total, Available, InReview, PreviousExam, AiGenerated e Boards
//    ordenados e sem duplicatas/vazios; retorna 404 para `contestId` de outro usuário.
```

- [ ] **Step 2: Rodar os testes para confirmar falha (RED)**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter "FullyQualifiedName~QuestionManagementTests|FullyQualifiedName~ControllerRoutesTests"`
Expected: FAIL.

- [ ] **Step 3: Implementar contratos, repositório, serviço e controller**

- Atualizar `QuestionContracts.cs` com `Version = 1, ReportCount = 0` em `QuestionSummary` e os novos records `QuestionListFilter` e `QuestionBankSummaryResponse`.
- Atualizar `IQuestionRepository.cs` e implementar em `QuestionRepository.cs`:
  - `ListAsync`: aplica filtros SQL (`UserId`, `ContestId`, `Origin`, `Available`, `topicIds`). Se `query` e `board` estiverem vazios, executa paginação SQL direta (`OrderByDescending(CreatedAt).ThenByDescending(Id).Skip(...).Take(20)`) e projeta `QuestionSummary` incluindo `Version` e `ReportCount` (`db.Reports.Count(r => r.QuestionId == x.Id)`). Quando `query` ou `board` estiver preenchido, projeta `(Id, Origin, Statement, Board, Exam, SourceReference, CreatedAt)`, filtra via `StudyRules.Normalize` (incluindo `SourceReference` apenas se `Origin == QuestionOrigin.PreviousExam`), ordena por `CreatedAt DESC, Id DESC`, pagina os IDs e carrega os `QuestionSummary` da página mantendo a ordem.
  - `GetSummaryAsync`: consulta `AsNoTracking()` em `db.Questions` filtrando `UserId` e `ContestId`, retornando contagens e `Boards` distintas não-vazias aparadas e ordenadas com `StringComparer.OrdinalIgnoreCase`.
- Atualizar `QuestionService.cs`:
  - Validar `status` (`null`/vazio/`"all"` → `null`; `"available"` → `true`; `"review"` → `false`; senão `400`), `origin` (`Enum.IsDefined`), `query` (trim, max 200), `board` (trim, max 150).
  - Validar `contestId` (se informado e `notices is not null`, retornar `404` se não pertencer ao usuário).
  - Se `topicId` informado: expandir via `topicService.Expand(userId, [topicId.Value], ct, filter.ContestId)` (ou fallback para `[topicId.Value]` com verificação via `topics.FindAsync` caso `topicService` seja nulo em testes legados), retornando `404` se não encontrado ou de outro concurso/usuário.
- Atualizar `QuestionsController.cs` com os query params em `List` e o novo endpoint `[HttpGet("summary")]`.

- [ ] **Step 4: Rodar os testes de Task 1, rotas e arquitetura**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter "FullyQualifiedName~QuestionManagementTests|FullyQualifiedName~ControllerRoutesTests|FullyQualifiedName~ArchitectureTests"`
Expected: PASS em todos os testes.

- [ ] **Step 5: Commit**

```powershell
git add backend/Application/Contracts/QuestionContracts.cs backend/Application/Abstractions/IQuestionRepository.cs backend/Infrastructure/Persistence/Repositories/QuestionRepository.cs backend/Application/Questions/QuestionService.cs backend/Controllers/QuestionsController.cs tests/EstudaConcursos.Tests/ControllerRoutesTests.cs tests/EstudaConcursos.Tests/QuestionManagementTests.cs
git commit -m "feat(questions): add filtered search and bank summary endpoints"
```

---

### Task 2: Detalhe, edição versionada, disponibilidade e exclusão no backend

**Files:**
- Modify: `backend/Application/Contracts/QuestionContracts.cs`
- Modify: `backend/Application/Abstractions/IQuestionRepository.cs`
- Modify: `backend/Infrastructure/Persistence/Repositories/QuestionRepository.cs`
- Modify: `backend/Application/Questions/QuestionService.cs`
- Modify: `backend/Controllers/QuestionsController.cs`
- Modify: `tests/EstudaConcursos.Tests/ControllerRoutesTests.cs`
- Modify: `tests/EstudaConcursos.Tests/QuestionManagementTests.cs`

**Interfaces:**
- Consumes (da Task 1): `QuestionSummary`, `QuestionService` constructor with `TopicService`/`INoticeRepository`.
- Produces:
  - Em `QuestionContracts.cs`:
    - `public sealed record QuestionReportResponse(Guid Id, string Reason, DateTimeOffset CreatedAt);`
    - `public sealed record QuestionDetailResponse(Guid Id, Guid? ContestId, int Version, bool Available, QuestionOrigin Origin, string Statement, IReadOnlyList<OptionSnapshot> Alternatives, int CorrectIndex, Guid CorrectAlternativeId, Guid[] TopicIds, string Board, string Exam, string Role, int? Year, string? SourceUrl, string? AnswerSourceUrl, string? SourceReference, string? Model, string? Rationale, DateTimeOffset CreatedAt, IReadOnlyList<QuestionReportResponse> Reports);`
    - `public sealed record UpdateQuestionInput(string Statement, string[] Alternatives, int CorrectIndex, Guid[] TopicIds, string Board, string Exam, string Role, int? Year, string? SourceUrl, string? SourceReference, string? Rationale, bool Available, bool OfficialAnswerConfirmed = false);`
    - `public sealed record SetQuestionAvailabilityInput(bool Available, bool OfficialAnswerConfirmed = false);`
  - Em `IQuestionRepository`:
    - `Task<Question?> FindDetailedAsync(string userId, Guid id, CancellationToken ct);`
    - `Task<IReadOnlyList<QuestionReport>> ListReportsAsync(string userId, Guid questionId, CancellationToken ct);`
    - `void Remove(Question question);`
  - Em `QuestionService`:
    - `public Task<QuestionDetailResponse> Get(string userId, Guid id, CancellationToken ct)`
    - `public Task<QuestionDetailResponse> Update(string userId, Guid id, UpdateQuestionInput input, CancellationToken ct)`
    - `public Task<QuestionSummary> SetAvailability(string userId, Guid id, SetQuestionAvailabilityInput input, CancellationToken ct)`
    - `public Task Delete(string userId, Guid id, CancellationToken ct)`
  - Em `QuestionsController`:
    - `GET /api/questions/{id:guid}`
    - `PUT /api/questions/{id:guid}`
    - `POST /api/questions/{id:guid}/availability`
    - `DELETE /api/questions/{id:guid}`

- [ ] **Step 1: Escrever testes falhando em `QuestionManagementTests.cs` e atualizar `ControllerRoutesTests.cs`**

Adicionar as 4 novas rotas em `ControllerRoutesTests.cs` e testes em `QuestionManagementTests.cs` cobrindo:
```csharp
// 1. GET /api/questions/{id}: retorna detalhe completo + relatos ordenados do mais recente ao mais antigo; 404 para outro usuário.
// 2. PUT /api/questions/{id} (Review Focus #2): editar enunciado, mudar quantidade de alternativas (5->4 e 4->5),
//    alterar CorrectIndex e Rationale (até 20.000 chars) incrementa Version, atualiza CorrectAlternativeId sem órfãos,
//    e preserva o StudyItem.Snapshot de sessão anterior intacto. Editar apenas Available/metadados NÃO incrementa Version.
// 3. PUT /api/questions/{id} regras de proteção (Review Focus #3):
//    - Fingerprint colidindo com outra questão do mesmo concurso retorna 409;
//    - PreviousExam exige URL HTTPS + Board/Exam/SourceReference + OfficialAnswerConfirmed ao alterar conteúdo ou reativar (false -> true);
//    - AiGenerated ignora tentativas de sobrescrever SourceUrl/SourceReference, preservando PromptVersion original e aceitando Rationale de 20.000 chars (e rejeitando 20.001);
//    - TopicIds de outro concurso ou inexistentes retornam 400.
// 4. POST /api/questions/{id}/availability: desativa e reativa AiGenerated (sem bump de Version), idempotente,
//    exige OfficialAnswerConfirmed para reativar PreviousExam (false -> true), retorna 404 para terceiros.
// 5. DELETE /api/questions/{id} (Review Focus #4): remove questão/alternativas/relatos (204), 404 para terceiros,
//    e preserva histórico respondido em StudyItems, GET /api/study/sessions/{id}, GET /api/dashboard e GET /api/reporting/performance.
// 6. Fluxo HTTP autenticado + proteção CSRF em PUT/POST/DELETE.
```

- [ ] **Step 2: Rodar os testes para confirmar falha (RED)**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --filter "FullyQualifiedName~QuestionManagementTests|FullyQualifiedName~ControllerRoutesTests"`
Expected: FAIL.

- [ ] **Step 3: Implementar detalhe, edição versionada, disponibilidade e exclusão**

- Adicionar os novos records em `QuestionContracts.cs`.
- Implementar `FindDetailedAsync` (tracked, `Include(x => x.Alternatives).Include(x => x.Topics)`), `ListReportsAsync` (`AsNoTracking()`, filtrado por `UserId` e `QuestionId`, ordenado por `CreatedAt DESC, Id DESC`) e `Remove` em `QuestionRepository.cs`.
- Implementar `Get`, `Update`, `SetAvailability` e `Delete` em `QuestionService.cs`:
  - Extrair `ComputeFingerprint(string statement, string[] options)` para reutilizar entre `Save` e `Update`.
  - Em `Update`:
    - Validar `Statement` (10..20000), `Alternatives` (2..6, 1..5000, distintas após `StudyRules.Normalize`), `CorrectIndex` (0..N-1), `TopicIds` (>= 1, todos do `userId` e do mesmo `question.ContestId`), `Year` (se informado, `1900..DateTime.UtcNow.Year`), `Rationale` (trim; vazio → `null`; se não vazio, max 20000).
    - Regras por `question.Origin`:
      - `PreviousExam`: `Board` (1..150), `Exam` (1..300), `Role` (0..300), `SourceReference` (1..300), `SourceUrl` (`Guard.HttpUrl`); exigir `input.OfficialAnswerConfirmed` se conteúdo mudou (`statementChanged || alternativesChanged || correctChanged`) ou se `!question.Available && input.Available`.
      - `AiGenerated`: `Board` (0..150), `Exam` (0..300), `Role` (0..300); **preservar** `question.SourceUrl` e `question.SourceReference` sem alterá-los.
    - Conferir colisão de `Fingerprint` com `other.Id != question.Id` → `409`.
    - Incrementar `question.Version++` quando `statementChanged || alternativesChanged || correctChanged || rationaleChanged`.
    - Atualizar `question.Alternatives` em posição (`0..N-1`) reaproveitando registros existentes pela ordem atual, adicionando novos quando crescer e removendo excedentes quando encolher; definir `question.CorrectAlternativeId = orderedAlternatives[input.CorrectIndex].Id`.
    - Sincronizar `question.Topics` removendo IDs desmarcados e adicionando novos.
    - Confirmar via `unitOfWork.SaveChangesAsync(ct)` e retornar `QuestionDetailResponse`.
  - Em `SetAvailability`: validar confirmação oficial ao reativar `PreviousExam`, atualizar `question.Available`, salvar e retornar `QuestionSummary` (incluindo `Version` e contagem atual de `Reports`).
  - Em `Delete`: buscar `FindAsync`, lançar `404` se nulo, `repository.Remove(question)` e `unitOfWork.SaveChangesAsync(ct)`.
- Adicionar os 4 endpoints em `QuestionsController.cs`.

- [ ] **Step 4: Rodar toda a suíte de testes do backend + checagem de EF migrations**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore --nologo --verbosity minimal`
Expected: PASS em todos os testes (299 anteriores + novos de `QuestionManagementTests`).
Run: `dotnet ef migrations has-pending-model-changes --project backend/EstudaConcursos.Api.csproj --no-build`
Expected: `No changes have been made to the model since the last migration.`

- [ ] **Step 5: Commit**

```powershell
git add backend/Application/Contracts/QuestionContracts.cs backend/Application/Abstractions/IQuestionRepository.cs backend/Infrastructure/Persistence/Repositories/QuestionRepository.cs backend/Application/Questions/QuestionService.cs backend/Controllers/QuestionsController.cs tests/EstudaConcursos.Tests/ControllerRoutesTests.cs tests/EstudaConcursos.Tests/QuestionManagementTests.cs
git commit -m "feat(questions): add question detail, versioned edit, availability toggle, and delete endpoints"
```

---

### Task 3: Frontend — `Api.delete`, modelos, barra de filtros e fila "Em revisão" em `/questoes`

**Files:**
- Modify: `frontend/src/app/core/api.ts`
- Modify: `frontend/src/app/core/models.ts`
- Modify: `frontend/src/app/features/questions.ts`
- Modify: `frontend/src/app/features/questions.html`
- Create: `frontend/src/app/features/questions.css`
- Modify: `frontend/src/app/features/questions.spec.ts`

**Interfaces:**
- Consumes (das Tasks 1 e 2): `GET /api/questions` (filtrado), `GET /api/questions/summary`, `POST /api/questions/{id}/availability`.
- Produces:
  - Em `api.ts`: `delete<T = void>(url: string): Promise<T>`
  - Em `models.ts`: `QuestionStatusFilter`, `QuestionBankSummary`, `QuestionReportItem`, `QuestionDetail`, `UpdateQuestionPayload`, e `version?`, `reportCount?` em `Question`.
  - Em `QuestionsPage`: filtros `filterQuery`, `filterTopicId`, `filterOrigin`, `filterBoard`, `filterStatus`, `summary` signal, `setStatusFilter()`, `applyFilters()`, `clearFilters()`, `toggleAvailability()`.

- [ ] **Step 1: Atualizar `api.ts` e `models.ts` e escrever testes falhando em `frontend/src/app/features/questions.spec.ts`**

Adicionar em `questions.spec.ts` casos testando:
- Carrega `/questions/summary?contestId=one` junto com `/questions?page=1&contestId=one`, exibe os botões de status `Todas`, `Disponíveis` e `Em revisão (N)` com `aria-pressed`.
- Aplicar filtros (`filterQuery`, `filterTopicId`, `filterOrigin`, `filterBoard`, `filterStatus='review'`) monta os query params esperados em `/questions?page=1&contestId=...&q=...&topicId=...&origin=...&board=...&status=review` e botão **Limpar filtros** reseta tudo e recarrega.
- Trocar concurso limpa todos os filtros e recarrega `/questions/summary` e `/questions`; respostas atrasadas de `/questions` ou `/questions/summary` são descartadas (Review Focus #5).
- Na lista: exibe `v2` e contagem de relatos quando presentes, nunca exibe gabarito; botão **Desativar** / **Reativar** chama `POST /questions/{id}/availability` para `AiGenerated`, enquanto clicar em **Reativar** em uma questão `PreviousExam` em revisão abre o editor em vez de reativar direto (Review Focus #5).
- Atualizar mock padrão em `questions.spec.ts` para responder `summary` quando `url.startsWith('/questions/summary')` e incluir `put` e `delete` no objeto `api`.

- [ ] **Step 2: Rodar `questions.spec.ts` para confirmar falha (RED)**

Run (em `frontend`): `npm test -- --include src/app/features/questions.spec.ts`
Expected: FAIL nos novos testes.

- [ ] **Step 3: Implementar barra de filtros, resumo e alternância rápida em `questions.ts`, `questions.html` e `questions.css`**

- Em `questions.ts`:
  - Adicionar `styleUrl: './questions.css'`.
  - Sinais e estado: `summary = signal<QuestionBankSummary | null>(null)`, `filterStatus = signal<QuestionStatusFilter>('all')`, `filterQuery = ''`, `filterTopicId = ''`, `filterOrigin: Origin | 'all' = 'all'`, `filterBoard = ''`, `togglingId = signal<string | null>(null)`, contadores `listRequest` e `summaryRequest`.
  - `loadSummary()` com descarte de resposta atrasada (`request !== this.summaryRequest || contestId !== this.contests.id()`).
  - `load(page = 1)` montando `URLSearchParams` (preservando exatamente `/questions?page=1&contestId=two` quando nenhum filtro extra está ativo, para manter 100% de compatibilidade com testes existentes!) e guardando `listRequest`.
  - `setStatusFilter(status)`, `applyFilters()`, `clearFilters()`, `hasActiveFilters()`.
  - `toggleAvailability(q: Question)`: se `!q.available && q.origin === 'PreviousExam'`, redireciona para `openEditor(q.id)` (implementado na Task 4, inicialmente um stub que marca `editingId` ou já preparado); caso contrário envia `POST /questions/${q.id}/availability` com `{ available: !q.available }`, recarrega lista, resumo e temas.
  - Em `changeContest()`, limpar filtros, fechar editor, limpar lista/resumo antigos e recarregar temas + resumo + lista.
- Em `questions.html` e `questions.css`:
  - Faixa de status com `role="group"` (`aria-label="Filtrar por situação"`) e `[attr.aria-pressed]`: `Todas`, `Disponíveis` e `Em revisão` com contador.
  - Formulário compacto de filtros (`q`, `topicId`, `origin`, `board` com `<datalist>`, botões **Filtrar** e **Limpar filtros**).
  - Cartão da questão mostrando `v{{q.version}}` (se `> 1`), `{{q.reportCount}} relato(s)` (se `> 0`), e botões **Revisar / Editar** e **Desativar / Reativar**.

- [ ] **Step 4: Rodar `questions.spec.ts` para confirmar verde (GREEN)**

Run (em `frontend`): `npm test -- --include src/app/features/questions.spec.ts`
Expected: PASS em todos os testes de `questions.spec.ts`.

- [ ] **Step 5: Commit**

```powershell
git add frontend/src/app/core/api.ts frontend/src/app/core/models.ts frontend/src/app/features/questions.ts frontend/src/app/features/questions.html frontend/src/app/features/questions.css frontend/src/app/features/questions.spec.ts
git commit -m "feat(frontend): add question bank search, filters, summary badges, and availability toggle"
```

---

### Task 4: Frontend — Painel de Revisar/Editar com relatos e exclusão em 2 passos

**Files:**
- Modify: `frontend/src/app/features/questions.ts`
- Modify: `frontend/src/app/features/questions.html`
- Modify: `frontend/src/app/features/questions.css`
- Modify: `frontend/src/app/features/questions.spec.ts`

**Interfaces:**
- Consumes (das Tasks 2 e 3): `GET /api/questions/{id}`, `PUT /api/questions/{id}`, `DELETE /api/questions/{id}`, `Api.put`, `Api.delete`, `QuestionDetail`, `UpdateQuestionPayload`.
- Produces: fluxo completo de revisão, edição e exclusão de questões no `QuestionsPage`.

- [ ] **Step 1: Escrever testes falhando em `frontend/src/app/features/questions.spec.ts`**

Adicionar casos testando:
- Clicar em **Revisar / Editar** chama `GET /questions/{id}`, exibe o painel com a lista de relatos (`reports`), alternativas, gabarito selecionado, explicação pronta e temas marcados.
- Para `AiGenerated`: exibe modelo/versão do prompt como somente-leitura, **não** renderiza campos editáveis de `sourceUrl`/`sourceReference` nem checkbox de confirmação oficial, e salva alterações via `PUT /questions/{id}` atualizando lista, resumo e temas.
- Para `PreviousExam`: renderiza `sourceUrl`, `sourceReference` e exige o checkbox `officialAnswerConfirmed` ao alterar conteúdo ou marcar `available = true` para reativar; envia `officialAnswerConfirmed: true` no `PUT /questions/{id}`.
- Exclusão definitiva em 2 passos: clicar em **Excluir questão** abre a confirmação embutida (sem `window.confirm`) informando que o histórico de tentativas será preservado; **Cancelar** fecha a confirmação sem chamar `DELETE`; **Confirmar exclusão** chama `DELETE /questions/{id}`, fecha o editor e recarrega lista, resumo e temas.
- Review Focus #5: abrir a questão A (lenta) e depois abrir a questão B ou trocar de concurso descarta o carregamento atrasado da questão A.

- [ ] **Step 2: Rodar `questions.spec.ts` para confirmar falha (RED)**

Run (em `frontend`): `npm test -- --include src/app/features/questions.spec.ts`
Expected: FAIL nos novos testes.

- [ ] **Step 3: Implementar o painel de Revisar/Editar e exclusão em 2 passos em `questions.ts`, `questions.html` e `questions.css`**

- Em `questions.ts`:
  - Sinais de edição: `editing = signal<QuestionDetail | null>(null)`, `loadingDetailId = signal<string | null>(null)`, `savingEdit = signal(false)`, `deletingEdit = signal(false)`, `confirmDelete = signal(false)`, `editError = signal('')`, contador `detailRequest`.
  - Estado do formulário de edição (`editStatement`, `editAlternatives`, `editCorrectIndex`, `editTopicIds`, `editBoard`, `editExam`, `editRole`, `editYear`, `editSourceUrl`, `editSourceReference`, `editRationale`, `editAvailable`, `editOfficialConfirmed`).
  - `openEditor(id: string)` carregando `GET /questions/${id}` com proteção contra resposta atrasada (`detailRequest` + `contestId`); preenche os campos e limpa `confirmDelete`/`editError`.
  - Helpers `toggleEditTopic(id)`, `addEditOption()`, `removeEditOption()`, `needsOfficialConfirmation()` (true quando `editing()?.origin === 'PreviousExam'` e conteúdo mudou ou `(!editing()!.available && editAvailable)`).
  - `saveEdit(form: NgForm)` enviando `PUT /questions/${id}`, atualizando mensagem de sucesso, fechando editor e recarregando lista + resumo + temas.
  - `requestDelete()`, `cancelDelete()`, `confirmDeleteQuestion()` chamando `api.delete('/questions/' + id)`, fechando editor, recarregando lista + resumo + temas e mostrando feedback.
  - `closeEditor()` limpando estado e incrementando `detailRequest`.
- Em `questions.html` e `questions.css`:
  - Renderizar o painel `.question-editor` na aba `list` quando `editing()` estiver aberto, com:
    - Bloco de **Relatos registrados** (se `reports.length > 0`) com data formatada (`dd/MM/yyyy HH:mm`) e motivo.
    - Campos editáveis validados (`maxlength="20000"` em `editRationale`), alternativas dinâmicas (2–6), temas do concurso em checkboxes, origem exibida com `<app-origin-badge>`, metadados somente-leitura (`model` / `sourceReference`) para `AiGenerated`, campos de fonte oficial + checkbox de confirmação para `PreviousExam`.
    - Barra de ações com **Salvar alterações** / **Salvar e reativar**, **Fechar**, e fluxo de exclusão em 2 passos (`data-action="request-delete"`, `data-action="confirm-delete"`, `data-action="cancel-delete"`).

- [ ] **Step 4: Rodar toda a suíte de testes do frontend e build de produção**

Run (em `frontend`): `npm test`
Expected: PASS em todos os testes Angular (110 anteriores + novos de `questions.spec.ts`).
Run (em `frontend`): `npm run build`
Expected: Build concluído sem erros.

- [ ] **Step 5: Commit**

```powershell
git add frontend/src/app/features/questions.ts frontend/src/app/features/questions.html frontend/src/app/features/questions.css frontend/src/app/features/questions.spec.ts
git commit -m "feat(frontend): add question review/edit panel with reports history and two-step delete"
```

---

### Task 5: Verificação final integrada e atualização da documentação

**Files:**
- Modify: `docs/ESPECIFICACOES.md`
- Modify: `docs/ARQUITETURA.md`

**Interfaces:**
- Consumes: todas as entregas das Tasks 1–4.
- Produces: documentação oficial atualizada com o comportamento confirmado, rotas, decisões técnicas e resultados reais dos testes.

- [ ] **Step 1: Executar todas as verificações automatizadas**

Run:
```powershell
dotnet build backend/EstudaConcursos.Api.csproj --no-restore
dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --no-restore
dotnet ef migrations has-pending-model-changes --project backend/EstudaConcursos.Api.csproj --no-build
```
Run (em `frontend`):
```powershell
npm test
npm run build
```
Expected: todos os builds, testes e verificação de modelo EF verdes.

- [ ] **Step 2: Atualizar `docs/ESPECIFICACOES.md` e `docs/ARQUITETURA.md`**

- Acrescentar a seção **40. Gestão do Banco de Questões e fila de revisão — 01/01/2027** em `docs/ESPECIFICACOES.md` com o escopo confirmado, regras de versionamento, rastreabilidade de `AiGenerated`, exclusão preservando histórico e contagens reais dos testes executados (registrando limites não executados).
- Atualizar `docs/ARQUITETURA.md` documentando as novas rotas em `QuestionsController`, os métodos de `QuestionService`/`IQuestionRepository`, `Api.delete`, e a ausência de novas migrations.

- [ ] **Step 3: Commit da documentação**

```powershell
git add docs/ESPECIFICACOES.md docs/ARQUITETURA.md docs/superpowers/specs/2027-01-01-gestao-banco-questoes-design.md docs/superpowers/plans/2027-01-01-gestao-banco-questoes.md
git commit -m "docs: record question bank management and review queue specifications"
```
