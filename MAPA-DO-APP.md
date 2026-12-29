# Mapa visual do Compuword Optimizer

Este arquivo mostra **em desenhos** o que o app tem e o que leva a quê. O GitHub desenha os
diagramas sozinho ao abrir este arquivo no navegador (são blocos Mermaid). Como ler: cada
caixa é uma tela ou um passo, e a seta significa "leva a" ou "vira".

> Manutenção: toda mudança que criar/mover página, aba ou fluxo atualiza este arquivo,
> junto com o `CLAUDE.md` e o `ARQUITETURA-BANCADA.md`.

---

## 1. Como o app abre

```mermaid
flowchart LR
    EXE["CMOptimizer.exe"] --> MAIN{"Program.Main<br/>precisa de janela?"}
    MAIN -- "--fechar / --sensores<br/>--trocar-versao" --> SEM["Faz o serviço<br/>e encerra, sem janela"]
    MAIN -- "normal" --> APP["App: instância única,<br/>tema, atualização"]
    APP -- "já havia um aberto" --> CHAMA["Chama a janela do primeiro<br/>e encerra o segundo"]
    APP -- "--bandeja" --> TRAY["Fica só na bandeja,<br/>ao lado do relógio"]
    APP --> JANELA["MainWindow<br/>(menu + páginas)"]
    APP -- "--bancada" --> BANCADA["Liga a página Bancada<br/>no menu"]
    TRAY <--> JANELA
```

---

## 2. O menu da janela completa (o que tem no app)

Cada caixa é uma página do menu lateral. As que têm abas mostram as abas embaixo.

```mermaid
flowchart TD
    subgraph VISAO["Visão do PC"]
        INICIO["Início<br/>resumo e ações do dia"]
        PC["Este PC<br/>peças, BIOS, upgrade"]
        SAUDE["Exame de saúde<br/>confere tudo e dá veredito"]
        TEMP["Temperatura<br/>CPU, RAM, vídeo, discos"]
    end
    subgraph DESEMPENHO["Desempenho"]
        TURBO["Turbo<br/>ajustes que valem neste PC"]
        JOGO["Modo Jogo"] --> JG1["Jogos"] & JG2["Relógio (timer)"]
        APPS["Ajustes por app<br/>cache de cada programa"]
        MEM["Memória<br/>reduzir uso de RAM"]
        AUTO["Automático<br/>cuida sozinho em 2º plano"]
        PROC["Processos"]
        INIC["Inicialização<br/>o que abre com o Windows"]
        AJUSTES["Ajustes do Windows"] --> AJG["uma aba por grupo<br/>(privacidade, visual, rede…)"]
    end
    subgraph DISCO["Disco e programas"]
        LIMP["Limpeza<br/>temporários e caches"]
        ARM["Armazenamento"] --> AR1["Geral"] & AR2["Grandes"] & AR3["Duplicados"] & AR4["Downloads"]
        APLIC["Aplicativos"] --> AP1["Desinstalar"] & AP2["Do Windows (10+)"] & AP3["Padrão"]
    end
    subgraph PROTECAO["Proteção e consertos"]
        UPD["Windows Update"]
        DRV["Drivers"]
        SEG["Segurança<br/>só liga proteções"]
        VT["VirusTotal<br/>processos estranhos"]
        REDE["Rede<br/>internet, ping, DNS"]
        REP["Reparo"] --> RP1["Barra de tarefas"] & RP2["Sistema (SFC/DISM)"] & RP3["Mudanças feitas<br/>(desfazer)"]
        BKP["Backups<br/>pontos de restauração"]
    end
    subgraph EXTRA["Extras"]
        FERR["Ferramentas<br/>captura, texto da tela, links"]
        BANC["Bancada (só com --bancada)<br/>ver seção 4"]
    end
    subgraph RODAPE["Rodapé do menu"]
        CFG["Configurações"]
        SUP["Suporte<br/>WhatsApp, GLPI, CRM"]
    end
```

---

## 3. A janela compacta (mesmas páginas, menos espaço)

O botão "Modo compacto" encolhe a janela. As páginas são **as mesmas**; só muda o caminho:
um trilho de ícones leva a grupos, e o grupo lista as entradas.

```mermaid
flowchart LR
    RAIL["Trilho de ícones<br/>(78 px)"] --> G1["Início"]
    RAIL --> G2["Desempenho"] --> P2["Turbo · Jogo · Apps · Memória<br/>Automático · Processos · Inicialização"]
    RAIL --> G3["Proteção"] --> P3["Segurança · VirusTotal<br/>Windows Update · Drivers"]
    RAIL --> G4["Disco"] --> P4["Limpeza · Armazenamento<br/>(geral, grandes, duplicados…)"]
    RAIL --> G5["Aplicativos"] --> P5["Desinstalar · Do Windows · Padrão"]
    RAIL --> G6["Ajustes"] --> P6["um grupo de ajustes por entrada"]
    RAIL --> G7["Reparo"] --> P7["Barra · Sistema · Mudanças · Rede · Backups"]
    RAIL --> G8["Ferramentas"]
    RAIL --> G9["Bancada"]
```

---

## 4. A Bancada: as etapas do atendimento, na ordem

A página da loja (`--bancada`). Cada aba é uma etapa; o técnico anda da esquerda para a
direita. Tudo fica salvo: se o PC desligar no meio, o app **retoma de onde parou**.

