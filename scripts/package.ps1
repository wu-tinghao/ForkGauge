#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$NodePath,
    [string]$NodeLicense,
    [string]$GatewayPath,
    [switch]$SourceOnly,
    [switch]$SideBySide,
    [switch]$VerifyOnly,
    [ValidatePattern('^[a-zA-Z0-9_-]{1,40}$')][string]$Batch
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output = Join-Path $root 'private'
if ($Batch) { $output = Join-Path $output $Batch }
$version = (Get-Content -LiteralPath (Join-Path $root 'package.json') -Raw | ConvertFrom-Json).version
if ($version -notmatch '^\d+\.\d+\.\d+-alpha\.\d+$') { throw 'Unexpected build version' }
$executable = if ($SideBySide) { 'ForkGaugePreview.exe' } else { 'ForkGauge.exe' }
$portable = "ForkGauge-$version-windows-x64.zip"
$nodeHash = 'B1ACE379282A421FDD144E7B4B6870BEC23DABA268F8919E3405B307D7C5500E'
$noticeHash = '1566D3E45EF9276DDBF693D9EB7E4FA60D25261C13F9FEEBB800158294D88CC8'
$gatewayHash = 'DF23042C7E6A0205CA5B6DC3CF5DC1792C01D77D6A904ED7A46FEC1CB2B4576A'
if (!$GatewayPath) { $GatewayPath = Join-Path $root 'private/magpie-0.1.7651/magpie.exe' }
if (!$NodePath) { $NodePath = (Get-Command node -CommandType Application | Select-Object -First 1).Source }
if (!$NodeLicense) { $NodeLicense = Join-Path $root 'private/node-v26.15.1-LICENSE.txt' }

$meterFolder = 'vendor/gpt-tokenizer'
$meterManifest = "$meterFolder/files.json"
$meterHash = '9AF235822555EB82DA422EABBC2AED1792010D6857A0A8D5198D092DD04BC7C7'
if ((Get-FileHash -LiteralPath (Join-Path $root $meterManifest)).Hash -ne $meterHash) { throw 'Unexpected tokenizer manifest' }
$meter = Get-Content -LiteralPath (Join-Path $root $meterManifest) -Raw | ConvertFrom-Json -AsHashtable
$engine = @(
    'usage.mjs','desktop/limited-fs.mjs','src/text-meter.mjs','src/advisor.mjs','src/connectors.mjs','src/demo.mjs',
    'src/doctor.mjs','src/draft.mjs','src/graph.mjs','src/input.mjs','src/inspector.mjs','src/ledger.mjs',
    'src/live.mjs','src/project.mjs','src/project-sources.mjs','src/replay.mjs','src/solver.mjs','src/validate.mjs','src/workbench.mjs',
    'examples/agent-office.json','examples/ccam.json','examples/ccusage.json','examples/codeburn.json',
    'examples/token-harness.json','examples/paired.json','examples/workflow.json',
    'docs/desktop.md','docs/project.md','docs/trial.md','docs/toolbox.md','docs/overhead.md','docs/privacy.md'
) + @($meterManifest) + @($meter.Keys | ForEach-Object { "$meterFolder/$_" })
$source = $engine + @(
    '.gitignore','.gitattributes','package.json','README.md','README.zh-CN.md','LICENSE','SECURITY.md','docs/images/session-audit.png','docs/images/project-usage.png','cli.mjs','demo.mjs',
    'usage.test.mjs','src/benchmark.mjs','src/oracle.mjs','src/plan-view.mjs','src/workloads.mjs',
    'desktop/build.cmd','desktop/app.manifest','desktop/Desk.cs','desktop/Decisions.cs','desktop/Overview.cs',
    'desktop/Preview.cs','desktop/Style.cs','desktop/Tracking.cs','desktop/Project.cs','desktop/ProjectStore.cs','desktop/ProjectCheck.cs','desktop/Tasks.cs','desktop/Agents.cs','desktop/START.txt',
    'desktop/Automatic.cs','desktop/LocalText.cs','desktop/Batch.cs','desktop/BodyMeter.cs','desktop/TextRoute.cs','desktop/ApprovedText.cs',
    'desktop/Direct.cs','desktop/Gateway.cs','desktop/DirectCheck.cs','desktop/TextCheck.cs','desktop/Embedded.cs','desktop/LocalModels.cs','desktop/Magpie-LICENSE.txt',
    'docs/evidence.md','docs/protocol.md','docs/packaging.md','examples/overlap.json',
    'skills/forkgauge/SKILL.md','scripts/package.ps1','scripts/check-direct.mjs','scripts/CheckDirect.cs','scripts/CheckEmbedded.cs',
    'scripts/CheckProject.cs','scripts/CheckWorkflow.cs','scripts/check-workflow.mjs','scripts/check-overhead.mjs',
    'test/advisor.test.mjs','test/cli.test.mjs','test/doctor.test.mjs','test/draft.test.mjs','test/live.test.mjs','test/text-meter.test.mjs',
    'test/project.test.mjs','test/replay.test.mjs','test/reports.test.mjs','test/skill.test.mjs','test/solver.test.mjs','test/workbench.test.mjs'
)

