# CMOptimizer

Programa para Windows que limpa, examina, ajusta e conserta o PC, prepara ele para os jogos, cuida de tudo em segundo plano e tem um botão de suporte da Compuword. Funciona no Windows 7 SP1 ou mais novo, de 64 ou de 32 bits.

## Instalar

| Arquivo | Para quem |
|---|---|
| `CMOptimizer-2.0.0-x64-Setup.exe` | Quase todos. Se faltar o .NET Framework 4.8, baixa da Microsoft |
| `CMOptimizer-2.0.0-x64-Setup-Completo.exe` | PCs antigos ou com internet ruim. Já traz o .NET 4.8 e o GLPI Agent |
| `CMOptimizer-2.0.0-x64-Portable.exe` | Usar sem instalar. Precisa do .NET 4.8, que já vem no Windows 10 (1903 ou mais novo) e no 11 |

Os mesmos três existem com **x32** no nome, para Windows de 32 bits. Todo Windows 11 e quase todo PC dos últimos dez anos é x64; na dúvida, veja em Configurações, Sistema, Sobre, **Tipo de sistema**. Os instaladores avisam se forem os errados e dizem qual usar.

O instalador pergunta para quem instalar:

- **Só para mim:** não pede administrador, e as versões novas entram sozinhas.
- **Para todos:** pede administrador agora e a cada versão nova.

Se uma versão mais velha estiver aberta, mesmo de outra pasta, ela fecha quando a nova abre, e quem passa a abrir com o Windows é a nova.

Sem perguntas, para instalar em vários PCs: `CMOptimizer-2.0.0-x64-Setup.exe /S` (só para a conta) ou `/S /TODOS` (para todos, num terminal de administrador). `/ATALHO=0` não cria o atalho na área de trabalho.

Depois de instalado, o app abre com o Windows e fica ao lado do relógio (veja **Otimização automática**). Na instalação silenciosa, isso começa quando a pessoa entra no Windows de novo.

O programa e os instaladores não têm assinatura digital de editor, então o Windows pode mostrar "O Windows protegeu o computador". Clique em **Mais informações** e em **Executar assim mesmo**. Se o Controle Inteligente de Aplicativos estiver ligado, ele bloqueia qualquer programa sem essa assinatura.

O app abre no modo comum. Itens com um escudo precisam de administrador; ao usar um deles, o app oferece reabrir na mesma página.

## Janela completa ou compacta

O botão **Modo compacto**, no alto da janela, troca para uma janela pequena, no formato de aplicativo de celular: menu de ícones à esquerda, as páginas juntas em grupos e uma tela inicial com o botão Otimizar e um cartão para cada página mais usada. O botão de setas volta para a janela completa, e a escolha fica guardada (também está em Configurações).

Nas duas, tudo funciona igual. Em telas pequenas, onde a janela completa não cabe, o app já começa compacto.

## Primeira abertura

O app pergunta para que serve o PC (mais quadros por segundo, resposta rápida, internet estável, tudo isso ou trabalho e estudo), lê as peças e explica como se comporta. Nada muda no Windows nessa hora. O objetivo escolhido decide o que o **Turbo** sugere e pode ser trocado depois. Para rever, use Configurações, **Boas-vindas**.

## Painel ao lado do relógio

Um clique no ícone do CMOptimizer, com qualquer botão, abre o painel; dois cliques abrem o app. Nele ficam:

- memória, processador e placa de vídeo de agora, com a temperatura quando o PC informa;
- **Reduzir memória**, na hora ou sozinho a cada 15, 30 ou 60 minutos;
- as chaves da otimização automática, do Modo Jogo e da barra na área de trabalho;
- a partida em andamento, com **Encerrar**;
- abrir o app, pedir suporte e **Sair**.

Clicar fora ou apertar Esc fecha o painel. Em Configurações dá para escolher um atalho de teclado que mostra ou esconde a janela. Ele começa desligado: Ctrl + Shift + M, por exemplo, é o mudo do microfone no Teams e no Discord.

## Turbo

Junta, numa página só, os ajustes do Windows que fazem diferença neste PC. A lista muda com o objetivo e com as peças: notebook não recebe o que gasta bateria, HD não recebe o que é de SSD, e o que a placa de rede não tem não aparece.

