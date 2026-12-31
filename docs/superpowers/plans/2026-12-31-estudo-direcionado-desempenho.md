# Bloco 1 — Estudo Direcionado e Desempenho por Tema e Período — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Adicionar seleção direcionada de questões (Inéditas, Caderno de erros e Revisão espaçada) na Hora de estudar e relatórios de desempenho por tema, origem e período em Meu desempenho e no Painel inicial, sem criar novas tabelas ou migrations.

**Architecture:** Regras puras de revisão espaçada e classificação de estado residem em `Domain` (`SpacedRepetitionRules`), derivando tudo das tentativas de treino já persistidas em `StudyItems`. `Application` orquestra seleção, resumo de modos e agregação de métricas via `StudyService` e `ReportingService` usando `TimeProvider`; `Infrastructure` fornece projeções EF Core enxutas compatíveis com PostgreSQL e SQLite em memória; Angular 21 integra o seletor de modos com contagens ao vivo em `/estudar`, o relatório analítico em `/historico` e cartões acionáveis em `/`.

**Tech Stack:** C# / .NET 10 / ASP.NET Core MVC / Entity Framework Core (PostgreSQL + SQLite in-memory tests) / xUnit / Angular 21 / TypeScript estrito / Vitest.

**Spec:** `docs/superpowers/specs/2026-12-26-estudo-direcionado-desempenho-design.md`

## Global Constraints

- Backend em projeto único `backend/EstudaConcursos.Api.csproj`; respeitar fronteiras verificadas por `ArchitectureTests`: `Domain` não depende de `Application`, `Infrastructure`, EF Core ou ASP.NET Core; `Application` não depende de `Infrastructure`, `Controllers`, EF Core ou `Microsoft.Extensions.*`; interfaces em `Application/Abstractions` não expõem `DbSet` nem `IQueryable`.
- Preservar todas as rotas e contratos existentes; toda nova rota deve exigir autenticação (herdar `AuthenticatedController`) e ser registrada em `tests/EstudaConcursos.Tests/ControllerRoutesTests.cs`.
- Nenhuma migration ou alteração no modelo EF Core (`dotnet ef migrations has-pending-model-changes` deve confirmar ausência de pendências).
- Isolar estritamente por `UserId` e `ContestId` (incluindo `ContestId == null` para o acervo legado).
- Excluir sessões de simulado (`SimulationPlan != null`) de seleção direcionada, contagens de revisão e relatórios de treino.
- Nunca expor gabarito ou explicações antes da resposta salva; nunca preencher silenciosamente modos filtrados com questões fora do critério.
- Não adicionar bibliotecas externas de gráficos no frontend; respeitar `aria-busy`, proteção contra respostas atrasadas e `prefers-reduced-motion`.
- Manter `origin = 'AiGenerated'` como padrão em acessos diretos a `/estudar` sem query params; atalhos de `/` passam `origin=all` e atalhos de `/historico` passam a origem filtrada atual.

## Review Focus

1. **Respostas no fim da noite em fuso diferente de UTC (ex.: 22:30 UTC-3 = 01:30 UTC do dia seguinte):** com `tzOffsetMinutes=-180`, a resposta deve entrar na data civil local correta na janela de período (`7d`/`30d`/`90d`) e na `Timeline` — coberto na Task 3.
2. **Questão marcada como indisponível (`Available = false`) após tentativas anteriores:** não deve entrar nas contagens acionáveis (`GET /api/study/summary`, `WrongNotebookCount`, `DueForReviewCount`) nem ser selecionada em novas sessões, mas suas respostas passadas continuam contabilizadas em `Answered`/`Wrong`/`Topics`/`Timeline` — coberto nas Tasks 2 e 3.
3. **Snapshot histórico referenciando `TopicId` ausente no cadastro atual do concurso:** `GET /api/reporting/performance` e `GET /api/dashboard` ignoram o tema ausente sem lançar exceção e preservam a resposta nos totais globais e na `Timeline` — coberto na Task 3.
4. **Concurso ou período sem respostas (com ou sem erros antigos fora do período):** `GET /api/reporting/performance` retorna `Accuracy = 0`, `Topics = []`, `Timeline = []` e `ByOrigin` com ambas as origens zeradas (sem divisão por zero), preservando `WrongNotebookCount` e `DueForReviewCount` atuais do concurso — coberto na Task 3.
5. **Query params inválidos/inexistentes em `/estudar` (ex.: `?mode=Foo&origin=Bar&topicId=desconhecido`) e respostas atrasadas de `/api/study/summary`:** fallback seguro (`mode='Random'`, `origin='AiGenerated'`, sem selecionar `topicId` inexistente) e descarte de respostas antigas ao trocar filtros rapidamente — coberto na Task 4.

---

### Task 1: Regras de domínio de estudo direcionado e revisão espaçada

**Files:**
- Create: `backend/Domain/Enums/StudySelectionMode.cs`
- Create: `backend/Domain/Services/SpacedRepetitionRules.cs`
- Test: `tests/EstudaConcursos.Tests/SpacedRepetitionRulesTests.cs`

