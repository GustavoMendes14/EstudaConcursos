# Backend EstudaConcursos

API ASP.NET Core 10 com controllers MVC, Entity Framework Core, ASP.NET Core Identity e PostgreSQL. O backend mantém um único projeto executável, `EstudaConcursos.Api.csproj`, com arquitetura limpa nas pastas `Controllers`, `Application`, `Domain` e `Infrastructure`. Os casos de uso dependem de interfaces, sem acesso direto a EF Core, Identity, arquivos ou PDF.

Consulte [a arquitetura](../docs/ARQUITETURA.md) para a estrutura das pastas, os contratos e as regras de dependência.

## Configuração local

A conexão fica em `appsettings.Development.json`, seção `ConnectionStrings:DefaultConnection`, e é lida pelo carregamento nativo de `WebApplication.CreateBuilder(args)`. O perfil local em `Properties/launchSettings.json` seleciona o ambiente Development. Não utilizar arquivo dotenv.

- Servidor: localhost, porta 5432.
- Banco do projeto: estudaconcursos.
- Usar o servidor `postgres` gerenciado pelo Compose da raiz, com o volume externo original `postgres_data`. Ver [Docker Compose](../docs/DOCKER.md).
- Os arquivos `appsettings*.json` locais não são versionados. Em um novo checkout, copie `appsettings.example.json` para `appsettings.json` e `appsettings.Development.example.json` para `appsettings.Development.json`; preencha credenciais somente na cópia local. Apenas os modelos `*.example.json` entram no Git.

## Comandos a partir da raiz

```powershell
.\scripts\Dependencies.ps1
dotnet tool restore
dotnet run --project backend/EstudaConcursos.Api.csproj -- --migrate
dotnet run --project backend/EstudaConcursos.Api.csproj
```

A API escuta em http://localhost:5150. Health checks: `/api/health/live` e `/api/health/ready`. As migrations são explícitas e não rodam ao iniciar o servidor normalmente.

## Executar com Docker

Na raiz, `.\scripts\Application.ps1` constrói e inicia API e frontend, reutilizando o PostgreSQL existente. O appsettings local é montado somente para leitura em `/app/appsettings.Development.json` e não integra a imagem. O ambiente continua Development. A API executa com usuário `app`, na porta interna 8080, publicada apenas em `127.0.0.1:5150`.

O Compose define `Database__Host=host.docker.internal` e mapeia esse nome para o gateway do host Docker. A infraestrutura substitui somente o host da connection string via `NpgsqlConnectionStringBuilder`; porta, banco, usuário, senha e demais opções continuam vindo do appsettings. Isso permite acessar a porta 5432 publicada pelo PostgreSQL sem alterar a rede bridge existente. Sem essa opção, a execução local continua usando a conexão original.

Os PDFs usam o mesmo diretório `backend/uploads`, montado em `/app/uploads`. As chaves Data Protection ficam no volume `api_keys`, em `/home/app/.aspnet/DataProtection-Keys`, preservando cookies e tokens entre recriações da API. Não remova esse volume para uma atualização normal.

Para aplicar migrations explicitamente, inicie o banco com `.\scripts\Dependencies.ps1` e execute `.\scripts\Application.ps1 Migrate`. Consulte [Docker Compose](../docs/DOCKER.md).

## IA e uploads

O menu **IA e ChatGPT** permite vincular contas ChatGPT ao usuário local, escolher conexão/modelo e revogar a sessão. `Ai:Provider` define a fonte inicial: `ChatGpt` nesta instalação; `ApiKey` mantém o modo tradicional. A preferência salva do usuário prevalece. O callback padrão é `http://127.0.0.1:5150/api/chatgpt/callback` e pode ter a porta ajustada em `ChatGpt:RedirectUri`. O backend e o navegador precisam estar no mesmo computador para esse fluxo local.

O adaptador usa OAuth com PKCE e OIDC, valida a identidade com a biblioteca Microsoft.IdentityModel fixada e protege os registros em `private/chatgpt` via Data Protection. O Compose mantém esses registros no volume `chatgpt_connections`; preserve também as chaves no volume `api_keys`. As tarefas resolvem a conexão pelo proprietário. O plano requer streaming da Responses pública, sem `max_output_tokens`, e aguarda conclusão terminal. Falhas não mudam automaticamente para API key. A disponibilidade do plano/modelo depende da conta OpenAI e precisa ser validada após a autorização do usuário.

Configurar `Ai:ApiKey`, `Ai:Model` e os domínios permitidos de pesquisa no appsettings local. O cliente `IAiClient` permite substituir o adaptador inicial da OpenAI. Arquivos ficam em `backend/uploads`, fora dos arquivos estáticos e com acesso autenticado. Não expor essa pasta pelo servidor web.

`Ai:RequestTimeoutSeconds` define o prazo total de cada chamada de IA, com padrão de 240 segundos e intervalo permitido de 30 a 240. O prazo maior comporta a análise de editais com raciocínio `high`; cancelamento da solicitação ou desconexão da conta continuam interrompendo a chamada. O proxy Nginx espera até 270 segundos, e o worker considera tarefas interrompidas após cinco minutos.

As tarefas ficam no PostgreSQL e são processadas pelo serviço hospedado. PDFs sem texto retornam um erro específico de OCR ainda indisponível.

Consulte o README da raiz para recursos, limites e testes.
