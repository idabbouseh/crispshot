#!/usr/bin/env python3
"""Lint resource references in every .xaml under src/ (and string keys in C# lookups).

Fails (exit 1) when:
  * a {StaticResource X} / {DynamicResource X} key is defined neither in the theme dictionaries
    nor in the same file (or a dictionary that file merges by Source);
  * a StaticResource is used before its definition in the same file, or a theme dictionary uses
    a StaticResource from a dictionary it does not merge itself (WPF does not look in sibling
    merged dictionaries, so each theme file merges what it uses);
  * a colour token (anything in Themes/Colors.*.xaml) is referenced with StaticResource
    (colours must be DynamicResource so the theme can switch live);
  * a file defines the same x:Key twice in one dictionary;
  * Colors.Dark.xaml and Colors.Light.xaml do not define the same keys;
  * C# code calls FindResource / TryFindResource / SetResourceReference with a string literal
    key that no XAML defines.

Usage: tools/check-xaml-resources.py [repo-root]
"""
import os
import re
import sys
import xml.etree.ElementTree as ET

X_NS = "http://schemas.microsoft.com/winfx/2006/xaml"
X_KEY = "{%s}Key" % X_NS
REF_RE = re.compile(r"\{\s*(StaticResource|DynamicResource)\s+(?:ResourceKey\s*=\s*)?([^\s{}]+)\s*\}")
CS_RE = re.compile(r"\b(FindResource|TryFindResource|SetResourceReference)\s*\(([^;]*?)\)")
CS_STRING_RE = re.compile(r'"([A-Za-z_][A-Za-z0-9_]*)"')

THEMES = os.path.join("src", "CrispShot", "Themes")


def local(tag):
    return tag.split("}", 1)[1] if "}" in tag else tag


class XamlFile:
    """Keys and references of one file, in document order."""

    def __init__(self, path):
        self.path = path
        self.events = []          # ("def", key, line) / ("ref", kind, key, line)
        self.sources = []         # merged dictionary Source values
        self.duplicates = []      # (key, line)
        self._parse()

    def _parse(self):
        text = open(self.path, encoding="utf-8-sig").read()
        # ElementTree drops line numbers, so map each element to the line of its start tag by
        # walking start tags in order (comments removed first so they cannot match).
        stripped = re.sub(r"<!--.*?-->", lambda m: "\n" * m.group(0).count("\n"), text, flags=re.S)
        tag_lines = [stripped.count("\n", 0, m.start()) + 1
                     for m in re.finditer(r"<(?![!?/])", stripped)]
        root = ET.fromstring(text)
        counter = [0]
        scopes = [set()]

        def visit(el):
            line = tag_lines[counter[0]] if counter[0] < len(tag_lines) else 0
            counter[0] += 1
            name = local(el.tag)
            is_dict = name == "ResourceDictionary" or name.endswith(".Resources")
            if is_dict:
                scopes.append(set())
            for attr, value in el.attrib.items():
                if attr == X_KEY:
                    continue
                if name == "ResourceDictionary" and attr == "Source":
                    self.sources.append(value)
                for m in REF_RE.finditer(value):
                    self.events.append(("ref", m.group(1), m.group(2), line))
            if name in ("StaticResource", "DynamicResource") and "ResourceKey" in el.attrib:
                key = el.attrib["ResourceKey"]
                if not key.startswith("{"):
                    self.events.append(("ref", name, key, line))
            if el.text:
                for m in REF_RE.finditer(el.text):
                    self.events.append(("ref", m.group(1), m.group(2), line))
            for child in el:
                visit(child)
            if is_dict:
                scopes.pop()
            key = el.attrib.get(X_KEY)
            if key and not key.startswith("{"):
                if key in scopes[-1]:
                    self.duplicates.append((key, line))
                scopes[-1].add(key)
                # A key becomes usable after its element closes (no self references).
                self.events.append(("def", key, line))

        visit(root)

    @property
    def keys(self):
        return {e[1] for e in self.events if e[0] == "def"}


def theme_order(root):
    """Theme dictionaries in merge order: the colour dictionary, then Theme.xaml's merged list."""
    theme_xaml = os.path.join(root, THEMES, "Theme.xaml")
    order = [os.path.join(root, THEMES, "Colors.Dark.xaml")]
    if os.path.exists(theme_xaml):
        for source in XamlFile(theme_xaml).sources:
            order.append(os.path.normpath(os.path.join(os.path.dirname(theme_xaml), source)))
    return order


