; fort-tunnel Windows installer (Inno Setup 6.3+)
; Build with: scripts\build.ps1
; The build script downloads the latest stable fort-tunnel release, publishes
; ftyaml-launcher.exe and fort-tunnel-guard.exe, stages the .NET Desktop Runtime,
; prepares ..\build, and passes /DAppVersion=... /DSourceDir=...

#ifndef AppVersion
  #error AppVersion must be provided by scripts\build.ps1
#endif
#ifndef SourceDir
  #define SourceDir "..\build"
#endif

#define MyAppName "fort-tunnel"
#define MyAppPublisher "wevsty"
#define MyAppURL "https://github.com/wevsty/fort-tunnel"
#define MyServiceName "fort-tunnel"
#define MyServiceDisplayName "fort-tunnel services"

[Setup]
AppId={{A993A175-895B-4DC7-B492-3E11685E5FCC}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppVerName={#MyAppName} {#AppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\fort-tunnel
DefaultGroupName=fort-tunnel
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=fort-tunnel-setup-{#AppVersion}-windows-amd64
SetupIconFile=assets\fort-tunnel.ico
UninstallDisplayIcon={app}\fort-tunnel.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
ChangesAssociations=yes
CloseApplications=no
AllowNoIcons=yes
UsePreviousAppDir=yes
UsePreviousTasks=no
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=fort-tunnel Windows installer
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#AppVersion}
SetupLogging=yes
ShowLanguageDialog=yes
UsePreviousLanguage=no
LanguageDetectionMethod=none

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zhcn"; MessagesFile: "languages\ChineseSimplified.isl"

[CustomMessages]
en.OptionsGroup=Installation options:
en.TaskService=Register Windows service
en.TaskAssoc=Associate .ftyaml configuration files
en.IconConfig=Services
en.IconExamples=Examples
en.IconTools=RDP tools
en.IconUninstall=Uninstall fort-tunnel
en.ErrWriteConfig=Failed to write the service configuration: %1%nCheck disk permissions and free space.
en.RuntimeInstallTitle=Installing .NET Desktop Runtime
en.RuntimeInstallText=Setup is installing the required .NET Desktop Runtime x64. This may take a few minutes. Please wait...
en.ErrRuntimeInstall=Failed to install the .NET 10 Desktop Runtime (installer returned %1).%nInstall the .NET 10 Desktop Runtime x64 manually and try again.
en.ErrServiceInstall=Failed to register the fort-tunnel service (service tool returned %1).%nCheck the log files under services\logs.
en.ErrServiceStart=The fort-tunnel service was registered but failed to start (service tool returned %1).%nCheck the log files under services\logs, or open services.msc.
en.FileTypeDescription=fort-tunnel configuration file
zhcn.OptionsGroup=安装选项：
zhcn.TaskService=注册 Windows 系统服务
zhcn.TaskAssoc=关联 .ftyaml 配置文件
zhcn.IconConfig=服务目录
zhcn.IconExamples=示例配置
zhcn.IconTools=RDP 工具
zhcn.IconUninstall=卸载 fort-tunnel
zhcn.ErrWriteConfig=写入服务配置失败：%1%n请检查磁盘权限和可用空间。
zhcn.RuntimeInstallTitle=正在安装 .NET Desktop Runtime
zhcn.RuntimeInstallText=安装向导正在安装必需的 .NET Desktop Runtime x64，这可能需要几分钟，请稍候...
zhcn.ErrRuntimeInstall=安装 .NET 10 Desktop Runtime 失败（安装程序返回 %1）。%n请手动安装 .NET 10 Desktop Runtime x64 后重试。
zhcn.ErrServiceInstall=注册 fort-tunnel 服务失败（服务工具返回 %1）。%n请检查安装目录 services\logs 下的日志。
zhcn.ErrServiceStart=fort-tunnel 服务已注册，但启动失败（服务工具返回 %1）。%n请检查安装目录 services\logs 下的日志，或运行 services.msc。
zhcn.FileTypeDescription=fort-tunnel 配置文件

[Tasks]
Name: "service"; Description: "{cm:TaskService}"; GroupDescription: "{cm:OptionsGroup}"
Name: "assoc"; Description: "{cm:TaskAssoc}"; GroupDescription: "{cm:OptionsGroup}"

[InstallDelete]
Type: files; Name: "{app}\services\start_services.bat"
Type: files; Name: "{app}\services\stop_services.bat"
Type: files; Name: "{app}\services\restart_services.bat"
Type: files; Name: "{app}\services\status_services.bat"
Type: files; Name: "{app}\fort-tunnel-service.exe"
Type: files; Name: "{app}\fort-tunnel-service.xml"

[Files]
Source: "{#SourceDir}\fort-tunnel.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\ftyaml-launcher.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\fort-tunnel-guard.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "detect-dotnet-runtime.ps1"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\windowsdesktop-runtime-win-x64.exe"; DestDir: "{tmp}"; Flags: dontcopy
Source: "examples\*"; DestDir: "{app}\examples"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "services\*.bat"; DestDir: "{app}\services"; Flags: ignoreversion; Tasks: service
Source: "services\*.ps1"; DestDir: "{app}\services"; Flags: ignoreversion; Tasks: service
Source: "services\guard.yaml"; DestDir: "{app}\services"; Flags: ignoreversion onlyifdoesntexist; Tasks: service
Source: "tools\*"; DestDir: "{app}\tools"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.ftsetup.txt"; Flags: ignoreversion
Source: "{#SourceDir}\LICENSE.fort-tunnel.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "assets\fort-tunnel.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{cm:IconConfig}"; Filename: "{app}\services"
Name: "{group}\{cm:IconExamples}"; Filename: "{app}\examples"
Name: "{group}\{cm:IconTools}"; Filename: "{app}\tools"
Name: "{group}\{cm:IconUninstall}"; Filename: "{uninstallexe}"

[Registry]
Root: HKCR; Subkey: ".ftyaml"; ValueType: string; ValueName: ""; ValueData: "FortTunnel.Config"; Flags: uninsdeletekey; Tasks: assoc
Root: HKCR; Subkey: "FortTunnel.Config"; ValueType: string; ValueName: ""; ValueData: "{cm:FileTypeDescription}"; Flags: uninsdeletekey; Tasks: assoc
Root: HKCR; Subkey: "FortTunnel.Config\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\fort-tunnel.ico,0"; Tasks: assoc
Root: HKCR; Subkey: "FortTunnel.Config\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\ftyaml-launcher.exe"" ""%1"""; Flags: uninsdeletekey; Tasks: assoc

[UninstallDelete]
Type: filesandordirs; Name: "{app}\services"

[Code]
const
  FirewallRuleName = 'fort-tunnel services';
  GuardExecutableName = 'fort-tunnel-guard.exe';
  RuntimeInstallerName = 'windowsdesktop-runtime-win-x64.exe';
  RuntimeDetectScriptName = 'detect-dotnet-runtime.ps1';
  RequiredDesktopRuntimeMajor = '10';

var
  RuntimeProgressPage: TOutputMarqueeProgressWizardPage;

function Msg(const Name: String): String;
begin
  Result := CustomMessage(Name);
  StringChangeEx(Result, '%n', #13#10, True);
end;

procedure InitializeWizard;
begin
  RuntimeProgressPage := CreateOutputMarqueeProgressPage(
    Msg('RuntimeInstallTitle'),
    Msg('RuntimeInstallText'));
end;

function IsDotNetDesktopRuntimeInstalled: Boolean;
var
  PowerShell, Script, Params: String;
  Code: Integer;
begin
  Result := False;
  ExtractTemporaryFile(RuntimeDetectScriptName);
  Script := ExpandConstant('{tmp}\' + RuntimeDetectScriptName);

  PowerShell := ExpandConstant('{win}\System32\WindowsPowerShell\v1.0\powershell.exe');
  if not FileExists(PowerShell) then
    PowerShell := 'powershell.exe';

  Params := '-NoProfile -ExecutionPolicy Bypass -File "' + Script +
    '" -MajorVersion ' + RequiredDesktopRuntimeMajor;

  if not Exec(PowerShell, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
  begin
    Log('.NET Desktop Runtime detection script could not be started');
    Exit;
  end;
  Log('.NET Desktop Runtime detection script exited with code ' + IntToStr(Code));
  Result := Code = 0;
end;

function EnsureDotNetRuntime(var NeedsRestart: Boolean): String;
var
  InstallerPath: String;
  Code: Integer;
  ShowedProgress: Boolean;
begin
  Result := '';
  ShowedProgress := False;
  if not WizardSilent then
  begin
    RuntimeProgressPage.Show;
    RuntimeProgressPage.Animate;
    ShowedProgress := True;
  end;
  try
    if IsDotNetDesktopRuntimeInstalled then
      Exit;

    ExtractTemporaryFile(RuntimeInstallerName);
    InstallerPath := ExpandConstant('{tmp}\' + RuntimeInstallerName);
    if not WizardSilent then
      RuntimeProgressPage.Animate;

    Log('Installing .NET Desktop Runtime: ' + InstallerPath);
    if not Exec(InstallerPath, '/install /quiet /norestart', '', SW_HIDE,
      ewWaitUntilTerminated, Code) then
    begin
      Log('.NET Desktop Runtime installer could not be started');
      Result := FmtMessage(Msg('ErrRuntimeInstall'), ['?']);
      Exit;
    end;
    Log('.NET Desktop Runtime installer exited with code ' + IntToStr(Code));
    if Code = 3010 then
      NeedsRestart := True;
    if (Code <> 0) and (Code <> 3010) then
      Result := FmtMessage(Msg('ErrRuntimeInstall'), [IntToStr(Code)]);
  finally
    if ShowedProgress then
      RuntimeProgressPage.Hide;
  end;
end;

function RunInitConfig(var ExitCode: Integer): Boolean;
var
  PowerShell, Script, Params: String;
begin
  ExitCode := -1;
  Script := ExpandConstant('{app}\services\init_config.ps1');

  PowerShell := ExpandConstant('{win}\System32\WindowsPowerShell\v1.0\powershell.exe');
  if not FileExists(PowerShell) then
    PowerShell := 'powershell.exe';

  Params := '-NoProfile -ExecutionPolicy Bypass -File "' + Script + '"';

  Result := Exec(PowerShell, Params, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  NeedsRestart := False;

  Result := EnsureDotNetRuntime(NeedsRestart);
  if Result <> '' then
    Exit;

  { Stop/uninstall existing services before [Files] replaces running binaries. }
  if FileExists(ExpandConstant('{app}\fort-tunnel-service.exe')) then
  begin
    Exec(ExpandConstant('{app}\fort-tunnel-service.exe'), 'stop',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
    Exec(ExpandConstant('{app}\fort-tunnel-service.exe'), 'uninstall',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
  end;
  if FileExists(ExpandConstant('{app}\' + GuardExecutableName)) then
  begin
    Exec(ExpandConstant('{app}\' + GuardExecutableName), 'stop',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
    Exec(ExpandConstant('{app}\' + GuardExecutableName), 'uninstall',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;

  if not WizardIsTaskSelected('service') then
    Exit;

  if RunInitConfig(Code) then
    Exit;

  if not WizardSilent then
  begin
    if Code = 13 then
      MsgBox(FmtMessage(Msg('ErrServiceStart'), [IntToStr(Code)]), mbError, MB_OK)
    else if (Code = 11) or (Code = 12) then
      MsgBox(FmtMessage(Msg('ErrServiceInstall'), [IntToStr(Code)]), mbError, MB_OK)
    else
      MsgBox(FmtMessage(Msg('ErrWriteConfig'), [ExpandConstant('{app}\services\service.yaml')]), mbError, MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
begin
  if CurUninstallStep <> usUninstall then
    Exit;

  if FileExists(ExpandConstant('{app}\' + GuardExecutableName)) then
  begin
    Exec(ExpandConstant('{app}\' + GuardExecutableName), 'stop',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
    Exec(ExpandConstant('{app}\' + GuardExecutableName), 'uninstall',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
  end
  else if FileExists(ExpandConstant('{app}\fort-tunnel-service.exe')) then
  begin
    Exec(ExpandConstant('{app}\fort-tunnel-service.exe'), 'stop',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
    Exec(ExpandConstant('{app}\fort-tunnel-service.exe'), 'uninstall',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
  end;

  Exec(ExpandConstant('{sys}\netsh.exe'),
    'advfirewall firewall delete rule name="' + FirewallRuleName + '"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
end;
