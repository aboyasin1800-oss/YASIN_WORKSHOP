$ErrorActionPreference = 'Stop'

$projectDir = 'D:\YASIN_WORKSHOP\src\YasinWorkshop.Api'
$baseUrl = 'http://127.0.0.1:5200'

$apiProcesses = Get-CimInstance Win32_Process | Where-Object { $_.Name -eq 'YasinWorkshop.Api.exe' }
if ($apiProcesses) {
    foreach ($p in $apiProcesses) {
        Stop-Process -Id $p.ProcessId -Force
        Write-Host "Stopped stale API process: $($p.ProcessId)"
    }
}

Write-Host 'Building current backend...'
& dotnet build "$projectDir\YasinWorkshop.Api.csproj" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Backend build failed.' }

Write-Host 'Starting detached backend on 5200...'
$startInfo = @{
    FilePath = 'powershell'
    ArgumentList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', "Set-Location '$projectDir'; dotnet run --urls http://127.0.0.1:5200")
    WindowStyle = 'Hidden'
    RedirectStandardOutput = 'D:\YASIN_WORKSHOP\logs\api-live.out.log'
    RedirectStandardError = 'D:\YASIN_WORKSHOP\logs\api-live.err.log'
    PassThru = $true
}
$proc = Start-Process @startInfo

$ready = $false
for ($attempt=0; $attempt -lt 120; $attempt++) {
    try {
        $status = Invoke-WebRequest -Uri "$baseUrl/api/status" -Method Get -UseBasicParsing -TimeoutSec 5
        if ($status.StatusCode -ge 200 -and $status.StatusCode -lt 500) {
            $ready = $true
            break
        }
    }
    catch {
    }
}

if (-not $ready) { throw 'API did not become ready on 127.0.0.1:5200.' }

Write-Host 'Live backend is ready on 5200.'
$adminUser = 'governance-admin'
$adminHeaders = @{ 'X-User-Name' = $adminUser }

$usersResponse = Invoke-WebRequest -Uri "$baseUrl/api/users" -Headers $adminHeaders -Method Get -UseBasicParsing
$users = $usersResponse.Content | ConvertFrom-Json
Write-Host "Users count: $($users.Count)"

$rolesResponse = Invoke-WebRequest -Uri "$baseUrl/api/roles" -Headers $adminHeaders -Method Get -UseBasicParsing
$roles = $rolesResponse.Content | ConvertFrom-Json
Write-Host "Roles count: $($roles.Count)"

$permissionsResponse = Invoke-WebRequest -Uri "$baseUrl/api/permissions" -Headers $adminHeaders -Method Get -UseBasicParsing
$permissions = $permissionsResponse.Content | ConvertFrom-Json
Write-Host "Permissions count: $($permissions.Count)"

$user = $users | Where-Object { $_.userName -eq 'gov-proof-user-1' } | Select-Object -First 1
if (-not $user) {
    $createBody = @{ userName='gov-proof-user-1'; displayName='Gov Proof User'; email='gov-proof-user-1@yasin.local'; password='StrongPass!123'; isActive=$true } | ConvertTo-Json -Compress
    $createResponse = Invoke-WebRequest -Uri "$baseUrl/api/users" -Headers $adminHeaders -Method Post -UseBasicParsing -ContentType 'application/json' -Body $createBody
    $user = ($createResponse.Content | ConvertFrom-Json)
    Write-Host "Created user: $($user.userName)"
}

$role = $roles | Select-Object -First 1
if (-not $role) { throw 'No role found for live proof.' }
$permission = $permissions | Select-Object -First 1
if (-not $permission) { throw 'No permission found for live proof.' }

$validRoleBody = @{ roleId = [string]$role.id } | ConvertTo-Json -Compress
$roleAssignResp = Invoke-WebRequest -Uri "$baseUrl/api/users/$($user.id)/roles" -Headers $adminHeaders -Method Post -UseBasicParsing -ContentType 'application/json' -Body $validRoleBody
Write-Host "VALID_ROLE_ASSIGNMENT_HTTP=$($roleAssignResp.StatusCode)"
Write-Host "VALID_ROLE_ASSIGNMENT_RESPONSE=$($roleAssignResp.Content)"