def main():
    root = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), ".."))
    errors = []
    files = {}
    for base, _, names in os.walk(os.path.join(root, "src")):
        if any(part in ("bin", "obj") for part in base.split(os.sep)):
            continue
        for n in names:
            if n.endswith(".xaml"):
                p = os.path.join(base, n)
                try:
                    files[p] = XamlFile(p)
                except ET.ParseError as ex:
                    errors.append("%s: XML error: %s" % (rel(root, p), ex))

    order = theme_order(root)
    for p in order:
        if p not in files:
            errors.append("%s: listed in the theme merge order but missing" % rel(root, p))
    order = [p for p in order if p in files]
    light = os.path.join(root, THEMES, "Colors.Light.xaml")
    dark = order[0] if order else None

    colour_keys = files[dark].keys if dark else set()
    if dark and light in files and files[light].keys != colour_keys:
        diff = sorted(colour_keys ^ files[light].keys)
        errors.append("Colors.Dark.xaml and Colors.Light.xaml differ in keys: %s" % ", ".join(diff))

    acc = set()
    for p in order:
        acc |= files[p].keys
    theme_keys = acc | (files[light].keys if light in files else set())
    position = {p: i for i, p in enumerate(order)}

    all_keys = set(theme_keys)
    for f in files.values():
        all_keys |= f.keys

    for p, f in sorted(files.items()):
        is_theme = p in position or p == light
        merged = merged_keys(files, p)
        defined_here = set()
        later_here = f.keys
        for ev in f.events:
            if ev[0] == "def":
                defined_here.add(ev[1])
                continue
            _, kind, key, line = ev
            where = "%s:%d" % (rel(root, p), line)
            if key.startswith("{") or key.startswith("x:"):
                continue
            if kind == "StaticResource" and key in colour_keys:
                errors.append("%s: colour token %s must be referenced with DynamicResource" % (where, key))
                continue
            if kind == "DynamicResource":
                if key not in theme_keys and key not in later_here and key not in merged:
                    errors.append("%s: DynamicResource %s is not defined" % (where, key))
                continue
            # StaticResource
            if key in defined_here or key in merged:
                continue
            if is_theme:
                # WPF resolves a StaticResource in a dictionary file only against that file and
                # the dictionaries it merges, not against its siblings in Theme.xaml.
                if key in later_here:
                    errors.append("%s: StaticResource %s is used before its definition in this file" % (where, key))
                elif key in theme_keys:
                    errors.append("%s: StaticResource %s comes from a dictionary this file does not merge" % (where, key))
                else:
                    errors.append("%s: StaticResource %s is not defined" % (where, key))
            else:
                if key in theme_keys:
                    continue
                if key in later_here:
                    errors.append("%s: StaticResource %s is used before its definition in this file" % (where, key))
                else:
                    errors.append("%s: StaticResource %s is not defined" % (where, key))
        for key, line in f.duplicates:
            errors.append("%s:%d: duplicate x:Key %s" % (rel(root, p), line, key))

    # C# string keys
    for base, _, names in os.walk(os.path.join(root, "src")):
        if any(part in ("bin", "obj") for part in base.split(os.sep)):
            continue
        for n in names:
            if not n.endswith(".cs"):
                continue
            p = os.path.join(base, n)
            text = open(p, encoding="utf-8-sig").read()
            for m in CS_RE.finditer(text):
                args = m.group(2)
                literal = CS_STRING_RE.search(args)
                if not literal:
                    continue
                # Only the key argument: first argument of FindResource/TryFindResource, second of SetResourceReference.
                parts = split_args(args)
                arg = parts[1] if m.group(1) == "SetResourceReference" and len(parts) > 1 else (parts[0] if parts else "")
                lit = CS_STRING_RE.fullmatch(arg.strip())
                if lit and lit.group(1) not in all_keys:
                    line = text.count("\n", 0, m.start()) + 1
                    errors.append("%s:%d: %s(\"%s\") names no XAML resource" % (rel(root, p), line, m.group(1), lit.group(1)))

    if errors:
        print("check-xaml-resources: %d problem(s)" % len(errors))
        for e in errors:
            print("  " + e)
        return 1
    print("check-xaml-resources: OK (%d XAML files, %d theme keys)" % (len(files), len(theme_keys)))
    return 0


def merged_keys(files, path, seen=None):
    """Keys of every dictionary the file merges by Source, transitively."""
    seen = set() if seen is None else seen
    keys = set()
    for source in files[path].sources:
        sp = os.path.normpath(os.path.join(os.path.dirname(path), source.split(";component/")[-1].lstrip("/")
                                           if ";component/" in source else source))
        if sp in files and sp not in seen:
            seen.add(sp)
            keys |= files[sp].keys | merged_keys(files, sp, seen)
    return keys


def split_args(args):
    parts, depth, cur = [], 0, ""
    for ch in args:
        if ch in "([{<":
            depth += 1
        elif ch in ")]}>":
            depth -= 1
        if ch == "," and depth == 0:
            parts.append(cur)
            cur = ""
        else:
            cur += ch
    parts.append(cur)
    return parts


def rel(root, p):
    return os.path.relpath(p, root)


if __name__ == "__main__":
    sys.exit(main())
