# Compuword Optimizer (código: CMOptimizer)

App da Compuword que otimiza, limpa e diagnostica o Windows. Versão atual: **2.0.1**. Há também um app Android (1.0.0), em projeto separado.
Mapa visual do app (fluxogramas de navegação e dos fluxos): **`MAPA-DO-APP.md`**.

O **nome exibido** é "Compuword Optimizer" (decisão do Gabriel, 29/12/2026): janela, menu, bandeja, mensagens, relatórios e instalador. **"CMOptimizer" segue como nome técnico** e NÃO muda: exe e pastas (`CMOptimizer.exe`, `%LocalAppData%\CMOptimizer`, `ProgramData`), chaves de Registro, mutexes/pipes (`Local\CMOptimizer.*`), o salt de `Secret`, o valor da inicialização automática, o prefixo do perfil Wi-Fi temporário e o texto assinado do `Updater` (mudar esse quebra a verificação RSA das versões publicadas).
O manual completo é o `LEIA-ME.md`. Leia a seção do assunto antes de mexer nele.

## Regras de trabalho

- **Docs vivos (pedido do Gabriel, 29/12)**: toda entrega atualiza, no mesmo commit, o que mudou em **três** arquivos — este `CLAUDE.md` (na seção pertinente; não é changelog), o `ARQUITETURA-BANCADA.md` (projeto vivo da bancada e das features grandes) e o **`MAPA-DO-APP.md`** (fluxogramas Mermaid do app inteiro: se a mudança criar/mover página, aba ou fluxo, o desenho muda junto).
- Interface, mensagens, registros, comentários e nomes de teste em **português do Brasil**. Identificadores de código em inglês (no Android, em português).
- Nunca publique, mostre ou versione `chave/` (assina as atualizações). Ela só existe no PC `nvme-intel`, com as versões antigas.
- O repositório público recebe só programas, instaladores, fichas assinadas e README. **O código-fonte não vai para lá.**
- Não envie inventários de teste ao GLPI real nem mensagens de teste ao WhatsApp da empresa.
- O app é parecido em funções com o PC Manager e o TL Optimizer, mas não copia marca nem visual deles.

## Tecnologia

- C# (`LangVersion latest`, `Nullable enable`, sem `ImplicitUsings`), WPF, **.NET Framework 4.8**.
- Um `.exe` só, sem DLL nem `.config` ao lado. LibreHardwareMonitor e dependências vão como recurso embutido.
- Windows 7 SP1 ao 11, x64 e x32. API nova do Windows precisa de `Supported`, checagem de versão ou captura de `EntryPointNotFoundException`.
- Instalador NSIS. Testes NUnitLite.

## Comandos (Windows)

Requisitos: `winget install Microsoft.DotNet.SDK.10` e, para os instaladores, `winget install NSIS.NSIS`.

```bat
dotnet build src\CMOptimizer -c Release                 :: x64, em src\CMOptimizer\bin\Release\net48
dotnet build src\CMOptimizer -c Release -p:Arq=x32      :: 32 bits
src\CMOptimizer\bin\Release\net48\CMOptimizer.exe       :: executar
compilar.bat                                            :: os dois portáteis, em saida\
testar.bat                                              :: todos os testes
dotnet run --project tests\CMOptimizer.Tests -c Release -- --workers=1 --noresult --test=CMOptimizer.Tests.CalmTests
powershell -ExecutionPolicy Bypass -File ferramentas\publicar.ps1 -SemEnviar   :: tudo assinado, sem publicar
publicar.bat                                            :: compila, assina e publica no GitHub (pede a chave)
```

- `-p:Previa=true` compila a variante com dados de exemplo, que fotografa as telas (`--fotos`) e aceita as variáveis `CMO_*` para trocar servidores.
- `CMOPTIMIZER_DADOS=<pasta>` muda a pasta de dados. Os testes usam isso.
- Versão nova: mude `<Version>` no `.csproj` e os exemplos do `LEIA-ME.md`.
- Argumentos: `--bandeja`, `--pagina <id>`, `--comum`, `--fechar`, `--bancada` (liga a página Bancada); internos: `--sensores`, `--espera`, `--atualizado`, `--trocar-versao`.