**Interfaces:**
- Consumes: nenhum artefato novo.
- Produces (namespace `EstudaConcursos.Domain`):
  - `public enum StudySelectionMode { Random = 0, Unanswered = 1, WrongAnswers = 2, SpacedReview = 3 }`
  - `public sealed record QuestionAttemptFact(bool IsCorrect, DateTimeOffset AnsweredAt, Guid ItemId);`
  - `public sealed record QuestionReviewStatus(int AttemptCount, int WrongCount, DateTimeOffset? LastAnsweredAt, bool? LastWasCorrect, int ConsecutiveCorrect, int IntervalDays, DateTimeOffset? NextReviewAt, bool IsUnanswered, bool InWrongNotebook, bool IsDueForReview);`
  - `public sealed record StudyCandidateStatus(Guid QuestionId, QuestionReviewStatus Status);`
  - `public sealed record StudyModeCounts(int TotalAvailable, int Unanswered, int WrongAnswers, int DueForReview);`
  - `public static class SpacedRepetitionRules`:
    - `public static QuestionReviewStatus Evaluate(IReadOnlyList<QuestionAttemptFact> attempts, DateTimeOffset now)`
    - `public static IReadOnlyList<Guid> OrderForMode(IReadOnlyList<StudyCandidateStatus> candidates, StudySelectionMode mode)` (para `WrongAnswers` e `SpacedReview`; retorna apenas elegíveis já ordenados)
    - `public static StudyModeCounts Summarize(IReadOnlyList<StudyCandidateStatus> candidates)`

- [ ] **Step 1: Escrever os testes unitários falhando em `tests/EstudaConcursos.Tests/SpacedRepetitionRulesTests.cs`**

Criar testes cobrindo:
```csharp
[Fact]
public void EvaluateReturnsUnansweredWhenNoAttempts()
// Assert: AttemptCount == 0, WrongCount == 0, LastAnsweredAt == null, LastWasCorrect == null,
// ConsecutiveCorrect == 0, IntervalDays == 0, NextReviewAt == null,
// IsUnanswered == true, InWrongNotebook == false, IsDueForReview == false

[Theory]
[InlineData(1, 1)]
[InlineData(2, 3)]
[InlineData(3, 7)]
[InlineData(4, 15)]
[InlineData(5, 30)]
[InlineData(8, 30)]
public void EvaluateComputesIntervalDaysFromConsecutiveCorrectStreak(int streak, int expectedDays)
// Cria `streak` acertos consecutivos com datas crescentes, `now` antes e exatamente igual a `lastAnsweredAt.AddDays(expectedDays)`.
// Assert: IntervalDays == expectedDays, IsDueForReview == false 1 segundo antes, true no instante exato.

[Fact]
public void EvaluatePlacesLatestMistakeInWrongNotebookAndClearsAfterCorrectAnswer()
// Tentativas: [Acerto D-5, Erro D-2] -> ConsecutiveCorrect == 0, IntervalDays == 0, InWrongNotebook == true, IsDueForReview == true, WrongCount == 1.
// Tentativas fora de ordem cronológica: [Acerto D-1, Erro D-2] -> ordena por (AnsweredAt, ItemId), resultado: ConsecutiveCorrect == 1, InWrongNotebook == false, NextReviewAt == D-1 + 1 dia.

[Fact]
public void OrderForModeSortsWrongAnswersByOldestMistakeAndSpacedReviewByErrorsThenMostOverdue()
// WrongAnswers: retorna somente InWrongNotebook == true ordenados por LastAnsweredAt ASC, QuestionId ASC.
// SpacedReview: retorna somente IsDueForReview == true ordenados por InWrongNotebook DESC, NextReviewAt ASC, ConsecutiveCorrect ASC, QuestionId ASC; exclui não-vencidas e inéditas.

[Fact]
public void SummarizeCountsAllModesAccurately()
// Mistura 1 inédita, 1 erro pendente, 1 acerto vencido, 1 acerto futuro -> TotalAvailable=4, Unanswered=1, WrongAnswers=1, DueForReview=2.
```

- [ ] **Step 2: Rodar os testes para confirmar falha de compilação**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --filter FullyQualifiedName~SpacedRepetitionRulesTests`
Expected: FAIL (tipos `StudySelectionMode` e `SpacedRepetitionRules` não existem).

- [ ] **Step 3: Implementar `StudySelectionMode.cs` e `SpacedRepetitionRules.cs`**

- Criar `backend/Domain/Enums/StudySelectionMode.cs` com os 4 valores (`Random = 0`, `Unanswered = 1`, `WrongAnswers = 2`, `SpacedReview = 3`).
- Criar `backend/Domain/Services/SpacedRepetitionRules.cs` com `QuestionAttemptFact`, `QuestionReviewStatus`, `StudyCandidateStatus`, `StudyModeCounts` e os métodos `Evaluate`, `OrderForMode` e `Summarize` seguindo exatamente a escada de intervalos (`0, 1, 3, 7, 15, 30` dias) e os critérios de ordenação da seção 5.1 da spec.

- [ ] **Step 4: Rodar os testes de domínio e arquitetura**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --filter "FullyQualifiedName~SpacedRepetitionRulesTests|FullyQualifiedName~ArchitectureTests"`
Expected: PASS em todos os testes.

- [ ] **Step 5: Commit**

```powershell
git add backend/Domain/Enums/StudySelectionMode.cs backend/Domain/Services/SpacedRepetitionRules.cs tests/EstudaConcursos.Tests/SpacedRepetitionRulesTests.cs
git commit -m "feat(domain): add spaced repetition and directed study rules"
```

---

### Task 2: Seleção direcionada e resumo de modos no backend (`StudyService`, `QuestionRepository`, `StudyController`)

**Files:**
- Modify: `backend/Application/Contracts/StudyContracts.cs`
- Modify: `backend/Application/Abstractions/IQuestionRepository.cs`
- Modify: `backend/Infrastructure/Persistence/Repositories/QuestionRepository.cs`
- Modify: `backend/Application/Studies/StudyService.cs`
- Modify: `backend/Controllers/StudyController.cs`
- Modify: `backend/Configuration/ServiceCollectionExtensions.cs`
- Modify: `tests/EstudaConcursos.Tests/ControllerRoutesTests.cs`
- Create: `tests/EstudaConcursos.Tests/DirectedStudyTests.cs`

