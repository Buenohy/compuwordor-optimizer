"""
Desenha as imagens do instalador a partir do logo da Compuword:
  instalador/lateral.bmp   painel das telas de início e fim (o dobro do tamanho, para telas de alta resolução)
  instalador/topo.bmp      ícone no canto das outras telas

Uso: python gerar_imagens_instalador.py <pasta instalador> <pasta Assets>
"""
import math, os, sys
import cairocffi as cairo
from PIL import Image, ImageDraw, ImageFont
from gerar_icone import A, B, C, CYAN, NAVY, NODES, NODE_R, TRACE, draw, ring, unpremultiply

def painel(largura, altura, fonte):
    s = cairo.ImageSurface(cairo.FORMAT_RGB24, largura, altura); c = cairo.Context(s)
    c.set_source_rgb(*[v/255 for v in NAVY]); c.paint()
    # Embaixo, as mesmas trilhas do logo, ampliadas e discretas, saindo pela borda.
    c.save(); c.translate(largura * .60, altura * .80); c.scale(largura * .62, largura * .62)
    c.set_line_cap(cairo.LINE_CAP_ROUND); c.set_line_join(cairo.LINE_JOIN_ROUND); c.set_line_width(TRACE)
    c.set_source_rgb(20/255, 44/255, 68/255)
    for linha in (A, B, C):
        x, y = linha[-1]; c.new_path(); c.move_to(*linha[0]); [c.line_to(*p) for p in linha[1:]]; c.line_to(x - 2.4, y + 2.4); c.stroke()
    for x, y in NODES: c.new_path(); c.arc(x, y, NODE_R, 0, 2*math.pi); c.fill()
    c.restore()
    k = largura * .27; cx, cy = largura * .5, altura * .235
    c.save(); c.translate(cx, cy); c.scale(k, k)
    c.set_line_cap(cairo.LINE_CAP_ROUND); c.set_line_join(cairo.LINE_JOIN_ROUND); c.set_line_width(TRACE)
    c.set_source_rgb(*[v/255 for v in CYAN])
    for linha in (A, B, C): c.new_path(); c.move_to(*linha[0]); [c.line_to(*p) for p in linha[1:]]; c.stroke()
    for x, y in NODES: c.new_path(); c.arc(x, y, NODE_R, 0, 2*math.pi); c.fill()
    c.set_source_rgb(1, 1, 1); ring(c); c.fill(); c.restore(); s.flush()
    im = Image.frombuffer("RGB", (largura, altura), bytes(s.get_data()), "raw", "BGRX", s.get_stride(), 1).copy()
    d = ImageDraw.Draw(im); f = ImageFont.truetype(fonte, int(largura * .085))  # nome maior: fonte menor para caber na largura
    d.text((cx, cy + k * 1.62), "Compuword Optimizer", font=f, fill=(238, 245, 251), anchor="mm")
    return im

if __name__ == "__main__":
    pasta, assets = sys.argv[1:3]
    painel(328, 628, os.path.join(assets, "Fonts", "BarlowSemiCondensed-SemiBold.ttf")).save(os.path.join(pasta, "lateral.bmp"))
    topo = Image.new("RGB", (300, 114), "white"); icone = unpremultiply(draw(80)); topo.paste(icone, (204, 17), icone)
    topo.save(os.path.join(pasta, "topo.bmp"))
