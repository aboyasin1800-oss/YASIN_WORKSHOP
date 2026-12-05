param(
    [ValidateSet('FAST', 'FULL')]
    [string]$Mode = 'FAST'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'ProjectOps.ps1')

$root = Split-Path $PSScriptRoot -Parent
$solution = Join-Path $root 'src\YasinWorkshop.slnx'
$testProject = Join-Path $root 'src\YasinWorkshop.Tests\YasinWorkshop.Tests.csproj'
$steps = [System.Collections.Generic.List[string]]::new()

try {
    $steps.Add('Build')
    & dotnet build $solution --nologo --no-restore -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    $steps.Add('Test')
    & dotnet test $testProject --nologo --logger 'console;verbosity=minimal' --no-restore --no-build -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'Test failed.' }

    if ($Mode -eq 'FULL') {
        $steps.Add('Run-api')
        $staleStopped = Stop-TrackedProjectApi
        if ($staleStopped) {
            Write-Host 'Stopped stale project API process before full verify.'
        }

        $preferredPort = Get-PreferredPort
        $port = $preferredPort
        for ($i = 0; $i -lt 10; $i++) {
            if (Test-PortAvailable -Port $port) { break }
            $port++
        }

        if (-not (Test-PortAvailable -Port $port)) {
            throw 'No free backend port was available for full verify.'
        }

        Start-ProjectApi -Port $port -LogPrefix 'verify-full' | Out-Null
        if (-not (Wait-ForHealth -Port $port -TimeoutSeconds 60)) {
            throw 'Backend did not become healthy within the timeout window.'
        }
        Write-Host ('Backend ready: PASS PORT=' + $port)

        $steps.Add('Smoke')
        $health = Invoke-RestMethod -Uri ('http://127.0.0.1:{0}/health' -f $port) -Method Get -TimeoutSec 20
        if ($health -ne 'Healthy') {
            throw 'Health endpoint did not return Healthy.'
        }

        $identity = Invoke-RestMethod -Uri ('http://127.0.0.1:{0}/api/identity' -f $port) -Method Get -TimeoutSec 20
        if (-not $identity.isAllowed -or $identity.databaseName -ne 'YASIN_WORKSHOP_ES_VALIDATION') {
            throw 'Identity endpoint did not confirm YASIN_WORKSHOP_ES_VALIDATION.'
        }
        Write-Host ('Smoke result: PASS PORT=' + $port)

        $steps.Add('Db-verify')
        $identitySummary = Get-ProjectIdentitySummary
        if ($identitySummary.Database -ne $identitySummary.ExpectedDatabase) {
            throw 'Database identity mismatch.'
        }
        if (Get-Command sqlcmd -ErrorAction SilentlyContinue) {
            $dbCheck = & sqlcmd -S $identitySummary.Server -d $identitySummary.Database -Q 'SELECT DB_NAME();' -h -1 -W 2>$null
            if ($LASTEXITCODE -ne 0) { throw 'sqlcmd database check failed.' }
        }
        Write-Host 'DB_VERIFY: PASS'

        $steps.Add('Stop-api')
        $stopped = Stop-TrackedProjectApi
        if (-not $stopped) {
            throw 'Project API process could not be stopped safely.'
        }
        Write-Host 'BACKEND_PROCESS_STOPPED_SAFELY=YES'
    }

    Write-Host ('VERIFY_MODE={0}' -f $Mode)
    Write-Host 'PASS'
    foreach ($step in $steps) {
        Write-Host ("- {0}" -f $step)
    }
}
catch {
    if (Get-Command Stop-TrackedProjectApi -ErrorAction SilentlyContinue) {
        Stop-TrackedProjectApi | Out-Null
    }

    Write-Host ('VERIFY_MODE={0}' -f $Mode)
    Write-Host 'FAIL'
    Write-Host ('FIRST_BROKEN_LINK={0}' -f $_.Exception.Message)
    Write-Host ('ROOT_CAUSE_EVIDENCE={0}' -f $_.Exception.Message)
    exit 1
}
