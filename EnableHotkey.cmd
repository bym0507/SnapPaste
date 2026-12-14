@echo off
set "SNAP_APP=%~dp0SnapPaste.exe"
powershell.exe -NoProfile -Command "$d=[Environment]::GetFolderPath('DesktopDirectory'); $file=Join-Path $d 'SnapPaste.lnk'; if(Test-Path -LiteralPath $file){Write-Host 'SnapPaste.lnk already exists. No changes made.';exit 1}; $lnk=(New-Object -ComObject WScript.Shell).CreateShortcut($file); $lnk.TargetPath=$env:SNAP_APP; $lnk.WorkingDirectory=Split-Path $env:SNAP_APP; $lnk.Hotkey='CTRL+ALT+P'; $lnk.Save(); Write-Host 'Desktop shortcut created. Press Ctrl+Alt+P to launch SnapPaste.'"
pause
