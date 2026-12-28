# Bancada: estresse técnico + envio ao GLPI (arquitetura)

> Rascunho para discussão, antes de qualquer código. Cobre as duas novidades: o **estresse técnico de bancada** com envio ao GLPI (plugin Fields) e o **envio do resultado do DISM/SFC** ao GLPI.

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

A página Bancada tem **cinco abas, na ordem em que o trabalho acontece**: 1 Winget → 2 Agente GLPI → 3 Servidor → 4 Corrida → 5 Relatório. As três primeiras são a preparação.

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
