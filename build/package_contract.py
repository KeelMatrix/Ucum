"""Check the evaluated shipping projects and both NuGet archives."""
import argparse
import datetime
import json
from pathlib import Path
import re
import struct
import subprocess
import xml.etree.ElementTree as ET
from zipfile import ZipFile

PACKAGE = "KeelMatrix.Ucum"
URL = "https://github.com/KeelMatrix/Ucum"
TARGETS = ("net8.0", "netstandard2.0")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_keys(pairs):
    result = {}
    for k, v in pairs:
        require(k not in result, f"Duplicate JSON key {k}")
        result[k] = v
    return result


def source_projects():
    paths = subprocess.check_output(
        ["git", "ls-files", "--cached", "--others", "--exclude-standard", "--", "*.csproj"], text=True
    ).splitlines()
    props = "IsPackable,PackageId,PackageVersion,PackageTags,RepositoryUrl,PackageProjectUrl,Description"
    projects = {}
    for path in paths:
        data = json.loads(subprocess.check_output(
            ["dotnet", "msbuild", path, "-nologo", "-getProperty:" + props], text=True
        ))["Properties"]
        if data["IsPackable"].lower() == "true":
            key = data["PackageId"]
            require(key not in projects, f"Duplicate package ID {key}")
            projects[key] = data
    return projects


def validate_source(manifest, projects):
    require(set(manifest) == {"schemaVersion", "packages"} and manifest["schemaVersion"] == 1, "Manifest schema")
    entries = manifest["packages"]
    require(set(entries) == set(projects), "Manifest and evaluated project IDs differ")
    require(sum(entry["role"] == "primary" for entry in entries.values()) == 1, "Expected one primary")
    require(set(projects) == {PACKAGE}, "Unexpected package graph")
    entry, project = entries[PACKAGE], projects[PACKAGE]
    require(entry == {"role": "primary", "visibility": "public-product"}, "Unexpected classification")
    require(project["PackageProjectUrl"] == project["RepositoryUrl"] == URL, "Source URL mismatch")
    tags = project["PackageTags"].split(";")
    require(sorted(tag for tag in tags if tag.lower().startswith("keelmatrix-")) ==
            ["keelmatrix-primary", "keelmatrix-public-product"], "Incorrect classification tags")


def validate_ignores():
    for path in [".vs/index", ".idea/workspace.xml", "src/sample.csproj.user",
                 "sample.suo", "sample.userprefs", "tests/TestResults/run.trx", "src/obj/project.assets.json"]:
        result = subprocess.run(["git", "check-ignore", "--quiet", "--no-index", path])
        require(result.returncode == 0, "Generated file is not ignored: " + path)


def validate_tag(project, tag, changelog, readme):
    version = project["PackageVersion"]
    require(tag == "v" + version and re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version), "Tag and version disagree")
    headings = [h for h in re.findall(r"^## (.+)$", changelog, re.M) if h != "[Unreleased]"]
    require(headings, "Missing changelog entry")
    header = re.fullmatch(r"\[" + re.escape(version) + r"\] - (\d{4}-\d{2}-\d{2})", headings[0])
    require(header, "First changelog entry must be finalized and dated")
    require(datetime.date.fromisoformat(header[1]) <= datetime.date.today(), "Future release date")
    require(f"dotnet add package {PACKAGE} --version {version}" in readme, "Install example version mismatch")


def inspect_archives(directory, project, prebrand):
    version = project["PackageVersion"]
    base = f"{PACKAGE}.{version}."
    require({p.name for p in directory.iterdir()} == {base + "nupkg", base + "snupkg"}, "Unexpected artifact set")
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip()
    docs = ["README.md", "LICENSE.txt", "THIRD-PARTY-NOTICES.md"]
    docs += [p.as_posix() for p in Path("licenses").glob("*.txt")]
    known = {"_rels/.rels", "[Content_Types].xml", PACKAGE + ".nuspec"}
    for extension in ("nupkg", "snupkg"):
        with ZipFile(directory / (base + extension)) as z:
            files = z.namelist()
            require(len(files) == len(set(files)), "Duplicate archive paths")
            meta = ET.fromstring(z.read(PACKAGE + ".nuspec")).find("{*}metadata")
            def field(name):
                return meta.findtext("{*}" + name)
            repo = meta.find("{*}repository")
            require(field("id") == PACKAGE and field("version") == version, "Archive identity mismatch")
            require(field("projectUrl") == URL and repo.attrib["url"] == URL and repo.attrib["type"] == "git" and
                    repo.attrib.get("commit") == commit, "Archive source revision mismatch")
            require(field("tags").split() == project["PackageTags"].split(";"), "Archive tags mismatch")
            require(field("description") == project["Description"], "Archive description mismatch")
            groups = meta.findall("{*}dependencies/{*}group")
            require(sorted(g.attrib["targetFramework"].lower() for g in groups) == [".netstandard2.0", "net8.0"], "Dependency target groups")
            for group in groups:
                require(sorted((d.attrib["id"], d.attrib["version"].replace(" ", "")) for d in group) ==
                        [("Acornima", "[1.9.2,2.0.0)"), ("Jint", "[4.18.2,5.0.0)")], "Dependency ranges")
            extras = set(files) - known
            core = [n for n in extras if re.fullmatch(r"package/services/metadata/core-properties/[\w-]+\.psmdcp", n)]
            require(len(core) == 1, "Missing package metadata")
            extras.remove(core[0])
            if extension == "snupkg":
                require(extras == {f"lib/{t}/{PACKAGE}.pdb" for t in TARGETS}, "Unexpected symbols content")
                for n in extras:
                    require(z.read(n).startswith(b"BSJB"), "Expected portable PDB")
                continue
            require(field("authors") == "KeelMatrix" and field("license") == "LICENSE.txt" and
                    meta.find("{*}license").attrib["type"] == "file" and field("readme") == "README.md", "Package notices metadata")
            assets = {f"lib/{t}/{PACKAGE}.{suffix}" for t in TARGETS for suffix in ("xml", "dll")}
            if prebrand:
                require(field("icon") is None, "Pre-brand package unexpectedly has icon metadata")
            else:
                require(field("icon") == "icon.png", "Missing package icon")
                png = z.read("icon.png")
                require(png == Path("icon.png").read_bytes() and png.startswith(b"\x89PNG\r\n\x1a\n") and
                        struct.unpack(">II", png[16:24]) == (512, 512) and len(png) <= 200_000, "Icon properties")
                assets.add("icon.png")
            require(extras == assets | set(docs), "Unexpected package paths: " + str(extras ^ (assets | set(docs))))
            for doc in docs:
                require(z.read(doc) == (Path("src", PACKAGE, doc) if doc == "README.md" else Path(doc)).read_bytes(), "Packed document differs: " + doc)
            require(z.read("licenses/LOINC_short_license.txt").strip() in z.read("README.md"), "Download notice missing")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--packages", type=Path)
    parser.add_argument("--pre-brand", action="store_true")
    parser.add_argument("--tag")
    args = parser.parse_args()
    projects = source_projects()
    validate_source(json.loads(Path("keelmatrix.website.json").read_text(), object_pairs_hook=unique_keys), projects)
    validate_ignores()
    if args.tag:
        validate_tag(projects[PACKAGE], args.tag, Path("CHANGELOG.md").read_text(encoding="utf-8"), Path("README.md").read_text(encoding="utf-8"))
    if args.packages:
        inspect_archives(args.packages, projects[PACKAGE], args.pre_brand)
    print("Package contract passed.")
