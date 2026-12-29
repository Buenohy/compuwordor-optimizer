; Instalador do CMOptimizer, para Windows 7 SP1 ou mais novo.
;
; Pequeno:   makensis -DVERSAO=2.0.0 -DARQ=x64 -DPROGRAMA=CMOptimizer-2.0.0-x64-Portable.exe -DPASTA=saida CMOptimizer.nsi
;            Sai em saida/CMOptimizer-2.0.0-x64-Setup.exe. Com -DARQ=x32, é o do Windows de 32 bits.
; Completo:  o mesmo, com -DCOMPLETO -DNETFX=ndp48-x86-x64-allos-enu.exe -DAGENTE=GLPI-Agent.msi
;            Leva o .NET Framework 4.8 e o GLPI Agent dentro, para PCs antigos ou sem internet, e sai como ...-Setup-Completo.exe
;
; Instalação sem perguntas:  CMOptimizer-2.0.0-x64-Setup.exe /S            só para a conta atual, sem administrador
;                            CMOptimizer-2.0.0-x64-Setup.exe /S /TODOS     para todos, aberto como administrador
;                            /ATALHO=0 não cria o atalho na área de trabalho

Unicode true
ManifestDPIAware true
ManifestSupportedOS all
RequestExecutionLevel user
!ifdef COMPLETO
  SetCompressor lzma
!else
  SetCompressor /SOLID lzma
!endif

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "FileFunc.nsh"

!define CHAVE "Software\Microsoft\Windows\CurrentVersion\Uninstall\CMOptimizer"
!define INICIO "Software\Microsoft\Windows\CurrentVersion\Run"
!define SITE "https://www.compuword.com.br"
!define NET48 528040
!define PAGINA_NET "https://dotnet.microsoft.com/pt-br/download/dotnet-framework/net48"

; Todos os nomes saem daqui: CMOptimizer-<versão>-<x64 ou x32>-<Setup ou Setup-Completo>.exe
!ifdef COMPLETO
  !define TIPO "Setup-Completo"
!else
  !define TIPO "Setup"
!endif
!if "${ARQ}" == "x64"
  !define PROGRAMAS "$PROGRAMFILES64"
!else if "${ARQ}" == "x32"
  !define PROGRAMAS "$PROGRAMFILES"
!else
  !error "ARQ precisa ser x64 ou x32"
!endif
!define ARQUIVO "CMOptimizer-${VERSAO}-${ARQ}-${TIPO}.exe"

Name "Compuword Optimizer"
Caption "Instalar o Compuword Optimizer"
UninstallCaption "Remover o Compuword Optimizer"
BrandingText "Compuword"
OutFile "${PASTA}/${ARQUIVO}"
ShowInstDetails nevershow
ShowUninstDetails nevershow
AutoCloseWindow false

VIProductVersion "${VERSAO}.0"
VIFileVersion "${VERSAO}.0"
VIAddVersionKey /LANG=1046 "ProductName" "Compuword Optimizer"
VIAddVersionKey /LANG=1046 "ProductVersion" "${VERSAO}"
VIAddVersionKey /LANG=1046 "FileVersion" "${VERSAO}"
VIAddVersionKey /LANG=1046 "FileDescription" "Instalador do Compuword Optimizer ${ARQ}"
VIAddVersionKey /LANG=1046 "OriginalFilename" "${ARQUIVO}"
VIAddVersionKey /LANG=1046 "CompanyName" "Compuword"
VIAddVersionKey /LANG=1046 "LegalCopyright" "© 2026 Compuword"

Var Todos      ; 1 = para todos os usuários do PC
Var Atalho     ; 1 = atalho na área de trabalho
Var Direto     ; 1 = reaberto como administrador: a escolha já foi feita
Var Dados      ; 1 = apagar também as configurações, ao remover
Var CtlEu
Var CtlTodos
Var CtlAtalho
Var CtlNet
Var CtlDados

; ---------- telas ----------

!define MUI_ICON "..\src\CMOptimizer\Assets\cmoptimizer.ico"
!define MUI_UNICON "..\src\CMOptimizer\Assets\cmoptimizer.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "lateral.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP_STRETCH AspectFitHeight
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "topo.bmp"
!define MUI_HEADERIMAGE_BITMAP_STRETCH AspectFitHeight
!define MUI_HEADERIMAGE_UNBITMAP "topo.bmp"
!define MUI_HEADERIMAGE_UNBITMAP_STRETCH AspectFitHeight
!define MUI_ABORTWARNING

