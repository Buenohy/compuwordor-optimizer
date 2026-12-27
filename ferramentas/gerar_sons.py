"""Gera os sons do app: notas curtas com ataque macio, em WAV mono de 16 bits."""
import math, struct, sys, wave, os
RATE = 22050
def note(freq, ms, volume=.28, start=0):
    n = int(RATE * ms / 1000); out = []
    for i in range(n):
        t = i / RATE
        env = min(1, i / (RATE * .004)) * math.exp(-t * 1000 / (ms * .42))
        out.append((start + i, volume * env * (math.sin(2 * math.pi * freq * t) + .22 * math.sin(4 * math.pi * freq * t) + .06 * math.sin(6 * math.pi * freq * t))))
    return out
def save(path, notes):
    size = max(i for n in notes for i, _ in n) + 1; mix = [0.0] * size
    for n in notes:
        for i, v in n: mix[i] += v
    fade = int(RATE * .01)
    for k in range(fade): mix[-1 - k] *= k / fade
    with wave.open(path, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE)
        w.writeframes(b"".join(struct.pack("<h", int(max(-1, min(1, v)) * 32767)) for v in mix))
at = lambda ms: int(RATE * ms / 1000)
out = sys.argv[1]
save(os.path.join(out, "feito.wav"), [note(659.3, 170), note(987.8, 320, start=at(85))])
save(os.path.join(out, "aviso.wav"), [note(587.3, 190), note(587.3, 260, start=at(170))])
save(os.path.join(out, "jogo.wav"), [note(440, 130), note(659.3, 140, start=at(75)), note(880, 300, start=at(150))])
save(os.path.join(out, "fim.wav"), [note(880, 130), note(659.3, 140, start=at(75)), note(440, 300, start=at(150))])
