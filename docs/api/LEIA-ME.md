# Contratos de API do Compuword Optimizer

O app é desktop e **não expõe API própria**. O que está documentado aqui, em OpenAPI
(`openapi.yaml`), são os contratos HTTP dos três lados com que ele conversa:

| Contrato | Quem implementa | O que o app faz |
|---|---|---|
| **GLPI** (`apirest.php`) | O GLPI da Compuword | A Bancada abre sessão, acha o computador, grava o bloco de 30 campos, sobe o relatório e prende ao chamado |
| **CRM** (`POST /pedidos`) | A implementar no servidor | Envia o pedido de suporte (`CrmUrl` ainda vazio: hoje só WhatsApp) |
| **Atualização** (`versao.json`) | O `publicar.ps1` gera na release | O app lê, confere a assinatura RSA-3072 e troca o exe sozinho |

## Como ver o Swagger

- **No navegador**: dentro desta pasta, `python -m http.server 8080` e abra
  <http://localhost:8080> (o `index.html` carrega o Swagger UI pela CDN).
- **Sem servidor**: cole o conteúdo do `openapi.yaml` em <https://editor.swagger.io>.
- **No VS Code**: extensão "OpenAPI (Swagger) Editor" abre o YAML com preview.

## Regras que o YAML repete (e valem sempre)

- A senha do técnico vai **só** no `initSession` (Basic) e nunca é guardada: o app usa o
  `Session-Token` e descarta as credenciais.
- O bloco da bancada só entra pelo `PUT Computer/{id}` com `_plugin_fields_data` — é a única
  forma que o GLPI 11.0.14 aceita pela API (manha documentada no `ARQUITETURA-BANCADA.md`).
- Reenvio de relatório **não apaga** o anexo antigo: cada envio cria um documento novo no
  chamado (versionamento).
- O endereço do CRM é público (vive dentro do exe): a rota deve aceitar só criação, limitar
  por IP e validar tudo no servidor. Nunca senha nem chave de API no app.
- A `assinatura` do `versao.json` cobre todos os campos usados na troca de versão; a chave
  privada vive só na pasta `chave/` do PC nvme-intel, fora do Git.
