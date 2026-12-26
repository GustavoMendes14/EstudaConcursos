# EstudaConcursos

Aplicação de estudos para concursos, com backend C# / ASP.NET Core 10 usando controllers MVC e arquitetura limpa em pastas de um único projeto, frontend Angular 21 / TypeScript e PostgreSQL.

## Executar localmente

Pré-requisitos: SDK .NET compatível com net10.0, Node.js 24 (ou versão compatível com Angular 21) e Docker com Compose (nativo ou no WSL Ubuntu), com o volume PostgreSQL existente `postgres_data`.

1. Os appsettings locais são ignorados pelo Git. Em outro checkout, copie `backend/appsettings.example.json` para `backend/appsettings.json` e `backend/appsettings.Development.example.json` para `backend/appsettings.Development.json`; preencha as credenciais somente na cópia local.
2. Iniciar/verificar a dependência: `.\scripts\Dependencies.ps1`. Ver [Docker Compose](docs/DOCKER.md).
3. Restaurar a ferramenta de migrations: `dotnet tool restore`.
4. Criar/atualizar somente o banco do projeto: `dotnet run --project backend/EstudaConcursos.Api.csproj -- --migrate`.
5. Iniciar a API: `dotnet run --project backend/EstudaConcursos.Api.csproj`.
6. Em outro terminal, executar `npm ci` e `npm start` dentro de `frontend`.
7. Abrir http://localhost:4200 e criar sua conta.

A API usa http://localhost:5150. O Angular encaminha `/api` para ela pelo proxy local. O documento OpenAPI fica em http://localhost:5150/openapi/v1.json no ambiente Development.

O banco é `estudaconcursos`, no contêiner PostgreSQL já existente chamado `postgres`, publicado em 5432. O `compose.yaml` gerencia esse servidor reutilizando o volume externo `postgres_data`; não inicializa outro cluster. Consulte [os comandos e a recuperação](docs/DOCKER.md). As migrations do projeto não alteram os outros bancos do servidor. A conta configurada precisa de permissão para criar o banco se ele ainda não existir.

## Executar a aplicação em contêineres

Com Docker/Compose disponível e o appsettings local preenchido, execute na raiz:

```powershell
.\scripts\Application.ps1
.\scripts\Application.ps1 Status
```

