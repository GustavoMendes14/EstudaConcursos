# Bloco 1 — Estudo direcionado e desempenho por tema e período

Data: 26/12/2026
Status: Em revisão de design (aguardando aprovação antes da implementação)

## 1. Intenção e porquê

Hoje o **EstudaConcursos** já possui um ciclo completo para cadastrar editais, gerar ou importar questões, fazer simulados e acompanhar datas na agenda. Porém, na prática diária de estudo, duas lacunas limitam o aproveitamento do acervo que o aluno já acumulou:

1. Na **Hora de estudar**, a seleção de questões usa sorteio aleatório puro (`EF.Functions.Random()`), repetindo questões já dominadas e sem oferecer formas diretas de estudar apenas inéditas, atacar erros pendentes ou fazer revisão espaçada.
2. Em **Meu desempenho** (`/historico`) e no **Painel inicial** (`/`), o aluno vê apenas totais globais e uma lista paginada de sessões — não consegue enxergar em quais temas está errando mais, como evoluiu nos últimos dias nem comparar questões de concursos anteriores com questões geradas por IA.

Este bloco fecha essas duas lacunas usando o histórico real de tentativas já persistido no PostgreSQL, sem exigir novas tabelas ou migrations.

## 2. Objetivos, não-objetivos e anti-objetivos

### Objetivos
- Permitir escolher o **modo de seleção** ao iniciar uma sessão de treino:
  - **Aleatório** (`Random`, padrão atual preservado);
  - **Inéditas** (`Unanswered`): questões disponíveis nunca respondidas em treino;
  - **Caderno de erros** (`WrongAnswers`): questões cuja última tentativa em treino foi incorreta;
  - **Revisão espaçada** (`SpacedReview`): questões já respondidas cuja próxima revisão já venceu, priorizando erros pendentes e itens mais atrasados.
- Exibir contagens prévias por modo na tela **Hora de estudar**, respeitando concurso, temas e origem selecionados.
- Entregar relatório de **desempenho por tema e período** em **Meu desempenho** (`/historico`), com filtro de período (`7d`, `30d`, `90d`, `all`) e origem (`Todas`, `Concurso anterior`, `Gerada por IA`), ranking de pontos fracos por tema, evolução diária no período e comparativo por origem.
- Adicionar ao **Painel inicial** (`/`) cartões acionáveis de **revisão de hoje** (caderno de erros, revisão espaçada, inéditas) e **pontos fracos** (até 5 temas com menor aproveitamento), com atalhos que já abrem **Hora de estudar** pré-configurada.
- Atualizar `docs/ESPECIFICACOES.md` e `docs/ARQUITETURA.md` quando a implementação for concluída.

### Não-objetivos
- Não criar tabela separada de estado de revisão (SM-2/FSRS) nem botões manuais de autoavaliação ("Fácil / Difícil / Bom") após cada questão.
- Não incluir simulados (`SimulationPlan != null`) nos cálculos de treino, caderno de erros ou relatórios de treino — a separação definida na seção 15 de `docs/ESPECIFICACOES.md` permanece intacta.
- Não alterar a mecânica de correção imediata em 1 clique, snapshots imutáveis, geração por IA ou telas de Banco de Questões (Bloco 2) e Upload de PDF de prova (Bloco 3).
- Não adicionar bibliotecas externas de gráficos no frontend (a visualização de evolução usa HTML/CSS acessível e leve).

### Anti-objetivos (o que seria falha mesmo funcionando tecnicamente)
- Quebrar rotas existentes, contratos usados pelo Angular ou testes de arquitetura/rotas.
- Preencher silenciosamente uma sessão de **Inéditas**, **Caderno de erros** ou **Revisão espaçada** com questões fora do filtro (ex.: misturar questões já dominadas quando o usuário pediu só erros).
- Vazar gabarito ou explicações antes da resposta salva, ou expor dados de outro usuário/concurso.
- Exigir migration no PostgreSQL quando os dados necessários já existem em `StudyItems` e `StudySessions`.

## 3. Restrições do projeto

- **Backend**: projeto único `EstudaConcursos.Api.csproj`, arquitetura limpa em `Controllers`, `Application`, `Domain`, `Infrastructure`.
  - `Domain` não depende de `Application`, `Infrastructure`, EF Core ou ASP.NET Core.
  - `Application` depende apenas de `Domain` e `Application/Abstractions` (sem `DbSet` ou `IQueryable` nas interfaces).
  - `Controllers` delegam aos casos de uso, herdam `AuthenticatedController` e mantêm CSRF/autorização.
