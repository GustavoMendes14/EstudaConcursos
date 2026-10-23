# Arquitetura do backend

O backend usa **um único projeto** (`EstudaConcursos.Api.csproj`), com camadas organizadas por pastas. O projeto de testes existente continua separado. A divisão do backend não depende da criação de outros projetos ou assemblies.

```text
backend/
├── Controllers/                 # Rotas, autorização, model binding e respostas HTTP
│   └── Requests/                # Modelos de transporte específicos, como multipart
├── Application/
│   ├── Abstractions/            # Portas para persistência, contas, IA, arquivos e PDF
│   ├── Contracts/               # Entradas e respostas tipadas dos casos de uso
│   ├── Common/                  # Validações e erros da aplicação
│   ├── Accounts/
│   ├── Topics/
│   ├── Questions/
│   ├── Studies/
│   ├── Notices/
│   ├── Jobs/
│   ├── Reporting/
│   └── AI/                      # Orquestração de análise, geração e explicação
├── Domain/
│   ├── Entities/                # Dados e entidades de negócio
│   ├── Enums/
│   ├── Snapshots/               # Versão da questão preservada na tentativa
│   └── Services/                # Regras de correção e normalização
├── Infrastructure/
│   ├── Persistence/
│   │   ├── Repositories/        # Implementações com EF Core
│   │   └── Queries/             # Projeções para consultas de desempenho
│   ├── Migrations/              # Histórico existente mantido
│   ├── Identity/                # Usuário Identity e autenticação por cookies
│   ├── AI/                      # Adaptador HTTP e opções do provedor
│   ├── Documents/               # Extração de texto com PdfPig
│   ├── Files/                   # Armazenamento local dos PDFs
│   ├── BackgroundJobs/          # Execução das tarefas persistidas
│   └── DependencyInjection.cs
├── Middleware/                  # CSRF, cabeçalhos e respostas de erro
├── Configuration/               # Composição da API e registro dos casos de uso
├── Program.cs                   # Inicialização e pipeline
└── appsettings*.json
```

## Direção das dependências

- `Domain` não depende da aplicação, de HTTP, do EF Core, de Identity ou de provedores externos.
- `Application` depende do domínio e das próprias abstrações. Não conhece `StudyDbContext`, `IFormFile`, `IWebHostEnvironment`, PdfPig, Identity ou a implementação do cliente de IA.
- `Infrastructure` implementa as abstrações da aplicação e concentra persistência e integrações.
- `Controllers` recebem chamadas HTTP e delegam aos casos de uso. Não consultam o banco nem usam diretamente os adaptadores.
- `Configuration` e `Program.cs` conectam as implementações às interfaces. O middleware traduz falhas para respostas HTTP padronizadas.

Como as camadas compartilham um assembly, essas fronteiras são verificadas pelos testes de arquitetura e pelas convenções de código, e não por referências entre projetos.

## Fluxo de uma resposta

`StudyController → StudyService → IStudyRepository / IQuestionRepository → implementações EF Core`

A regra de correção continua no domínio. O registro da resposta usa atualização atômica na infraestrutura. O caso de uso devolve uma resposta tipada que só revela o gabarito após o salvamento, preservando idempotência e snapshots.

## Persistência e unidade de trabalho

Explicações preparadas (21/10/2026): `QuestionSnapshot.From` copia `Rationale`, modelo e referência do prompt. `StudyItemResponse.PreparedExplanation` só recebe a justificativa do snapshot após a resposta salva; `Explanation` continua reservado à explicação extra sob demanda. `SimulationService.Get` oculta os dois campos até a finalização. A rota de explicação mantém o cache padrão e aceita `?regenerate=true` para uma nova solicitação explícita, usando a explicação preparada e a extra anterior como contexto; falhas não substituem os textos persistidos. A geração valida a justificativa antes da publicação e guarda a versão do prompt no checkpoint. Não há migration; snapshots antigos não são reescritos.

As interfaces dos repositórios não expõem `DbSet` ou `IQueryable`. Consultas assíncronas, filtros por usuário, projeções e sorteio são executados na infraestrutura. `IUnitOfWork` permite que os casos de uso confirmem mudanças de uma operação no mesmo `StudyDbContext` do escopo.

O usuário do ASP.NET Core Identity fica na infraestrutura. Os metadados CLR das migrations foram atualizados para sua localização; os comandos SQL, identificadores das migrations e tabelas foram preservados.

## Contratos e configuração

Todas as 28 rotas existentes continuam disponíveis pelos controllers, com a autenticação, o CSRF e os filtros de origem usados pelo Angular. Enums continuam serializados como texto. O upload continua usando multipart com campos `file` e `role`.

