# Bloco 2 — Gestão do Banco de Questões e fila de revisão

Data: 01/01/2027
Status: Em revisão de design (aguardando aprovação antes da implementação)

## 1. Intenção e porquê

Hoje a aba **Banco de questões** (`/questoes`) já permite importar questões manualmente, gerar questões por IA e buscar questões anteriores, mas a aba **Minhas questões** apenas lista os itens paginados por data de criação:

1. Quando o acervo cresce (centenas de questões por concurso), não existe busca por texto nem filtro por tema, origem, banca ou status — o aluno não consegue encontrar rapidamente uma questão específica.
2. Quando o usuário reporta um problema durante uma sessão (`POST /api/questions/{id}/reports`), o backend registra o relato em `QuestionReports` e marca `Question.Available = false`. A questão fica presa com o selo **Em revisão** sem nenhuma forma de consultar o motivo do relato, editar o enunciado/alternativas/gabarito/explicação, reativar a questão ou excluí-la definitivamente.

Este bloco resolve a busca, os filtros e o ciclo completo de revisão/edição/exclusão do Banco de Questões usando o schema já existente (`Question.Version`, `Question.Available` e `QuestionReports`), sem exigir novas tabelas ou migrations.

## 2. Objetivos, não-objetivos e anti-objetivos

### Objetivos
- Estender `GET /api/questions` com filtros opcionais retrocompatíveis: busca textual (`q`), tema (`topicId`, expandindo subtemas), origem (`origin`), banca (`board`) e status (`status`: `all`, `available`, `review`), preservando paginação de 20 itens e isolamento por usuário/concurso.
- Adicionar `GET /api/questions/summary` para fornecer totais do concurso selecionado (`Total`, `Available`, `InReview`, `PreviousExam`, `AiGenerated`) e a lista de bancas distintas cadastradas (`Boards`), alimentando o indicador **Em revisão (N)** e sugestões de filtro.
- Adicionar inspeção detalhada (`GET /api/questions/{id}`), edição versionada (`PUT /api/questions/{id}`), alternância rápida de disponibilidade (`POST /api/questions/{id}/availability`) e exclusão definitiva (`DELETE /api/questions/{id}`), exibindo o histórico de relatos (`QuestionReports`) ao abrir uma questão.
- Na interface **Banco de questões → Minhas questões**, oferecer barra de busca e filtros, atalho para a fila **Em revisão**, painel/modal de **Revisar / Editar** (com gabarito oculto na lista e visível apenas ao abrir para edição/revisão), ações de **Reativar / Desativar** e **Excluir** com confirmação explícita.
- Atualizar `docs/ESPECIFICACOES.md` e `docs/ARQUITETURA.md` ao concluir a implementação.

### Não-objetivos
- Não criar tabela nem colunas novas em `QuestionReports` (sem status/nota individual de resolução por relato; o status operacional permanece sendo `Question.Available` e os relatos formam o histórico cronológico da questão).
- Não permitir mover uma questão de um concurso para outro nem alterar sua origem (`PreviousExam` ↔ `AiGenerated`).
- Não alterar retroativamente snapshots, respostas ou notas de sessões/simulados já realizados ao editar ou excluir uma questão.
- Não incluir importação em lote por upload de PDF de prova + gabarito (escopo do Bloco 3).

### Anti-objetivos (o que seria falha mesmo funcionando tecnicamente)
- Expor o gabarito na listagem `GET /api/questions` ou nas rotas de estudo/simulados antes da resposta salva.
- Quebrar rotas existentes, contratos do Angular ou testes de arquitetura/rotas.
- Permitir que a edição gere duas questões com o mesmo `Fingerprint` no mesmo concurso, ou que uma questão `PreviousExam` seja alterada/reativada sem confirmação do gabarito oficial e URL HTTPS.
- Permitir acesso, edição ou exclusão de questões de outro usuário ou associação a temas de outro concurso.
- Exigir migration no PostgreSQL.

## 3. Restrições do projeto

- **Backend**: projeto único `EstudaConcursos.Api.csproj`, respeitando `ArchitectureTests`:
  - `Domain` sem dependência de `Application`, `Infrastructure`, EF Core ou ASP.NET Core.
  - `Application` sem dependência de `Infrastructure`, `Controllers`, EF Core ou `Microsoft.Extensions.*`; interfaces em `Application/Abstractions` sem `DbSet` ou `IQueryable`.
  - `Controllers` herdam `AuthenticatedController` (autenticação + CSRF em `POST`, `PUT` e `DELETE`) e novas rotas são registradas em `ControllerRoutesTests.cs`.
