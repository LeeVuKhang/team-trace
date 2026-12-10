<#
.SYNOPSIS
Copies the local Microsoft sign-in settings from the repository .env file into .NET user secrets
for TeamTrace.Api, so `dotnet run --launch-profile https` picks them up.

.DESCRIPTION
`dotnet run` does not read .env. This script reads MICROSOFT_* (and optional DATABASE_CONNECTION_STRING)
from .env and writes them to the API's user-secret store (UserSecretsId TeamTrace.Api-development).
Secret values are never printed.

.EXAMPLE
pwsh scripts/set-local-auth-secrets.ps1
#>
[CmdletBinding()]
param(
    [string]$EnvFile = (Join-Path $PSScriptRoot '..\.env')
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $EnvFile)) { throw "Missing $EnvFile. Copy .env.example to .env and fill in the MICROSOFT_* values." }

$values = @{}
foreach ($line in Get-Content $EnvFile) {
    if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$') {
        $values[$Matches[1]] = $Matches[2].Trim('"').Trim("'")
    }
}

function Get-EnvValue([string]$name, [string]$default = '') {
    if ($values.ContainsKey($name) -and $values[$name] -ne '') { return $values[$name] }
    return $default
}

$tenant = Get-EnvValue 'MICROSOFT_TENANT_ID' 'common'
$clientId = Get-EnvValue 'MICROSOFT_CLIENT_ID'
$clientSecret = Get-EnvValue 'MICROSOFT_CLIENT_SECRET'
$missing = @()
if (-not $clientId) { $missing += 'MICROSOFT_CLIENT_ID' }
if (-not $clientSecret) { $missing += 'MICROSOFT_CLIENT_SECRET' }
if ($missing) { throw "Set $($missing -join ', ') in $EnvFile first (ask the app registration owner for the secret)." }

$apiOrigin = Get-EnvValue 'AUTH_PUBLIC_ORIGIN' 'https://localhost:7080'
$frontendOrigin = Get-EnvValue 'AUTH_FRONTEND_ORIGIN' 'https://localhost:4200'

$secrets = [ordered]@{
    'Authentication:PublicOrigin'           = $apiOrigin
    'Authentication:FrontendOrigin'         = $frontendOrigin
    'Cors:AllowedOrigins:0'                 = $frontendOrigin
    'Authentication:Microsoft:Enabled'      = 'true'
    'Authentication:Microsoft:TenantId'     = $tenant
    'Authentication:Microsoft:ClientId'     = $clientId
    'Authentication:Microsoft:ClientSecret' = $clientSecret
    'MicrosoftGraph:Enabled'                = (Get-EnvValue 'MICROSOFT_GRAPH_ENABLED' 'false')
}
$database = Get-EnvValue 'DATABASE_CONNECTION_STRING'
if ($database) { $secrets['ConnectionStrings:Database'] = $database }

$project = Join-Path $PSScriptRoot '..\src\backend\TeamTrace.Api'
foreach ($key in $secrets.Keys) {
    dotnet user-secrets set $key $secrets[$key] --project $project | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "dotnet user-secrets set failed for $key." }
}

Write-Host "Configured Microsoft sign-in (tenant '$tenant') for TeamTrace.Api user secrets:"
$secrets.Keys | ForEach-Object { Write-Host "  $_" }
Write-Host 'Next: dotnet run --project src/backend/TeamTrace.Api --launch-profile https'
Write-Host '      pnpm --dir src/frontend start:auth'