A conexão permanece em `backend/appsettings.Development.json`, no PostgreSQL existente em `localhost:5432`. Esta refatoração não cria banco, contêiner ou migration adicional. A integração real de IA continua dependendo de chave e modelo configurados localmente.

Na execução adicional por Compose (21/10/2026), a infraestrutura aceita `Database:Host` para substituir apenas o endereço do servidor PostgreSQL, mantendo os demais campos da conexão local. A API acessa a porta publicada do mesmo servidor pelo gateway Docker, sem alterar sua rede bridge. O frontend Nginx encaminha as rotas existentes `/api/` para a API. PDFs e chaves Data Protection persistem fora da imagem. Consulte `DOCKER.md`.

Falhas do provedor de IA são traduzidas na infraestrutura para `AppException` com o contrato opcional `ProviderErrorDetails` da aplicação. O worker guarda o resumo em `BackgroundJob.Error` e os detalhes sanitizados em `Result.errorDetails`, usando o JSON já existente sem migration. As consultas continuam filtradas pelo proprietário. Repetir um processamento limpa o resultado e o erro anteriores. Falhas HTTP síncronas podem incluir `providerError` no Problem Details; rotas e campos existentes são preservados.

## Verificação

A conexão ChatGPT segue `ChatGptController → ChatGptService → IChatGptConnection`, sem acesso do controller aos adaptadores. A infraestrutura implementa OAuth/OIDC, armazenamento protegido e renovação serializada dos tokens por usuário. `AiUserContext` recebe o usuário autenticado no HTTP ou o proprietário da tarefa no worker; `AiRequestAccess` resolve a fonte selecionada sem fallback de cobrança. O adaptador Responses mantém os contratos dos casos de uso e só aceita streams concluídos. As seis rotas novas em `/api/chatgpt` são protegidas por autenticação e CSRF; o callback GET anônimo valida o state da tentativa. As 28 rotas anteriores são preservadas. Não há migration nova: credenciais não são gravadas no PostgreSQL.

O leitor de streaming preserva texto e recusas dos eventos incrementais, agrupados pelos índices de saída e conteúdo. Eventos de conclusão de parte/item e o snapshot final substituem os deltas correspondentes sem duplicá-los; um snapshot final sem texto utiliza o conteúdo já recebido. Somente `response.completed` com status `completed` libera a interpretação do JSON. Texto de raciocínio, conexão interrompida, recusa e resposta incompleta não são tratados como resultado de análise.

```powershell
dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj
dotnet ef migrations has-pending-model-changes --project backend/EstudaConcursos.Api.csproj
```

Os testes incluem correção, histórico, isolamento entre usuários, fluxo HTTP com cookies e CSRF, as rotas MVC e as fronteiras das camadas. Nenhuma chamada real de IA é necessária para executá-los.

## Concursos e processamento por tema

O agregado `ExamNotice` identifica um concurso por edital/cargo. `Topic`, `Question`, `StudySession` e `BackgroundJob` recebem `ContestId`; contratos antigos são mantidos, com campos e filtros opcionais adicionais. Sem filtro de concurso, temas, questões e novas sessões usam somente o acervo legado sem vínculo. A importação preserva `Exam` como a prova de origem, separada de `ContestId`. Snapshots antigos permanecem intactos; os novos guardam também o concurso e a fonte do gabarito, que só é exposta na sessão após responder.

As migrations `ContestIsolationAndBatchResearch` e `ProtectActiveContestBatches` acrescentam os vínculos, fontes e índices. O preenchimento inicial copia os temas ligados a cada edital e seus ancestrais, com IDs determinísticos, e copia questões/alternativas/classificações quando existentes. Os IDs anteriores permanecem no acervo legado, preservando sessões e tentativas. Não se remove o acervo antigo. A reversão da primeira migration exige restaurar um backup: remover as colunas e recriar unicidades globais misturaria concursos. Criar e validar o backup antes da aplicação.

`JobService.Batch` cria o lote e todas as tarefas por tema na mesma confirmação. A unicidade parcial impede lotes ativos duplicados. Somente as tarefas filhas são executadas pelo worker; o lote resume progresso e falhas e não expira como tarefa de IA interrompida. O worker recompõe o resumo após conclusão, recuperação ou repetição de um tema. Cada tarefa tem suas próprias tentativas e confirmações, sem manter uma transação aberta durante chamadas externas.