- **Rotas**: preservar todas as rotas existentes e registrar as novas em `ControllerRoutesTests.cs`.
- **Banco de dados**: nenhuma migration necessária; consultas devem funcionar tanto no PostgreSQL real quanto no SQLite em memória usado nos testes automatizados.
- **Isolamento**: toda consulta e seleção filtra estritamente por `UserId` e `ContestId` (incluindo `ContestId == null` para o acervo legado).
- **Questões indisponíveis**: questões com `Available == false` (ex.: reportadas) nunca são selecionadas para novas sessões, mesmo que possuam tentativas anteriores; continuam contando normalmente no histórico passado de desempenho já respondido.
- **Acessibilidade e UI**: seguir o padrão visual existente (`ui-refresh.css`), `aria-busy` em ações assíncronas, proteção contra respostas atrasadas ao trocar filtros/concurso e respeito a `prefers-reduced-motion`.

## 4. Abordagens consideradas

### Abordagem A — Baseada no histórico de tentativas já salvo (`StudyItems`), sem novas tabelas *(Escolhida)*
- Deriva inéditas, caderno de erros e vencimento de revisão espaçada diretamente das tentativas respondidas em `StudyItems` (sessões de treino do proprietário/concurso), por meio de regras puras no domínio.
- **Trade-offs**: zero migration e funcionamento imediato/retroativo com o histórico atual; mantém o fluxo de resposta em 1 clique. Não oferece avaliação subjetiva manual por cartão ("Fácil/Difícil") e, em escalas muito altas (dezenas de milhares de respostas por usuário), exigiria materialização futura.

### Abordagem B — Tabela dedicada `QuestionReviewStates` estilo Anki/SM-2 + migration
- Cria tabela própria para `Streak`, `EaseFactor`, `IntervalDays` e `NextReviewAt`, atualizada atomicamente em `StudyService.Answer`, com migration e backfill.
- **Trade-offs**: escalabilidade indexada por data de revisão e suporte futuro a botões manuais de dificuldade, mas exige backup + migration no PostgreSQL, backfill de histórico e sincronização adicional em cada resposta.

### Abordagem descartada — Filtros apenas no frontend
- Não atende seleção server-side, quebra paginação/isolamento e não evita repetição de questões já dominadas em sessões novas.

**Decisão do usuário:** Abordagem A — entrega valor imediato sobre o histórico existente, preserva o fluxo rápido de 1 clique e evita alterações no schema SQL.

## 5. Desenho detalhado

### 5.1 Regras de domínio (revisão espaçada e seleção)

Novo enum em `backend/Domain/Enums/StudySelectionMode.cs`:
- `Random = 0` (padrão)
- `Unanswered = 1`
- `WrongAnswers = 2`
- `SpacedReview = 3`

Novo serviço puro em `backend/Domain/Services/SpacedRepetitionRules.cs`:
- Recebe as tentativas respondidas de uma questão (`IReadOnlyList<QuestionAttemptFact>`, onde `QuestionAttemptFact(bool IsCorrect, DateTimeOffset AnsweredAt, Guid ItemId)`) e um timestamp de referência `DateTimeOffset now`.
- Ordena as tentativas cronologicamente por `(AnsweredAt ASC, ItemId ASC)`.
- Calcula `QuestionReviewStatus`:
  - `AttemptCount`: total de respostas da questão.
  - `WrongCount`: total de respostas incorretas.
  - `LastAnsweredAt`: data da última resposta (`null` se nunca respondida).
  - `LastWasCorrect`: resultado da última resposta (`null` se nunca respondida).
  - `ConsecutiveCorrect`: contagem de acertos consecutivos a partir da última resposta (`0` se nunca respondida ou se a última foi erro).
  - `IntervalDays`:
    - `ConsecutiveCorrect == 0` → `0` dias (erro vence imediatamente);
    - `ConsecutiveCorrect == 1` → `1` dia;
    - `ConsecutiveCorrect == 2` → `3` dias;
    - `ConsecutiveCorrect == 3` → `7` dias;
    - `ConsecutiveCorrect == 4` → `15` dias;
    - `ConsecutiveCorrect >= 5` → `30` dias.
  - `NextReviewAt`: `null` se nunca respondida; caso contrário `LastAnsweredAt.Value.AddDays(IntervalDays)`.
  - `IsUnanswered`: `AttemptCount == 0`.
  - `InWrongNotebook`: `AttemptCount > 0 && LastWasCorrect == false`.
  - `IsDueForReview`: `AttemptCount > 0 && NextReviewAt <= now`.

