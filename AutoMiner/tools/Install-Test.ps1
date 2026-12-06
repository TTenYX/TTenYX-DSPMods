#requires -Version 5.1
[CmdletBinding()]
param(
    [switch] $WaitForExit,
    [string] $ExpectedSha256
)

$ErrorActionPreference = 'Stop'

function Test-DspGameRunning {
    # Enumerate by name only; do not open or wait on individual process handles.
    $instances = [Diagnostics.Process]::GetProcessesByName('DSPGAME')
    try { return ($instances.Length -gt 0) }
    finally { foreach ($instance in $instances) { $instance.Dispose() } }
}

function Get-PathAttributes([string] $Path) {
    try { return [IO.File]::GetAttributes($Path) }
    catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] { return $null }
}

function Test-PlainDirectory([string] $Path) {
    $attributes = Get-PathAttributes $Path
    if ($null -eq $attributes) { return $false }
    if (($attributes -band [IO.FileAttributes]::ReparsePoint) -or -not ($attributes -band [IO.FileAttributes]::Directory)) {
        throw "Unexpected target directory (not a plain directory): $Path"
    }
    return $true
}

function Test-TargetFolder {
    # Check from the volume root down, before traversing any plug-in directories.
    $ancestors = [Collections.Generic.Stack[string]]::new()
    for ($path = $pluginRoot; $path; $path = [IO.Path]::GetDirectoryName($path)) { $ancestors.Push($path) }
    foreach ($path in $ancestors) {
        if (-not (Test-PlainDirectory $path)) { throw "The existing TEST profile was not found: $path" }
    }
    return (Test-PlainDirectory $folder)
}

function Get-TestTargetState([switch] $RequireFolder) {
    $folderExists = Test-TargetFolder
    if ($RequireFolder -and -not $folderExists) { throw "The existing AutoMiner directory in TEST was not found: $folder" }
    $attributes = Get-PathAttributes $destination
    if ($null -ne $attributes -and ($attributes -band ([IO.FileAttributes]::Directory -bor [IO.FileAttributes]::ReparsePoint))) {
        throw "Unexpected test DLL destination: $destination"
    }
    $dllExists = $null -ne $attributes

    # Include hidden files and refuse linked directories that could conceal a second DLL.
    $directories = [Collections.Generic.Stack[string]]::new()
    $directories.Push($pluginRoot)
    $found = 0
    while ($directories.Count -gt 0) {
        foreach ($path in [IO.Directory]::EnumerateFileSystemEntries($directories.Pop())) {
            $attributes = [IO.File]::GetAttributes($path)
            if ($attributes -band [IO.FileAttributes]::Directory) {
                if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Cannot check for duplicate AutoMiner DLLs in a linked directory: $path" }
                $directories.Push($path)
            }
            elseif ([string]::Equals([IO.Path]::GetFileName($path), 'AutoMiner.dll', [StringComparison]::OrdinalIgnoreCase)) {
                $found++
                if (-not $dllExists -or $found -gt 1 -or -not [string]::Equals($path, $destination, [StringComparison]::OrdinalIgnoreCase)) {
                    throw "Duplicate or unexpected AutoMiner DLL: $path"
                }
            }
        }
    }
    if ($dllExists -and $found -ne 1) { throw "The test DLL changed while checking the target: $destination" }
    return @{ FolderExists = $folderExists; DllExists = $dllExists }
}

