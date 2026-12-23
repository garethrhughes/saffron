#!/usr/bin/env bash
# V6 (c), (d): publishes the client as native AOT (any warning fails it) and runs it against the two fake servers.
# Then the memory cases, each in a process of its own.
set -eu
here="$(dirname "$(readlink -f "$0")")"; DOTNET="$(command -v dotnet || echo "$HOME/.dotnet/dotnet")"
"$DOTNET" restore "$here/client/Client.csproj" --locked-mode
"$DOTNET" publish "$here/client/Client.csproj" --no-restore -c Release -r linux-x64 -o "$here/out"
"$here/out/v6-client" "$here/servers"
echo "== Memory"
for c in none open capped flood; do "$here/out/v6-client" "$here/servers" "$c"; done
