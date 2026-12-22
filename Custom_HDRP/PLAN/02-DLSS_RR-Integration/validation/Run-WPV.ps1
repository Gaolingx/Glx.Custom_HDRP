[CmdletBinding()]
param(
    [ValidateSet('Contracts','FakeBackend','ContractsRuntime','HDRPEdit','HDRPRuntime','Classic','SR','SRFallback')]
    [string[]]$Suite = @('Contracts','FakeBackend'),
    [string]$UnityExe = 'D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe',
    [string]$EvidenceRoot = 'E:\DLSSRR-Evidence\V0',
    [switch]$Execute
)
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path "$PSScriptRoot\..\..\..").Path
$repo = (Split-Path $project -Parent) + '\'
$root = [IO.Path]::GetFullPath($EvidenceRoot)
if (($root + '\').StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) { throw 'Use an external evidence root.' }
$run = Join-Path $root ('Run-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$edit = 'Glx.DLSSRR.EditModeTests'
$plans = @{
    Contracts = @('EditMode', $edit, 'WPVContracts')
    FakeBackend = @('PlayMode', 'Glx.DLSSRR.PlayModeTests', 'WPVFakeBackend')
    ContractsRuntime = @('EditMode', $edit, '')
    Classic = @('PlayMode', 'Glx.DLSSRR.PlayModeTests', 'B1Classic')
    SR = @('PlayMode', 'Glx.DLSSRR.PlayModeTests', 'B1SR')
    SRFallback = @('PlayMode', 'Glx.DLSSRR.PlayModeTests', 'W2SRFallback')
    HDRPEdit = @('EditMode', 'Unity.RenderPipelines.HighDefinition.Runtime.Tests', '')
    HDRPRuntime = @('PlayMode', 'Unity.RenderPipelines.HighDefinition.Runtime.Tests', '')
}
if ($Execute) {
    if (!(Test-Path -LiteralPath $UnityExe -PathType Leaf)) { throw "Missing editor: $UnityExe" }
    New-Item -ItemType Directory -Path $run | Out-Null
}
function Assert-DeviceHealthy([string]$log, [int]$editorId) {
    $pattern = 'D3D12Fence::Wait.*Device removal|Device removed reason \(|DXGI_ERROR_DEVICE_(HUNG|REMOVED|RESET)|failed \(887a000[567]\)'
    $loss = Select-String -LiteralPath $log -Pattern $pattern | Select-Object -First 1
    if ($loss) { throw "GPU device failure (Unity PID $editorId) at ${log}:$($loss.LineNumber): $($loss.Line)" }
}
foreach ($name in ($Suite | Select-Object -Unique)) {
    $mode, $assembly, $category = $plans[$name]
    $prefix = Join-Path $run "$name-$mode"
    $arguments = @('-batchmode','-force-d3d12','-projectPath', $project, '-runTests','-testPlatform', $mode, '-assemblyNames', $assembly)
    if ($category) { $arguments += @('-testCategory', $category) }
    $arguments += @('-testResults', "$prefix.xml", '-logFile', "$prefix.log")
    $line = ($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $command = '"' + $UnityExe + '" ' + $line
    Write-Output $command
    if (!$Execute) { continue }
    $command | Set-Content -LiteralPath "$prefix.command.txt" -Encoding UTF8
    $previousDumpRoot = $env:GLX_RR_TEST_DUMP_DIR
    try {
        $env:GLX_RR_TEST_DUMP_DIR = $run
        $process = Start-Process -FilePath $UnityExe -ArgumentList $line -PassThru
        while (!$process.WaitForExit(3000)) {
            if (Test-Path -LiteralPath "$prefix.log" -PathType Leaf) {
                Assert-DeviceHealthy "$prefix.log" $process.Id
            }
        }
        Assert-DeviceHealthy "$prefix.log" $process.Id
    } finally {
        $env:GLX_RR_TEST_DUMP_DIR = $previousDumpRoot
    }
    [xml]$xml = Get-Content -LiteralPath "$prefix.xml" -Raw -Encoding UTF8
    $result = $xml.'test-run'
    $counts = [ordered]@{ suite = $name; exitCode = $process.ExitCode }
    foreach ($key in 'total','passed','failed','skipped') {
        if ($result.GetAttribute($key) -notmatch '^\d+$') { throw "Invalid $key in $prefix.xml" }
        $counts[$key] = [int]$result.GetAttribute($key)
    }
    $counts | ConvertTo-Json | Tee-Object -FilePath "$prefix.counts.json"
    # A green aggregate without executed leaves is not evidence. This is a
    # per-suite check only; Test-WPVEvidence.py reviews cross-suite coverage.
    $cases = $xml.SelectNodes('/test-run//test-case')
    $passed = $xml.SelectNodes("/test-run//test-suite[@type='Assembly' and @name='$assembly.dll']//test-case[@result='Passed' and normalize-space(@fullname)]")
    if ($cases.Count -ne $counts.total -or $passed.Count -ne $cases.Count -or
        $process.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$prefix.log" -PathType Leaf) -or
        $result.result -ne 'Passed' -or $counts.total -lt 1 -or $counts.passed -ne $counts.total -or
        $counts.failed -ne 0 -or $counts.skipped -ne 0) { throw "Validation incomplete: $prefix" }
}