## Pastas

```
src/CMOptimizer/
  Program.cs       Main: decide o que não precisa de janela antes de carregar o WPF
  App.xaml.cs      Instância única, janela, tema, atualização
  Background.cs    Ícone da bandeja, batida de 30 s, atalho, cuidado automático
  MainWindow.*     Menu e navegação (Create: id da página -> classe)
  Compuword.cs     Site, WhatsApp, GLPI, CRM, repositório e chave pública
  Core/            Registro, histórico, arquivos, JSON, log, processos, P/Invoke (Native.cs), Calm
  Services/        Uma classe por assunto
  Views/           Páginas (PageBase), bandeja (TrayPanel), boas-vindas, pesquisa (AppSearch)
  Views/Bench/     As abas da página Bancada (uma classe por etapa)
  Controls/        Blocos, abas, ícones (IconData.g.cs é gerado), tema
  Themes/          Cores (Dark, Light), medidas (Full, Compact), estilos
tests/CMOptimizer.Tests/   Testes; tests/Previa/ gera as fotos
instalador/        CMOptimizer.nsi (Setup e, com COMPLETO, Setup-Completo)
ferramentas/       publicar.ps1 e geradores de ícones, imagens e sons
kit/               Pasta autossuficiente da bancada (exe + ferramentas), para pendrive
docs/api/          Contratos OpenAPI (GLPI, CRM, versao.json) + Swagger UI (index.html)
```

Dados do usuário: `%LocalAppData%\CMOptimizer` (configurações, histórico, medidas e `registros\*.log`).

## Arquitetura

- **`AppServices.Current`** reúne os serviços, sem contêiner de injeção. Nas páginas, use `S`, `Shell` e `Settings` da `PageBase`.
- **`ChangeHistory`** (`Core/Changes.cs`): toda mudança do sistema passa por `Apply(fonte, título, tx => tx.Set(...))` e pode ser desfeita. O que não é Registro usa `tx.Custom` com um tratador em `CustomUndo`. Nunca escreva no Registro por fora.
- **`IRegistryStore`**: `WindowsRegistry` no app e `MemoryRegistry` nos testes.
- **Ajustes**: um item em `Services/TweakCatalog.cs` já entra na página, na busca e no desfazer. O Turbo (`Turbo.cs`) escolhe os recomendados pelas peças do PC.
- **Janela completa e compacta** usam as mesmas páginas. Só mudam as medidas e os grupos de `Views/PageGroups.cs`.
- **Sensores**: processo auxiliar (`--sensores`) que só lê quando recebe um byte e fecha após 2 min sem uso. Exige administrador e o driver PawnIO, instalado a pedido.
- **Atualização**: `Updater` lê `versao.json` ou `versao-x32.json` da última versão, confere RSA-3072/SHA-256 e troca o `.exe`, com volta à versão anterior se a nova não abrir.
- **Suporte**: WhatsApp, GLPI Agent (winget ou MSI com SHA-256 fixo) com `TAG=SuporteOS`, e CRM opcional.
- **Modo Jogo**: não toca no processo do jogo nem em anti-cheat (`GameGuard`).
- **Bancada** (`--bancada`): a página dos testes técnicos da loja — etapas e retomada em `Services/BenchFlow`, atendimento em `BenchContext`, envio ao GLPI pela API REST (`GlpiApi`). O projeto inteiro, as decisões e as pendências estão no **`ARQUITETURA-BANCADA.md`**: alimente esse arquivo a cada mudança na bancada.
- **Pesquisa global** (Ctrl+F, `Views/AppSearch.cs`): indexa as páginas (`PageGroups`), cada ajuste (`TweakCatalog`) e as etapas da bancada (`BenchFlow`) — página, ajuste ou etapa nova entra sozinha. Apelidos de busca em `KeysOf`/`BenchKeys`; ícone pela primeira parte do endereço em `IconOf`. Padrão autosuggest: resultados a cada tecla, a lista reabre ao focar a caixa com texto.

## Decisões que não devem ser revertidas

