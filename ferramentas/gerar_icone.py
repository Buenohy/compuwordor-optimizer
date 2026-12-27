"""
Desenha o logo da Compuword em vetor (medido a partir da imagem enviada) e gera:
  Assets/cmoptimizer.ico   ícone do programa, de 16 a 256 pixels
  Assets/compuword.svg     o mesmo desenho em vetor, para usar em outros lugares

Uso: python gerar_icone.py <pasta Assets> [folha-de-conferencia.png]
"""
import io, math, os, struct, sys
import cairocffi as cairo
from PIL import Image

NAVY, WHITE, CYAN = (7, 17, 31), (255, 255, 255), (89, 201, 220)

# Medidas do logo numa grade em que o anel tem centro (0,0) e raio externo 1.
CX, CY, R = 20.857, 22.928, 15.46
RI, GAP = 9.23 / R, 3.909 / R
P = lambda x, y: ((x - CX) / R, (y - CY) / R)
NODES = [P(18.396, 20.615), P(25.157, 18.434), P(25.084, 23.473)]
NODE_R, TRACE = 1.88 / R, 1.44 / R
# Pontas esticadas até dentro do anel, que é desenhado por cima.
A = [NODES[0], P(11.6, 28.03)]
B = [NODES[1], P(14.0, 30.36)]
C = [NODES[2], P(21.605, 27.56), P(17.05, 27.86)]

def uv(u, v): s = 1 / math.sqrt(2); return ((u + v) * s, (u - v) * s)

def ring(c):
    """Anel com um corte diagonal no alto à direita."""
    ang = lambda p: math.atan2(p[1], p[0])
    o1, i1 = uv(-GAP, math.sqrt(1 - GAP**2)), uv(-GAP, math.sqrt(RI**2 - GAP**2))
    o2, i2 = uv(GAP, math.sqrt(1 - GAP**2)), uv(GAP, math.sqrt(RI**2 - GAP**2))
    c.new_path(); c.move_to(*o1); c.line_to(*i1)
    c.arc_negative(0, 0, RI, ang(i1), ang(i2))
    c.line_to(*o2); c.arc(0, 0, 1, ang(o2), ang(o1)); c.close_path()

def draw(size):
    s = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size); c = cairo.Context(s)
    # Fundo arredondado; nos tamanhos pequenos o logo ocupa mais do quadro.
    rad = size * (0.2 if size > 24 else 0.16)
    c.new_path()
    for x, y, a in ((size-rad, rad, -90), (size-rad, size-rad, 0), (rad, size-rad, 90), (rad, rad, 180)):
        c.arc(x, y, rad, math.radians(a), math.radians(a+90))
    c.close_path(); c.set_source_rgb(*[v/255 for v in NAVY]); c.fill()
    k = size * (0.44 if size <= 24 else 0.42 if size <= 48 else 0.4)
    c.translate(size/2, size/2); c.scale(k, k)
    bold = {16: 1.35, 20: 1.25, 24: 1.2, 32: 1.1}.get(size, 1.0)
    c.set_source_rgb(*[v/255 for v in CYAN]); c.set_line_cap(cairo.LINE_CAP_ROUND); c.set_line_join(cairo.LINE_JOIN_ROUND)
    c.set_line_width(TRACE * bold)
    for line in (A, B, C):
        c.new_path(); c.move_to(*line[0]); [c.line_to(*p) for p in line[1:]]; c.stroke()
    for x, y in NODES: c.new_path(); c.arc(x, y, NODE_R * bold**.5, 0, 2*math.pi); c.fill()
    c.set_source_rgb(1, 1, 1); ring(c); c.fill()
    s.flush()
    return Image.frombuffer("RGBA", (size, size), bytes(s.get_data()), "raw", "BGRA", s.get_stride(), 1).copy()

def unpremultiply(im):
    px = im.load()
    for y in range(im.height):
        for x in range(im.width):
            r, g, b, a = px[x, y]
            if 0 < a < 255: px[x, y] = tuple(min(255, round(v*255/a)) for v in (r, g, b)) + (a,)
    return im

def bmp(im):
    w, h = im.size; raw = im.tobytes("raw", "BGRA")
    rows = b"".join(raw[(h-1-y)*w*4:(h-y)*w*4] for y in range(h)); mask = ((w+31)//32)*4*h
    return struct.pack("<IiiHHIIiiII", 40, w, h*2, 1, 32, 0, len(rows)+mask, 0, 0, 0, 0) + rows + b"\0"*mask

def svg_geometry(n=100, m=2):
    """O desenho em coordenadas de um quadro n x n, para o SVG e para o XAML."""
    k = n/2 - m; f = lambda p: f"{n/2 + p[0]*k:.2f},{n/2 + p[1]*k:.2f}"
    o1, i1 = uv(-GAP, math.sqrt(1-GAP**2)), uv(-GAP, math.sqrt(RI**2-GAP**2))
    o2, i2 = uv(GAP, math.sqrt(1-GAP**2)), uv(GAP, math.sqrt(RI**2-GAP**2))
    r = f"M{f(o1)} L{f(i1)} A{RI*k:.2f},{RI*k:.2f} 0 1 0 {f(i2)} L{f(o2)} A{k:.2f},{k:.2f} 0 1 1 {f(o1)} Z"
    t = " ".join("M" + " L".join(f(p) for p in l) for l in (A, B, C))
    return r, t, [f(p) for p in NODES], NODE_R*k, TRACE*k

if __name__ == "__main__":
    assets = sys.argv[1]
    sizes = (16, 20, 24, 32, 40, 48, 64, 128, 256)
    imgs = {s: unpremultiply(draw(s)) for s in sizes}
    data = []
    for s in sizes:
        b = io.BytesIO(); imgs[s].save(b, "PNG"); data.append((s, b.getvalue() if s == 256 else bmp(imgs[s])))
    head = struct.pack("<HHH", 0, 1, len(data)); body = b""; off = 6 + 16*len(data)
    for s, b in data:
        head += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(b), off + len(body)); body += b
    open(os.path.join(assets, "cmoptimizer.ico"), "wb").write(head + body)
    r, t, nodes, nr, w = svg_geometry()
    hexa = lambda c: "#%02X%02X%02X" % c
    with open(os.path.join(assets, "compuword.svg"), "w", encoding="utf-8") as o:
        o.write(f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><path d="{t}" fill="none" stroke="{hexa(CYAN)}" stroke-width="{w:.2f}" stroke-linecap="round" stroke-linejoin="round"/>')
        for p in nodes: x, y = p.split(","); o.write(f'<circle cx="{x}" cy="{y}" r="{nr:.2f}" fill="{hexa(CYAN)}"/>')
        o.write(f'<path d="{r}" fill="#FFFFFF"/></svg>\n')
    print("anel:", r); print("trilhas:", t, "espessura %.2f" % w); print("nós:", nodes, "raio %.2f" % nr)
    if len(sys.argv) > 2:
        W = sum(sizes) + 14*len(sizes) + 14
        sheet = Image.new("RGBA", (W, 560), (243, 243, 243, 255)); sheet.paste((32, 32, 32, 255), (0, 280, W, 560))
        for y in (12, 292):
            x = 14
            for s in reversed(sizes): sheet.alpha_composite(imgs[s], (x, y)); x += s + 14
        sheet.save(sys.argv[2])
