[CmdletBinding()]
param(
    [ValidateSet('Contracts','FakeBackend','ContractsRuntime','HDRPEdit','HDRPRuntime','StackLit','Classic','SR','SRFallback')]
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
    StackLit = @('PlayMode', 'Unity.RenderPipelines.HighDefinition.Runtime.Tests', '')
}
if ($Execute) {
    if (!(Test-Path -LiteralPath $UnityExe -PathType Leaf)) { throw "Missing editor: $UnityExe" }
    New-Item -ItemType Directory -Path $run | Out-Null
}
function Assert-DeviceHealthy([string]$log, [int]$editorId) {
    $pattern = 'D3D12Fence::Wait.*Device removal|Device removed reason \(|DXGI_ERROR_DEVICE_(HUNG|REMOVED|RESET)|failed \(887a000[567]\)|Device Remove Reason:\s*0x887a000[567]\b'
    $loss = Select-String -LiteralPath $log -Pattern $pattern | Select-Object -First 1
    if ($loss) { throw "GPU device failure (Unity PID $editorId) at ${log}:$($loss.LineNumber): $($loss.Line)" }
}
foreach ($name in ($Suite | Select-Object -Unique)) {
    $mode, $assembly, $category = $plans[$name]
    $prefix = Join-Path $run "$name-$mode"
    $arguments = @('-batchmode','-force-d3d12','-projectPath', $project, '-runTests','-testPlatform', $mode, '-assemblyNames', $assembly)
    if ($category) { $arguments += @('-testCategory', $category) }
    $fixture = 'UnityEngine.Rendering.HighDefinition.Tests.RRGuideTests'
    $stackLitCases = @("$fixture.G8StackLitPositive", "$fixture.G8StackLitMissingProducer")
    $shadowFixture = 'UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests'
    $externalCases = $stackLitCases + @('Directional', 'Point', 'Spot' | ForEach-Object { "$shadowFixture.${_}ShadowPeriodProbe" })
    $externalCases += "$fixture.G8JitterCameraAndObject"
    if ($name -eq 'StackLit') {
        $arguments += @('-testFilter', ($stackLitCases -join ';'))
    } elseif ($name -in @('HDRPRuntime','HDRPEdit')) {
        $excluded = ($externalCases | ForEach-Object { [regex]::Escape($_) }) -join '|'
        $arguments += @('-testFilter', "^(?!(?:$excluded)`$).+`$")
    }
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
    if (!(Test-Path -LiteralPath "$prefix.xml" -PathType Leaf)) {
        throw "Unity did not write test XML for $name (exit $($process.ExitCode)); see $prefix.log"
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
    $external = @()
    if ($name -in @('HDRPRuntime','HDRPEdit')) {
        $external = @($cases | Where-Object {
            $_.result -eq 'Skipped' -and $_.label -eq 'Explicit' -and $_.runstate -eq 'Explicit' -and $_.fullname -in $externalCases
        })
    }
    if ($cases.Count -ne $counts.total -or $passed.Count -ne $counts.passed -or
        $process.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$prefix.log" -PathType Leaf) -or
        $result.result -ne 'Passed' -or $counts.passed -lt 1 -or $counts.passed -ne ($counts.total - $external.Count) -or
        $counts.failed -ne 0 -or $counts.skipped -ne $external.Count -or
        ($name -eq 'StackLit' -and (Compare-Object $stackLitCases @($passed | ForEach-Object { $_.fullname })))) {
        throw "Validation incomplete: $prefix"
    }
}
