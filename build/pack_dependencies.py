"""Prepare NuGet pack's private dependency metadata from the exact restored build graph."""
import json
from pathlib import Path
import sys
from tempfile import NamedTemporaryFile

# Qualification pins and compatible consumer ceilings, per package.
DEPENDENCIES = {"Acornima": ("1.9.2", "2.0.0"), "Jint": ("4.18.2", "5.0.0")}


def consumer_graph(assets):
    for target, framework in assets["project"]["frameworks"].items():
        for name, (version, ceiling) in DEPENDENCIES.items():
            reference = framework["dependencies"][name]
            if (framework["centralPackageVersions"][name] != f"[{version}]" or
                    reference["version"].replace(" ", "") != f"[{version},{version}]" or
                    f"{name}/{version}" not in assets["targets"][target]):
                raise ValueError(f"{target} requires an exact source pin and restored {name} {version}")
            reference["version"] = f"[{version},{ceiling})"
    return assets


if __name__ == "__main__":
    source, destination = map(Path, sys.argv[1:])
    graph = consumer_graph(json.loads(source.read_text(encoding="utf-8-sig")))
    destination.parent.mkdir(parents=True, exist_ok=True)
    with NamedTemporaryFile(mode="w", encoding="utf-8", dir=destination.parent, delete=False) as temp:
        json.dump(graph, temp)
    Path(temp.name).replace(destination)
