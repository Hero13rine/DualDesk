#!/bin/zsh
# Exercise both transport roles against the actual released V10 source.
set -euo pipefail
cd "${0:A:h}"
export PATH="$PWD/build/sdk:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1
mkdir -p build
tmp=$(mktemp -d "$PWD/build/compat.XXXXXXXX")
trap 'rm -rf "$tmp"' EXIT
git archive v2.0.0-preview.1 Devices/Core Devices/Directory.Build.props | tar -xf - -C "$tmp"
mkdir "$tmp/mixed"
sed -i '' 's/<AssemblyName>DeskLink</<AssemblyName>OldDeskLink</' "$tmp/Devices/Core/Core.csproj"
cat >"$tmp/mixed/Mixed.csproj" <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Devices/Core/Core.csproj" Aliases="old" />
    <ProjectReference Include="../../../Devices/Core/Core.csproj" />
  </ItemGroup>
</Project>
XML
cp Devices/Compatibility/Mixed.cs "$tmp/mixed/Program.cs"
dotnet run --project "$tmp/mixed" -c Release
