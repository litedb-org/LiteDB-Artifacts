#!/bin/bash
# cmp.sh <name>: builds $S/src/<name>.cs against 5.0.21 and head into $S/out/<name>-v5|v6
S=/tmp/scratchpad
n=$1
for v in v5 v6; do
 L=$HOME/.nuget/packages/litedb/5.0.21/lib/netstandard2.0/LiteDB.dll; [ $v = v6 ] && L=$S/head/LiteDB.dll
 d=$S/proj/$n-$v; mkdir -p $d; cp $S/src/$n.cs $d/Program.cs
 cat > $d/v.csproj <<X
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><AllowUnsafeBlocks>true</AllowUnsafeBlocks><NoWarn>CS0618;CS8632;SYSLIB0011</NoWarn></PropertyGroup>
<ItemGroup><Reference Include="LiteDB"><HintPath>$L</HintPath></Reference></ItemGroup></Project>
X
 (cd $d && nice -n 10 dotnet build -v q -nologo -nodeReuse:false -o $S/out/$n-$v 2>&1 | grep -E 'error' | sort -u | cut -c1-300)
done