**Interfaces:**
- Consumes (da Task 1): `StudySelectionMode`, `QuestionAttemptFact`, `StudyCandidateStatus`, `StudyModeCounts`, `SpacedRepetitionRules`.
- Produces:
  - Em `StudyContracts.cs`:
    - `public sealed record StartSessionInput(Guid[] TopicIds, QuestionOrigin? Origin, int Count = 10, Guid? ContestId = null, StudySelectionMode Mode = StudySelectionMode.Random);`
    - `public sealed record StudyModeSummaryResponse(int TotalAvailable, int Unanswered, int WrongAnswers, int DueForReview);`
    - `public sealed record QuestionAttemptRow(Guid QuestionId, bool IsCorrect, DateTimeOffset AnsweredAt, Guid ItemId);`
  - Em `IQuestionRepository`:
    - `Task<IReadOnlyList<Guid>> ListEligibleIdsAsync(string userId, IReadOnlyCollection<Guid> topicIds, QuestionOrigin? origin, CancellationToken ct, Guid? contestId = null);`
    - `Task<IReadOnlyList<QuestionAttemptRow>> ListTrainingAttemptsAsync(string userId, IReadOnlyCollection<Guid> questionIds, CancellationToken ct, Guid? contestId = null);`
    - `Task<IReadOnlyList<Question>> LoadByIdsAsync(string userId, IReadOnlyCollection<Guid> ids, CancellationToken ct);`
  - Em `StudyService`:
    - Construtor retrocompatível: `public sealed class StudyService(IStudyRepository repository, IQuestionRepository questions, TopicService topics, IUnitOfWork unitOfWork, TimeProvider? clock = null)`
    - `public Task<StudyModeSummaryResponse> Summary(string userId, Guid[]? topicIds, QuestionOrigin? origin, CancellationToken ct, Guid? contestId = null)`
  - Em `StudyController`:
    - `GET /api/study/summary` (parâmetros de query: `[FromQuery] Guid? contestId`, `[FromQuery] QuestionOrigin? origin`, `[FromQuery] Guid[]? topicIds`)

- [ ] **Step 1: Escrever testes de serviço e integração HTTP falhando em `tests/EstudaConcursos.Tests/DirectedStudyTests.cs` e atualizar `ControllerRoutesTests.cs`**

Adicionar `"GET /api/study/summary"` em `ControllerRoutesTests.cs` e criar `DirectedStudyTests.cs` testando:
```csharp
// 1. Unanswered seleciona apenas questões sem resposta e retorna 409 com
//    "Você já respondeu todas as questões disponíveis para esses filtros." quando todas foram respondidas.
// 2. WrongAnswers seleciona apenas questões cuja última resposta foi erro, ordenadas pelo erro mais antigo;
//    ao acertar novamente uma questão do caderno, ela sai de WrongAnswers; vazio retorna 409 com
//    "Nenhum erro pendente encontrado para esses filtros."
// 3. SpacedReview seleciona apenas questões vencidas (usando FakeTimeProvider avançando 1/3/7 dias),
//    priorizando erros antes de revisões de acertos e mais atrasadas primeiro; vazio retorna 409 com
//    "Nenhuma questão vencida para revisão com esses filtros no momento."
// 4. Questão reportada (Available = false) com erro anterior NÃO entra em Summary nem em WrongAnswers/SpacedReview (Review Focus #2).
// 5. Tentativas em simulado (SimulationPlan != null) NÃO afetam Summary nem seleção de treino.
// 6. GET /api/study/summary via HTTP autenticado respeita contestId, expande topicIds pai->filhos, filtra origin,
//    retorna 404 para tema ou concurso de outro usuário, e POST /api/study/sessions sem campo `mode` continua usando Random (retrocompatível),
//    enquanto `mode` inválido no JSON retorna 400.
```

