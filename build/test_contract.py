from copy import deepcopy
import io
import json
import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile
from package_contract import (PACKAGE, URL, NOTICE_PATHS, inspect_notices, validate_source,
                              validate_ignores, validate_release_inputs)
from release_docs import render_documents, validate_tag
from pack_dependencies import DEPENDENCIES, consumer_graph


FINAL_NOTES = "## [0.1.0] - 2026-01-01\n\n### Added\n\n- Convert units.\n"
FINAL_README = "## Install\n\n```shell\ndotnet add package KeelMatrix.Ucum --version 0.1.0\n```\n"
FIRST_RELEASE_MARKERS = (
    ("unreleased badge", "![Status: Unreleased](https://img.shields.io/badge/Status-Unreleased-yellow)"),
    ("development notice", "> [!IMPORTANT]\n> This project is currently under active development and has not yet\n"
                           "> been released. The NuGet package is not available at this time.\n"
                           "> Installation instructions are provided in anticipation of the first\n> public release."),
    ("installation heading", "## Installation (Coming Soon)"),
)


class ContractTests(unittest.TestCase):
    def setUp(self):
        self.entries = {PACKAGE: {"visibility": "public-product", "role": "primary"}}
        self.projects = {PACKAGE: {"RepositoryUrl": URL, "PackageProjectUrl": URL,
                                   "PackageTags": "keelmatrix-public-product;keelmatrix-primary"}}

    def verify(self, entries, projects):
        validate_source({"schemaVersion": 1, "packages": entries}, projects)

    def test_graph_and_primary(self):
        self.verify(self.entries, self.projects)
        for entries in [{}, {**self.entries, "Extra": self.entries[PACKAGE]},
                        {PACKAGE: {"visibility": "public-product", "role": "secondary"}}]:
            with self.assertRaises(ValueError):
                self.verify(entries, self.projects)
        with self.assertRaises(ValueError):
            self.verify({**self.entries, "Extra": self.entries[PACKAGE]}, {**self.projects, "Extra": self.projects[PACKAGE]})

    def test_supported_json_schema_number(self):
        for literal in ("1", "1.0", "1e0", "true", "false", "0", "2", "1.1", '"1"', "null", "{}", "[]"):
            manifest = {"schemaVersion": json.loads(literal), "packages": self.entries}
            with self.subTest(literal=literal):
                if literal in ("1", "1.0", "1e0"):
                    validate_source(manifest, self.projects)
                else:
                    with self.assertRaises(ValueError):
                        validate_source(manifest, self.projects)

    def test_project_claims(self):
        for field, value in [("RepositoryUrl", URL + "x"), ("PackageProjectUrl", URL + "x"),
                             ("PackageTags", "ucum"), ("PackageTags", "keelmatrix-primary"),
                             ("PackageTags", "keelmatrix-primary;keelmatrix-primary;keelmatrix-public-product"),
                             ("PackageTags", "keelmatrix-public-product;keelmatrix-primary;keelmatrix-internal-package"),
                             ("PackageTags", "keelmatrix-primary;keelmatrix-internal-package")]:
            projects = deepcopy(self.projects)
            projects[PACKAGE][field] = value
            with self.assertRaises(ValueError):
                self.verify(self.entries, projects)

    def test_release_requires_finalized_version_date_and_install(self):
        command = "dotnet add package KeelMatrix.Ucum --version 0.1.0"
        header = "## [0.1.0] - 2026-01-01"
        body = "\n\n### Added\n\n- Convert finite values in batches.\n"
        valid = "## [Unreleased]\n\n" + header + body

        def readme(example):
            return "## Install\n\n```shell\n" + example + "\n```\n"

        good = readme(command)
        cases = [(True, "v0.1.0", valid, good, good)]
        changes = [("v0.1.1", valid), ("v0.1.0", header), ("v0.1.0", header + "\n### Added\n- "),
                   ("v0.1.0", header + "\n### Added\n<!-- - Not visible -->"),
                   ("v0.1.0", header + "\n### Added\n```text\n- A sample bullet\n```\n"),
                   ("v0.1.0", valid.replace("2026-01-01", "Unreleased")),
                   ("v0.1.0", valid.replace("2026-01-01", "2026-02-30")),
                   ("v0.1.0", valid.replace("2026-01-01", "2999-01-01")),
                   ("v0.1.0", valid.replace("[0.1.0]", "[0.1.1]")),
                   ("v0.1.0", valid.replace("[Unreleased]", "[Unreleased]\n### Added for 0.1.0")),
                   ("v0.1.0", header + "\n## [0.0.9] - 2025-01-01" + body),
                   ("v0.1.0", valid + header + body), ("v0.1.0", valid.replace("### Added", "### Fixed")),
                   ("v0.1.0", valid + "### Changed\n- Something else\n")]
        for marker in ("planned", "pending", "unreleased", "not yet published", "TBD", "now", "no longer",
                       "previously", "formerly", "used to", "fixed", "fixes", "corrected", "resolved",
                       "addressed", "this removes", "this fixes", "changed from"):
            changes.append(("v0.1.0", valid + "- " + marker.upper() + " behavior."))
        changes += [("v0.1.0", valid.replace("- Convert", prefix + "- Convert"))
                    for prefix in ("    ", "\t", "> ")]
        changes += [("v0.1.0", valid + indent + "### Changed\n- Different behavior.")
                    for indent in ("", " ", "  ", "   ")]
        changes += [("v0.1.0", valid.replace("- Convert finite values in batches.", replacement))
                    for replacement in ("- <!-- hidden -->", "-\n\n      code sample", "- ![diagram](units.png)")]
        cases += [(False, tag, notes, good, good) for tag, notes in changes]
        for indent in ("", " ", "  ", "   "):
            cases.append((True, "v0.1.0", valid.replace("### Added", indent + "### Added")
                          .replace("- Convert", indent + "- Convert"), good, good))

        def both(ok, doc):
            cases.extend([(ok, "v0.1.0", valid, doc, good), (ok, "v0.1.0", valid, good, doc)])

        for example in ("", command.split(" --")[0], command + "1", command + "-rc.1",
                        command.replace("0.1.0", "0.2.0"), command + "\n" + command + "1",
                        command + " --version 0.1.0", command + " --project"):
            both(False, readme(example))
        for example in (command, "dotnet add src/App.csproj package KeelMatrix.Ucum -v 0.1.0",
                        "dotnet package add KeelMatrix.Ucum --version 0.1.0",
                        "dotnet package add KeelMatrix.Ucum --project App.csproj -v 0.1.0",
                        "dotnet package add KeelMatrix.Ucum@0.1.0 --project App.csproj"):
            both(True, readme(example))
            both(True, good + "\n## Another project\n\n```sh\n" + example + "\n```\n")
            both(False, good + "\n## Another project\n\n```sh\n" + example.replace("0.1.0", "0.2.0") + "\n```\n")
        for arguments in ("KeelMatrix.Ucum -Version", "-iD KEELMATRIX.UCUM -vErSiOn"):
            for version in ("0.1.0", "0.2.0"):
                fence = f"```powershell\niNsTaLl-PaCkAgE {arguments} {version}\n```\n"
                both(False, good + "\n" + fence)
                both(False, good + "\n## Visual Studio\n\n" + fence)
        for language in ("shell", "sh", "bash", "powershell"):
            both(False, good + f"\n## Example\n\n```{language}\nother-tool --id='KeelMatrix.Ucum'\n```")
        outside = good + "\n## Examples\n\n"
        for language in ("", "text", "pwsh", "PowerShell"):
            both(False, outside + f"```{language}\nInstall-Package KeelMatrix.Ucum -Version 0.2.0\n```")
        both(False, outside + "```pwsh\n& $installer -Id KeelMatrix.Ucum -Version 0.2.0\n```")
        both(False, outside + "> ```powershell\n> other-tool KeelMatrix.Ucum\n> ```")
        both(True, outside + "```powershell\nInstall-Package KeelMatrix.Ucum.Tools -Version 0.2.0\n```")
        both(True, outside + "```csharp\nusing KeelMatrix.Ucum;\n```")
        both(False, good.replace("## Install\n", "## Install\n\nRun this command in the project directory.\n"))
        comment = "<!--\n" + good + "\n-->"
        both(False, comment)
        both(False, good.replace("```shell", "<!--\n```shell") + "-->")
        both(True, comment.replace("0.1.0", "0.2.0") + "\n\n" + good)
        both(False, good.replace("## Install", "## Examples"))
        both(False, good + "\n## Example\n\n`dotnet package add KeelMatrix.Ucum@0.2.0`")
        both(False, good + '\n## Example\n\n```sh\ndotnet "package" add KeelMatrix.Ucum@0.2.0\n```')
        both(False, readme(command.replace(" ", "\u00a0")))
        both(False, "<details>\n\n" + good + "\n</details>")
        both(False, "---\n" + good + "\n---")
        both(True, good.replace("```", "~~~~"))
        texts = list(dict.fromkeys(text for _, _, *docs in cases for text in docs))
        documents = render_documents(texts)
        self.assertEqual(len(texts), len(documents))
        rendered = dict(zip(texts, documents))
        for ok, tag, notes, root, packed in cases:
            with self.subTest(ok=ok, tag=tag, notes=notes, root=root, packed=packed):
                args = (PACKAGE, "0.1.0", tag, rendered[notes], rendered[root], rendered[packed])
                if ok:
                    validate_tag(*args)
                else:
                    with self.assertRaises(ValueError):
                        validate_tag(*args)

    def test_tag_entry_stops_on_invalid_documents_before_restore(self):
        notes = FINAL_NOTES
        readme = FINAL_README
        conflict = "\n## Example\n\n```shell\ndotnet package add KeelMatrix.Ucum@0.2.0\n```\n"
        console = "\n## Visual Studio\n\n```powershell\nInstall-Package KeelMatrix.Ucum -Version 0.2.0\n```\n"
        supported = "\n## Another project\n\n```sh\ndotnet package add KeelMatrix.Ucum@0.1.0 --project App.csproj\n```\n"
        packed = Path("src", PACKAGE, "README.md")
        root_doc = Path("README.md").read_text(encoding="utf-8")
        for label, marker in FIRST_RELEASE_MARKERS:
            root_doc = root_doc.replace(marker, "## Install" if label == "installation heading" else "")
        packed_doc = packed.read_text(encoding="utf-8")
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            subprocess.run(["git", "init", "--quiet", tmp], check=True)
            for path in map(Path, (".gitignore", "global.json", "Directory.Build.props", "Directory.Packages.props",
                                   "keelmatrix.website.json", f"src/{PACKAGE}/{PACKAGE}.csproj", "build/validate.ps1",
                                   "build/package_contract.py", "build/release_docs.py", "build/render_markdown.ps1")):
                (root / path.parent).mkdir(parents=True, exist_ok=True)
                shutil.copyfile(path, root / path)
            # The very next step records entry and stops. No fixture can restore or pack.
            (root / "build/test_contract.py").write_text(
                "from pathlib import Path\nPath('after-contract').touch()\nraise SystemExit(37)\n")
            for name, changelog, repo_doc, package_doc in (
                    ("CHANGELOG.md", notes.replace("- Convert", "    - Convert"), readme, readme),
                    ("CHANGELOG.md", notes + "  ### Changed\n", readme, readme),
                    ("README.md", notes, "<!--\n" + readme + "-->", readme),
                    ("packed README.md", notes, readme, readme + conflict),
                    ("README.md", notes, root_doc + console, packed_doc),
                    ("packed README.md", notes, root_doc, packed_doc + console),
                    *(("README.md", notes, marker + "\n\n" + root_doc, packed_doc)
                      for _, marker in FIRST_RELEASE_MARKERS),
                    (None, notes, root_doc + supported, packed_doc + supported)):
                with self.subTest(expected=name, notes=changelog):
                    for path, text in (("CHANGELOG.md", changelog), ("README.md", repo_doc), (packed, package_doc)):
                        (root / path).write_text(text, encoding="utf-8")
                    marker = root / "after-contract"
                    marker.unlink(missing_ok=True)
                    result = subprocess.run(["pwsh", "-NoProfile", "-File", "build/validate.ps1", "-ReleaseTag", "v0.1.0"],
                                            cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
                    self.assertNotEqual(0, result.returncode, result.stdout)
                    self.assertEqual(name is None, marker.exists(), result.stdout)
                    self.assertIn("Package contract passed." if name is None else f"ValueError: {name}:", result.stdout)

    def test_tag_reads_the_shipping_archive_after_pack(self):
        # Keep the source README finalized throughout. Only the package entry varies.
        with tempfile.TemporaryDirectory() as tmp:
            original = Path.cwd()
            try:
                os.chdir(tmp)
                source = Path("src", PACKAGE, "README.md")
                source.parent.mkdir(parents=True)
                source.write_text(FINAL_README, encoding="utf-8")
                Path("README.md").write_text(FINAL_README, encoding="utf-8")
                Path("CHANGELOG.md").write_text(FINAL_NOTES, encoding="utf-8")
                directory = Path("packages")
                directory.mkdir()
                for label, marker in (*FIRST_RELEASE_MARKERS,
                                      ("installation heading", "## Installation (**Coming Soon**)"),
                                      (None, "> [!IMPORTANT]\n> Use exact unit codes.")):
                    with self.subTest(marker=label):
                        with ZipFile(directory / f"{PACKAGE}.0.1.0.nupkg", "w") as archive:
                            archive.writestr("README.md", marker + "\n\n" + FINAL_README)
                        if label:
                            with self.assertRaisesRegex(ValueError, "packed README.md: remove the " + label):
                                validate_release_inputs("0.1.0", "v0.1.0", directory)
                        else:
                            validate_release_inputs("0.1.0", "v0.1.0", directory)
            finally:
                os.chdir(original)

    def test_required_notices_are_independent_of_available_inputs(self):
        source = Path.cwd()
        files = {name: (source / name).read_bytes() for name in NOTICE_PATHS | {"LICENSE.txt"}}

        def verify(inputs):
            with tempfile.TemporaryDirectory() as tmp, io.BytesIO() as buffer:
                root = Path(tmp)
                (root / "licenses").mkdir()
                with ZipFile(buffer, "w") as archive:
                    for name, data in inputs.items():
                        (root / name).write_bytes(data)
                        archive.writestr(name, data)
                    inspect_notices(archive, root)

        verify(files)
        omissions = [{name} for name in NOTICE_PATHS]
        omissions += [{"licenses/LOINC.txt", "licenses/UCUM.txt"},
                      {"licenses/Acornima.txt", "licenses/DotNet-dependencies.txt"}]
        for omitted in omissions:
            with self.subTest(omitted=omitted), self.assertRaises(ValueError):
                verify({name: data for name, data in files.items() if name not in omitted})
        for changes in ({"licenses/unrelated.txt": b"unrelated"}, {"LICENSE.txt": b"Short summary"}):
            with self.assertRaises(ValueError):
                verify({**files, **changes})

    def test_consumer_ranges_require_exact_restored_source_versions(self):
        target = {"dependencies": {}, "centralPackageVersions": {}}
        resolved = {}
        for name, (version, _) in DEPENDENCIES.items():
            target["dependencies"][name] = {"version": f"[{version}, {version}]"}
            target["centralPackageVersions"][name] = f"[{version}]"
            resolved[f"{name}/{version}"] = {}
        assets = {"project": {"frameworks": {tfm: deepcopy(target) for tfm in ("net8.0", "netstandard2.0")}},
                  "targets": {tfm: dict(resolved) for tfm in ("net8.0", "netstandard2.0")}}
        packed = consumer_graph(deepcopy(assets))
        for tfm, actual in packed["project"]["frameworks"].items():
            for name, (version, ceiling) in DEPENDENCIES.items():
                constraint = f"[{version},{ceiling})"
                self.assertEqual(constraint, actual["dependencies"][name]["version"])
                for field in ("centralPackageVersions", "dependencies", "targets"):
                    modified = deepcopy(assets)
                    framework = modified["project"]["frameworks"][tfm]
                    if field == "targets":
                        del modified["targets"][tfm][f"{name}/{version}"]
                    elif field == "dependencies":
                        framework[field][name]["version"] = constraint
                    else:
                        framework[field][name] = constraint
                    with self.subTest(tfm=tfm, name=name, field=field), self.assertRaises(ValueError):
                        consumer_graph(modified)

    def test_missing_ignore_fails(self):
        with tempfile.TemporaryDirectory() as tmp:
            subprocess.run(["git", "init", "--quiet", tmp], check=True)
            original = Path.cwd()
            try:
                os.chdir(tmp)
                with self.assertRaises(ValueError):
                    validate_ignores()
            finally:
                os.chdir(original)

if __name__ == "__main__":
    unittest.main()