- **Sugeridos** vêm marcados. **Opcionais** dependem de gosto. **Avançados** ganham pouco e podem piorar outra coisa; nunca vêm marcados.
- Antes de aplicar, o Windows cria um ponto de restauração (dá para desligar em Configurações) e o app guarda os valores. Cada item tem o seu **Desfazer**.
- Se uma atualização do Windows trocar um ajuste, a página avisa e oferece aplicar de novo.

Ficaram de fora ajustes que circulam na internet e não ajudam ou fazem mal: desligar o Defender, o Isolamento de Núcleo ou o Windows Update, mexer no relógio do sistema pelo `bcdedit` (a Microsoft documenta só para depuração) e valores que o Windows ignora.

## Modo Jogo

Desligado até a pessoa ligar. Quando um jogo vem para a frente, o app troca o plano de energia para alto desempenho, segura os programas de fundo e libera memória; quando o jogo fecha, volta tudo. Também pode fechar os programas que você escolher e abrir de novo depois.

- Ele reconhece os jogos da Steam, Epic, GOG, Ubisoft, Xbox, EA, Riot e Battle.net, os que o Windows anota e os que você adicionar. Outros programas em tela cheia contam como jogo, menos vídeo, navegador e acesso remoto.
- Não toca no jogo nem no que protege contra trapaça, e deixa de fora as lojas (Steam, Epic e outras), chamadas, gravação e o que você protegeu em Processos.
- Na bateria, o plano de energia não muda.
- Se o PC desligar no meio de uma partida, o app desfaz tudo na próxima vez que abrir.
- A aba **Relógio do Windows** mostra e segura a precisão do temporizador. No Windows 10 desde a versão 2004, isso só vale para o próprio app; no 11, há uma opção para valer para todos.

## Ajustes por app

Mostra os programas conhecidos que estão no PC (navegadores, Discord, Steam, Spotify, OneDrive e outros), com o cache que dá para apagar e as opções que pesam: abrir com o Windows, continuar rodando depois de fechado, usar a placa de vídeo. No Chrome e no Edge, isso usa as políticas do próprio navegador, que passa a mostrar "gerenciado pela organização"; o aviso some quando tudo volta ao padrão. No Discord, na Steam e no Spotify, o app muda só a opção no arquivo de preferências e guarda uma cópia do arquivo ao lado.

## Otimização automática

Ligada desde a primeira vez que o app abre. Ele fica ao lado do relógio, dá uma olhada no PC a cada 30 segundos e age quando algo passa do limite:

| O que vigia | Quando age | O que faz |
|---|---|---|
| Memória | Acima de 80% por 2 minutos | Devolve ao Windows a memória parada dos apps em segundo plano. Se render pouco ou encher de novo logo, espera cada vez mais antes de tentar outra vez (até 4 horas) |
| Temporários | Acima de 1 GB | Apaga os que estão parados há mais de um dia |
| Disco do Windows | Quase cheio: menos de 10 GB livres, ou menos de 5% e de 50 GB | Limpa também os caches dos apps e navegadores que estiverem fechados, no máximo uma vez por dia |
| Processador | Acima de 85% por mais de um minuto | Baixa a prioridade de quem pesa em segundo plano e devolve quando o programa sossega ou vem para a frente |

Na página **Automático** dá para mudar os limites, desligar cada parte e ver o que ela já fez e por quê.

A redução de memória com hora marcada, do painel, é à parte: funciona até com a otimização automática desligada.

O que ela nunca faz: fechar programas, esvaziar a Lixeira, apagar documentos (nem os que ficaram nos temporários), tocar no que você desmarcou na página Limpeza ou mexer na prioridade durante uma chamada. Com jogo em tela cheia ou apresentação, a limpeza do disco espera e os avisos não aparecem.

- **Encerrar o app:** clique no ícone ao lado do relógio, **Sair**. Fechar a janela não encerra.
- **Desligar:** a chave **Otimização automática**, no painel do ícone ou no alto da página.
- **Deixar um programa de fora:** em Processos, menu **...** do programa, **Nunca otimizar este programa**.
- Em segundo plano o app roda sem administrador, para não pedir autorização a cada vez que o Windows liga. Por isso, a pasta de temporários do próprio Windows só é limpa quando o app está aberto como administrador.
- Rodando de um pendrive, da rede ou de dentro de um ZIP, nada disso liga sozinho.

