Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"

!define APPNAME "Giro"
!ifndef VERSION
  !define VERSION "1.0.0"
!endif
!define PUBLISHER "Giro"
!define URL "https://github.com/KevinCaldini/giro"
!define POWERSHELL '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -Command'
; só os módulos do próprio Windows: os da pasta Documentos do usuário não rodam como administrador
!define PSMODULOS "$$env:PSModulePath=$$PSHOME+'\Modules';"
!define TASKKILL '"$SYSDIR\taskkill.exe"'
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Giro"

Name "${APPNAME}"
OutFile "Giro-Instalador-${VERSION}.exe"
InstallDir "$PROGRAMFILES64\Giro"
InstallDirRegKey HKLM "Software\Giro" "InstallDir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
BrandingText "Giro ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Giro"
VIAddVersionKey "FileDescription" "Instalador do Giro"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "LegalCopyright" "Giro"

!define MUI_ICON "giro.ico"
!define MUI_UNICON "giro.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchGiro
!define MUI_FINISHPAGE_RUN_TEXT "Abrir o Giro agora"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "PortugueseBR"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "O Giro precisa do Windows 64 bits."
    Abort
  ${EndIf}
  SetRegView 64
FunctionEnd

; abre pelo explorer, como usuário normal (sem administrador o arrastar da área de trabalho funciona)
Function LaunchGiro
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\Giro.exe"'
FunctionEnd

Function un.onInit
  SetRegView 64
FunctionEnd

Section "Giro" SecMain
  SectionIn RO
  nsExec::Exec '${TASKKILL} /F /IM Giro.exe'
  Sleep 800

  ; .NET 10 Desktop Runtime
  FindFirst $0 $1 "$PROGRAMFILES64\dotnet\shared\Microsoft.WindowsDesktop.App\10.*"
  FindClose $0
  ${If} $1 == ""
    DetailPrint "Baixando o .NET 10 Desktop Runtime da Microsoft (cerca de 55 MB)..."
    ; $PLUGINSDIR: pasta só deste instalador, com nome sorteado e fechada para quem não é administrador
    InitPluginsDir
    Delete "$PLUGINSDIR\dotnet10.exe"
    ; o caminho vai por variável de ambiente: um apóstrofo no nome do usuário quebraria o comando
    System::Call 'kernel32::SetEnvironmentVariable(t "GIRO_DOTNET", t "$PLUGINSDIR\dotnet10.exe")'
    nsExec::ExecToLog `${POWERSHELL} "${PSMODULOS} $$ErrorActionPreference='Stop'; [Net.ServicePointManager]::SecurityProtocol=3072; $$ProgressPreference='SilentlyContinue'; Invoke-WebRequest -UseBasicParsing -Uri 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe' -OutFile $$env:GIRO_DOTNET"`
    Pop $2
    ${If} $2 == "0"
    ${AndIf} ${FileExists} "$PLUGINSDIR\dotnet10.exe"
      ; aberto para leitura, o arquivo não pode ser trocado entre a conferência da assinatura e a execução
      DetailPrint "Conferindo a assinatura da Microsoft..."
      ClearErrors
      FileOpen $4 "$PLUGINSDIR\dotnet10.exe" r
      ${If} ${Errors}
        StrCpy $2 "aberto por outro programa"
      ${Else}
        nsExec::ExecToLog `${POWERSHELL} "${PSMODULOS} $$ErrorActionPreference='Stop'; $$s=Get-AuthenticodeSignature -LiteralPath $$env:GIRO_DOTNET; $$n=$$s.SignerCertificate.SubjectName.Format($$true) -split '\r?\n'; if ($$s.Status -ne 'Valid' -or $$n -notcontains 'O=Microsoft Corporation') { exit 2 }; exit 0"`
        Pop $2
        ${If} $2 == "0"
          DetailPrint "Instalando o .NET 10 Desktop Runtime..."
          ExecWait '"$PLUGINSDIR\dotnet10.exe" /install /quiet /norestart' $3
        ${EndIf}
        FileClose $4
      ${EndIf}
      Delete "$PLUGINSDIR\dotnet10.exe"
      ${If} $2 != "0"
        DetailPrint "O .NET baixado não tem uma assinatura válida da Microsoft ($2). Nada foi instalado."
        MessageBox MB_ICONSTOP "O .NET 10 Desktop Runtime baixado não tem uma assinatura válida da Microsoft, então ele não foi aberto e a instalação do Giro parou. Tente de novo em outra rede ou instale o .NET manualmente em: https://dotnet.microsoft.com/download/dotnet/10.0 (opção .NET Desktop Runtime x64)." /SD IDOK
        Abort "Instalação interrompida: o .NET baixado não é confiável."
      ${EndIf}
    ${Else}
      MessageBox MB_ICONEXCLAMATION "Não consegui baixar o .NET 10 Desktop Runtime. Verifique a internet ou instale manualmente em: https://dotnet.microsoft.com/download/dotnet/10.0 (opção .NET Desktop Runtime x64)." /SD IDOK
    ${EndIf}
  ${EndIf}

  SetOutPath "$INSTDIR"
  ; versões antigas eram um arquivo só; agora o Giro vem com bibliotecas (voz, áudio)
  File /r "..\publish\*.*"
  File "giro.ico"
  WriteUninstaller "$INSTDIR\Desinstalar Giro.exe"

  ; abrir junto com o Windows (usuário atual)
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Giro" '"$INSTDIR\Giro.exe" --startup'

  SetShellVarContext all
  CreateShortcut "$SMPROGRAMS\Giro.lnk" "$INSTDIR\Giro.exe" "" "$INSTDIR\Giro.exe" 0

  WriteRegStr HKLM "Software\Giro" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "Giro"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\Giro.exe"
  WriteRegStr HKLM "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Desinstalar Giro.exe"'
  WriteRegStr HKLM "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Desinstalar Giro.exe" /S'
  WriteRegStr HKLM "${UNINSTKEY}" "URLInfoAbout" "${URL}"
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "EstimatedSize" 60000

  ; atualização automática (modo silencioso): abre o Giro de novo no final
  ${If} ${Silent}
    Call LaunchGiro
  ${EndIf}
SectionEnd

Section "Uninstall"
  nsExec::Exec '${TASKKILL} /F /IM Giro.exe'
  Sleep 800
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Giro"
  SetShellVarContext all
  Delete "$SMPROGRAMS\Giro.lnk"
  Delete "$INSTDIR\Giro.exe"
  Delete "$INSTDIR\*.dll"
  Delete "$INSTDIR\Giro.deps.json"
  Delete "$INSTDIR\Giro.runtimeconfig.json"
  Delete "$INSTDIR\giro.ico"
  Delete "$INSTDIR\Desinstalar Giro.exe"
  RMDir /r "$INSTDIR\runtimes"
  RMDir "$INSTDIR"
  DeleteRegKey HKLM "${UNINSTKEY}"
  DeleteRegKey HKLM "Software\Giro"
  SetShellVarContext current
  RMDir /r "$APPDATA\Giro"
  RMDir /r "$LOCALAPPDATA\Giro"
SectionEnd