function Assert-DistributionFile([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -or !$item.Length -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected file type in distribution list ($($item.Name))"
    }
    $ancestor = $item.Directory
    while ($null -ne $ancestor -and $ancestor.FullName -ne $root) {
        if ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked parent directory' }
        $ancestor = $ancestor.Parent
    }
}

function Assert-PrivateDataAbsent([string]$Name, [string]$Content) {
    $rules = @(
        '(?i)(?<![a-f0-9])(?!00000000-0000-4000-8000-00000000000[12]\b)[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}\b',
        '(?i)(?:[a-z]:[\\/]+users[\\/]+|/(?:home|users)/)(?!(?:example|student|team|<你>)(?:[\\/\s]|$))[\w.-]+',
        '(?i)(?:gh[pousr]_[a-z0-9]{28,}|github_pat_[\w]{30,}|sk-[\w-]{24,}|-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----)',
        '(?i)authorization\s*[:=]\s*bearer\s+[a-z0-9._-]{12,}'
    )
    foreach ($rule in $rules) { if ($Content -match $rule) { throw "Sensitive marker in $Name" } }
    $markers = @($env:USERPROFILE, $root, $env:CODEX_THREAD_ID)
    if ($env:CODEX_THREAD_ID -match '^[0-9a-f]{8}-' -and !$env:CODEX_THREAD_ID.StartsWith('00000000-')) {
        $markers += $env:CODEX_THREAD_ID.Substring(0,8)
    }
    foreach ($marker in $markers) {
        if ($marker -and $marker.Length -ge 8 -and $Content.Contains($marker, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Local identifier in $Name"
        }
    }
}

function Add-DistributionFile($Manifest, [string]$Name, [string]$FilePath) {
    Assert-DistributionFile $FilePath
    $hash = (Get-FileHash -LiteralPath $FilePath -Algorithm SHA256).Hash
    $relative = $Name -replace '^app/', ''
    if ($relative.StartsWith("$meterFolder/")) {
        $expected = if ($relative -eq $meterManifest) { $meterHash } else { $meter[$relative.Substring($meterFolder.Length+1)] }
        if ($hash -ne $expected) { throw "Unexpected gpt-tokenizer 4.1.2 file $relative" }
    } elseif ($Name -eq 'app/runtime/node.exe') {
        if ($hash -ne $nodeHash) { throw 'Expected Node 26.15.1 win-x64' }
    } elseif ($Name -eq 'app/gateway/magpie.exe') {
        if ($hash -ne $gatewayHash) { throw 'Expected official Magpie 0.1.7651 Windows x64' }
    } elseif ($Name -eq 'app/runtime/LICENSE.txt') {
        if ($hash -ne $noticeHash) { throw 'Expected the original Node 26.15.1 LICENSE bytes' }
    } elseif ($Name -eq 'ForkGauge.exe') {
        $bytes = [IO.File]::ReadAllBytes($FilePath)
        $ascii = [Text.Encoding]::ASCII.GetString($bytes)
        # Framework csc stores the module's own MVID in the compiler-generated
        # lookup table type for a large switch. Verify the exact type against
        # this PE's metadata. Keep every other GUID subject to the scanner.
        $stream = [IO.MemoryStream]::new($bytes,$false)
        $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $id = $metadata.GetGuid($metadata.GetModuleDefinition().Mvid)
            $compilerType = "<PrivateImplementationDetails>{$id}"
            foreach ($handle in $metadata.TypeDefinitions) {
                $type = $metadata.GetTypeDefinition($handle)
                if ($metadata.GetString($type.Name) -eq $compilerType) {
                    $pattern = [regex]::new([regex]::Escape($compilerType),[Text.RegularExpressions.RegexOptions]::IgnoreCase)
                    if ($pattern.Matches($ascii).Count -ne 1) { throw 'Ambiguous compiler type' }
                    $ascii = $pattern.Replace($ascii,'<compiler-table>',1)
                    break
                }
            }
        } finally { $pe.Dispose(); $stream.Dispose() }
        Assert-PrivateDataAbsent $Name $ascii
        Assert-PrivateDataAbsent $Name ([Text.Encoding]::Unicode.GetString($bytes))
        Assert-PrivateDataAbsent $Name ([Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1))
        if ([Diagnostics.FileVersionInfo]::GetVersionInfo($FilePath).ProductVersion -ne $version) {
            throw 'Desktop and package versions differ'
        }
    } elseif ($Name -in @('docs/images/session-audit.png','docs/images/project-usage.png')) {
        $png = [IO.File]::ReadAllBytes($FilePath)
        if ($png.Length -lt 24 -or [Convert]::ToHexString($png,0,8) -ne '89504E470D0A1A0A') {
            throw "Expected a PNG screenshot ($Name)"
        }
    } else {
        Assert-PrivateDataAbsent $Name ([IO.File]::ReadAllText($FilePath, [Text.UTF8Encoding]::new($false,$true)))
    }
    $Manifest.Add("ForkGauge/$Name", @{ Path = $FilePath; Hash = $hash })
}