!define MUI_PAGE_CUSTOMFUNCTION_PRE InicioAntes
!define MUI_PAGE_CUSTOMFUNCTION_SHOW InicioMostra
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE InicioSai
!define MUI_WELCOMEPAGE_TITLE "Compuword Optimizer ${VERSAO} ${ARQ}"
!define MUI_WELCOMEPAGE_TEXT " "
!insertmacro MUI_PAGE_WELCOME

!insertmacro MUI_PAGE_INSTFILES

!define MUI_FINISHPAGE_TITLE "Tudo pronto"
!define MUI_FINISHPAGE_TEXT "O Compuword Optimizer está instalado e aparece no menu Iniciar. Ele abre com o Windows, fica ao lado do relógio e cuida do PC sozinho."
!define MUI_FINISHPAGE_TEXT_REBOOT "O Compuword Optimizer está instalado. O .NET Framework, da Microsoft, pede para reiniciar o computador antes do primeiro uso. Salve o que estiver aberto."
!define MUI_FINISHPAGE_TEXT_REBOOTNOW "Reiniciar agora"
!define MUI_FINISHPAGE_TEXT_REBOOTLATER "Reiniciar depois"
!define MUI_FINISHPAGE_REBOOTLATER_DEFAULT
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Abrir o Compuword Optimizer"
!define MUI_FINISHPAGE_RUN_FUNCTION AbreApp
!define MUI_FINISHPAGE_LINK "www.compuword.com.br"
!define MUI_FINISHPAGE_LINK_LOCATION "${SITE}"
!insertmacro MUI_PAGE_FINISH

UninstPage custom un.Confirma un.ConfirmaSai
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "PortugueseBR"

; ---------- começo ----------

!macro SouAdmin resultado
  UserInfo::GetAccountType
  Pop ${resultado}
!macroend

; Os instaladores são programas de 32 bits: sem isto, num Windows de 64, o Registro seria o dos programas de 32.
!macro RegistroCerto
  !if "${ARQ}" == "x64"
    SetRegView 64
  !endif
!macroend

Function .onInit
  !insertmacro RegistroCerto
  !if "${ARQ}" == "x64"
    ${IfNot} ${RunningX64}
      MessageBox MB_OK|MB_ICONSTOP "Este instalador é o x64, e este Windows é de 32 bits.$\r$\n$\r$\nUse o CMOptimizer-${VERSAO}-x32-${TIPO}.exe." /SD IDOK
      SetErrorLevel 2
      Quit
    ${EndIf}
  !else
    ${If} ${RunningX64}
      MessageBox MB_OK|MB_ICONSTOP "Este instalador é o x32, e este Windows é de 64 bits.$\r$\n$\r$\nUse o CMOptimizer-${VERSAO}-x64-${TIPO}.exe." /SD IDOK
      SetErrorLevel 2
      Quit
    ${EndIf}
  !endif
  ${If} ${AtMostWinVista}
    MessageBox MB_OK|MB_ICONSTOP "O Compuword Optimizer precisa do Windows 7 ou mais novo." /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
  ${If} ${IsWin7}
  ${AndIfNot} ${AtLeastServicePack} 1
    MessageBox MB_OK|MB_ICONSTOP "Este Windows 7 está sem o Service Pack 1. Instale-o pelo Windows Update e abra o instalador de novo." /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}

  StrCpy $Todos 0
  StrCpy $Direto 0
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/TODOS" $R1
  ${IfNot} ${Errors}
    StrCpy $Todos 1
  ${EndIf}
  ClearErrors
  ${GetOptions} $R0 "/DIRETO" $R1
  ${IfNot} ${Errors}
    StrCpy $Direto 1
  ${EndIf}

  ; Numa atualização, repete a escolha anterior.
  StrCpy $Atalho 1
  ReadRegStr $0 HKLM "${CHAVE}" "InstallLocation"
  ${If} $0 != ""
    ${IfNot} ${Silent}
      StrCpy $Todos 1
    ${EndIf}
  ${EndIf}
  ReadRegStr $1 HKCU "${CHAVE}" "InstallLocation"
  ${If} $0$1 != ""
    StrCpy $Atalho 0
    ${If} ${FileExists} "$DESKTOP\CMOptimizer.lnk"
    ${OrIf} ${FileExists} "$DESKTOP\Compuword Optimizer.lnk"
      StrCpy $Atalho 1
    ${EndIf}
  ${EndIf}
  ClearErrors
  ${GetOptions} $R0 "/ATALHO=" $R1
  ${IfNot} ${Errors}
    StrCpy $Atalho $R1
  ${EndIf}

  ${If} $Todos == 1
  ${AndIf} ${Silent}
    !insertmacro SouAdmin $0
    ${If} $0 != "Admin"
      SetErrorLevel 5
      Quit
    ${EndIf}
  ${EndIf}