- **Banco de dados**: nenhuma migration (`dotnet ef migrations has-pending-model-changes` sem pendências); consultas compatíveis com PostgreSQL real e SQLite em memória nos testes.
  - Confirmado nas migrations existentes: apenas `Alternatives`, `QuestionTopics` e `QuestionReports` têm FK para `Questions` (todas com `Cascade`), enquanto `StudyItems` preserva o histórico via `Snapshot` JSON sem FK para `Questions` — logo `DELETE` em `Questions` não quebra o histórico de tentativas.
- **Compatibilidade**:
  - `GET /api/questions?page=1&contestId=...` sem os novos parâmetros continua retornando exatamente `PageResponse<QuestionSummary>` com o mesmo comportamento.
  - `TopicRepository.ListWithCountsAsync` já conta apenas `q.Available`, então desativar, reativar ou excluir reflete automaticamente nas contagens de temas.
- **Acessibilidade e UI**: seguir o padrão visual existente, `aria-busy` e bloqueio de reenvio nas ações assíncronas, `aria-pressed` nos botões de status, proteção contra respostas atrasadas ao alterar filtros/concurso e confirmação explícita antes de excluir.

## 4. Abordagens consideradas

### Abordagem A — Gestão completa sobre o schema atual, sem nova migration *(Escolhida)*
- Aproveita `Question.Version`, `Question.Available` e `QuestionReports` já existentes no banco; adiciona filtros server-side, resumo do banco, detalhe/edição versionada, alternância de disponibilidade e exclusão definitiva com confirmação.
- **Trade-offs**: zero migration no PostgreSQL e fluxo ágil para gestão do próprio acervo. Não possui marcação individual "resolvido" por relato em `QuestionReports` (todo relato permanece visível como histórico da questão).

### Abordagem B — Fila de revisão com ciclo de vida por relato (`ResolvedAt`, `ResolutionNote`) + migration
- Acrescenta colunas de auditoria em `QuestionReports` e desativação lógica sem exclusão definitiva.
- **Trade-offs**: útil para moderação multiusuário com trilha formal por relato, mas exige backup + migration e adiciona burocracia sem ganho proporcional para estudo individual.

### Abordagem descartada — Filtros apenas no frontend
- A lista já é paginada de 20 em 20 no servidor; filtrar apenas a página atual não encontra questões das outras páginas.

**Decisão do usuário:** Abordagem A.

## 5. Desenho detalhado

### 5.1 Busca, filtros e resumo (`GET /api/questions` e `GET /api/questions/summary`)

1. **`GET /api/questions`** (estendido de forma retrocompatível)
   - Query params existentes: `page?: int`, `contestId?: Guid` (null = acervo legado).
   - Novos query params opcionais:
     - `q?: string` — busca textual (trim, máximo 200 caracteres; acima disso retorna `400`).
     - `topicId?: Guid` — filtra questões vinculadas ao tema ou aos seus subtemas, expandido via `TopicService.Expand(userId, [topicId], ct, contestId)`. Tema/concurso inexistente ou de outro usuário retorna `404` (mesma convenção de `StudyService`).
     - `origin?: QuestionOrigin` — `PreviousExam` ou `AiGenerated`; valor inválido retorna `400`.
     - `board?: string` — filtro por banca (trim, máximo 150 caracteres; acima disso retorna `400`).
     - `status?: string` — `"all"` (padrão quando omitido/vazio), `"available"` (`Available == true`), `"review"` (`Available == false`); valor inválido retorna `400`.
   - **Semântica da busca (`q` e `board`) e portabilidade PostgreSQL + SQLite**:
     - Filtros estruturais (`UserId`, `ContestId`, `Origin`, `Available`, `TopicIds`) são sempre aplicados em SQL.
     - Quando `q` ou `board` está preenchido, o repositório projeta apenas os campos leves de filtro (`Id`, `Origin`, `Statement`, `Board`, `Exam`, `SourceReference`, `CreatedAt`) já filtrados estruturalmente, aplica comparação case-insensitive e sem acentos via `StudyRules.Normalize(...)` (cobrindo `q` em `Statement`, `Exam`, `Board` e — somente quando `Origin == PreviousExam` — em `SourceReference`, para não dar falso positivo com o marcador interno `prompt:...` de questões `AiGenerated`; e `board` como substring normalizada em `Board`), ordena por `CreatedAt DESC, Id DESC`, pagina os IDs e carrega os 20 `QuestionSummary` da página.
     - Quando `q` e `board` estão vazios, mantém a paginação SQL direta existente.
   - **Contrato `QuestionSummary`** (aditivo, retrocompatível):
     - Mantém todos os campos atuais (`Id`, `Statement`, `Origin`, `Board`, `Exam`, `Year`, `SourceUrl`, `Available`, `TopicIds`, `ContestId`) e acrescenta no final com valores padrão: `int Version = 1, int ReportCount = 0`.
     - Nunca inclui `CorrectAlternativeId`, `Alternatives` ou `Rationale` na listagem.