function Write-DistributionZip([string]$Path, $Manifest) {
    $archive = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $Manifest.Keys) {
            $entry = $archive.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $stream = $entry.Open()
            try {
                $inputStream = [IO.File]::OpenRead($Manifest[$name].Path)
                try { $inputStream.CopyTo($stream) }
                finally { $inputStream.Dispose() }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
}

function Test-DistributionZip([string]$Path, $Manifest) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        if ($archive.Entries.Count -ne $Manifest.Count) { throw 'Unexpected ZIP entry count' }
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName
            if (!$seen.Add($name) -or !$Manifest.Contains($name) -or $name -cnotin $Manifest.Keys) {
                throw 'Unexpected or duplicate ZIP entry'
            }
            $stream = $entry.Open()
            try { $actual = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
            if ($actual -ne $Manifest[$name].Hash) { throw "Different bytes in $name" }
        }
    } finally { $archive.Dispose() }
    $hash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
    $digest = $hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($Path)
    if (!$VerifyOnly) {
        $outputStream = [IO.File]::Open("$Path.sha256", [IO.FileMode]::CreateNew)
        try { $outputStream.Write([Text.Encoding]::ASCII.GetBytes($digest + [char]10)) }
        finally { $outputStream.Dispose() }
    } elseif ((Get-Content -LiteralPath "$Path.sha256" -Raw).Trim() -cne $digest) {
        throw 'Incorrect external checksum'
    }
    Write-Output ("{0} files / {1} bytes / {2}" -f $Manifest.Count, (Get-Item -LiteralPath $Path).Length, $digest)
}

$archives = [ordered]@{ "ForkGauge-$version-source.zip" = [ordered]@{} }
if (!$SourceOnly) { $archives.Add($portable, [ordered]@{}) }
if (!$VerifyOnly) {
    [void][IO.Directory]::CreateDirectory($output)
    foreach ($name in $archives.Keys) {
        foreach ($suffix in @('', '.sha256')) {
            if (Test-Path -LiteralPath (Join-Path $output ($name + $suffix))) { throw 'Output exists. Use a fresh -Batch name.' }
        }
    }
    if (!$SourceOnly) {
        if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
            throw 'Windows x64 is required for the portable build'
        }
        if ((Get-FileHash -LiteralPath $NodePath -Algorithm SHA256).Hash -ne $nodeHash -or
            (Get-AuthenticodeSignature -LiteralPath $NodePath).Status -ne 'Valid') {
            throw 'Unexpected Node binary or signature'
        }
        & (Join-Path $root 'desktop/build.cmd') check
        if ($LASTEXITCODE -ne 0) { throw 'Desktop check failed' }
        if ($SideBySide) { & (Join-Path $root 'desktop/build.cmd') side }
        else { & (Join-Path $root 'desktop/build.cmd') }
        if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
    }
}
foreach ($file in $source) {
    Add-DistributionFile $archives["ForkGauge-$version-source.zip"] $file (Join-Path $root $file)
}
if (!$SourceOnly) {
    $release = $archives[$portable]
    Add-DistributionFile $release 'ForkGauge.exe' (Join-Path $root $executable)
    Add-DistributionFile $release 'LICENSE' (Join-Path $root 'LICENSE')
    $start = 'desktop/START.txt'
    Add-DistributionFile $release '使用说明.txt' (Join-Path $root $start)
    foreach ($file in $engine) {
        Add-DistributionFile $release "app/$file" (Join-Path $root $file)
    }
    Add-DistributionFile $release 'app/runtime/node.exe' $NodePath
    Add-DistributionFile $release 'app/runtime/LICENSE.txt' $NodeLicense
    Add-DistributionFile $release 'app/gateway/magpie.exe' $GatewayPath
    Add-DistributionFile $release 'app/gateway/LICENSE.txt' (Join-Path $root 'desktop/Magpie-LICENSE.txt')
}
foreach ($name in $archives.Keys) {
    $path = Join-Path $output $name
    if (!$VerifyOnly) { Write-DistributionZip $path $archives[$name] }
    Test-DistributionZip $path $archives[$name]
}
