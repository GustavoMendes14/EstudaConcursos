# Aplicação e dependências com Docker Compose

O Compose executa o PostgreSQL existente, a API ASP.NET Core e o build Angular servido por Nginx. A IA usa uma API externa e as tarefas são processadas pelo próprio backend. A execução local com .NET/Angular também continua disponível.

O arquivo `compose.yaml` gerencia o servidor `postgres` na porta `5432`, com a mesma imagem PostgreSQL 18.6 Debian fixada por digest e o volume existente `postgres_data`, montado em `/var/lib/postgresql`. A publicação da porta mantém IPv4 e IPv6 conforme a configuração atual do Docker. A rede `bridge` foi preservada para manter compatibilidade com o ambiente anterior.

## Executar a aplicação completa

Atualização da agenda (05/12/2026): a migration `ContestCalendar` já foi aplicada ao banco local com backup e as imagens da API/frontend foram reconstruídas. A aplicação não foi iniciada nem reiniciada. Execute `docker compose up -d` para recriar os serviços com as imagens novas quando desejar; iniciar um contêiner antigo preserva sua imagem anterior. Em outro ambiente, aplique as migrations explicitamente antes do início, conforme as instruções abaixo.

Pré-requisitos: Docker com Compose e contêineres Linux, o cluster existente em `postgres_data` e `backend/appsettings.Development.json` preenchido. O arquivo de configuração precisa existir como arquivo; o Compose recusa criá-lo como diretório. Não é necessário instalar SDK .NET ou Node no host.

Na raiz, usando PowerShell:

```powershell
.\scripts\Application.ps1
.\scripts\Application.ps1 Status
.\scripts\Application.ps1 Validate
.\scripts\Application.ps1 Stop
```

O script usa Docker nativo quando disponível, ou Docker no WSL Ubuntu; aceita também `-WslDistribution NOME`. `Start` constrói as imagens e aguarda os três health checks. `Stop` para somente frontend e backend, mantendo o PostgreSQL compartilhado ativo. `Build` apenas constrói as imagens.

API e frontend iniciam somente por ação manual: ambos usam `restart: "no"`, sem início automático com o Docker e sem reinício automático após falhas. Execute `docker compose up`, o script de início ou inicie os contêineres manualmente quando desejar utilizar a aplicação. O PostgreSQL compartilhado preserva `unless-stopped`, pois atende também outros bancos.

Para aplicar essa política em contêineres da aplicação já criados, sem iniciá-los, pará-los ou recriá-los, execute no terminal com Docker:

```shell
docker update --restart=no estudaconcursos-backend-1 estudaconcursos-frontend-1
```

No terminal que possui Docker, os equivalentes são:

```shell
docker compose up -d --build --wait --wait-timeout 180
docker compose ps
docker compose logs --tail 50 backend frontend
docker compose stop frontend backend
```

