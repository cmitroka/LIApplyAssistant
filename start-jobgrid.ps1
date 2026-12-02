# Restarts local JobGrid: API on http://127.0.0.1:5088 and Angular on http://localhost:4200
$root = $PSScriptRoot

Write-Host "Stopping anything already running..."
Stop-Process -Name CjmApplyApi -Force -ErrorAction SilentlyContinue
foreach ($port in 5088, 4200) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue }
}
Start-Sleep -Seconds 2

Write-Host "Starting API..."
Start-Process powershell -ArgumentList "-NoExit", "-ExecutionPolicy", "Bypass", "-File", "`"$root\CjmApplyApi\restart.ps1`"" -WindowStyle Minimized

Write-Host "Starting web..."
Start-Process powershell -ArgumentList "-NoExit", "-Command", "Set-Location `"$root\web`"; npm start" -WindowStyle Minimized

Write-Host "Waiting for the web app..."
for ($i = 0; $i -lt 60; $i++) {
    if (Get-NetTCPConnection -LocalPort 4200 -State Listen -ErrorAction SilentlyContinue) { break }
    Start-Sleep -Seconds 2
}
Start-Process "http://localhost:4200/jobs"
Write-Host "JobGrid is up."