FunctionEnd

Function InicioAntes
  ${If} $Direto == 1
    Abort
  ${EndIf}
FunctionEnd

Function InicioMostra
  ; O texto padrão ocupa a tela toda e cobriria as opções.
  ShowWindow $mui.WelcomePage.Text ${SW_HIDE}
  ${NSD_CreateLabel} 120u 38u 195u 20u "Otimização, limpeza e ajustes do Windows, com o suporte da Compuword."
  Pop $0
  SetCtlColors $0 "" "${MUI_BGCOLOR}"
  ${NSD_CreateRadioButton} 120u 72u 195u 10u "Instalar só para mim"
  Pop $CtlEu
  SetCtlColors $CtlEu "" "${MUI_BGCOLOR}"
  ${NSD_CreateLabel} 131u 83u 184u 18u "Não pede administrador, e as versões novas entram sozinhas."
  Pop $0
  SetCtlColors $0 "5B6B7B" "${MUI_BGCOLOR}"
  ${NSD_CreateRadioButton} 120u 104u 195u 10u "Instalar para todos que usam este computador"
  Pop $CtlTodos
  SetCtlColors $CtlTodos "" "${MUI_BGCOLOR}"
  ${NSD_CreateLabel} 131u 115u 184u 18u "Pede administrador agora e a cada versão nova."
  Pop $0
  SetCtlColors $0 "5B6B7B" "${MUI_BGCOLOR}"
  ${NSD_CreateCheckbox} 120u 138u 195u 10u "Criar atalho na área de trabalho"
  Pop $CtlAtalho
  SetCtlColors $CtlAtalho "" "${MUI_BGCOLOR}"
  ${NSD_SetState} $CtlAtalho $Atalho
  ${If} $Todos == 1
    ${NSD_Check} $CtlTodos
  ${Else}
    ${NSD_Check} $CtlEu
  ${EndIf}

  Call TemNet
  Pop $0
  ${If} $0 == 0
    ${NSD_CreateLabel} 120u 157u 195u 27u "Falta neste computador o .NET Framework 4.8, da Microsoft. Ele é instalado antes: pede administrador e pode levar alguns minutos."
    Pop $CtlNet
    SetCtlColors $CtlNet "8A5200" "${MUI_BGCOLOR}"
  ${EndIf}

  GetDlgItem $0 $HWNDPARENT 1
  SendMessage $0 ${WM_SETTEXT} 0 "STR:Instalar"
  ${NSD_OnClick} $CtlEu Escudo
  ${NSD_OnClick} $CtlTodos Escudo
  Push 0
  Call Escudo
FunctionEnd

; Mostra o escudo no botão quando a escolha vai pedir administrador.
Function Escudo
  Pop $0
  ${NSD_GetState} $CtlTodos $1
  !insertmacro SouAdmin $2
  ${If} $2 == "Admin"
    StrCpy $1 0
  ${EndIf}
  GetDlgItem $0 $HWNDPARENT 1
  SendMessage $0 0x160C 0 $1 ; BCM_SETSHIELD
FunctionEnd

Function InicioSai
  ${NSD_GetState} $CtlTodos $Todos
  ${NSD_GetState} $CtlAtalho $Atalho
  ${If} $Todos == 1
    !insertmacro SouAdmin $0
    ${If} $0 != "Admin"
      ClearErrors
      ExecShell "runas" "$EXEPATH" "/TODOS /DIRETO /ATALHO=$Atalho"
      ${If} ${Errors}
        MessageBox MB_OK|MB_ICONINFORMATION "Sem a autorização de um administrador, dá para instalar só para você: escolha a primeira opção."
        Abort
      ${EndIf}
      Quit
    ${EndIf}
  ${EndIf}