2. **`GET /api/questions/summary`** *(nova rota em `QuestionsController`, autenticada)*
   - Query param: `contestId?: Guid` (null = acervo legado). Se `contestId` for informado e não pertencer ao usuário, retorna `404` (via `TopicService.RequireContest` ou `INoticeRepository.FindAsync`, mantendo isolamento).
   - Resposta `QuestionBankSummaryResponse`:
     - `Total: int`
     - `Available: int`
     - `InReview: int` (`Available == false`)
     - `PreviousExam: int`
     - `AiGenerated: int`
     - `Boards: IReadOnlyList<string>` (bancas distintas não-vazias do concurso, aparadas e ordenadas alfabeticamente, case-insensitive).

### 5.2 Detalhe, edição versionada, disponibilidade e exclusão

1. **`GET /api/questions/{id:guid}`** *(nova rota autenticada)*
   - Retorna `404` se a questão não existir ou não pertencer ao `UserId`.
   - Resposta `QuestionDetailResponse`:
     - `Id`, `ContestId`, `Version`, `Available`, `Origin`, `Statement`,
     - `Alternatives: IReadOnlyList<OptionSnapshot>` (ordenadas por `Position`),
     - `CorrectIndex: int` (posição `0..N-1` da alternativa correspondente a `CorrectAlternativeId`),
     - `CorrectAlternativeId: Guid`,
     - `TopicIds: Guid[]`,
     - `Board`, `Exam`, `Role`, `Year`, `SourceUrl`, `AnswerSourceUrl`, `SourceReference`, `Model`, `Rationale`, `CreatedAt`,
     - `Reports: IReadOnlyList<QuestionReportResponse>` (`Id`, `Reason`, `CreatedAt`), ordenados por `CreatedAt DESC, Id DESC`.

