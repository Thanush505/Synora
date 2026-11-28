<#
.SYNOPSIS
  Verifies a publicly deployed Synora Relay instance (Phase 3 / P4.5 Cutover Gate) without handling secrets.
.EXAMPLE
  .\scripts\verify-public-relay.ps1 -RelayUrl "https://relay.yourdomain.example" -ExpectedApnsEnvironment "sandbox"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$RelayUrl,

    [ValidateSet('sandbox', 'production', 'any')]
    [string]$ExpectedApnsEnvironment = 'any'
)

$ErrorActionPreference = 'Stop'
$uri = [Uri]$RelayUrl.TrimEnd('/')
if ($uri.Scheme -ne 'https') {
    throw "RelayUrl must use https:// (got '$($uri.Scheme)://')."
}

Write-Host "=== 1. DNS Resolution for $($uri.Host) ==="
$addrs = [System.Net.Dns]::GetHostAddresses($uri.Host)
Write-Host ("Resolved IPs: " + (($addrs | ForEach-Object { $_.IPAddressToString }) -join ', '))

Write-Host "=== 2. HTTPS & Public CA Certificate Verification (/health) ==="
$curl = "$env:SystemRoot\System32\curl.exe"
$respJson = & $curl -fsS --tlsv1.2 "$($uri.AbsoluteUri.TrimEnd('/'))/health"
$health = $respJson | ConvertFrom-Json
Write-Host ("Health JSON: " + ($health | ConvertTo-Json -Compress))

if ($health.status -ne 'healthy') {
    throw "Relay reported unhealthy status: $($health.status)"
}
if ($health.downstreamProvider -ne 'APNs') {
    throw "Expected downstreamProvider='APNs' for live cutover, got '$($health.downstreamProvider)'."
}
if (-not $health.apnsConfigured) {
    throw "Relay APNs is NOT configured (apnsConfigured=false). Check TeamId, KeyId, BundleId, and .p8 key path."
}
if ($ExpectedApnsEnvironment -ne 'any' -and $health.apnsEnvironment -ne $ExpectedApnsEnvironment) {
    throw "APNs environment mismatch: Relay is '$($health.apnsEnvironment)', expected '$ExpectedApnsEnvironment'."
}

Write-Host "=== 3. Plaintext HTTP Rejection / Redirect Check ==="
$plainCode = & $curl -sS -o NUL -w '%{http_code}' "http://$($uri.Host)/health"
Write-Host "Plaintext GET http://$($uri.Host)/health -> HTTP $plainCode"
if ([int]$plainCode -eq 200) {
    throw "SECURITY FAILURE: Relay served HTTP 200 over plaintext HTTP instead of redirecting (301/308) or rejecting (426)."
}

Write-Host "=== 4. Unauthenticated Endpoint Protection Check ==="
$unauthCode = & $curl -sS -o NUL -w '%{http_code}' -X POST "$($uri.AbsoluteUri.TrimEnd('/'))/api/v1/notifications"
Write-Host "Unauthenticated POST /api/v1/notifications -> HTTP $unauthCode"
if ([int]$unauthCode -ne 401) {
    throw "Expected HTTP 401 on unauthenticated notification ingest, got $unauthCode."
}

Write-Host "=== Public Relay Cutover Verification PASSED ==="