Regras de filtragem e ordenação para seleção de até `count` questões disponíveis (já filtradas por `UserId`, `ContestId`, `Available == true`, `topicIds` e `origin`):
- **`Random`**: mantém exatamente o sorteio aleatório atual (`EF.Functions.Random()`).
- **`Unanswered`**: somente questões com `IsUnanswered == true`, em ordem aleatória (para não apresentar sempre na mesma ordem de criação).
- **`WrongAnswers`**: somente questões com `InWrongNotebook == true`, ordenadas por `LastAnsweredAt ASC, QuestionId ASC` (garante rotação pelos erros pendentes mais antigos primeiro sem prender o aluno nos mesmos itens).
- **`SpacedReview`**: somente questões com `IsDueForReview == true`, ordenadas por:
  1. `InWrongNotebook DESC` (erros pendentes vêm antes de revisões de acertos);
  2. `NextReviewAt ASC` (itens vencidos há mais tempo vêm primeiro);
  3. `ConsecutiveCorrect ASC` (menor domínio primeiro);
  4. `QuestionId ASC` (desempate determinístico).

Comportamento quando faltam questões:
- Se houver `1 .. count - 1` questões elegíveis, a sessão é iniciada com as questões encontradas (mesma regra atual).
- Se houver `0` questões elegíveis, retornar `409 Conflict` com mensagem específica para o modo:
  - `Random`: mantém `"Nenhuma questão disponível para esses filtros. Importe ou gere questões primeiro."`
  - `Unanswered`: `"Você já respondeu todas as questões disponíveis para esses filtros."`
  - `WrongAnswers`: `"Nenhum erro pendente encontrado para esses filtros."`
  - `SpacedReview`: `"Nenhuma questão vencida para revisão com esses filtros no momento."`

**Decisão sobre escopo das tentativas consideradas para o estado de cada questão:**
- Considerar todas as tentativas respondidas (`AnsweredAt != null`) de sessões de treino (`SimulationPlan == null`) do mesmo `UserId` e `ContestId`.
- Usar `StudyItem.QuestionId` para correlacionar tentativas com a `Question` atual do banco.

### 5.2 Contratos e endpoints do backend

Todos os endpoints existentes permanecem compatíveis:

1. **`POST /api/study/sessions`** (contrato estendido de forma retrocompatível)
   - `StartSessionInput(Guid[] TopicIds, QuestionOrigin? Origin, int Count = 10, Guid? ContestId = null, StudySelectionMode Mode = StudySelectionMode.Random)`
   - Se `Mode` vier omitido no JSON, assume `Random`. Valor inválido fora do enum retorna `400 Bad Request`.
   - `StudyService.Start` expande os `TopicIds` com `topics.Expand(...)`, valida `Count` (1..50) e delega a seleção ao repositório + `SpacedRepetitionRules`.

2. **`GET /api/study/summary`** *(nova rota em `StudyController`, autenticada)*
   - Query params:
     - `contestId?: Guid` (null = acervo legado)
     - `origin?: QuestionOrigin` (null = todas)
     - `topicIds?: Guid[]` (opcional; múltiplos `topicIds=...`; expandidos com descendentes via `TopicService.Expand`, mantendo exatamente o mesmo comportamento de `Start` — retorna `404 Not Found` para tema ou concurso inexistente/de outro usuário e preserva a proteção contra enumeração)
   - Resposta `StudyModeSummaryResponse`:
     - `TotalAvailable: int`
     - `Unanswered: int`
     - `WrongAnswers: int`
     - `DueForReview: int`
   - Não expõe enunciados nem gabaritos.

