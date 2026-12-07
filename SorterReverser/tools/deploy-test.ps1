param(
    [ValidatePattern('^[0-9a-f]{32}$')][string]$VerifiedRequest,
    [ValidatePattern('^[0-9a-f]{64}$')][string]$AcceptUnverifiedSha256,
    [switch]$AcceptUnverifiedBuild,
    [ValidatePattern('^[0-9a-f]{64}$')][string[]]$RetireSelfTestSha256 = @(),
    [ValidateRange(0, 7200)][int]$WaitSeconds = 7200
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

function Assert-PlainDirectory([string]$Path) {
    $item = Get-Item -LiteralPath $Path
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a non-reparse directory: $Path"
    }
}
function Assert-NoGame {
    if (Get-Process -Name DSPGAME -ErrorAction SilentlyContinue) { throw 'DSPGAME started during deployment; stop here.' }
}
function Get-Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
function Assert-Marker([string]$Path, [string]$Marker) {
    if (-not [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($Path)).Contains($Marker)) {
        throw "Missing required assembly marker $Marker in $Path"
    }
}

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$test = [IO.Path]::GetFullPath((Join-Path $env:APPDATA 'r2modmanPlus-local\DysonSphereProgram\profiles\TEST'))
$bep = Join-Path $test 'BepInEx'
$plugins = Join-Path $bep 'plugins'
$mainDir = Join-Path $plugins 'TTenYX-SorterReverser'
$selfDir = Join-Path $plugins 'SorterReverser.SelfTest'
$legacySelfTest = Join-Path $selfDir 'SorterReverser.SelfTest.dll'
$verifier = Join-Path $PSScriptRoot 'run-isolated-test.py'
$rows = @(
    @{ Source = (Join-Path $root 'bin\Release\netstandard2.1\SorterReverser.dll'); Dir = $mainDir; Name = 'SorterReverser.dll'; Hash = $null; Marker = 'LiveReversal' }
)
$lock = $null
try {
    $artifacts = Join-Path $root 'artifacts'
    [void][IO.Directory]::CreateDirectory($artifacts)
    Assert-PlainDirectory $artifacts
    $lock = [IO.File]::Open((Join-Path $artifacts 'test-profile.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    $deadline = [DateTime]::UtcNow.AddSeconds($WaitSeconds)
    $announced = $false
    while (Get-Process -Name DSPGAME -ErrorAction SilentlyContinue) {
        if ([DateTime]::UtcNow -ge $deadline) { throw 'DSPGAME is still running; no deployment took place.' }
        if (-not $announced) { Write-Output 'Waiting for DSPGAME to exit; no replacement or restart will be forced.'; $announced = $true }
        Start-Sleep -Seconds 10
    }
    if ($VerifiedRequest -and $AcceptUnverifiedBuild) { throw 'Choose either a verified request or an explicitly accepted unverified build.' }
    if ($VerifiedRequest) {
        $verificationText = & python -B $verifier verify-player-build --request $VerifiedRequest
        if ($LASTEXITCODE -ne 0) { throw 'No passing private game regression for this build. TEST was not modified.' }
        $verification = ($verificationText -join "`n") | ConvertFrom-Json
        if ($verification.state -ne 'VERIFIED_FOR_PLAYER_TEST' -or $verification.request -cne $VerifiedRequest -or
            $verification.main_sha256 -cnotmatch '^[a-f0-9]{64}$') { throw 'Invalid isolated regression receipt.' }
        $rows[0].Hash = $verification.main_sha256
        $mode = 'VERIFIED'
    } elseif ($AcceptUnverifiedBuild) {
        if (-not $AcceptUnverifiedSha256) { throw 'Unverified deployment requires the exact -AcceptUnverifiedSha256 of the built plugin.' }
        $rows[0].Hash = $AcceptUnverifiedSha256.ToLowerInvariant()
        $mode = 'UNVERIFIED'
        Write-Warning 'UNVERIFIED: no passing isolated live regression exists for this build. Deploying to TEST only; do not treat this as acceptance.'
    } else {
        throw 'Give -VerifiedRequest, or explicitly pass -AcceptUnverifiedBuild with -AcceptUnverifiedSha256.'
    }
    foreach ($dir in @($test, $bep, $plugins)) { Assert-PlainDirectory $dir }
    if (-not (Test-Path -LiteralPath (Join-Path $bep 'core\BepInEx.Preloader.dll') -PathType Leaf)) { throw 'TEST preloader not found.' }
    $allowed = @($rows | ForEach-Object { Join-Path $_.Dir $_.Name }) + $legacySelfTest
    foreach ($dll in Get-ChildItem -LiteralPath $plugins -Recurse -File -Filter '*.dll') {
        if ($dll.FullName -notin $allowed -and [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dll.FullName)).Contains('com.ttenyx.sorterreverser')) {
            throw "Another copy or consumer of the SorterReverser plugin GUID was found: $($dll.FullName)"
        }
    }
    foreach ($row in $rows) {
        if ((Get-Sha $row.Source) -ne $row.Hash) { throw "Build changed since verification: $($row.Source)" }
        Assert-Marker $row.Source $row.Marker
        if (Test-Path -LiteralPath $row.Dir) { Assert-PlainDirectory $row.Dir }
    }
    if (Test-Path -LiteralPath $selfDir) { Assert-PlainDirectory $selfDir }
    if ((Test-Path -LiteralPath (Join-Path $selfDir 'RUN_TESTS')) -or
        (Test-Path -LiteralPath (Join-Path $selfDir 'RUN_FIXTURE_SAVE')) -or
        (Test-Path -LiteralPath (Join-Path $selfDir 'CAPTURE_SORTER'))) { throw 'A legacy self-test marker is still armed in TEST.' }
    $knownLegacy = @('209fccd689b03f9e66a9ede0773fb18a8685eb19d170b61002ef739e5f6fa347',
                     '0b2a290d9bac8c8cb226b9573e3edae88f0d8156ba96de206b5b012f8df64ffb') + $RetireSelfTestSha256
    $legacyHash = $null
    if (Test-Path -LiteralPath $legacySelfTest) {
        $item = Get-Item -LiteralPath $legacySelfTest
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid legacy self-test path.' }
        $legacyHash = Get-Sha $legacySelfTest
        if ($legacyHash -notin $knownLegacy) { throw 'Unknown self-test DLL in player TEST; will not silently retire it.' }
    }
    Assert-NoGame
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $retired = $null
    $installed = @()
    try {
        foreach ($row in $rows) {
            [void][IO.Directory]::CreateDirectory($row.Dir)
            Assert-PlainDirectory $row.Dir
            $row.Target = Join-Path $row.Dir $row.Name
            $row.Temp = Join-Path $row.Dir ('.sorter-reverser-' + [Guid]::NewGuid().ToString('N') + '.tmp')
            [IO.File]::Copy($row.Source, $row.Temp, $false)
            if ((Get-Sha $row.Temp) -ne $row.Hash) { throw "Staged file hash mismatch: $($row.Target)" }
            $row.Backup = $null
            if (Test-Path -LiteralPath $row.Target) {
                $existing = Get-Item -LiteralPath $row.Target
                if ($existing.PSIsContainer -or ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Invalid DLL target: $($row.Target)" }
                $row.Backup = $row.Target + '.bak-' + $stamp
                [IO.File]::Copy($row.Target, $row.Backup, $false)
                if ((Get-Sha $row.Backup) -ne (Get-Sha $row.Target)) { throw "Backup hash mismatch: $($row.Backup)" }
            }
        }
        Assert-NoGame
        if ($null -ne $legacyHash) {
            if ((Get-Sha $legacySelfTest) -ne $legacyHash) { throw 'The previously verified legacy test DLL changed.' }
            $retirementPath = $legacySelfTest + '.bak-' + $stamp
            [IO.File]::Move($legacySelfTest, $retirementPath)
            $retired = $retirementPath
            if ((Get-Sha $retired) -ne $legacyHash -or (Test-Path -LiteralPath $legacySelfTest)) { throw 'Legacy self-test retirement was not verified.' }
            Write-Output "RETIRED legacy self-test backup=$retired sha256=$legacyHash"
        }
        Assert-NoGame
        foreach ($row in $rows) {
            if ($null -eq $row.Backup) { [IO.File]::Move($row.Temp, $row.Target) }
            else { [IO.File]::Replace($row.Temp, $row.Target, [NullString]::Value) }
            $installed += $row
        }
        foreach ($row in $rows) {
            $actual = Get-Sha $row.Target
            if ($actual -ne $row.Hash) { throw "Installed file hash mismatch: $($row.Target)" }
            Assert-Marker $row.Target $row.Marker
            $identity = [Reflection.AssemblyName]::GetAssemblyName($row.Target)
            Write-Output ("VERIFIED path={0} sha256={1} symbol={2} assembly={3} backup={4}" -f $row.Target,$actual,$row.Marker,$identity,$row.Backup)
        }
    } catch {
        foreach ($row in $installed) {
            try {
                if ($null -eq $row.Backup) { [IO.File]::Delete($row.Target) }
                else { [IO.File]::Copy($row.Backup, $row.Target, $true) }
            } catch { Write-Warning "Could not restore $($row.Target): $_" }
        }
        if ($null -ne $retired) {
            try { [IO.File]::Move($retired, $legacySelfTest) }
            catch { Write-Warning "Could not restore legacy self-test from $retired`: $_" }
        }
        throw
    } finally {
        foreach ($row in $rows) {
            if ($row.ContainsKey('Temp') -and (Test-Path -LiteralPath $row.Temp)) { [IO.File]::Delete($row.Temp) }
        }
    }
    foreach ($row in $rows) {
        $rx = '^' + [Regex]::Escape($row.Name) + '\.bak-\d{8}-\d{6}$'
        Get-ChildItem -LiteralPath $row.Dir -File | Where-Object { $_.Name -match $rx -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } |
            Sort-Object Name -Descending | Select-Object -Skip 5 | ForEach-Object { [IO.File]::Delete($_.FullName) }
    }
    if ($mode -eq 'VERIFIED') {
        Write-Output "DEPLOYMENT PASS profile=TEST request=$VerifiedRequest report_sha256=$($verification.report_sha256)"
    } else {
        Write-Output "DEPLOYMENT UNVERIFIED profile=TEST sha256=$($rows[0].Hash) live_regression=NOT RUN"
    }
} catch {
    Write-Error -ErrorAction Continue $_
    exit 1
} finally {
    if ($null -ne $lock) { $lock.Dispose() }
}
