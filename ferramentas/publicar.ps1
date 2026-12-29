<#
  Prepara e publica uma versão do CMOptimizer no GitHub.

  1. Aumente <Version> em src/CMOptimizer/CMOptimizer.csproj.
  2. Rode publicar.bat e escreva o que mudou.

  O que ele faz: compila para 64 e 32 bits, monta os instaladores, assina a versão com a chave da pasta "chave" e envia
  tudo para o GitHub.
  Os CMOptimizer instalados encontram a versão nova na próxima vez que abrirem.
#>
param(
  [string]$Notas = '',
  # Pasta com a chave de assinatura; por padrão, "chave" na raiz do projeto.
  [string]$Chave = '',
  # Só prepara os arquivos na pasta "saida", sem enviar.
  [switch]$SemEnviar
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$raiz = Split-Path $PSScriptRoot -Parent
$saida = Join-Path $raiz 'saida'
$baixados = Join-Path (Join-Path $raiz 'instalador') 'baixados'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072

function Etapa($texto) { Write-Host ''; Write-Host $texto -ForegroundColor Cyan }
function Parar($texto) { Write-Host ''; Write-Host $texto -ForegroundColor Yellow; exit 1 }
function Sha256($arquivo) { (Get-FileHash -LiteralPath $arquivo -Algorithm SHA256).Hash.ToLowerInvariant() }

# Roda um comando sem mostrar a resposta e diz se deu certo.
function Quieto([scriptblock]$comando) { $ErrorActionPreference = 'Continue'; & $comando 2>$null | Out-Null; $LASTEXITCODE -eq 0 }

function Texto($resposta) { if ($resposta.Content -is [byte[]]) { [Text.Encoding]::UTF8.GetString($resposta.Content) } else { $resposta.Content } }

function Baixar($endereco, $nome, $sha) {
  $destino = Join-Path $baixados $nome
  if (-not (Test-Path -LiteralPath $destino) -or (Sha256 $destino) -ne $sha) {
    Write-Host "Baixando $nome"
    New-Item -ItemType Directory -Force -Path $baixados | Out-Null
    Invoke-WebRequest -Uri $endereco -OutFile $destino -UseBasicParsing
    if ((Sha256 $destino) -ne $sha) { Remove-Item -LiteralPath $destino; Parar "$nome não confere com o arquivo original. Tente de novo." }
  }
  $destino
}

# ---------- versão e endereços, lidos do próprio código ----------
$versao = ([xml](Get-Content -LiteralPath (Join-Path $raiz 'src/CMOptimizer/CMOptimizer.csproj') -Raw -Encoding UTF8)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$codigo = Get-Content -LiteralPath (Join-Path $raiz 'src/CMOptimizer/Compuword.cs') -Raw -Encoding UTF8
function Constante($nome, $padrao) { if ($codigo -match "$nome[^;]*?`"($padrao)`"") { $Matches[1] } else { Parar "Não encontrei $nome em Compuword.cs." } }
$repositorio = Constante 'Repository' '[^"]+'
$publica = Constante 'UpdateKey' '<RSAKeyValue>[^"]+'
$agentes = @{
  x64 = @{ msi = (Constante 'AgentMsi64' 'https://[^"]+'); sha = (Constante 'AgentSha64' '[0-9a-f]{64}') }
  x32 = @{ msi = (Constante 'AgentMsi32' 'https://[^"]+'); sha = (Constante 'AgentSha32' '[0-9a-f]{64}') }
}
Etapa "CMOptimizer $versao, para github.com/$repositorio"

# ---------- o que precisa estar instalado ----------
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Parar "Falta o .NET SDK. Instale com:  winget install Microsoft.DotNet.SDK.10" }
$nsis = @((Get-Command makensis -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source), "${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe") | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $nsis) { Parar "Falta o NSIS, que monta o instalador. Instale com:  winget install NSIS.NSIS" }
if (-not $Chave) { $Chave = Join-Path (Join-Path $raiz 'chave') 'assinatura-privada.xml' }
if (-not (Test-Path -LiteralPath $Chave)) { Parar "Não encontrei a chave de assinatura em $Chave. Sem ela, os CMOptimizer instalados recusam a versão nova. Recupere da cópia de segurança." }

# ---------- já existe essa versão? ----------
try {
  $publicada = (Texto (Invoke-WebRequest -Uri "https://github.com/$repositorio/releases/latest/download/versao.json" -UseBasicParsing -TimeoutSec 20) | ConvertFrom-Json).versao
  if ([version]$versao -le [version]$publicada) { Parar "A versão $publicada já está publicada. Aumente <Version> em src/CMOptimizer/CMOptimizer.csproj e rode de novo." }
} catch { Write-Host 'Nenhuma versão publicada ainda.' }

if (-not $Notas -and -not $SemEnviar) { $Notas = Read-Host 'O que mudou nesta versão' }
$Notas = $Notas.Replace("`r", '').Trim()

# ---------- assinatura ----------
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider
$rsa.PersistKeyInCsp = $false
$rsa.FromXmlString((Get-Content -LiteralPath $Chave -Raw))
$confere = New-Object Security.Cryptography.RSACryptoServiceProvider
$confere.PersistKeyInCsp = $false
$confere.FromXmlString($publica)

# A ficha que os CMOptimizer instalados leem para saber que há versão nova.
function Assinar($programa, $nome) {
  $ficha = [ordered]@{ versao = $versao; arquivo = (Split-Path $programa -Leaf); tamanho = (Get-Item -LiteralPath $programa).Length; sha256 = Sha256 $programa; notas = $Notas; assinatura = '' }
  $texto = [Text.Encoding]::UTF8.GetBytes((@('CMOptimizer', $ficha.versao, $ficha.arquivo, "$($ficha.tamanho)", $ficha.sha256, $ficha.notas) -join "`n"))
  $assinatura = $rsa.SignData($texto, 'SHA256')
  if (-not $confere.VerifyData($texto, 'SHA256', $assinatura)) { Parar 'Esta chave não é a que o CMOptimizer conhece (UpdateKey, em Compuword.cs). Os PCs recusariam a versão.' }
  $ficha.assinatura = [Convert]::ToBase64String($assinatura)
  [IO.File]::WriteAllText((Join-Path $saida $nome), ($ficha | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
}

# ---------- programa, instaladores e ficha de cada arquitetura ----------
if (Test-Path -LiteralPath $saida) { Get-ChildItem -LiteralPath $saida -File | Remove-Item -Force }
$net = Baixar 'https://download.visualstudio.microsoft.com/download/pr/7afca223-55d2-470a-8edc-6a1739ae3252/abd170b4b0ec15ad0222a809b761a036/ndp48-x86-x64-allos-enu.exe' 'ndp48-x86-x64-allos-enu.exe' '95889d6de3f2070c07790ad6cf2000d33d9a1bdfc6a381725ab82ab1c314fd53'
$roteiro = Join-Path (Join-Path $raiz 'instalador') 'CMOptimizer.nsi'
foreach ($arq in 'x64', 'x32') {
  Etapa "Compilando o $arq"
  & dotnet build (Join-Path $raiz 'src/CMOptimizer') -c Release "-p:Arq=$arq" "-p:Entrega=$saida" -v q --nologo
  if ($LASTEXITCODE -ne 0) { Parar 'A compilação falhou. Veja o erro acima.' }
  $programa = Join-Path $saida "CMOptimizer-$versao-$arq-Portable.exe"
  $compilada = [Reflection.AssemblyName]::GetAssemblyName($programa).Version.ToString(3)
  if ($compilada -ne $versao) { Parar "O programa saiu como versão $compilada, e o projeto diz $versao." }
  $bytes = [IO.File]::ReadAllBytes($programa)
  $maquina = [BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 0x3C) + 4)
  if ($maquina -ne $(if ($arq -eq 'x64') { 0x8664 } else { 0x14C })) { Parar "O programa $arq saiu na arquitetura errada." }

  Etapa "Montando os instaladores do $arq"
  $msi = Baixar $agentes[$arq].msi (Split-Path $agentes[$arq].msi -Leaf) $agentes[$arq].sha
  $comum = @('-V2', "-DVERSAO=$versao", "-DARQ=$arq", "-DPROGRAMA=$programa", "-DPASTA=$saida")
  & $nsis $comum $roteiro
  if ($LASTEXITCODE -ne 0) { Parar 'O instalador não foi montado. Veja o erro acima.' }
  & $nsis $comum '-DCOMPLETO' "-DNETFX=$net" "-DAGENTE=$msi" $roteiro
  if ($LASTEXITCODE -ne 0) { Parar 'O instalador completo não foi montado. Veja o erro acima.' }

  # O instalador completo leva o GLPI Agent, que é software livre (GPL): o código-fonte dele vai junto na publicação.
  if ($agentes[$arq].msi -notmatch '^(.+/)GLPI-Agent-([\d.]+)-x\d+\.msi$') { Parar "Não reconheci o endereço do GLPI Agent $arq em Compuword.cs." }
  $pasta = $Matches[1]; $agente = $Matches[2]; $fonteNome = "GLPI-Agent-$agente.tar.gz"
  $somas = Texto (Invoke-WebRequest -Uri "${pasta}glpi-agent-$agente.sha256" -UseBasicParsing)
  if ($somas -notmatch "([0-9a-f]{64})\s+$([regex]::Escape($fonteNome))") { Parar "O projeto GLPI Agent não publicou o SHA-256 de $fonteNome." }
  $fonte = Baixar "$pasta$fonteNome" $fonteNome $Matches[1]
  Copy-Item -LiteralPath $fonte -Destination (Join-Path $saida "GLPI-Agent-$agente-codigo-fonte.tar.gz")

  Assinar $programa $(if ($arq -eq 'x64') { 'versao.json' } else { "versao-$arq.json" })
}

$arquivos = Get-ChildItem -LiteralPath $saida -File | Sort-Object Name | ForEach-Object { $_.FullName }
$arquivos | ForEach-Object { Write-Host ('  {0,-45} {1,8:N1} MB' -f (Split-Path $_ -Leaf), ((Get-Item -LiteralPath $_).Length / 1MB)) }
if ($SemEnviar) { Etapa "Pronto em $saida. Nada foi enviado."; exit 0 }

# ---------- envio ----------
if (Get-Command gh -ErrorAction SilentlyContinue) {
  Etapa 'Enviando para o GitHub'
  # Um repositório recém-criado está vazio, e o GitHub só aceita versões depois do primeiro arquivo.
  if (-not (Quieto { gh api "repos/$repositorio/readme" })) {
    $pagina = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'pagina-do-github.md')))
    if (Quieto { gh api -X PUT "repos/$repositorio/contents/README.md" -f 'message=Apresentação do CMOptimizer' -f "content=$pagina" }) { Write-Host 'A página inicial do repositório foi criada.' }
  }
  & gh release create "v$versao" $arquivos --repo $repositorio --title "Compuword Optimizer $versao" --notes $(if ($Notas) { $Notas } else { "Compuword Optimizer $versao" }) --latest
  if ($LASTEXITCODE -eq 0) { Etapa "Publicado. Os CMOptimizer instalados pegam a versão $versao na próxima vez que abrirem."; exit 0 }
  Write-Host 'O envio automático falhou. Termine pelo navegador:' -ForegroundColor Yellow
}
Etapa 'Falta um passo: na página que abriu, arraste todos os arquivos da pasta "saida" e clique em "Publish release".'
Start-Process ("https://github.com/$repositorio/releases/new?tag=v$versao&title=" + [Uri]::EscapeDataString("Compuword Optimizer $versao") + '&body=' + [Uri]::EscapeDataString($Notas))
Start-Process $saida