Abra [a aplicação](http://localhost:4200). A API continua em [localhost:5150](http://localhost:5150/api/health/ready). O script constrói as imagens e aguarda os health checks do banco, da API e do frontend. Não é necessário instalar .NET ou Node no host. Use `-WslDistribution NOME` para selecionar outra distribuição WSL.

Para parar somente a aplicação, use `.\scripts\Application.ps1 Stop`; o PostgreSQL compartilhado permanece ativo. Na primeira instalação ou quando houver novas migrations, inicie o banco com `.\scripts\Dependencies.ps1` e execute `.\scripts\Application.ps1 Migrate` antes de subir a aplicação. As migrations continuam explícitas.

A API e o frontend usam `restart: "no"`: não iniciam automaticamente com o Docker nem reiniciam após falhas. Inicie-os manualmente com `docker compose up`, pelo script acima ou pelos controles dos contêineres. O PostgreSQL compartilhado mantém sua política existente.

O frontend usa Nginx para servir o build Angular e encaminhar `/api/` para a API. Credenciais são montadas somente em execução, PDFs permanecem em `backend/uploads` e as chaves dos cookies ficam em volume persistente. Essa configuração usa HTTP local e ambiente Development; hospedagem pública com HTTPS continua pendente. Ver [Docker Compose](docs/DOCKER.md) para configuração, logs e recuperação.

## Funcionalidades desta etapa

- **Agenda dos concursos**: datas de inscrições, provas e demais etapas extraídas automaticamente na análise do PDF, com calendário, filtros, indicação de datas não confirmadas e acesso à evidência no edital. Para PDFs antigos, use **Ler datas com IA** na agenda. Você pode corrigir ou completar as etapas manualmente; ajustes de mesmo tipo/nome são preservados ao reler o documento. A IA não monitora retificações posteriores e a leitura depende dos limites e disponibilidade do provedor.
- **Avisos de provas próximas**: enquanto usa a aplicação, veja um aviso quando faltarem até sete dias para uma prova com data salva, com destaque para amanhã e hoje e acesso à agenda. Não envia notificações quando a aplicação está fechada.
- Interface unificada e navegação por planejamento, prática e progresso, com menu completo no celular, foco visível e atalhos para estudar e acompanhar prazos.

- Cadastro, login e logout com ASP.NET Core Identity, cookies HttpOnly e proteção contra CSRF.
- Entrada por e-mail ou nome de usuário para contas provisionadas. Cadastro público mantém e-mail válido e a política de senha. O papel `Administrator` existe no Identity; funcionalidades administrativas exclusivas ainda não foram implementadas.
- Temas e subtemas próprios de cada usuário, edição e reutilização de nomes normalizados.
- Importação manual de questões anteriores, com fonte HTTPS e confirmação do gabarito oficial.
- Geração de questões por IA, com validação estrutural e uma segunda avaliação independente.
- Revisão em blocos de até cinco questões, contexto compacto do edital e diagnóstico dos motivos de rejeição e chamadas de IA. Decisões salvas são reutilizadas ao retomar uma tarefa; duas rodadas sem novas aprovações encerram a tentativa parcialmente.
- Geração por tema orientada pelo cargo, disciplina e trechos conferidos do edital, com o mesmo contexto na revisão; a análise separa os programas de editais com vários cargos por uma conferência adicional.
- Sessões por um tema, vários ou todos, com sorteio e filtro por origem.
- Geração de questões com IA direto em **Hora de estudar**, por tema ou para todos os temas do concurso, com quantidade por tema, acompanhamento e explicações após acertar ou errar.
- Correção imediata no servidor, registro idempotente e histórico preservado por snapshot.
- Explicações prontas geradas junto com as questões, reveladas após a resposta, botão para outras explicações com IA e relato de problemas. Novas sessões preservam a justificativa da questão; sessões antigas sem essa informação no snapshot mantêm a explicação sob demanda.
- Upload de editais PDF com texto, análise em segundo plano e criação/reutilização automática de temas com evidência da página.
- Concursos com temas, questões, sessões, painel e histórico separados; o acervo anterior permanece acessível.
- Busca de questões anteriores por tema após a análise do edital, com fontes permitidas e conferência da prova/gabarito definitivo antes de importar.
- Geração por IA para todos os temas do concurso, com quantidade por tema, progresso e repetição das falhas.
- Simulados por concurso gerados com um clique a partir do edital, com provas independentes, histórico de pendentes/finalizados, geração paralela, cronômetro, nota, feedback e explicações ao finalizar.
- Dois workers em paralelo por padrão, com reserva exclusiva das tarefas e checkpoints na geração por tema para retomar sem repetir questões já salvas.
- Painel e histórico de sessões; interface responsiva e navegação por teclado.
- Feedback ao clicar nos botões e indicadores de carregamento nas ações, com texto de andamento, bloqueio enquanto a solicitação é enviada e respeito à preferência de reduzir animações.

## Configurar IA

### Usar seu plano ChatGPT na aplicação local

Abra **IA e ChatGPT** no menu e clique em **Continuar com ChatGPT**. Entre na conta desejada e autorize o uso do plano. O retorno abre a aplicação; confira a conexão e selecione um modelo disponível na sua conta. A conta local do EstudaConcursos continua separada da conta ChatGPT.

A fonte inicial desta instalação é `Ai:Provider=ChatGpt`. Solicitações elegíveis usam seu plano ou saldo de créditos do ChatGPT conforme as permissões e configurações da conta. Os limites são compartilhados com outros usos do plano; não há garantia de uso ilimitado. **Gerenciar uso** abre as configurações do ChatGPT. A opção **Desconectar** interrompe o uso local e tenta revogar a sessão; a aplicação informa quando a revogação remota não puder ser confirmada.

A integração segue a [autorização oficial](https://developers.openai.com/siwc/token-sharing-open-source/sign-in) para projetos locais. O backend precisa estar acessível em `http://127.0.0.1:5150/api/chatgpt/callback`, inclusive ao executar em contêineres. O navegador usado para autorizar precisa estar na mesma máquina da aplicação. A porta pode ser ajustada em `ChatGpt:RedirectUri`; preserve `127.0.0.1` e o caminho. Para hospedagem pública/comercial, verifique a elegibilidade da integração com a OpenAI antes de oferecer esse fluxo.

Tokens ficam protegidos e persistidos somente no backend, separados por usuário e conexão. Nunca são enviados ao Angular nem obtidos da sessão do Codex ou do navegador. O nome da aplicação e a permissão de uso do plano aparecem na autorização oficial. Falhas do plano não acionam a API paga.

Verificado nesta instalação em 21/10/2026: análise real do edital enviado pelo usuário com `gpt-6.1-sol`, raciocínio `high` e plano ChatGPT, concluída com 100 temas vinculados e nenhuma rejeição. Isso valida esse fluxo para a conta conectada; geração, explicações e pesquisa não foram verificadas com chamadas reais nesta alteração.

### Usar API key com cobrança separada

A integração inicial usa a API Responses da OpenAI por trás de `IAiClient`. Ela não fica ativa até configurar `Ai:ApiKey` e `Ai:Model` no appsettings local ou no gerenciador de segredos da hospedagem. Escolha um modelo disponível na sua conta que suporte saídas estruturadas. Pesquisa requer também suporte à ferramenta web_search.

Depois de configurar a chave, selecione **Usar API key · cobrança separada** na página IA e ChatGPT. `Ai:Provider=ApiKey` define essa fonte como padrão de novas contas; a preferência salva de cada usuário prevalece.

No appsettings local, acrescente a seção:

```json
{
  "Ai": {
    "ApiKey": "PREENCHA_SOMENTE_NO_ARQUIVO_LOCAL",
    "Model": "MODELO_DISPONIVEL_NA_SUA_CONTA",
    "ReasoningEffort": "high",
    "AllowedSourceDomains": ["DOMINIO_OFICIAL_PERMITIDO"]
  }
}
```

Preserve a seção `ConnectionStrings` existente. O arquivo local é ignorado pelo Git. A chave nunca é enviada ao Angular. Antes de enviar editais reais, considere que o texto será enviado ao provedor configurado; as chamadas usam `store: false`. Não há chamadas reais de IA nos testes.

`Ai:ReasoningEffort` é enviado como `reasoning.effort` em todas as chamadas Responses, incluindo pesquisa, e usa `high` quando omitido. Para o GPT-6.1 Sol, use `Model: gpt-6.1-sol`; o esforço é configurado separadamente. Ao trocar de modelo, escolha um esforço suportado por ele. Após alterar o código, reconstrua a API pelo Compose; mudanças de configuração local podem ser aplicadas reiniciando seu contêiner.

`Ai:RequestTimeoutSeconds` permite de 30 a 240 segundos por chamada, com padrão de 240, para comportar análises de editais em `high`. Respostas incompletas ou conexões interrompidas continuam sendo falhas; texto recebido por streaming só é processado após a confirmação de conclusão.

Se a análise de um edital ou outra tarefa de IA falhar, abra **Seus processamentos → Ver detalhes da falha**. O painel mostra a causa, HTTP, código, modelo e ID da solicitação quando disponíveis. `credit_balance_exhausted` / `insufficient_quota` indicam créditos ou cota esgotados na conta da API; `rate_limit_exceeded` indica limite temporário de requisições. Corrija a causa antes de usar **Tentar novamente**, sem reenviar o PDF. Falhas anteriores a essa implementação não possuem diagnóstico retroativo. As mensagens são sanitizadas e os logs guardam somente status, código e ID; não incluem chave, conteúdo do documento ou resposta bruta.

## Concursos, pesquisa e geração de todos os temas

Em **Meus concursos**, cada edital/cargo define um concurso. Use os atalhos do cartão para abrir seus temas, questões ou sessões. O seletor de concurso também aparece no banco de questões, temas, painel e histórico; os dados de concursos diferentes não são combinados. **Acervo anterior** preserva os registros que existiam antes dessa organização.

Ao enviar o edital, a opção **Após analisar, buscar questões anteriores da mesma banca para cada tema** vem marcada. Depois da criação dos temas, a busca roda em tarefas separadas. Para um edital já analisado, use **Buscar questões por tema**. Em **Banca e fontes oficiais**, confira a banca e os domínios permitidos; VUNESP usa `vunesp.com.br` como padrão. A pesquisa pode levar vários minutos por tema e respeita os limites do provedor escolhido.

Questões anteriores só são disponibilizadas após conferir a transcrição na prova e a correspondência no gabarito definitivo. As fontes encontradas ficam em **Ver fontes encontradas**, inclusive quando a importação não pôde ser confirmada. Páginas que exigem identificação, arquivos ilegíveis ou gabaritos sem correspondência verificável podem exigir importação manual; a aplicação não preenche lacunas inventando questões.

Se a fonte recusar acesso automático, o processamento mostra o domínio e o status HTTP em **Problemas ao acessar as fontes**. HTTP 403 significa que o site não permitiu a leitura; repetir a busca não remove esse bloqueio. Consulte as fontes para importação manual com gabarito oficial ou configure outra fonte permitida da mesma banca. Limites do ChatGPT aparecem separadamente nos detalhes da falha; liberar uso da IA não garante acesso ao site da banca.

As fontes padrão de VUNESP, FGV, FCC e Cebraspe incluem também `gov.br`, `jus.br` e `edu.br`, para encontrar documentos publicados pelos órgãos. Listas personalizadas continuam limitando a busca aos domínios informados: limpe o campo e salve em **Banca e fontes oficiais** para adotar os padrões, ou acrescente os domínios desejados. O leitor reconhece gabaritos com linhas de números/respostas e seções explícitas por cargo/tipo/turno; formatos ambíguos continuam rejeitados. Veja [as fontes conferidas e os limites da validação](docs/FONTES_QUESTOES.md).

Em **Banco de questões → Buscar questões**, selecione um tema ou marque **Buscar para todos os temas deste concurso**. A meta começa em **10 questões por tema** e pode chegar a 50; o formulário mostra o total para todos os temas. A busca procura questões relacionadas ao assunto em diferentes provas da mesma banca e adiciona automaticamente as verificadas ao banco. Repetidas não contam para completar a meta. Acompanhe os resultados por tema em **Seus processamentos**: se as fontes forem insuficientes, o resultado fica parcial e informa quantas faltam. A busca salva seu progresso para retomar após falhas. Os atalhos do edital também usam meta de 10 por tema.

Use **Filtro de banca** para buscar somente questões de uma banca específica: digite **VUNESP**, por exemplo. O filtro vale tanto para um tema quanto para todos e não altera a banca do concurso. Deixe em branco para usar a banca cadastrada no edital. O campo oferece sugestões de VUNESP, FGV, FCC e Cebraspe e aceita outras bancas com fontes configuradas. A pesquisa e a conferência respeitam a banca escolhida; questões de outra banca não completam a meta. Se já houver um lote ativo com outro filtro ou quantidade, aguarde sua conclusão antes de solicitar o novo.

Em **Banco de questões → Gerar com IA**, marque **Gerar para todos os temas deste concurso** e escolha de uma a vinte questões novas por tema. Questões repetidas são descartadas e não contam para a meta; a geração usa blocos menores e tenta repor as candidatas dentro de um limite de rodadas. O formulário mostra o total solicitado. Acompanhe o lote em **Seus processamentos → Ver andamento e falhas por tarefa**. Novas tentativas do lote repetem somente as falhas elegíveis. A geração guarda checkpoints privados e retoma sem recriar questões já salvas. `Jobs:Concurrency` configura de um a quatro workers; o padrão é dois. Cada worker reserva uma tarefa diferente no banco; aumentar a concorrência continua sujeito aos limites da conta/provedor.

Se uma tarefa falhar, use **Tentar novamente**, inclusive após três ou mais execuções. Em um lote, **Tentar novamente tarefas com falha** repete somente as partes com erro, preservando o que já terminou e o que ainda está em andamento. Também é possível repetir uma parte pelos detalhes. O botão mostra o agendamento e confirma quando o servidor aceita a solicitação; falhas antigas continuam disponíveis no painel. A repetição automática permanece limitada e uma nova execução manual depende do clique do usuário.

O painel distingue tarefas **na fila** das **em execução**. Os processadores compartilham as vagas entre os lotes, para uma geração grande não impedir o início de uma busca mais recente até terminar todos os seus temas. Uma busca pode levar alguns minutos por tema; não há previsão garantida de término. Paradas normais da aplicação devolvem a tarefa interrompida à fila e preservam seu progresso confirmado.

Nas buscas, use **Pausar busca**, **Retomar busca** e **Cancelar busca** em **Seus processamentos**, no lote ou nos detalhes de cada tema. Pausar conserva o progresso; retomar continua do último checkpoint, sem repetir questões confirmadas. Cancelar encerra as partes pendentes e impede novas tentativas desse processamento, preservando questões e fontes já salvas. Partes concluídas/parciais não são refeitas pelo controle do lote. Uma chamada em andamento recebe a interrupção na próxima verificação do processador, em até 20 segundos; resultados posteriores ao comando não podem ser gravados pela reserva antiga. Para retomar um tema de um lote pausado, retome o lote. Buscas já concluídas não podem ser pausadas ou canceladas.

## Simulados

Abra **Simulados**, selecione o concurso e clique em **Gerar novo simulado com IA**. Na primeira vez, o sistema extrai do edital a distribuição da prova e inicia a geração das perguntas, alternativas, gabarito e explicações. Nas próximas vezes, reutiliza somente a distribuição e gera outra prova. Cada solicitação aceita cria um lote independente, mesmo se houver outra prova em geração.

**Conferir ou ajustar a configuração da prova** permite revisar evidências, alterar quantidades, pesos, duração e temas ou preencher um plano manualmente. Se o edital não permitir confirmar os dados essenciais, a geração informa a lacuna e oferece esse ajuste, sem inventar quantidades ou pesos. A configuração fica salva no servidor junto com a solicitação e pode ser reutilizada após recarregar a página.

As partes, com até cinco questões cada, são geradas por workers diferentes e passam por revisão independente, incluindo comparação com questões anteriores. O sistema rejeita enunciados normalizados e conjuntos de alternativas repetidos de outros simulados do mesmo usuário/concurso, inclusive quando a ordem das alternativas muda. Na publicação, uma trava por concurso confere novamente para proteger gerações simultâneas. Partes inválidas/repetidas são geradas novamente até três tentativas; não se libera uma prova incompleta. A revisão semântica por IA usa contexto limitado e pode falhar ao identificar paráfrases.

A lista guarda todas as provas completas, com status **Pendente para fazer** ou **Finalizado** e filtros por status. Provas iniciadas continuam pendentes até terminar; use **Continuar prova** para retomar. Provas ainda em geração aparecem em Seus processamentos e entram na lista quando completas. Gerar novamente preserva todas as provas e resultados anteriores.

Ao **Iniciar**, o cronômetro começa e continua se você sair da página. Clique na alternativa para salvar a resposta definitiva; o gabarito permanece oculto até finalizar. A nota vai de 0 a 100 com os pesos confirmados, incluindo questões em branco como zero. O resultado mostra acertos, pontos, feedback por disciplina e explicações geradas por IA. A primeira versão não calcula penalizações, critérios eliminatórios especiais ou questões discursivas. O histórico dos simulados fica nesta aba, separado do treino.

Os fluxos de simulados e execução concorrente foram testados com IA simulada; geração real de um simulado e medição de velocidade com a conta conectada ainda não foram executadas.

## Limites atuais

- OCR de PDFs digitalizados ainda não está integrado; a aplicação informa essa limitação sem inventar assuntos.
- A importação automática cobre documentos públicos com texto e gabarito definitivo verificáveis; não acessa material autenticado nem garante encontrar questões para todo assunto. A importação manual continua disponível com confirmação da fonte e do gabarito.
- **Buscar questões** abre as fontes encontradas e extrai as questões relacionadas ao tema para salvar enunciado, alternativas e gabarito no banco. O painel conta questões efetivamente salvas e atualiza a lista durante a importação. Somente links, sem nenhuma questão confirmada, resultam em falha; questões confirmadas abaixo da meta ficam disponíveis com resultado parcial. Gabaritos com numeração ambígua de vários cargos exigem conferência manual.
- O painel apresenta totais e histórico. Relatórios por tema/período e revisão espaçada são próximos passos.
- Validação de questões geradas é automática e pode falhar; relatos retiram a questão das próximas sessões.
- Processador hospedado com concorrência limitada e reservas renováveis; execuções interrompidas ficam disponíveis para nova tentativa após expirar o prazo de recuperação.
- Não há recuperação de senha por e-mail nem hospedagem pública configuradas.

## Verificar

```powershell
dotnet build backend/EstudaConcursos.Api.csproj
dotnet test tests/EstudaConcursos.Tests/EstudaConcursos.Tests.csproj
```

Dentro de `frontend`:

```powershell
npm run build
npm test
```

Os testes do backend usam SQLite em memória para regras relacionais, sem alterar o PostgreSQL do usuário. A migration e a conexão devem também ser verificadas no PostgreSQL real.

Leia [as especificações](docs/ESPECIFICACOES.md) antes de implementar mudanças.

## Arquitetura do backend

A aplicação é organizada em `Controllers`, `Application`, `Domain` e `Infrastructure`, com composição em `Configuration` e tratamento HTTP em `Middleware`. Os controllers delegam aos casos de uso, e a aplicação acessa persistência e integrações por interfaces. Consulte [a arquitetura](docs/ARQUITETURA.md) para a estrutura completa e as regras de dependência.


### Biblioteca de temas e revisão dos simulados

Acesse **Biblioteca de temas** para escolher um assunto do concurso e solicitar um material de estudo com IA: explicações, exemplos, pontos de revisão, erros comuns e links sugeridos para aprofundamento. O conteúdo fica salvo e pode ser atualizado; falhas na atualização preservam o material anterior. A geração depende da conexão e do limite de uso da conta de IA.

Simulados finalizados oferecem **Refazer simulado**: uma nova tentativa das mesmas questões, com respostas e cronômetro zerados, preservando o histórico anterior. O gabarito usa azul para acertos, vermelho para erros e cinza para questões em branco, com explicações em uma área de leitura organizada. Questões de provas anteriores continuam identificadas como **Concurso anterior** e questões autorais como **Gerada por IA**.


Na Biblioteca, **Preparar todos os temas com IA** agenda um lote do concurso selecionado, com andamento por tema e nova tentativa somente das falhas. Materiais anteriores continuam disponíveis. A Biblioteca usa fontes institucionais padrão quando `Ai:AllowedSourceDomains` está vazio e respeita a lista global quando configurada.
