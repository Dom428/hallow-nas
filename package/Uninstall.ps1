# Hallow NAS's own uninstaller (run from Windows Settings > Apps, or directly). Nothing on the NAS changes.
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Hallow NAS'
Add-Type -AssemblyName System.Windows.Forms
$keep = [System.Windows.Forms.MessageBox]::Show("Uninstall Hallow NAS?`n`nKeep its settings and the NAS's trusted fingerprint (in %APPDATA%\HallowNAS)?`n`nYes = keep them, No = remove them too.", 'Uninstall Hallow NAS', 'YesNoCancel', 'Question')
if ($keep -eq 'Cancel') { return }
$exe = Join-Path $dest 'HallowNAS.exe'
if ((Get-Process HallowNAS -ErrorAction SilentlyContinue) -and (Test-Path $exe)) {
    $r = & $exe --cmd quit
    if ($r -like 'error busy*') { [System.Windows.Forms.MessageBox]::Show('Hallow NAS is updating something on the NAS right now. Try again when it has finished.', 'Hallow NAS') | Out-Null; return }
    Start-Sleep -Seconds 2
}
Get-Process HallowNAS -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Milliseconds 600
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) { Remove-Item (Join-Path $dir 'Hallow NAS.lnk') -ErrorAction SilentlyContinue }
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HallowNAS' -Recurse -ErrorAction SilentlyContinue
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'HallowNAS' -ErrorAction SilentlyContinue   # if Hallow Setup added tray start
if ($keep -eq 'No') { Remove-Item (Join-Path $env:APPDATA 'HallowNAS') -Recurse -Force -ErrorAction SilentlyContinue }   # settings, known_hosts, updates.json, status.json, crash reports
# the folder holds this script, so remove it a moment after we exit
Start-Process cmd.exe -ArgumentList "/c timeout /t 2 /nobreak >nul & rmdir /s /q `"$dest`"" -WindowStyle Hidden
[System.Windows.Forms.MessageBox]::Show('Hallow NAS is uninstalled.', 'Hallow NAS') | Out-Null