- [ ] **Step 2: Rodar os testes para confirmar falha**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --filter "FullyQualifiedName~DirectedStudyTests|FullyQualifiedName~ControllerRoutesTests"`
Expected: FAIL.

- [ ] **Step 3: Implementar repositório, serviço, controller e DI**

- Atualizar `backend/Application/Contracts/StudyContracts.cs` com `Mode = StudySelectionMode.Random` em `StartSessionInput`, além de `StudyModeSummaryResponse` e `QuestionAttemptRow`.
- Atualizar `backend/Application/Abstractions/IQuestionRepository.cs` e implementar em `backend/Infrastructure/Persistence/Repositories/QuestionRepository.cs`:
  - `ListEligibleIdsAsync`: consulta `AsNoTracking()` em `db.Questions` filtrando `UserId`, `ContestId`, `Available`, `Origin` (se informado) e `topicIds` (se não vazio), projetando apenas `Id`.
  - `ListTrainingAttemptsAsync`: se `questionIds.Count == 0`, retorna `[]`; caso contrário faz join em `db.StudyItems` e `db.Sessions` (`AsNoTracking()`) filtrando `session.UserId == userId && session.ContestId == contestId && session.SimulationPlan == null && item.AnsweredAt != null && item.IsCorrect != null && questionIds.Contains(item.QuestionId)`, projetando `QuestionAttemptRow`.
  - `LoadByIdsAsync`: carrega `Question` com `Include(x => x.Alternatives)` e `Include(x => x.Topics)` (`AsSingleQuery()`, `AsNoTracking()`) filtrando `UserId` e `ids.Contains(x.Id)`.
- Atualizar `backend/Application/Studies/StudyService.cs`:
  - Validar `Enum.IsDefined(input.Mode)` (caso inválido → `AppException(400, "Modo de estudo inválido.")`).
  - Se `input.Mode == StudySelectionMode.Random`, manter `questions.SelectRandomAsync(...)` e a mensagem `409` existente.
  - Nos modos `Unanswered`, `WrongAnswers` e `SpacedReview`: carregar `eligibleIds`, carregar `attempts`, agrupar por `QuestionId` e avaliar via `SpacedRepetitionRules.Evaluate(..., now)` (usando `(clock ?? TimeProvider.System).GetUtcNow()`).
  - Para `Unanswered`, embaralhar os IDs com `Random.Shared.Shuffle` e pegar até `input.Count`; para `WrongAnswers` e `SpacedReview`, usar `SpacedRepetitionRules.OrderForMode(...)` e pegar até `input.Count`.
  - Carregar entidades completas via `LoadByIdsAsync` preservando a ordem dos IDs escolhidos.
  - Se nenhum ID elegível, lançar `AppException(409, ...)` com a mensagem exata do modo definida na seção 5.1 da spec.
  - Implementar `Summary(...)` usando `topics.Expand` (retornando `404` para concurso/tema inválido), `ListEligibleIdsAsync`, `ListTrainingAttemptsAsync` e `SpacedRepetitionRules.Summarize`.
- Atualizar `backend/Controllers/StudyController.cs`: alterar `[Route("api/study/sessions")]` para `[Route("api/study")]` preservando todas as rotas `"sessions"`, `"sessions/{id:guid}"`, etc., e acrescentar `[HttpGet("summary")]` (confirmar que `ControllerRoutesTests` valida todas as rotas idênticas + a nova).
- Registrar `services.AddSingleton(TimeProvider.System);` em `backend/Configuration/ServiceCollectionExtensions.cs`.

- [ ] **Step 4: Rodar os testes novos, os antigos de estudo, rotas e arquitetura**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --filter "FullyQualifiedName~DirectedStudyTests|FullyQualifiedName~StudyTests|FullyQualifiedName~ControllerRoutesTests|FullyQualifiedName~ArchitectureTests|FullyQualifiedName~ApiFlowTests"`
Expected: PASS em todos os testes.

- [ ] **Step 5: Commit**

```powershell
git add backend/Application/Contracts/StudyContracts.cs backend/Application/Abstractions/IQuestionRepository.cs backend/Infrastructure/Persistence/Repositories/QuestionRepository.cs backend/Application/Studies/StudyService.cs backend/Controllers/StudyController.cs backend/Configuration/ServiceCollectionExtensions.cs tests/EstudaConcursos.Tests/ControllerRoutesTests.cs tests/EstudaConcursos.Tests/DirectedStudyTests.cs
git commit -m "feat(study): add directed study selection modes and mode summary endpoint"
```

---

### Task 3: Relatório de desempenho por tema/período e enriquecimento do Dashboard (`ReportingService`, `ReportingQueries`, `ReportingController`)

**Files:**
- Create: `backend/Application/Contracts/ReportingContracts.cs`
- Modify: `backend/Application/Contracts/StudyContracts.cs`
- Modify: `backend/Application/Abstractions/IReportingQueries.cs`
- Modify: `backend/Infrastructure/Persistence/Queries/ReportingQueries.cs`
- Modify: `backend/Application/Reporting/ReportingService.cs`
- Modify: `backend/Controllers/ReportingController.cs`
- Modify: `tests/EstudaConcursos.Tests/ControllerRoutesTests.cs`
- Create: `tests/EstudaConcursos.Tests/PerformanceReportingTests.cs`

**Interfaces:**
- Consumes (da Task 1): `QuestionAttemptFact`, `SpacedRepetitionRules`.
- Produces:
  - Em `StudyContracts.cs` (retrocompatível por parâmetros default):
    - `public sealed record WeakTopicSummary(Guid TopicId, string TopicName, string? ParentTopicName, int Answered, int Correct, int Wrong, double Accuracy);`
    - `public sealed record DashboardResponse(int Topics, int Questions, int Answered, int Correct, double Accuracy, IReadOnlyList<SessionSummary> RecentSessions, int UnansweredCount = 0, int WrongNotebookCount = 0, int DueForReviewCount = 0, IReadOnlyList<WeakTopicSummary>? WeakestTopics = null);`
  - Em `ReportingContracts.cs`:
    - `public sealed record OriginPerformanceSummary(QuestionOrigin Origin, int Answered, int Correct, int Wrong, double Accuracy);`
    - `public sealed record PerformanceSummary(int Answered, int Correct, int Wrong, double Accuracy, IReadOnlyList<OriginPerformanceSummary> ByOrigin, int WrongNotebookCount, int DueForReviewCount);`
    - `public sealed record TopicPerformanceItem(Guid TopicId, string TopicName, string? ParentTopicName, int Answered, int Correct, int Wrong, double Accuracy, int WrongNotebookCount, int DueForReviewCount);`
    - `public sealed record PerformanceTimelinePoint(string Date, int Answered, int Correct, int Wrong, double Accuracy);`
    - `public sealed record PerformanceReportResponse(string Period, QuestionOrigin? Origin, Guid? ContestId, PerformanceSummary Summary, IReadOnlyList<TopicPerformanceItem> Topics, IReadOnlyList<PerformanceTimelinePoint> Timeline);`
    - Projeções de infraestrutura (em `ReportingContracts.cs`):
      - `public sealed record ReportingAttemptSnapshot(Guid ItemId, Guid QuestionId, bool IsCorrect, DateTimeOffset AnsweredAt, QuestionOrigin Origin, IReadOnlyList<Guid> TopicIds);`
      - `public sealed record ReportingAvailableQuestion(Guid QuestionId, QuestionOrigin Origin, IReadOnlyList<Guid> TopicIds);`
      - `public sealed record ReportingTopicInfo(Guid Id, string Name, Guid? ParentId);`
      - `public sealed record ReportingDataset(IReadOnlyList<ReportingTopicInfo> Topics, IReadOnlyList<ReportingAvailableQuestion> AvailableQuestions, IReadOnlyList<ReportingAttemptSnapshot> Attempts);`
  - Em `IReportingQueries`:
    - `Task<ReportingDataset> GetReportingDatasetAsync(string userId, CancellationToken ct, Guid? contestId = null);`
  - Em `ReportingService`:
    - Construtor retrocompatível: `public sealed class ReportingService(IReportingQueries queries, TimeProvider? clock = null)`
    - `public Task<PerformanceReportResponse> Performance(string userId, string? period, QuestionOrigin? origin, int? tzOffsetMinutes, CancellationToken ct, Guid? contestId = null)`
  - Em `ReportingController`:
    - `GET /api/reporting/performance` (parâmetros de query: `[FromQuery] Guid? contestId`, `[FromQuery] string? period`, `[FromQuery] QuestionOrigin? origin`, `[FromQuery] int? tzOffsetMinutes`)