2. **`PUT /api/questions/{id:guid}`** *(nova rota autenticada + CSRF)*
   - Input `UpdateQuestionInput`:
     - `Statement: string` (10..20.000 chars)
     - `Alternatives: string[]` (2..6 opções, 1..5.000 chars cada, distintas após `StudyRules.Normalize`)
     - `CorrectIndex: int` (`0..Alternatives.Length - 1`)
     - `TopicIds: Guid[]` (ao menos 1 tema válido do mesmo usuário e do mesmo `question.ContestId`; temas de outro concurso retornam `400`, temas inexistentes/de outro usuário retornam `400`, mantendo consistência com `QuestionService.Save`)
     - `Board: string`, `Exam: string`, `Role: string`, `Year: int?` (se informado, `1900..DateTime.UtcNow.Year`)
     - `SourceUrl: string?`, `SourceReference: string?`
     - `Rationale: string?` (opcional na edição manual para não travar correção de questões legadas; trim; se não vazia, máximo **20.000** chars — alinhado ao limite da geração por IA; se vazia/espaços, salva `null`)
     - `Available: bool`
     - `OfficialAnswerConfirmed: bool = false`
   - **Regras específicas por origem**:
     - `Origin`, `ContestId`, `Model` e `AnswerSourceUrl` são imutáveis.
     - Para `QuestionOrigin.PreviousExam`:
       - `Board`, `Exam`, `SourceReference` (max 300) e `SourceUrl` (HTTPS via `Guard.HttpUrl`) são obrigatórios.
       - Se conteúdo (`Statement`, `Alternatives` ou `CorrectIndex`) mudou **ou** `Available` está passando de `false` para `true`, exige `OfficialAnswerConfirmed == true` (caso contrário `400`: `"Confirme o enunciado e o gabarito na fonte oficial antes de salvar alterações ou reativar uma questão de concurso anterior."`).
     - Para `QuestionOrigin.AiGenerated`:
       - `Board`, `Exam` e `Role` são opcionais (respeitando limites 150/300/300); `OfficialAnswerConfirmed` não é exigido.
       - **`SourceReference` (versão do prompt) e `SourceUrl` são imutáveis e preservados automaticamente no backend** (preservando a rastreabilidade `PromptVersion` usada em `QuestionSnapshot` e impedindo que uma questão de IA receba link de `"fonte original"`). Valores enviados nesses campos para `AiGenerated` são ignorados em favor dos valores já persistidos.
   - **Deduplicação (`Fingerprint`)**:
     - Recalcula `Fingerprint` usando exatamente a mesma fórmula de `QuestionService.Save` (`SHA256(Normalize(statement) | Normalize(option0) | ...)`).
     - Se existir outra questão (`other.Id != question.Id`) no mesmo `UserId` e `ContestId` com esse `Fingerprint`, retorna `409 Conflict` (`"Já existe outra questão idêntica neste concurso."`).
   - **Versionamento e preservação de histórico**:
     - Considera que o conteúdo estudável mudou se: `Statement` mudou, a lista de `Alternatives` (quantidade ou texto em qualquer posição) mudou, `CorrectIndex` mudou ou `Rationale` mudou.
     - Quando o conteúdo estudável muda, incrementa `question.Version++`.
     - Atualiza as linhas de `Alternative` de forma limpa (reaproveita/atualiza por posição, adiciona extras ou remove excedentes) e aponta `question.CorrectAlternativeId` para a alternativa na posição `CorrectIndex`.
     - Sincroniza `question.Topics` adicionando vínculos novos e removendo vínculos desmarcados.
     - Nunca modifica `StudyItems` ou `StudySessions` existentes: tentativas passadas permanecem com o snapshot da versão respondida.
   - Retorna `200 OK` com `QuestionDetailResponse` atualizado.

3. **`POST /api/questions/{id:guid}/availability`** *(nova rota autenticada + CSRF)*
   - Input: `SetQuestionAvailabilityInput(bool Available, bool OfficialAnswerConfirmed = false)`.
   - Retorna `404` se a questão não existir ou não pertencer ao usuário.
   - Se `question.Origin == QuestionOrigin.PreviousExam` e `!question.Available && input.Available` e `!input.OfficialAnswerConfirmed`, retorna `400` (`"Confirme o gabarito na fonte oficial antes de reativar uma questão de concurso anterior."`).
   - Atualiza `question.Available = input.Available` (não incrementa `Version` pois não alterou conteúdo), persiste e retorna `200 OK` com `QuestionSummary` atualizado.
   - Idempotente quando `question.Available` já é igual a `input.Available`.

4. **`DELETE /api/questions/{id:guid}`** *(nova rota autenticada + CSRF)*
   - Retorna `404` se a questão não existir ou não pertencer ao usuário.
   - Remove a questão (o banco remove em cascata `Alternatives`, `QuestionTopics` e `QuestionReports`), preservando integralmente todos os `StudyItems` e snapshots de sessões/histórico já realizados.
   - Retorna `204 NoContent`.

### 5.3 Camadas e contratos internos do backend

- **`Application/Contracts/QuestionContracts.cs`**:
  - `QuestionListFilter(int Page = 1, Guid? ContestId = null, string? Query = null, Guid? TopicId = null, QuestionOrigin? Origin = null, string? Board = null, string? Status = null)`
  - `QuestionBankSummaryResponse(int Total, int Available, int InReview, int PreviousExam, int AiGenerated, IReadOnlyList<string> Boards)`
  - `QuestionReportResponse(Guid Id, string Reason, DateTimeOffset CreatedAt)`
  - `QuestionDetailResponse(...)`
  - `UpdateQuestionInput(...)`
  - `SetQuestionAvailabilityInput(bool Available, bool OfficialAnswerConfirmed = false)`
  - Estender `QuestionSummary` com `int Version = 1, int ReportCount = 0` no final.