Os valores iniciais ficam em `src/CMOptimizer/Core/AppSettings.cs`, e as regras, em `Services/AutoCare.cs`.

## O que tem em cada página

| Página | O que faz |
|---|---|
| Início | Processador, memória, placa de vídeo e internet ao vivo, "Otimizar agora", os primeiros passos, resumo do Turbo e do exame |
| Este PC | Ficha completa: peças, placa-mãe e BIOS, monitores, rede e energia; dicas (memória ou monitor abaixo do que aceitam) e reiniciar direto na BIOS |
| Exame de saúde | 13 verificações (14 com bateria): discos, temperatura, memória, antivírus, firewall, atualizações, drivers, telas azuis e outras |
| Temperatura | Processador, memória, placa de vídeo, SSD, NVMe e HD, a cada dois segundos |
| Turbo | Os ajustes do Windows que valem a pena neste PC, em grupos, com um botão para aplicar |
| Modo Jogo | O que muda durante o jogo, os jogos encontrados, as últimas partidas e o relógio do Windows |
| Ajustes por app | Cache e opções de cada programa |
| Memória | O último minuto, quem usa mais, reduzir agora ou de tempos em tempos |
| Automático | O que a otimização em segundo plano vê agora, os limites e o que já fez |
| Processos | Programas abertos somados, separados em aplicativos, segundo plano e Windows; encerrar, prioridade, modo de eficiência |
| Inicialização | Apps, tarefas agendadas e serviços que abrem com o Windows |
| Ajustes do Windows | Modo de Jogo, otimizações para jogos em janela, Bing e Store fora da pesquisa, anúncios, privacidade, rede, barra de tarefas, Explorador |
| Limpeza | Temporários, cache de navegadores, apps, jogos e ferramentas de programação |
| Armazenamento | Mapa do disco, arquivos grandes, duplicados e Downloads |
| Aplicativos | Desinstalar, procurar restos, tirar os apps que vieram com o Windows e escolher aplicativos padrão |
| Windows Update | Procurar e instalar atualizações, histórico |
| Drivers | A versão instalada, a mais nova que a Microsoft publica, e o botão para atualizar ou remover cada um |
| Segurança | Estado de cada proteção e verificação pelo Microsoft Defender |
| VirusTotal | Processos estranhos em execução, neste PC e pelo hash no VirusTotal |
| Rede | O caminho até a internet com o tempo de cada trecho, teste passo a passo, velocidade, comparação e troca de DNS, consertos e quem usa a internet |
| Reparo | Barra de tarefas, SFC, DISM, CHKDSK, Windows Update, som, impressora e **Mudanças feitas** (desfazer) |
| Backups | Criar, usar e apagar pontos de restauração; exportar o registro do que o app mudou |
| Ferramentas | Captura, copiar texto da tela, atalhos do Windows e links seus; **Verificar o Windows** (DISM e SFC só olhando) |
| Suporte | Conversa no WhatsApp da Compuword, envio dos dados do computador e perguntas frequentes |

No Windows 7 e no 8.1, o app esconde o que esses sistemas não têm (ajustes do Windows 10 e 11, apps da Store, leitor de texto da tela, reparo pelo DISM no 7) e abre o Painel de Controle no lugar das Configurações.

## Temperatura

| Peça | O que precisa |
|---|---|
| Placa de vídeo | Nada. É a mesma leitura do Gerenciador de Tarefas (Windows 10 1803 ou mais novo) |
| SSD NVMe | Nada |
| SSD e HD SATA | App aberto como administrador |
| Processador | Leitor de sensores instalado, app como administrador e Windows 10 1809 ou mais novo |
| Memória | O mesmo do processador, e pentes com sensor: os DDR5 têm; a maioria dos DDR4, não |

No Windows de 32 bits, o processador e a memória ficam sem leitura: o leitor de sensores só existe para 64 bits.

O Windows não informa a temperatura do processador nem da memória. O botão **Instalar leitor** baixa o PawnIO 2.2.0, um driver gratuito, de código aberto e assinado, do endereço oficial, e confere o SHA-256 antes de instalar. Nada é instalado sem esse clique, e ele sai por **Aplicativos**, como qualquer programa.

