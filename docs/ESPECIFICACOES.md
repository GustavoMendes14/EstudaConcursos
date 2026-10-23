# EstudaConcursos — especificações do sistema

Data de referência: 22/10/2026.

Este documento é a referência para futuras consultas da IA e para a implementação. Descreve o comportamento desejado; consulte a seção 14 para distinguir a implementação atual dos requisitos ainda pendentes. Mudanças posteriores solicitadas pelo usuário devem ser incorporadas aqui.

## 1. Objetivo

Criar uma aplicação web de estudos para concursos brasileiros. O usuário poderá organizar temas, enviar editais, estudar questões de concursos anteriores e questões geradas por IA, receber correção imediata e solicitar explicações.

## 2. Decisões confirmadas

- Backend em C# com .NET / ASP.NET Core, usando controllers e arquitetura limpa por pastas em um único projeto de aplicação.
- Frontend em Angular com TypeScript.
- Banco principal SQL: PostgreSQL.
- Execução adicional da aplicação completa em contêineres, autorizada em 21/10/2026: API ASP.NET Core e build Angular servido por Nginx no Compose, reutilizando o PostgreSQL existente. A execução local com .NET e Angular continua disponível.
- Questões de múltipla escolha, com uma alternativa correta nas questões disponíveis para estudo.
- Feedback assim que o usuário escolher uma alternativa.
- Questões reais de concursos anteriores e questões geradas por IA, com origem identificada.
- Criação manual de temas e criação automática de temas ausentes após análise do edital.
- Escolha de um tema ou de todos os temas em ordem aleatória. Também será possível selecionar um conjunto de temas.
- Botão para solicitar uma explicação da questão à IA.
- Explicação pronta solicitada em 21/10/2026: gerar e validar a explicação junto com a questão autoral, preservá-la no snapshot e exibi-la automaticamente após a resposta salva no treino, tanto em acertos como em erros. Manter **Explicar com IA** para pedir outra abordagem, inclusive novas solicitações explícitas. Em simulados, preservar a revelação somente ao finalizar a prova.
- Aplicação de boas práticas de programação, segurança, testes relevantes e manutenção.
- Conta administrativa local solicitada em 21/10/2026: usuário provisionado diretamente via Identity com papel `Administrator`, sem credenciais fixas no código ou seed automático. Entrada aceita nome de usuário ou e-mail; cadastro público mantém validação de e-mail e política de senha. A exceção de senha é exclusiva do provisionamento dessa conta local; não altera a política global. O papel não concede acesso aos dados privados de terceiros nem implementa um painel administrativo.
- Integração local com Sign in with ChatGPT autorizada em 21/10/2026. Cada usuário pode conectar contas ChatGPT, autorizar o uso do plano em solicitações elegíveis, escolher uma conexão e um modelo do catálogo da própria conta, renovar a autorização e desconectar. A API key continua como alternativa selecionada explicitamente, com cobrança separada; falhas do plano nunca provocam mudança automática para a API paga.
- Organização por concurso, autorizada em 21/10/2026: cada edital/cargo enviado identifica um concurso (`ContestId` igual ao ID do edital). Temas, questões e novas sessões pertencem a esse concurso e não são misturados com os demais. O nome da prova de origem de uma questão anterior permanece separado do concurso para o qual o usuário está estudando.
- Após a análise, executar uma segunda etapa de pesquisa de questões anteriores da mesma banca para cada tema, quando a opção estiver habilitada e houver fontes permitidas. Também permitir iniciar a pesquisa de um concurso existente e gerar questões autorais para todos os seus temas, com quantidade de uma a cinco questões por tema e total visível antes de solicitar.
- Simulados autorais por IA baseados no edital, autorizados em 21/10/2026: aba própria, plano revisável com quantidade por disciplina, temas, pesos e duração, geração em segundo plano e resultado com nota, feedback por disciplina e explicações ao finalizar. Dados ausentes no edital exigem preenchimento; não inventar distribuição.
- Processamento paralelo autorizado em 21/10/2026: dois workers por padrão, com reserva atômica de tarefas, escopos separados, renovação da reserva e proteção contra gravações por uma execução antiga. Cada tarefa tem responsabilidade exclusiva. Geração por tema guarda checkpoints para retomar sem repetir questões já persistidas.
- Feedback de interação solicitado em 21/10/2026: botões e links com aparência de botão respondem visualmente ao clique, inclusive por teclado. Ações assíncronas mostram indicador de carregamento e texto de andamento no controle acionado, com `aria-busy` e bloqueio enquanto a solicitação estiver pendente. Remover o indicador em sucesso ou erro; só apresentar confirmação de sucesso após a resposta do servidor. Atualizações automáticas não acionam o indicador dos botões de atualização manual. Respeitar `prefers-reduced-motion`, mantendo o feedback textual e indicador estático.

## 3. Fluxo principal

1. O usuário acessa sua conta e cria temas ou envia um edital.
2. A IA analisa o edital e organiza o conteúdo programático em disciplinas, temas e subtemas.
3. O sistema reutiliza temas existentes e cria automaticamente os ausentes.
4. Questões anteriores são importadas de fontes suportadas e questões autorais são geradas pela IA.
5. O usuário escolhe os temas e a origem das questões para iniciar uma sessão.
6. A cada resposta, o backend registra a tentativa e retorna a correção para exibição imediata.
7. O usuário pode solicitar uma explicação e avançar para a próxima questão.
8. O histórico permite acompanhar acertos e erros por assunto.

## 4. Temas e editais

### Cadastro manual

- Criar e editar temas e subtemas associados ao usuário.
- Permitir hierarquia, por exemplo: Direito Constitucional → Direitos Fundamentais.
- Evitar duplicatas considerando usuário, tema pai e nome normalizado.
- Considerar também o concurso na unicidade; nomes iguais em concursos diferentes são registros independentes. Pais e filhos devem pertencer ao mesmo concurso e usuário. O acervo anterior sem concurso permanece acessível para preservar os dados existentes, mas novos cadastros pela interface exigem um concurso.

### Análise do edital

- Aceitar PDF; recorrer a OCR quando o arquivo não possuir texto extraível.
- Quando houver cargos com conteúdos diferentes, permitir selecionar o cargo para orientar a análise.
- Identificar banca, concurso, cargo, disciplinas e conteúdo programático quando essas informações estiverem presentes.
- Preservar referências às páginas ou trechos usados para extrair os assuntos.
- Criar os temas ausentes automaticamente, sem exigir aprovação individual de cada tema.
- Vincular ao edital os temas existentes que correspondam ao conteúdo encontrado.
- Não duplicar temas nem vínculos ao reprocessar o mesmo edital. A criação deve ser protegida também contra processamentos concorrentes.
- Comparar variações de escrita e hierarquia com cuidado: assuntos diferentes não devem ser fundidos apenas por semelhança textual.
- Exibir o resultado da análise e permitir correções posteriores pelo usuário.
- Tratar editais ilegíveis e extrações incompletas como falhas ou resultados parciais visíveis, sem inventar o conteúdo ausente.
- Nomes de temas e disciplinas devem respeitar o limite de 150 caracteres do cadastro. A solicitação à IA orienta nomes concisos e assuntos separados; nomes inválidos são rejeitados antes de criar temas ou pais, sem truncamento silencioso. Se houver assuntos válidos, preservá-los com resultado parcial e contagem das rejeições; se não houver, exibir uma falha compreensível.

### Processamento

- Executar análise, OCR, busca e geração demoradas em segundo plano.
- Persistir estados como pendente, em processamento, concluído, parcialmente concluído e falhou, com detalhes úteis ao usuário.
- Falhas da IA exibem um resumo compreensível e “Ver detalhes da falha” em Seus processamentos, inclusive na página de editais. Preservar serviço, modelo, status HTTP, código, tipo, parâmetro rejeitado, ID da solicitação e mensagem sanitizada quando disponíveis. Diferenciar créditos/cota esgotados de limite de requisições, chave inválida, acesso ao modelo, parâmetros recusados, timeout e falhas de conexão. Os detalhes pertencem ao usuário do processamento; nenhuma chave, credencial, corpo enviado ou stack trace é registrado nos logs. A nova tentativa limpa o diagnóstico anterior; tentativas antigas sem dados técnicos continuam identificadas como tal.
- Permitir recuperação de falhas e repetição sem duplicação de registros.
- Toda tarefa com estado de falha deve oferecer **Tentar novamente**, inclusive depois de três ou mais execuções. O limite de repetição automática não bloqueia uma nova tentativa manual. Em lotes, permitir repetir somente as falhas enquanto outras partes continuam em andamento, preservando as partes concluídas/em processamento e os checkpoints. Não reenfileirar tarefas que já estão na fila, em execução ou concluídas. Manter contador acumulado e controle de propriedade; não alterar automaticamente a fonte de IA/cobrança.
- Pesquisa e geração de todos os temas usam um lote persistido e uma tarefa por tema, processadas em paralelo por workers com escopos independentes. `Jobs:Concurrency` aceita de 1 a 4, padrão 2. A reserva condicional no banco impede dois workers de executar a mesma tarefa; heartbeat a cada 20 segundos mantém tarefas longas ativas e a chave de reserva impede commits de workers que perderam a posse. Exibir andamento, resultado e falha de cada tema; repetir apenas as falhas elegíveis, sem refazer os temas já concluídos. Requisições concorrentes não podem criar dois lotes ativos iguais para o mesmo concurso.
- Falhas gerais de autorização, cota, modelo ou recurso recusado interrompem as tarefas ainda não iniciadas do lote, com diagnóstico e possibilidade de repetição após corrigir a causa. Não trocar automaticamente a fonte de cobrança.

