$ErrorActionPreference = 'Stop'

try {
    $response = Invoke-WebRequest -Uri 'http://127.0.0.1:5200/health' -UseBasicParsing -TimeoutSec 20
    Write-Host ('STATUS=' + $response.StatusCode)
    Write-Host $response.Content
}
catch {
    Write-Host ('HEALTH_ERROR=' + $_.Exception.Message)
    exit 1
}
