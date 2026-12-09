; Build with NSIS 3.x after building dist/VoiceDock.exe.
Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID zlib

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"

!define APP "VoiceDock"
!define SHELL_ICON "VoiceDock-blurple.ico"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\VoiceDock"
!define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"

VIProductVersion "0.3.1.0"
VIAddVersionKey /LANG=1041 "ProductName" "VoiceDock"
VIAddVersionKey /LANG=1041 "ProductVersion" "0.3.1"
VIAddVersionKey /LANG=1041 "FileVersion" "0.3.1.0"
VIAddVersionKey /LANG=1041 "FileDescription" "VoiceDock セットアップ"
VIAddVersionKey /LANG=1041 "LegalCopyright" "VoiceDock"
Name "${APP}"
OutFile "..\dist\VoiceDock-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\VoiceDock"
ShowInstDetails show
ShowUninstDetails show

!define MUI_ICON "..\app\VoiceDock.ico"
!define MUI_UNICON "..\app\VoiceDock.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\VoiceDock.exe"
!define MUI_FINISHPAGE_RUN_TEXT "$(Launch)"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Japanese"

LangString Launch 1033 "Launch VoiceDock"
LangString Launch 1041 "VoiceDock を起動"
LangString QuitFirst 1033 "Quit VoiceDock from the system tray, then try again."
LangString QuitFirst 1041 "通知領域の VoiceDock を右クリックして「終了」を選び、もう一度実行してください。"
LangString Need64 1033 "64-bit Windows is required."
LangString Need64 1041 "64 ビット版 Windows が必要です。"
LangString UpdateFailed 1033 "Could not update VoiceDock.exe."
LangString UpdateFailed 1041 "VoiceDock.exe を更新できませんでした。"
LangString RemoveFailed 1033 "Could not remove VoiceDock.exe."
LangString RemoveFailed 1041 "VoiceDock.exe を削除できませんでした。"

!macro RequireClosed
    System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\VoiceDock.Desktop") p.r0'
    ${If} $0 == 0
        System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\VoiceDock.Desktop.Bridge") p.r0'
    ${EndIf}
    ${If} $0 != 0
        System::Call 'kernel32::CloseHandle(p r0)'
        MessageBox MB_ICONEXCLAMATION|MB_OK "$(QuitFirst)" /SD IDOK
        SetErrorLevel 2
        Abort
    ${EndIf}
!macroend

Function .onInit
    ${IfNot} ${Silent}
        !insertmacro MUI_LANGDLL_DISPLAY
    ${EndIf}
    ${IfNot} ${RunningX64}
        MessageBox MB_ICONEXCLAMATION|MB_OK "$(Need64)" /SD IDOK
        SetErrorLevel 3
        Abort
    ${EndIf}
    SetShellVarContext current
    SetRegView 64
    !insertmacro RequireClosed
FunctionEnd

Function un.onInit
    SetShellVarContext current
    SetRegView 64
    !insertmacro RequireClosed
FunctionEnd

Section "VoiceDock"
    SetOutPath "$INSTDIR"
    File "/oname=VoiceDock.exe.pending" "..\dist\VoiceDock.exe"
    ; Stage first so a failed extraction cannot truncate a previous installation.
    ClearErrors
    IfFileExists "$INSTDIR\VoiceDock.exe" 0 install_new
    Delete "$INSTDIR\VoiceDock.exe.previous"
    Rename "$INSTDIR\VoiceDock.exe" "$INSTDIR\VoiceDock.exe.previous"
    IfErrors install_failed
install_new:
    ClearErrors
    Rename "$INSTDIR\VoiceDock.exe.pending" "$INSTDIR\VoiceDock.exe"
    IfErrors rollback
    File "/oname=README.md" "..\README.md"
    File "..\README.ja.md"
    File "..\LICENSE"
    SetOutPath "$INSTDIR\docs"
    File "..\docs\PRODUCT-STATUS.md"
    File "..\docs\DESKTOP-PLAN.md"
    SetOutPath "$INSTDIR\assets"
    File "..\assets\readme-header.svg"
    File "..\assets\mixer.png"
    File "..\assets\overlay.png"
    File "..\assets\settings.png"
    SetOutPath "$INSTDIR\assets\en"
    File "..\assets\en\mixer.png"
    File "..\assets\en\overlay.png"
    File "..\assets\en\settings.png"
    SetOutPath "$INSTDIR"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    File "/oname=${SHELL_ICON}" "..\app\VoiceDock.ico"
    CreateShortcut "$SMPROGRAMS\VoiceDock.lnk" "$INSTDIR\VoiceDock.exe" "" "$INSTDIR\${SHELL_ICON}" 0
    System::Call 'shell32::SHChangeNotify(i 0x2000, i 5, w "$SMPROGRAMS\VoiceDock.lnk", p 0)'
    System::Call 'shell32::SHChangeNotify(i 0x2000, i 5, w "$INSTDIR\VoiceDock.exe", p 0)'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "${APP}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "0.3.1"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "${APP}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${SHELL_ICON},0"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
    Delete "$INSTDIR\VoiceDock.exe.previous"
    Goto done
rollback:
    Rename "$INSTDIR\VoiceDock.exe.previous" "$INSTDIR\VoiceDock.exe"
install_failed:
    Delete "$INSTDIR\VoiceDock.exe.pending"
    SetErrorLevel 4
    Abort "$(UpdateFailed)"
done:
SectionEnd

Section "Uninstall"
    ClearErrors
    Delete "$INSTDIR\VoiceDock.exe"
    IfErrors uninstall_failed
    ReadRegStr $0 HKCU "${RUN_KEY}" "VoiceDock"
    ${If} $0 == '"$INSTDIR\VoiceDock.exe" --tray'
        DeleteRegValue HKCU "${RUN_KEY}" "VoiceDock"
    ${EndIf}
    Delete "$SMPROGRAMS\VoiceDock.lnk"
    DeleteRegKey HKCU "${UNINSTALL_KEY}"
    Delete "$INSTDIR\README.md"
    Delete "$INSTDIR\README.ja.md"
    Delete "$INSTDIR\LICENSE"
    Delete "$INSTDIR\docs\PRODUCT-STATUS.md"
    Delete "$INSTDIR\docs\DESKTOP-PLAN.md"
    RMDir "$INSTDIR\docs"
    ; Clean up documentation from installs that predate the docs directory.
    Delete "$INSTDIR\PRODUCT-STATUS.md"
    Delete "$INSTDIR\DESKTOP-PLAN.md"
    Delete "$INSTDIR\assets\readme-header.svg"
    Delete "$INSTDIR\assets\mixer.png"
    Delete "$INSTDIR\assets\overlay.png"
    Delete "$INSTDIR\assets\settings.png"
    Delete "$INSTDIR\assets\en\mixer.png"
    Delete "$INSTDIR\assets\en\overlay.png"
    Delete "$INSTDIR\assets\en\settings.png"
    RMDir "$INSTDIR\assets\en"
    RMDir "$INSTDIR\assets"
    Delete "$INSTDIR\${SHELL_ICON}"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    Goto done
uninstall_failed:
    SetErrorLevel 5
    Abort "$(RemoveFailed)"
done:
SectionEnd
