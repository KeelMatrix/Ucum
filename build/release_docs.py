"""Validate the rendered release entry and package install examples at tag time."""
import datetime
import json
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET


def render_documents(texts):
    script = Path(__file__).with_name("render_markdown.ps1")
    html = subprocess.run(["pwsh", "-NoProfile", "-File", str(script)], input=json.dumps(texts),
                          stdout=subprocess.PIPE, check=True, encoding="utf-8").stdout
    return [ET.fromstring("<doc>" + part + "</doc>") if part is not None else None for part in json.loads(html)]


def require(condition, message):
    if not condition:
        raise ValueError(message)


def require_final_readme(markdown, document, name):
    # Check the committed markers and their visible text after Markdown formatting.
    source = re.sub(r"(?m)^[ \t>]+", "", markdown)
    visible = "\n".join(content(block) for block in document) if document is not None else ""
    text = " ".join((source + "\n" + visible).casefold().split())
    for label, marker in (
        ("unreleased badge", "img.shields.io/badge/status-unreleased-yellow"),
        ("unreleased badge", "![status: unreleased]"),
        ("development notice", "this project is currently under active development and has not yet been released"),
        ("development notice", "the nuget package is not available at this time"),
        ("installation heading", "installation (coming soon)"),
    ):
        require(marker not in text, f"{name}: remove the {label} before release")


def content(element):
    return "".join(element.itertext())


def release_entry(changelog, version):
    sections = {}
    blocks = []
    for block in changelog:
        if block.tag == "h2":
            title = content(block)
            require(title not in sections, "Duplicate release heading")
            require(title == "[Unreleased]" or re.fullmatch(r"\[\d+\.\d+\.\d+\] - \d{4}-\d{2}-\d{2}", title),
                    "Expected a dated release heading")
            sections[title] = blocks = []
        else:
            blocks.append(block)
    draft = sections.pop("[Unreleased]", [])
    require(not re.search(r"(?<![\w.])" + re.escape(version) + r"(?![\w.])", "\n".join(map(content, draft))),
            "Target version is still listed as unreleased")
    target = f"[{version}] - "
    require(sections and next(iter(sections)).startswith(target) and
            sum(title.startswith(target) for title in sections) == 1, "Expected one finalized target as first release")
    title, blocks = next(iter(sections.items()))
    require(datetime.date.fromisoformat(title[len(target):]) <= datetime.date.today(), "Future release date")
    body = "\n".join(map(content, blocks))
    require(not re.search(r"\b(planned|pending|unreleased|not yet (published|released)|TBD|TODO)\b", body, re.I),
            "Release contains a draft marker")
    if version == "0.1.0":
        require(len(blocks) == 2 and blocks[0].tag == "h3" and content(blocks[0]) == "Added" and
                blocks[1].tag == "ul", "First release requires only an Added heading and one unordered list")
        markers = (r"\b(now|no longer|previously|formerly|used to|fixed|fixes|corrected|resolved|addressed|"
                   r"this removes|this fixes|changed from)\b")
        require(not re.search(markers, body, re.I), "First release describes an unpublished transition")
        for item in blocks[1]:
            require(all(node.tag in {"li", "p", "code", "em", "strong", "a"} for node in item.iter()) and
                    re.search(r"[^\W\d_]", content(item)), "Expected descriptive text in each flat list item")
    require(any(re.search(r"[^\W\d_]", content(item)) for block in blocks if block.tag == "ul" for item in block),
            "Release needs a descriptive bullet")


def install_command(line, package, version):
    # The documented subset accepts a literal package, version and optional project path.
    if not line.isascii():
        return False
    words = re.split(r"[ \t]+", line.strip(" \t"))
    project = r"(?!-)[\w./\\-]+"
    has_project = False
    if words[:3] in (["dotnet", "package", "add"], ["dotnet", "add", "package"]):
        args = words[3:]
    elif len(words) >= 5 and words[:2] == ["dotnet", "add"] and re.fullmatch(project, words[2]) and words[3] == "package":
        has_project = True
        args = words[4:]
    else:
        return False
    if not args:
        return False
    name, at, pin = args[0].partition("@")
    if name.lower() != package.lower() or (at and pin != version):
        return False
    for flag, value in zip(args[1::2], args[2::2]):
        if flag in ("--version", "-v") and not pin and value == version:
            pin = value
        elif flag == "--project" and not has_project and re.fullmatch(project, value):
            has_project = True
        else:
            return False
    return len(args) % 2 == 1 and pin == version


SHELL_LABELS = {"language-shell", "language-sh", "language-bash", "language-powershell"}


def contains_install_example(block, package_id):
    for code in block.iter("code"):
        sample = content(code)
        if not package_id.search(sample):
            continue
        if code.get("class", "").lower() in SHELL_LABELS:
            return True
        # An inline or mislabeled command with an install verb or version option
        # must also use a supported shell fence.
        if any(package_id.search(line) and
               re.search(r"^[ \t]*(?:[\w.-]+[ \t]+)?install\b|(?:^|\s)--?(?:version|v)\b", line, re.I)
               for line in sample.splitlines()):
            return True
    # Preserve the fence and package checks for recognizable SDK instructions in prose.
    text = content(block)
    return re.search(r"\bdotnet(?:\.exe)?\s+(?:add\b|package\s+add\b)", text, re.I) or (
        package_id.search(text) and re.search(r"\bdotnet\b", text, re.I))


def install_examples(doc, package, version):
    package_id = re.compile(r"(?<![\w.-])" + re.escape(package) + r"(?![\w.-])", re.I)
    in_install = found = False
    sections = 0
    for block in doc:
        text = content(block)
        if block.tag in ("h1", "h2"):
            in_install = block.tag == "h2" and text == "Install"
            if in_install:
                sections += 1
                continue
        if not in_install and not contains_install_example(block, package_id):
            continue
        require(block.tag == "pre" and len(block) == 1 and block[0].tag == "code" and
                block[0].get("class") in SHELL_LABELS,
                "Put install commands in a fenced shell example")
        lines = [line for line in text.split("\n") if line.strip(" \t")]
        require(lines and all(install_command(line, package, version) for line in lines),
                "Install example has an unsupported command or incorrect package version")
        found |= in_install
    require(sections == 1 and found, "Expected one visible Install section with a versioned shell example")


def validate_tag(package, version, tag, changelog, root_readme, package_readme):
    require(tag == "v" + version and re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version), "Tag and version disagree")
    for name, doc in (("CHANGELOG.md", changelog), ("README.md", root_readme), ("packed README.md", package_readme)):
        require(doc is not None, f"{name}: front matter and raw HTML other than comments are unsupported")
        try:
            if name == "CHANGELOG.md":
                release_entry(doc, version)
            else:
                install_examples(doc, package, version)
        except ValueError as error:
            raise ValueError(f"{name}: {error}") from error
