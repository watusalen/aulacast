#!/usr/bin/env python3
"""Gera, a partir das fontes variáveis de src/web-assets/fonts, as instâncias estáticas que o app de
Windows usa: o XAML não escolhe eixos de fonte variável (peso, tamanho óptico, preenchimento), e o
Mac usa os três (M3.swift). Cada instância vira uma família própria, de estilo Regular:

  AulaCast Texto 400 / 500 / 600   Google Sans Flex, wght 400/500/600, opsz 16
  AulaCast Icones                  Material Symbols Rounded, FILL 0, wght 400, opsz 24
  AulaCast Icones Cheios           o mesmo com FILL 1 (estado ativo, como no Mac)

Gerado no build (pasta obj), nunca versionado: a fonte de verdade continua sendo src/web-assets.
Uso: python gerar-fontes.py <pasta das fontes> <pasta de saída>   (precisa de: pip install fonttools)
"""
import os
import sys

from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

INSTANCIAS = [
    ("GoogleSansFlex-AulaCast.ttf", "AulaCast Texto 400", "AulaCastTexto400.ttf", {"wght": 400, "opsz": 16}),
    ("GoogleSansFlex-AulaCast.ttf", "AulaCast Texto 500", "AulaCastTexto500.ttf", {"wght": 500, "opsz": 16}),
    ("GoogleSansFlex-AulaCast.ttf", "AulaCast Texto 600", "AulaCastTexto600.ttf", {"wght": 600, "opsz": 16}),
    ("MaterialSymbolsRounded-AulaCast.ttf", "AulaCast Icones", "AulaCastIcones.ttf", {"FILL": 0, "wght": 400, "opsz": 24}),
    ("MaterialSymbolsRounded-AulaCast.ttf", "AulaCast Icones Cheios", "AulaCastIconesCheios.ttf", {"FILL": 1, "wght": 400, "opsz": 24}),
]


def renomear(fonte, familia):
    nomes = fonte["name"]
    postscript = familia.replace(" ", "") + "-Regular"
    for registro in list(nomes.names):
        if registro.nameID in (16, 17, 21, 22, 25):
            nomes.removeNames(nameID=registro.nameID)
    for plataforma, codificacao, idioma in ((3, 1, 0x409), (1, 0, 0)):
        nomes.setName(familia, 1, plataforma, codificacao, idioma)
        nomes.setName("Regular", 2, plataforma, codificacao, idioma)
        nomes.setName(familia + " Regular", 3, plataforma, codificacao, idioma)
        nomes.setName(familia, 4, plataforma, codificacao, idioma)
        nomes.setName(postscript, 6, plataforma, codificacao, idioma)
    fonte["OS/2"].usWeightClass = 400
    fonte["OS/2"].fsSelection = (fonte["OS/2"].fsSelection & ~0b1100001) | 0b1000000  # REGULAR
    fonte["head"].macStyle = 0


def main():
    origem, destino = sys.argv[1], sys.argv[2]
    os.makedirs(destino, exist_ok=True)
    for arquivo, familia, saida, eixos in INSTANCIAS:
        fonte = TTFont(os.path.join(origem, arquivo))
        estatica = instancer.instantiateVariableFont(fonte, eixos)
        renomear(estatica, familia)
        estatica.save(os.path.join(destino, saida))
        print("fonte:", saida)


if __name__ == "__main__":
    main()
