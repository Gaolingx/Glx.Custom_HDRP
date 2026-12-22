# V1 source/index review only. Never launches the editor or loads a plugin.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$project = (Resolve-Path "$PSScriptRoot\..\..\..").Path
$repo = Split-Path $project -Parent
$plugin = Join-Path $project 'Assets\Plugins\Glx.DLSSRR'
$hdrp = Join-Path $project 'Packages\com.unity.render-pipelines.high-definition@14.0.12'
$issues = New-Object 'System.Collections.Generic.List[string]'
$contracts = 'Glx.DLSSRR.Contracts'
$runtime = 'Glx.DLSSRR.Runtime'
$hd = 'Unity.RenderPipelines.HighDefinition.Runtime'

# Resolve local GUID references too; do not assume an asmdef always uses names.
$names = @{}
$defs = @{}
foreach ($file in Get-ChildItem -LiteralPath $plugin,$hdrp -Filter *.asmdef -File -Recurse) {
    $def = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    if (!$def.name -or $defs.ContainsKey($def.name)) { throw "Invalid/duplicate assembly: $file" }
    $defs[$def.name] = $def
    $meta = Get-Content -LiteralPath ($file.FullName + '.meta') -Raw
    if ($meta -notmatch '(?m)^guid: ([0-9a-f]{32})\s*$') { throw "Missing GUID: $file" }
    $names.Add('GUID:' + $Matches[1], $def.name)
}
foreach ($name in $contracts,$runtime,$hd,"$hd.Tests") {
    $def = $defs[$name]
    if (!$def) { throw "Missing $name" }
    $refs = @(foreach ($ref in $def.references) {
        if ($names.ContainsKey($ref)) { $names[$ref] } else { $ref }
    })
    $expectedDefine = if ($name -eq "$hd.Tests") { 'UNITY_INCLUDE_TESTS' } else { '' }
    if ($def.includePlatforms -or $def.excludePlatforms -or ($def.defineConstraints -join ',') -ne $expectedDefine) { $issues.Add("Platform/define constraint: $name") }
    if ($name -eq $contracts) {
        if (!$def.noEngineReferences -or $refs.Count -or $def.precompiledReferences) { $issues.Add('Contracts must be engine-free and standalone') }
    } elseif ($contracts -notin $refs) { $issues.Add("Missing Contracts edge: $name") }
    if ($name -eq $runtime -and ($refs.Count -ne 1 -or $def.precompiledReferences)) { $issues.Add('Runtime must reference only Contracts') }
    Write-Output ("{0} -> {1}" -f $name, ($refs -join ', '))
}
foreach ($name in $defs.Keys) {
    if ($name -notlike 'Unity.RenderPipelines.HighDefinition*') { continue }
    foreach ($ref in @($defs[$name].references) + @($defs[$name].precompiledReferences)) {
        if (!$ref) { continue }
        if ($names.ContainsKey($ref)) { $ref = $names[$ref] }
        if ($ref -ne $contracts -and $ref -match 'Glx\.?DLSSRR|^sl\.|nvngx') { $issues.Add("Forbidden edge: $name -> $ref") }
    }
}
function Check-Source($path, $pattern) {
    $files = @(Get-ChildItem -LiteralPath $path -File -Recurse -Filter *.cs)
    if (!$files.Count) { throw "No source: $path" }
    foreach ($file in $files) {
        $text = [IO.File]::ReadAllText($file.FullName) -replace '(?s)/\*.*?\*/|//[^\r\n]*',''
        if ($text -match $pattern) { $issues.Add("Forbidden token '$($Matches[0])': $($file.FullName)") }
    }
}
Check-Source "$plugin\Runtime\Contracts" '\b(UnityEngine|UnityEditor|Unity\.RenderPipelines|HDCamera|HDRenderPipeline|RenderGraph|TextureHandle|DllImport|LibraryImport|Glx\.DLSSRR\.(Runtime|Native))\b'
Check-Source "$plugin\Runtime" '\b(HighDefinition|HDCamera|HDRenderPipeline|HDAdditionalCameraData)\b'
Check-Source "$hdrp\Runtime" 'Glx\s*\.\s*DLSSRR\s*\.\s*(Runtime|Native)\b|\bGlxDLSSRR\b|\bslEvaluateFeature\b|"(?:sl\.|nvngx_)'
$header = [IO.File]::ReadAllText("$plugin\Native\GlxDLSSRR.h") -replace '(?s)/\*.*?\*/|//[^\r\n]*',''
if (!$header -or $header -match '\b(std|sl)::|\bIUnity|#include\s*[<"](?:sl_|Unity|IUnity|vector|string\b)') { $issues.Add('Check native public ABI types/includes') }

# Include staged and non-ignored untracked paths; ignored local SDK installs are not submissions.
$paths = @(git -C $repo -c core.quotePath=false ls-files --cached --others --exclude-standard)
if ($LASTEXITCODE -ne 0 -or !$paths.Count) { throw 'Could not enumerate Git index' }
foreach ($path in $paths) {
    if ($path -match '(^|/)(sl\.[^/]+|nvngx[^/]*|Glx\.?DLSSRR[^/]*|Streamline[^/]*)\.(dll|lib|pdb|exe|zip|7z)(\.meta)?$|(^|/)(sl_[^/]+|nvsdk_ngx[^/]*)\.h(pp)?(\.meta)?$|(^|/)(streamline([-_. ]sdk)?|DLSS[-_. ]?SDK|NGX[-_. ]?SDK)(/|[-_. ]v?\d)' -or
        ($path -match '/(Glx\.DLSSRR|02-DLSS_RR-Integration)/' -and $path -match '/(SDK|NDA|PlayerBuild|bin|obj|ThirdParty)/|\.(dll|lib|exe|pdb|obj|dmp|rdc|pix3|raw|zip|7z)(\.meta)?$')) {
        $issues.Add("Restricted path: $path")
    }
}
if ($issues.Count) { throw ($issues -join "`n") }
'PASS V1 static only. NVIDIA module on/off compilation and C++ build require separate evidence.'
