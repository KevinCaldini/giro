#!/usr/bin/env bash
# Gera publish/Giro.exe e installer/Giro-Instalador-X.Y.Z.exe
# Requer: .NET SDK 10 e NSIS (makensis).
set -euo pipefail
cd "$(dirname "$0")"
VERSION=$(grep -oP '(?<=<Version>)[^<]+' src/Giro/Giro.csproj)
rm -rf publish
dotnet publish src/Giro/Giro.csproj -c Release -o publish
(cd installer && makensis -V2 -DVERSION="$VERSION" giro.nsi)
echo "Pronto: installer/Giro-Instalador-$VERSION.exe"
