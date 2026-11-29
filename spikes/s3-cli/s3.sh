#!/usr/bin/env bash
# Runs the spike harness. Usage: s3.sh <harness options> [-- <extra claude flags>]
# S3_WORK chooses where fixture copies and run folders go (default: $TMPDIR/saffron-s3).
# Build first: dotnet build bridge/Bridge.csproj -o out/bridge && dotnet build harness/Harness.csproj -o out/harness.
here="$(dirname "$(readlink -f "$0")")"
exec "${DOTNET:-$HOME/.dotnet/dotnet}" "$here/out/harness/s3-harness.dll" "$@"