A leitura do processador roda num processo separado (`CMOptimizer.exe --sensores`), que fecha sozinho quando ninguém está olhando. Quando falta alguma leitura, o registro do app (Configurações, **Abrir pasta**) mostra os sensores que ele encontrou.

## Drivers

Ao abrir a página, o app compara o driver de cada dispositivo, pelo identificador da peça, com o Windows Update e com o Catálogo do Microsoft Update, o site onde a Microsoft guarda os drivers que publica. A comparação vale por três dias; **Comparar de novo** refaz na hora.

Uma versão só aparece como mais nova se tiver número maior, data que não volte no tempo, tiver sido publicada para este Windows e servir para o modelo exato da peça. **Fora do catálogo** quer dizer que a Microsoft não tem aquele driver: veja no site do fabricante, pelos três pontos da linha.

**Atualizar** cria um ponto de restauração, baixa o pacote da Microsoft, confere o SHA-256 e entrega ao Windows, que confere a assinatura e instala. Se o Windows preferir o driver atual, ele fica e a linha diz isso. Para voltar atrás: Gerenciador de Dispositivos, Propriedades, Driver, **Reverter Driver**.

**Remover** (a lixeira da linha; na janela compacta, nos três pontos) desinstala o driver do fabricante. O app pergunta antes e diz o que acontece com a peça. Ela passa a usar o driver do próprio Windows, se houver um; o Windows Update pode trazer outro depois.

- Antes de remover, o app guarda uma cópia do driver. **Devolver**, na mesma linha, o instala de novo, mesmo sem internet. Depois disso a cópia é apagada; para apagar antes, use os três pontos.
- Drivers com mais de 500 MB, como os de placa de vídeo, saem sem cópia. A pergunta avisa.
- O app não remove firmware, os drivers do próprio Windows nem os que levam até o disco interno (sem estes, o Windows pode não ligar mais).

Sobre a comparação:

- NVIDIA, AMD e Intel costumam publicar o driver de vídeo antes no site delas.
- O DriverIdentifier não tem consulta aberta para outros programas; o catálogo faz a mesma comparação e só traz arquivos da Microsoft.
- O catálogo também não tem API: o app lê a página. Se a Microsoft mudar o site, a comparação passa a usar só o Windows Update, e o app avisa.

## Suporte

Ao tocar em **Pedir suporte**, o app:

1. Abre o WhatsApp da Compuword com a mensagem pronta (nome, telefone, individual ou empresa, computador e versão do Windows). O WhatsApp não deixa um programa enviar sozinho: a pessoa toca em Enviar.
2. Envia os dados do computador para o GLPI com a `TAG=SuporteOS`, se a pessoa deixar a opção marcada e autorizar no aviso do Windows:
   - O GLPI Agent já está no PC: roda uma vez com a TAG do suporte. A configuração dele não muda.
   - Windows 10 (1809 ou mais novo) ou 11 com winget: `winget install GLPI-Project.GLPI-Agent --silent ... --custom 'SERVER=... TAG=SuporteOS RUNNOW=1'`.
   - Sem winget: tenta ativar o que vem com o Windows. Se não houver, instala o agente pelo MSI oficial, com os mesmos parâmetros, e em seguida instala o winget (mais de 200 MB).
   - Windows 7, 8.1 e 10 anteriores ao 1809: MSI oficial, porque o winget não funciona neles.
   - Windows de 32 bits: MSI oficial do GLPI Agent 1.7.3. A série 1.7 foi a última com versão de 32 bits.
3. Abre um chamado no CRM, quando ele estiver ligado (abaixo).

Telefone, servidor do GLPI, TAG e site ficam em `src/CMOptimizer/Compuword.cs`.

### Ligar o CRM

Coloque o endereço da API em `CrmUrl`, no mesmo arquivo, e publique uma versão. O app envia:

