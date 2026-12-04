$ErrorActionPreference = 'Stop'
$resp = Invoke-WebRequest -Uri 'http://127.0.0.1:5200/api/status' -Method Get -UseBasicParsing
Write-Host "HTTP:$($resp.StatusCode)"
Write-Host $resp.Content
