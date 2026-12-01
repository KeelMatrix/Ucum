from copy import deepcopy
import os
import subprocess
import tempfile
import unittest
from pathlib import Path
from package_contract import PACKAGE, URL, validate_source, validate_tag, validate_ignores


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
        validate_tag(p, "v0.1.0", header, command)
        for tag, h, c in [("v0.1.1", header, command), ("v0.1.0", "## [0.1.0] - Unreleased", command),
                          ("v0.1.0", "## [0.1.0] - 2026-02-30", command), ("v0.1.0", header, "")]:
            with self.assertRaises(ValueError):
                validate_tag(p, tag, h, c)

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