- Aplicação: [http://localhost:4200](http://localhost:4200).
- API: [http://localhost:5150/api/health/ready](http://localhost:5150/api/health/ready).
- As portas da aplicação são publicadas apenas em `127.0.0.1`. Libere 4200/5150 encerrando os processos locais antes de subir os contêineres.

O frontend serve o build de produção Angular, usa fallback para `index.html` nas rotas do cliente e encaminha `/api/` para `backend:8080`, preservando cookies e CSRF na mesma origem. O proxy aceita uploads até 16 MiB e aguarda chamadas de IA por até 150 segundos. O DNS interno acompanha recriações da API.

A API usa ambiente Development para compatibilidade com HTTP local e o appsettings existente. Hospedagem pública, HTTPS e configuração de produção continuam pendentes.

### Migrations explícitas

Na primeira instalação ou após uma atualização que tenha migrations, execute antes de iniciar a aplicação:

```powershell
.\scripts\Dependencies.ps1
.\scripts\Application.ps1 Migrate
.\scripts\Application.ps1
```

`Migrate` executa o comando existente `--migrate` em um contêiner temporário da imagem da API. O banco precisa estar ativo. Migrations pendentes fazem o health check da API falhar; elas nunca são aplicadas silenciosamente ao iniciar o servidor. Apenas o banco configurado do projeto é atualizado.

### Configuração e persistência da aplicação

`backend/appsettings.Development.json` é montado somente para leitura na API. Os arquivos locais de configuração, uploads e artefatos de build são excluídos dos contextos Docker por `.dockerignore`. Não há credenciais no Compose nem nos argumentos de build; não usa `.env`. As imagens base estão fixadas por digest e precisam de atualização explícita.

A API usa o mesmo appsettings tanto no host quanto no contêiner. `Database__Host=host.docker.internal` substitui somente o host da conexão por meio de `NpgsqlConnectionStringBuilder`, preservando porta, banco, credenciais e demais opções. O nome aponta para o gateway do host Docker e acessa a porta 5432 publicada pelo servidor existente; sua rede bridge permanece intacta. Fora dos contêineres, o host continua `localhost`.

Os PDFs continuam em `backend/uploads`, montado em `/app/uploads`, sem exposição pelo Nginx. A API executa como usuário `app`; esse diretório deve ser gravável por ele. No ambiente Windows/WSL usado pelo projeto, o bind mount mantém os mesmos arquivos da execução local. Em Linux com permissões POSIX, conceda ao UID 1654 acesso ao diretório antes de iniciar a API.

O volume `estudaconcursos_api_keys` persiste as chaves Data Protection, usadas para cookies e antiforgery, em `/home/app/.aspnet/DataProtection-Keys`. Recriar a API preserva essas chaves; remover o volume invalida cookies/tokens existentes. Faça backup dele junto com os PDFs quando necessário. Não use `docker compose down --volumes` em atualizações normais: ele remove esse volume da aplicação, embora preserve o volume externo do banco.

O volume `estudaconcursos_chatgpt_connections`, montado em `/app/private/chatgpt`, guarda as conexões ChatGPT protegidas por Data Protection e o host ID estável. Preserve esse volume e `estudaconcursos_api_keys` juntos para manter as conexões após recriar o backend. Os diretórios são privados ao usuário `app`, não integram a imagem e não são servidos pelo Nginx. O callback OAuth usa a porta já publicada da API (`http://127.0.0.1:5150/api/chatgpt/callback`); não exige porta adicional. `docker compose down --volumes` apaga os volumes de conexões e chaves da aplicação.

Para operação e diagnóstico pelo PowerShell com fallback WSL:

```powershell
.\scripts\DockerCompose.ps1 -ComposeArguments @('logs', '--tail', '50', 'backend', 'frontend')
```

## Executar somente a dependência

No PowerShell, a partir da raiz:

```powershell
.\scripts\Dependencies.ps1
.\scripts\Dependencies.ps1 Status
.\scripts\Dependencies.ps1 Validate
.\scripts\Dependencies.ps1 Stop
```

O script usa Docker nativo quando disponível e, caso contrário, Docker no WSL Ubuntu. Use `-WslDistribution NOME` para outra distribuição.

No terminal que possui Docker, também é possível executar na raiz:

```shell
docker compose up -d --wait --wait-timeout 90 postgres
docker compose ps postgres
docker compose logs --tail 50 postgres
docker compose stop postgres
```

O health check espera o servidor aceitar conexões. A autenticação com as credenciais da aplicação deve ser conferida pela API. A política `unless-stopped` reinicia o servidor com o Docker, salvo quando ele tiver sido parado explicitamente.

## Dados e configuração

O volume é externo: o Compose exige que ele já exista e não o remove com `docker compose down`, inclusive com `--volumes`. O servidor contém também bancos de outros projetos; parar esse serviço interrompe o acesso de todos eles.

Este Compose foi preparado para o cluster existente e inicializado. Não é um provisionador de um banco vazio: não crie um volume vazio com o mesmo nome. Em outra máquina, restaure uma cópia compatível do cluster antes de iniciá-lo.

A conexão e as credenciais continuam exclusivamente em `backend/appsettings.Development.json`, ignorado pelo Git. O Compose usa o cluster já inicializado e não redefine usuários, senhas ou bancos. Não utiliza `.env`. O backend local continua acessando `localhost:5432`.

Não troque a versão principal da imagem sobre este volume sem executar uma migração PostgreSQL apropriada. Atualizações da imagem devem ser explícitas e verificadas, pois o digest impede mudanças automáticas de versão.

## Migração do contêiner anterior

A migração autorizada reutiliza o volume original e a mesma imagem. O contêiner anterior é parado e renomeado para `postgres-before-compose-AAAAMMDD-HHMMSS`, permanecendo disponível para recuperação. Ele compartilha o mesmo volume e **deve continuar parado** enquanto o servidor do Compose estiver ativo.

Um dump lógico de todos os bancos e um registro local da migração ficam em `artifacts/database-migration/`, ignorados pelo Git. Esses arquivos podem conter dados privados e devem permanecer locais. O dump é uma cópia anterior à migração; o volume em uso continua recebendo as gravações normais.

Para reverter, primeiro execute `docker compose down`, sem remover volumes, e confirme que o servidor do Compose terminou. Depois renomeie o contêiner anterior de volta para `postgres` e inicie-o. Nunca inicie os dois servidores sobre o mesmo volume. O registro local contém o nome exato do contêiner anterior.

## Verificação da migração

Migração executada em 20/10/2026: cluster, sete bancos e inventário de usuários preservados; mesma imagem e mesmo volume confirmados. O health check passou e a autenticação TCP com as credenciais do appsettings acessou as 18 tabelas públicas do banco do projeto. O contêiner anterior é `postgres-before-compose-20261020-163325`; backup e registro ficam em `artifacts/database-migration/20261020-163325/`.

O volume antigo `estudaconcursos_postgres_data`, da preparação anterior, não é utilizado. O Compose pode emitir um aviso sobre seus rótulos; ele foi mantido intacto e não substitui o volume ativo `postgres_data`.

## Verificação da aplicação em contêineres

Executada em 21/10/2026 com Docker no WSL Ubuntu:

- Configuração Compose válida e builds Linux da API e Angular concluídos; os três serviços ficaram saudáveis.
- Acesso pelo Windows ao frontend em 4200, rotas Angular `/login` e `/topics`, API direta em 5150 e readiness pelo proxy com PostgreSQL real: OK.
- Rota privada sem autenticação retornou 401; login sem CSRF retornou 400 e com CSRF válido/conta inexistente retornou 401. O mesmo token continuou válido após recriar somente a API, verificando persistência das chaves e resolução do proxy.
- API executando como UID 1654; gravação de arquivo temporário em `/app/uploads` apareceu em `backend/uploads`. Arquivo removido após a verificação. O appsettings privado não estava presente na imagem sem o bind mount.
- PostgreSQL manteve o mesmo ID de contêiner e o contêiner de recuperação permaneceu parado. Nenhum outro banco foi alterado; nenhum usuário ou questão foi cadastrado pelo teste.
- Passaram 14 testes do backend, incluindo arquitetura, rotas, integração HTTP/SQLite e substituição apenas do host da conexão; passaram os 2 testes Angular. O .NET e o Vitest exigiram execução fora do sandbox por bloqueios do registro e dos arquivos temporários do Windows.

Não houve aplicação de novas migrations nem chamada real ao provedor de IA nesta alteração. As migrations continuam explícitas e a integração externa mantém as limitações documentadas no README.

## Atualização para concursos em 21/10/2026

Aplicadas as migrations `ContestIsolationAndBatchResearch` e `ProtectActiveContestBatches` após backup do banco do projeto e teste do SQL em uma transação revertida. Backup e scripts de conferência ficam em `artifacts/contest-migration/`, ignorados pelo Git; podem conter dados privados. O backup `20261021-125434/before-contests.dump` teve o catálogo lido com `pg_restore --list`, sem restauração sobre o banco ativo. A primeira migration recusa `Down`, pois desfazer os vínculos e unicidades misturaria concursos: recuperação deve usar o backup em ambiente apropriado, mediante operação explícita.

Somente a API foi parada para a aplicação das migrations. As imagens da aplicação foram reconstruídas e frontend/API voltaram saudáveis; o PostgreSQL, seu volume e os demais bancos não foram recriados. Os 100 temas do edital existente foram vinculados ao concurso com cópias próprias, preservando o acervo anterior. Testes finais: 90 no backend e 10 no Angular; os detalhes da verificação HTTP e da pesquisa real estão em `ESPECIFICACOES.md`.

## Atualização para simulados e workers paralelos — 21/10/2026

Aplicada a migration aditiva `SimulationsAndParallelJobs` com backup prévio do banco do projeto em `artifacts/simulation-migration/before-simulations.dump`; o catálogo do dump foi lido com `pg_restore --list`. As contagens antes/depois estão nos arquivos `counts-before.txt` e `counts-after.txt` da mesma pasta e permaneceram iguais. Esses artefatos são locais e podem conter dados privados.

API e frontend foram reconstruídos e estão saudáveis, mantendo o PostgreSQL existente ativo, sem recriar seu contêiner nem alterar o volume externo. Readiness direto/pelo proxy e rota Angular `/simulados` retornaram 200; acesso anônimo à API nova retornou 401. Passaram 107 testes do backend e 13 do Angular, com IA simulada. Os workers usam dois escopos em paralelo por padrão; `Jobs:Concurrency` no appsettings permite de 1 a 4. Reservas e checkpoints persistem no mesmo banco. Não houve geração real de simulado nesta validação.

### Provas independentes e histórico — 21/10/2026

Aplicada a migration `IndependentSimulationProofs`, que mantém a unicidade dos lotes ativos de pesquisa/geração por tema e permite vários lotes de simulado para o mesmo concurso. Backup prévio em `artifacts/simulation-migration/before-independent-proofs.dump`, com catálogo conferido. As imagens Linux foram reconstruídas e API/frontend/PostgreSQL ficaram saudáveis; o contêiner PostgreSQL permaneceu ativo com a mesma imagem/volume. Nenhum dado de teste foi inserido no banco real.

Passaram 116 testes do backend e 16 do Angular. Conferência local após publicar: readiness da API e pelo proxy em 200, `/simulados` em 200 e `/api/simulations/template` sem autenticação em 401. Logs limitados da API mostraram inicialização normal, sem falhas. Chamadas reais de IA e inspeção visual autenticada do novo fluxo não foram realizadas nesta validação.

### Recuperação manual de falhas — 21/10/2026

API e frontend atualizados para permitir nova tentativa manual em toda tarefa falha, mesmo após três execuções, preservando checkpoints e partes concluídas/em andamento. Nenhuma migration ou mudança de credenciais foi necessária; o EF confirmou ausência de alterações no modelo. PostgreSQL permaneceu no contêiner existente e os três serviços ficaram saudáveis. Passaram 128 testes do backend e 19 do Angular. Conferido no navegador autenticado o botão do lote com falha, sem iniciar chamadas reais de IA; captura em `artifacts/ui/tentar-novamente.png`.


### Lotes da Biblioteca de temas — 22/10/2026

Aplicada a migration `20261022082114_TopicGuideBatches`, que altera somente o filtro do índice único de lotes ativos para incluir o tipo 10. Backup prévio do banco do projeto em `artifacts/guide-batches/before-guide-batches.dump`, catálogo conferido com pg_restore (124 entradas). PostgreSQL manteve o mesmo contêiner e volume; nenhum outro banco foi migrado. API e frontend reconstruídos e saudáveis. O EF confirmou ausência de alterações pendentes após gerar a migration. Testes usam HTTP/IA simulados, sem agendar geração em massa no banco real.