3. **`GET /api/dashboard`** (contrato estendido de forma aditiva)
   - Mantém todos os campos atuais de `DashboardResponse`: `Topics`, `Questions`, `Answered`, `Correct`, `Accuracy`, `RecentSessions`.
   - Acrescenta:
     - `UnansweredCount: int`
     - `WrongNotebookCount: int`
     - `DueForReviewCount: int`
     - `WeakestTopics: IReadOnlyList<WeakTopicSummary>` — até 5 temas do concurso/acervo selecionado com pelo menos 1 resposta em treino, ordenados por `Accuracy ASC, Wrong DESC, Answered DESC, TopicName ASC`.
     - `WeakTopicSummary(Guid TopicId, string TopicName, string? ParentTopicName, int Answered, int Correct, int Wrong, double Accuracy)`

4. **`GET /api/reporting/performance`** *(nova rota em `ReportingController`, autenticada)*
   - Query params:
     - `contestId?: Guid` (null = acervo legado)
     - `period?: string` — valores aceitos: `"7d"`, `"30d"` (padrão), `"90d"`, `"all"`. Valor inválido retorna `400 Bad Request`.
     - `origin?: QuestionOrigin` (null = todas as origens)
     - `tzOffsetMinutes?: int` (opcional, padrão `0`, faixa `-840..840`, seguindo o sinal de `Date.prototype.getTimezoneOffset()` invertido ou explícito? **Definido explicitamente**: deslocamento UTC em minutos onde Brasília UTC-3 = `-180`, i.e., `localTime = utcTime.AddMinutes(tzOffsetMinutes)`; fora de `-840..840` retorna `400 Bad Request`).
   - Cálculo de janela de período:
     - Baseado na data civil local do usuário (`localToday = DateOnly.FromDateTime(nowUtc.AddMinutes(tzOffsetMinutes).Date)`):
       - `"7d"`: últimos 7 dias civis incluindo hoje (`localToday.AddDays(-6)` até hoje);
       - `"30d"`: últimos 30 dias civis incluindo hoje (`localToday.AddDays(-29)` até hoje);
       - `"90d"`: últimos 90 dias civis incluindo hoje (`localToday.AddDays(-89)` até hoje);
       - `"all"`: todo o histórico.
   - Resposta `PerformanceReportResponse`:
     - `Period: string`
     - `Origin: QuestionOrigin?`
     - `ContestId: Guid?`
     - `Summary: PerformanceSummary`:
       - `Answered`, `Correct`, `Wrong`, `Accuracy` (filtrados por concurso, período e origem)
       - `ByOrigin: IReadOnlyList<OriginPerformanceSummary>` *(decisão técnica)*: sempre calculado para ambos `PreviousExam` e `AiGenerated` no concurso e período selecionados, **sem** zerar a outra origem quando o filtro `origin` estiver ativo, para que o comparativo por origem continue informativo enquanto o aluno filtra a lista de temas e a evolução temporal; cada item tem `Origin`, `Answered`, `Correct`, `Wrong`, `Accuracy`.
       - `WrongNotebookCount: int` (estado atual acionável no concurso/origem, independente do período)
       - `DueForReviewCount: int` (estado atual acionável no concurso/origem, independente do período)
     - `Topics: IReadOnlyList<TopicPerformanceItem>`:
       - Atribuição por tema usa os `TopicIds` preservados em `StudyItem.Snapshot` (respeitando o histórico imutável do snapshot). Para cada `TopicId` encontrado no período/filtros, resolve `TopicName` e `ParentTopicName` a partir dos temas do usuário naquele concurso; se um snapshot antigo referenciar um tema ausente, ignora silenciosamente sem erro.
       - Campos: `TopicId`, `TopicName`, `ParentTopicName`, `Answered`, `Correct`, `Wrong`, `Accuracy`, `WrongNotebookCount`, `DueForReviewCount`.
       - `WrongNotebookCount` e `DueForReviewCount` por tema *(decisão técnica)*: contabilizam apenas vínculos **diretos** das questões disponíveis àquele tema (mesmo critério de `Answered`/`Wrong` na linha e de `TopicResponse.QuestionCount`), evitando dupla contagem entre disciplina pai e subtemas. Ao clicar em **Revisar erros** para o tema, `/estudar` continua usando `TopicService.Expand` (comportamento padrão já existente).
       - Ordenação: `Accuracy ASC, Wrong DESC, Answered DESC, TopicName ASC` (pontos fracos primeiro).
     - `Timeline: IReadOnlyList<PerformanceTimelinePoint>`:
       - Agrupamento por data civil local (`yyyy-MM-dd`) das respostas no período selecionado, ordenado cronologicamente (`Date ASC`), incluindo apenas dias com ao menos 1 resposta (`Date`, `Answered`, `Correct`, `Wrong`, `Accuracy`).

