"""Converte os SVGs do Phosphor Icons (MIT) em Controls/IconData.g.cs."""
import re, sys, os
SRC, DEST = sys.argv[1], sys.argv[2]
REGULAR = """house heartbeat cpu rocket-launch broom hard-drives hard-drive squares-four shield-check shield-warning shield
arrows-clockwise wifi-high wifi-slash sliders-horizontal wrench toolbox gear-six warning warning-circle check-circle x-circle info
trash trash-simple folder-open folder folder-simple file files copy download-simple magnifying-glass x check caret-right caret-down caret-left play stop pause
lightning game-controller eye-slash eye battery-charging layout browser browsers app-window desktop monitor clock-counter-clockwise
arrow-counter-clockwise plus minus pencil-simple link globe note calculator calendar-blank cloud-sun translate scan text-t camera
microphone closed-captioning image images currency-dollar terminal-window list-bullets gauge bell moon sun circle-half bug database
printer speaker-high package archive film-strip music-note music-notes disc file-zip code dots-three arrow-square-out arrow-up arrow-down plug
lock key windows-logo storefront user users stack funnel memory graphics-card hourglass timer thermometer power
crop selection list-checks tray question floppy-disk export file-text file-pdf envelope-simple video-camera mouse keyboard cloud
broadcast plugs-connected tree-structure clock lifebuoy recycle database newspaper megaphone robot cursor-click cursor magic-wand
arrows-out-simple arrows-in-simple arrow-left push-pin files clipboard-text pulse shield-slash fire-simple cookie frame-corners sidebar-simple
chart-bar square copy-simple skip-forward leaf star first-aid-kit
engine faders desktop-tower target crosshair briefcase circuitry chart-line-up path flag-checkered headset devices laptop usb speaker-slash bell-slash network identification-card fan steps hand-palm""".split()
FILL = """check-circle warning x-circle info shield-check house heartbeat cpu rocket-launch broom hard-drives squares-four
arrows-clockwise wifi-high sliders-horizontal wrench toolbox gear-six question clock circle square""".split()

def path(weight, name):
    f = os.path.join(SRC, weight, name + ("" if weight == "regular" else "-" + weight) + ".svg")
    svg = open(f, encoding="utf-8").read()
    ds = re.findall(r'<path d="([^"]+)"', svg)
    assert ds and not re.findall(r"<(rect|circle|line|poly|ellipse)", svg), name
    return "F1 " + " ".join(ds)  # F1 = regra "nonzero", a mesma do SVG

rows = []
missing = [n for n in set(REGULAR) if not os.path.exists(os.path.join(SRC, "regular", n + ".svg"))]
if missing: sys.exit("não existem: " + ", ".join(sorted(missing)))
for n in sorted(set(REGULAR)): rows.append((n, path("regular", n)))
for n in sorted(set(FILL)): rows.append((n + ".fill", path("fill", n)))
with open(DEST, "w", encoding="utf-8", newline="\n") as o:
    o.write("// Gerado por ferramentas/gerar_icones_ui.py a partir do Phosphor Icons 2.1.1 (licença MIT). Não edite à mão.\n")
    o.write("using System.Collections.Generic;\n\nnamespace CMOptimizer.Controls\n{\n    internal static class IconData\n    {\n")
    o.write("        // Desenhos numa grade de 256 x 256.\n        public static readonly Dictionary<string, string> Map = new Dictionary<string, string>\n        {\n")
    for n, d in rows: o.write(f'            ["{n}"] = "{d}",\n')
    o.write("        };\n    }\n}\n")
print(len(rows), "ícones")
