"""Install the local package into an isolated consumer and run the documented example."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

feed = Path(sys.argv[1]).resolve()
commit = subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip()
with tempfile.TemporaryDirectory(prefix="ucum-consumer-") as tmp:
    root = Path(tmp)
    env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"), DOTNET_CLI_TELEMETRY_OPTOUT="1")
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    mapping = ET.SubElement(config, "packageSourceMapping")
    for key, value, pattern in [("candidate", str(feed), "KeelMatrix.Ucum"),
                                ("nuget.org", "https://api.nuget.org/v3/index.json", "*")]:
        ET.SubElement(sources, "add", key=key, value=value)
        ET.SubElement(ET.SubElement(mapping, "packageSource", key=key), "package", pattern=pattern)
    ET.ElementTree(config).write(root / "NuGet.Config", encoding="utf-8")
    (root / "Consumer.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup><PackageReference Include="KeelMatrix.Ucum" Version="[0.1.0]" /></ItemGroup>
</Project>""")
    (root / "Program.cs").write_text("""using KeelMatrix.Ucum;
using System.Reflection;
using System.Security.Cryptography;
using var session = UcumSession.Create();
var compiled = session.Compile("Cel", "K");
if (!compiled.IsSuccess) throw new InvalidOperationException(compiled.Error!.Code.ToString());
var converted = compiled.Value.ConvertBatch(new[] { 37d, 0d });
if (!converted.Value.SequenceEqual(new[] { 310.15, 273.15 })) return 1;
if (session.Compile("notAUnit", "K").Error is not { Code: UcumErrorCode.InvalidCode, InputRole: UcumInputRole.Source } ||
    session.Compile("Cel", "notAUnit").Error is not { Code: UcumErrorCode.InvalidCode, InputRole: UcumInputRole.Target } ||
    !ReferenceEquals(compiled.Value, session.Compile("Cel", "K").Value) ||
    compiled.Value.Convert(0).Value != 273.15 || session.Compile("m/s2", "cm/s2").Value.Convert(1).Value != 100) return 4;
var assembly = typeof(UcumSession).Assembly;
if (assembly.GetName().Version!.ToString() != "0.1.0.0" ||
    assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion != "0.1.0+" + args[0]) return 2;
using var stream = assembly.GetManifestResourceStream("KeelMatrix.Ucum.Runtime.ucum-lhc.min.js")!;
if (Convert.ToHexString(SHA256.HashData(stream)) != "1481F1892B4BBD403923D0C7E620ECA9D6E54AE9340EDDB7431BD0A2CAA702FC") return 3;
Console.WriteLine($"Converted {converted.Value[0]} K and {converted.Value[1]} K");
return 0;
""")
    subprocess.run(["dotnet", "restore", "--configfile", "NuGet.Config"], check=True, cwd=root, env=env)
    installed = root / "packages/keelmatrix.ucum/0.1.0/keelmatrix.ucum.0.1.0.nupkg"
    if installed.read_bytes() != (feed / "KeelMatrix.Ucum.0.1.0.nupkg").read_bytes():
        raise ValueError("The consumer restored different package bytes")
    subprocess.run(["dotnet", "run", "--no-restore", "-c", "Release", "--", commit], check=True, cwd=root, env=env)
