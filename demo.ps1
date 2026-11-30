<#
  Walks through the FactoryPulse business flow against a running deployment.

    ./demo.ps1                                   # Kubernetes: Ingress NGINX on localhost, host factorypulse.local
    ./demo.ps1 -Compose                          # Docker Compose: services on localhost:5001-5003

  Uses curl.exe (built into Windows 10+) so the Host header can be set without editing the hosts file.
#>
param(
    [switch]$Compose,
    [string]$IngressUrl = "http://localhost",
    [string]$IngressHost = "factorypulse.local",
    [int]$WaitSeconds = 240
)

$ErrorActionPreference = "Stop"

function Get-BaseUrl([string]$service) {
    if (-not $Compose) { return $IngressUrl }
    switch ($service) { "production" { "http://localhost:5001" } "inventory" { "http://localhost:5002" } default { "http://localhost:5003" } }
}

function Invoke-Api([string]$service, [string]$method, [string]$path, [string]$body) {
    $curlArgs = @("-s", "-X", $method, "$(Get-BaseUrl $service)$path", "-H", "Content-Type: application/json")
    if (-not $Compose) { $curlArgs += @("-H", "Host: $IngressHost") }
    $bodyFile = $null
    if ($body) {
        # Windows PowerShell 5.1 strips the quotes from JSON passed to native programs, so send it from a file.
        $bodyFile = [IO.Path]::GetTempFileName()
        [IO.File]::WriteAllText($bodyFile, $body)
        $curlArgs += @("--data-binary", "@$bodyFile")
    }
    try {
        $raw = (& curl.exe @curlArgs) -join ""
    }
    finally {
        if ($bodyFile) { Remove-Item $bodyFile -ErrorAction SilentlyContinue }
    }
    if ($LASTEXITCODE -ne 0) { throw "curl failed for $method $path" }
    if (-not $raw) { return }
    # Emit array items one by one (Windows PowerShell 5.1 returns a JSON array as a single object).
    foreach ($item in ($raw | ConvertFrom-Json)) { $item }
}

function Write-Step([string]$text) { Write-Host "`n=== $text" -ForegroundColor Cyan }

Write-Step "1. Raw material stock"
Invoke-Api inventory GET /api/inventory | Format-Table sku, onHand, reserved, available, lowStock -AutoSize

Write-Step "2. Create a work order: 300 x BOTTLE on LINE-1 (Inventory reserves material over gRPC)"
$order = (Invoke-Api production POST /api/workorders '{"product":"BOTTLE","quantity":300,"lineId":"LINE-1"}')[0]
$order | Format-List id, product, quantity, lineId, status, statusReason

Write-Step "3. A work order that is too big is Blocked"
$blocked = (Invoke-Api production POST /api/workorders '{"product":"JAR","quantity":2000,"lineId":"LINE-2"}')[0]
$blocked | Format-List id, status, statusReason

Write-Step "4. Stock after the reservation"
Invoke-Api inventory GET /api/inventory | Format-Table sku, onHand, reserved, available -AutoSize

Write-Step "5. Restock glass and lids: the blocked JAR order starts by itself (MaterialsRestocked event)"
Invoke-Api inventory POST /api/inventory/GLASS-KG/restock '{"quantity":500}' | Out-Null
Invoke-Api inventory POST /api/inventory/LID/restock '{"quantity":1500}' | Out-Null
Start-Sleep -Seconds 3
(Invoke-Api production GET "/api/workorders/$($blocked.id)")[0] | Format-List product, status, statusReason

Write-Step "6. Machines stream units over gRPC; faults pause the line and open tickets; the technician repairs them"
$deadline = (Get-Date).AddSeconds($WaitSeconds)
$repairs = 0
do {
    Start-Sleep -Seconds 10
    $current = (Invoke-Api production GET "/api/workorders/$($order.id)")[0]
    Write-Host ("  {0:HH:mm:ss}  {1,-9} {2,3}/{3}  {4}" -f (Get-Date), $current.status, $current.produced, $current.quantity, $current.statusReason)

    foreach ($ticket in Invoke-Api maintenance GET "/api/maintenance/tickets?status=Open") {
        Write-Host "  ticket opened for $($ticket.machineId): $($ticket.reason) -> technician closes it" -ForegroundColor Yellow
        Invoke-Api maintenance POST "/api/maintenance/tickets/$($ticket.id)/close" '{"technician":"Omar","notes":"Replaced cooling fan"}' | Out-Null
        $repairs++
    }
} while ($current.status -ne "Completed" -and (Get-Date) -lt $deadline)

Write-Step "7. Result"
$current | Format-List status, produced, quantity, completedAt
Write-Host "Tickets closed during the demo: $repairs"
Invoke-Api maintenance GET /api/maintenance/machines | Format-Table id, lineId, status, faultCount -AutoSize

Write-Step "8. Stock after completion (BOTTLE material consumed, JAR material still reserved)"
Start-Sleep -Seconds 2
Invoke-Api inventory GET /api/inventory | Format-Table sku, onHand, reserved, available, lowStock -AutoSize