### 5.3 Consultas e fronteiras de camadas

- **`Domain`**:
  - `StudySelectionMode` enum
  - `QuestionAttemptFact`, `QuestionReviewStatus`, `SpacedRepetitionRules`
- **`Application`**:
  - Novos contratos em `StudyContracts.cs` (ou novo `ReportingContracts.cs`)
  - Estender `IQuestionRepository` com método de consulta enxuto para seleção direcionada/resumo (ex.: `ListEligibleForStudyAsync` retornando questões/IDs elegíveis e `ListTrainingAttemptsAsync` ou um método consolidado no repositório que devolve os candidatos e tentativas sem expor `IQueryable`/`DbSet`)
  - Estender `IReportingQueries` com `GetPerformanceAsync` (e enriquecer `GetTotalsAsync` para fornecer os novos dados do dashboard)
  - Lógica de cálculo de revisão espaçada, filtragem/ordenação por modo e agregação de métricas fica em `Domain`/`Application` (testável em unidade sem banco), enquanto `Infrastructure` busca apenas as projeções mínimas necessárias no EF Core.
- **`Infrastructure`**:
  - `QuestionRepository`: busca questões disponíveis elegíveis e projeção leve de tentativas (`QuestionId`, `IsCorrect`, `AnsweredAt`, `ItemId`) sem carregar enunciado/alternativas de questões que não serão escolhidas (carrega `Alternatives` e `Topics` apenas dos `count` IDs selecionados!).
  - `ReportingQueries`: busca projeção enxuta de `StudyItems` respondidos (`QuestionId`, `IsCorrect`, `AnsweredAt`, `Snapshot` para `Origin` e `TopicIds`) em sessões de treino do usuário/concurso, com `AsNoTracking()`.
  - Compatibilidade total com PostgreSQL e SQLite em memória (sem funções específicas de um único provedor nas novas consultas).

### 5.4 Experiência no Frontend (Angular 21)

1. **Hora de estudar (`/estudar`)**
   - Novo seletor **Modo de estudo** acima ou integrado ao formulário de montagem da sessão, com 4 opções claras em grade responsiva:
     - **Aleatório** — todas as questões disponíveis (`N`)
     - **Inéditas** — ainda não respondidas (`N`)
     - **Caderno de erros** — última resposta incorreta (`N`)
     - **Revisão espaçada** — vencidas para revisão (`N`)
   - Texto auxiliar discreto explicando a regra do modo selecionado (ex.: *"Ao acertar uma questão do caderno de erros, ela sai automaticamente da fila."* / *"Intervalos automáticos de 1, 3, 7, 15 e 30 dias conforme sua sequência de acertos."*).
   - Consulta `GET /api/study/summary` sempre que mudar concurso, temas marcados, origem ou após geração salvar novas questões (`questionsSaved`). Usa contador de requisição para descartar respostas atrasadas.
   - Suporte a query params na rota `/estudar`: `?topicId=<id>&mode=<modo>&origin=<origem>` (e se `contestId` vier ou o concurso já estiver selecionado no serviço `Contests`, mantém o concurso atual). Em acessos normais sem query params, `/estudar` **mantém** o padrão confirmado `origin = 'AiGenerated'` (seção 6 de `docs/ESPECIFICACOES.md`). Já os atalhos vindos do Painel inicial (`/`) passam `origin=all` explicitamente, e os atalhos de **Meu desempenho** (`/historico`) passam a origem atualmente selecionada no filtro (`all`, `PreviousExam` ou `AiGenerated`), garantindo coerência exata entre o número mostrado no atalho e o que abre na tela de montagem — sem disparar a sessão automaticamente sem clique do usuário.
   - Se o modo escolhido tiver `0` questões disponíveis no resumo carregado, exibe aviso claro antes mesmo do envio (e mantém o tratamento de erro `409` caso o estado mude no servidor).

