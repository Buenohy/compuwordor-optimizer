# Bancada: estresse técnico + envio ao GLPI (arquitetura)

> Rascunho para discussão, antes de qualquer código. Cobre as duas novidades: o **estresse técnico de bancada** com envio ao GLPI (plugin Fields) e o **envio do resultado do DISM/SFC** ao GLPI.
>
> Versão **em desenhos** (fluxogramas da ordem das etapas, do caminho dos dados até o GLPI e do app inteiro): **`MAPA-DO-APP.md`**, na raiz. Os dois andam juntos: mudou etapa ou fluxo aqui, o desenho de lá muda no mesmo commit.

## 1. Objetivo e fluxo

Provar com números o estado do PC do cliente **na chegada** e **na saída** da bancada, e deixar isso registrado no computador correspondente do GLPI.

```
PC chega → técnico roda o CMOptimizer portátil do pendrive da bancada (administrador) → página Bancada
  → aba Preparação (winget + agente GLPI + nome do computador)
  → corrida de ENTRADA (ficha + temperaturas + estresse + discos + DISM/SFC)
  → envia ao GLPI (fase = entrada)
→ conserto / limpeza / troca de pasta
  → corrida de SAÍDA (idêntica)
  → envia ao GLPI (fase = saída)
→ GLPI mostra o antes e depois; o relatório anexo vira comprovante para o cliente.
```

O "temperatura antes e depois" vira exatamente isso: cada métrica comparável existe em dupla, `*_entrada` e `*_saida`.

## 2. O que coletar (só o que responde às 4 perguntas da bancada)

| Pergunta | Métrica | Fonte |
|---|---|---|
| **Esquenta demais?** | CPU: temp. ociosa (média de 1 min), temp. máxima no estresse, temp. 2 min após parar (eficiência do cooler) | LibreHardwareMonitor (já embutido) |
| | GPU dedicada: temp. ociosa e máxima | idem |
| | Cada disco: temp. máxima durante a carga | idem / SMART |
| **Está estável?** | Clock sustentado ÷ clock base sob carga (% de throttling) | LHM (clocks a cada 2 s) |
| | Erros WHEA e telas azuis durante o estresse e nos últimos 7 dias | Log de eventos (Health já olha telas azuis) |
| | Estresse terminou ou abortou (e por quê) | o próprio app |
| **O disco está morrendo?** | Por disco: modelo, serial, tipo (HD/SATA/NVMe), horas ligado | smartctl / PcInfo |
| | SMART: veredito + realocados (05), pendentes (C5), incorrigíveis (C6), erros CRC (C7 = cabo); NVMe: % de vida usado, spare, erros de mídia, desligamentos inseguros | smartctl `-a -j` (JSON) |
| | Resultado do self-test SMART curto (teste do próprio firmware, ~2 min) | smartctl `-t short` |
| | Leitura sequencial MB/s e escrita MB/s (arquivo temporário no espaço livre) | DiskSpd ou leitura própria |
| **O Windows está íntegro?** | DISM CheckHealth/ScanHealth: íntegro / reparável / irreparável (+ RestoreHealth, se rodou: reparado?) | SystemCheck/Repair (já existem) |
| | SFC: sem violações / reparou / não conseguiu reparar | idem |
| Contexto | Serial + UUID SMBIOS (é como o GLPI casa o computador), hostname, fase, data/hora, duração, técnico, nº do chamado (opcional), versão do app, Windows e build | PcInfo |
| Notebook | Desgaste da bateria (projeto × carga real) e fonte conectada | Health (já tem a 14ª verificação) |
| Veredito | Aprovado / Atenção / Reprovado + lista de motivos (calculado por limites) | o app |

**Fica fora dos campos** (mas vai no relatório anexo): lista completa de sensores, todos os atributos SMART, saída bruta do DISM/SFC, curva de temperatura. Regra: no Fields só entra o que se quer **ver em lista, busca ou relatório** do GLPI.

## 3. Ferramentas: escolhidas e descartadas

| Função | Escolha | Licença | Observação |
|---|---|---|---|
| Temperaturas e sensores | **LibreHardwareMonitor** — já embutido no app (`--sensores` + PawnIO) | MPL-2.0 | Nada novo a instalar |
| Ficha de hardware | **o próprio app** (PcInfo/WMI/SMBIOS) | — | Já existe (página Este PC) |
| SMART detalhado (HD/SSD/NVMe) | **smartmontools (smartctl)** para automação (saída JSON) | GPL-2.0 | Processo externo via `Runner`; CrystalDiskInfo (MIT) continua como ferramenta visual do técnico |
| Estresse de CPU | **Estressor próprio embutido** (todos os núcleos, SIMD) como padrão; **Prime95** torture como opção "profundo" | próprio / GIMPS (uso livre em máquina autorizada; não redistribuir) | Prime95 baixado sob demanda do mersenne.org com SHA-256, padrão PawnIO |
| Estresse de GPU | **memtest_vulkan** (teste de VRAM + carga; pode ir no pendrive) | zlib (confirmada 27/12) | FurMark 2 grátis não cobre empresa; a licença Pro (paga) fica como alternativa se a carga térmica do memtest_vulkan não bastar |
| Vazão/estresse de disco | **DiskSpd** (Microsoft) em arquivo temporário + **self-test SMART curto** | MIT / firmware do disco | **Nunca escrita crua no disco do cliente**; arquivo de 1–2 GB no espaço livre, apagado ao fim |
| Teste de superfície (HD/SSD/NVMe) | **O próprio app**: varredura de **leitura** crua com tempo por bloco (acha setor lento/ruim sem escrever nada); modo rápido por amostragem (minutos) e completo opcional (horas, para HD suspeito) | — | Victoria é freeware de interface, sem linha de comando: não automatiza nem alimenta o relatório; pode ficar no pendrive como ferramenta **manual** do técnico, fora do fluxo (os modos de escrita dele são destrutivos — nunca em disco de cliente) |
| Descartadas | OCCT (grátis só uso pessoal), HWiNFO (comercial exige Pro), AIDA64 (pago), FurMark grátis (idem), Victoria/HDDScan (fechados, licença incerta) | | Todas pelo mesmo motivo: bancada é uso comercial |