- **`Application/Abstractions/IQuestionRepository.cs`**:
  - Estender ou adicionar sobrecarga para listagem filtrada: `ListAsync(string userId, int page, CancellationToken ct, Guid? contestId = null, IReadOnlyCollection<Guid>? topicIds = null, QuestionOrigin? origin = null, bool? available = null, string? query = null, string? board = null)` (preservando defaults para chamadas existentes!).
  - `GetSummaryAsync(string userId, CancellationToken ct, Guid? contestId = null)`
  - `FindDetailedAsync(string userId, Guid id, CancellationToken ct)` (carrega `Question` tracked com `Alternatives` e `Topics`)
  - `ListReportsAsync(string userId, Guid questionId, CancellationToken ct)`
  - `Remove(Question question)`
- **`Application/Questions/QuestionService.cs`**:
  - Construtor retrocompatível: `QuestionService(IQuestionRepository repository, ITopicRepository topics, IUnitOfWork unitOfWork, TopicService? topicService = null, INoticeRepository? notices = null)` (DI injeta todos; testes unitários antigos de 3 argumentos continuam compilando!).
  - Métodos: `List(...)`, `Summary(...)`, `Get(...)`, `Update(...)`, `SetAvailability(...)`, `Delete(...)`.
- **`Controllers/QuestionsController.cs`**:
  - Preserva `GET /api/questions`, `POST /api/questions/import`, `POST /api/questions/generate`, `POST /api/questions/research`, `POST /api/questions/{id:guid}/reports`.
  - Adiciona `GET /api/questions/summary`, `GET /api/questions/{id:guid}`, `PUT /api/questions/{id:guid}`, `POST /api/questions/{id:guid}/availability`, `DELETE /api/questions/{id:guid}`.

### 5.4 Experiência no Frontend (Angular 21)

- **`frontend/src/app/core/api.ts`**:
  - Adicionar método `delete<T = void>(url: string): Promise<T>` usando `this.send(this.http.delete<T>('/api' + url))`.
- **`frontend/src/app/core/models.ts`**:
  - Adicionar `version?: number; reportCount?: number;` em `Question`.
  - Adicionar `QuestionStatusFilter = 'all' | 'available' | 'review'`, `QuestionBankSummary`, `QuestionReportItem`, `QuestionDetail`, `UpdateQuestionPayload`.
- **`frontend/src/app/features/questions.ts`, `questions.html`, `questions.css`**:
  - Na aba **Minhas questões** (`tab() === 'list'`):
    - **Faixa de status / fila de revisão**: botões de filtro com `aria-pressed`:
      - `Todas (total)`
      - `Disponíveis (available)`
      - `Em revisão (inReview)` — destacado quando `inReview > 0` para o aluno ver imediatamente se há questões reportadas aguardando ajuste.
    - **Barra de filtros**:
      - Busca por texto (`input[type="search"]`, placeholder *"Buscar no enunciado, concurso, banca ou referência"*) + botão **Filtrar** (ou submit do form) e **Limpar filtros** quando algum filtro estiver ativo.
      - Seletor de **Tema** (todos os temas do concurso atual).
      - Seletor de **Origem** (`Todas`, `Concurso anterior`, `Gerada por IA`).
      - Campo **Banca** com `<datalist>` populado pelas `boards` retornadas em `/questions/summary`.
    - **Cartão da questão na lista**:
      - Mostra badge de origem, banca/ano, `v{{q.version}}` quando `version > 1`, selo `Em revisão` quando `!q.available` e contador `{{q.reportCount}} relato(s)` quando `reportCount > 0`.
      - **Não exibe gabarito** na lista (evita spoilers).
      - Ações no cartão:
        - **Revisar / Editar** (abre painel de edição/revisão carregando `GET /api/questions/{id}`).
        - **Reativar** (para questões `AiGenerated` em revisão) ou **Desativar** (para questões disponíveis) via `POST /api/questions/{id}/availability` — para reativar `PreviousExam` direto, abre o painel **Revisar / Editar** para o usuário conferir e marcar a confirmação do gabarito oficial.
    - **Painel de Revisar / Editar** (exibido claramente acima da lista ou em painel dedicado na aba `list`, com foco acessível e botão Fechar):
      - Se houver relatos em `reports`, exibe seção **"Relatos registrados"** (motivo + data/hora) logo no topo para orientar a correção.
      - Formulário completo com: Enunciado, Alternativas (2–6, adicionar/remover), Gabarito (`A`–`F`), Temas (múltipla seleção dos temas do concurso), Banca, Concurso, Cargo, Ano, Explicação pronta (`Rationale`, até 20.000 caracteres), checkbox **"Questão disponível para estudo"** e:
        - para `origin === 'PreviousExam'`: campos editáveis de **Link da fonte oficial** (`SourceUrl`), **Referência da questão** (`SourceReference`) e checkbox de confirmação do gabarito oficial quando necessário;
        - para `origin === 'AiGenerated'`: exibição somente-leitura dos metadados de rastreabilidade (`Model` e versão do prompt em `SourceReference`, quando presentes), sem exibir campos editáveis de fonte oficial.
      - Botões: **Salvar alterações** (ou **Salvar e reativar** quando `!available` e checkbox de disponibilidade marcado), **Cancelar**, e **Excluir questão** com etapa explícita de confirmação em dois passos (exibe alerta informando que o histórico de tentativas já respondidas será preservado, com botões **Confirmar exclusão** e **Cancelar** — nunca usa `window.confirm`).
    - **Proteção de estado**:
      - Contadores de requisição (`listRequest`, `summaryRequest`, `detailRequest`) para descartar respostas atrasadas ao trocar concurso ou filtros.
      - Trocar concurso limpa filtros (`filterQuery`, `filterTopicId`, `filterOrigin`, `filterBoard`, `filterStatus`), fecha o editor aberto, recarrega temas, resumo e lista.
      - Após salvar, alternar disponibilidade ou excluir, atualiza lista + resumo + temas (para refletir contagens).

