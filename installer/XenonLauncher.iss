; Instalador do XenonLauncher (Inno Setup 6). Compilado pelo GitHub Actions (.github/workflows/release.yml):
;   iscc /DAppVersion=1.0.9 installer\XenonLauncher.iss
; Espera o programa já publicado em ..\out\app (dotnet publish autônomo, arquivo único).

#ifndef AppVersion
  #define AppVersion "1.0.9"
#endif

[Setup]
AppId={{B6E0F3A2-8C14-4D57-9E3B-2F7A61D5C908}
AppName=XenonLauncher
AppVersion={#AppVersion}
AppVerName=XenonLauncher {#AppVersion}
AppPublisher=XenonLauncher
AppPublisherURL=https://github.com/dupreys/XenonLauncher
AppSupportURL=https://github.com/dupreys/XenonLauncher/issues
AppUpdatesURL=https://github.com/dupreys/XenonLauncher/releases
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Instalador do XenonLauncher
SetupMutex=XenonLauncherSetupMutex
DisableWelcomePage=no
CloseApplicationsFilter=XenonLauncher.exe
UsePreviousTasks=yes
DefaultDirName={autopf}\XenonLauncher
DefaultGroupName=XenonLauncher
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=XenonLauncher-Setup-{#AppVersion}
UninstallDisplayIcon={app}\XenonLauncher.exe
SetupIconFile=..\assets\xenon.ico
WizardImageFile=..\assets\installer\wizard.bmp,..\assets\installer\wizard-2x.bmp
WizardSmallImageFile=..\assets\installer\small.bmp,..\assets\installer\small-2x.bmp
WizardImageAlphaFormat=none
LicenseFile=..\LICENSE
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
WizardDarkStyle=dark
WizardSizePercent=110
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Messages]
brazilianportuguese.WelcomeLabel1=Seus jogos, num lugar só
brazilianportuguese.WelcomeLabel2=O XenonLauncher reúne Steam, Epic, GOG e emuladores num launcher feito para controle.%n%nClique em Avançar para instalar o [name/ver].
brazilianportuguese.FinishedHeadingLabel=Tudo pronto
brazilianportuguese.FinishedLabel=O XenonLauncher foi instalado. Abra o launcher e conecte as suas lojas.
english.WelcomeLabel1=Your games, in one place
english.WelcomeLabel2=XenonLauncher brings Steam, Epic, GOG and emulators together in a launcher made for controllers.%n%nClick Next to install [name/ver].
english.FinishedHeadingLabel=All set
english.FinishedLabel=XenonLauncher is installed. Open it and connect your stores.
spanish.WelcomeLabel1=Tus juegos, en un solo lugar
spanish.WelcomeLabel2=XenonLauncher reúne Steam, Epic, GOG y emuladores en un launcher hecho para mando.%n%nPulsa Siguiente para instalar [name/ver].
spanish.FinishedHeadingLabel=Todo listo
spanish.FinishedLabel=XenonLauncher se ha instalado. Ábrelo y conecta tus tiendas.

[CustomMessages]
brazilianportuguese.Card1Title=Uma biblioteca só
brazilianportuguese.Card1Body=Steam, Epic, GOG e emuladores juntos.
brazilianportuguese.Card2Title=Feito para controle
brazilianportuguese.Card2Body=Tela cheia com Quick Resume e atalhos de gamepad.
brazilianportuguese.Card3Title=Dois modos
brazilianportuguese.Card3Body=Tela cheia no sofá, desktop no computador.
english.Card1Title=One library
english.Card1Body=Steam, Epic, GOG and emulators together.
english.Card2Title=Made for controllers
english.Card2Body=Full screen with Quick Resume and gamepad shortcuts.
english.Card3Title=Two modes
english.Card3Body=Full screen on the couch, desktop on the PC.
spanish.Card1Title=Una biblioteca
spanish.Card1Body=Steam, Epic, GOG y emuladores juntos.
spanish.Card2Title=Hecho para mando
spanish.Card2Body=Pantalla completa con Quick Resume y atajos de mando.
spanish.Card3Title=Dos modos
spanish.Card3Body=Pantalla completa en el sofá, escritorio en el PC.

; O Modo Xbox só entra no instalador se o pacote foi gerado antes (fse\Build-Fse.ps1 cria out\fse). Sem ele, o instalador sai normal.
#if FileExists(AddBackslash(SourcePath) + "..\out\fse\XenonLauncherFSE.msix")
  #define HasFse
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
#ifdef HasFse
Name: "xboxmode"; Description: "Modo Xbox: usar o XenonLauncher como tela inicial da Experiência de Tela Cheia do Xbox (pede permissão de administrador)"; GroupDescription: "Modo Xbox:"
#endif

[Files]
Source: "..\out\app\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifdef HasFse
Source: "..\out\fse\*"; DestDir: "{app}\fse"; Flags: ignoreversion; Tasks: xboxmode
#endif

[Registry]
; A ponte do Modo Xbox usa isto para achar o XenonLauncher.
Root: HKCU; Subkey: "Software\XenonLauncher"; ValueType: string; ValueName: "InstallDir"; ValueData: "{app}"; Flags: uninsdeletekey

[Icons]
Name: "{autoprograms}\XenonLauncher"; Filename: "{app}\XenonLauncher.exe"
Name: "{autodesktop}\XenonLauncher"; Filename: "{app}\XenonLauncher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\XenonLauncher.exe"; Description: "{cm:LaunchProgram,XenonLauncher}"; Flags: nowait postinstall skipifsilent
; Atualização feita de dentro do launcher (instalação silenciosa): abre o launcher de novo.
Filename: "{app}\XenonLauncher.exe"; Flags: nowait skipifnotsilent

[Code]
// Cartões da página de boas-vindas: título e uma linha, sobre um painel um pouco mais claro que o fundo.
procedure AddCard(X, Y, W: Integer; const Title, Body: String);
var
  Card: TPanel;
  T, B: TNewStaticText;
begin
  Card := TPanel.Create(WizardForm);
  Card.Parent := WizardForm.WelcomePage;
  Card.SetBounds(X, Y, W, ScaleY(46));
  Card.BevelOuter := bvNone;
  Card.ParentBackground := False;
  Card.Color := $271F1B;

  T := TNewStaticText.Create(WizardForm);
  T.Parent := Card;
  T.Caption := Title;
  T.Font.Style := [fsBold];
  T.Font.Color := clWhite;
  T.SetBounds(ScaleX(14), ScaleY(6), W - ScaleX(28), ScaleY(16));

  B := TNewStaticText.Create(WizardForm);
  B.Parent := Card;
  B.Caption := Body;
  B.Font.Color := $B9AFA6;
  B.SetBounds(ScaleX(14), ScaleY(25), W - ScaleX(28), ScaleY(16));
end;

procedure InitializeWizard;
var
  Y, Step: Integer;
begin
  Step := ScaleY(52);
  Y := WizardForm.WelcomePage.Height - 3 * Step;
  if Y < WizardForm.WelcomeLabel2.Top + WizardForm.WelcomeLabel2.Height + ScaleY(8) then
    Y := WizardForm.WelcomeLabel2.Top + WizardForm.WelcomeLabel2.Height + ScaleY(8);
  AddCard(WizardForm.WelcomeLabel2.Left, Y, WizardForm.WelcomeLabel2.Width, CustomMessage('Card1Title'), CustomMessage('Card1Body'));
  AddCard(WizardForm.WelcomeLabel2.Left, Y + Step, WizardForm.WelcomeLabel2.Width, CustomMessage('Card2Title'), CustomMessage('Card2Body'));
  AddCard(WizardForm.WelcomeLabel2.Left, Y + 2 * Step, WizardForm.WelcomeLabel2.Width, CustomMessage('Card3Title'), CustomMessage('Card3Body'));
end;

#ifdef HasFse
// Instala o pacote do Modo Xbox (precisa de administrador: ele confia no certificado do pacote).
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('xboxmode') then
  begin
    WizardForm.StatusLabel.Caption := 'Instalando o Modo Xbox...';
    if not ShellExec('runas', 'powershell.exe',
        '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\fse\Install-FSE.ps1') + '"',
        '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      ResultCode := -1;
    if ResultCode <> 0 then
      MsgBox('O XenonLauncher foi instalado, mas o Modo Xbox não pôde ser ativado (a permissão foi negada ou o Windows recusou o pacote).' + #13#10 +
             'Você pode tentar de novo executando "Install-FSE.ps1" como administrador, na pasta "fse" dentro da pasta do programa.' + #13#10 +
             'Detalhes: ' + ExpandConstant('{%TEMP}\XenonLauncher-ModoXbox.log'), mbInformation, MB_OK);
  end;
end;

// Ao desinstalar, tira também o pacote do Modo Xbox.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
    Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\fse\Remove-FSE.ps1') + '"',
         '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
#endif
