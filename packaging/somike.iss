; Somike setup program (Inno Setup 6.7).
;
; Build it with scripts/publish.ps1 -Installer (or scripts/build-installer.ps1), which passes:
;   /DAppVersion=2.0.0         full version (with a pre-release suffix such as -beta.1, if any)
;   /DAppVersionNumeric=2.0.0  numeric part, for the file version resource
;   /DPayloadDir=<dir>         the folder made by scripts/publish.ps1
;   /DDryRun                   optional: accept an incomplete payload (to check this script)
;
; What it does beyond copying files:
; - installs to %ProgramFiles%\Somike, where somike-apoctl registers the audio effect (somike_apo.dll)
;   and where only administrators can change it: Windows loads that file into its audio engine;
; - asks a running Somike to exit and waits. It never ends a process itself;
; - update: replaces everything in the folder, also what 1.0 left there. If Windows is using the old audio
;   effect, the file is moved aside and Windows Audio restarts; the Ready page says so first;
; - uninstall: gives every microphone its original settings back before any file is deleted.
; Starting with Windows is a switch in the app: setup runs as administrator, which can be another account.

#if Ver < EncodeVer(6,7,0)
  #error Inno Setup 6.7 or newer is needed (winget install JRSoftware.InnoSetup)
#endif
#ifndef AppVersion
  #error Pass /DAppVersion=<version> (see scripts/build-installer.ps1)
#endif
#ifndef AppVersionNumeric
  #error Pass /DAppVersionNumeric=<x.y.z> (see scripts/build-installer.ps1)
#endif
#ifndef PayloadDir
  #error Pass /DPayloadDir=<dir> (see scripts/build-installer.ps1)
#endif

