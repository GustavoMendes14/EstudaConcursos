# Fontes de questões anteriores

Validação técnica em 04/11/2026 com `PublicExamSourceReader`, `PdfPigTextExtractor` e `OfficialAnswerKey`, os mesmos componentes usados pela aplicação. Foram feitas leituras HTTP reais dos documentos públicos, sem chamar a IA nem inserir questões no PostgreSQL.

A conferência foi repetida em um contêiner temporário da imagem Linux da API, sem montar credenciais ou volumes da aplicação. Os quatro PDFs foram lidos e todas as verificações de gabarito passaram; VUNESP permaneceu em HTTP 403. No Linux, os textos têm 74.062/3.659 caracteres (FGV) e 63.545/1.564 (IFSP); a diferença em relação aos números do Windows abaixo corresponde às quebras de linha.

| Fonte | Resultado da leitura |
| --- | --- |
| [FGV — Receita Federal](https://conhecimento.fgv.br/concursos/rfb22) | Prova de Auditor-Fiscal tipo 1/manhã: 75.800 caracteres; gabarito definitivo: 3.737 caracteres. Conferência da primeira resposta pela seção correta, rejeição de outro tipo e de questão anulada: passaram. |
| [IFSP — edital 253/2025](https://concursopublico.ifsp.edu.br/editais/edital-2532025-t%C3%A9cnico-administrativos) | Prova de Analista de TI: 65.098 caracteres; gabarito definitivo: 1.601 caracteres. Conferência da primeira resposta, resposta marcada como alterada e rejeição de anulada: passaram. |
| [VUNESP — Catanduva](https://www.vunesp.com.br/PMCT2301) | HTTP 403 no ambiente da aplicação. Um documento público direto em `documento.vunesp.com.br` também retornou 403. Acesso não contornado. |

## Pares de documentos conferidos

- FGV: [caderno tipo 1/manhã](https://conhecimento.fgv.br/sites/default/files/concursos/cns101-auditor-fiscal-da-receita-federal-do-brasil-afrfbcns101-tipo-1.pdf) e [gabarito definitivo](https://conhecimento.fgv.br/sites/default/files/concursos/serfb-gabarito-defintivo-auditor-_0.pdf).
- IFSP: [caderno de Analista de TI](https://concursopublico.ifsp.edu.br/sites/default/files/arquivos/caderno-questoes-analista-ti-edital-253-2025.pdf) e [gabaritos definitivos](https://concursopublico.ifsp.edu.br/sites/default/files/arquivos/comunicado-5-2026-conc-ifsp-gabarito-definitivo.pdf).

Esses resultados demonstram acesso e leitura nesses exemplos, nessa data. Não comprovam disponibilidade permanente, autorização geral para reprodução/importação em massa, classificação por tema pela IA ou importação completa em produção. A fonte FGV fornece questões FGV; não serve para preencher uma busca VUNESP.

## Uso na aplicação

Sem lista personalizada, VUNESP, FGV, FCC e Cebraspe permitem a pesquisa no domínio da banca e em `gov.br`, `jus.br` e `edu.br`, para localizar documentos publicados pelos órgãos contratantes. A busca continua exigindo a mesma banca, prova e gabarito definitivo. Um domínio institucional, sozinho, não comprova a banca de uma questão.

A lista preenchida em **Meus concursos → Banca e fontes oficiais** tem precedência e continua restritiva. Para uma busca antes limitada a `vunesp.com.br`, limpe a lista e salve para usar os novos padrões, ou acrescente explicitamente os domínios institucionais desejados. Para outras bancas, configure as fontes; o IFSP pode usar `concursopublico.ifsp.edu.br`.

As fontes descobertas por tema continuam persistidas e são reutilizadas antes de nova pesquisa. Este documento é um registro dos exemplos conferidos; não é um catálogo de questões pré-carregado no banco. Um catálogo compartilhado de documentos/questões com revisão de direitos e classificação reutilizável permanece uma evolução pendente.
