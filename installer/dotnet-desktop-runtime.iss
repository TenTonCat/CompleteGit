; Checks for the .NET Desktop Runtime the app needs and, when it's missing, offers to download and run
; Microsoft's installer before files are copied. Include from the main script after [Setup].
; Expects DotNetMajor (e.g. "10") to be #defined.

[Code]
const
  RuntimeUrl = 'https://aka.ms/dotnet/{#DotNetMajor}.0/windowsdesktop-runtime-win-x64.exe';
  RuntimeFile = 'windowsdesktop-runtime-win-x64.exe';

var
  RuntimeDownloadPage: TDownloadWizardPage;
  InstallRuntime: Boolean;

function HasDesktopRuntime(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\{#DotNetMajor}.*'), FindRec);
  if Result then
    FindClose(FindRec);
end;

procedure InitializeWizard();
begin
  RuntimeDownloadPage := CreateDownloadPage('Downloading .NET Desktop Runtime',
    'Setup is downloading the .NET {#DotNetMajor} Desktop Runtime from Microsoft.', nil);
  RuntimeDownloadPage.ShowBaseNameInsteadOfUrl := True;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  InstallRuntime := False;
  if HasDesktopRuntime() then
    Exit;
  case SuppressibleMsgBox('{#AppName} needs the .NET {#DotNetMajor} Desktop Runtime (x64), which is not installed.' + #13#10#13#10 +
      'Download and install it from Microsoft now (about 60 MB, asks for administrator permission)?' + #13#10#13#10 +
      'Choose No to install {#AppName} anyway and add the runtime yourself later.',
      mbConfirmation, MB_YESNOCANCEL, IDNO) of
    IDYES: InstallRuntime := True;
    IDCANCEL: Result := False;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: Integer;
begin
  Result := True;
  if (CurPageID <> wpReady) or not InstallRuntime then
    Exit;
  RuntimeDownloadPage.Clear;
  RuntimeDownloadPage.Add(RuntimeUrl, RuntimeFile, '');
  RuntimeDownloadPage.Show;
  try
    try
      RuntimeDownloadPage.Download;
    except
      SuppressibleMsgBox('The runtime download failed: ' + GetExceptionMessage + #13#10#13#10 +
        'Setup will continue; install the .NET {#DotNetMajor} Desktop Runtime from https://dotnet.microsoft.com/download later.',
        mbError, MB_OK, IDOK);
      Exit;
    end;
  finally
    RuntimeDownloadPage.Hide;
  end;
  if not ShellExec('', ExpandConstant('{tmp}\' + RuntimeFile), '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, Code)
    or ((Code <> 0) and (Code <> 3010) and (Code <> 1638)) then
    SuppressibleMsgBox('The .NET runtime installer did not finish (code ' + IntToStr(Code) + '). ' +
      'Setup will continue; install the runtime from https://dotnet.microsoft.com/download if {#AppName} does not start.',
      mbError, MB_OK, IDOK);
end;
