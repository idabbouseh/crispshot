#!/usr/bin/env python3
"""Open every .docx and .pptx in a folder with python-docx / python-pptx and check the package.

Usage: validate-office-exports.py <folder> [--expect expectations.json]

For each file it prints paragraph, table, image and slide counts. It also checks the package
itself: every XML part is well-formed, every part has a content type, and every internal
relationship target exists. With --expect (default: <folder>/expected.json when present), the
counts must match the JSON object stored under the file name, for example
{"howto.docx": {"images": 2, "tables": 0}, "deck.pptx": {"slides": 5, "images": 2}}.

Exits non-zero on any failure. CrispShot's Office exports are written by hand, so this is the
only check that real Office libraries can read them; CI runs it over the samples the unit tests
write (CRISPSHOT_EXPORT_SAMPLES).
"""
import json
import posixpath
import sys
import zipfile
from pathlib import Path
from xml.etree import ElementTree

CT_NS = "{http://schemas.openxmlformats.org/package/2006/content-types}"
REL_NS = "{http://schemas.openxmlformats.org/package/2006/relationships}"


def check_package(path):
    """Structural checks python-docx and python-pptx do not do. Returns a list of problems."""
    problems = []
    with zipfile.ZipFile(path) as z:
        names = set(z.namelist())
        bad = z.testzip()
        if bad:
            problems.append("corrupt zip entry " + bad)
        if "[Content_Types].xml" not in names:
            return problems + ["missing [Content_Types].xml"]
        parsed = {}
        for name in sorted(names):
            if name.endswith(".xml") or name.endswith(".rels"):
                try:
                    parsed[name] = ElementTree.fromstring(z.read(name))
                except ElementTree.ParseError as e:
                    problems.append("%s is not well-formed XML: %s" % (name, e))
        types = parsed.get("[Content_Types].xml")
        if types is None:
            return problems
        defaults = {d.get("Extension").lower() for d in types.iter(CT_NS + "Default")}
        overrides = {o.get("PartName").lstrip("/") for o in types.iter(CT_NS + "Override")}
        for o in overrides:
            if o not in names:
                problems.append("content type override for missing part " + o)
        for name in names:
            if name == "[Content_Types].xml" or name.endswith("/"):
                continue
            ext = name.rsplit(".", 1)[-1].lower() if "." in name else ""
            if name not in overrides and ext not in defaults:
                problems.append("no content type for " + name)
        for name, root in parsed.items():
            if not name.endswith(".rels"):
                continue
            folder = posixpath.dirname(posixpath.dirname(name))
            ids = set()
            for rel in root.iter(REL_NS + "Relationship"):
                rid = rel.get("Id")
                if rid in ids:
                    problems.append("%s: duplicate relationship id %s" % (name, rid))
                ids.add(rid)
                if rel.get("TargetMode") == "External":
                    continue
                target = rel.get("Target")
                resolved = target.lstrip("/") if target.startswith("/") else posixpath.normpath(posixpath.join(folder, target))
                if resolved not in names:
                    problems.append("%s: relationship %s points to missing %s" % (name, rid, resolved))
    return problems


def docx_counts(path):
    import docx
    from docx.oxml.ns import qn

    d = docx.Document(str(path))
    # Count paragraphs everywhere, table cells included, so the number is format-independent.
    body = d.element.body
    return {
        "paragraphs": len(list(body.iter(qn("w:p")))),
        "tables": len(d.tables),
        "images": len(d.inline_shapes),
        "sections": len(d.sections),
    }


def pptx_counts(path):
    import pptx
    from pptx.enum.shapes import MSO_SHAPE_TYPE

    p = pptx.Presentation(str(path))
    images = tables = paragraphs = 0
    for slide in p.slides:
        for shape in slide.shapes:
            if shape.shape_type == MSO_SHAPE_TYPE.PICTURE:
                images += 1
                shape.image.blob  # the image part must resolve
            if shape.has_table:
                tables += 1
            if shape.has_text_frame:
                paragraphs += len(shape.text_frame.paragraphs)
    return {
        "slides": len(p.slides),
        "images": images,
        "tables": tables,
        "paragraphs": paragraphs,
        "width": p.slide_width,
        "height": p.slide_height,
    }


def main(argv):
    args = [a for a in argv[1:]]
    expect_path = None
    if "--expect" in args:
        i = args.index("--expect")
        expect_path = Path(args[i + 1])
        del args[i:i + 2]
    if len(args) != 1:
        print(__doc__.strip().splitlines()[2])
        return 2
    folder = Path(args[0])
    if not folder.is_dir():
        print("Not a folder: %s" % folder)
        return 2
    if expect_path is None and (folder / "expected.json").is_file():
        expect_path = folder / "expected.json"
    expected = json.loads(expect_path.read_text(encoding="utf-8")) if expect_path else {}

    files = sorted(list(folder.glob("*.docx")) + list(folder.glob("*.pptx")))
    if not files:
        print("No .docx or .pptx files in %s" % folder)
        return 1
    failures = 0
    for f in files:
        try:
            problems = check_package(f)
            counts = docx_counts(f) if f.suffix == ".docx" else pptx_counts(f)
        except Exception as e:  # any library error means Office would likely reject it too
            print("FAIL %s: %s: %s" % (f.name, type(e).__name__, e))
            failures += 1
            continue
        for key, want in expected.get(f.name, {}).items():
            if counts.get(key) != want:
                problems.append("%s is %s, expected %s" % (key, counts.get(key), want))
        summary = ", ".join("%s=%s" % kv for kv in counts.items())
        if problems:
            failures += 1
            print("FAIL %s (%s)" % (f.name, summary))
            for p in problems:
                print("     " + p)
        else:
            print("ok   %s (%s)" % (f.name, summary))
    missing = [n for n in expected if not (folder / n).is_file()]
    for n in missing:
        print("FAIL %s: expected file not found" % n)
        failures += 1
    print("%d file(s) checked, %d failed" % (len(files), failures))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
