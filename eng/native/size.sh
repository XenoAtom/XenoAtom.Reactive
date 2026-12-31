#!/usr/bin/env bash
# What a bindable property of a new type adds to a NativeAOT app. Two programs, with 11 and with 21 properties, and the difference of their map files:
# the files themselves grow in steps of a page. It fails when a property needs more than the limit.
set -euo pipefail
cd "$(dirname "$0")/../.."
root=$(cygpath -m "$PWD" 2>/dev/null || pwd)
tfm=${1:-net11.0}
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
failed=0

write() { # folder, count, declaration of a type, value, attribute
  mkdir -p "$1"
  {
    echo "using XenoAtom.Reactive;"
    echo "var model = new Model(); var state = args.Length; var run = new Reader(model); run.Update();"
    for ((i = 0; i < $2; i++)); do echo "model.P$i = ${4//#/$i}; if (state > 5) { model.Bind.P$i.BindTo(new State<T$i>(default)); }"; done
    echo "run.Update(); Console.WriteLine(run.Count);"
    for ((i = 0; i < $2; i++)); do echo "${3//#/$i}"; done
    echo "public partial class Model : IRunNotifier {"
    for ((i = 0; i < $2; i++)); do echo "$5 public partial T$i P$i { get; set; }"; done
    echo "public Run? Known; bool IRunNotifier.Notifies(Run run, int kind) => run == Known; void IRunNotifier.NotifyRuns(Binding property, int kind) => Known?.Invalidate(property); }"
    echo "public sealed class Reader(Model model) : Run { public int Count; protected override void Execute() {"
    for ((i = 0; i < $2; i++)); do echo "if (model.P$i.Equals(default(T$i))) { Count++; }"; done
    echo "} }"
  } > "$1/Program.cs"
  cat > "$1/Size.csproj" <<PROJECT
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$tfm</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>14.0</LangVersion>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
    <IlcGenerateMapFile>true</IlcGenerateMapFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="XenoAtom.Collections" Version="$collections" />
    <Reference Include="$root/src/XenoAtom.Reactive/bin/Release/$tfm/XenoAtom.Reactive.dll" />
    <Analyzer Include="$root/src/XenoAtom.Reactive.Generators/bin/Release/netstandard2.0/XenoAtom.Reactive.Generators.dll" />
  </ItemGroup>
</Project>
PROJECT
}

map() { # folder
  dotnet publish "$1/Size.csproj" -c Release --nologo -v:q -o "$1/out" >&2
  "$1/out/Size" > /dev/null
  grep -o ' Length="[0-9]*"' "$(find "$1/obj" -name '*.map.xml')" | tr -dc '0-9\n' | awk '{ sum += $1 } END { print sum }'
}

measure() { # name, limit, declaration, value, attribute
  local small large each
  write "$out/$1-11" 11 "$3" "$4" "$5"
  write "$out/$1-21" 21 "$3" "$4" "$5"
  small=$(map "$out/$1-11")
  large=$(map "$out/$1-21")
  each=$(((large - small) / 10))
  echo "$1: $each bytes for each property"
  if [ "$each" -gt "$2" ]; then
    echo "error: the limit is $2"
    failed=1
  fi
}

write_follow() { # folder, count, declaration of a type, value
  mkdir -p "$1"
  {
    echo "using XenoAtom.Reactive;"
    echo "var host = new Loop(); host.Begin(); var dispatcher = host.Dispatcher!;"
    echo "var count = 0;"
    for ((i = 0; i < $2; i++)); do
      echo "var s$i = new State<T$i>(default); using var f$i = dispatcher.Follow(() => s$i.Value, v => { if (v.Equals(default(T$i))) count++; });"
    done
    echo "host.Turn();"
    for ((i = 0; i < $2; i++)); do
      echo "s$i.Value = ${4//#/$i};"
    done
    echo "host.Turn(); host.End(); Console.WriteLine(count);"
    for ((i = 0; i < $2; i++)); do echo "${3//#/$i}"; done
    echo "public sealed class Loop : DispatcherHost { public void Begin() => Start(); public void End() => Stop(); public void Turn() => RunPosted(); protected override void Wake() { } }"
  } > "$1/Program.cs"
  cat > "$1/Size.csproj" <<PROJECT
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$tfm</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <LangVersion>14.0</LangVersion>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>true</InvariantGlobalization>
    <IlcGenerateMapFile>true</IlcGenerateMapFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="XenoAtom.Collections" Version="$collections" />
    <Reference Include="$root/src/XenoAtom.Reactive/bin/Release/$tfm/XenoAtom.Reactive.dll" />
  </ItemGroup>
</Project>
PROJECT
}

measure_follow() { # name, limit, declaration, value
  local small large each
  write_follow "$out/$1-11" 11 "$3" "$4"
  write_follow "$out/$1-21" 21 "$3" "$4"
  small=$(map "$out/$1-11")
  large=$(map "$out/$1-21")
  each=$(((large - small) / 10))
  echo "$1: $each bytes for each follower"
  if [ "$each" -gt "$2" ]; then
    echo "error: the limit is $2"
    failed=1
  fi
}

collections=$(sed -n 's/.*"XenoAtom.Collections" Version="\([^"]*\)".*/\1/p' src/Directory.Packages.props)
dotnet build src/XenoAtom.Reactive/XenoAtom.Reactive.csproj -c Release --nologo -v:q
enum='public enum T# { A, B }'
struct='public readonly record struct T#(double X, double Y);'
measure enum 2800 "$enum" '(T#)args.Length' '[Bindable]'
measure enum-kind 2600 "$enum" '(T#)args.Length' '[Bindable(Kind = 1)]'
measure struct 3500 "$struct" 'new T#(args.Length, 1)' '[Bindable]'
measure struct-kind 3000 "$struct" 'new T#(args.Length, 1)' '[Bindable(Kind = 1)]'
measure_follow follow-enum 4200 "$enum" '(T#)args.Length'
measure_follow follow-struct 5500 "$struct" 'new T#(args.Length, 1)'
exit $failed
