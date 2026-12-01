from copy import deepcopy
import io
import json
import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile
from package_contract import PACKAGE, URL, NOTICE_PATHS, inspect_notices, validate_source, validate_tag, validate_ignores
from pack_dependencies import DEPENDENCIES, consumer_graph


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
        p = {"PackageVersion": "0.1.0"}
        command = "dotnet add package KeelMatrix.Ucum --version 0.1.0"
        header = "## [0.1.0] - 2026-01-01"
        body = "\n\n### Added\n\n- Convert finite values in batches.\n"
        valid = "## [Unreleased]\n\n" + header + body
        validate_tag(p, "v0.1.0", valid, command, command)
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
        for tag, changelog in changes:
            with self.subTest(changelog=changelog, tag=tag), self.assertRaises(ValueError):
                validate_tag(p, tag, changelog, command, command)
        for bad in ("", command.split(" --")[0], command + "1", command + "-rc.1",
                    command.replace("0.1.0", "0.2.0"), command + "\n" + command + "1"):
            for root, packed in ((command, bad), (bad, command)):
                with self.subTest(root=root, packed=packed), self.assertRaises(ValueError):
                    validate_tag(p, "v0.1.0", valid, root, packed)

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