- [ ] **Step 1: Escrever testes de serviço e integração HTTP falhando em `tests/EstudaConcursos.Tests/PerformanceReportingTests.cs` e atualizar `ControllerRoutesTests.cs`**

Adicionar `"GET /api/reporting/performance"` em `ControllerRoutesTests.cs` e criar `PerformanceReportingTests.cs` cobrindo:
```csharp
// 1. Períodos 7d, 30d (padrão), 90d, all + validação 400 para period inválido ou tzOffsetMinutes fora de [-840, 840].
// 2. Review Focus #1: resposta em 2026-12-26T01:30:00Z com tzOffsetMinutes=-180 cai em "2026-12-25" na Timeline e respeita a janela civil local de 7d.
// 3. Filtro `origin`: filtra Summary (Answered/Correct/Wrong/Accuracy), Topics e Timeline, MAS `Summary.ByOrigin` continua trazendo os números reais de PreviousExam e AiGenerated no concurso e período.
// 4. Ordenação de `Topics`: Accuracy ASC, Wrong DESC, Answered DESC, TopicName ASC; ParentTopicName resolvido para subtemas; WrongNotebookCount e DueForReviewCount por linha usam vínculos DIRETOS da questão disponível àquele tema (sem duplicar subtemas no pai).
// 5. Review Focus #2: questão com Available = false continua contando em Answered/Wrong/Topics/Timeline passados, mas NÃO conta em WrongNotebookCount/DueForReviewCount (nem no Dashboard).
// 6. Review Focus #3: StudyItem com Snapshot apontando para TopicId inexistente não lança exceção; mantém totais globais e Timeline, ignorando apenas a entrada de tema ausente.
// 7. Review Focus #4: concurso/período sem respostas retorna Accuracy=0, Topics=[], Timeline=[], ByOrigin com 2 itens zerados (PreviousExam e AiGenerated), preservando WrongNotebookCount/DueForReviewCount de erros antigos do concurso.
// 8. Simulados (SimulationPlan != null) são excluídos; isolamento estrito entre usuários e concursos (incluindo acervo legado contestId=null).
// 9. GET /api/dashboard retorna campos antigos + UnansweredCount, WrongNotebookCount, DueForReviewCount e WeakestTopics (máximo 5, ordenados pelos pontos fracos).
```