try {
    $pinHash = $PSBoundParameters.ContainsKey('ExpectedSha256')
    if ($pinHash -and $ExpectedSha256 -cnotmatch '\A[0-9a-fA-F]{64}\z') { throw '-ExpectedSha256 must contain exactly 64 hexadecimal characters.' }
    if ($env:APPDATA -notmatch '\A(?:[A-Za-z]:[\\/]|\\\\)') { throw 'APPDATA must be an absolute Windows path.' }
    $pluginRoot = [IO.Path]::GetFullPath([IO.Path]::Combine($env:APPDATA, 'r2modmanPlus-local\DysonSphereProgram\profiles\TEST\BepInEx\plugins'))
    $folder = [IO.Path]::Combine($pluginRoot, 'TTenYX-AutoMiner')
    $destination = [IO.Path]::Combine($folder, 'AutoMiner.dll')
    $source = [IO.Path]::Combine([IO.Path]::GetDirectoryName($PSScriptRoot), 'bin\Release\netstandard2.1\AutoMiner.dll')
    $null = Get-TestTargetState -RequireFolder:$WaitForExit
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Build AutoMiner in Release before deploying.' }
    if (-not $WaitForExit -and (Test-DspGameRunning)) { throw 'DSPGAME is running. Nothing was copied.' }

    # Deploy only this in-memory snapshot; a rebuild during the wait cannot change it.
    $bytes = [IO.File]::ReadAllBytes($source)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha256.ComputeHash($bytes)).Replace('-', '') }
    finally { $sha256.Dispose() }
    if ($pinHash -and $hash -ine $ExpectedSha256) { throw "Source DLL SHA-256 mismatch. Expected $ExpectedSha256; read $hash." }

    if ($WaitForExit) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $limitMs = [TimeSpan]::FromHours(2).TotalMilliseconds
        $announced = $false
        while (Test-DspGameRunning) {
            if (-not $announced) {
                Write-Host "Waiting for all DSPGAME.exe instances to exit (up to 2 hours). Frozen SHA256: $hash"
                $announced = $true
            }
            $remainingMs = $limitMs - $clock.ElapsedMilliseconds
            if ($remainingMs -le 0) { throw 'Timed out waiting for DSPGAME.exe to exit. Nothing was copied.' }
            Start-Sleep -Milliseconds ([int][Math]::Min(500, $remainingMs))
        }
        if ($clock.ElapsedMilliseconds -ge $limitMs) { throw 'Timed out waiting for DSPGAME.exe to exit. Nothing was copied.' }
    }

    $target = Get-TestTargetState -RequireFolder:$WaitForExit
    if (Test-DspGameRunning) { throw 'DSPGAME started before installation. No DLL was replaced.' }
    if (-not $target.FolderExists) { $null = [IO.Directory]::CreateDirectory($folder) }
    if (-not (Test-TargetFolder)) { throw "The AutoMiner target directory disappeared: $folder" }

    $staged = $null
    try {
        # Place a non-DLL staging file on the target volume for atomic promotion.
        $stagePath = [IO.Path]::Combine($folder, ('.AutoMiner-' + [guid]::NewGuid().ToString('N') + '.tmp'))
        $stream = [IO.File]::Open($stagePath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        $staged = $stagePath
        try { $stream.Write($bytes, 0, $bytes.Length) }
        finally { $stream.Dispose() }
        if ((Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash -ine $hash) { throw 'Staged DLL SHA-256 mismatch.' }

        $current = Get-TestTargetState -RequireFolder
        if ($current.DllExists -ne $target.DllExists) { throw "The test DLL appeared or disappeared during installation: $destination" }
        $backup = [NullString]::Value
        if ($current.DllExists -and (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ine $hash) {
            $backup = $destination + '.bak-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [guid]::NewGuid().ToString('N')
            if ($null -ne (Get-PathAttributes $backup)) { throw "Backup path already exists: $backup" }
        }
        if (Test-DspGameRunning) { throw 'DSPGAME started before replacement. No DLL was replaced.' }
        if ($current.DllExists) { [IO.File]::Replace($staged, $destination, $backup) }
        else { [IO.File]::Move($staged, $destination) }
        $staged = $null

        $deployedHash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
        if ($deployedHash -ine $hash) { throw "Deployed DLL SHA-256 mismatch. Expected $hash; read $deployedHash." }
        if ($backup -is [string]) { Write-Verbose "Backup: $backup" }
        Write-Output ('TEST DLL: ' + $destination)
        Write-Output ('SHA256: ' + $deployedHash)
    }
    finally {
        if ($staged) {
            try {
                if (-not (Test-TargetFolder)) { throw 'The AutoMiner target directory no longer exists.' }
                [IO.File]::Delete($staged)
            }
            catch { Write-Warning "Could not remove staging file ${staged}: $($_.Exception.Message)" }
        }
    }
    $global:LASTEXITCODE = 0
}
catch {
    # Provide a numeric status to call-operator wrappers and a terminating error to runspace callers.
    $global:LASTEXITCODE = 1
    throw
}