```
POST <CrmUrl>
Content-Type: application/json; charset=utf-8

{
  "origem": "CMOptimizer",
  "nome": "Maria Souza",
  "telefone": "5511987654321",
  "tipo": "empresa",                      // ou "individual"
  "empresa": "Padaria Central",           // vazio se individual
  "computador": "RECEPCAO-01",
  "windows": "Windows 11 Pro 25H2",
  "versao_app": "2.0.0",
  "criado_em": "2026-12-23T00:30:00-03:00"
}
```

A resposta esperada é `201` com `{"numero": "1234"}`; o número aparece para o cliente. Qualquer erro vira um aviso, e o pedido segue pelo WhatsApp.

O endereço fica dentro do programa, e qualquer pessoa pode descobri-lo. Por isso, a rota precisa aceitar **só a criação** de chamados, limitar pedidos por IP e conferir cada campo no servidor. Não coloque senha nem chave da API no app.

## VirusTotal

**Conferir processos** funciona em duas partes:

1. **Neste PC, sem chave:** aponta programa com nome de peça do Windows fora da pasta do Windows, nome parecido com o de uma peça (`svch0st.exe`), extensão disfarçada (`boleto.pdf.exe`), rodando da Lixeira ou dos temporários sem assinatura, ou com a assinatura quebrada.
2. **No VirusTotal, com a sua chave gratuita:** calcula o SHA-256 de cada programa aberto e pergunta quantos antivírus o acusam. Só o hash é enviado, nunca o arquivo. A chave fica protegida pelo Windows (DPAPI).

O resultado também aparece na coluna **Conferência**, em Processos, e no cartão **Processos em execução**, em Segurança.

A conta gratuita aceita 4 consultas por minuto e 500 por dia, e os termos do VirusTotal não permitem usá-la em produtos ou serviços comerciais. Para atender clientes com essa página, contrate a API Premium.

## Atualização automática

Ao abrir, e a cada 6 horas na bandeja, o app lê `versao.json` (no x32, `versao-x32.json`) da última publicação em `github.com/compuword/cmoptimizer`. Se houver versão mais nova, baixa, confere e troca. Se a pessoa ainda não começou a usar a janela, o app reabre sozinho na versão nova; senão, mostra uma barra com **Reabrir agora**. Uma versão que fecha logo ao abrir é desfeita, e o app volta para a anterior.

O portátil leva a versão no nome, então muda de nome depois de atualizar: `CMOptimizer-2.0.0-x64-Portable.exe` vira `CMOptimizer-2.1.0-x64-Portable.exe`, por exemplo. Os atalhos da área de trabalho, do menu Iniciar e da barra de tarefas acompanham. Se você deu outro nome ao arquivo, ele continua com o seu.

O app só aceita versões assinadas com a chave da Compuword. A parte privada fica na pasta `chave`:

- **Faça uma cópia dela num lugar seguro**, fora deste computador. Sem ela, os CMOptimizer instalados não aceitam mais atualizações.
- **Nunca envie essa pasta a ninguém nem ao GitHub.** Quem tiver a chave consegue publicar um programa que todos os PCs aceitam. O `.gitignore` já a deixa de fora.

### Publicar uma versão

1. Instale uma vez: `winget install Microsoft.DotNet.SDK.10`, `winget install NSIS.NSIS` e, para enviar sem abrir o navegador, `winget install GitHub.cli` seguido de `gh auth login`.
2. Aumente `<Version>` em `src/CMOptimizer/CMOptimizer.csproj`.
3. Dê dois cliques em `publicar.bat` e escreva o que mudou.

## Desfazer

Antes de mudar qualquer configuração, o app guarda o valor que estava lá. Em **Reparo > Mudanças feitas** dá para desfazer uma mudança ou todas.

Os apps que vieram com o Windows voltam pela Microsoft Store; a página guarda o atalho de cada um que saiu.

O que a limpeza apaga não volta: por isso ela só mexe no que o Windows ou o próprio app recria. Arquivos grandes, duplicados, downloads e restos de programas vão para a Lixeira.

## O que o app nunca faz

- Desligar antivírus, firewall, UAC, SmartScreen, Isolamento de Núcleo ou Windows Update.
- Apagar senhas, cookies, histórico, favoritos ou documentos.
- Fechar programas ou esvaziar a Lixeira sozinho. A exceção são os programas que você marcar no Modo Jogo.
- Trocar o aplicativo padrão por conta própria: o Windows só aceita isso pela tela dele, então o app abre a tela no lugar certo.