FunctionEnd

; ---------- .NET Framework 4.8 ----------

Function TemNet
  Push $0
  ClearErrors
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} ${Errors}
    StrCpy $0 0
  ${EndIf}
  ${If} $0 >= ${NET48}
    StrCpy $0 1
  ${Else}
    StrCpy $0 0
  ${EndIf}
  Exch $0
FunctionEnd

Function InstalaNet
  Call TemNet
  Pop $0
  ${If} $0 == 1
    Return
  ${EndIf}
  InitPluginsDir
  !ifdef COMPLETO
    DetailPrint "Preparando o .NET Framework 4.8"
    SetCompress off
    File "/oname=$PLUGINSDIR\ndp48.exe" "${NETFX}"
    SetCompress auto
  !else
    DetailPrint "Baixando o .NET Framework 4.8 da Microsoft"
    ; O link oficial do instalador web; ele mesmo baixa o resto.
    System::Call 'urlmon::URLDownloadToFileW(p 0, w "https://go.microsoft.com/fwlink/?LinkId=2085155", w "$PLUGINSDIR\ndp48.exe", i 0, p 0) i .r0'
    ${If} $0 != 0
      MessageBox MB_YESNO|MB_ICONEXCLAMATION "Não deu para baixar o .NET Framework 4.8 da Microsoft. Confira a internet ou use o instalador completo do Compuword Optimizer, que já traz o .NET dentro.$\r$\n$\r$\nAbrir a página da Microsoft?" /SD IDNO IDNO +2
      ExecShell "open" "${PAGINA_NET}"
      SetErrorLevel 3
      Abort "O .NET Framework 4.8 não foi baixado."
    ${EndIf}
  !endif

  DetailPrint "Instalando o .NET Framework 4.8. Pode levar alguns minutos."
  ${If} ${Silent}
    StrCpy $1 "/q /norestart"
  ${Else}
    StrCpy $1 "/passive /norestart"
  ${EndIf}
  ; Abre como administrador e espera terminar (SHELLEXECUTEINFO com SEE_MASK_NOCLOSEPROCESS).
  StrCpy $5 1602
  System::Call '*(i 60, i 0x40, p $HWNDPARENT, w "runas", w "$PLUGINSDIR\ndp48.exe", w "$1", w "$PLUGINSDIR", i 1, p 0, p 0, p 0, p 0, i 0, p 0, p 0) p .r2'
  System::Call 'shell32::ShellExecuteExW(p r2) i .r3'
  ${If} $3 != 0
    System::Call '*$2(i, i, p, p, p, p, p, i, p, p, p, p, i, p, p .r4)'
    System::Call 'kernel32::WaitForSingleObject(p r4, i -1)'
    System::Call 'kernel32::GetExitCodeProcess(p r4, *i .r5)'
    System::Call 'kernel32::CloseHandle(p r4)'
  ${EndIf}
  System::Free $2
  ${If} $5 == 3010
  ${OrIf} $5 == 1641
    SetRebootFlag true
  ${EndIf}

  Call TemNet
  Pop $0
  ${If} $0 == 0
    ${If} $5 == 1602
      StrCpy $1 "A instalação do .NET Framework 4.8 foi cancelada, e o Compuword Optimizer não funciona sem ele."
    ${Else}
      StrCpy $1 "O .NET Framework 4.8 não instalou (código $5), e o Compuword Optimizer não funciona sem ele. No Windows 7 e no 8.1, instale antes as atualizações do Windows Update."
    ${EndIf}
    MessageBox MB_OK|MB_ICONEXCLAMATION $1 /SD IDOK
    SetErrorLevel 3
    Abort "O Compuword Optimizer não foi instalado."
  ${EndIf}
FunctionEnd

; ---------- instalação ----------

; Um CMOptimizer aberto fecha sozinho quando recebe --fechar.
!macro FechaApp
  ${If} ${FileExists} "$INSTDIR\CMOptimizer.exe"
    nsExec::Exec '"$INSTDIR\CMOptimizer.exe" --fechar'
    Pop $0
  ${EndIf}
!macroend

