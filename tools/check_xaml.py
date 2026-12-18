#!/usr/bin/env python3
"""
Static checker for the WPF XAML (the sandbox that wrote it cannot compile WPF).
Checks: XML well-formedness, {StaticResource}/{DynamicResource} keys exist, Click handlers exist in code-behind,
and every {Binding Path} resolves against the view-model type of its DataContext.
Usage: check_xaml.py <types.json produced by reflection dump> <src/SonicHotspot.App dir>
"""
import json, re, sys, pathlib
import xml.etree.ElementTree as ET

types = json.load(open(sys.argv[1]))
root = pathlib.Path(sys.argv[2])
X = "{http://schemas.microsoft.com/winfx/2006/xaml}"
errors, checked = [], 0

VIEW_VM = {
    "DashboardView": "DashboardViewModel", "GamesView": "GamesViewModel", "AvailablePatchesView": "AvailablePatchesViewModel",
    "InstalledView": "InstalledViewModel", "BackupsView": "BackupsViewModel", "SettingsView": "SettingsViewModel",
    "UpdatesView": "UpdatesViewModel", "LogView": "LogViewModel", "AboutView": "AboutViewModel", "MainWindow": "MainViewModel",
}

# ---- resource keys ----
keys = set()
for f in list(root.rglob("*.xaml")):
    for m in re.finditer(r'x:Key="([^"]+)"', f.read_text(encoding="utf-8")):
        keys.add(m.group(1))

def split_args(s):
    out, depth, cur, q = [], 0, "", None
    for ch in s:
        if q:
            cur += ch
            if ch == q: q = None
            continue
        if ch in "'\"": q = ch; cur += ch; continue
        if ch == "{": depth += 1
        if ch == "}": depth -= 1
        if ch == "," and depth == 0: out.append(cur.strip()); cur = ""
        else: cur += ch
    if cur.strip(): out.append(cur.strip())
    return out

def resolve(ctx, path, where):
    global checked
    parts = path.split(".")
    cur = ctx
    for i, p in enumerate(parts):
        p = re.sub(r"\[.*\]$", "", p)
        if cur not in types:
            return  # unknown/foreign type (framework object) – stop
        if p not in types[cur]:
            errors.append(f"{where}: '{path}' – '{p}' not found on {cur}")
            return
        t = types[cur][p].split("|")[0]
        cur = t
    checked += 1

def element_type(tag):
    return tag.split("}")[-1]

def walk(el, ctx, fname):
    # DataType on a template switches the context for its subtree
    dt = el.get("DataType")
    if dt:
        m = re.search(r"x:Type\s+\w+:(\w+)", dt)
        if m: ctx = m.group(1)
    for attr, val in list(el.attrib.items()):
        if not isinstance(val, str): continue
        v = val.strip()
        for m in re.finditer(r"\{(StaticResource|DynamicResource)\s+([^\s,}]+)", v):
            if m.group(2) not in keys and not m.group(2).startswith("{"):
                errors.append(f"{fname}: resource '{m.group(2)}' not defined ({attr})")
        if v.startswith("{Binding"):
            body = v[len("{Binding"):-1].strip()
            args = split_args(body)
            path = None
            skip = False
            for a in args:
                if a.startswith(("RelativeSource", "ElementName", "Source=")): skip = True
                elif a.startswith("Path="): path = a[5:].strip()
                elif "=" not in a.split("{")[0] and path is None: path = a
            if skip or not path or ctx is None: pass
            else: resolve(ctx, path, f"{fname}:{element_type(el.tag)}.{attr.split('}')[-1]}")
            if attr == "DataContext" and path and ctx in types and path in types[ctx]:
                pass
    # DataContext="{Binding X}" switches context for children
    newctx = ctx
    dc = el.get("DataContext")
    if dc and dc.startswith("{Binding") and ctx in types:
        p = dc[len("{Binding"):-1].strip()
        if p in types[ctx]: newctx = types[ctx][p].split("|")[0]
    # items of an ItemsControl keep the template DataType; nothing else to do
    for child in el:
        walk(child, newctx, fname)

for f in sorted(root.rglob("*.xaml")):
    try:
        tree = ET.parse(f)
    except ET.ParseError as e:
        errors.append(f"{f.name}: XML error {e}"); continue
    r = tree.getroot()
    name = f.stem
    ctx = VIEW_VM.get(name)
    walk(r, ctx, f.name)
    # code-behind handlers
    cb = f.with_suffix(".xaml.cs")
    code = cb.read_text(encoding="utf-8") if cb.exists() else (root / "Views" / "Views.xaml.cs").read_text(encoding="utf-8")
    for m in re.finditer(r'(?:Click|SelectionChanged)="(\w+)"', f.read_text(encoding="utf-8")):
        if not re.search(r"\b" + m.group(1) + r"\s*\(", code): errors.append(f"{f.name}: handler {m.group(1)} missing in code-behind")
    xc = r.get(X + "Class")
    if xc:
        cls = xc.split(".")[-1]
        if not re.search(r"partial class " + cls + r"\b", code) and not re.search(r"partial class " + cls + r"\b", (root / "Views" / "Views.xaml.cs").read_text(encoding="utf-8")):
            errors.append(f"{f.name}: partial class {cls} not found")

# commands exposed by view-models but never bound in XAML (= feature without a button)
bound=set()
for f in root.rglob("*.xaml"):
    for m in re.finditer(r"\{Binding\s+([A-Za-z_][\w.]*Command)\b", f.read_text(encoding="utf-8")):
        bound.add(m.group(1).split(".")[-1])
used_in_code={"NavigateCommand"}  # MainWindow code-behind drives navigation
unbound=[]
for t,props in types.items():
    if not t.endswith("ViewModel") and t not in ("OperationHost",): continue
    for name,ty in props.items():
        if name.endswith("Command") and name not in bound and name not in used_in_code:
            unbound.append(f"{t}.{name}")
if unbound: errors.append("commands never bound in any XAML: " + ", ".join(sorted(unbound)))
print(f"XAML files: {len(list(root.rglob('*.xaml')))}  resource keys: {len(keys)}  bindings resolved: {checked}")
if errors:
    print("PROBLEMS:"); [print(" -", e) for e in errors]; sys.exit(1)
print("OK – no problems found")
