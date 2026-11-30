; Instalador do VozBridge (Inno Setup 6+).
;
; Compilar:  iscc installer\VozBridge.iss
; Saída:     installer\Output\VozBridge-Setup-<versao>.exe
;
; Pré-requisitos: rodar `bash scripts/build.sh` antes (gera dist\).
; NÃO COMPILADO no ambiente de desenvolvimento (Inno Setup ausente; instalar exige admin/UAC):
; valide com `iscc` na primeira vez.
; Sem certificado de assinatura, o Windows 11 com Smart App Control bloqueia o
; instalador e o app — assine com scripts/sign.sh (ou com signtool) e recompile.

#define AppName "VozBridge"
#define AppVersion "1.0.0"
#define AppPublisher "Jose Aparecido Ramos Junior"
#define AppExe "VozBridge.exe"
#define SourceDir "..\dist"

[Setup]
AppId={{7B2F0C1E-4C6B-4F0B-9C1F-6B7A2C9D0E31}
; Mesmo mutex de Program.cs: app é só de bandeja, sem janela principal para o Restart Manager fechar.
AppMutex=VozBridge.SingleInstance
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=Output
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequiredOverridesAllowed=dialog
DisableProgramGroupPage=yes
; O ícone vem do próprio executável publicado.
SetupIconFile={#SourceDir}\{#AppExe}
UninstallDisplayName={#AppName}

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Atalhos:"; Flags: unchecked
Name: "autostart"; Description: "Iniciar o {#AppName} com o Windows (bandeja)"; GroupDescription: "Inicialização:"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Desinstalar {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{userstartup}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "Iniciar o {#AppName} agora"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Configuração e logs ficam fora da pasta do app (APPDATA/LOCALAPPDATA) e não são removidos
; automaticamente: apagar histórico de configuração do usuário não é papel do desinstalador.
Type: filesandordirs; Name: "{app}"
