"""Gives Windows Terminal the Forest Focus look (colours + soft glass) and takes it away again.

    python terminal-look.py check          show what would change, change nothing
    python terminal-look.py apply          add the "Forest Focus" colours and make them the default look
    python terminal-look.py undo           put back exactly what "apply" changed

What "apply" does, and nothing else:
  * adds one colour scheme named "Forest Focus" to the list of schemes
  * in "profiles" > "defaults" sets colorScheme, useAcrylic, opacity and padding
A profile that sets these itself (like "Claude") keeps its own look. The default profile, key bindings and
everything else are left alone. Before writing, the settings file is copied to the backup folder, and what
each changed setting was before is remembered there, so "undo" can put it back.

Only the normal Windows Terminal (from the Store) is touched: not the copy inside Drei-Rice, not Claude Terminal.
"""
import json
import os
import shutil
import sys
import time

SCHEME = {
    "name": "Forest Focus",
    "background": "#0A100C",
    "foreground": "#E4ECDD",
    "cursorColor": "#A7D39F",
    "selectionBackground": "#2A4D3E",
    "black": "#121A15",
    "red": "#E08A7A",
    "green": "#A7D39F",
    "yellow": "#E3C98B",
    "blue": "#86B6D6",
    "purple": "#B9A3D9",
    "cyan": "#84CDBE",
    "white": "#CBD8CB",
    "brightBlack": "#748C7B",
    "brightRed": "#F2A796",
    "brightGreen": "#C8E6BA",
    "brightYellow": "#F0DCA8",
    "brightBlue": "#A9CCE6",
    "brightPurple": "#D0BEEA",
    "brightCyan": "#A8E0D3",
    "brightWhite": "#F3F7E9",
}
DEFAULTS = {"colorScheme": "Forest Focus", "useAcrylic": True, "opacity": 86, "padding": "14"}
MISSING = "<not set>"


def settings_path():
    return os.path.join(os.environ["LOCALAPPDATA"], "Packages", "Microsoft.WindowsTerminal_8wekyb3d8bbwe", "LocalState", "settings.json")


def backup_dir():
    if len(sys.argv) > 3:
        return sys.argv[3]               # tests: python terminal-look.py MODE SETTINGS_FILE BACKUP_FOLDER
    here = os.path.dirname(os.path.abspath(__file__))
    return os.path.join(os.path.dirname(os.path.dirname(here)), "ForestFocus-backup-2026-12-04", "windows-terminal")


def luminance(hex_colour):
    def lin(c):
        c = c / 255.0
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
    r, g, b = (int(hex_colour[i:i + 2], 16) for i in (1, 3, 5))
    return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)


def contrast(a, b):
    la, lb = luminance(a), luminance(b)
    return (max(la, lb) + 0.05) / (min(la, lb) + 0.05)


def load(path):
    with open(path, "r", encoding="utf-8-sig") as f:
        text = f.read()
    try:
        return json.loads(text), text
    except ValueError as e:
        raise SystemExit("The settings file is not plain JSON (it may have comments): %s\nNothing was changed." % e)


def save(path, data):
    text = json.dumps(data, indent=4, ensure_ascii=False) + "\n"
    json.loads(text)                      # must read back before it replaces the real file
    tmp = path + ".forestfocus.tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    os.replace(tmp, path)


def main():
    if len(sys.argv) < 2 or sys.argv[1] not in ("check", "apply", "undo"):
        raise SystemExit(__doc__)
    mode = sys.argv[1]
    path = sys.argv[2] if len(sys.argv) > 2 else settings_path()
    if not os.path.isfile(path):
        raise SystemExit("Windows Terminal's settings file was not found: " + path)
    data, _ = load(path)
    profiles = data.get("profiles")
    if not isinstance(profiles, dict):
        raise SystemExit('The settings file has no "profiles" section in the usual form. Nothing was changed.')
    defaults = profiles.setdefault("defaults", {}) if mode != "check" else profiles.get("defaults", {})
    schemes = data.setdefault("schemes", []) if mode != "check" else data.get("schemes", [])
    memo = os.path.join(backup_dir(), "undo.json")

    if mode == "check":
        worst = min(contrast(SCHEME[k], SCHEME["background"]) for k in SCHEME if k not in ("name", "background", "black", "selectionBackground"))
        print("settings file : " + path)
        print("scheme present: %s" % any(s.get("name") == SCHEME["name"] for s in schemes))
        for k, v in DEFAULTS.items():
            print("defaults.%-12s now %-14r would be %r" % (k, defaults.get(k, MISSING), v))
        print("lowest text contrast in the scheme: %.1f : 1" % worst)
        for p in profiles.get("list", []):
            own = [k for k in DEFAULTS if k in p]
            print("profile %-22r %s" % (p.get("name"), "keeps its own " + ", ".join(own) if own else "gets the Forest look"))
        return

    if mode == "apply":
        if all(defaults.get(k, MISSING) == v for k, v in DEFAULTS.items()) and any(s == SCHEME for s in schemes):
            print("Already applied. Nothing was changed.")
            return
        os.makedirs(backup_dir(), exist_ok=True)
        stamp = time.strftime("%Y%m%d-%H%M%S")
        while os.path.exists(os.path.join(backup_dir(), "settings-before-%s.json" % stamp)):
            stamp += "x"                   # never write over an earlier backup
        shutil.copy2(path, os.path.join(backup_dir(), "settings-before-%s.json" % stamp))
        before = {"defaults": {k: defaults.get(k, MISSING) for k in DEFAULTS}, "hadScheme": any(s.get("name") == SCHEME["name"] for s in schemes)}
        if not os.path.exists(memo):       # a second "apply" must not forget what was there at the very start
            with open(memo, "w", encoding="utf-8") as f:
                json.dump(before, f, indent=2)
        schemes[:] = [s for s in schemes if s.get("name") != SCHEME["name"]] + [dict(SCHEME)]
        defaults.update(DEFAULTS)
        save(path, data)
        print("Applied. Backup: " + os.path.join(backup_dir(), "settings-before-%s.json" % stamp))
        return

    # undo
    if not os.path.exists(memo):
        raise SystemExit("Nothing to undo: no record of an earlier apply in " + backup_dir())
    with open(memo, "r", encoding="utf-8") as f:
        before = json.load(f)
    for k, v in DEFAULTS.items():
        if defaults.get(k, MISSING) != v:
            continue                       # you changed it yourself since: leave your choice alone
        was = before["defaults"].get(k, MISSING)
        if was == MISSING:
            defaults.pop(k, None)
        else:
            defaults[k] = was
    used = defaults.get("colorScheme") == SCHEME["name"] or any(p.get("colorScheme") == SCHEME["name"] for p in profiles.get("list", []))
    if not before.get("hadScheme") and not used:
        schemes[:] = [s for s in schemes if s.get("name") != SCHEME["name"]]
    save(path, data)
    os.replace(memo, memo + ".done")
    print("Undone. Windows Terminal looks the way it did before.")


if __name__ == "__main__":
    main()