- [ ] **Step 2: Rodar os testes para confirmar falha**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj --filter "FullyQualifiedName~PerformanceReportingTests|FullyQualifiedName~ControllerRoutesTests"`
Expected: FAIL.

- [ ] **Step 3: Implementar `ReportingContracts.cs`, `ReportingQueries.cs`, `ReportingService.cs` e `ReportingController.cs`**

- Criar `backend/Application/Contracts/ReportingContracts.cs` e atualizar `DashboardResponse` em `StudyContracts.cs` (com defaults para não quebrar callers antigos).
- Em `backend/Infrastructure/Persistence/Queries/ReportingQueries.cs`, implementar `GetReportingDatasetAsync`:
  - Consulta `Topics` do `userId` e `contestId` (`AsNoTracking()`).
  - Consulta `Questions` disponíveis (`Available == true`) do `userId` e `contestId` (`AsNoTracking()`), projetando `Id`, `Origin` e `TopicIds`.
  - Consulta `StudyItems` respondidos (`AnsweredAt != null && IsCorrect != null`) em sessões de treino (`SimulationPlan == null`) do `userId` e `contestId` (`AsNoTracking()`), lendo `Origin` e `TopicIds` via `QuestionSnapshot.Parse(row.Snapshot)` (com fallback seguro para lista vazia se `TopicIds` for nulo).
- Em `backend/Application/Reporting/ReportingService.cs`:
  - Helper de percentual: `answered == 0 ? 0 : Math.Round(100.0 * correct / answered, 1)`.
  - Em `Dashboard(...)`: reutiliza `queries.GetTotalsAsync(...)` e `queries.GetReportingDatasetAsync(...)`, avalia `SpacedRepetitionRules` sobre `AvailableQuestions` × `Attempts` para preencher `UnansweredCount`, `WrongNotebookCount`, `DueForReviewCount` e os até 5 `WeakestTopics` (considerando todas as respostas do concurso).
  - Em `Performance(...)`:
    - Normaliza/valida `period` (`null`/vazio → `"30d"`; aceita `"7d"`, `"30d"`, `"90d"`, `"all"`, senão `AppException(400, "Período inválido. Use 7d, 30d, 90d ou all.")`).
    - Valida `tzOffsetMinutes` (`null` → `0`; fora de `-840..840` → `AppException(400, "Deslocamento de fuso horário inválido.")`).
    - Valida `origin` (`!origin.HasValue || Enum.IsDefined(origin.Value)` → senão `400`).
    - Filtra tentativas do período comparando `DateOnly.FromDateTime(attempt.AnsweredAt.ToUniversalTime().AddMinutes(offset).Date)` com a data inicial local (`localToday.AddDays(-(days - 1))` para 7/30/90).
    - Calcula `ByOrigin` sempre com `[PreviousExam, AiGenerated]` sobre todas as tentativas do período (antes de aplicar filtro `origin`).
    - Aplica filtro `origin` às tentativas do período para `Summary` (`Answered`, `Correct`, `Wrong`, `Accuracy`), `Topics` e `Timeline`.
    - Calcula `WrongNotebookCount` e `DueForReviewCount` atuais sobre `AvailableQuestions` filtradas por `origin` (quando informado) usando todas as `Attempts` do concurso, tanto para o `Summary` quanto por vínculo direto de cada `TopicId`.
- Em `backend/Controllers/ReportingController.cs`, adicionar `[HttpGet("reporting/performance")]`.

- [ ] **Step 4: Rodar toda a suíte de testes do backend + verificação de migrations**

Run: `dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj`
Expected: PASS em todos os testes (280 anteriores + novos de domínio, estudo direcionado e desempenho).
Run: `dotnet ef migrations has-pending-model-changes --project backend/EstudaConcursos.Api.csproj`
Expected: `No changes have been made to the model since the last migration.`

- [ ] **Step 5: Commit**

```powershell
git add backend/Application/Contracts/ReportingContracts.cs backend/Application/Contracts/StudyContracts.cs backend/Application/Abstractions/IReportingQueries.cs backend/Infrastructure/Persistence/Queries/ReportingQueries.cs backend/Application/Reporting/ReportingService.cs backend/Controllers/ReportingController.cs tests/EstudaConcursos.Tests/ControllerRoutesTests.cs tests/EstudaConcursos.Tests/PerformanceReportingTests.cs
git commit -m "feat(reporting): add performance report by topic and period and enrich dashboard"
```

---

### Task 4: Hora de estudar — Seletor de modos, contagens ao vivo e pré-seleção por query params (`Frontend`)

**Files:**
- Modify: `frontend/src/app/core/models.ts`
- Modify: `frontend/src/app/features/study.ts`
- Modify: `frontend/src/app/features/study.html`
- Modify: `frontend/src/app/features/study.css`
- Modify: `frontend/src/app/features/study.spec.ts`

**Interfaces:**
- Consumes (das Tasks 2 e 3): `GET /api/study/summary`, `POST /api/study/sessions` (com `mode`), `GET /api/dashboard` (novos campos), `GET /api/reporting/performance`.
- Produces (em `frontend/src/app/core/models.ts`):
  - `export type StudySelectionMode = 'Random' | 'Unanswered' | 'WrongAnswers' | 'SpacedReview';`
  - `export interface StudyModeSummary { totalAvailable: number; unanswered: number; wrongAnswers: number; dueForReview: number; }`
  - `export interface WeakTopicSummary { topicId: string; topicName: string; parentTopicName: string | null; answered: number; correct: number; wrong: number; accuracy: number; }`
  - Campos opcionais em `Dashboard`: `unansweredCount?: number; wrongNotebookCount?: number; dueForReviewCount?: number; weakestTopics?: WeakTopicSummary[];`
  - Tipos de relatório: `PerformancePeriod = '7d' | '30d' | '90d' | 'all'`, `OriginPerformanceSummary`, `PerformanceSummary`, `TopicPerformanceItem`, `PerformanceTimelinePoint`, `PerformanceReport`.

- [ ] **Step 1: Atualizar `frontend/src/app/core/models.ts` e escrever testes falhando em `frontend/src/app/features/study.spec.ts`**

Adicionar os tipos em `models.ts` e novos casos de teste em `study.spec.ts`:
- Carrega `/study/summary` ao abrir a tela e ao mudar concurso, temas selecionados, origem ou receber `questionsSaved`, exibindo as contagens em cada um dos 4 modos (`Aleatório`, `Inéditas`, `Caderno de erros`, `Revisão espaçada`).
- Enviar sessão no modo `WrongAnswers` ou `SpacedReview` envia `mode` no payload de `POST /study/sessions`; aviso claro aparece antes do envio quando o modo selecionado tem `0` questões disponíveis.
- Query params `?topicId=ortografia&mode=WrongAnswers&origin=all` pré-selecionam tema, modo e origem; acesso sem query params preserva `origin = 'AiGenerated'` e `mode = 'Random'`.
- Review Focus #5: query params inválidos (`?mode=Outro&origin=Invalido&topicId=inexistente`) caem com segurança em `mode = 'Random'`, `origin = 'AiGenerated'` e `selectedTopics = []`; resposta lenta anterior de `/study/summary` é descartada e não sobrescreve o filtro mais recente.
- Atualizar o mock padrão de `api.get` em `study.spec.ts` para responder `{ totalAvailable: 2, unanswered: 1, wrongAnswers: 1, dueForReview: 1 }` quando `url.startsWith('/study/summary')`, e verificar compatibilidade dos testes existentes.

- [ ] **Step 2: Rodar os testes de `study.spec.ts` para confirmar falha**

Run (em `frontend`): `npx vitest run src/app/features/study.spec.ts`
Expected: FAIL nos novos testes.

- [ ] **Step 3: Implementar o seletor de modos, resumo ao vivo e query params em `study.ts`, `study.html` e `study.css`**

- Em `study.ts`:
  - Adicionar `mode: StudySelectionMode = 'Random'`, `modeSummary = signal<StudyModeSummary | null>(null)`, `summaryLoading = signal(false)`, `private summaryRequest = 0`, `private pendingTopicId: string | null = null`.
  - Ler `this.route.queryParamMap` (com optional chaining seguro `this.route.queryParamMap?.pipe(takeUntilDestroyed())` para não quebrar mocks mínimos): validar `mode` ∈ `['Random','Unanswered','WrongAnswers','SpacedReview']`, `origin` ∈ `['all','PreviousExam','AiGenerated']`, guardar `topicId` pendente para aplicar assim que os temas do concurso carregarem (ignorando se não existir na lista carregada).
  - Implementar `refreshSummary()` montando query string de `/study/summary` (`contestId`, `origin` se `!== 'all'`, `topicIds` repetidos para cada selecionado), descartando respostas se `request !== this.summaryRequest` ou `contestId !== this.contests.id()`. Tratar erro de resumo sem apagar a lista de temas.
  - Chamar `refreshSummary()` após `refreshTopics()`, em `selectTopic()`, ao mudar `selectedTopics`, ao mudar `origin` e em `(questionsSaved)`.
  - Em `start()`, incluir `mode: this.mode` somente quando `this.mode !== 'Random'` OU sempre incluir `mode: this.mode` (manter consistente com o teste existente de `study.spec.ts`: enviar `mode: this.mode` sempre e atualizar a asserção em `study.spec.ts` para incluir `mode: 'Random'`, deixando o contrato explícito).
  - Helper `selectedModeCount()` retornando a contagem do modo escolhido no `modeSummary()` para o aviso preventivo de 0 questões.
- Em `study.html` e `study.css`:
  - Adicionar grupo acessível `role="radiogroup"` (`aria-label="Modo de estudo"`) com os 4 cartões/botões de modo (`Aleatório`, `Inéditas`, `Caderno de erros`, `Revisão espaçada`), exibindo título, subtítulo curto, contagem (`N`) e texto explicativo do modo ativo.
  - Mostrar aviso discreto (não bloqueia tentativa se o usuário quiser tentar, mas deixa claro) quando `selectedModeCount() === 0`.

- [ ] **Step 4: Rodar os testes de `study.spec.ts` e build**

Run (em `frontend`): `npx vitest run src/app/features/study.spec.ts`
Expected: PASS em todos os testes de `study.spec.ts`.

- [ ] **Step 5: Commit**

```powershell
git add frontend/src/app/core/models.ts frontend/src/app/features/study.ts frontend/src/app/features/study.html frontend/src/app/features/study.css frontend/src/app/features/study.spec.ts
git commit -m "feat(frontend): add directed study mode selector and live counts to study page"
```

---

### Task 5: Meu desempenho (`/historico`) e Painel inicial (`/`) (`Frontend`)

**Files:**
- Modify: `frontend/src/app/features/history.ts`
- Modify: `frontend/src/app/features/history.html`
- Create: `frontend/src/app/features/history.css`
- Create: `frontend/src/app/features/history.spec.ts`
- Modify: `frontend/src/app/features/dashboard.ts`
- Modify: `frontend/src/app/features/dashboard.html`
- Create: `frontend/src/app/features/dashboard.css`
- Create: `frontend/src/app/features/dashboard.spec.ts`

**Interfaces:**
- Consumes (das Tasks 3 e 4): `PerformanceReport`, `PerformancePeriod`, `Dashboard`, `WeakTopicSummary`, rota `/estudar` com query params `topicId`, `mode`, `origin`.
- Produces: telas `/historico` e `/` com cobertura de testes unitários em Vitest.

- [ ] **Step 1: Escrever testes falhando em `frontend/src/app/features/history.spec.ts` e `frontend/src/app/features/dashboard.spec.ts`**

Em `history.spec.ts`:
- Carrega `/reporting/performance?period=30d&tzOffsetMinutes=...` e `/history?page=1` com `contestId` selecionado.
- Trocar período (`7d`, `90d`, `all`) e origem (`PreviousExam`, `AiGenerated`, `all`) recarrega `/reporting/performance` com os parâmetros corretos e descarta respostas atrasadas.
- Renderiza resumo do período, comparativo por origem (*Concurso anterior* vs. *Gerada por IA*), lista de temas ordenada pelos pontos fracos com atalho **Praticar tema** (`/estudar` com `topicId`, `mode: 'Random'` e `origin` atual) e **Revisar erros** (apenas quando `wrongNotebookCount > 0`, com `mode: 'WrongAnswers'` e `origin` atual), além da evolução diária acessível e da tabela paginada de sessões.
- Estado vazio claro quando `topics` e `timeline` estão vazios no período, preservando o atalho para **Caderno de erros** / **Revisão espaçada** quando houver pendências atuais.

Em `dashboard.spec.ts`:
- Renderiza o cartão **Sua revisão de hoje** com contagens de `dueForReviewCount`, `wrongNotebookCount` e `unansweredCount`, e links apontando para `/estudar` com `mode=SpacedReview|WrongAnswers|Unanswered` e `origin=all`.
- Renderiza o cartão **Pontos fracos do concurso** com os `weakestTopics` e links apontando para `/estudar` com `topicId`, `mode=Random` e `origin=all`, além de link para `/historico`.
- Mantém renderização limpa quando `weakestTopics` está vazio ou campos novos vêm ausentes.

- [ ] **Step 2: Rodar os novos testes para confirmar falha**

Run (em `frontend`): `npx vitest run src/app/features/history.spec.ts src/app/features/dashboard.spec.ts`
Expected: FAIL.

- [ ] **Step 3: Implementar `history.ts/html/css` e `dashboard.ts/html/css`**

- Em `history.ts`:
  - Sinais: `period = signal<PerformancePeriod>('30d')`, `origin = signal<Origin | 'all'>('all')`, `performance = signal<PerformanceReport | null>(null)`, `performanceLoading = signal(false)`, `performanceError = signal('')`, contador `performanceRequest` para descartar respostas atrasadas.
  - Calcular `tzOffsetMinutes = -new Date().getTimezoneOffset()` (ex.: UTC-3 → `-180`).
  - Carregar `loadPerformance()` e `load(1)` em paralelo ao iniciar e ao trocar concurso; ao trocar período/origem, recarregar apenas `loadPerformance()`.
  - Helper `maxTimelineAnswered()` para escalar proporcionalmente as barras CSS da evolução diária sem biblioteca externa.
- Em `history.html` e `history.css`:
  - Barra de filtros (Período e Origem) com `aria-busy` durante recarregamento.
  - Grade de KPIs do período + bloco comparativo *Concurso anterior* vs. *Gerada por IA* + atalhos acionáveis para **Revisão espaçada** e **Caderno de erros** (com `queryParams` levando `mode` e `origin: origin()`).
  - Seção **Desempenho por tema** listando pontos fracos primeiro com disciplina pai, barra de aproveitamento + percentual textual, acertos/respondidas, erros pendentes e botões **Praticar** e **Revisar erros**.
  - Seção **Evolução no período** com barras verticais/horizontais acessíveis em HTML/CSS (`aria-label` descritivo por dia, respeitando `prefers-reduced-motion`).
  - Preservar intacta a seção **Histórico de sessões** abaixo.
- Em `dashboard.ts`, `dashboard.html` e `dashboard.css`:
  - Adicionar seção **Sua revisão de hoje** com 3 atalhos rápidos (`Revisão espaçada`, `Caderno de erros`, `Inéditas`) usando `[routerLink]="['/estudar']"` e `[queryParams]="{ mode: ..., origin: 'all' }"`.
  - Adicionar seção **Pontos fracos do concurso** exibindo `d.weakestTopics` (quando não vazio) com barra/taxa de acerto e link `[routerLink]="['/estudar']"` `[queryParams]="{ topicId: t.topicId, mode: 'Random', origin: 'all' }"` + link para `/historico`.

- [ ] **Step 4: Rodar toda a suíte de testes do frontend e build de produção**

Run (em `frontend`): `npm test`
Expected: PASS em todos os testes Angular (97 anteriores + novos de `study`, `history` e `dashboard`).
Run (em `frontend`): `npm run build`
Expected: Build concluído sem erros de compilação ou template.

- [ ] **Step 5: Commit**

```powershell
git add frontend/src/app/features/history.ts frontend/src/app/features/history.html frontend/src/app/features/history.css frontend/src/app/features/history.spec.ts frontend/src/app/features/dashboard.ts frontend/src/app/features/dashboard.html frontend/src/app/features/dashboard.css frontend/src/app/features/dashboard.spec.ts
git commit -m "feat(frontend): add performance analytics by topic and period and actionable dashboard cards"
```

---

### Task 6: Verificação final integrada e atualização das especificações

**Files:**
- Modify: `docs/ESPECIFICACOES.md`
- Modify: `docs/ARQUITETURA.md`

**Interfaces:**
- Consumes: todas as alterações das Tasks 1–5.
- Produces: documentação oficial atualizada com o comportamento confirmado, contratos/rotas e resultados reais das verificações executadas.

- [ ] **Step 1: Executar todas as verificações automatizadas do backend e frontend**

Run:
```powershell
dotnet build backend/EstudaConcursos.Api.csproj
dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj
dotnet ef migrations has-pending-model-changes --project backend/EstudaConcursos.Api.csproj
```
Run (em `frontend`):
```powershell
npm run build
npm test
```
Expected: todos os builds, testes e checagem de migrations verdes (registrar contagens exatas observadas).

- [ ] **Step 2: Atualizar `docs/ESPECIFICACOES.md` e `docs/ARQUITETURA.md`**

- Acrescentar a nova seção cronológica em `docs/ESPECIFICACOES.md` registrando o Bloco 1 (Estudo direcionado: Inéditas, Caderno de erros e Revisão espaçada; Desempenho por tema, origem e período; cartões acionáveis no Painel inicial; sem migration; contagens reais de testes passados e eventuais limites não executados, como inspeção manual autenticada em navegador).
- Atualizar `docs/ARQUITETURA.md` com as novas rotas (`GET /api/study/summary`, `GET /api/reporting/performance`), o serviço de domínio `SpacedRepetitionRules`, o fluxo de `StudyService`/`ReportingService` e a ausência de nova migration.

- [ ] **Step 3: Verificar status limpo e commit final**

Run: `git status`
```powershell
git add docs/ESPECIFICACOES.md docs/ARQUITETURA.md
git commit -m "docs: record directed study and topic/period performance specifications"
```