Section
  Call InstalaNet

  ${If} $Todos == 1
    SetShellVarContext all
    StrCpy $INSTDIR "${PROGRAMAS}\CMOptimizer"
  ${Else}
    SetShellVarContext current
    StrCpy $INSTDIR "$LOCALAPPDATA\Programs\CMOptimizer"
  ${EndIf}

  ; Quem troca "só para mim" por "para todos" não fica com dois.
  ${If} $Todos == 1
    ReadRegStr $0 HKCU "${CHAVE}" "QuietUninstallString"
    ${If} $0 != ""
      DetailPrint "Removendo a instalação que era só sua"
      nsExec::Exec '$0'
      Pop $0
    ${EndIf}
  ${EndIf}

  DetailPrint "Copiando o Compuword Optimizer"
  !insertmacro FechaApp
  SetOutPath $INSTDIR
  Delete "$INSTDIR\CMOptimizer.exe.antigo"
  ClearErrors
  Delete "$INSTDIR\CMOptimizer.exe"
  ${If} ${FileExists} "$INSTDIR\CMOptimizer.exe"
    ; Aberto por outra pessoa neste PC: o Windows deixa renomear, e o app apaga a sobra depois.
    Rename "$INSTDIR\CMOptimizer.exe" "$INSTDIR\CMOptimizer.exe.antigo"
  ${EndIf}
  ClearErrors
  File "/oname=CMOptimizer.exe" "${PROGRAMA}"
  !ifdef COMPLETO
    SetCompress off
    File "/oname=GLPI-Agent.msi" "${AGENTE}"
    SetCompress auto
  !endif
  WriteUninstaller "$INSTDIR\Desinstalar.exe"
  ${If} ${Errors}
    MessageBox MB_OK|MB_ICONSTOP "Não deu para gravar em $INSTDIR. Feche o Compuword Optimizer e tente de novo." /SD IDOK
    SetErrorLevel 4
    Abort "O Compuword Optimizer não foi instalado."
  ${EndIf}

  ; O nome mudou na 2.1: some com os atalhos antigos antes de criar os novos
  Delete "$SMPROGRAMS\CMOptimizer.lnk"
  Delete "$DESKTOP\CMOptimizer.lnk"
  CreateShortcut "$SMPROGRAMS\Compuword Optimizer.lnk" "$INSTDIR\CMOptimizer.exe" "" "" "" "" "" "Otimização, limpeza e ajustes do Windows"
  ${If} $Atalho == 1
    CreateShortcut "$DESKTOP\Compuword Optimizer.lnk" "$INSTDIR\CMOptimizer.exe" "" "" "" "" "" "Otimização, limpeza e ajustes do Windows"
  ${EndIf}

  ; Começa com o Windows, na bandeja. O app respeita quem desligar isso nas Configurações dele.
  ${If} $Todos == 1
    WriteRegStr HKLM "${INICIO}" "CMOptimizer" '"$INSTDIR\CMOptimizer.exe" --bandeja'
  ${Else}
    ReadRegStr $0 HKCU "${CHAVE}" "InstallLocation"
    ${If} $0 == "" ; numa atualização, vale a escolha que já existe
      WriteRegStr HKCU "${INICIO}" "CMOptimizer" '"$INSTDIR\CMOptimizer.exe" --bandeja'
    ${EndIf}
  ${EndIf}

  StrCpy $1 ""
  ${If} $Todos == 1
    StrCpy $1 " /TODOS"
  ${EndIf}
  WriteRegStr SHCTX "${CHAVE}" "DisplayName" "Compuword Optimizer"
  WriteRegStr SHCTX "${CHAVE}" "DisplayVersion" "${VERSAO}"
  WriteRegStr SHCTX "${CHAVE}" "DisplayIcon" "$INSTDIR\CMOptimizer.exe"
  WriteRegStr SHCTX "${CHAVE}" "Publisher" "Compuword"
  WriteRegStr SHCTX "${CHAVE}" "URLInfoAbout" "${SITE}"
  WriteRegStr SHCTX "${CHAVE}" "HelpLink" "${SITE}"
  WriteRegStr SHCTX "${CHAVE}" "InstallLocation" "$INSTDIR"
  WriteRegStr SHCTX "${CHAVE}" "UninstallString" '"$INSTDIR\Desinstalar.exe"$1'
  WriteRegStr SHCTX "${CHAVE}" "QuietUninstallString" '"$INSTDIR\Desinstalar.exe" /S$1'
  WriteRegDWORD SHCTX "${CHAVE}" "NoModify" 1
  WriteRegDWORD SHCTX "${CHAVE}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $2 $3
  WriteRegDWORD SHCTX "${CHAVE}" "EstimatedSize" $0
  DetailPrint "Pronto"
