#!/usr/bin/env python3
"""Desenha os logótipos do pacote MSIX (windows/package/Assets) a partir do desenho do ícone da app.

    python3 windows/tools/make-store-assets.py

O ícone da app Android (mipmap ic_launcher) só existe a 96 px, e a Store pede tamanhos até 620 px.
O desenho é simples, por isso é refeito aqui em vetor: fundo verde, um O branco e a linha amarela
do fora de jogo, nas mesmas posições. Só usa a biblioteca padrão do Python.
"""

import os
import struct
import sys
import zlib

GREEN = (16, 48, 32)
WHITE = (255, 255, 255)
YELLOW = (250, 204, 21)
SAMPLES = 4  # amostras por eixo em cada pixel, para as bordas ficarem suaves

# As medidas do ícone de 96 px.
O_CX, O_CY, O_RX, O_RY, O_STROKE = 35.5, 49.0, 14.6, 15.6, 4.6
LINE_X0, LINE_X1 = 65.0, 68.0


def shade(u, v, plated):
    """A cor num ponto do quadrado de 96 por 96, ou None fora do desenho (sem fundo)."""
    if LINE_X0 <= u < LINE_X1:
        return YELLOW
    dx, dy = (u - O_CX), (v - O_CY)
    outer = (dx / O_RX) ** 2 + (dy / O_RY) ** 2
    inner = (dx / (O_RX - O_STROKE)) ** 2 + (dy / (O_RY - O_STROKE)) ** 2
    if outer <= 1 and inner >= 1:
        return WHITE
    return GREEN if plated else None


def render(width, height, plated=True):
    """O desenho com a altura da imagem, ao centro. Numa imagem larga, o fundo enche o resto."""
    scale = height / 96
    left = (width - height) / 2
    rows = []
    for y in range(height):
        row = bytearray()
        for x in range(width):
            r = g = b = a = 0
            for sy in range(SAMPLES):
                for sx in range(SAMPLES):
                    u = (x + (sx + 0.5) / SAMPLES - left) / scale
                    v = (y + (sy + 0.5) / SAMPLES) / scale
                    color = shade(u, v, plated) if 0 <= u < 96 else (GREEN if plated else None)
                    if color is not None:
                        r += color[0]
                        g += color[1]
                        b += color[2]
                        a += 255
            n = SAMPLES * SAMPLES
            covered = a // 255
            if covered:
                row += bytes((r // covered, g // covered, b // covered, a // n))
            else:
                row += bytes(4)
        rows.append(bytes(row))
    return rows


def write_png(path, width, height, rows):
    raw = b"".join(b"\x00" + row for row in rows)

    def chunk(kind, data):
        body = kind + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def main():
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "package", "Assets")
    os.makedirs(out, exist_ok=True)
    images = []
    for scale in (100, 200):
        k = scale / 100
        images += [
            (f"Square44x44Logo.scale-{scale}.png", round(44 * k), round(44 * k), True),
            (f"Square150x150Logo.scale-{scale}.png", round(150 * k), round(150 * k), True),
            (f"Wide310x150Logo.scale-{scale}.png", round(310 * k), round(150 * k), True),
            (f"StoreLogo.scale-{scale}.png", round(50 * k), round(50 * k), True),
        ]
    # Os ícones da barra de tarefas e do menu Iniciar. "unplated" é a versão sem o quadrado de fundo
    # que o Windows usa na barra de tarefas; aqui leva o fundo na mesma, para o O branco se ver
    # em temas claros.
    for size in (16, 24, 32, 48, 256):
        images.append((f"Square44x44Logo.targetsize-{size}.png", size, size, True))
        images.append((f"Square44x44Logo.targetsize-{size}_altform-unplated.png", size, size, True))
    for name, width, height, plated in images:
        write_png(os.path.join(out, name), width, height, render(width, height, plated))
        print(name, f"{width}x{height}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