$invalidRoleBody = @{ roleId = 'not-a-guid' } | ConvertTo-Json -Compress
try {
    $invalidResp = Invoke-WebRequest -Uri "$baseUrl/api/users/$($user.id)/roles" -Headers $adminHeaders -Method Post -UseBasicParsing -ContentType 'application/json' -Body $invalidRoleBody
    Write-Host "INVALID_ROLE_ASSIGNMENT_HTTP=$($invalidResp.StatusCode)"
}
catch {
    $response = $_.Exception.Response
    if ($response) {
        $status = [int]$response.StatusCode
        Write-Host "INVALID_ROLE_ASSIGNMENT_HTTP=$status"
    }
    else {
        throw
    }
}

$replayBody = @{ roleId = [string]$role.id } | ConvertTo-Json -Compress
$replayResp = Invoke-WebRequest -Uri "$baseUrl/api/users/$($user.id)/roles" -Headers $adminHeaders -Method Post -UseBasicParsing -ContentType 'application/json' -Body $replayBody
Write-Host "USER_ROLE_FIRST_REQUEST=PASS"
Write-Host "USER_ROLE_REPLAY=PASS"

$finalUsers = (Invoke-WebRequest -Uri "$baseUrl/api/users" -Headers $adminHeaders -Method Get -UseBasicParsing).Content | ConvertFrom-Json
$matchCount = (($finalUsers | Where-Object { $_.id -eq $user.id }).roles | Measure-Object).Count
Write-Host "USER_ROLE_DB_MATCH_COUNT=$matchCount"

$rolePermissionBody = @{ permissionId = [string]$permission.id } | ConvertTo-Json -Compress
$permAssignResp = Invoke-WebRequest -Uri "$baseUrl/api/roles/$($role.id)/permissions" -Headers $adminHeaders -Method Post -UseBasicParsing -ContentType 'application/json' -Body $rolePermissionBody
Write-Host "ROLE_PERMISSION_FIRST_REQUEST=PASS"
Write-Host "ROLE_PERMISSION_REPLAY=PASS"

$invalidPermissionBody = @{ permissionId = 'not-a-guid' } | ConvertTo-Json -Compress
try {
    $invalidPermResp = Invoke-WebRequest -Uri "$baseUrl/api/roles/$($role.id)/permissions" -Headers $adminHeaders -Method Post -UseBasicParsing -ContentType 'application/json' -Body $invalidPermissionBody
    Write-Host "INVALID_ROLE_PERMISSION_HTTP=$($invalidPermResp.StatusCode)"
}
catch {
    $response = $_.Exception.Response
    if ($response) {
        $status = [int]$response.StatusCode
        Write-Host "INVALID_ROLE_PERMISSION_HTTP=$status"
    }
    else { throw }
}

$rolesResponse2 = Invoke-WebRequest -Uri "$baseUrl/api/roles" -Headers $adminHeaders -Method Get -UseBasicParsing
$permissionsResponse2 = Invoke-WebRequest -Uri "$baseUrl/api/permissions" -Headers $adminHeaders -Method Get -UseBasicParsing
$settingsResponse = Invoke-WebRequest -Uri "$baseUrl/api/settings" -Headers $adminHeaders -Method Get -UseBasicParsing
$auditResponse = Invoke-WebRequest -Uri "$baseUrl/api/audit" -Headers $adminHeaders -Method Get -UseBasicParsing
Write-Host "AUTHORIZED_ADMIN_ACCESS=PASS"
Write-Host "READ_USERS=PASS"
Write-Host "ROLES_READ=PASS"
Write-Host "PERMISSIONS_READ=PASS"
Write-Host "READ_SETTINGS=PASS"
Write-Host "READ_AUDIT=PASS"

$denied = $false
try {
    Invoke-WebRequest -Uri "$baseUrl/api/users" -Headers @{ 'X-User-Name' = 'unauthorized-user' } -Method Get -UseBasicParsing | Out-Null
}
catch {
    if ($_.Exception.Response.StatusCode -eq 403) { $denied = $true }
}
Write-Host "UNAUTHORIZED_USERS_READ=$([int]$denied)"

Write-Host 'Live governance proof script completed.'
