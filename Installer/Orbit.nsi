; Build-Installer.ps1 validates the package and supplies all preprocessor inputs.
Unicode True
RequestExecutionLevel user
ManifestDPIAware True
ManifestSupportedOS all
CRCCheck force
SetCompressor zlib
; The app is already compressed. Keep installed files byte-verifiable in this bundle.
SetCompress off
SetDatablockOptimize off
Name "Orbit"
Caption "Orbit Setup"
UninstallCaption "Remove Orbit"
BrandingText "Orbit   /   osu!standard"
OutFile "${OUTFILE}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "Orbit"
VIAddVersionKey FileDescription "Orbit per-user desktop installer"
VIAddVersionKey CompanyName "Orbit"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey LegalCopyright "Orbit contributors"
AutoCloseWindow true
ShowInstDetails nevershow
ShowUninstDetails nevershow
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "WinVer.nsh"
!include "x64.nsh"
!include "${PAYLOAD}"
!define MUI_ICON "${APPICON}"
!define MUI_UNICON "${APPICON}"
!define MUI_INSTFILESPAGE_COLORS "405926 F2F2F2"
!define UNINSTALLKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\OrbitOsuTracker"
!define SHORTCUT "Orbit - osu! tracker.lnk"

Page custom Welcome WelcomeLeave
!insertmacro MUI_PAGE_INSTFILES
!define MUI_UNCONFIRMPAGE_TEXT_TOP "This removes Orbit and its shortcuts. Game files, scores, replays, and account settings are kept. To remove your saved Orbit data first, cancel and use Clear history in the app."
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Var DesktopCheck
Var LaunchCheck
Var WantsDesktop
Var Launch
Var Logo

!macro PerUser
  SetShellVarContext current
  SetRegView 64
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\OrbitTracker"
!macroend

!macro WaitForExit
  ${Do}
    System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\OrbitTracker39127") p.r0'
    ${If} $0 P= 0
      ${ExitDo}
    ${EndIf}
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "Close Orbit, then select Retry to continue." /SD IDCANCEL IDRETRY +2
    Abort "Orbit is still running."
  ${Loop}
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP|MB_OK "Orbit requires 64-bit Windows 10 or newer." /SD IDOK
    Abort
  ${EndIf}
  !insertmacro PerUser
  ; This installer is interactive only. Invoking with /S cannot install Orbit.
  IfSilent 0 +2
    Abort
  ReadRegStr $0 HKCU "${UNINSTALLKEY}" "InstallLocation"
  ${If} $0 != $INSTDIR
  ${AndIf} ${FileExists} "$INSTDIR\*.*"
    MessageBox MB_ICONSTOP|MB_OK "The Orbit installation folder already contains unrelated files. Please move them before installing."
    Abort
  ${EndIf}
FunctionEnd

Function Welcome
  !insertmacro MUI_HEADER_TEXT "Install Orbit" "Replay analysis and training for osu!stable and osu!lazer"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateIcon} 0 5u 28u 28u ""
  Pop $1
  ${NSD_SetIconFromInstaller} $1 $Logo
  ${NSD_CreateLabel} 32u 2u -32u 36u "Orbit adds a Start menu shortcut for your Windows account. Your library stays on this PC. Updating keeps your settings and play history."
  Pop $1
  ${NSD_CreateLabel} 0 45u 100% 10u "Install location"
  Pop $1
  ${NSD_CreateLabel} 0 58u 100% 25u "$INSTDIR"
  Pop $1
  ${NSD_CreateCheckBox} 0 91u 100% 15u "Add a desktop shortcut"
  Pop $DesktopCheck
  ReadRegDWORD $0 HKCU "${UNINSTALLKEY}" "CreatedDesktopShortcut"
  ${If} $0 == 1
  ${AndIf} ${FileExists} "$DESKTOP\${SHORTCUT}"
    ${NSD_Check} $DesktopCheck
  ${EndIf}
  ${NSD_CreateCheckBox} 0 109u 100% 15u "Open Orbit when setup finishes"
  Pop $LaunchCheck
  ${NSD_Check} $LaunchCheck
  GetDlgItem $0 $HWNDPARENT 1
  SendMessage $0 ${WM_SETTEXT} 0 "STR:&Install"
  nsDialogs::Show
  System::Call 'user32::DestroyIcon(p $Logo)'
