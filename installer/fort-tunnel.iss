; fort-tunnel Windows installer (Inno Setup 6.3+)
; Build with: scripts\build.ps1
; The build script downloads the latest stable fort-tunnel release, builds
; ftyaml-launcher.exe, prepares ..\build, and passes /DAppVersion=... /DSourceDir=...

#ifndef AppVersion
  #define AppVersion "0.0.0"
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
en.ErrServiceInstall=Failed to register the fort-tunnel service (WinSW returned %1).%nCheck the log files under services\logs.
en.ErrServiceStart=The fort-tunnel service was registered but failed to start (WinSW returned %1).%nCheck the log files under services\logs, or open services.msc.
en.FileTypeDescription=fort-tunnel configuration file
zhcn.OptionsGroup=安装选项：
zhcn.TaskService=注册 Windows 系统服务
zhcn.TaskAssoc=关联 .ftyaml 配置文件
zhcn.IconConfig=服务目录
zhcn.IconExamples=示例配置
zhcn.IconTools=RDP 工具
zhcn.IconUninstall=卸载 fort-tunnel
zhcn.ErrWriteConfig=写入服务配置失败：%1%n请检查磁盘权限和可用空间。
zhcn.ErrServiceInstall=注册 fort-tunnel 服务失败（WinSW 返回 %1）。%n请检查安装目录 services\logs 下的日志。
zhcn.ErrServiceStart=fort-tunnel 服务已注册，但启动失败（WinSW 返回 %1）。%n请检查安装目录 services\logs 下的日志，或运行 services.msc。
zhcn.FileTypeDescription=fort-tunnel 配置文件

[Tasks]
Name: "service"; Description: "{cm:TaskService}"; GroupDescription: "{cm:OptionsGroup}"
Name: "assoc"; Description: "{cm:TaskAssoc}"; GroupDescription: "{cm:OptionsGroup}"

[InstallDelete]
Type: files; Name: "{app}\services\start_services.bat"
Type: files; Name: "{app}\services\stop_services.bat"
Type: files; Name: "{app}\services\restart_services.bat"
Type: files; Name: "{app}\services\status_services.bat"

[Files]
Source: "{#SourceDir}\fort-tunnel.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\ftyaml-launcher.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\ftyaml-launcher.exe"; DestDir: "{tmp}"; Flags: dontcopy
Source: "{#SourceDir}\fort-tunnel-service.exe"; DestDir: "{app}"; DestName: "fort-tunnel-service.exe"; Flags: ignoreversion
Source: "assets\fort-tunnel-service.xml"; DestDir: "{app}"; Flags: ignoreversion
Source: "examples\*"; DestDir: "{app}\examples"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "services\*.bat"; DestDir: "{app}\services"; Flags: ignoreversion; Tasks: service
Source: "services\*.ps1"; DestDir: "{app}\services"; Flags: ignoreversion; Tasks: service
Source: "tools\*"; DestDir: "{app}\tools"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.ftsetup.txt"; Flags: ignoreversion
Source: "{#SourceDir}\LICENSE.fort-tunnel.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "assets\fort-tunnel.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{cm:IconConfig}"; Filename: "{sys}\explorer.exe"; Parameters: """{app}\services"""; Check: WizardIsTaskSelected('service')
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

function Msg(const Name: String): String;
begin
  Result := CustomMessage(Name);
  StringChangeEx(Result, '%n', #13#10, True);
end;

function RunServiceCommand(const Params: String): Integer;
var
  ResultCode: Integer;
begin
  Result := -1;
  if not FileExists(ExpandConstant('{app}\fort-tunnel-service.exe')) then
    Exit;
  Exec(ExpandConstant('{app}\fort-tunnel-service.exe'), Params,
    ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := ResultCode;
end;

function InstallService: Boolean;
var
  Code: Integer;
begin
  Result := False;

  Code := RunServiceCommand('install');
  if Code <> 0 then
  begin
    if not WizardSilent then
      MsgBox(FmtMessage(Msg('ErrServiceInstall'), [IntToStr(Code)]), mbError, MB_OK);
    Exit;
  end;

  Code := RunServiceCommand('start');
  if Code <> 0 then
  begin
    if not WizardSilent then
      MsgBox(FmtMessage(Msg('ErrServiceStart'), [IntToStr(Code)]), mbError, MB_OK);
    Exit;
  end;

  Result := True;
end;

function CreateDefaultConfig: Boolean;
var
  PowerShell, Script, Params: String;
  Code: Integer;
begin
  Script := ExpandConstant('{app}\services\init_config.ps1');

  PowerShell := ExpandConstant('{win}\System32\WindowsPowerShell\v1.0\powershell.exe');
  if not FileExists(PowerShell) then
    PowerShell := 'powershell.exe';

  Params := '-NoProfile -ExecutionPolicy Bypass -File "' + Script + '"';

  Result := Exec(PowerShell, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  NeedsRestart := False;

  { Stop/uninstall the existing service before [Files] tries to replace a
    running fort-tunnel.exe or fort-tunnel-service.exe. }
  if FileExists(ExpandConstant('{app}\fort-tunnel-service.exe')) then
  begin
    Exec(ExpandConstant('{app}\fort-tunnel-service.exe'), 'stop',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
    Exec(ExpandConstant('{app}\fort-tunnel-service.exe'), 'uninstall',
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then
    Exit;

  if not WizardIsTaskSelected('service') then
    Exit;

  if not CreateDefaultConfig then
  begin
    if not WizardSilent then
      MsgBox(FmtMessage(Msg('ErrWriteConfig'), [ExpandConstant('{app}\services\service.yaml')]), mbError, MB_OK);
    Exit;
  end;

  InstallService;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
begin
  if CurUninstallStep <> usUninstall then
    Exit;

  if FileExists(ExpandConstant('{app}\fort-tunnel-service.exe')) then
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
