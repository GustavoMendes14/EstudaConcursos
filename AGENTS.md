# Instruções para agentes de IA

- Leia `docs/ESPECIFICACOES.md` antes de implementar ou alterar funcionalidades. Esse documento registra o escopo, as decisões técnicas e os critérios de aceite acordados com o usuário.
- Backend: C# com ASP.NET Core e Entity Framework Core. Frontend: Angular com TypeScript estrito. Banco principal: PostgreSQL.
- Manter um único projeto de backend, com arquitetura limpa organizada por pastas. Usar controllers MVC em `Controllers`, casos de uso e contratos em `Application`, regras e entidades em `Domain`, e adaptadores em `Infrastructure`. Não criar projetos de camada separados.
- Leia `docs/ARQUITETURA.md` antes de modificar o backend. Controllers não acessam EF Core nem adaptadores; a aplicação depende das interfaces em `Application/Abstractions`, e o domínio não depende das camadas externas. Não expor `DbSet` ou `IQueryable` nos contratos dessas interfaces.
- Preservar as rotas e os contratos usados pelo Angular. Executar os testes de arquitetura, rotas e integração ao alterar o backend.
- Atualize as especificações quando o usuário aprovar mudanças de comportamento ou arquitetura. Diferencie decisões confirmadas de pontos ainda pendentes.
- A configuração local do backend fica em `backend/appsettings.Development.json`, na seção `ConnectionStrings:DefaultConnection`, e é ignorada pelo Git. Não copie credenciais para código, documentação, testes, logs ou arquivos versionados. Use `backend/appsettings.Development.example.json` como modelo sem credenciais reais. Não utilizar `.env` para a conexão.
- Usar o carregamento nativo de appsettings do ASP.NET Core. Ao criar o backend, configurar o perfil local com ambiente `Development` e ler a conexão por `GetConnectionString("DefaultConnection")`. Não adicionar carregamento de dotenv. Consulte `backend/README.md`.
- Corrija respostas no backend usando o gabarito persistido da versão respondida. Não envie o gabarito ao frontend antes da resposta nem dependa de uma chamada à IA para corrigir.
- Preserve a distinção entre questões de concursos anteriores e questões geradas por IA, incluindo fontes, versões e histórico de tentativas.
- Teste regras relevantes, permissões, persistência e integrações alteradas. Execute os checks adequados à mudança e registre limitações sem declarar verificações que não foram executadas.
- Utilizar o contêiner PostgreSQL existente chamado `postgres`, publicado em `5432`. O usuário autorizou migrar esse contêiner ao Compose: utilizar `compose.yaml`, a mesma imagem e o volume externo `postgres_data`. Preservar os outros bancos e manter o contêiner anterior parado para recuperação; nunca iniciar ambos sobre o mesmo volume. Não criar um segundo cluster. Consulte `docs/DOCKER.md`.
- O backend e o frontend estão em desenvolvimento. Consulte o README e o estado de implementação documentado; não declare integrações externas como verificadas sem executá-las.