`PreviousExamSearch` usa `IAiClient` para pesquisa com domínios por concurso, `IPublicExamSourceReader` para conferir os documentos e `QuestionService` para persistir apenas questões anteriores comprovadas. `IExamSourceRepository` mantém as fontes por concurso/tema. O adaptador público limita redirecionamentos, tamanho e tempo e rejeita destinos privados no estabelecimento da conexão. Conteúdo de prova/gabarito e respostas brutas não são registrados em logs. O controller delega os casos de uso e não acessa adaptadores.

Ajuste de 22/10/2026: `SearchInput` acrescenta `Count` (padrão 10, intervalo 10–50) e `AllTopics`, preservando os campos e a rota de pesquisa anteriores. A opção de todos os temas delega ao lote `ResearchContest`, com a mesma meta em cada tarefa. `PreviousExamSearch` pesquisa em rodadas de até dez candidatas, com limite `ceil(meta / 10) + 2`; registra enunciados aceitos normalizados por hash para não contar repetições. O checkpoint privado guarda a rodada recebida, o índice processado, IDs distintos e exclusões. Cada questão é salva junto com seu avanço, protegido pela reserva do worker. Resultados públicos contêm contagens, fontes e mensagem, sem alternativas/gabaritos do checkpoint. Só atingir a meta produz `Completed`; insuficiência de evidências produz `Partial` com o faltante. Falhas retomam do ponto confirmado; não há migration nem novas dependências.

Filtro de banca (22/10/2026): `SearchInput.BoardFilter` é opcional e, quando informado, prevalece sobre a banca do edital apenas na pesquisa. `ExamBoardRules` normaliza aliases explícitos e resolve as fontes da banca selecionada; `AiWorkflows` persiste a banca efetiva em `SearchInput.Board`, usada pelo worker mesmo após editar o edital. `PreviousExamSearch` usa essa banca na pesquisa, verificação e resultado. `QuestionService` rejeita reutilizar uma questão anterior idêntica cadastrada com outra banca, preservando os metadados e vínculos existentes. O lote salva o filtro no payload e `JobService` retorna conflito para outra banca/quantidade enquanto houver uma pesquisa ativa, sem reutilizar silenciosamente um lote incompatível. Contratos antigos continuam usando a banca do concurso; não há migration.

Novas rotas autenticadas: `PUT /api/notices/{id}/settings`, `POST /api/notices/{id}/research` e `GET /api/notices/{id}/sources`. As rotas anteriores são preservadas; `GET /api/jobs/{id}` acrescenta os detalhes das tarefas filhas para o proprietário.

## Simulados e workers paralelos

`SimulationsController → SimulationService → IStudyRepository / INoticeRepository / ITopicRepository / IJobRepository / IAiClient`. O plano e as partes são tarefas persistidas. `StudySession.SimulationPlan` distingue simulados de treino e congela a distribuição/pesos; `StartedAt` e `FinishedAt` definem o ciclo da prova. A aplicação calcula a nota sobre snapshots preservados, sem IA durante correção/finalização. Os snapshots do simulado incluem modelo, versão do prompt e justificativa e não precisam de uma questão publicada no banco de treino.

`JobWorker` executa dois loops por padrão, configuráveis por `Jobs:Concurrency` (1 a 4). Cada tarefa usa seu próprio escopo e DbContext. O claim condicional troca `Queued` por `Processing` e atribui `LeaseId`; um heartbeat em escopo separado renova `UpdatedAt` a cada 20 segundos. A recuperação de tarefa expirada invalida a chave. `LeaseId` é token de concorrência do EF: um worker antigo não consegue confirmar mudanças. `Checkpoint` guarda dados privados da geração por tema e o avanço é salvo atomicamente com cada questão. Não há transação aberta durante chamadas à IA.

Correção de espera entre lotes (22/10/2026): `JobWorker.CandidateIds` prioriza o lote/tarefa independente com menos tarefas atualmente em execução; em empate, usa a atividade mais antiga de uma tarefa já tentada desse grupo, seguida de criação/ID. Assim um lote antigo com muitas partes não precisa esgotar sua fila antes de iniciar uma pesquisa nova. Com um único worker, os grupos alternam pela última atividade. A ordenação é consultada no banco e o claim exclusivo continua atômico; workers simultâneos podem observar a mesma prioridade momentânea, sem garantia de vaga dedicada ou prazo de espera. Pais de lote não são candidatos. Na parada normal do processo, `RequeueInterrupted` devolve somente a tarefa da reserva atual à fila, preservando checkpoint e tentativas; uma reserva substituída e pais convertidos em lote não são alterados. Paradas abruptas continuam usando a recuperação por expiração existente. Os resumos dos lotes acrescentam `queued` e `running`, sem novas tabelas ou migrations.