FunctionEnd

Function WelcomeLeave
  ${NSD_GetState} $DesktopCheck $WantsDesktop
  ${NSD_GetState} $LaunchCheck $Launch
FunctionEnd

Section "Orbit"
  !insertmacro WaitForExit
  SetOutPath "$INSTDIR"
  ; Stage replacement on the same volume, retaining the old binary on write failure.
  File "/oname=Orbit.new" "${PACKAGE}\Orbit.exe"
  System::Call 'kernel32::MoveFileExW(w "$INSTDIR\Orbit.new", w "$INSTDIR\Orbit.exe", i 9)i.r0'
  ${If} $0 == 0
    Delete "$INSTDIR\Orbit.new"
    MessageBox MB_ICONSTOP|MB_OK "Could not update Orbit. Close the app and check write access to its folder."
    Abort
  ${EndIf}
  !insertmacro InstallDocuments
  SetOutPath "$INSTDIR"
  ClearErrors
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "${UNINSTALLKEY}" "DisplayName" "Orbit - osu! tracker"
  WriteRegStr HKCU "${UNINSTALLKEY}" "DisplayIcon" "$INSTDIR\Orbit.exe,0"
  WriteRegStr HKCU "${UNINSTALLKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALLKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALLKEY}" "Publisher" "Orbit"
  WriteRegStr HKCU "${UNINSTALLKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNINSTALLKEY}" "EstimatedSize" ${SIZE_KB}
  WriteRegDWORD HKCU "${UNINSTALLKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALLKEY}" "NoRepair" 1
  ${If} ${Errors}
    MessageBox MB_ICONSTOP|MB_OK "Could not register Orbit in Windows. Check your file permissions and retry setup."
    Abort
  ${EndIf}
  CreateShortCut "$SMPROGRAMS\${SHORTCUT}" "$INSTDIR\Orbit.exe"
  ${If} $WantsDesktop == ${BST_CHECKED}
    CreateShortCut "$DESKTOP\${SHORTCUT}" "$INSTDIR\Orbit.exe"
    WriteRegDWORD HKCU "${UNINSTALLKEY}" "CreatedDesktopShortcut" 1
  ${Else}
    ReadRegDWORD $0 HKCU "${UNINSTALLKEY}" "CreatedDesktopShortcut"
    ${If} $0 == 1
      Delete "$DESKTOP\${SHORTCUT}"
    ${EndIf}
    WriteRegDWORD HKCU "${UNINSTALLKEY}" "CreatedDesktopShortcut" 0
  ${EndIf}
SectionEnd

Function .onInstSuccess
  ${If} $Launch == ${BST_CHECKED}
    SetOutPath "$INSTDIR"
    ExecShell "open" "$INSTDIR\Orbit.exe"
  ${EndIf}
FunctionEnd

Function un.onInit
  !insertmacro PerUser
  IfSilent 0 +2
    Abort
  ReadRegStr $0 HKCU "${UNINSTALLKEY}" "InstallLocation"
  ${If} $0 != $INSTDIR
    MessageBox MB_ICONSTOP|MB_OK "No Orbit installation was found for this Windows user."
    Abort
  ${EndIf}
FunctionEnd

Section "Uninstall"
  !insertmacro WaitForExit
  ClearErrors
  Delete "$INSTDIR\Orbit.exe"
  ${If} ${Errors}
    MessageBox MB_ICONSTOP|MB_OK "Could not remove Orbit. Close the app and retry."
    Abort
  ${EndIf}
  Delete "$SMPROGRAMS\${SHORTCUT}"
  ReadRegDWORD $0 HKCU "${UNINSTALLKEY}" "CreatedDesktopShortcut"
  ${If} $0 == 1
    Delete "$DESKTOP\${SHORTCUT}"
  ${EndIf}
  !insertmacro RemoveDocuments
  Delete "$INSTDIR\Uninstall.exe"
  DeleteRegKey HKCU "${UNINSTALLKEY}"
  ; Only remove empty install directories. Never remove the profile or game.
  RMDir "$INSTDIR\ThirdParty"
  RMDir "$INSTDIR"
SectionEnd