Distribuição: nenhuma ferramenta externa vai dentro do `.exe`. O app baixa sob demanda do endereço oficial, confere SHA-256 fixo e guarda em `C:\ProgramData\CMOptimizer\bancada\` — e, antes de baixar, procura uma pasta local (`ferramentas-bancada\` ao lado do portátil, p. ex. no pendrive da bancada), para funcionar sem internet.

## 4. Protocolo da corrida (uma fase, ~20–25 min)

1. **Identificação** (30 s): ficha do PcInfo, serial/UUID, técnico, nº do chamado, fase.
2. **Ocioso** (2 min): após `App.Settled()`, média das temperaturas e clocks.
3. **Estresse de CPU** (10 min, configurável): amostragem a cada 2 s; registra pico, platô e clock sustentado.
4. **Esfriamento** (2 min): temperatura de retorno.
5. **Estresse de GPU** (5 min, só com GPU dedicada).
6. **Discos** (em paralelo com 3–5 onde der): SMART completo → self-test curto → vazão (leitura e escrita em arquivo).
7. **Windows** (5–10 min): DISM ScanHealth + SFC verifyonly (o "Verificar o Windows" de Ferramentas, que já existe).
8. **Relatório**: JSON canônico + HTML legível; prévia na tela ("o que será enviado", mesmo padrão da página Suporte) → enviar.

**Salvaguardas (não negociáveis):**
- Aborta o estresse ao passar do limite térmico da peça (ex.: CPU 98 °C, com margem do TjMax) — a bancada mede, não cozinha.
- **SMART já crítico (pendentes > 0 ou realocados acima do limiar) = pula a escrita e o estresse no disco**, marca "fazer backup primeiro" no veredito. Não se acelera a morte de um disco com dados do cliente.
- Notebook: exige fonte conectada.
- Botão cancelar a qualquer momento; o que já foi medido fica no relatório parcial.
- Modo Jogo, otimização automática e qualquer outra atividade do app ficam suspensos durante a corrida.

## 4a. O kit da bancada: pasta autossuficiente, no pendrive ou copiada (decidido 27/12)

A corrida roda com o **portátil**, sem instalar nada no PC do cliente. O "pendrive" é na verdade um **kit recolocável**: uma pasta `compuword-bancada\` que funciona de onde estiver — direto do pendrive **ou copiada para a área de trabalho do cliente** (entraram 10 máquinas? um pendrive só: copia a pasta para cada uma, roda local — mais rápido que rodar do USB — e o pendrive fica livre).

- Conteúdo do kit: portáteis x64 e x32, `bancada.bat`, `ferramentas-bancada\` (smartctl, DiskSpd, Prime95, memtest_vulkan), `dados\` e o instalador offline do .NET 4.8 (para Win7/8.1; no 10 1903+ e 11 já vem).
- O `bancada.bat` usa caminho relativo (`set CMOPTIMIZER_DADOS=%~dp0dados`) e abre o portátil com `--bancada`: configurações, registros e relatórios ficam **dentro do kit**, onde quer que ele esteja — nunca espalhados pelo PC do cliente.
- Nada é baixado no PC do cliente quando o kit está completo; rodando de pendrive ou pasta avulsa, nada liga sozinho (regra que o app já tem).
- O que ainda toca o PC: o leitor de sensores (PawnIO, driver) e, se baixadas, ferramentas em `C:\ProgramData\CMOptimizer\bancada\`.
- **Limpar vestígios** (oferecido ao concluir a corrida de SAÍDA, depois do envio): remove o PawnIO, apaga `ProgramData\CMOptimizer\bancada` e, quando o kit é uma **cópia local**, apaga a cópia inteira — como um programa não apaga a si mesmo enquanto roda, o app deixa um apagador que termina o serviço logo após fechar (e confere antes que o relatório já foi enviado ao GLPI ou copiado de volta ao pendrive).

## 4b. As abas da página Bancada, na ordem de uso (decidido 27/12)

A página Bancada tem **cinco abas, na ordem em que o trabalho acontece**: 1 Winget → 2 Agente GLPI → 3 Servidor → 4 Corrida → 5 Relatório. As três primeiras são a preparação. (A parte 2 — seção 16 — acrescenta a esta ordem as abas Ficha, Portas, Notebook e Logs.)

**Estado visual por aba** (decidido 27/12): cada aba mostra em que pé está — **cinza** = ainda não executada, **laranja** = executando agora, **verde** = concluída com sucesso, **vermelho** = terminou com erro. Regras: as cores vêm de recursos do tema (funcionam no claro e no escuro); além da cor há um ícone de estado (pendente/andamento/ok/erro), para não depender só de cor; o estado é **por PC atendido** — zera ao iniciar um atendimento novo — e fica gravado em `dados\` do kit, então fechar e reabrir o app no mesmo atendimento não perde o quadro. Vermelho mostra o motivo do erro na própria aba e o botão de tentar de novo.

1. **Winget** — confirma se existe e funciona (`winget --version` + teste de fonte); se não, garante a instalação na ordem que o app já usa no Suporte: ativar o App Installer do Windows → MSIX oficial com SHA-256 conferido → sem winget possível (Win7/8.1/x32), cai direto no MSI do agente. A lógica dos níveis do `winget_garantir` (ferramenta da bancada já testada) entra aqui dentro do app, com resultado visível: instalado? versão? fontes ok? consertado?
2. **Agente GLPI** — instala/dispara com os parâmetros **da bancada** (hoje: `winget install GLPI-Project.GLPI-Agent --silent --accept-package-agreements --accept-source-agreements --custom 'SERVER="https://app.compuword.com.br/front/inventory.php" TAG="OS" RUNNOW=1'`); se o agente já está no PC, só roda o inventário (`/now`) com a TAG escolhida.

   **A TAG não é digitada: é escolhida de uma lista que vem do próprio GLPI.** O app lê pela API as regras de importação de entidade (`RuleImportEntity`) — as mesmas que decidem para onde cada TAG manda o computador — e monta a lista "TAG → entidade destino" com o caminho completo ao lado, por exemplo: `OS` → Entidade raiz > Assistência Técnica > OS; `NEPPE` → Entidade raiz > Compuword Soluções > Neppe; e assim para cada empresa com entidade criada. O app replica a semântica do GLPI ("contém", sem diferenciar maiúsculas, **primeira regra que casa vence**, na ordem das regras) e ignora regras cujo critério não é a TAG. Entidade nova no GLPI = aparece sozinha na lista, sem atualizar o app.
2b. **Nome do computador no GLPI** (dentro da aba do Agente, logo após o inventário) — o técnico preenche **nº da OS**, **pessoa** e, quando for o caso, **empresa**; o app monta a prévia do nome (`os_14181_adriana_DESKTOP-OS15EOH` — hostname original sempre no fim; variante `pessoa_empresa_HOSTNAME`), editável antes de confirmar. Como o agente não tem parâmetro de nome, a ordem é: inventário primeiro → o app espera o computador aparecer/atualizar no GLPI (busca por serial + UUID pela API) → **renomeia pela API**. Renomear cria a **trava de campo** no GLPI, então os inventários seguintes não voltam o nome para o hostname (confirmado em novembro no GLPI anterior; revalidar no 11.0.14 — ver seção 10). O PC do cliente **não** é renomeado no Windows: só o cadastro no GLPI.

   Na mesma atualização, o app preenche o **Técnico encarregado** (`users_id_tech`) do computador. O técnico **não digita o nome**: escolhe-se numa lista de técnicos buscada do próprio GLPI pela API (só usuários que existem lá — zero risco de nome inválido), e a escolha fica lembrada na sessão da bancada (kit), então nos próximos PCs do dia já vem selecionada. O mesmo valor alimenta o `tecnico` do relatório e o campo `bancada_tecnico` do Fields.

O nº da OS digitado aqui é o mesmo `chamado` do relatório (seção 5.1): preenchido uma vez, usado nos dois.

3. **Servidor (`\\fs`)** — cada bancada tem seu técnico, com login e senha próprios. O técnico digita as credenciais dele na aba e o app conecta ao servidor com uma **conexão temporária do Windows** (`WNetAddConnection2` sem a opção de lembrar): a senha vive **só na memória do app**, nunca vai para disco nem para o Gerenciador de Credenciais. A desconexão (`WNetCancelConnection2`) é automática no primeiro destes eventos:
   - o pendrive do kit é removido (o app vigia o volume de onde roda, quando é removível);
   - a corrida de saída termina e o relatório foi enviado;
   - o app é fechado (sempre desconecta ao sair);
   - 2 horas sem uso da conexão (margem de segurança).

   Se o Windows acusar que o PC já tem outra credencial para o `\\fs` (erro 1219), o app oferece derrubar a conexão antiga antes. Como cada técnico entra com a própria conta, o acesso fica registrado em nome dele na auditoria do servidor. Vale o mesmo risco aceito da seção 6 (digitar credencial em PC possivelmente infectado): a conta do técnico deve ter no servidor só as permissões de que ele precisa.

4. **Corrida** — o protocolo da seção 4 (entrada/saída).

5. **Relatório e envio** — prévia do que vai ("o que será enviado"), credencial do GLPI digitada por corrida (seção 6), envio, e o botão **Limpar vestígios** (seção 4a).

## 5. Modelo de dados

### 5.1 JSON do relatório (resumido)

```json
{
  "origem": "CMOptimizer", "versao_app": "2.1.0",
  "fase": "entrada", "criado_em": "2026-12-28T10:30:00-03:00",
  "tecnico": "gabriel", "tecnico_glpi_id": 42, "chamado": "1234",
  "computador": { "serial": "...", "uuid": "...", "nome": "RECEPCAO-01", "windows": "Windows 11 Pro 25H2" },
  "cpu": { "modelo": "...", "temp_ocioso": 42.1, "temp_max": 96.5, "temp_retorno": 55.0,
            "clock_sustentado_pct": 71, "duracao_s": 600, "abortado": false, "whea": 0 },
  "gpu": { "modelo": "...", "temp_ocioso": 38.0, "temp_max": 83.0 },
  "discos": [ { "modelo": "...", "serial": "...", "tipo": "nvme", "horas": 8760,
                "smart": { "veredito": "atencao", "vida_usada_pct": 3, "realocados": 0, "pendentes": 0,
                           "incorrigiveis": 0, "crc": 12, "detalhe": { } },
                "selftest_curto": "ok", "temp_max": 68.0, "leitura_mbs": 2900, "escrita_mbs": 1100 } ],
  "bateria": { "desgaste_pct": 34 },
  "windows": { "dism": "reparavel", "dism_codigo": 0, "sfc": "sem_violacoes", "sfc_codigo": 0,
               "telas_azuis_7d": 1, "duracao_s": 480, "saida_resumida": "..." },
  "veredito": { "resultado": "atencao", "motivos": ["CPU atingiu 96 °C e perdeu 29% de clock", "NVMe com 12 erros de CRC (cabo?)"] }
}
```

### 5.2 Bloco no plugin Fields (container "Bancada" no Computador) — CRIADO 27/12

Criado no GLPI em 27/12 como **aba** ("Bancada", container id 4, Computer, entidade raiz + filhas, ativo) — não como
"inserção no formulário", porque o plugin só permite **um** bloco desse tipo por item e a vaga do Computador fica
reservada ao futuro bloco "Ordem de Serviço" do plano de integração. Os campos de estado são **texto** (não lista):
o app manda rótulos fixos e o texto evita as listas compartilhadas do plugin.

O plugin gera o nome interno de cada campo a partir do rótulo (minúsculas, sem acento, sufixo `field` — e corta "s"
final: `observacoes` → `observacoe...`). Pares entrada/saída = base + `entrada`/`saida` + `field`:
`cputemperaturaociosa`, `cputemperaturamaxima`, `cpuclocksustentadopct`, `gputemperaturamaxima`,
`discotemperaturamaxima`, `discoleiturambs` (números); `discoestado` (OK/Atenção/Falhando), `dismresultado`,
`sfcresultado`, `veredito` (textos); `bancadadata` (data/hora). Únicos: `bancadatecnicofield` (texto),
`bancadaobservacoefield` (texto longo). Total: 24 campos. Direitos do bloco: Self-Service sem acesso,
Observer/Read-Only leitura, demais escrita.

Multi-disco: os campos guardam **o pior disco**; o detalhe por disco fica no relatório anexo.

### 5.3 Anexos e chamado

- O JSON + um HTML legível entram como **Documento** do GLPI ligado ao Computador (e ao Chamado, se o nº foi informado).
- Opcional: um acompanhamento no chamado com o resumo do veredito.

## 6. Caminho até o GLPI — DECIDIDO 27/12: API REST direta

O app fala direto com a API REST do GLPI (`apirest.php`, mesmo servidor que já está em `Compuword.cs` para o agente). Como o `.exe` é público e a regra do projeto proíbe token no código, a segurança fica assim:

- **Nenhum token no app nem gravado no PC do cliente.** A credencial da conta `bancada` é pedida **na primeira ação que usa a API** (aba Agente GLPI: lista de TAGs, lista de técnicos, renomear) e a sessão vive **só na memória**, encerrada (`killSession`) nos mesmos gatilhos da aba Servidor: fim da corrida enviada, pendrive removido, app fechado ou 2 h sem uso. Alternativa possível no futuro: cada técnico entrar com a própria conta GLPI (atribuição e auditoria automáticas), ao custo de expor uma conta com mais direitos num PC possivelmente infectado — por ora fica a conta `bancada` mínima + a escolha do técnico na lista.
- **Conta `bancada` dedicada e mínima** no GLPI: perfil só com atualizar o container Fields do Computador, criar Documento e acompanhar Chamado, restrito à entidade certa. Trocar a senha periodicamente.
- **Cliente de API restrito por IP** no GLPI (faixa da VLAN da bancada): credencial vazada não funciona de fora.
- **Risco residual aceito**: o PC do cliente pode estar infectado e capturar a senha digitada. Por isso a conta não pode ler nada sensível nem escrever fora do bloco da bancada. Se isso incomodar na prática, o plano B continua sendo o receptor próprio (padrão do CRM), que tiraria a credencial do PC do cliente.
- **Via GLPI Agent não dá**: o inventário não transporta campos do Fields nem anexos.

O app casa o computador por **serial + UUID** (a mesma regra que o GLPI usa para casar inventário); se não achar, erro claro ("rode o Suporte/inventário primeiro") em vez de criar computador fantasma.

**Lado do servidor — FEITO 27/12** (backups em `/var/backups/n07_glpi_bancada_20261227/` no sites-db-1):
login por usuário+senha ligado na API; cliente de API **"Bancadas - VLAN 10.254.253.0/24"** (id 3); perfil
**"Bancada"** (id 9, clone do Technician + leitura de regras e de configuração, sem expurgo); conta **`bancada`**
(id 18, perfil 9 na entidade raiz recursiva). Validação ponta a ponta nesta VLAN em 27/12: login, opções de busca
(Computer 1/2/5/47 e User 1/2/8/9/34/20 confirmadas), técnicos, 7 rotas TAG→entidade reais, gravação/atualização
do bloco, documento + vínculo.

**Duas manhas da API do GLPI 11.0.14** (descobertas na validação, já refletidas no app):
1. `RuleImportEntity/{id}/RuleCriteria|RuleAction` responde 403 **até para o super-admin**; a leitura que funciona
   é a lista plana `RuleCriteria?range=...` + `RuleAction?range=...` (exige leitura de "configuração" no perfil),
   juntando por `rules_id` no app.
2. O tipo do bloco do Fields não aceita POST/PUT (o `canCreate` da classe gerada devolve falso para todos); a
   escrita suportada é o **update do próprio Computer** com `_plugin_fields_data` (com `plugin_fields_containers_id`
   e `items_id` dentro), que o hook do plugin grava criando ou atualizando a linha única do bloco.

Sem rede na bancada: o relatório fica salvo em `%LocalAppData%\CMOptimizer\bancada\` e pode ser exportado (pendrive) e enviado de outro PC depois (o app em qualquer máquina com rede reenvia um relatório salvo).

## 7. DISM/SFC → GLPI (a segunda novidade)

- `SystemCheck` (Ferramentas → "Verificar o Windows") e `Repair` (página Reparo) já executam e interpretam DISM e SFC. A mudança é **capturar o resultado de forma estruturada** (enum + código de saída + duração + resumo da saída em texto) em vez de só mostrar na tela.
- Na corrida de bancada, isso entra automático (etapa 7 do protocolo).
- Fora da bancada, as páginas Reparo e Ferramentas ganham um botão opcional "Enviar resultado à Compuword", que manda **só** a seção `windows` do mesmo JSON pelo mesmo receptor. Segue a regra do app: dado só sai quando a pessoa pede, mostrando antes o que vai.
- O texto bruto completo (cauda filtrada do CBS.log/dism.log) vai no documento anexo, não nos campos.

## 8. Mudanças no app (alto nível)

| Item | O quê |
|---|---|
| `Services/Bench.cs` | Orquestra a corrida (fases, salvaguardas, relatório, envio) |
| `Services/Stress.cs` | Estressor de CPU próprio + adaptadores de processo externo (Prime95, FurMark, DiskSpd) via `Runner` |
| `Services/Smart.cs` | Executa `smartctl -a -j` e interpreta o JSON |
| `SystemCheck`/`Repair` | Passam a devolver resultado estruturado (reaproveitado pela tela atual) |
| `Services/GlpiApi.cs` | Cliente da API REST: initSession/killSession, busca por serial+UUID, escrita no Fields, upload de Documento, **renomear computador** (gera a trava de campo), **Técnico encarregado** (`users_id_tech`), listas vindas do GLPI (técnicos e regras TAG→entidade) |
| `Views/BenchPage` | Página Bancada: **escondida do cliente final** — aparece só com `--bancada` (decidido 27/12). Abas na ordem de uso: **Winget → Agente GLPI → Servidor → Corrida → Relatório** (seção 4b) |
| `Services/FsSession.cs` | Conexão temporária ao `\\fs` (WNetAddConnection2/Cancel): senha só na memória, desconexão automática (pendrive removido, fim da corrida, sair do app, 2 h) |
| `Services/DiskSurface.cs` | Varredura de leitura crua com tempo por bloco (rápida por amostragem / completa opcional) |
| `Winget.cs`/`SupportAgent.cs` | Ganham o diagnóstico/conserto do winget (níveis do `winget_garantir`) e parâmetros de servidor/TAG por chamada (bancada ≠ Suporte) |
| `Compuword.cs` | Reusa o servidor GLPI que já está lá; nada de token ou senha no código |
| Ferramentas externas | Download sob demanda + SHA-256 fixo (padrão PawnIO) ou pasta local `ferramentas-bancada\` |

Fora do app, no GLPI: container do Fields, conta `bancada` com perfil mínimo, cliente de API restrito por IP.

**O que não muda:** nenhuma página ou aba existente do app é removida ou alterada para o cliente final. A Bancada é uma página nova, escondida atrás de `--bancada`; `Winget.cs`/`SupportAgent.cs` só ganham parâmetros, mantendo o comportamento atual do botão Suporte.

## 9. Fora do escopo da v1 (candidatos à v2)

- Teste de RAM (Windows Memory Diagnostic agendado / MemTest86 bootável — fora do app).
- Estresse de GPU próprio (shader de computação DirectX 11) se a licença Pro do FurMark não for comprada.
- PDF do comprovante (v1 gera HTML; imprimir em PDF pelo navegador resolve).
- Gráfico da curva de temperatura no GLPI (v1: os números; a curva fica no anexo).
- Teste de superfície completo de HD (horas; v1 usa self-test + leitura amostrada).

## 10. Decisões em aberto e validações

Decisões tomadas em 27/12:
1. Envio: **API do GLPI direta** (credencial digitada por corrida, conta mínima, IP restrito; receptor próprio fica como plano B — ver seção 6).
2. Estresse de CPU: **próprio como padrão + Prime95 opcional** sob demanda.
3. GPU na v1: **memtest_vulkan** (alternativa livre), pendente a conferência de licença; FurMark 2 Pro fica como alternativa paga se a livre decepcionar.
4. Página: **oculta, só com `--bancada`**.
5. Execução: **kit portátil recolocável** — pasta autossuficiente com `bancada.bat` de caminho relativo (`%~dp0`); roda do pendrive **ou copiada para a área de trabalho do cliente** (1 pendrive atende 10 máquinas); "Limpar vestígios" apaga a cópia local ao concluir.
6. Abas da Bancada **na ordem de uso**: 1 Winget → 2 Agente GLPI (com o nome do computador) → 3 Servidor → 4 Corrida → 5 Relatório.
7. Nome no GLPI: montado de nº OS + pessoa (+ empresa), **hostname original no fim**, com prévia editável; renomeado pela API após o inventário (trava de campo), nunca renomeando o Windows do cliente.
8. Servidor `\\fs`: login **do técnico** por sessão, conexão temporária do Windows (nunca lembrada), senha só na memória, desconexão automática (pendrive removido / fim da corrida / sair do app / 2 h sem uso).
9. Superfície de disco: **o próprio app** (varredura de leitura, rápida por amostragem ou completa opcional); Victoria fica fora do fluxo, como ferramenta manual.
10. **Técnico encarregado** do computador preenchido pelo app via API, escolhido de lista de técnicos **vinda do GLPI** (sem digitação livre), lembrado na sessão do kit; mesmo valor no relatório e no Fields.
11. **TAG escolhida de lista montada das regras do GLPI** (`RuleImportEntity`): cada TAG aparece com a entidade destino ao lado; semântica replicada (contém, sem maiúsculas, primeira que casa vence); entidade nova no GLPI entra na lista sozinha.
12. Nenhuma página/aba existente do app é removida ou alterada para o cliente final.
13. Estado visual por aba: cinza (não feita) / laranja (executando) / verde (concluída) / vermelho (erro), com ícone além da cor, recursos de tema claro/escuro, estado por atendimento gravado no kit.

Validações (estado em 27/12 à noite):
- [x] Plugin **Fields** 1.24.6 no GLPI 11.0.14: bloco "Bancada" criado (aba, container 4) com os 24 campos; leitura ok;
      escrita só pelo update do Computer com `_plugin_fields_data` (seção 6) — validado criando/atualizando e expurgando um computador de teste.
- [x] API REST habilitada + cliente de API da VLAN das bancadas (10.254.253.0/24) + conta `bancada` (perfil "Bancada", id 9) — validado desta VLAN, incluindo **atualizar nome e técnico** do Computador.
- [ ] Renomear pela API no 11.0.14 cria a trava e o inventário seguinte **não** desfaz o nome (testar com 1 máquina real quando a primeira passar pela bancada; não testado para não mexer em computador de produção).
- [x] Licença do memtest_vulkan: **zlib** (confirmada 27/12). Rodou de verdade na GTX 1660 SUPER do PC da bancada (argumento `1`, parada no tempo, saída "Passed" lida); a suficiência térmica como estresse ainda é observação de uso.
- [ ] Limites térmicos de aborto por família de CPU/GPU (tabela conservadora; calibrar com as primeiras corridas reais).
- [x] Kit montado em `kit\` (27/12): `bancada.bat` (`%~dp0`), `CMOptimizer.exe`, `ferramentas-bancada\` com smartctl 7.5 e memtest_vulkan 0.5.0 oficiais (SHA-256 no LEIA-ME); smartctl validado no disco real (`/dev/pd0`, JSON casa com os DTOs). Falta: teste de ponta do fluxo "copiar para a área de trabalho e rodar" num PC de cliente.
- [ ] Varredura de leitura própria: calibrar o limiar de "bloco lento" em HD, SSD e NVMe de teste da bancada (o que conta como suspeito muda por tipo de mídia).
- [ ] Conexão ao `\\fs`: testar o caso do erro 1219 (credencial antiga no PC do cliente) e a detecção de remoção do pendrive (código pronto; falta o ensaio no PC de cliente).
- [x] Regras `RuleImportEntity` lidas com a conta `bancada`: 7 rotas TAG→entidade montadas na validação de 27/12 (OS, Neppe, LQB, PowerMaster, Angiocon, Neoquim, Nebraska), pela lista plana de critérios/ações (seção 6).
- [ ] Lista de técnicos pela API: a busca por usuários ativos funciona (validada); falta escolher com o Gabriel o filtro exato (perfil "Technician"? grupo?) para a lista bater com quem aparece no campo Técnico encarregado.

---

# Parte 2 — Ficha técnica, portas, notebook e logs (arquitetura 28/12)

> Mesmo princípio da parte 1: estruturar antes de codar. Tudo roda na página Bancada (`--bancada`), no mesmo kit
> portátil, alimenta o mesmo relatório/anexo e **nenhuma aba existente é removida ou alterada**.
>
> Regra nova que vale para **todos** os itens de teste da parte 2 (pedida em 28/12): cada item tem **estado**
> (OK / defeito / não tem / não testado), o **detalhe medido pelo app** e um campo de **observação livre do
> técnico** — porque "a tela funciona **porém** está com riscos e manchas" é exatamente o que a OS precisa dizer.

## 11. Aba Ficha (modelo da OS do Conta Azul)

Coleta sozinha o que dá, deixa o resto editável e gera o texto **no formato exato** que hoje é montado à mão na OS
(modelo desktop e modelo notebook). Botão **Copiar** (área de transferência, pronto para o Conta Azul); a mesma
ficha entra no HTML anexo do GLPI.

Cada linha do modelo, de onde sai:

| Campo do modelo | Fonte | Automático? |
|---|---|---|
| Processador + socket | `Win32_Processor.Name` + `SocketDesignation` (SMBIOS) | Sim (socket conferível: certas BIOS gravam genérico; campo editável) |
| Placa de vídeo dedicada e integrada (marca, modelo, VRAM) | `Win32_VideoController` + VRAM real do registro (`HardwareInformation.qwMemorySize` — o `AdapterRAM` do WMI estoura em 4 GB) + fabricante da placa pelo *subsystem vendor* PCI (mapa dos comuns: ASUS, Gigabyte, MSI, Galax, Zotac…) | Sim; fabricante "quando reconhecido", editável. iGPU desativada na BIOS não aparece |
| Placa-mãe + nº de slots de RAM | `Win32_BaseBoard` + `Win32_PhysicalMemoryArray.MemoryDevices` | Sim |
| Memória RAM por módulo (marca, GB, DDRx, MHz, serial) | `Win32_PhysicalMemory`: fabricante, PartNumber, serial, capacidade, `ConfiguredClockSpeed` (em uso) × `Speed` (nominal), `SMBIOSMemoryType` → DDR3/4/5, slot (`DeviceLocator`) | Sim — elimina o "manualmente" de hoje |
| Armazenamento (modelo, GB, saúde %, temperatura, usados/livres, tempo ligado, vida restante, gravação total) | **smartctl** (já no kit) + volumes por disco (usado/livre) | Sim. Saúde %: NVMe = 100 − `percentage_used`; SSD SATA = atributo de vida do fabricante; HD = heurística por realocados/pendentes/incorrigíveis. **Não bate 1:1 com o HD Sentinel** (fórmula fechada dele); o critério nosso fica documentado no anexo. "Vida restante": NVMe/SSD; HD não tem ("—"). Gravação total: NVMe `data_units_written`; SATA `Total_LBAs_Written` quando o disco expõe |
| Bateria 3V (CMOS) | — | **Manual** (não existe sensor). Indício automático barato: salto grande de relógio no boot (Kernel-General evento 1) vira aviso "conferir bateria da placa" |
| Sistema operacional + versão + UEFI/Legacy | `Win32_OperatingSystem` + DisplayVersion (registro) + `GetFirmwareType()` (Win8+; no Win7, o truque do `GetFirmwareEnvironmentVariable`) + Secure Boot (registro `UEFISecureBootEnabled`) | Sim |
| Fonte (marca/modelo/W) | — | **Manual** (só a etiqueta diz). Campos editáveis, lembrados por atendimento |

Extras propostos (baratos, entram na onda 4 — é só vetar):
- **TPM** (presença/versão, `Win32_Tpm`) e **aptidão ao Windows 11** (TPM 2.0 + UEFI + Secure Boot possível +
  geração da CPU; heurística com ressalva no texto) — argumento comercial com o fim do Windows 10.
- **Chave OEM do Windows gravada na placa** (tabela ACPI `MSDM` via `GetSystemFirmwareTable`) — reinstalação sem
  caçar chave.
- Hostname, usuário e antivírus ativo (já existem no PcInfo/Health; só entram no texto).

**Checklist de notebook**: o mesmo Copiar gera o segundo modelo (Tela/Câmera/Som/…), preenchido pelos resultados
das abas Portas e Notebook (seções 12–13), cada item com estado + observação do técnico:
`Tela: OK — com riscos e mancha no canto inferior esquerdo`.

## 12. Aba Portas (desktop e notebook)

Valida conector por conector no modelo **teste guiado**: o app mostra o que enumerou, pede "plugue X", observa o
evento e marca. Três verdades assumidas:

- **Contagem e capacidade são automáticas; posição física nem sempre.** O Windows não diz com confiança "esta
  porta USB é do painel frontal" (ACPI `_PLD` quase nunca preenchido) — exceto no áudio, onde diz. O app enumera
  portas e capacidades; a posição ele pergunta ao técnico durante o guiado.
- O guiado precisa de **um pendrive USB 3.x no kit** (pode ser o da própria bancada): porta 3.x boa tem de
  negociar SuperSpeed; se cair para 480 Mb/s, porta/conector com problema.
- Resultado por conector: estado (OK / morta / degradada) + velocidade negociada + observação do técnico.

### 12.1 USB
- Enumeração: SetupAPI + IOCTLs de hub (técnica do usbview da Microsoft, código de referência MIT): nº de portas
  por hub (`IOCTL_USB_GET_NODE_INFORMATION`), estado e velocidade por porta
  (`IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX` e `_V2` para 10 Gb/s), propriedades do conector
  (`IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES`, Win8+: acessível ao usuário? Type-C? par USB2/USB3 da mesma tomada).
- Fluxo guiado: pendrive porta a porta (frontais primeiro; o técnico informa onde está plugando), chegada detectada
  por `WM_DEVICECHANGE`, registra hub+porta+velocidade negociada (480 Mb / 5 Gb / 10 Gb). Sem evento em 15 s =
  porta morta (ou só de carga). Mapa final: "6 traseiras (4× 3.x, 2× 2.0) + 2 frontais (3.x) — todas OK" ou a
  lista de defeitos.
- Dispositivos internos (webcam, leitor, Bluetooth) aparecem na árvore e ficam fora da contagem de tomadas
  (filtro `PortIsUserConnectable` + confirmação no guiado).

### 12.2 Áudio (placa-mãe × painel frontal, com detecção de presença)
- Core Audio (`IDeviceTopology` → `IKsJackDescription`/`2`): por jack, **posição (frontal/traseiro)**, cor
  (verde/rosa/azul), tipo (3,5 mm) e **IsConnected** (presence detect do codec — Realtek quase sempre tem).
- Fluxo: "plugue o fone no **verde traseiro**" → o app vê o jack conectar → toca tom no canal E, depois D →
  técnico confirma → "agora o frontal" → idem. Microfone: VU ao vivo (frontal e traseiro). Codec sem presence
  detect (raro): vira confirmação manual e o app avisa.
- Aqui a separação placa-mãe × painel frontal **é automática** (GeoLocation do jack).

### 12.3 Saídas de vídeo (HDMI / DisplayPort / DVI / VGA)
- Enumeração: `QueryDisplayConfig(QDC_ALL_PATHS)` → por GPU, os conectores que o driver expõe, com o tipo
  (`outputTechnology`: HDMI, DisplayPort, DVI, VGA/HD15; eDP/interno = tela do notebook). **Ressalva real**:
  drivers expõem conectores "fantasmas" (mais alvos que tomadas físicas) — a enumeração é o cardápio ("até N
  saídas"), a prova é o guiado.
- Fluxo guiado: "plugue o monitor da bancada na saída 1" → `WM_DISPLAYCHANGE` → o alvo que ativou identifica o
  conector e o monitor (nome do EDID) → próxima saída. Resultado: "HDMI OK, DP OK, DVI não testado (sem cabo)".
- Bônus: áudio por HDMI/DP aparece como endpoint e pode ser testado junto.

### 12.4 Cabo de rede (RJ45)
- `NetworkInterface` (código gerenciado): link em tempo real, **velocidade negociada** (gigabit caindo para
  100 Mb/s denuncia par rompido no cabo/conector), DHCP e ping no gateway. Vale para desktop e notebook — o item
  "Saída de cabo de rede" do checklist vem daqui.

## 13. Aba Notebook (aparece só em notebook)

Detecção: `Win32_SystemEnclosure.ChassisTypes` (8/9/10/14/30/31/32) + bateria presente; em desktop a aba não existe.

| Teste | Como | Tipo |
|---|---|---|
| **Tela** | Janela cheia ciclando cores (R/G/B/branco/preto/gradiente/grade) para pixel morto, mancha e risco; brilho máx/mín (`WmiMonitorBrightness`) | Guiado (olho do técnico) + obs. |
| **Câmera** | Media Foundation (`MFEnumDeviceSources` + SourceReader → preview ao vivo na aba). **Nada é salvo** — só preview (privacidade); câmera IR listada se existir | Guiado |
| **Teclado** | RawInput: grade ABNT2 na tela, tecla pressionada acende; **filtra pelo teclado interno** (caminho ACPI/PS2) para o teclado USB da bancada não contaminar; combos de Fn que o EC emite chegam como consumer HID (volume/brilho) | Guiado; relatório = teclas não acionadas. Limite documentado: a tecla Fn em si não gera código |
| **Touchpad** | Área de teste: movimento (rastro), clique E/D, duplo, arrastar, rolagem de 2 dedos | Guiado |
| **Alto-falantes** | Tom/sweep por canal (WAV estéreo gerado em memória: só E, depois só D) | Guiado ("ouviu? chiado?" + obs.) |
| **Microfone** | Gravação curta com VU ao vivo + reprodução | Guiado |
| **Fone P2 / mic P2** | Jack presence (12.2) + tom no endpoint do fone | Guiado |
| **Wi-Fi** | `wlanapi`: scan com SSID, sinal (dBm/%), banda (2,4/5/6 GHz) e padrão (n/ac/ax). **Conectar é opcional** (decidido 28/12): botão conecta na rede da bancada — senha digitada na hora, perfil temporário apagado ao fim, **nunca salva** — e mede a velocidade real (reusa o motor de velocidade do app), comparável ao cabo | Automático (scan) + opcional |
| **Bluetooth** | `bthprops`: rádio presente/ligado + descoberta de aparelhos próximos (a bancada mantém um aparelho BT visível — caixinha/celular). Achou ≥ 1 = rádio OK | Automático |
| **RJ45 / USB / HDMI / VGA** | Ficam na aba Portas (12.x); o checklist do notebook puxa de lá | — |
| **Bateria** | Seção 13.1 | Automático + estufamento manual |

Também propostos (baratos): leitor de cartão SD (guiado, cartão no kit), drive óptico quando houver (leitura de um
CD do kit), leitor biométrico (presença automática; teste funcional é manual — exige digital cadastrada), e itens
manuais de carcaça/dobradiça no checklist (estado + observação, sem medição).

### 13.1 Bateria do notebook (pedido 28/12)

Leitura por WMI (`root\wmi` + `Win32_Battery`), sem ferramenta externa:

| Dado | Fonte | Confiabilidade |
|---|---|---|
| Fabricante, modelo, nº de série, química | `BatteryStaticData` / `Win32_Battery` | Quase sempre vem |
| Capacidade de projeto (mWh) | `BatteryStaticData.DesignedCapacity` | Sim |
| Capacidade real com carga cheia (mWh) | `BatteryFullChargedCapacity` | Sim |
| **Desgaste %** = 100 × (1 − real ÷ projeto) | calculado | **O número da bancada** (o Health já calcula; passa a ser dado do relatório e do GLPI) |
| Ciclos de carga | `BatteryCycleCount` | Só quando o firmware expõe (muitos não expõem → "—") |
| Tensão, carregando?, na tomada?, % atual | `BatteryStatus` / `Win32_Battery` | Sim — de quebra valida o **carregador** (na tomada e carregando de fato) |
| Data de fabricação | — | Raramente preenchida; não prometer |
| **Estufamento** | — | **Manual, item de segurança**: caixa própria no checklist ("bateria estufada?") com observação; estufada = alerta vermelho no veredito |

No GLPI, o GLPI Agent já inventaria a bateria como componente (fabricante/serial/capacidade de projeto); o que o
inventário **não** leva — desgaste % e ciclos — vai nos campos novos (seção 15) + ficha anexa.

## 14. Aba Logs do Windows

Consulta, não etapa: pode rodar a qualquer momento e não participa do gate verde/laranja das outras abas.

- Leitura com `EventLogReader` (System + Application), Critical/Error/Warning, janela configurável (7/30/90 dias),
  agrupado por fonte+ID com contagem e primeira/última ocorrência.
- **Curadoria de hardware** no topo, com explicação em pt-BR: WHEA 17/18/19/46/47 (erro de hardware: CPU, memória,
  PCIe), Kernel-Power 41 + EventLog 6008 (desligou sem avisar), BugCheck 1001 (tela azul + código), disk
  7/11/51/153 e Ntfs 55/98/130/140 (disco/corrupção), storahci/stornvme 129 (reset de porta = cabo/disco ruim),
  Display 4101 (driver de vídeo travou e voltou), Kernel-General 1 com salto grande de relógio (indício de bateria
  3V fraca). O resto fica em "outros erros" (contagem, sem alarde).
- Minidumps: lista `C:\Windows\Minidump` + `MEMORY.DMP` (data/tamanho) e o código da tela azul do evento 1001.
- Saída: tabela na aba (filtro + copiar), seção no HTML anexo, e os achados de hardware entram nos motivos do
  veredito da corrida.

## 15. O que muda no GLPI (lado servidor)

- **6 campos novos no bloco Bancada** (decidido 28/12), todos únicos (sem par entrada/saída): rótulos
  "Bancada bateria desgaste" (número), "Bancada bateria ciclos" (número), "Bancada notebook checklist" (texto),
  "Bancada portas" (texto), "Bancada bitlocker" (texto — seção 17), "Bancada backup" (texto — seção 18).
  Nomes internos esperados pela regra do plugin (minúsculas, sem acento, corta o "s" final, sufixo `field`):
  `bancadabateriadesgastefield`, `bancadabateriaciclofield`, `bancadanotebookchecklistfield`,
  `bancadaportafield`, `bancadabitlockerfield`, `bancadabackupfield` — **confirmar lendo de volta pela API na
  criação**, como em 27/12. Total: 24 → 30 campos.
- Os textos de resumo carregam as observações do técnico de forma curta ("12 OK, 1 defeito: alto-falante E
  chiando"); o detalhe completo (com todas as observações) segue no anexo.
- A ficha (modelo Conta Azul + checklist) entra no **mesmo HTML anexo** da corrida — nenhum documento novo.
- Mesmo procedimento de 27/12: backup antes, criação pela API, direitos conferidos, classes replicadas no apps-2.

## 16. Abas, dados e ondas da parte 2

**Ordem das abas** (5 atuais + 6): 1 Winget → 2 Agente GLPI → 3 Servidor → **4 Ficha** → **5 BitLocker** →
**6 Backup** → **7 Portas** → **8 Notebook** (só em notebook) → 9 Corrida → 10 Relatório, com **Logs** ao lado
como aba de consulta (estado "opcional" no quadro de cores). BitLocker vem antes do Backup de propósito: o aviso
de um alimenta o outro. Nenhuma aba existente some.

**Modelo de dados**: o `BenchReport` ganha as seções `ficha`, `portas`, `notebook` e `logs`; cada item de teste é
`{ estado: ok | defeito | nao_tem | nao_testado, detalhe (medido pelo app), obs (texto livre do técnico) }`.
Tudo persiste em `dados\` do kit por atendimento, como o resto.

**Serviços novos** (mesmo contrato da parte 1: `internal sealed`, HW atrás de interface para teste com fake):

| Serviço | Faz | Toca HW via |
|---|---|---|
| `Services/SpecSheet.cs` | Coleta WMI/registro/ACPI e monta o texto do Conta Azul (desktop e notebook) | WMI |
| `Services/BatteryInfo.cs` | Leituras da seção 13.1 | WMI |
| `Services/BitLockerInfo.cs` | Estado por volume + protetores (seção 17) | WMI (MicrosoftVolumeEncryption) |
| `Services/VhdxBackup.cs` | Pré-checagens + disk2vhd + validação (seção 18) | `Runner` + `FsSession` |
| `Services/UsbTree.cs` | Enumeração + eventos do guiado USB | IOCTLs |
| `Services/AudioJacks.cs` | Jacks, presence detect, tons E/D | Core Audio (COM) |
| `Services/VideoOutputs.cs` | Alvos de vídeo + evento de conexão | CCD (user32) |
| `Services/WifiProbe.cs` | Scan + conexão temporária opcional + velocidade | wlanapi |
| `Services/BluetoothProbe.cs` | Rádio + descoberta | bthprops |
| `Services/KeyboardTest.cs`, `TouchpadTest.cs`, `CameraPreview.cs`, `SpeakerTone.cs` | Testes do notebook | RawInput / MF / waveOut |
| `Services/EventLogScan.cs` | Logs curados da seção 14 | EventLogReader |

Abas novas em `Views/Bench/`: `SpecTab`, `PortsTab`, `NotebookTab`, `LogsTab` (contrato das abas da parte 1).

**Ondas de implementação** (28/12, execução autônoma autorizada — uma onda emenda na outra, sem novo OK):
- **Onda 4 — Ficha + Logs + Bateria + BitLocker**: abas Ficha, Logs e BitLocker; bateria no relatório/ficha;
  os 6 campos novos no GLPI + envio. Só leituras — risco baixo, valor imediato na OS.
  **ENTREGUE 28/12**: lado GLPI primeiro (backup `pre_campos.sql.gz` no servidor + cópia local; campos ids 41–46
  criados pela API admin com os nomes exatos da seção 15; classes geradas inalteradas apps-1 = apps-2; E2E provado
  num computador de teste com os 6 valores no banco e expurgo limpo). No app: `SpecSheet`/`BatteryInfo`/
  `BitLockerInfo`/`EventLogScan` + `BenchExtras` (extras.json por atendimento, some no Reset), abas Ficha/
  BitLocker/Logs no quadro (Logs = etapa opcional), `SmartCtl.WrittenBytes` (NVMe exato ×512000; SATA attr 241
  aproximado), envio com 30 campos e HTML com seções Atendimento/Ficha/Checklist. Suíte: 607 testes, falhas só
  as ambientais conhecidas.
- **Onda 5 — Backup VHDX**: aba Backup (seção 18) sobre a sessão do `\\fs` da aba Servidor.
  **ENTREGUE 28/12**: `VhdxBackup` (download do zip oficial sob demanda + assinatura Authenticode conferida por
  `WinVerifyTrust` + assunto Microsoft; volumes fixos com o do sistema pré-marcado; pré-checagens puras com
  espaço via `GetDiskFreeSpaceEx`, que aceita UNC, e aviso de VSS desativado/BitLocker em claro; disk2vhd com
  `-accepteula`, formato decidido pela extensão `.vhdx`, progresso pelo crescimento do arquivo, cancelamento
  apaga o parcial; validação por código de saída + tamanho plausível ≥ ~3% do usado). Etapa `backup` opcional
  entre BitLocker e Corrida; linha com caminho/tamanho/data vai a `extras.Backup` → campo "Bancada backup",
  ficha e anexo. **Conferir na bancada**: 1º uso real contra o `\\fs` (flags confirmadas na doc da Sysinternals,
  não num PC ainda).
- **Onda 6 — Portas**: USB guiado, jacks de áudio, saídas de vídeo, RJ45; resumo "Bancada portas" no GLPI.
  **ENTREGUE 28/12**: `UsbTree` (SetupAPI + IOCTLs de hub; **structs do usbioctl.h com Pack = 1** — no
  alinhamento natural o status era lido 1 byte adiante e toda porta parecia vazia, provado com bytes crus;
  V2/conector só Win8+, falha silenciosa vira o padrão; fumaça real: 44 portas em 5 hubs, Type-C e internas
  certos), `AudioJacks` + `SpeakerTone` + `MicMeter` (Core Audio com vtables conferidas; GeoLocation pelo enum
  OFICIAL do ksmedia.h — 0xE = NotApplicable, comum em HDMI, fica vazio; presence detect só quando o codec
  declara; VU por waveIn com buffers não gerenciados, nada gravado), `VideoOutputs` (QDC_ALL_PATHS com dedup
  por LUID+alvo, nome via EDID, `Available` separado para fantasma; LVDS=6 e USB4=18 do wingdi.h real),
  `LanLink` (NetworkInterface + ping no gateway). Aba Portas guiada por FOTOS COMPARADAS (poll 1,5 s, sem hook
  de janela): pendrive porta a porta com beep e posição informada pelo técnico, porta morta manual, tom E/D,
  VU, mapa de vídeo que acende no `DisplaySettingsChanged`, RJ45; resumo ≤ 240 (campo é varchar 255) e
  detalhes por extenso no Copiar. Etapa `portas` opcional. Suíte: 628 testes, falhas só as ambientais.
- **Onda 7 — Notebook**: tela, câmera, teclado, touchpad, som, microfone, Wi-Fi, Bluetooth; checklist de notebook
  completo no Copiar e no GLPI.
  **ENTREGUE 28/12**: etapa `notebook` opcional SÓ em notebook (BenchFlow ganha o passo entre Portas e Corrida;
  quadro salvo é tolerante a etapa desconhecida). Aba com o checklist do Conta Azul item a item (estado
  —/OK/com defeito/não tem + observação livre em todo item, o pedido do dia 28) e testes guiados:
  `ScreenTestWindow` (ciclo R/G/B/branco/preto/gradiente/grade), `CameraPreview` (Media Foundation, SÓ preview
  — nenhum caminho de código grava quadro; stride negativo tratado; Windows N sem MF degrada), `SpeakerTone`
  E/D + `MicMeter` (VU, nada gravado), `KeyboardTestWindow` (grade ABNT2 por RawInput via `KeyRaw`, filtro do
  teclado interno ACPI/8042; Fn e consumer HID documentados como fora), `TouchpadTestWindow` (rastro, cliques,
  duplo, arrastar, rolagem), cabo pela `LanLink`, `WifiProbe` (scan ~6 s com banda/padrão/sinal; conectar
  OPCIONAL com senha só em memória, perfil temporário "CMOptimizer temporario: SSID" apagado no finally da aba
  — nunca salvo, nunca logado) e `BluetoothProbe` (inquiry ~8 s). "Gravar" preenche o texto do checklist linha
  a linha (`NotebookChecklist`, puro) sem perder edição manual + bateria automática → `extras.NotebookText` →
  campo + anexo. Suíte: 646 testes, falhas só as ambientais. **Fora da v1** (anotado): velocidade real do Wi-Fi
  contra o `\\fs` (hoje o teste prova scan + associação; o motor de velocidade entra depois), brilho máx/mín
  automático e leitor SD/óptico/biometria da lista "baratos".

**Correções pós-teste real (28/12, pedido do Gabriel)** — ENTREGUES:
1. Corrida sem temperatura de CPU: o leitor de sensores (PawnIO) nunca era oferecido na bancada — a RunTab ganhou
   aviso + botão "Instalar o leitor de sensores" (mesmo fluxo da página Temperatura: confirmação, download oficial
   assinado, progresso; sem admin reabre elevado JÁ no modo bancada — `Elevate` preserva o `BenchFlag`). O "Limpar
   vestígios" já desinstalava; agora o ciclo fecha.
2. Tema escuro: RadioButton "cru" (Entrada/Saída da Corrida) ficava com texto preto — Styles.xaml ganhou estilo
   IMPLÍCITO de RadioButton (bolinha Accent, Foreground do tema), espelho do implícito do CheckBox; os estilos
   nomeados (Tab/NavItem/Choice...) continuam vencendo onde são aplicados.
3. Relatório HTML nas cores do app (decisão do Gabriel: as do tema claro): h1/h2/links #0A7A90, th #CFEAF0/#EAF5F8,
   badges #14845A/#E09A2B/#DB5A4A.
4. Reenvio ao GLPI: campos fazem upsert (nunca duplicam), mas anexo duplicaria — decisão do Gabriel: "manter os
   dois" com versionamento. O nome do documento ganhou FASE + data/hora (`bancada_osX_entrada_20261228-1430`),
   o título ganhou "(entrada)"/"(saída)"/"(entrada+saída)", `extras.envios` guarda o histórico (sobrevive a
   desligar/ligar), o Enviar pede confirmação listando os envios anteriores e o resumo da aba mostra o último.
5. Ficha: bateria 3V numa linha e a fonte inteira na de baixo; campo novo "Fonte — selo" (80 Plus...) →
   `extras.fonte_selo` → linha da Fonte com `(Selo: ...)`.
6. Agente GLPI: pessoa/empresa só minúsculas sem acento — o campo corrige na hora (FormD sem NonSpacingMark +
   minúsculas), preserva o cursor e avisa no status; `PlainLower` testado.
7. Discos da ficha no formato HD Sentinel (agente): `(Marca) (Modelo) tamanho | Saúde X% (palavra) | Temperatura |
   Usados/Livres | Tempo Ligado: N dias, M horas | Gravação na vida toda | Inícios/paradas` (attr 4→12,
   NVMe power_cycles); temperatura com RESERVA via `DiskHeat.Read()` (STORAGE_TEMPERATURE/NVMe direto do Windows)
   quando o smartctl falta — era por isso que "não pegava a temperatura do armazenamento".
8. Marcas de memória manuais: `GlpiSession.MemoryMakers()` (DeviceMemory, expand_dropdowns, páginas de 200,
   dedup; 400 ERROR_RANGE_EXCEED_TOTAL = lista vazia) + um combo editável POR PENTE na Ficha (lista do GLPI quando
   a sessão está aberta; offline digita livre); a escolha vive em `extras.ram_marcas` e vence o SMBIOS ao montar.
9. SMART completo estilo Victoria/HD Sentinel (pedido final do dia): `SmartCtl` agora guarda a tabela SATA INTEIRA
   (`SmartData.Attrs`: id, nome, valor, pior, limite, when_failed, bruto formatado) e a página NVMe crua
   (`NvmeLog`); `SmartCtl.FullTable()` imprime colunas alinhadas `ID Atributo Valor Pior Limite Estado Bruto`
   (Estado: ok / FALHOU AGORA quando when_failed=now ou Valor≤Limite / "já falhou") — o LIMITE é o "quanto teria
   que ser": o valor normalizado deve ficar ACIMA dele; NVMe sai como página de saúde em português (reserva com
   limite, lidos/gravados em bytes, desligamentos inseguros, erros de mídia...). A Ficha monta por disco →
   `extras.smart_completo` → botão "Copiar SMART completo" + seção `<pre>` no anexo HTML. Nunca vira campo no
   GLPI (é grande); vive no anexo versionado.

**Decisões 28/12**: Wi-Fi com conexão opcional (senha digitada na hora, nunca salva); GLPI = anexo + 6 campos de
resumo; prioridade Ficha/BitLocker → Backup → Portas → Notebook; **observação do técnico em todo item de teste**;
câmera só preview (nada salvo); estufamento da bateria como item manual de segurança; **compatível do Windows 7 ao
11 com degradação avisada, nunca quebra** (seção 19); BitLocker v1 só leitura, chave de recuperação mostrada sob
clique e **nunca gravada nem enviada**.

**Validações da parte 2** (checar durante a implementação):
- [ ] Presence detect dos jacks no Realtek das máquinas reais (`IKsJackDescription2`); sem ele, confirmar o
      rebaixamento para confirmação manual.
- [ ] `IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES` não existe no Win7 — degradar para contagem simples sem Type-C.
- [ ] Alvos de vídeo fantasmas por driver (NVIDIA/AMD/Intel) — confirmar que o guiado filtra bem.
- [ ] Combos Fn → consumer HID variam por fabricante (Dell/Lenovo/Acer) — calibrar a lista.
- [ ] Velocidade do Wi-Fi reusa o motor de velocidade existente contra o `\\fs` — medir na bancada real.
- [x] Flags do disk2vhd (28/12, pela doc oficial): o formato sai da EXTENSÃO do arquivo (`.vhdx` = VHDX),
      `-accepteula` evita a janela da licença, `-h` é legado do Virtual PC (não usar). Progresso pelo
      crescimento do arquivo implementado. Falta só o ensaio real contra o `\\fs` numa máquina da bancada
      (há relato de versão com CLI manhosa que abre a GUI).
- [x] BitLocker em edição sem o recurso (Win7 Home/Pro): classe ausente → estado "não tem", sem erro
      (`BitLockerInfo.Read()` devolve `Supported=false` para namespace/classe inexistente; falta só conferir
      numa máquina Win7 real da bancada).
- [ ] `BatteryCycleCount` nos notebooks reais (mostrar "—" quando não vier) — o código já trata nulo; conferir
      em 2 ou 3 notebooks da bancada.

**Caça-bugs multi-agente (29/12, pedido do Gabriel)** — 5 agentes read-only varreram fluxo/retomada,
corrida/envio, ficha/SMART, GLPI e hardware/janelas; 29 achados únicos, 24 corrigidos num lote só
(+ passada de limpeza com 4 revisores). Os que mudam comportamento visível:

- **Disco reprovado pelo firmware nunca mais sai "OK"**: `Verdict = "reprovado"` do smartctl agora reprova o
  veredito da corrida (`BenchReport.Evaluate`), vira "Falhando" no campo do GLPI (`BenchFields.Health` — o
  antigo comparava com "falhando"/"atencao", tokens que não existem) e a ficha deixa a saúde em branco quando
  não houve leitura de verdade (RAID/ponte USB), em vez de "saudável".
- **Retomada completa**: religar o PC recupera Ticket/Técnico do relatório gravado (antes o reenvio saía sem
  OS, em silêncio); etapa gravada "executando" volta como erro "Interrompida: o app fechou no meio"; o quadro
  preserva etapas de outro tipo de PC (notebook ↔ desktop) em vez de apagá-las; `Json.Save` nunca mais deixa
  o arquivo sem versão quando o `File.Replace` falha (copia por cima em vez de apagar-e-mover).
- **"Novo atendimento" no meio de corrida/ficha**: o resultado do PC anterior é descartado com aviso, não
  gravado no atendimento novo (checagem de identidade dos Extras nos dois fluxos longos).
- **Vigia de 2 h não derruba mais \\fs/GLPI no meio de backup ou corrida** (Touch() no progresso).
- **Envio**: OS não numérica ("OS 1234") agora avisa que o anexo NÃO colou no chamado (antes falhava mudo);
  diálogo de reenvio mostra só os 3 últimos envios quando há muitos; os 4 botões do Relatório travam juntos
  (Do() via BenchUi.Guard, que agora restaura o estado anterior de cada botão).
- **GLPI**: FindComputer com série e UUID vazios nem sai do app (não "casa" PC alheio); tabela vazia de
  regras/bloco Fields vira lista vazia, não "erro 400" (helper `GetList<T>`); sessão vencida derruba a
  guardada em todas as abas (`BenchContext.CloseIfExpired`); caret do campo pessoa/empresa recalculado pelo
  prefixo normalizado; `PlainLower` não quebra com surrogate sem par (colagem).
- **Ficha**: marca de RAM gravada POR SLOT (`slot=marca|...`; tirar um pente não passa a marca ao vizinho;
  formato antigo posicional ainda é lido); atributo SMART 241 respeita a unidade do nome (GiB/32MiB/512);
  StartStop com atributo 4 lixo cai no 12; checklist digitado persiste sem precisar de Copiar; volume que
  some no meio da medição não derruba a ficha.
- **Hardware/janelas**: Runner espera o processo morrer (Kill+WaitForExit) antes de o cancelador mexer nos
  arquivos; cancelar backup só diz "parcial apagado" quando apagou; VU do microfone não lê memória liberada
  (contador de callbacks + SpinUntil no Dispose); câmera não vaza sessão no liga-desliga rápido; Wi-Fi só
  afirma "nada ficou salvo" quando o perfil sumiu de verdade + varredura de partida apaga perfis órfãos de
  sessão que caiu (`WifiProbe.CleanLeftovers`); teste de tela/touchpad maximiza no monitor onde abriu, não
  no primário; rolagem do touchpad conta rolagem simétrica (sobe-e-desce não zera); mapa de vídeo não
  duplica handler do `DisplaySettingsChanged`.
- **Pulados de propósito** (candidatos a onda futura): bloquear "Novo atendimento" com trabalho em andamento
  (mudaria comportamento; os 2 fluxos críticos já têm a checagem de Extras); `BenchFields.Health` devolver
  nulo sem evidência também no campo do GLPI (mexe no contrato do bloco); BadLogin automático dentro de
  `GlpiSession` (SpecTab.RefreshRamBoxes e o vínculo de chamado ainda engolem 401 sem derrubar a sessão).
- Suíte: 666 testes (6 novos/ajustados), 660 verdes + as 4 falhas ambientais de sempre.

## 17. Aba BitLocker (pedida 28/12 — desktop e notebook)

Só leitura na v1: diagnóstico e avisos; nenhum comando que mude o estado do volume do cliente.

- Fonte: `Win32_EncryptableVolume` (namespace `root\cimv2\Security\MicrosoftVolumeEncryption`; o app já roda
  elevado). Por volume: proteção (ligada/desligada), conversão (criptografado por inteiro / em andamento, com %),
  método (XTS-AES-128…), protetores (TPM, PIN, senha numérica de recuperação, chave USB).
- Edições sem BitLocker (Win7 que não é Ultimate/Enterprise; Home antigas): a classe/namespace não existe →
  estado "esta edição do Windows não tem BitLocker", sem erro. A "Criptografia do dispositivo" do 8.1/10/11
  aparece pela mesma classe.
- Avisos de bancada quando a proteção está ligada:
  1. **Backup**: VHDX feito com o volume destravado sai **em claro** — a restauração não terá BitLocker
     (religar depois, se o cliente usa).
  2. **Antes de formatar, trocar disco ou mexer na BIOS/TPM**: conferir a chave de recuperação com o cliente.
     A aba lista os protetores e mostra a senha numérica de recuperação **sob clique**, com botão copiar.
     **A chave nunca vai ao GLPI, ao relatório nem a arquivo** — segredo não se grava.
- GLPI: campo "Bancada bitlocker" (texto curto, ex.: `C: ativo (XTS-AES-128, TPM) · D: desligado`); a mesma linha
  entra na ficha da seção 11.
- v2 (se for pedido): botão "suspender proteção" (reversível) com confirmação; na v1 a aba só mostra o comando
  `manage-bde` pronto para copiar.

## 18. Aba Backup (imagem VHDX no servidor — pedida 28/12)

O que hoje é feito na mão antes de intervenção arriscada (imagem do disco do cliente) vira etapa guiada, usando a
sessão do `\\fs` aberta na aba Servidor — sem pedir senha de novo.

- Ferramenta: **Disk2vhd (Sysinternals)** — imagem a quente via VSS, gera VHDX, roda do Win7 ao 11. A licença
  Sysinternals permite uso interno mas **proíbe redistribuir**: não entra no repositório; vai em
  `ferramentas-bancada\` baixada do endereço oficial (download sob demanda, EULA aceita por flag). Como a
  Sysinternals atualiza binários sem aviso, a conferência é a **assinatura Authenticode da Microsoft** (não SHA
  fixo — exceção documentada ao padrão PawnIO).
- Fluxo da aba:
  1. Pré-checagens: BitLocker (seção 17 — repete o aviso "sai em claro"), VSS saudável, espaço livre no destino
     ≥ usado × 1,1, estimativa de tempo pela velocidade da rede.
  2. Destino: `\\fs\...` pela sessão já aberta; pasta padrão configurável no kit; arquivo com a nomenclatura da
     OS (`os_14181_adriana_DESKTOP-OS15EOH.vhdx`).
  3. Executa o disk2vhd (volumes do disco do sistema por padrão; seleção manual possível), progresso estimado
     pelo crescimento do arquivo no destino.
  4. Valida (código de saída + arquivo existe com tamanho plausível) e registra em relatório, ficha e no campo
     "Bancada backup" do GLPI (caminho, tamanho, data) — o VHDX em si fica no servidor, nunca no GLPI.
- Fora da v1: restauração (continua manual), incremental, máquina que não liga (esse é o fluxo de boot da
  bancada, fora do app).

## 19. Compatibilidade Windows 7 → 11 (regra da parte 2, pedida 28/12)

O portátil já roda do Win7 SP1 (x86/x64, com o .NET 4.8 offline do kit) ao 11. Para as funções novas a regra é
**degradar com aviso, nunca quebrar**:

| Função | Windows 7 | 8.1 / 10 / 11 |
|---|---|---|
| Ficha (WMI/SMBIOS/smartctl), RAM por módulo, discos | OK | OK |
| UEFI/Legacy | truque do `GetFirmwareEnvironmentVariable` | `GetFirmwareType()` |
| Chave OEM (ACPI `MSDM`) | tabela normalmente ausente → "—" | OK |
| Logs (`EventLogReader`) / Bateria (`root\wmi`) | OK | OK |
| BitLocker | só Ultimate/Enterprise; nas demais, "não tem" | OK (inclui Criptografia do dispositivo) |
| Backup Disk2vhd (VSS → VHDX) | OK (gera VHDX mesmo no 7) | OK |
| USB: árvore, portas e velocidade negociada | OK | OK |
| USB: Type-C / par 2.0+3.x da mesma tomada (`PORT_CONNECTOR_PROPERTIES`) | não existe → contagem simples | OK |
| Jacks de áudio (`IKsJackDescription`) | OK (Vista+) | OK |
| Saídas de vídeo (`QueryDisplayConfig`) | OK | OK |
| Câmera (Media Foundation `SourceReader`) | OK (não usamos o CaptureEngine, que é 8+) | OK |
| Wi-Fi (`wlanapi`) / Bluetooth (`bthprops`) / RJ45 | OK | OK |
| Teclado (RawInput) / tela / som / microfone | OK | OK |
| Touchpad multitoque (`WM_POINTER`) | não existe → testa por eventos de mouse (mover/clique/rolagem) | OK |

Implementação: toda chamada Win8+ fica atrás de uma checagem de capacidade (o export/classe existe?) com o
caminho degradado ao lado — nunca exceção por versão de Windows. O quadro acima vira teste de revisão manual nas
máquinas Win7 da bancada (a suíte automática roda no Windows atual).

## 20. Pesquisa global do app (Ctrl+F — pedida e entregue 29/12)

Não é só da bancada, mas importa aqui: a caixa "Pesquisar no app" no topo do menu da janela completa acha
qualquer página, ajuste do Windows ou **etapa da bancada**, com resultados AO VIVO a cada tecla (exigência do
Gabriel: nunca "digita e dá Enter"). Commits: 084f5f4 (motor), a81b46d (ícones + texto empilhado sem rolagem
lateral), 20cdd1b (cor de acento no ícone + a lista reabre ao focar).

**Como funciona** (`Views/AppSearch.cs`, puro e testado em `AppSearchTests` — 10 testes):

- O índice junta: 6 páginas fixas, as entradas de `PageGroups.All()` (títulos e descrições do menu compacto),
  cada ajuste do Windows que ESTE PC tem (`Tweaks.All` com o filtro `Here`, o mesmo recorte da página de
  destino) e, com `--bancada`, as etapas derivadas de `new BenchFlow(null, laptop).Steps` — fonte única:
  etapa nova, renomeada ou reordenada entra na pesquisa sozinha, inclusive a regra "Notebook só em notebook".
- Busca sem acento e sem maiúsculas (`BenchNaming.PlainLower`, normalizado uma vez no construtor do
  `SearchHit`); toda palavra digitada precisa casar em algum campo; ranque: título-começa > termos-no-título >
  descrição (ordenação estável preserva a ordem do índice no empate); no máximo 8 resultados.
- Apelidos que o título não diz: `KeysOf` nas páginas ("wifi"→Rede, "lixo"→Limpeza) e `BenchKeys` nas etapas
  ("touchpad"→Notebook, "vhdx"→Backup, "conta azul"→Ficha). Frases curtas das etapas em `BenchText`.
- Ícone: o MESMO do menu lateral — `IconOf` resolve pela primeira parte do endereço (a aba herda o da página:
  duplicados = hard-drives); grupos de ajuste usam `TweakGroup.Icon`; etapas usam o list-checks da Bancada.
  Cor `Accent` (o azul da borda da caixa focada), legível nos dois temas.
- No modo bancada a 1ª tecla usa `PcInfo.Known` (nunca bloqueia a interface): peças ainda sendo lidas =
  índice montado sem cache, e a próxima tecla remonta já completo.
- Padrão autosuggest (o da barra de endereço do navegador e do AutoSuggestBox do Windows): a lista é o
  reflexo de "caixa focada + algo digitado". Fecha ao perder o foco, navegar, mover a janela ou trocar de
  app; REABRE refazendo a busca quando o foco volta à caixa com texto (clique, Tab, Ctrl+F, Alt+Tab de
  volta). `SearchRefresh` é o único ponto que abre a lista; `CloseSearch`, o único que fecha.
- Abrir um resultado usa o `Go(address)` que já existia — cai direto na aba certa ("bancada/ficha",
  "armazenamento/duplicados", "ajustes/privacidade").

**Manutenção**: página nova → já entra se estiver no `PageGroups`; senão, uma linha em `Fixed()`. Apelidos em
`KeysOf`, ícone em `IconOf`. Etapa nova da bancada → a etapa entra sozinha; só dar a frase em `BenchText` e os
apelidos em `BenchKeys`. A janela compacta não tem a caixa (decisão 29/12: o menu de grupos já lista tudo;
estender se o Gabriel pedir).

## 21. Revisão de segurança e desempenho + contratos de API (29/12, segunda leva)

Cinco agentes varreram o app (bugs na pesquisa, otimização em 2 frentes, segurança local e de
rede). Relatório completo na conversa; aqui, o que mudou no código e o que ficou de backlog.

**Corrigido nesta leva (commit desta seção):**
- **Pesquisa**: Enter na caixa não aciona mais o botão padrão da página de trás (em Suporte
  chegava a abrir o WhatsApp); Esc e as setas funcionam com a lista recolhida (reabrem/limpam);
  clique em área vazia fecha a lista (sem engolir o clique nos resultados — MouseDown do popup
  também passa pela janela); o índice refaz quando o foco volta (ajustes por placa de rede);
  tab/espaço fixo/espaço dobrado não escondem resultado (`Find` com Split(null) + termos juntados).
- **"Limpar vestígios" não apaga mais pasta de cliente (CRÍTICO)**: `CopiedKit` agora exige a
  marca do kit (`bancada.bat`) além do exe, e a limpeza do kit copiado apaga SÓ os itens
  conhecidos (exe, bat, LEIA-ME, ferramentas-bancada, dados) + `rd` sem /s (só remove a pasta
  vazia). Antes, exe solto na Área de Trabalho = `rd /s /q` na Área de Trabalho inteira.
  Item novo no kit\ tem de entrar em `BenchCleanup.KitFiles`. Diálogo diz "os arquivos do kit
  em X (outros arquivos da pasta ficam)".
- **Chave BitLocker fora do histórico do Windows**: `BenchUi.CopySecret` copia com os formatos
  `CanIncludeInClipboardHistory=0`, `CanUploadToCloudClipboard=0` e `ExcludeClipboardContent...`
  (nada de Win+V nem nuvem), e a chave sai sozinha da área de transferência em 1 minuto — também
  na saída do app (`ClearSecret` no `BenchPage.Shutdown`). Ctrl+C no campo da chave passa pelo
  mesmo caminho.
- **Senha de Wi-Fi nunca fica no PC**: fechar o app no meio do teste matava o "apagar o perfil"
  (Dispatcher parado); `BenchPage.Shutdown` agora varre os perfis do app de forma síncrona.
  `Forget` sem interface (adaptador USB removido) devolve falso e a tela manda conferir à mão.
- **TAG validada antes de virar comando**: a TAG vem de regra editável no GLPI e entra em linha
  de comando elevada (cmd e MSI). O construtor do `SupportAgent` só aceita
  `[A-Za-z0-9][A-Za-z0-9 ._-]{0,63}`; o `--tag` vai entre aspas (TAG com espaço funcionava não).

**Contratos de API (Swagger)**: `docs/api/openapi.yaml` + `docs/api/index.html` (Swagger UI) +
`docs/api/LEIA-ME.md`. Documenta os 3 contratos que o app consome/define: GLPI (initSession ao
Document_Item, com a manha do `_plugin_fields_data`), CRM (`POST` a implementar) e o
`versao.json` assinado da atualização.

**Backlog priorizado (precisa de decisão/bancada real; relatórios completos na conversa de 29/12):**
1. *Segurança ALTO — kit*: conferir assinatura/SHA-256 das ferramentas do pendrive ANTES de cada
   execução elevada (smartctl/disk2vhd/memtest podem ter sido trocados no PC de um cliente);
   copiar para `AdminFolder` e rodar a cópia. DLL hijacking: `DefaultDllImportSearchPaths(System32)`.
2. *Segurança MÉDIO*: TOCTOU do updater elevado (usar a sequência do `SwapFrom` no `Run()`);
   junction na pasta `atualizacao` e na limpeza elevada; winget/uninstall de HKCU rodando
   elevado; `\\fs` por FQDN; `historico.json` com guarda em pasta de admin; `--pagina` validado;
   `bancada.bat` com `set "VAR=..."`; Authenticode no exe publicado (certificado a comprar).
3. *Desempenho VALE-AGORA*: `OnHide` da Bancada pausando câmera/VU/USB/vídeo (privacidade + regra
   do CLAUDE.md); desassinar `Flow.Changed`/`Ended` no `OnHide` (janela reaberta vazava a antiga);
   `PcInfo.IsLaptopQuick` (a Bancada abre com WMI completo na UI); limite de conexões do .NET
   (2 → 16 em `Web.Prepare`); listas do GLPI em paralelo + `Entity` paginado (N+1 hoje);
   cache da varredura de limpeza do Início (45 s de disco repetido); timers pausados ao minimizar.