```mermaid
flowchart LR
    W["1. Winget<br/>programas base"] --> A["2. Agente GLPI<br/>inventário com a TAG<br/>do cliente"]
    A --> S["3. Servidor<br/>conexão com o \\fs"]
    S --> F["4. Ficha<br/>hardware no modelo da OS<br/>SMART e saúde dos discos"]
    F --> B["5. BitLocker<br/>criptografia ativa?"]
    B --> K["6. Backup<br/>imagem VHDX do disco"]
    K --> P["7. Portas<br/>USB, áudio, vídeo, RJ45"]
    P --> N{"é notebook?"}
    N -- "sim" --> NB["8. Notebook<br/>câmera, tela, Wi-Fi,<br/>teclado, touchpad, checklist"]
    N -- "não" --> C
    NB --> C["9. Corrida<br/>estresse de CPU, vídeo e discos<br/>~20–25 min, com veredito"]
    C --> R["10. Relatório<br/>conferir e enviar"]
    R --> L["11. Logs<br/>eventos do Windows"]
```

### Para onde vão os dados da bancada

```mermaid
flowchart TD
    FICHA["Ficha preenchida<br/>(peças, SMART, fonte, bateria)"] --> CTX["Atendimento<br/>(Ticket + Técnico,<br/>salvo em disco)"]
    CORRIDA["Corrida<br/>(temperaturas, veredito)"] --> CTX
    NOTE["Checklists e observações"] --> CTX
    CTX --> HTML["Relatório HTML<br/>nas cores da Compuword"]
    CTX --> JSON["Relatório JSON<br/>(entrada e saída)"]
    HTML --> GLPI["GLPI (API REST)"]
    JSON --> GLPI
    GLPI --> COMP["Computador no GLPI<br/>bloco Bancada: 30 campos"]
    GLPI --> CHAMADO["Chamado (OS)<br/>anexos com versionamento:<br/>o antigo fica no histórico"]
    VHDX["Backup VHDX (Disk2vhd)"] --> FS["Servidor \\fs<br/>(a imagem NUNCA vai ao GLPI)"]
```

Os contratos HTTP desenhados acima (GLPI, CRM e o `versao.json` da atualização) estão
documentados em OpenAPI/Swagger na pasta **`docs/api/`**.

---

## 5. A pesquisa do app (Ctrl+F)

```mermaid
flowchart LR
    subgraph FONTES["De onde vem o índice"]
        PG["Páginas e abas<br/>(PageGroups)"]
        TW["Cada ajuste do Windows<br/>que ESTE PC tem"]
        BF["Etapas da bancada<br/>(BenchFlow, se --bancada)"]
    end
    PG & TW & BF --> IDX["Índice<br/>(~120 itens)"]
    DIGITA["Você digita<br/>(sem Enter)"] --> BUSCA["Filtra a cada tecla:<br/>sem acento, sem maiúsculas,<br/>apelidos (wifi→Rede)"]
    IDX --> BUSCA
    BUSCA --> LISTA["Lista com ícone do menu<br/>(até 8 resultados)"]
    LISTA -- "Enter ou clique" --> VAI["Abre a página<br/>já na aba certa"]
```

---

## 6. Toda mudança no Windows tem volta

Nenhuma página escreve no Registro por conta própria: tudo passa pelo histórico, e o
histórico sabe desfazer.

```mermaid
flowchart LR
    PAG["Qualquer página<br/>(Turbo, Ajustes, Inicialização…)"] -- "antes, se for grande" --> PONTO["Ponto de restauração<br/>'Compuword Optimizer: …'"]
    PAG --> CH["ChangeHistory.Apply<br/>(guarda o valor ANTIGO)"]
    CH --> WIN["Windows<br/>(Registro ou ação especial)"]
    CH --> LISTA2["Reparo → Mudanças feitas"]
    LISTA2 -- "Desfazer" --> VOLTA["Volta ao valor que existia<br/>antes da 1ª mudança"]
```

---

## 7. O app em segundo plano e a atualização

```mermaid
flowchart LR
    subgraph BANDEJA["Ao lado do relógio"]
        BAT["Batida a cada 30 s"] --> LIM{"memória ou CPU<br/>passou do limite?"}
        LIM -- "sim" --> AGE["Otimiza sozinho<br/>(modo Automático)"]
        JOGOABRIU["Um jogo abriu"] --> MJ["Modo Jogo<br/>prepara o PC<br/>(nunca toca no jogo)"]
    end
    subgraph UPDATE["Atualização automática"]
        VJ["Baixa versao.json<br/>da última versão"] --> ASS{"assinatura RSA<br/>confere?"}
        ASS -- "sim" --> TROCA["Troca o exe<br/>na próxima abertura"]
        ASS -- "não" --> REJEITA["Rejeita o arquivo"]
        TROCA -- "a nova não abriu" --> VOLTAEXE["Volta sozinho<br/>para a versão anterior"]
    end
```

---

## 8. Onde cada coisa mora no código (para quem for mexer)

```mermaid
flowchart TD
    MW["MainWindow<br/>menu + Go(endereço)"] --> VIEWS["Views/ — uma página por classe<br/>(PageBase cuida de botão, erro e bolinha)"]
    VIEWS --> SERV["Services/ — uma classe por assunto<br/>(Tweaks, Cleaner, BenchFlow, GlpiApi…)"]
    SERV --> CORE["Core/ — Registro, histórico, JSON,<br/>log, processos, P/Invoke"]
    VIEWS --> CTRL["Controls/ — blocos, abas,<br/>ícones, BusyCursor"]
    MW --> TEMAS["Themes/ — cores (claro/escuro),<br/>medidas, estilos (mãozinha!)"]
    BENCHV["Views/Bench/ — uma classe<br/>por etapa da bancada"] --> SERV
```

O guia completo de regras e comandos é o `CLAUDE.md`; o projeto da bancada, decisão por
decisão, é o `ARQUITETURA-BANCADA.md`.
