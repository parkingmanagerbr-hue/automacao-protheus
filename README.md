# Regularização de Notas sem Ordem de Compra — Protótipo

Protótipo do MVP de **regularização de nota**: a NF chega, mas não dá para dar entrada
porque não existe ordem de compra — e a área de compras precisa abrir OC manualmente,
nota por nota. Este sistema automatiza esse fluxo:

1. **Upload em lote** das NFs (XML da NF-e ou PDF do DANFE)
2. O sistema **gera automaticamente um rascunho de ordem de compra** por nota
3. Valida contra o **Protheus via API REST** (OAuth2/JWT):
   - fornecedor existe no cadastro (SA2)?
   - produto existe no cadastro (SB1 / amarração SA5)?
4. O que ficou pendente aparece como **checklist no rascunho** — o comprador completa
   à mão (código do fornecedor, vínculo de produto, condição de pagamento, centro de custo)
5. **Submeter** → o pedido de compra (SC7) é **aberto no Protheus** via API
   (e a integração padrão EAI2/Mensagem Única propaga ao Paradigma SRM360)

## Como executar

```bash
cd src/Api
dotnet run --urls http://localhost:5180
```

Abra `http://localhost:5180`. Arquivos de exemplo em [`samples/`](samples/):

| Arquivo | Cenário |
|---|---|
| `NFe_12345_AcoForte.xml` | Fornecedor recorrente, itens com amarração automática — só falta centro de custo |
| `NFe_777_FornecedorNovo.xml` | Fornecedor não cadastrado + item sem amarração — comprador completa tudo |
| `DANFE_8412_EletroSul.pdf` | NF em PDF — extrai chave de acesso/CNPJ/valor; itens incluídos manualmente |

## Modo demonstração vs. produção

Por padrão `UseMocks: true` ([appsettings.json](src/Api/appsettings.json)): Protheus e
Paradigma são simulados em memória (3 fornecedores, 5 produtos), permitindo demonstrar o
fluxo completo sem os ambientes reais.

Com `UseMocks: false`:

- **`ProtheusApiClient`** — OAuth2 password grant em `POST /api/oauth2/v1/token`,
  Bearer Token com renovação automática (requer Protheus 12.1.17+, servidor REST
  habilitado no `appserver.ini`). Os endpoints de consulta/criação (`rest/fornecedores`,
  `rest/produtos`, `rest/pedidos`) são exemplos de contrato a expor via ADVPL/TL++.
- **`ParadigmaConnectClient`** — POST SOAP da mensagem EAI2 ao Connect Tool. O contrato
  definitivo depende da documentação fornecida pela Paradigma mediante contrato ativo.
  Obs.: se a integração padrão Protheus×Paradigma (TOTVS Marketplace) estiver ativa,
  a propagação do pedido é automática e este cliente se torna desnecessário.

## Estrutura

```
src/Api/
├── Domain/              NotaFiscal, OrdemCompra (rascunho com Pendencias/PodeSubmeter)
├── Application/         ProcessarNotaService (upload → validações → rascunho)
│                        SubmeterOrdemService (conferência → criar pedido no Protheus)
├── Infrastructure/
│   ├── Parsing/         NfeXmlParser (NF-e 4.00), DanfePdfParser (PdfPig + regex)
│   ├── Protheus/        IProtheusClient, ProtheusApiClient (real), ProtheusMockClient
│   ├── Paradigma/       IParadigmaClient, clients + Eai2MessageBuilder (TOTVSMessage)
│   └── InMemoryStore    (produção: SQL Server + idempotência + log de mensagens)
└── wwwroot/index.html   UI: upload em lote, conferência com pendências, dashboard
```

## API

| Método | Rota | Descrição |
|---|---|---|
| POST | `/api/notas/upload` | Upload da NF (multipart, `.xml` ou `.pdf`) → nota + rascunho |
| GET | `/api/notas` | Notas recebidas |
| GET | `/api/ordens` | Rascunhos e pedidos |
| PUT | `/api/ordens/{id}` | Completar dados do rascunho (fornecedor, cond. pgto, centro de custo) |
| POST | `/api/ordens/{id}/itens/{seq}/vincular` | Vincular item a produto SB1 (valida existência) |
| POST | `/api/ordens/{id}/itens` | Incluir item manualmente (caso PDF) |
| POST | `/api/ordens/{id}/submeter` | Abre o pedido de compra (SC7) no Protheus |
| GET | `/api/ordens/{id}/eai` | XML EAI2 da propagação ao Paradigma |
| GET | `/api/dashboard` | Indicadores (rascunhos, pendências, pedidos criados, ROI) |

## Limitações do protótipo (próximos passos)

- PDF: itens não são extraídos (DANFE tabular exige OCR/layout parsing); usar XML quando possível.
- Persistência em memória → SQL Server com idempotência e rastreabilidade.
- Sem autenticação na API do middleware → adicionar OAuth2/JWT + HTTPS.
- Retry/circuit breaker (Polly) e observabilidade (Serilog/Grafana) previstos na análise técnica.
- Endpoints REST do Protheus para criação de SC7 precisam ser expostos via ADVPL/TL++ no ambiente do cliente.
