"""Foley, barridos, señal y ambiente originales. Solo Python estándar, sin muestras externas."""

import argparse
import random
import sys
import wave
from array import array
from math import cos, exp, log10, sin, sqrt, tau
from pathlib import Path

RATE = 48000


class Band:
    """Ruido coloreado por diferencia de dos filtros de un polo."""

    def __init__(self):
        self.a = self.b = 0

    def step(self, x, low, high):
        self.a += low * (x - self.a)
        self.b += high * (x - self.b)
        return self.b - self.a


def pulse(t, start, attack, decay):
    t -= start
    return 0 if t <= 0 else (1 - exp(-t / attack)) * exp(-t / decay)


def step_and_paper(key, frames, rng):
    grain = Band()
    folds = [(rng.uniform(.08, .6), rng.uniform(.04, .18)) for _ in range(27)]
    for i in range(frames):
        t = i / RATE
        noise = rng.uniform(-1, 1)
        if key == "paso-madera":
            # Talón, punta y roce. La madera vibra en varios modos de decaimiento distinto.
            contact = pulse(t, .026, .001, .027) + .41 * pulse(t, .126, .002, .034)
            resonances = 0
            for hz, weight, decay in [(94, .74, .068), (173, .39, .073), (429, .22, .049), (718, .10, .028)]:
                envelope = pulse(t, .027, .002, decay) + .47 * pulse(t, .127, .003, decay)
                resonances += envelope * weight * sin(tau * hz * t)
            yield (resonances + grain.step(noise, .012, .42) * (contact + .26 * pulse(t, .128, .022, .101)),)
        else:
            curl = .09 * pulse(t, .018, .02, .16) + .4 * pulse(t, .202, .073, .125)
            release = .28 * pulse(t, .545, .007, .038)
            crinkle = sum(level * pulse(t, at, .0006, .009) for at, level in folds if at < t < at + .085)
            yield (grain.step(noise, .105, .61 + .21 * sin(tau * t * 2)) * (curl + release + crinkle),)


def air(key, frames, rng):
    rising = key == "aire-ascenso"
    stream, edge = Band(), Band()
    for i in range(frames):
        t, u = i / RATE, i / (frames - 1)
        sweep = u if rising else 1 - u
        pan = .18 + .64 * sweep
        flux = stream.step(rng.uniform(-1, 1), .005 + .052 * sweep**3, .045 + .456 * sweep**3)
        side = .24 * edge.step(rng.uniform(-1, 1), .051, .36)
        start, delta = (95, 391) if rising else (379, -302)
        core = .036 * sin(tau * t * (start + .5 * delta * u))
        passing = sin(tau * u / 2) ** 2 * (.2 + sweep)
        yield (passing * sqrt(1 - pan) * (flux + core - side), passing * sqrt(pan) * (flux + core + side))


def bell(frames):
    for i in range(frames):
        t = i / RATE
        note = 0
        for start, hz, level in [(.015, 587.33, .85), (.164, 880, .72)]:
            note += level * pulse(t, start, .009, .108) * sin(tau * hz * (t - start))
            note += .15 * pulse(t, start, .005, .049) * sin(tau * hz * 2.03 * (t - start))
        yield (note,)


def rain(frames, rng):
    bed, left, right = Band(), Band(), Band()
    drops = [[0.] * frames, [0.] * frames]
    for _ in range(185):
        start = rng.randrange(frames)
        pan = rng.random()
        hz, volume = rng.uniform(660, 3200), rng.uniform(.021, .24)
        for i in range(min(frames - start, 2700)):
            t = i / RATE
            ring = volume * pulse(t, 0, .001, .008) * sin(tau * hz * t * (1 + 3.1 * t))
            drops[0][start+i] += sqrt(1-pan) * ring
            drops[1][start+i] += sqrt(pan) * ring
    for i in range(frames):
        shared = .5 * bed.step(rng.uniform(-1, 1), .006, .17)
        yield tuple(shared + .36 * band.step(rng.uniform(-1, 1), .09, .64) + drops[c][i]
                    for c, band in enumerate((left, right)))


SOUNDS = [
    ("paso-madera", .58, -10),
    ("hoja-papel", .74, -12),
    ("aire-ascenso", .85, -11),
    ("aire-descenso", .76, -11),
    ("aviso-claro", .80, -15),
    ("lluvia-leve", 4.2, -18),
]


def synthesize(key, seconds, peak_db):
    rng = random.Random(key)
    frames = round(seconds * RATE)
    if key == "aviso-claro":
        source = bell(frames)
    elif key == "lluvia-leve":
        source = rain(frames, rng)
    elif key.startswith("aire-"):
        source = air(key, frames, rng)
    else:
        source = step_and_paper(key, frames, rng)
    samples = list(source)
    channels = len(samples[0])
    # Ventana de coseno en ambos extremos y eliminación del desplazamiento de continua por canal.
    fade = round((.18 if key == "lluvia-leve" else .015) * RATE)
    weights = [.5 - .5 * cos(tau * .5 * min(1, i / fade, (frames - 1 - i) / fade)) for i in range(frames)]
    offset = [sum(s[c] * w for s, w in zip(samples, weights)) / sum(weights) for c in range(channels)]
    values = [(x - offset[c]) * w for sample, w in zip(samples, weights) for c, x in enumerate(sample)]
    scale = 32768 * 10 ** (peak_db / 20) / max(map(abs, values))
    pcm = array("h", (round(x * scale) for x in values))
    peak = max(map(abs, pcm)) / 32768
    rms = sqrt(sum(x*x for x in pcm) / len(pcm)) / 32768
    if not 0 < rms < peak < .5 or any(pcm[:channels]) or any(pcm[-channels:]):
        raise ValueError(f"Señal fuera de rango en {key}")
    print(f"{key:16} {seconds:4.2f} s  {channels} ch   pico {20*log10(peak):5.1f} dBFS   RMS {20*log10(rms):5.1f} dBFS")
    return pcm, channels


def write(path, samples, channels):
    path.parent.mkdir(parents=True, exist_ok=True)
    with wave.open(str(path), "wb") as wav:
        wav.setparams((channels, 2, RATE, 0, "NONE", "not compressed"))
        if sys.byteorder != "little":
            samples.byteswap()
        wav.writeframes(samples.tobytes())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destino", type=Path, help="Carpeta para los seis WAV")
    parser.add_argument("--muestra", type=Path, help="WAV estéreo opcional con todos los sonidos, separados por 0,25 s")
    args = parser.parse_args()
    preview = array("h")
    for key, seconds, peak in SOUNDS:
        pcm, channels = synthesize(key, seconds, peak)
        if args.muestra:
            if preview:
                preview.extend([0] * (RATE // 2))
            preview.extend(pcm if channels == 2 else (x for sample in pcm for x in (sample, sample)))
        write(args.destino / f"{key}.wav", pcm, channels)
    if args.muestra:
        write(args.muestra, preview, 2)


if __name__ == "__main__":
    main()