2. **Meu desempenho (`/historico`)**
   - Mantém o seletor `<app-contest-picker>` no topo.
   - Nova barra de filtros de desempenho:
     - **Período**: `7 dias` (`7d`), `30 dias` (`30d`, padrão), `90 dias` (`90d`), `Todo período` (`all`)
     - **Origem**: `Todas`, `Concurso anterior`, `Gerada por IA`
   - **Resumo do período**: cartões com respondidas, acertos, erros, taxa de acerto + comparativo por origem (Concurso anterior vs. Gerada por IA) + atalhos para **Caderno de erros** (`N`) e **Revisão espaçada** (`N`).
   - **Desempenho por tema (pontos fracos primeiro)**: lista/tabela responsiva com disciplina pai, nome do tema, barra de progresso visual + percentual em texto, acertos/respondidas, erros pendentes e botões diretos:
     - **Praticar tema** → `/estudar?topicId=...&mode=Random&origin=<filtroAtual>`
     - **Revisar erros** (exibido quando `wrongNotebookCount > 0`) → `/estudar?topicId=...&mode=WrongAnswers&origin=<filtroAtual>`
   - **Evolução no período**: seção visual limpa em CSS/HTML (barras proporcionais por dia + dados textuais acessíveis com `aria-label` e tabela/legenda clara) mostrando respostas e taxa de acerto por dia. Estado vazio amigável quando não há respostas no período selecionado.
   - **Histórico de sessões**: mantido na parte inferior da página, preservando paginação e links para revisar/continuar sessões.

3. **Painel inicial (`/`)**
   - Cartão acionável **"Sua revisão de hoje"** exibindo contagens de **Revisão espaçada** (vencidas), **Caderno de erros** e **Inéditas**, com botões diretos para `/estudar?mode=SpacedReview&origin=all`, `/estudar?mode=WrongAnswers&origin=all` e `/estudar?mode=Unanswered&origin=all`.
   - Cartão **"Pontos fracos do concurso"** (quando houver temas respondidos) listando até 5 temas com menor aproveitamento, barra/percentual e link direto para praticar o tema (`/estudar?topicId=...&mode=Random&origin=all`) ou ver o relatório completo em `/historico`.

### 5.5 Verificação planejada

- **Backend**:
  - Testes unitários de domínio para `SpacedRepetitionRules`: inédita, erro único, erro seguido de acerto (sai do caderno de erros), sequência de 1/2/3/4/5+ acertos, vencimento exato no limite do dia, ordenação de `WrongAnswers` e `SpacedReview`, tentativa fora de ordem cronológica.
  - Testes de integração HTTP (cookies + CSRF + isolamento entre usuários e concursos):
    - `POST /api/study/sessions` em cada modo (`Random`, `Unanswered`, `WrongAnswers`, `SpacedReview`), resposta `409` quando vazio, exclusão de questões `Available = false`, exclusão de simulados, preservação do contrato sem campo `mode`.
    - `GET /api/study/summary` com filtros de concurso, temas (incluindo expansão de tema pai) e origem.
    - `GET /api/reporting/performance` com filtros de período (`7d`, `30d`, `90d`, `all`), origem, `tzOffsetMinutes`, ranking de pontos fracos, isolamento entre usuários/concursos, exclusão de simulados, erro `400` para período/offset inválido.
    - `GET /api/dashboard` verificando novos campos aditivos + compatibilidade dos campos antigos.
  - `ArchitectureTests` e `ControllerRoutesTests` atualizados e verdes.
  - `dotnet ef migrations has-pending-model-changes` confirmando zero mudanças de modelo.
- **Frontend**:
  - Testes Angular para `StudyPage` (seleção de modo, exibição de contagens, pré-seleção por query params, envio do `mode`, erro quando vazio, proteção contra respostas atrasadas).
  - Testes Angular para `HistoryPage` (filtros de período/origem, exibição de pontos fracos, evolução, links diretos para `/estudar`, estados vazios e erros).
  - Testes Angular para `DashboardPage` (cartão de revisão de hoje e pontos fracos).
  - `npm run build` e `npm test` verdes.

## 6. O que fica a critério de quem implementar

- Organização exata das classes CSS em `frontend/src/ui-refresh.css` ou arquivos `.css` dedicados (`history.css`, `dashboard.css`), mantendo a paleta e acessibilidade atuais.
- Extração opcional de subcomponentes internos no Angular (ex.: componente para a barra de evolução ou tabela de temas) se ajudar a manter os templates curtos.
- Nomes internos de tipos privados/auxiliares nas consultas EF Core em `QuestionRepository` e `ReportingQueries`.
- Otimização de leitura em `ReportingQueries` (ex.: desserializar somente `TopicIds` e `Origin` do `Snapshot` JSON).