Dados só saem do PC quando a pessoa pede: no **Suporte** (a página lista o que vai), no **VirusTotal** (hashes) e em **Drivers** (os identificadores das peças, para a Microsoft). Fora isso, a internet é usada para procurar versão nova, nos testes de rede e de velocidade (a comparação de DNS pergunta o endereço de 12 sites conhecidos a cada servidor), no tempo de resposta da tela inicial (um eco a cada dois segundos, só com ela aberta), no exame de saúde (para ver se há conexão), pelas ferramentas da Microsoft e nos links em que você clica.

## Onde ficam os dados

`%LOCALAPPDATA%\CMOptimizer`: configurações, histórico de mudanças, atividade da otimização automática, partidas e registros. O desinstalador pergunta se deve apagar essa pasta. As mudanças feitas no Windows continuam valendo depois da remoção; desfaça antes as que quiser.

As cópias dos drivers removidos ficam em `C:\ProgramData\CMOptimizer`, porque valem para o PC todo, e só administradores gravam lá. Saem junto, se a pessoa pedir para apagar as configurações.

## Compilar

1. Instale o .NET SDK 8 ou mais novo: `winget install Microsoft.DotNet.SDK.10`
2. Dê dois cliques em `compilar.bat`. Os portáteis x64 e x32 saem na pasta `saida`.

Para um só: `dotnet build src\CMOptimizer -c Release -p:Arq=x32`.

`testar.bat` roda os testes automáticos. Eles usam pastas temporárias, um Registro de mentira e servidores no próprio PC; o único toque no Registro real é uma chave de teste, apagada no fim.

No Visual Studio 2022, abra `CMOptimizer.sln`.

## Trocar o ícone

Substitua `src\CMOptimizer\Assets\cmoptimizer.ico` pelo seu arquivo `.ico` com o mesmo nome e compile. O atual foi redesenhado em vetor a partir da imagem pequena do logo; o desenho está em `Assets\compuword.svg` e o script que o gera, em `ferramentas\gerar_icone.py`. As imagens do instalador saem de `ferramentas\gerar_imagens_instalador.py`, e os sons, de `ferramentas\gerar_sons.py`.

## Organização do código

```
src/CMOptimizer/
  Compuword.cs  Site, WhatsApp, GLPI, CRM e atualização: os endereços da empresa
  Core/         Registro do Windows, histórico com desfazer, arquivos, internet e travas de segurança
  Services/     Uma classe por assunto: limpeza, rede, reparo, suporte, atualização...
  Views/        As páginas
  Controls/     Mapa de blocos, abas, ícones, tema
  Themes/       Cores do tema claro e escuro, medidas da janela completa e da compacta, estilos
instalador/     Roteiro do instalador (NSIS) e as imagens dele
ferramentas/    Publicação de versões e desenho dos ícones
tests/          Testes automáticos e o gerador de fotos das telas
```

As páginas são as mesmas nas duas janelas: as medidas mudam em `Themes/Full.xaml` e `Themes/Compact.xaml`, e os grupos do menu compacto ficam em `Views/PageGroups.cs`.

Para criar um ajuste novo, adicione um item em `Services/TweakCatalog.cs`: ele aparece na página, entra na busca e já pode ser desfeito.

## Licenças

Ícones: Phosphor Icons (MIT). Letra dos títulos: Barlow Semi Condensed (SIL Open Font License). Os textos das licenças estão em `src/CMOptimizer/Assets`. O instalador completo leva o .NET Framework 4.8, da Microsoft, e o GLPI Agent, da Teclib' (GPL-2.0; o 1.17 no x64 e o 1.7.3 no x32), sem alterações; o código-fonte do agente acompanha cada publicação.

Dentro do programa vão, sem alterações, LibreHardwareMonitorLib 0.9.6, RAMSPDToolkit-NDD 1.4.2 e BlackSharp.Core 1.0.7 (MPL 2.0) e quatro bibliotecas .NET da Microsoft (MIT). Os endereços do código-fonte estão em `src/CMOptimizer/Assets/LICENSE-Sensores.txt`. O PawnIO não vai junto: é baixado do site dele quando a pessoa pede.
