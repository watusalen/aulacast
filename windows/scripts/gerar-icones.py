#!/usr/bin/env python3
"""Gera os ícones do app de Windows (logos do MSIX e o .ico do executável) a partir de código.

Mesmo desenho de scripts/gerar-icone.swift (o ícone do Mac): fundo azul em degradê, cantos
arredondados e o símbolo da página do participante (um ponto com duas ondas de transmissão).
Gerado no build, nunca versionado, como no Mac.

Uso: python gerar-icones.py <pasta de saída>     (precisa do Pillow: pip install pillow)
"""
import os
import sys

from PIL import Image, ImageDraw

AMOSTRA = 4  # desenha 4x maior e reduz, para bordas suaves


def bezier(p0, p1, p2, p3, passos=48):
    pontos = []
    for i in range(passos + 1):
        t = i / passos
        a = (1 - t) ** 3
        b = 3 * (1 - t) ** 2 * t
        c = 3 * (1 - t) * t ** 2
        d = t ** 3
        pontos.append((a * p0[0] + b * p1[0] + c * p2[0] + d * p3[0],
                       a * p0[1] + b * p1[1] + c * p2[1] + d * p3[1]))
    return pontos


def desenhar(largura, altura=None, margem_relativa=0.0, canto_relativo=0.2237, fundo=True):
    """Ícone em `largura` x `altura` px. O símbolo fica centrado; com `altura` maior que a
    largura (ou o contrário), o fundo ocupa tudo e o símbolo usa o lado menor."""
    altura = altura or largura
    W, H = largura * AMOSTRA, altura * AMOSTRA
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    lado = min(W, H)
    margem = lado * margem_relativa
    x0, y0, x1, y1 = margem, margem, W - margem, H - margem
    corpo_l = min(x1 - x0, y1 - y0)

    if fundo:
        # Degradê de cima (claro) para baixo (escuro), como o NSGradient de ângulo -90 do Mac.
        grad = Image.new("RGBA", (W, H))
        topo, base = (10, 140, 255), (0, 92, 219)
        gd = ImageDraw.Draw(grad)
        for y in range(H):
            t = y / max(1, H - 1)
            gd.line([(0, y), (W, y)], fill=tuple(round(topo[i] + (base[i] - topo[i]) * t) for i in range(3)) + (255,))
        mascara = Image.new("L", (W, H), 0)
        ImageDraw.Draw(mascara).rounded_rectangle([x0, y0, x1 - 1, y1 - 1], radius=corpo_l * canto_relativo, fill=255)
        img.paste(grad, (0, 0), mascara)

    # Símbolo no sistema 24x24 do SVG (y para baixo): círculo e duas ondas.
    onda1 = bezier((16.2, 24 - 7.8), (18.5, 24 - 10.1), (18.5, 24 - 13.9), (16.2, 24 - 16.3))
    onda2 = bezier((19.1, 24 - 4.9), (23.0, 24 - 8.8), (23.0, 24 - 15.2), (19.1, 24 - 19.1))
    CONTROLES = {id(onda1): [(18.5, 24 - 10.1), (18.5, 24 - 13.9)], id(onda2): [(23.0, 24 - 8.8), (23.0, 24 - 15.2)]}
    xs = [p[0] for p in onda1 + onda2] + [10, 14]
    ys = [p[1] for p in onda1 + onda2] + [10, 14]
    lim = (min(xs) - 1, min(ys) - 1, max(xs) + 1, max(ys) + 1)
    alvo_l = corpo_l * 0.60
    escala = min(alvo_l / (lim[2] - lim[0]), alvo_l / (lim[3] - lim[1]))
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    mx, my = (lim[0] + lim[2]) / 2, (lim[1] + lim[3]) / 2

    def t(p):
        return (cx + (p[0] - mx) * escala, cy + (p[1] - my) * escala)

    d = ImageDraw.Draw(img)
    branco = (255, 255, 255, 255)
    traco = 2 * escala
    for onda in (onda1, onda2):
        # Traço de ponta redonda: carimba discos ao longo da curva (a linha grossa do Pillow serrilha).
        pts = [t(p) for p in bezier(*[onda[0], *CONTROLES[id(onda)], onda[-1]], passos=400)]
        for p in pts:
            d.ellipse([p[0] - traco / 2, p[1] - traco / 2, p[0] + traco / 2, p[1] + traco / 2], fill=branco)
    c = t((12, 12))
    r = 2 * escala + traco / 2  # o círculo do Mac é preenchido e contornado
    d.ellipse([c[0] - r, c[1] - r, c[0] + r, c[1] + r], fill=branco)

    return img.resize((largura, altura), Image.LANCZOS)


def main():
    saida = sys.argv[1] if len(sys.argv) > 1 else "icones"
    os.makedirs(saida, exist_ok=True)
    # Logos que o Package.appxmanifest pede (escala 100 e 200).
    logos = {
        "Square44x44Logo.png": (44, 44), "Square44x44Logo.scale-200.png": (88, 88),
        "Square44x44Logo.targetsize-24_altform-unplated.png": (24, 24),
        "Square150x150Logo.png": (150, 150), "Square150x150Logo.scale-200.png": (300, 300),
        "Wide310x150Logo.png": (310, 150), "Wide310x150Logo.scale-200.png": (620, 300),
        "StoreLogo.png": (50, 50), "StoreLogo.scale-200.png": (100, 100),
        "SplashScreen.png": (620, 300), "SplashScreen.scale-200.png": (1240, 600),
    }
    for nome, (w, h) in logos.items():
        desenhar(w, h).save(os.path.join(saida, nome))
    icone = desenhar(256)
    icone.save(os.path.join(saida, "AulaCast.ico"), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    icone.save(os.path.join(saida, "AulaCast-256.png"))
    print(f"ícones gerados em {saida}")


if __name__ == "__main__":
    main()
