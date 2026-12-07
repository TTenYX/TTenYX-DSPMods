#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

# No deployment, game commands, or edits to a TEST profile. The native runner
# executes only the managed fixture entry points under .NET, never DSPGAME.exe.
extra=()
if [[ -n ${DSP_MANAGED:-} ]]; then extra+=("-p:DspManaged=$DSP_MANAGED"); fi
flags=(-c Release -t:Rebuild -p:NuGetAudit=false)

dotnet build SorterReverser.csproj "${flags[@]}"
dotnet build tests/Checks/Checks.csproj "${flags[@]}"
dotnet tests/Checks/bin/Release/net8.0/Checks.dll
dotnet build tests/NativeChecks/NativeChecks.csproj "${flags[@]}" "${extra[@]}"
dotnet tests/NativeChecks/bin/Release/net8.0/SorterReverser.NativeChecks.dll
dotnet build tests/SelfTest/SorterReverser.SelfTest.csproj "${flags[@]}"

# Build the deployable plugin as a standalone project last. Building it only as a
# ProjectReference of the test runners can leave a different metadata image in
# bin/, so the deployment hash must come from this final standalone rebuild.
dotnet build SorterReverser.csproj "${flags[@]}"

sha256sum bin/Release/netstandard2.1/SorterReverser.dll tests/SelfTest/bin/Release/netstandard2.1/SorterReverser.SelfTest.dll
printf '%s\n' 'ALL OFFLINE CHECKS PASSED (live TEST not run by this script)'