- **Leveza**: o app não pode esquentar o PC. O que ninguém está esperando roda em `Calm.Run` (uma tarefa por vez, prioridade baixa, EcoQoS); laços longos chamam `Calm.Breathe()`. O Início espera `App.Settled()`. O exame faz 2 verificações pesadas por vez.
- Uso de GPU via `D3DKMTQueryStatistics` e de disco via `IOCTL_DISK_PERFORMANCE`. PDH é só reserva, porque `\GPU Engine(*)` é caro.
- WMI custa caro: use `PcInfo.Quick`, que lê `pecas.json` e confere uma assinatura das peças. Números lentos ficam em `Measures`.
- `Program.Main` não pode citar tipos do WPF: eles ficam em `Window()`, com `NoInlining`.
- O app nunca desliga antivírus, firewall, UAC, SmartScreen, Isolamento de Núcleo ou Windows Update. Nunca apaga senhas, cookies ou documentos.
- Dados só saem do PC quando a pessoa pede. Do VirusTotal, só hashes.
- `CrmUrl` é público dentro do `.exe`: nunca ponha senha ou token no código.

## Padrões de C#

- `namespace` com chaves, 4 espaços, `internal` por padrão, `sealed` quando não há herança, campos `_assim`. Prefira tuplas, padrões e membros `=>`.
- `/// <summary>` curto em português explica o **porquê**, não o óbvio.
- Botões: `await Do(botão, async () => ...)` da `PageBase` cuida de cancelamento, permissão e erro.
- Trabalho demorado fora da linha da tela. Timers e eventos ligados em `OnShow` são desligados em `OnHide`.
- Capture exceções específicas. Erro para a pessoa em frase simples; detalhe em `Log.Error`.
- Formatação por `Fmt` (`Bytes`, `Percent`, `Count`). JSON por `Core/Json.cs`. Processos externos por `Runner`, com caminho completo.
- XAML: cores só por recurso do tema, teste em claro e escuro. Azul-marinho e ciano, títulos em Barlow Semi Condensed, blocos quadrados.
- Testes: nome em português com `_`, sem tocar no Registro real nem na internet. Dados injetados por construtor ou `Samples`.

## Android (projeto separado, `CMOptimizer-Android`)

- Kotlin, Compose, `minSdk 24`, `targetSdk 36`, distribuído em APK. Pacote `br.com.compuword.cmoptimizer`.
- `dados/` tem as regras (sem tela) e `telas/` tem a interface sem estado. `Modelo.kt` liga os dois. Endereços em `Compuword.kt`.
- `gradle :app:testDebugUnitTest` e `gradle :app:assembleRelease` (Gradle 8.14, JDK 21, SDK 36). Fotos em `app/build/fotos`.
- A chave de `chave/` é outra. Sem ela, não dá para atualizar os celulares.

## Falta fazer

1. **GitHub**: criar `compuword/cmoptimizer` público, sem arquivos, e publicar com `publicar.bat` no `nvme-intel`. Sem isso, a atualização automática não encontra nada.
2. **CRM**: preencher `CrmUrl` quando a API existir. O contrato está em "Ligar o CRM", no `LEIA-ME.md`.
3. **Conferir em Windows real**: os testes foram em Wine. Validar GPU e disco por leitura direta, EcoQoS, remoção de driver, Modo Jogo e DNS.
4. **Calor no `avell-01`** (i7-7700HQ): na 2.0.1 o app usou 0,6 s de processador nos primeiros 15 s; o pico de 95 °C veio com o instalador da NVIDIA. Reconferir após reiniciar e limpar a ventoinha.
5. **Android**: testar em celular real, inclusive a medição de velocidade; criar a atualização automática; registrar a Compuword como desenvolvedora no Google antes de 2027.
6. **Assinatura de código (Authenticode)**: não há. O SmartScreen pode avisar ao instalar.
7. **Git**: o desenvolvimento vive em `Buenohy/compuwordor-optimizer` (GitHub, público por decisão do Gabriel em 27/12) — trabalho na branch `bancada`, PRs para `master`, commit + push a cada entrega. O `.gitignore` deixa `chave/` e `saida/` de fora (a regra de nunca versionar `chave/` continua valendo). O repositório de distribuição das atualizações (item 1) é outro e segue pendente.