O heartbeat também atualiza os resumos durante tarefas longas, para o painel não depender do término de uma parte para mostrar execução. Falhas de resumo são registradas pelo tipo e não cancelam uma tarefa saudável. `BlocksBatch` reconhece códigos globais de limite/cota, inclusive `subscription_sharing_usage_limit_exceeded` recebido em stream com HTTP 200. `FailQueuedSiblings` interrompe somente irmãs na fila do mesmo proprietário/lote, guarda o diagnóstico sanitizado e preserva checkpoints/tentativas. Partes prontas ou em execução não são alteradas. A nova tentativa continua explícita; não há mudança automática para outra fonte de cobrança.

Controle de buscas (22/10/2026): as rotas autenticadas/CSRF `POST /api/jobs/{id}/pause`, `/resume` e `/cancel` delegam a `JobService` e aceitam somente `SearchSources`/`ResearchContest`. `JobStatus` acrescenta `Paused=5` e `Cancelled=6`, preservando todos os valores anteriores, sem alteração do modelo SQL. O serviço carrega partes para atualização por `IJobRepository.ChildrenForUpdateAsync` e confirma o comando e seu resumo atomicamente na mesma unidade de trabalho. A pausa troca as reservas de partes na fila/em execução; a retomada reenfileira somente pausadas; o cancelamento troca as reservas de partes pendentes/pausadas/falhas e mantém as concluídas/parciais. Canceladas não podem ser retomadas nem repetidas; partes de um lote pausado não escapam pela rota de retry/resume. Um lote pausado impede nova pesquisa duplicada até retomar ou cancelar.

`JobBatchProgress` centraliza contagens de concluídas, falhas, fila, execução, pausadas e canceladas; o worker não resume pais pausados/cancelados. O heartbeat existente cancela a chamada da reserva invalidada em até 20 segundos; imediatamente após a confirmação do controle, gravações com a chave antiga já falham e a transação de questão/checkpoint é revertida. `StudyDbContext.SaveChangesAsync` também troca reservas ao persistir conclusão/parcial/falha quando a operação ainda não as trocou, impedindo um comando de pausa carregado antes dessa conclusão de sobrescrever uma tarefa já terminada. Pausar/cancelar independe de IA conectada; retomar requer configuração disponível. Todas as consultas e alterações permanecem filtradas por proprietário; não há exclusão de questões/fontes nem exposição dos checkpoints.

Lotes de simulado têm partes com disciplina/intervalo exclusivos. O resumo dos lotes é reservado por comparação e troca de `LeaseId`, dentro de uma transação curta. Na conclusão de todas as partes, `SimulationService.Assemble` verifica duplicatas e salva a sessão junto com o resultado do lote; o índice único de `GenerationJobId` impede publicação duplicada. Respostas e finalização são serializadas pela linha da sessão em `StudyRepository`, com correção pelo snapshot. Rotas de treino rejeitam simulados; relatórios de treino os excluem; `JobResponse` remove os snapshots das partes para não expor gabaritos. A migration aditiva é `SimulationsAndParallelJobs`.

Novas rotas autenticadas: `GET/POST /api/simulations`, `POST /api/simulations/plan/{contestId}`, `GET /api/simulations/{id}`, `POST /api/simulations/{id}/start`, `POST /api/simulations/{id}/finish` e `POST /api/simulations/{id}/items/{itemId}/answer`. As rotas anteriores permanecem com seus contratos de treino.

Ajuste de provas independentes (21/10/2026): `POST /api/simulations` aceita omitir `plan`. O caso de uso reutiliza a última distribuição salva ou enfileira `PrepareSimulation`; este extrai o plano e transforma o mesmo job em `GenerateSimulation`, criando as partes na confirmação do worker. O worker preserva esse pai em processamento para montagem posterior. Dados incompletos geram uma falha com o plano editável, sem publicar questões inventadas. `GET /api/simulations/template?contestId=...` recupera a distribuição por usuário/concurso. Cada solicitação cria um novo lote; a migration `IndependentSimulationProofs` retira o valor 6 do filtro de unicidade dos lotes ativos. O limite de três tarefas principais continua nos fluxos anteriores, excluindo os simulados; concorrência e rate limit HTTP permanecem.

`IStudyRepository.SimulationSnapshotsAsync` consulta os snapshots das provas anteriores do mesmo proprietário/concurso, sem limite de histórico. O gerador e o revisor recebem exemplos relevantes com contexto limitado; a aplicação rejeita enunciados e conjuntos de alternativas normalizados repetidos, desconsiderando a ordem das alternativas. `LockSimulationPublicationAsync` reserva a linha do edital na transação do resumo, antes de reler os snapshots e publicar: provas concorrentes não passam simultaneamente pela conferência final. Partes repetidas/invalidas retornam à fila até três tentativas, com conteúdo rejeitado em checkpoint privado. Somente provas completas entram na lista de pendentes/finalizadas, sem o corte anterior de 50 registros; gabaritos permanecem protegidos como antes.