#define RequireFile(str Name) \
  FileExists(PayloadDir + "\" + Name) ? "" : Error(Name + " is missing in " + PayloadDir)
#ifndef DryRun
  #expr RequireFile("Somike.exe")
  #expr RequireFile("Somike.pri")
  #expr RequireFile("somike_engine.dll")
  #expr RequireFile("somike-apoctl.exe")
  #expr RequireFile("somike_apo.dll")
  #expr RequireFile("somike-selftest.exe")
#endif
#if FileExists(PayloadDir + "\somike_apo.dll")
  #define ApoHash GetSHA256OfFile(PayloadDir + "\somike_apo.dll")
#else
  #define ApoHash ""
#endif

#define Assets AddBackslash(SourcePath) + "..\src\ui\Assets"
#define Repo "https://github.com/xKleja/somike"

[Setup]
; The AppId of the original Somike 1.0: its installations are updated in place.
AppId={{88DD7E1A-5478-441D-8444-9CAE45D20948}
AppName=Somike
AppVersion={#AppVersion}
AppVerName=Somike {#AppVersion}
AppPublisher=xKleja
AppPublisherURL={#Repo}
AppSupportURL={#Repo}/issues
AppUpdatesURL={#Repo}/releases
AppCopyright=Copyright (c) 2026 Eric-MR and the Somike contributors
VersionInfoVersion={#AppVersionNumeric}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription=Somike setup
; ARM64 Windows has an ARM64 audio engine that cannot load the x64 audio effect.
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
; Windows 11. Must match TargetPlatformMinVersion in src/ui/Somike.csproj.
MinVersion=10.0.22000
PrivilegesRequired=admin
DefaultDirName={autopf}\Somike
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
AllowCancelDuringInstall=no
; Setup asks Somike to exit (see code.iss) and never closes anything by itself.
CloseApplications=no
RestartApplications=no
WizardStyle=modern dynamic windows11 hidebevels
ShowLanguageDialog=auto
WizardImageFile=
#if FileExists(Assets + "\Somike.png")
WizardSmallImageFile={#Assets}\Somike.png
#else
WizardSmallImageFile=
#endif
#if FileExists(Assets + "\Somike.ico")
SetupIconFile={#Assets}\Somike.ico
#elif !Defined(DryRun)
  #error src/ui/Assets/Somike.ico is missing
#endif
UninstallDisplayIcon={app}\Somike.exe
UninstallDisplayName=Somike
Compression=lzma2/ultra64
LZMAUseSeparateProcess=yes
SolidCompression=yes
SetupLogging=yes
UninstallLogging=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Messages]
en.ConfirmUninstall=Remove %1?%n%nYour microphones get their original settings back. Windows sound stops for a second, so leave calls and games first.
de.ConfirmUninstall=%1 entfernen?%n%nDeine Mikrofone bekommen ihre ursprünglichen Einstellungen zurück. Der Ton von Windows setzt kurz aus, verlasse also vorher Anrufe und Spiele.
en.FinishedLabel=Somike is installed. Open it to set up your microphone and pick an app.
de.FinishedLabel=Somike ist installiert. Öffne es, um dein Mikrofon einzurichten und eine App zu wählen.

[CustomMessages]
en.MicGroup=Microphone (Somike also offers this when you open it, and checks for calls and games first):
en.ConnectMicTask=Set up Somike on my default microphone now. Windows sound stops for a second.
en.ConnectingMic=Setting up Somike on your microphone...
en.ConnectFailed=Somike is installed, but it could not be set up on your microphone. Its settings are as before. Open Somike to try again.
en.ConnectFailedRestart=Somike is installed, but it could not be set up on your microphone, and Windows sound did not start again. Restart your PC, then open Somike to try again.
en.RestartToFinish=Somike is set up on your microphone. Restart your PC to finish: another audio service did not start again.
en.RestartingAudio=Restarting Windows Audio...
en.ReadyRestart=Windows sound:
en.ReadyRestartText=Stops for a second, because Windows is using the part of Somike that gets updated. Leave calls and games first.
en.RestartFailed=Somike is updated, but Windows Audio did not restart as it should. Restart your PC, then open Somike to check your microphone.
en.StillRunning=Somike is still running, maybe for another person who is signed in to this PC. Quit it there (right-click its icon next to the clock), then try again.
en.FixedFolder=Somike can only be installed in %1.
en.AppComment=Send one app's sound into your microphone
en.RestoreFailed=Your microphone settings could not be restored
en.RestoreFailedText=Restart your PC and uninstall Somike again. If you remove it anyway, restart your PC right after that: your microphone may not work until then.
en.RemoveAnyway=Remove anyway
en.StopUninstall=Cancel
en.KeepData=Keep your sounds and settings?
en.KeepDataText=If you install Somike again, it can use them. They are in:%n%n%1
en.Keep=Keep
en.Delete=Delete
de.MicGroup=Mikrofon (Somike bietet das auch beim Öffnen an und achtet dabei auf Anrufe und Spiele):
de.ConnectMicTask=Somike jetzt auf meinem Standardmikrofon einrichten. Der Ton von Windows setzt kurz aus.
de.ConnectingMic=Somike wird auf deinem Mikrofon eingerichtet...
de.ConnectFailed=Somike ist installiert, konnte aber nicht auf deinem Mikrofon eingerichtet werden. Seine Einstellungen sind wie vorher. Öffne Somike, um es noch einmal zu versuchen.
de.ConnectFailedRestart=Somike ist installiert, konnte aber nicht auf deinem Mikrofon eingerichtet werden, und der Ton von Windows ist nicht wieder gestartet. Starte deinen PC neu und öffne dann Somike, um es noch einmal zu versuchen.
de.RestartToFinish=Somike ist auf deinem Mikrofon eingerichtet. Starte deinen PC neu, um es abzuschließen: Ein anderer Audiodienst ist nicht wieder gestartet.
de.RestartingAudio=Windows-Audio wird neu gestartet...
de.ReadyRestart=Ton von Windows:
de.ReadyRestartText=Setzt kurz aus, weil Windows den Teil von Somike benutzt, der aktualisiert wird. Verlasse vorher Anrufe und Spiele.
de.RestartFailed=Somike ist aktualisiert, aber Windows-Audio wurde nicht richtig neu gestartet. Starte deinen PC neu und öffne dann Somike, um dein Mikrofon zu prüfen.
de.StillRunning=Somike läuft noch, vielleicht bei einer anderen Person, die an diesem PC angemeldet ist. Beende es dort (Rechtsklick auf das Symbol neben der Uhr) und versuche es dann noch einmal.
de.FixedFolder=Somike kann nur in %1 installiert werden.
de.AppComment=Den Ton einer App in dein Mikrofon senden
de.RestoreFailed=Deine Mikrofoneinstellungen konnten nicht wiederhergestellt werden
de.RestoreFailedText=Starte deinen PC neu und deinstalliere Somike noch einmal. Wenn du es trotzdem entfernst, starte deinen PC direkt danach neu: Bis dahin funktioniert dein Mikrofon möglicherweise nicht.
de.RemoveAnyway=Trotzdem entfernen
de.StopUninstall=Abbrechen
de.KeepData=Deine Sounds und Einstellungen behalten?
de.KeepDataText=Wenn du Somike wieder installierst, kann es sie weiter benutzen. Sie liegen hier:%n%n%1
de.Keep=Behalten
de.Delete=Löschen

[Tasks]
; Not named "setupmic" as in 1.0, which was on by default: setup would remember that choice.
Name: "connectmic"; Description: "{cm:ConnectMicTask}"; GroupDescription: "{cm:MicGroup}"; Flags: unchecked; Check: not ApoRegistered
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; Excludes: "\somike_apo.dll"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
#if ApoHash != ""
Source: "{#PayloadDir}\somike_apo.dll"; DestDir: "{app}"; Flags: ignoreversion uninsrestartdelete; Check: ApoNeedsCopy
#endif

[Icons]
Name: "{autoprograms}\Somike"; Filename: "{app}\Somike.exe"; Comment: "{cm:AppComment}"
Name: "{autodesktop}\Somike"; Filename: "{app}\Somike.exe"; Comment: "{cm:AppComment}"; Tasks: desktopicon

[Run]
Filename: "{app}\Somike.exe"; Description: "{cm:LaunchProgram,Somike}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; code.iss restores the microphones. This harmless entry takes the place of the one that 1.0 left in the uninstall
; log under the same RunOnceId, which would restart Windows Audio a second time.
Filename: "{app}\somike-apoctl.exe"; Parameters: "status"; RunOnceId: "RemoveSomikeApo"; Flags: runhidden waituntilterminated skipifdoesntexist

[UninstallDelete]
Type: files; Name: "{app}\somike_apo.dll.old-*"
Type: files; Name: "{app}\setup-mic.log"
Type: files; Name: "{autodesktop}\Somike.lnk"
Type: filesandordirs; Name: "{commonappdata}\Somike"

#include "code.iss"