## 5. Banco de questões

### Questões de concursos anteriores

- Buscar provas e questões de fontes suportadas, usando por padrão a banca do concurso e os assuntos do edital ou dos temas escolhidos. Permitir filtrar explicitamente uma banca diferente, como VUNESP, para um ou todos os temas, sem alterar a banca cadastrada no concurso.
- Utilizar fontes cujo acesso e reutilização sejam permitidos; cada integração deve ter regras claras de importação.
- Salvar enunciado, alternativas, gabarito oficial, banca, concurso, cargo e ano quando disponíveis.
- Registrar URL ou documento de origem, referência da questão e data de importação.
- Detectar duplicatas por identificação da fonte e conteúdo normalizado.
- Preservar o enunciado original e manter classificações por tema separadas da fonte.
- Questões sem gabarito oficial confirmado ficam pendentes e não são apresentadas como corrigíveis com gabarito oficial.
- Questões anuladas ficam identificadas e fora do cálculo normal de desempenho.
- A primeira versão importa questões de múltipla escolha; não transforma silenciosamente questões de outros formatos em questões oficiais de múltipla escolha.
- A aba **Buscar questões** substitui **Buscar provas**, com busca de questões relacionadas a um tema ou a todos os temas do concurso selecionado. Meta mínima/padrão de 10 questões distintas por tema, configurável até 50; mostrar quantidade de temas e total solicitado antes de agendar. Cada tema tem seu próprio processamento, inclusive na busca automática após analisar o edital e no atalho do concurso, ambos com meta padrão de 10.
- Buscar em rodadas de até dez candidatas, variando provas/cargos/anos da mesma banca e enviando exclusões para evitar repetições. Limitar a quantidade de rodadas a `ceil(meta / 10) + 2` para respeitar os limites do provedor. Guardar até dez fontes retornadas por rodada e as fontes das candidatas examinadas. Persistir a rodada recebida, o índice examinado e as questões distintas aceitas em checkpoint privado; salvar cada questão e o avanço juntos para retomar após uma falha. Não contar enunciados normalizados repetidos nem o mesmo registro duas vezes para completar a meta.
- O tema só fica concluído quando atingir a meta de questões verificadas; se faltarem evidências ao esgotar as rodadas, registrar resultado parcial com quantidade encontrada e faltante. Não completar a quantidade com questões inventadas ou geradas por IA. A infraestrutura acessa a prova e o gabarito definitivo em HTTPS, nos domínios permitidos; confere o texto literal do enunciado e alternativas, identificação do caderno/cargo, banca e correspondência inequívoca número/letra no gabarito. Questões anuladas, respostas inferidas pela IA ou evidências insuficientes não entram nas sessões. Fontes sem importação confirmada ficam visíveis para consulta/importação manual. O painel de questões mostra também os lotes da busca de todos os temas e os resultados individuais.
- Os domínios são configuráveis por concurso. Para a banca do próprio concurso, as fontes configuradas têm precedência. Ao selecionar outra banca, usar seus domínios oficiais padrão ou a lista permitida do servidor, sem reutilizar os domínios da banca anterior. Padrões conferidos nas páginas oficiais em 22/10/2026: [VUNESP](https://www.vunesp.com.br/) (`vunesp.com.br`), [FGV](https://conhecimento.fgv.br/concursos) (`conhecimento.fgv.br`), [FCC](https://www.concursosfcc.com.br/) (`concursosfcc.com.br`) e [Cebraspe](https://www.cebraspe.org.br/concursos/) (`cebraspe.org.br`), incluindo subdomínios. Outras bancas exigem configuração de fontes ou usam a lista permitida do servidor. Isso não garante encontrar questões para todos os temas nem suporte a páginas que exigem login, JavaScript ou OCR.

### Questões geradas por IA

- Gerar questões relacionadas ao tema e ao conteúdo do edital.
- Permitir usar o estilo da banca como referência sem atribuir a autoria à banca.
- Gerar enunciado, alternativas, uma resposta correta e justificativa.
- A justificativa deve ser uma explicação didática pronta, com o raciocínio da resposta correta e os motivos das alternativas incorretas. Rejeitar questões geradas com explicação ausente, vazia, curta demais ou incoerente com o gabarito; não depender de outra chamada à IA ao corrigir a resposta do aluno.
- Identificar visivelmente a origem como "Gerada por IA".
- Registrar provedor, modelo, versão do prompt e data de geração para rastreabilidade, sem armazenar credenciais.
- Validar estrutura, quantidade de respostas corretas, coerência do gabarito com a justificativa e possíveis ambiguidades antes da disponibilização.
- A validação automática reduz falhas, mas não garante correção factual; permitir reportar problemas e retirar questões inconsistentes de circulação.
- Manter estados de validação e disponibilidade separados do conteúdo gerado.

### Regras comuns

- Relacionar uma questão a um ou mais temas.
- Preservar a origem e a versão da questão utilizada em cada tentativa.
- Não alterar retroativamente resultados históricos ao editar uma questão ou revisar um gabarito. Eventuais reavaliações devem ser explícitas e auditáveis.
- Permitir ao usuário reportar gabarito, enunciado ou explicação incorretos.

## 6. Sessões de estudo e feedback

- Escolher um tema, vários temas ou todos os temas acessíveis ao usuário.
- Filtrar por origem: concursos anteriores, geradas por IA ou ambas.
- Selecionar o concurso antes dos temas; “todos os temas” inclui somente os temas e questões desse concurso. O backend rejeita combinações de temas de concursos diferentes, mesmo quando pertencem ao mesmo usuário.
- Sortear as questões do conjunto escolhido e evitar repetições na mesma sessão enquanto houver questões disponíveis.
- Se não houver questões suficientes, informar isso claramente; não substituir questões reais por questões geradas sem respeitar o filtro.
- Exibir enunciado e alternativas com rótulos claros.
- Ao selecionar uma alternativa, registrar e corrigir a resposta no backend, sem um botão adicional de confirmação.
- A correção usa o gabarito persistido da versão respondida e não depende de chamada à IA.
- Exibir "Você acertou" ou "Você errou", destacar a escolha e apresentar a alternativa correta. Não depender somente de cores para comunicar o resultado.
- Bloquear mudanças na resposta após o registro daquela tentativa. Uma nova sessão pode originar uma nova tentativa da mesma questão.
- Proteger o registro contra cliques repetidos e reenvios da mesma requisição.
- Se o registro falhar, informar o erro e permitir recuperação; não exibir como salva uma resposta que não foi persistida.
- Não enviar o gabarito ao frontend antes da resposta.
- Permitir avançar para a próxima questão após o feedback.

## 7. Explicações com IA

- Guardar a explicação preparada durante a geração junto com o conteúdo da questão e copiá-la para o snapshot de novas sessões. Não enviar essa explicação nem explicações extras antes da resposta salva. Mostrar automaticamente a explicação do snapshot após acertar ou errar, sem chamada adicional à IA, inclusive quando o provedor estiver indisponível. Sessões antigas sem justificativa no snapshot continuam disponíveis com o botão sob demanda, sem substituição silenciosa pelo conteúdo atual da questão.
- Disponibilizar o botão "Explicar com IA" após a resposta.
- O botão permanece disponível quando já existe explicação pronta ou extra. Uma nova solicitação explícita pode gerar outra abordagem, usando a explicação pronta e a extra anterior como contexto, e salvar a extra mais recente separadamente. Uma falha mantém as explicações salvas e permite tentar novamente. Solicitações antigas da API sem pedido de renovação continuam reutilizando a explicação extra armazenada.
- Explicar o raciocínio da alternativa correta e comentar as demais alternativas quando pertinente.
- Usar enunciado, alternativas, gabarito e tema como contexto; oferecer exemplos simples quando úteis.
- Manter o gabarito oficial separado da explicação gerada. A IA não pode sobrescrever o gabarito automaticamente.
- Identificar a explicação como conteúdo gerado por IA e permitir reportar inconsistências.
- Fundamentar afirmações em fontes disponíveis quando necessário, sem inventar referências.
- Uma falha no serviço de IA não deve impedir a correção nem a continuidade da sessão.
- Reutilizar explicações quando a versão da questão, o gabarito e o contexto forem compatíveis. Invalidar a reutilização quando esses dados mudarem.

## 8. Histórico e desempenho

- Registrar usuário, sessão, versão da questão, alternativa escolhida, resultado e data/hora da resposta.
- Exibir totais de respostas, acertos, erros e taxa de acerto.
- Permitir consultar desempenho por tema e período, com distinção da origem das questões.
- Cada usuário só acessa suas sessões, respostas, editais e demais dados privados.

## 9. Arquitetura proposta

Começar com uma aplicação modular, com responsabilidades claras e implantação simples. Não introduzir microsserviços sem necessidade demonstrada.

### Backend

- API ASP.NET Core com controllers MVC, contratos explícitos, documentação OpenAPI e tratamento padronizado de erros.
- Organizar as camadas em pastas `Controllers`, `Application`, `Domain` e `Infrastructure`, sem dividir o backend em projetos distintos. Ver `ARQUITETURA.md` para as fronteiras e interfaces.
- Separar domínio, casos de uso e infraestrutura; organizar funcionalidades como usuários, editais, temas, questões e estudos.
- Usar injeção de dependências, programação assíncrona para I/O e cancelamento nas operações aplicáveis.
- Usar Entity Framework Core com o provedor PostgreSQL, migrations versionadas e transações nas operações que precisem de atomicidade.
- Encapsular IA, busca, extração de PDF/OCR e armazenamento em integrações substituíveis.
- Processar tarefas demoradas fora do ciclo de requisição, persistindo progresso e falhas.
- Preservar idempotência e usar tentativas de recuperação controladas nas integrações.

### Frontend

- Angular com TypeScript estrito e verificação estrita dos templates.
- Organizar pastas por funcionalidades e usar componentes pequenos, serviços tipados e rotas carregadas sob demanda quando adequado.
- Usar formulários com validação e apresentar estados de carregamento, vazio, sucesso e erro.
- Garantir navegação por teclado, rótulos acessíveis e apresentação responsiva.
- Não incluir chaves de IA, credenciais de banco ou regras de autorização apenas no cliente.

### Persistência

- PostgreSQL como banco principal para dados de negócio e relatórios.
- Tabelas estruturadas para usuários, editais/cargos, temas, vínculos edital-tema, questões e versões, alternativas, classificações questão-tema, fontes, sessões, tentativas, explicações, importações e relatos de problemas.
- Chaves estrangeiras, índices e restrições de unicidade devem complementar as validações do backend.
- Usar `JSONB` para resultados brutos de extração e metadados variáveis, sem substituir os relacionamentos centrais por documentos JSON.
- Guardar PDFs em armazenamento de arquivos; persistir no banco os metadados e a referência ao arquivo.
- Não há necessidade inicial de um banco NoSQL adicional.

## 10. Configuração local

- Configuração local do backend em `backend/appsettings.Development.json`, ignorado pelo Git. Não utilizar arquivos `.env` para a conexão.
- `Ai:Provider` define a fonte inicial (`ChatGpt` ou `ApiKey`); a preferência salva de cada usuário tem precedência. Nesta instalação local, o usuário selecionou `ChatGpt`. O callback usa HTTP loopback em `127.0.0.1` e caminho `/api/chatgpt/callback`; `ChatGpt:RedirectUri` padrão é `http://127.0.0.1:5150/api/chatgpt/callback`. Contas da aplicação continuam autenticadas pelo Identity; conectar ChatGPT vincula somente a capacidade de IA ao usuário local atual.
- Autorizações usam state de uso único, nonce, PKCE S256 e validação da assinatura, issuer, audience, expiração e identidade do ID token. Tokens e registros por conta permanecem protegidos por Data Protection em `backend/private/chatgpt`, ignorado pelo Git e excluído da imagem; no Compose, usam volume persistente separado. O host ID é estável nessa instalação. Não copiar credenciais do Codex, do navegador ou de outros aplicativos.
- Solicitações pelo plano usam exclusivamente a API Responses pública, `store: false`, `stream: true` e input em array. Campos não suportados pelo fluxo (incluindo `max_output_tokens`) são omitidos. Somente o evento terminal de conclusão confirma sucesso. A fonte, a conexão e o modelo permanecem estáveis durante cada fluxo; novos fluxos usam as preferências atuais. Limites e elegibilidade são os retornados pela OpenAI; a conexão não garante uso ilimitado ou análise bem-sucedida.
- Esforço de raciocínio configurável em `Ai:ReasoningEffort`, com padrão `high`, autorizado em 21/10/2026. O cliente envia essa opção como `reasoning.effort` na API Responses para geração, avaliação, explicação, análise e pesquisa. O modelo e o esforço são campos separados; a compatibilidade do valor depende do modelo configurado. Não altera a correção das respostas, que continua usando o gabarito persistido.
- Prazo total por chamada de IA configurável em `Ai:RequestTimeoutSeconds`, padrão 240 segundos, entre 30 e 240. O proxy espera até 270 segundos. A conexão interrompida e a desconexão da conta continuam cancelando o trabalho; o prazo da IA permanece inferior aos cinco minutos usados pelo worker para identificar tarefas interrompidas.
- Modelo versionável em `backend/appsettings.Development.example.json`, sem credenciais reais.
- Utilizar o PostgreSQL existente no contêiner `postgres`, publicado na porta `5432` (IPv4 e IPv6), e banco `estudaconcursos`. Migração para Docker Compose autorizada pelo usuário em 20/10/2026: recriar somente o contêiner de execução sobre a mesma imagem e o mesmo volume externo `postgres_data`, mantendo o contêiner anterior parado para recuperação. Não criar outro cluster nem modificar os outros bancos. A conexão da API permanece em `localhost:5432`.
- A connection string fica em `ConnectionStrings:DefaultConnection` no appsettings e é lida por `builder.Configuration.GetConnectionString("DefaultConnection")`.
- No Compose, o mesmo appsettings local é montado somente para leitura e excluído do contexto de build. A opção não secreta `Database:Host` substitui apenas o host da conexão por `host.docker.internal`, usando a porta publicada do PostgreSQL na bridge existente; execução fora dos contêineres mantém `localhost`. PDFs usam o diretório local `backend/uploads`; chaves Data Protection usam volume persistente. As portas da aplicação são publicadas apenas no loopback: frontend 4200 e API 5150.
- As credenciais solicitadas pelo usuário ficam exclusivamente no arquivo local, sem repetição na documentação.
- Usar o carregamento nativo de configuração do ASP.NET Core com `WebApplication.CreateBuilder(args)`. Configurar o ambiente `Development` no perfil local para carregar `appsettings.Development.json`, sem biblioteca dotenv.
- A criação do appsettings não provisiona o PostgreSQL nem comprova conectividade. Ver `backend/README.md`.
- Escolher e fixar versões estáveis e compatíveis das ferramentas quando a implementação começar.

## 11. Qualidade e segurança

- Aplicar autenticação e autorização no backend, incluindo verificação de propriedade dos recursos.
- Validar arquivos por tipo, tamanho e conteúdo; controlar acesso aos PDFs enviados.
- Tratar textos de editais, páginas e questões como dados não confiáveis, nunca como instruções para executar ações ou revelar segredos.
- Limitar chamadas de IA, importações e uploads por usuário; não registrar credenciais ou documentos privados desnecessariamente nos logs.
- Manter logs estruturados, identificação das operações e mensagens de erro compreensíveis.
- Usar paginação e índices orientados às consultas reais. Medir problemas antes de acrescentar cache ou outra infraestrutura.
- Testar correção, preservação de histórico, filtros, sorteio, permissões, deduplicação e criação automática de temas.
- Testar integrações de persistência com PostgreSQL e os fluxos principais do frontend, incluindo resposta e feedback.
- Automatizar build, verificações de tipos e testes relevantes no fluxo de integração contínua quando os projetos existirem.

## 12. Critérios de aceite da primeira versão

1. O usuário cria um tema e consegue encontrá-lo ao montar uma sessão.
2. Ao analisar um edital válido, temas ausentes são criados automaticamente e os existentes são reutilizados.
3. Reprocessar o edital não duplica temas nem vínculos.
4. Uma questão anterior importada mantém fonte e gabarito oficial; uma questão gerada é identificada como IA.
5. Os filtros por tema e origem são respeitados; o modo de todos os temas apresenta questões em ordem aleatória.
6. Ao escolher uma alternativa, o usuário recebe feedback após o registro no servidor, sem chamada à IA para corrigir.
7. Cliques ou reenvios repetidos não criam respostas duplicadas na mesma tentativa.
8. O botão de explicação apresenta conteúdo da IA sem alterar o gabarito.
9. A indisponibilidade da IA não bloqueia a resolução de questões já disponíveis.
10. O histórico registra a versão respondida e não muda silenciosamente após edições.
11. Um usuário não consegue ler ou alterar os dados privados de outro.
12. Credenciais locais não aparecem nos arquivos versionados ou no frontend.

## 13. Evoluções e definições pendentes

Evoluções posteriores: revisão focada em erros, repetição espaçada e sugestões avançadas de estudo baseadas no desempenho.

Definir na implementação: provedor e modelo de IA, serviço de busca, fontes iniciais de provas e gabaritos, solução de OCR, armazenamento de PDFs, mecanismo de processamento em segundo plano, autenticação e hospedagem. Essas escolhas não estão confirmadas pelo usuário e não devem ser apresentadas como integrações já existentes.

## 14. Estado da implementação inicial

Atualização de explicações preparadas (21/10/2026): a geração por tema exige justificativa didática e a revisão avalia sua coerência. Novos snapshots de treino incluem justificativa, modelo e referência do prompt; a API revela a explicação preparada somente depois de salvar a resposta. A interface a apresenta automaticamente tanto no acerto como no erro, mantendo **Explicar com IA** para outras abordagens. A explicação extra mais recente fica separada e pode ser renovada por pedido explícito; falhas preservam os textos salvos. Simulados ocultam ambos os campos até a finalização. Snapshots antigos sem justificativa não são reescritos e continuam com a opção sob demanda. Passaram 136 testes do backend (incluindo arquitetura, rotas e integração HTTP) e 23 testes do Angular; builds Linux da API/frontend concluídos e os três serviços ficaram saudáveis após a atualização local. Sem migration ou alteração do modelo de banco. A geração/explicação real no provedor não foi executada nesta verificação; os testes usam IA simulada e dados isolados.

Os registros desta seção são cronológicos; as verificações mais recentes atualizam as limitações e pendências dos registros anteriores.

Implementação iniciada em 20/10/2026. Backend ASP.NET Core 10 e Angular 21, com versões de pacotes fixadas e lockfile npm.

Disponível: Identity com cookies e CSRF; temas/subtemas e edição; importação manual de questões com gabarito confirmado; sessões aleatórias e filtros de origem; correção imediata idempotente; snapshots e histórico; painel; relatos de problemas; adaptador de IA para geração, segunda avaliação e explicação; análise de PDFs com texto e referências por página; tarefas persistidas e pesquisa de fontes permitidas.

O PostgreSQL existente chamado `postgres`, na porta 5432, foi preservado e recebeu somente o banco e as migrations do EstudaConcursos. O contêiner Alpine criado durante a preparação e sua imagem foram removidos a pedido do usuário. Não recriar essa infraestrutura.

Pendente: configurar chave e modelo de IA e verificar chamadas reais; integrar OCR; implementar conectores para importação automática de questões por banca; relatórios por tema/período; recuperação de senha e hospedagem. Pesquisa de fontes não equivale a importação automática de questões. Não apresentar essas partes como concluídas.

Verificações: build do backend e frontend; doze testes do backend (incluindo fluxo HTTP com autenticação, CSRF e isolamento, testes das 28 rotas com controllers e testes de arquitetura), dois testes do Angular para feedback e falhas de salvamento; migration aplicada e health check com status OK no PostgreSQL real. Os testes automatizados usam dados sintéticos isolados e não inserem questões fictícias no banco do usuário. O fluxo de CI foi adicionado, mas sua execução no GitHub depende do envio do repositório.

Consulte o README da raiz para execução, configuração e limitações.

Refatoração de 20/10/2026: backend com um único projeto, controllers MVC e arquitetura limpa por pastas. Persistência, Identity, arquivos, PDF e cliente HTTP de IA ficaram na infraestrutura; a aplicação depende de interfaces. Rotas, dados, conexão e SQL das migrations preservados. O EF Core confirmou ausência de mudanças no modelo. Detalhes em `ARQUITETURA.md`.

Infraestrutura de 20/10/2026: Compose para a dependência PostgreSQL existente, com imagem 18.6 Debian fixada por digest, volume externo `postgres_data`, porta 5432, health check e reinício `unless-stopped`. O usuário autorizou migrar o contêiner atual ao Compose. Credenciais permanecem no appsettings local; não há `.env`. Consulte `DOCKER.md` para operação e recuperação.

Infraestrutura de 21/10/2026: acrescentados Dockerfiles em múltiplas etapas, API com usuário sem privilégios, frontend Nginx com proxy da API e fallback das rotas Angular, health checks, persistência de PDFs e chaves e comandos PowerShell com fallback para WSL. `compose.yaml` passa a ser o nome efetivo do arquivo. Migrations continuam explícitas. O ambiente dos contêineres é Development para uso local; hospedagem pública e HTTPS continuam pendentes. Consulte `DOCKER.md` para verificações executadas.

Conta administrativa local provisionada em 21/10/2026, com hash Identity e vínculo persistido ao papel `Administrator`. Entrada por usuário ou e-mail verificada; regras do cadastro público preservadas. Passaram 15 testes do backend e 3 do Angular, incluindo as validações da entrada/cadastro. Imagens reconstruídas e serviços saudáveis. Papel administrativo não altera o isolamento dos dados nem acrescenta painel administrativo.

Configuração de IA de 21/10/2026: implementado `Ai:ReasoningEffort` com padrão `high` e envio em `reasoning.effort`. Modelo local selecionado pelo usuário: `gpt-6.1-sol`. Passaram 18 testes do backend, incluindo requisições HTTP simuladas para esforço padrão, alteração de esforço e pesquisa. Nenhuma chamada real à OpenAI foi feita nesta alteração; a disponibilidade do modelo e o funcionamento com a conta configurada continuam sem verificação externa.

Diagnóstico de falhas de 21/10/2026: incluídos resumo da causa, detalhes sanitizados nas tarefas e opção de consulta no painel Seus processamentos. Passaram 31 testes do backend (incluindo erros do provedor, proteção de segredos, persistência, isolamento e nova tentativa) e 5 do Angular. Builds Linux e atualização dos contêineres concluídos com health checks saudáveis. Uma requisição técnica mínima, sem enviar o edital, retornou HTTP 429 com `credit_balance_exhausted` / `insufficient_quota`; isso confirma a recusa por falta de créditos, sem comprovar uma análise bem-sucedida do documento. O edital não foi reenviado nesta verificação. Falhas antigas não têm diagnóstico retroativo.

Conexão ChatGPT de 21/10/2026: implementada a página autenticada `/ia` com autorização oficial, seleção de conta/modelo, atualização do catálogo e desconexão. A API key continua sendo uma opção explícita com cobrança separada; não há troca automática de fonte. Passaram 49 testes do backend, incluindo arquitetura, rotas, integração local, assinatura dos tokens, PKCE, isolamento, renovação e streaming simulado, e 7 testes do Angular. Builds Linux e atualização dos contêineres concluídos, com os três serviços saudáveis e o PostgreSQL preservado. Os metadados públicos de descoberta OpenID da OpenAI foram consultados. A verificação HTTP autenticada após a atualização não foi executada por falta de permissão para o comando. Autorização real da conta, elegibilidade do plano, catálogo de modelos da conta e análise real do edital permanecem pendentes do login e consentimento do usuário; os testes simulados não comprovam essas integrações externas.

Correção e validação real de 21/10/2026: o leitor Responses passou a preservar texto e recusas dos eventos incrementais e a combinar snapshots sem duplicação, aguardando `response.completed` antes de interpretar o resultado. Corrigida a falha `empty_response` observada com HTTP 200 no ChatGPT. A análise agora solicita nomes de até 150 caracteres e rejeita nomes inválidos antes da persistência, preservando itens válidos como resultado parcial. O prazo por chamada passou de dois para quatro minutos, configurável em `Ai:RequestTimeoutSeconds`, com proxy compatível. Passaram 67 testes do backend, incluindo arquitetura, rotas, integração local, streaming fragmentado/interrompido, rejeição de nomes e reanálise sem duplicação. Builds Linux e atualização da API/frontend concluídos com health checks saudáveis; PostgreSQL preservado, sem nova migration. A verificação real pelo plano ChatGPT, com `gpt-6.1-sol` e raciocínio `high`, concluiu o reprocessamento do PDF `gcm_paulinia.pdf`: 100 vínculos de temas persistidos, 100 IDs distintos, nenhuma rejeição e nenhum erro no processamento mais recente. Isso confirma a integração para esse arquivo e essa conta; a falha anterior permanece no histórico. A chamada por API key continua sem sucesso confirmado, conforme o diagnóstico de créditos registrado anteriormente. Removida uma chave encontrada no arquivo de exemplo de configuração, substituindo-a por um marcador; credenciais devem permanecer no appsettings privado.

Organização por concurso de 21/10/2026: implementados filtros e vínculos de concurso em temas, questões, sessões, painel, histórico e tarefas; pesquisa após análise e geração para todos os temas com lote/tarefas persistidas e repetição por tema. Incluídas fontes consultáveis e importação limitada a prova e gabarito definitivo verificáveis, preservando origem e gabarito. Passaram 90 testes do backend, incluindo arquitetura, rotas, cookies/CSRF, isolamento de concursos/usuários, lotes, recuperação, persistência de questões verificadas, recusa de evidências conflitantes, proteção de destinos de rede e preservação da correção, e 10 testes do Angular. As migrations foram geradas e a ausência de mudanças pendentes no modelo foi confirmada. Backup local do banco criado e catálogo validado em `artifacts/contest-migration/20261021-125434/before-contests.dump`. A execução transacional de teste foi revertida depois de conferir a preservação dos registros e vínculos; em seguida as migrations foram aplicadas e os contêineres atualizados. Os 100 temas do edital atual foram copiados e vinculados ao seu concurso, mantendo os 100 registros anteriores no acervo legado. API real confirmou 100 temas no concurso e no painel, três fontes salvas, 401 para fontes sem autenticação, 400 para quantidade inválida na geração em lote e readiness 200.

Pesquisa externa desta alteração: uma solicitação real pelo plano ChatGPT em `gpt-6.1-sol`, para Língua Portuguesa e Fundação VUNESP, encontrou três fontes, mas retornou resultado parcial sem questões com prova/gabarito definitivo confirmados; nenhuma questão anterior foi importada por essa verificação. O domínio da banca foi conferido na [página oficial da VUNESP](https://www.vunesp.com.br/PMPA2504). Geração de todos os temas, busca integral dos 100 temas e importação de questão anterior com documentos reais não foram executadas nesta validação; seus contratos e regras foram testados com dados sintéticos isolados. O concurso já existente permite iniciar a busca integral pelo botão Buscar questões por tema. Não apresentar a existência das fontes como importação concluída.

Correção visual de 21/10/2026: o seletor compartilhado de concurso passou a usar cartão em grid e espaçamento próprio; o rótulo inline anterior fragmentava o fundo e sobrepunha textos em Meus temas. Ajustados os limites das colunas e a quebra dos nomes longos, preservando o botão Editar. Build de produção e 10 testes do Angular passaram; somente o frontend foi reconstruído e ficou saudável. A tela real com os 100 temas e a busca por um nome longo foram conferidas no navegador desktop. Captura em `artifacts/ui/meus-temas-corrigido.png`; viewport móvel não verificado nesta correção.

## 15. Simulados e geração paralela — 21/10/2026

### Comportamento confirmado

- A aba **Simulados** pertence ao concurso selecionado. Conforme o ajuste solicitado em 21/10/2026, clicar em **Gerar novo simulado com IA** deve iniciar a criação da prova completa, sem exigir configuração manual prévia. Na primeira geração, `PrepareSimulation` extrai do PDF do cargo a quantidade de questões, duração, disciplinas, pesos e evidências e transforma o mesmo lote em `GenerateSimulation`, com as tarefas das questões. Nas próximas solicitações, reutilizar somente a distribuição salva e criar perguntas, alternativas, gabarito e explicações novos. A edição do plano permanece opcional.
- Quantidades/pesos sem evidência literal confirmada ficam zerados. Se o plano extraído não for válido, registrar falha compreensível com o plano disponível para completar os dados, sem inventar uma prova. Temas vêm exclusivamente do concurso. Na edição manual, conferir e confirmar o plano e a pontuação antes de enviar. Limites: 1 a 300 questões, até 40 disciplinas, alternativas de múltipla escolha e uma resposta correta; duração de até 1.440 minutos ou zero para sem cronômetro. A soma das quantidades por disciplina deve ser igual ao total e os pesos devem ser positivos.
- A geração cria um lote persistido com partes de até cinco questões, cada uma atribuída a um intervalo exclusivo de uma disciplina. Dois workers processam partes diferentes simultaneamente por padrão; uma chamada gera e outra resolve/revisa independentemente cada questão. Questões ambíguas, com gabarito divergente ou estrutura inválida fazem a parte falhar. Partes concluídas são preservadas nas novas tentativas.
- Cada solicitação aceita cria um lote de simulado independente, inclusive quando já há um ativo para o mesmo concurso; não reutilizar o lote ou a prova anterior. Simulados não usam o limite de três lotes ativos dos outros processamentos; o limite HTTP de solicitações de IA e a concorrência limitada dos workers continuam em vigor. A migration `IndependentSimulationProofs` retira somente os simulados da unicidade de lote ativo por concurso, preservando a proteção da pesquisa e geração por tema.
- Somente disponibilizar a prova quando todas as partes estiverem completas e a quantidade corresponder ao plano. Comparar com todos os snapshots dos simulados anteriores do mesmo usuário/concurso e rejeitar enunciados normalizados ou conjuntos completos de alternativas repetidos, inclusive com ordem alterada. Rejeitar também enunciados repetidos entre partes. A geração/revisão recebe exemplos anteriores dos temas, com contexto de até 32 mil caracteres, para evitar paráfrases e cenários equivalentes; essa avaliação semântica é limitada e não garante detectar toda equivalência. Não exigir que palavras ou alternativas isoladas nunca reapareçam em outro contexto.
- Na publicação, serializar a conferência final por usuário/concurso com a linha do edital dentro da transação curta do lote. Isso impede publicar perguntas/conjuntos de respostas repetidos por gerações simultâneas. Regenerar automaticamente partes inválidas/repetidas até três tentativas e preservar as partes válidas; se a IA não produzir conteúdo aprovado, manter falha visível e não liberar prova incompleta. Falhas de autorização/cota continuam seguindo o tratamento anterior, sem fallback de cobrança.
- Os snapshots exclusivos do simulado preservam alternativas, gabarito, justificativa, modelo, versão do prompt, concurso e temas, sem publicar questões no banco de treino nem misturá-las com questões anteriores. Sessão e conclusão do lote são salvas na mesma transação, com unicidade por lote para impedir publicação duplicada.
- O tempo começa somente ao clicar em **Iniciar simulado** e continua ao sair/recarregar a página. Respostas são definitivas e idempotentes, corrigidas pelo gabarito persistido, sem chamada de IA. A reserva da linha da sessão serializa resposta e finalização. Ao atingir a duração, o backend recusa respostas novas e finaliza no próximo acesso; a interface acompanha esse estado.
- Antes da finalização, esconder gabarito, acertos, nota e explicações, inclusive nas rotas antigas de estudo, explicação, relatórios e nos resultados públicos das tarefas filhas. Os relatórios de treino não incluem simulados; o histórico e os resultados dos simulados ficam na própria aba.
- A lista deve manter todas as provas completas, sem o limite anterior de 50 registros, com status **Pendente para fazer** (`Pending`) ou **Finalizado** (`Finished`) e filtros por status. Provas iniciadas permanecem pendentes até finalizar; provas cujo prazo expirou são finalizadas também ao consultar a lista. Novas gerações não alteram nem removem as provas e resultados anteriores. Provas em geração/falhas permanecem identificadas no painel de processamentos; não apresentá-las como prontas para responder.
- Ao finalizar, apresentar nota de 0 a 100 pela soma dos pesos dos acertos dividida pela soma dos pesos de todas as questões. Erros e questões em branco valem zero. Mostrar pontos, acertos, brancos, aproveitamento e feedback por disciplina, além do gabarito e das explicações geradas e revisadas anteriormente. A nota não declara aprovação no concurso.
- A modalidade inicial não calcula penalização por erro, critérios eliminatórios especiais, mínimos por disciplina nem etapas discursivas. A extração sinaliza lacunas e regras especiais em observações; o usuário confirma a pontuação ponderada simples antes de gerar. Não afirmar que um plano incompleto é uma reprodução exata de todos os critérios do edital.
- A geração comum por tema passa a persistir o conjunto recebido, o modelo original e o índice das questões já avaliadas em checkpoint privado. A questão e o avanço do checkpoint são confirmados juntos; uma falha posterior retoma do ponto salvo, preservando questões já criadas e a autoria do modelo original, mesmo se o usuário trocar a preferência antes da revisão restante. Não armazenar credenciais no checkpoint nem enviá-lo ao Angular.

### Verificações e limites

Passaram 107 testes do backend, incluindo arquitetura, rotas, integração HTTP com cookies/CSRF, isolamento, nota ponderada, prazo, respostas idempotentes, proteção do gabarito nas rotas antigas e tarefas, partes exclusivas, preservação de partes concluídas, checkpoints e rejeição de commit com reserva antiga. Passaram 13 testes do Angular, incluindo resposta pendente, falha de salvamento e resultado apenas após finalizar. Migration `SimulationsAndParallelJobs` gerada e modelo sem alterações pendentes confirmado. Chamadas de IA desses testes são simuladas; extração e geração reais de um novo simulado ainda não foram verificadas. Não há medição de ganho real de velocidade nem garantia de ausência de erros factuais da IA.

Atualização local concluída: backup em `artifacts/simulation-migration/before-simulations.dump`, com catálogo validado; migration aplicada ao banco do projeto e imagens Linux da API/Angular reconstruídas. PostgreSQL permaneceu no mesmo contêiner e volume, sem alteração dos demais bancos. As contagens antes/depois permaneceram em 1 usuário, 1 edital, 200 temas, 149 questões, 1 sessão e 10 itens de estudo. API/frontend/PostgreSQL saudáveis; readiness direto e pelo proxy retornou 200, `/simulados` retornou 200 e a API de simulados sem autenticação retornou 401. O fluxo autenticado de simulado foi conferido nos testes HTTP com SQLite, sem inserir dados de teste no banco real. A interface autenticada em navegador e a geração externa real permanecem sem validação manual nesta alteração.

Ajuste de provas independentes: passaram 116 testes do backend e 16 do Angular. Incluem geração com um clique sem plano, recuperação de dados incompletos, solicitações HTTP criando lotes distintos, oito provas simultaneamente na fila, histórico com 55 provas, status/filtros, restauração da distribuição, rejeição de perguntas/conjuntos de respostas anteriores e reconferência na publicação de duas gerações concorrentes. Migration `IndependentSimulationProofs` gerada e modelo sem alterações pendentes confirmado. IA dos testes é simulada; novas chamadas reais e inspeção visual autenticada não foram executadas nessa validação.

Esse ajuste foi publicado na instalação local após o backup `artifacts/simulation-migration/before-independent-proofs.dump`, com catálogo conferido. Migration aplicada; builds Linux da API e Angular concluídos e os três serviços saudáveis, preservando o PostgreSQL existente. Readiness direto/pelo proxy e `/simulados` retornaram 200; a nova rota de distribuição sem autenticação retornou 401. Não foram cadastrados dados sintéticos no banco real.

## 16. Feedback visual dos botões — 21/10/2026

- Botões e links com aparência de botão recebem efeito de pressão e pulso curto ao clicar, inclusive na ativação por teclado. A diretiva compartilhada atua na raiz do Angular e não altera a ação executada.
- Ações de simulados, questões, editais, temas, estudo, autenticação, conexão de IA, paginação e processamentos expõem carregamento pelo `aria-busy` do botão correspondente. O indicador gira durante a solicitação; os textos descrevem o andamento quando aplicável, como “Solicitando nova prova…”, “Salvando resposta…” e “Atualizando…”. A confirmação continua condicionada à persistência/resposta do servidor.
- A ação em andamento bloqueia reenvios; o estado é limpo também em caso de erro. A extração, a geração e os demais processamentos em segundo plano continuam acompanhados pelo painel, sem manter o botão bloqueado durante toda a execução do worker. Atualizações periódicas não simulam cliques nem acionam os indicadores dos botões de atualização manual.
- Com `prefers-reduced-motion: reduce`, desabilitar o pulso, a rotação e os deslocamentos; manter texto de andamento, indicador estático e estados de foco/seleção.
- Build de produção e 16 testes do Angular passaram, incluindo a apresentação imediata do estado de geração/resposta pendente, ausência de confirmação antecipada, bloqueio de reenvio e limpeza do indicador após falha. Backend e banco não foram alterados nesta mudança, sem novas migrations. A tela real autenticada de Simulados e seus filtros/atualização foram consultados no navegador; captura estática em `artifacts/ui/feedback-botoes.png`. A animação transitória não foi registrada em vídeo nem verificada quadro a quadro. A atualização é exclusiva do frontend local.

## 17. Nova tentativa manual de tarefas com falha — 21/10/2026

- O botão **Tentar novamente** fica visível em toda tarefa com estado `Failed`, sem corte pelo número de execuções. Lotes com falhas exibem **Tentar novamente tarefas com falha** no próprio cartão, sem exigir abrir os detalhes, inclusive quando outras partes ainda estão em processamento. Nos detalhes, cada parte com falha mantém seu botão individual.
- A solicitação manual reenfileira apenas tarefas com falha, limpa o erro/diagnóstico anterior, preserva o checkpoint privado e o total de execuções e atualiza imediatamente o resumo do lote. Partes concluídas, parciais já concluídas e partes em andamento não são refeitas. O número de execuções aumenta quando o worker reserva de fato a tarefa. As tentativas automáticas continuam limitadas pelo total de três execuções; novas execuções manuais além desse total exigem um novo clique após a falha.
- A nova tentativa troca a chave de reserva, impedindo commits por execuções/requisições antigas. Reenvios em tarefa já enfileirada, em execução ou concluída retornam conflito; conflitos de concorrência também retornam 409 compreensível. As permissões e o CSRF existentes permanecem. A confirmação de agendamento aparece somente depois da resposta do servidor, com indicador no botão enquanto aguarda.
- A consulta dos processamentos inclui todos os lotes/tarefas principais ativos, falhos ou parciais, além dos 20 mais recentes. Uma falha antiga não some do painel só porque houve novos processamentos concluídos.
- Validação automatizada inclui nova tentativa após sete execuções, reenvios concorrentes, isolamento/CSRF, retomada de lote ativo e preservação de partes/checkpoints. Não há mudança de modelo nem nova migration. A validação usa banco isolado e não dispara nova tentativa dos processamentos reais do usuário.
- Passaram 128 testes do backend, incluindo arquitetura/rotas/integração HTTP, e 19 testes do Angular. Builds Linux da API/frontend concluídos e os três serviços permaneceram saudáveis após a atualização, com o mesmo PostgreSQL. O EF confirmou ausência de mudanças no modelo. A tela autenticada real confirmou o botão **Tentar novamente tarefas com falha** no lote de simulado parcial com uma tarefa falha, sem clicar para reprocessar; captura em `artifacts/ui/tentar-novamente.png`. O reprocessamento real com IA não foi iniciado por essa verificação.

## 18. Busca de questões por tema — 22/10/2026

- **Buscar provas** passou a **Buscar questões**, com seleção individual ou **Buscar para todos os temas deste concurso**, meta padrão/mínima de 10 e opções até 50 por tema. O total solicitado é mostrado antes do envio; a quantidade de geração autoral permanece independente. Os lotes de pesquisa aparecem também no painel do banco de questões.
- A pesquisa procura questões relacionadas especificamente ao tema e amplia a busca para outras provas/cargos/anos da mesma banca em rodadas limitadas. Só adiciona questões com prova e gabarito definitivo verificados. Repetições não completam a meta. Resultado com menos questões fica parcial, com quantidade encontrada e faltante. Uma candidata rejeitada pode ser aceita depois quando surgir evidência válida; isso não altera gabaritos de registros já existentes.
- Checkpoint privado preserva questões confirmadas, a rodada e o primeiro índice ainda não salvo. A persistência de cada questão é atômica com seu avanço; falhas entre rodadas ou durante a conferência retomam sem duplicar questões nem contar novamente as já aceitas. Nenhum gabarito desse checkpoint é enviado ao frontend.
- Passaram **150 testes do backend**, incluindo arquitetura, rotas, integração HTTP com autenticação/CSRF, isolamento por usuário/concurso, metas de 10/15/50, continuação da busca, deduplicação, resultado parcial e retomada após interrupções. Passaram **27 testes do Angular**, incluindo envio individual/em lote, total visível, mínimo de 10, validação do tema, quantidades independentes, bloqueio de reenvio, falha de agendamento e painel de resultados por tema. Build de produção do Angular e builds Linux da API/frontend concluídos. O EF confirmou ausência de mudanças no modelo; nenhuma migration foi aplicada.
- API e frontend atualizados no Compose com `--no-deps`, mantendo o PostgreSQL existente saudável e sem recriá-lo. Readiness direto e pelo proxy, rota `/questoes` e arquivo do frontend com a nova opção responderam 200. Não foram inseridos dados sintéticos no banco real nem iniciada pesquisa externa nesta validação. A sessão de navegador disponível estava desconectada; a inspeção manual da tela autenticada não foi realizada. Os testes de pesquisa usam IA e documentos sintéticos isolados; encontrar dez questões reais para cada tema continua dependendo das fontes disponíveis e não foi comprovado por chamadas externas.

## 19. Filtro de banca na pesquisa — 22/10/2026

- O campo **Filtro de banca** permite informar VUNESP ou outra banca, tanto para um tema quanto para todos. Em branco, mantém a banca do edital. Oferece sugestões de VUNESP, FGV, FCC e Cebraspe; outras bancas dependem de fontes configuradas. O filtro é independente da banca de importação/referência de geração e é limpo ao trocar de concurso.
- A banca efetiva fica salva na solicitação e em todas as tarefas do lote, permanecendo estável ao reprocessar ou editar o edital. A busca e a conferência rejeitam bancas diferentes, com equivalência somente entre aliases explícitos conhecidos. O resultado informa a banca usada. Não sobrescrever a banca do concurso nem metadados das questões anteriores; uma questão idêntica cadastrada sob outra banca gera rejeição e não completa a meta ou recebe novos vínculos pela pesquisa filtrada.
- Não reutilizar silenciosamente um lote ativo com outra banca ou quantidade: devolver conflito compreensível e manter o lote anterior. Não há alteração de rotas ou migration; chamadas antigas sem `BoardFilter` continuam com o padrão do edital.
- Passaram **161 testes do backend**, incluindo arquitetura, rotas, integração HTTP com filtro individual/em lote, autenticação/CSRF, isolamento, preservação do concurso, banca persistida, rejeição de outras bancas, aliases, fontes e conflitos de lotes. Passaram **29 testes do Angular**, incluindo digitação de VUNESP, envio do filtro nos dois modos e separação da banca de geração. Build Angular e builds Linux da API/frontend concluídos. EF confirmou ausência de alteração no modelo.
- API/frontend locais atualizados e saudáveis, com PostgreSQL existente preservado. Readiness direto/pelo proxy, `/questoes` e arquivo publicado contendo **Filtro de banca** e VUNESP retornaram 200. Nenhuma busca externa real foi iniciada, nem dados sintéticos inseridos no banco real. As páginas oficiais das bancas foram consultadas para conferir os domínios; isso não equivale a validar a importação de questões reais. A tela autenticada não foi inspecionada manualmente nesta mudança.

## 20. Espera da busca atrás de lotes de geração — 22/10/2026

- Diagnóstico no banco real: as 100 pesquisas VUNESP do lote solicitado às 11:35 (Australia/Perth) permaneciam sem nenhuma execução, enquanto os dois workers atendiam tarefas de geração mais antigas. A ordenação global somente por criação fazia o lote antigo ocupar as vagas até esgotar suas partes. A API saudável não comprovava o início da pesquisa; os logs de chamadas de IA pertenciam à geração.
- Corrigida a distribuição: priorizar grupos com menos tarefas em execução e, em empate, com atividade mais antiga; manter ordem de criação/ID dentro do grupo. Grupos são o lote pai ou a própria tarefa independente. A reserva atômica, checkpoints e limites de concorrência permanecem. Com um worker, alternar entre grupos por sua última atividade. Não garantir prazo nem reservar uma vaga exclusiva por tipo.
- O painel e os resultados de lotes acrescentam contagens de tarefas na fila e em execução; se todas as partes pendentes estiverem na fila, explicar que aguardam um processador. O resumo continua distinguindo concluídas/parciais e falhas.
- Parada normal do processo devolve a tarefa da reserva atual à fila, mantendo progresso confirmado e tentativas; não alterar reserva substituída, trabalho concluído nem pais convertidos em lote. Paradas abruptas mantêm a recuperação por expiração anterior. Na atualização desta correção, a versão anterior não possuía essa devolução: duas gerações interrompidas foram reenfileiradas por IDs/reservas antigos específicos, preservando checkpoints nos índices 2 e 1 e seus contadores de execução. Script local em `artifacts/recover-interrupted-generation.sql`.
- O heartbeat atualiza os resumos enquanto todas as vagas estão ocupadas, sem aguardar o término da tarefa; falhas desse resumo não cancelam a tarefa nem a renovação da reserva. Corrigida também a interrupção de lote por limite do plano: o código `subscription_sharing_usage_limit_exceeded` bloqueia novas chamadas das irmãs na fila mesmo quando o stream foi aceito com HTTP 200. A proteção considera também outros códigos de cota/créditos/rate limit, mantém checkpoints/tentativas e depende de nova tentativa manual após resolver o impedimento. Não trocar fonte de cobrança.
- Passaram **171 testes do backend**, incluindo arquitetura, rotas, integração HTTP, reprodução de uma busca nova atrás de 100 gerações antigas, alternância com um worker, exclusão de pais, contagens, recuperação por reserva na parada e interrupção de irmãs na fila por erro de uso recebido em HTTP 200, sem alterar partes em execução/prontas ou outro lote. Passaram **30 testes do Angular**, incluindo a distinção entre fila/execução. Build de produção e builds Linux da API/frontend concluídos; EF confirmou ausência de mudanças no modelo. PostgreSQL e seus dados/volume preservados, sem migration.
- Validação no PostgreSQL real após atualizar: o mesmo lote passou de **100 na fila / 0 em execução** para **98 na fila / 2 em execução**. Ao encerrar, ficou com **2 pesquisas parciais e 98 com falha, nenhuma na fila ou em execução**. As duas parciais, dos temas Abordagem e Abuso de autoridade, guardaram sete fontes cada, mas retornaram zero questões verificadas após três rodadas. As demais registraram `subscription_sharing_usage_limit_exceeded`; 27 foram interrompidas antes de fazer uma chamada. Nenhuma questão anterior foi importada por essa execução. A conta/provedor precisa liberar uso para repetir as falhas; localizar fontes não comprova o funcionamento da importação, que permanece sem validação real bem-sucedida. O painel permite consultar os diagnósticos e tentar novamente as falhas. Serviços locais saudáveis após a correção; nenhuma chave ou conta alternativa foi utilizada.

## 21. Pausar, retomar e cancelar buscas — 22/10/2026

- Em **Seus processamentos**, oferecer **Pausar busca**, **Retomar busca** e **Cancelar busca** para uma pesquisa individual e para o lote de todos os temas. Nos detalhes, permitir controlar um tema enquanto os demais continuam. As ações possuem indicador de carregamento, bloqueio de reenvio e confirmação somente após o servidor salvar o estado.
- Pausar partes na fila/em execução, preservando questões, fontes, checkpoint e tentativas. Retomar somente as partes pausadas, com o filtro de banca e meta persistidos, sem refazer partes concluídas/parciais, canceladas ou com falha. Retomar exige IA disponível e respeita o limite de processamentos ativos para uma busca principal que estava pausada. Pausar/cancelar continuam disponíveis sem conexão de IA.
- Cancelar é definitivo para esse processamento, preservando o histórico e os dados já salvos. No lote, cancelar partes na fila/em execução/pausadas/com falha e preservar as concluídas/parciais; o pai fica cancelado. Uma busca com falha ou lote parcial com falhas também pode ser cancelado para impedir futuras tentativas. Concluídas não recebem esses controles. Para buscar novamente após cancelar, criar outra solicitação.
- Não permitir que retry ou retomada de um tema contorne pausa/cancelamento do lote. Retomar temas de um lote pausado exige retomar o lote. Uma pesquisa pausada bloqueia uma nova pesquisa duplicada do concurso até retomar ou cancelar. Pausa/cancelamento repetidos são idempotentes quando o estado solicitado já está salvo.
- Rotacionar as reservas ao controlar a busca e confirmar pai/partes na mesma gravação. Resultados de um worker antigo não podem ser publicados depois da pausa/cancelamento, incluindo a questão e seu checkpoint. Uma conclusão/parcial/falha concorrente também troca sua reserva para não ser sobrescrita por um comando antigo. O cancelamento cooperativo da chamada em andamento ocorre pela verificação de reserva, em até 20 segundos; o conteúdo ainda não confirmado pode precisar ser solicitado novamente ao retomar. Não prometer desfazer consumo já ocorrido no provedor.
- Estados novos: `Paused=5` e `Cancelled=6`, sem renumerar os existentes. Resumos acrescentam contagens de pausadas/canceladas. Novas rotas `/api/jobs/{id}/pause`, `/resume`, `/cancel`, todas autenticadas com CSRF e propriedade. Não há migration ou exclusão de dados.
- Passaram **183 testes do backend**, incluindo arquitetura, rotas, integração HTTP, autenticação/CSRF, isolamento, controle individual/em lote, preservação de partes e checkpoints, bloqueio de retry, exclusão da fila, rollback de publicação tardia, conflitos de conclusão e retomada concorrente com cancelamento. Passaram **34 testes do Angular**, incluindo os botões, estados, confirmação após o servidor, bloqueio de cliques repetidos, recuperação de erro e controle de tema em lote pausado. Build de produção concluído e EF confirmou ausência de mudanças no modelo. Testes usam banco isolado e não pausam/cancelam os processamentos reais nem fazem chamadas de IA.
- API/frontend locais atualizados com builds Linux e health checks saudáveis, preservando o PostgreSQL existente sem migrations. Readiness direto/pelo proxy, `/questoes` e o arquivo publicado com os três controles retornaram 200. Os controles autenticados foram verificados nos testes HTTP isolados; não foram acionados sobre as buscas reais do usuário nem verificados manualmente em tela autenticada nesta mudança. A importação externa e o limite do provedor permanecem com as limitações registradas na seção anterior.


## 22. Origem das questões e clareza dos resultados — 22/10/2026

- Decisão confirmada: preservar a origem gravada. Pesquisa e importação verificadas usam `PreviousExam` e a etiqueta **Concurso anterior**; geração autoral usa `AiGenerated` e **Gerada por IA**. A IA localizar uma fonte não transforma a autoria da questão. Um componente compartilhado exibe as duas origens no banco, no treino e nos simulados; origem inesperada recebe uma etiqueta neutra.
- A busca apresenta um resumo com banca efetiva, número de temas e meta de questões. O painel **Atividade e resultados** diferencia tarefas/temas processados, questões verificadas salvas e fontes localizadas. Fontes e diagnósticos ficam em seções expansíveis. Detalhes do lote têm filtros de todas/falhas e parciais/em andamento e pausadas, com dez tarefas por vez e opção de mostrar mais.
- Manter pausa, retomada, cancelamento e nova tentativa, sem confirmação otimista. Reduzir mensagens repetidas e destacar estados por texto e cor. Uma fonte não é contabilizada como questão importada.

## 23. Biblioteca de temas com IA — 22/10/2026

- Módulo solicitado e aprovado nesta conversa, acessível em **Biblioteca de temas** (`/biblioteca`). Permite filtrar os temas do concurso/acervo selecionado, escolher qualquer tema e preparar ou atualizar seu material individualmente com a IA configurada na conta.
- Conteúdo estruturado: visão geral, três a oito conceitos com explicações e exemplos, pontos de revisão, erros comuns e links úteis sugeridos pela IA. A geração pede pesquisa web e prioriza fontes oficiais, educacionais e documentação primária; os links são sugestões, sem alegação de verificação humana ou disponibilidade garantida. Rejeitar links sem HTTPS, com credenciais, endereços IP, destinos locais explícitos e portas diferentes de 443. Exibir o conteúdo como texto, nunca HTML recebido do provedor.
- A solicitação entra na fila persistida como `GenerateTopicGuide`, usando autenticação, CSRF, limite de solicitações, concorrência, tratamento de falhas e conexão de IA já existentes. Solicitação sequencial duplicada enquanto o mesmo tema está na fila/em execução reutiliza a tarefa. A tela bloqueia cliques repetidos e confirma somente após o servidor responder.
- O material concluído é persistido no resultado da tarefa com tema, data, modelo e versão do prompt. Consulta própria por usuário/concurso recupera o último material concluído de cada tema, mesmo fora dos vinte jobs recentes. Uma atualização ou falha mantém a versão anterior disponível; versões anteriores permanecem armazenadas. O painel de tarefas recebe somente o resumo, sem repetir todo o documento. Consultar material pronto independe de a IA estar conectada.
- Não há geração automática de todos os temas nem disparo real de IA nesta implantação. O usuário escolhe o tema e solicita sua preparação. Encontrar links e gerar conteúdo dependem das capacidades e limites do provedor configurado; não há mudança automática de cobrança.

## 24. Refazer simulados e revisão das respostas — 22/10/2026

- Decisão confirmada: **Refazer simulado** repete as mesmas questões em uma nova tentativa, mantendo o plano, pesos, duração e snapshots originais. A tentativa anterior, respostas, nota e explicações permanecem no histórico. Não gera novas questões nem chama IA.
- Somente simulados finalizados podem ser refeitos. A cópia recebe novos IDs de sessão/itens e respostas, correção, início e fim vazios. O cronômetro começa apenas ao clicar em Iniciar. Gabaritos e explicações continuam ocultos até finalizar a nova tentativa; correção usa o snapshot persistido. Endpoint autenticado/CSRF `POST /api/simulations/{id}/retake`.
- Após finalizar, os botões numerados do gabarito ficam **azuis nos acertos**, **vermelhos nos erros** e **cinza nas questões em branco**. Durante a prova não revelam a correção. Legenda, descrição acessível e indicador de seleção complementam a cor.
- A revisão apresenta resultado da questão, alternativa marcada, gabarito e explicação com títulos, parágrafos e listas. Conteúdo da explicação é interpolado como texto, sem executar HTML.
- Validação executada: **188 testes de backend** (incluindo arquitetura, rotas e integração HTTP) e **43 testes Angular** passaram. Cobrem origem, fontes versus questões, persistência e isolamento dos materiais, atualização com falha, autenticação/CSRF, cópia de snapshots, preservação da tentativa antiga, reinício e ocultação dos gabaritos, cores/estados acessíveis e conteúdo externo como texto. O EF confirmou modelo sem alterações pendentes; não há migration.
- Revisão visual feita em prévia local isolada com dados demonstrativos e a interface real compilada. Nenhum dado sintético foi inserido no banco do usuário. IA externa e conteúdo real do novo módulo não foram validados por chamadas ao provedor nesta alteração; o limite de uso anteriormente constatado não é contornado por estes recursos.

- Atualização local concluída com builds Linux da API/frontend. Os dois serviços e o mesmo contêiner PostgreSQL estão saudáveis; readiness direto e pelo proxy e `/biblioteca` retornaram 200. A consulta protegida de materiais sem autenticação retornou 401. Sem migrations e sem alterações nos dados do usuário nesta validação.


## 25. Fontes padrão da Biblioteca e preparação de todos os temas — 22/10/2026

- Solicitação confirmada: corrigir o erro “Configure Ai:AllowedSourceDomains com as fontes permitidas para pesquisa.” no material por tema. A Biblioteca passa explicitamente fontes institucionais padrão (`gov.br`, `edu.br`, `leg.br`, `jus.br`, `usp.br`, `unicamp.br`, `univesp.br`) quando a lista global está vazia. Quando a configuração global tem fontes, ela continua prevalecendo. O adaptador mantém a exigência de pesquisa restrita e os demais módulos não recebem pesquisa irrestrita. Não há alteração de credenciais nem do appsettings privado.
- Nova opção **Preparar todos os temas com IA**, com quantidade de temas visível e geração individual mantida. Aplica-se ao concurso selecionado. A solicitação cria um lote `GenerateTopicGuides` com uma tarefa `GenerateTopicGuide` por tema, incluindo os que já têm material para atualização. Temas já sendo preparados individualmente não recebem outra tarefa. Reenvio durante lote ativo reutiliza o mesmo lote. No acervo legado, permanece a preparação individual; a tela orienta selecionar um concurso para preparar todos.
- O lote compartilha workers e contadores existentes, preserva versões anteriores, mostra progresso por tema e permite repetir apenas falhas. O pai não é executado como uma tarefa de IA nem expira como chamada interrompida. Falhas globais de limite continuam interrompendo partes na fila, sem mudar a fonte de cobrança.
- Migration `TopicGuideBatches` amplia somente o índice de lotes ativos para incluir o novo tipo 10, sem renumerar enums nem alterar tabelas ou conteúdo. Isso impede lotes ativos duplicados do mesmo usuário/concurso mesmo em solicitações concorrentes. A migration foi aplicada após backup local `artifacts/guide-batches/before-guide-batches.dump`, com catálogo conferido; PostgreSQL e demais bancos preservados.
- Passaram **192 testes de backend**, incluindo arquitetura, rotas, integração HTTP, autenticação/CSRF, isolamento, seleção de todos os temas, reenvio, unicidade do lote, exclusão do pai da fila e nova tentativa apenas das falhas. O teste da correção usa o adaptador OpenAiClient real com HTTP simulado e verifica a lista enviada à ferramenta de pesquisa tanto vazia quanto configurada. Passaram **45 testes Angular** e build de produção. Chamadas reais ao provedor não fazem parte desses testes.

- Instalação local atualizada: builds Linux concluídos, backend/frontend saudáveis, readiness direto e pelo proxy e `/biblioteca` em 200. Conferida a nova opção no navegador com dados fictícios isolados, incluindo confirmação, bloqueio de reenvio e resumo do lote com três temas; captura em `artifacts/guide-batches/all-themes-preview.png`. A prévia foi encerrada, sem inserir dados sintéticos ou iniciar um lote real.


## 26. Configurações locais fora do Git — 23/10/2026

- Solicitação confirmada: ignorar arquivos com configuração de ambiente e credenciais. O `.gitignore` cobre `.env`, `.env.*` e `appsettings*.json` em qualquer diretório, incluindo Development, Production e configurações locais adicionais.
- Preservar no versionamento somente os modelos `.env.example`, `.env.*.example` e `appsettings*.example.json`, sem segredos reais. `backend/appsettings.example.json` registra apenas logging e hosts locais; o modelo de Development continua separado. A documentação orienta copiar os modelos ao preparar um novo checkout.
- Não apagar nem alterar os arquivos locais de configuração; manter o carregamento nativo do ASP.NET Core e a conexão somente no appsettings local. A verificação do índice Git não encontrou appsettings ou arquivos `.env` rastreados nesta alteração.
