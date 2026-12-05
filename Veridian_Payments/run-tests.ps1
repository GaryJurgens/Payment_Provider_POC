param(
    [switch]$SkipLive,
    [switch]$OpenReport
)

$ErrorActionPreference = "Continue"
New-Item -ItemType Directory -Force -Path "TestResults" | Out-Null

function Run-Suite($name, $project) {
    Write-Host "Running $name..." -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $output = & dotnet run --project $project -- -verbose 2>&1 | Out-String
    $exitCode = $LASTEXITCODE
    $sw.Stop()

    $summaryLine = ($output -split "`n" | Where-Object { $_ -match "=== TEST EXECUTION SUMMARY ===" -or $_ -match "Total:\s+\d+" } | Select-Object -Last 1)
    if (-not $summaryLine) { $summaryLine = "Exit code: $exitCode" }

    return [PSCustomObject]@{
        Name     = $name
        Project  = $project
        Passed   = ($exitCode -eq 0)
        Duration = "{0:N2}s" -f $sw.Elapsed.TotalSeconds
        Summary  = $summaryLine.Trim()
        Output   = $output
    }
}

$results = @()
$results += Run-Suite "Unit Tests (Payments.Tests)" "Payments.Tests/Payments.Tests.csproj"

if (-not $SkipLive) {
    $results += Run-Suite "Live PostgreSQL Integration Tests (Payments.LiveTests)" "Payments.LiveTests/Payments.LiveTests.csproj"
}

$timestamp = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
$allPassed = ($results | Where-Object { -not $_.Passed }).Count -eq 0
$overallBadge = if ($allPassed) { '<span class="badge pass">ALL PASSED</span>' } else { '<span class="badge fail">FAILED</span>' }

$rows = ($results | ForEach-Object {
    $statusBadge = if ($_.Passed) { '<span class="badge pass">PASS</span>' } else { '<span class="badge fail">FAIL</span>' }
    $encodedOutput = [System.Net.WebUtility]::HtmlEncode($_.Output)
    @"
    <tr>
      <td><strong>$($_.Name)</strong><br><small>$($_.Project)</small></td>
      <td>$statusBadge</td>
      <td>$($_.Duration)</td>
      <td><code>$($_.Summary)</code></td>
    </tr>
    <tr>
      <td colspan="4">
        <details>
          <summary>View full output</summary>
          <pre>$encodedOutput</pre>
        </details>
      </td>
    </tr>
"@
}) -join "`n"

$html = @"
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <title>Veridian Payments - Test Report</title>
  <style>
    body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; margin: 2rem; background: #f8fafc; color: #0f172a; }
    h1 { margin-bottom: 0.25rem; }
    .meta { color: #64748b; margin-bottom: 1.5rem; }
    table { width: 100%; border-collapse: collapse; background: #fff; box-shadow: 0 1px 3px rgba(0,0,0,0.1); border-radius: 8px; overflow: hidden; }
    th, td { padding: 0.85rem 1rem; text-align: left; border-bottom: 1px solid #e2e8f0; vertical-align: top; }
    th { background: #f1f5f9; font-weight: 600; }
    .badge { display: inline-block; padding: 0.25rem 0.6rem; border-radius: 9999px; font-size: 0.75rem; font-weight: 700; }
    .pass { background: #dcfce7; color: #166534; }
    .fail { background: #fee2e2; color: #991b1b; }
    pre { background: #0f172a; color: #e2e8f0; padding: 1rem; border-radius: 6px; overflow-x: auto; font-size: 0.8rem; max-height: 400px; }
    summary { cursor: pointer; color: #2563eb; font-weight: 500; }
  </style>
</head>
<body>
  <h1>Veridian Payments — Test Execution Report $overallBadge</h1>
  <div class="meta">Generated at $timestamp</div>
  <table>
    <thead>
      <tr>
        <th>Test Suite</th>
        <th>Status</th>
        <th>Duration</th>
        <th>Summary</th>
      </tr>
    </thead>
    <tbody>
      $rows
    </tbody>
  </table>
</body>
</html>
"@

$reportPath = Join-Path (Get-Location) "TestResults/test-report.html"
Set-Content -Path $reportPath -Value $html -Encoding UTF8
Write-Host "`nHTML report written to: $reportPath" -ForegroundColor Green

if ($OpenReport) {
    Start-Process $reportPath
}

if (-not $allPassed) { exit 1 }