SectionEnd

Function AbreApp
  ${If} $Todos == 1
    ; O instalador está como administrador; pelo Explorador, o app abre no modo comum.
    Exec '"$WINDIR\explorer.exe" "$INSTDIR\CMOptimizer.exe"'
  ${Else}
    Exec '"$INSTDIR\CMOptimizer.exe"'
  ${EndIf}
FunctionEnd

; ---------- remoção ----------

Function un.onInit
  !insertmacro RegistroCerto
  StrCpy $Todos 0
  StrCpy $Dados 0
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/TODOS" $R1
  ${IfNot} ${Errors}
    StrCpy $Todos 1
    SetShellVarContext all
    !insertmacro SouAdmin $0
    ${If} $0 != "Admin"
      ${IfNot} ${Silent}
        ExecShell "runas" "$INSTDIR\Desinstalar.exe" "/TODOS"
      ${EndIf}
      SetErrorLevel 5
      Quit
    ${EndIf}
  ${EndIf}
FunctionEnd

Function un.Confirma
  !insertmacro MUI_HEADER_TEXT "Remover o Compuword Optimizer" "O programa sai deste computador."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 36u "O que você mudou no Windows com o Compuword Optimizer continua valendo depois da remoção. Se quiser voltar atrás, cancele, abra o app e use Reparo, Mudanças feitas."
  Pop $0
  StrCpy $1 "Apagar também as configurações e o histórico de mudanças"
  SetShellVarContext all
  ${If} ${FileExists} "$APPDATA\CMOptimizer\*.*"
    StrCpy $1 "Apagar também as configurações, o histórico de mudanças e as cópias dos drivers removidos"
  ${EndIf}
  ${If} $Todos != 1
    SetShellVarContext current
  ${EndIf}
  ${NSD_CreateCheckbox} 0 42u 100% 20u $1
  Pop $CtlDados
  GetDlgItem $0 $HWNDPARENT 1
  SendMessage $0 ${WM_SETTEXT} 0 "STR:Remover"
  nsDialogs::Show
FunctionEnd

Function un.ConfirmaSai
  ${NSD_GetState} $CtlDados $Dados
FunctionEnd

Section "Uninstall"
  !insertmacro FechaApp
  ; Só apaga o que o instalador colocou: a pasta pode ter arquivos da pessoa.
  Delete "$INSTDIR\CMOptimizer.exe"
  Delete "$INSTDIR\CMOptimizer.exe.antigo"
  Delete "$INSTDIR\GLPI-Agent.msi"
  Delete "$INSTDIR\Desinstalar.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\CMOptimizer.lnk"
  Delete "$DESKTOP\CMOptimizer.lnk"
  Delete "$SMPROGRAMS\Compuword Optimizer.lnk"
  Delete "$DESKTOP\Compuword Optimizer.lnk"
  DeleteRegKey SHCTX "${CHAVE}"

  ; Início com o Windows, só se apontava para este programa.
  ReadRegStr $0 HKCU "${INICIO}" "CMOptimizer"
  ${If} $0 == '"$INSTDIR\CMOptimizer.exe" --bandeja'
    DeleteRegValue HKCU "${INICIO}" "CMOptimizer"
  ${EndIf}
  ${If} $Todos == 1
    DeleteRegValue HKLM "${INICIO}" "CMOptimizer"
  ${EndIf}

  ${If} $Dados == 1
    SetShellVarContext current
    RMDir /r "$LOCALAPPDATA\CMOptimizer"
    ; As cópias dos drivers removidos valem para o PC todo, e só um administrador apaga.
    SetShellVarContext all
    ${If} ${FileExists} "$APPDATA\CMOptimizer\*.*"
      !insertmacro SouAdmin $0
      ${If} $0 == "Admin"
        nsExec::Exec '"$SYSDIR\cmd.exe" /c rd /s /q "$APPDATA\CMOptimizer"'
        Pop $0
      ${Else}
        ClearErrors
        ExecShellWait "runas" "$SYSDIR\cmd.exe" '/c rd /s /q "$APPDATA\CMOptimizer"' SW_HIDE
      ${EndIf}
    ${EndIf}
  ${EndIf}
SectionEnd