### 5.5 Verificação planejada

- **Backend**:
  - Testes em `QuestionManagementTests.cs` cobrindo:
    - Busca textual sem distinção de caixa/acentos (`"licitacao"` encontra `"Licitação"`), filtros por tema (incluindo expansão pai → filhos), origem, banca e status (`all`, `available`, `review`), validação `400` para status/origem/query longa e `404` para `topicId`/`contestId` alheio.
    - `GET /api/questions/summary`: contagens exatas (`Total`, `Available`, `InReview`, `PreviousExam`, `AiGenerated`, `Boards`) e isolamento por concurso/usuário.
    - `GET /api/questions/{id}`: retorna alternativas, gabarito, justificativa e relatos ordenados do mais recente ao mais antigo; `404` para terceiros; `GET /api/questions` nunca expõe `CorrectAlternativeId` ou `Rationale`.
    - `PUT /api/questions/{id}`: edição de conteúdo incrementa `Version` sem alterar snapshots de sessões passadas; edição só de disponibilidade/metadados não incrementa `Version`; `Fingerprint` duplicado retorna `409`; `PreviousExam` exige confirmação do gabarito oficial ao alterar conteúdo ou reativar; `Origin` e `ContestId` permanecem imutáveis; temas de outro concurso retornam `400`.
    - `POST /api/questions/{id}/availability`: desativar/reativar `AiGenerated`, exigir confirmação oficial para reativar `PreviousExam`, idempotência, isolamento `404`.
    - `DELETE /api/questions/{id}`: remove questão/alternativas/relatos, retorna `204`, e **preserva intactos** os `StudyItems`/snapshots e o relatório `/api/reporting/performance` de respostas anteriores; `404` para terceiros.
    - Fluxo HTTP autenticado + CSRF (`POST`, `PUT`, `DELETE`), `ControllerRoutesTests`, `ArchitectureTests` e `dotnet ef migrations has-pending-model-changes`.
- **Frontend**:
  - Testes em `questions.spec.ts` cobrindo: carregamento de `/questions/summary`, filtros por status (`Em revisão`), texto, tema, origem e banca, abertura do painel **Revisar / Editar** exibindo relatos, salvamento via `PUT`, confirmação de gabarito oficial para `PreviousExam`, alternância rápida de disponibilidade, exclusão em 2 passos via `DELETE`, limpeza ao trocar de concurso e descarte de respostas atrasadas.
  - `npm test` e `npm run build` verdes.

## 6. O que fica a critério de quem implementar

- Organização de estilos em `frontend/src/app/features/questions.css` reutilizando os tokens CSS do projeto (`--paper`, `--green`, `--line`, `--muted`).
- Extração opcional de um componente filho para o editor/revisor de questão se `questions.ts`/`questions.html` ficar extenso demais.
- Detalhe interno da atualização in-place das entidades `Alternative` e `QuestionTopic` em `QuestionService`/`QuestionRepository`.
