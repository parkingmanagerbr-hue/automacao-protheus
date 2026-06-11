# Integração Protheus × Paradigma SRM360 — Protótipo

Protótipo do MVP de regularização de **notas fiscais sem ordem de compra**: recebe a NF
(XML da NF-e ou PDF do DANFE), enriquece com os cadastros do **TOTVS Protheus** via API REST
(OAuth2/JWT), apresenta tela de conferência e gera a **ordem de compra** enviada ao
**Paradigma SRM360** via mensagem EAI2 (Connect Tool).

Baseado na análise técnica de viabilidade (Maio/2026) — arquitetura de middleware .NET
recomendada na seção 6 do documento.

## Fluxo

```
Upload NF (XML/PDF)
   └─> Parse (NF-e 4.00 / extração DANFE)
        └─> Protheus REST API: fornecedor (SA2), amarração produto (SA5/SB1), pedido existente (SC7)
             └─> Tela de conferência (alertas, vínculo manual de itens)
                  └─> Geração da ordem + mensagem EAI2 (TOTVSMessage/PurchaseOrder)
                       └─> Envio ao Paradigma (Connect Tool) → protocolo
                            └─> Dashboard (NFs sem OC, ordens geradas, ROI)
```

## Como executar

```bash
cd src/Api
dotnet run --urls http://localhost:5180
```

Abra `http://localhost:5180`. Arquivos de exemplo em [`samples/`](samples/):

| Arquivo | Cenário |
|---|---|
| `NFe_12345_AcoForte.xml` | NF sem OC, fornecedor recorrente, itens com amarração automática |
| `NFe_777_FornecedorNovo.xml` | Fornecedor não cadastrado no Protheus (bloqueia geração) |
| `DANFE_8412_EletroSul.pdf` | NF em PDF — extrai chave de acesso, CNPJ, número e valor |

## Modo demonstração vs. produção

Por padrão `UseMocks: true` ([appsettings.json](src/Api/appsettings.json)): os clientes do
Protheus e do Paradigma são simulados em memória, permitindo demonstrar o fluxo completo
sem os ambientes reais.

Com `UseMocks: false` são usados:

- **`ProtheusApiClient`** — OAuth2 password grant em `POST /api/oauth2/v1/token`,
  Bearer Token com renovação automática (requer Protheus 12.1.17+, servidor REST
  habilitado no `appserver.ini`). Os endpoints de consulta (`rest/fornecedores`,
  `rest/produtos/amarracao`, `rest/pedidos`) são exemplos de contrato a expor via ADVPL/TL++.
- **`ParadigmaConnectClient`** — POST SOAP da mensagem EAI2 ao endpoint do Connect Tool.
  O contrato definitivo (endpoint, autenticação, schema) depende da documentação técnica
  fornecida pela Paradigma mediante contrato ativo.

## Estrutura

```
src/Api/
├── Domain/              NotaFiscal, OrdemCompra, FornecedorProtheus
├── Application/         ProcessarNotaService, GerarOrdemService (use cases)
├── Infrastructure/
│   ├── Parsing/         NfeXmlParser (NF-e 4.00), DanfePdfParser (PdfPig + regex)
│   ├── Protheus/        IProtheusClient, ProtheusApiClient (real), ProtheusMockClient
│   ├── Paradigma/       IParadigmaClient, ParadigmaConnectClient (real), ParadigmaMockClient,
│   │                    Eai2MessageBuilder (TOTVSMessage/PurchaseOrder)
│   └── InMemoryStore    (produção: SQL Server + idempotência + log de mensagens)
└── wwwroot/index.html   UI: upload, conferência, ordens, dashboard
```

## API

| Método | Rota | Descrição |
|---|---|---|
| POST | `/api/notas/upload` | Upload da NF (multipart, `.xml` ou `.pdf`) |
| GET | `/api/notas` | Lista de notas |
| POST | `/api/notas/{id}/itens/{seq}/vincular` | Vínculo manual item → produto Protheus |
| POST | `/api/notas/{id}/gerar-ordem` | Gera ordem e envia ao Paradigma |
| GET | `/api/ordens` | Ordens geradas |
| GET | `/api/ordens/{id}/eai` | XML EAI2 da ordem |
| GET | `/api/dashboard` | Indicadores (NFs sem OC, ordens, ROI) |

## Limitações do protótipo (próximos passos)

- PDF: itens não são extraídos (DANFE tabular exige OCR/layout parsing); usar XML quando possível.
- Persistência em memória → SQL Server com idempotência e rastreabilidade.
- Sem autenticação na API do middleware → adicionar OAuth2/JWT + HTTPS.
- Retry/circuit breaker (Polly) e observabilidade (Serilog/Grafana) previstos na análise técnica.
- Contrato real do Connect Tool pendente de documentação da Paradigma.