Nova tentativa manual (21/10/2026): `JobService.Retry` aceita qualquer tarefa `Failed`, sem limite pelo contador acumulado. Em lotes, seleciona somente as falhas e permite retomá-las enquanto outras partes continuam processando. Preserva checkpoints/partes prontas, limpa diagnósticos e recalcula o resumo da retomada na mesma confirmação. Cada tarefa e seu pai recebem uma chave de reserva nova para impedir reenvios e gravações concorrentes antigas; a regra existente de claim atômico permanece. `DbUpdateConcurrencyException` é traduzida para 409. Não há migration nem alteração das rotas/contratos. `JobRepository.ListAsync` inclui todos os processamentos ativos/falhos/parciais e os 20 mais recentes, sempre filtrados pelo usuário. Tentativas automáticas continuam com seu limite; uma nova execução manual exige clique explícito, sem fallback de cobrança.


## Biblioteca de temas e novas tentativas de simulado — 22/10/2026

`TopicGuidesController → TopicGuideService → TopicService / IJobRepository / JobService / IAiClient`. As rotas `GET/POST /api/topic-guides` consultam o material mais recente ou enfileiram a geração para um tema do proprietário. O novo `JobKind.GenerateTopicGuide` é acrescentado ao enum sem renumerar os anteriores. `AiWorkflows.Process` despacha ao serviço; o worker grava o resultado com sua proteção de reserva existente. O resultado é um documento imutável por tarefa (conteúdo, tema, modelo e prompt), armazenado no JSON já persistido de `BackgroundJob`. `IJobRepository.TopicGuidesAsync` consulta todas as versões do usuário/concurso, sem limitar aos vinte jobs recentes; o caso de uso seleciona a última concluída de cada tema. Não são introduzidos DbSet/IQueryable nos contratos nem novas tabelas/migrations. `JobResponse` retorna apenas a mensagem desses materiais; o documento completo é lido pelo endpoint da biblioteca.

A geração pede busca web, explicações em seções, exemplos, pontos de revisão, erros comuns e leituras complementares. `TopicGuideService.Validate` limita conteúdo, rejeita material incompleto e filtra URLs antes da persistência. Não faz acesso HTTP aos links retornados nem declara que estejam verificados; a interface os identifica como sugestões. A atualização cria uma nova tarefa e preserva versões prontas, inclusive se a nova execução falhar.

`SimulationService.Retake` carrega o simulado do proprietário, exige finalização e copia plano/snapshots para uma sessão independente através de `IStudyRepository` e `IUnitOfWork`. Não copia respostas, timestamps de prova ou o vínculo exclusivo `GenerationJobId`. Os IDs dos itens são novos e as alternativas do snapshot são preservadas. O mesmo fluxo de início, prazo, resposta e correção atende à nova tentativa, sem IA e sem modificar a origem. A nova rota `POST /api/simulations/{id}/retake` preserva as rotas anteriores. O frontend só aplica cores de acerto/erro e revela a explicação após `FinishedAt`, mantendo os gabaritos protegidos no backend.


Lotes da Biblioteca (22/10/2026): `POST /api/topic-guides/batch` recebe `TopicGuideBatchInput(ContestId)` e delega a `TopicGuideService.RequestAll`. O serviço valida o concurso por `TopicService.List`, reutiliza o lote ativo e exclui temas individuais já ativos. `JobService.Batch` persiste pai e partes atomicamente. O novo enum `GenerateTopicGuides=10` participa da exclusão dos pais na reserva/recuperação do worker, do resumo em `RefreshBatches` e da repetição seletiva em `JobService.Retry`. A migration `TopicGuideBatches` acrescenta 10 ao filtro do índice único de lotes ativos, mantendo 3 e 4. Materiais concluídos de partes continuam consultados por `TopicGuidesAsync` e o frontend acompanha mudanças no resumo para recuperar os documentos prontos.

`TopicGuideService.Process` fornece explicitamente `searchDomains` a `IAiClient.Structured`: configuração global não vazia prevalece; na ausência dela, usa os domínios institucionais padrão da Biblioteca. `OpenAiClient` continua recusando pesquisa sem domínios. O teste de regressão passa pelo adaptador HTTP para não depender apenas de uma IA falsa que aceitaria a chamada sem validar fontes.
