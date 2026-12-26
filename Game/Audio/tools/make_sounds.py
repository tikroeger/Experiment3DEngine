"""
Makes the files of Game/sounds and its list, bank.json, from the takes as they were generated (Game/sounds/raw, not in the repository).

    python3 -m venv v && v/bin/pip install numpy scipy soundfile && v/bin/python Game/Audio/tools/make_sounds.py

Every sound is kept to a band of its own, so that a fault is told from the healthy machine by pitch and not by timbre alone; the band is
in the table below and in the list. All come out equally loud to the ear (A-weighted); how loud each is in a machine is said in voices.json.
"""
import json, os, sys, datetime
import numpy as np, soundfile as sf
from scipy import signal

SR = 44100
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "sounds")
RAW = os.path.join(OUT, "raw")
BEAT_LEVEL, LOOP_LEVEL, PEAK = -20.0, -26.0, 0.80  # dB of the loudest 50 ms; dB of the whole; highest sample

def db(v): return 10 * np.log10(np.maximum(v, 1e-14))

def aweight(x):
    X = np.fft.rfft(x); f2 = np.fft.rfftfreq(len(x), 1 / SR) ** 2
    return np.fft.irfft(X * 12194**2 * f2 * f2 / ((f2 + 20.6**2) * np.sqrt((f2 + 107.7**2) * (f2 + 737.9**2)) * (f2 + 12194**2) + 1e-9) * 1.2589, len(x))

def smooth(x, ms, around=False):
    n = max(1, int(SR * ms / 1000)); k = np.ones(n) / n
    if not around: return np.convolve(x, k, "same")
    return np.convolve(np.concatenate([x[-n:], x, x[:n]]), k, "same")[n:-n]

def load(gid):
    """A take; `id#2` is the second loudest of the single cracks in it."""
    gid, _, which = gid.partition("#")
    x, r = sf.read(os.path.join(RAW, gid + ".mp3"), always_2d=True)
    assert r == SR
    x = x.mean(1)
    if not which: return x
    e = smooth(band(x, 2500, None) ** 2, 5); at, _ = signal.find_peaks(e, distance=int(0.25 * SR))
    k = at[np.argsort(-e[at])[int(which) - 1]]; return x[max(0, k - 900):k + 6000]

def band(x, low, high):
    """Two gentle slopes, 24 dB an octave."""
    if low: x = signal.sosfiltfilt(signal.butter(2, low, "high", fs=SR, output="sos"), x)
    if high: x = signal.sosfiltfilt(signal.butter(2, high, "low", fs=SR, output="sos"), x)
    return x

def pitch(x, by):
    """Higher and shorter by a factor."""
    if by == 1: return x
    n = int(round(100 * by)); return signal.resample_poly(x, 100, n)

def cut(x, length, fade_in, fade_out, below=14, start=None):
    """From where it begins in earnest, so that a beat is on time, to where it has died away or is long enough."""
    e = smooth(x * x, 4)
    if start is None: a = max(0, int(np.argmax(e > e.max() * 10 ** (-below / 10))) - int(0.002 * SR))
    else: a = int(start * SR)
    x = x[a:a + int(length * SR)].copy()
    e = smooth(x * x, 10); last = np.where(e > e.max() * 10 ** -4.5)[0][-1]
    x = x[:last + 1]
    i, o = min(len(x), int(fade_in * SR)), min(len(x), int(fade_out * SR))
    x[:i] *= np.linspace(0, 1, i); x[-o:] *= np.cos(np.linspace(0, np.pi / 2, o)) ** 2
    return x

def around(x, over=0.6, tonal=False):
    """Lays the end over the beginning, so that the loop has no seam. A tone is first shifted until both halves swing together."""
    f = int(over * SR); shift = 0
    if tonal:
        head = x[:f]; best = -9
        for s in range(0, int(0.02 * SR), 2):
            tail = x[len(x) - f - s:len(x) - s]; c = np.dot(head, tail) / np.sqrt(np.dot(head, head) * np.dot(tail, tail))
            if c > best: best, shift = c, s
    end = len(x) - shift; t = np.linspace(0, np.pi / 2, f); y = x[f:end].copy()
    if tonal: w = np.sin(t) ** 2; y[-f:] = x[end - f:end] * (1 - w) + x[:f] * w
    else: y[-f:] = x[end - f:end] * np.cos(t) + x[:f] * np.sin(t)
    return y

def level(x, how, ms=250):
    """Evens a loop out; how = 0 leaves it, 1 makes it dead level."""
    if how == 0: return x
    e = smooth(x * x, ms, True); return x * (np.sqrt((x * x).mean()) / np.sqrt(e + (x * x).mean() * 1e-3)) ** how

def drive(x, by):
    """Overtones for deep sounds: a small loudspeaker plays nothing below some 150 Hz, but the ear makes the tone up from what is above it."""
    if by == 0: return x
    x = x / np.abs(x).max(); return np.tanh(x * by) / np.tanh(by)

def squash(x, over):
    """Presses single loud cracks down to so many times the usual level, so that they do not decide how loud the whole may be."""
    if over == 0: return x
    top = over * np.sqrt(np.median(smooth(x * x, 50, True))); return top * np.tanh(x / top)

def finish(x, loop):
    a = aweight(x) ** 2
    loud = db(a.mean()) if loop else db(smooth(np.concatenate([a, np.zeros(2205)]), 50).max())
    x = x * 10 ** (((LOOP_LEVEL if loop else BEAT_LEVEL) - loud) / 20)
    top = np.abs(x).max(); short = 0.0
    if top > PEAK:
        # Rounds single peaks off by up to 6 dB; what is still too high goes down as a whole.
        g = max(PEAK / top, 0.5); y = x * 1.0; m = np.abs(y) > PEAK * 0.6
        lim = PEAK * 0.6 + PEAK * 0.4 * np.tanh((np.abs(y) - PEAK * 0.6) / (PEAK * 0.4)); y[m] = np.sign(y[m]) * lim[m]
        if top > 2 * PEAK: y = x * PEAK / top; short = 20 * np.log10(PEAK / top)
        x = y
    return x, short

# name: (what it is for the list, metres it carries, kind, band in Hz, takes, how)
B, L = "beat", "loop"
TABLE = {
    "pump_puff": ("Exhaust of the old pump", 40, B, (300, 2500), "1Gvlj8EUxuyIinr1NpqZ q7LXLh5GMSRNh6TPUSG3 R4kXAjbzFpMON9Ue2m8E", dict(length=0.45, fade_out=0.25)),
    "pump_thump": ("Water pushed into the pipe", 40, B, (45, 420), "mCNQZyQD6Nbs1XsHQdmA C00V6JfYIIMD3bhFayyI lKfpQbj22GJNhiU0RmFV", dict(length=0.40, fade_out=0.2, drive=3.0, pitch=1.25)),
    "pump_clack": ("Valve plate falling on its seat", 30, B, (900, 5000), "0v7ZbQgtNy7Yq7F76k6X XDIPHzesJwQwKyRuJrxa R9PfbSLg6UCGE8X2QyU6 fLfh6XWaMwyWEuFnsLs7", dict(length=0.22, fade_out=0.1)),
    "pump_rattle": ("Valve plate chattering without water", 40, B, (2200, 7000), "NQvZEgIB9vBx99MScDBX gaUbTXFLJUc8ZSNXsRgx GQdCTPKAqedwgyX0KCn1 yKkJhZ0grNWlCU5N0f0V", dict(length=0.30, fade_out=0.1, pitch=1.5)),
    "pump_suck": ("Air and a little water drawn through the pipe", 40, B, (350, 950), "qCOxahqsGOcYPcQ5zBMP tRn3CV3r2VRDhdGuYeLx eEndP0vngT4TYR6Ikz2i 25Qb5wYZ3JxTOldf1EYG", dict(length=0.42, fade_in=0.004, fade_out=0.15, below=3, pitch=1.2)),
    "pump_groan": ("Iron groaning against the pressure", 45, B, (110, 480), "9XH8x4uidOYCVMWYI8UY N0neI1wtVdZdNrpv2zgW H2fCnHf1FTkN5l0daVtk 1EtMXeLS2QmNo9FyAXKO", dict(length=1.1, fade_in=0.004, fade_out=0.4, below=9)),
    "engine_puff": ("Exhaust of the engine", 60, B, (80, 1100), "SRMIaMKcFuHIOjJZEHjK sMuwcZFw6jEAxq8udL3B Cu9Kn9Dmztnm572mV9nE CzRIG6p6QPffElzIat2Z", dict(length=0.42, fade_out=0.28, below=8)),
    "engine_slide": ("Crosshead on its slide", 25, B, (120, 800), "TGwBOYHcSNOSqwDAr0W5 VsrW90xW6LxqkqbFumb2 85VcB5ineUrFZrD8IA32", dict(length=0.35, fade_in=0.004, fade_out=0.15, below=8)),
    "engine_wheel": ("Flywheel moving the air", 35, L, (90, 700), "3OmY6gVcGWmIr239Av1w", dict(level=0.7)),
    "bearing_chirp": ("Dry bearing, once in a turn", 50, B, (2400, 6000), "nyA6c6DTbN3WP36O9m1Z gir5KSEpUNCT3gNNv93d qmFNgGot6bdk6dYBljKl", dict(length=0.20, fade_out=0.08, pitch=1.35)),
    "bearing_squeal": ("Dry bearing, without a pause", 60, L, (2400, 6000), "8zpGwdhfQhh0rWd4RhXu", dict(level=0.9, pitch=1.35)),
    "engine_knock": ("Loose big end at the dead centres", 60, B, (900, 2300), "SbEVlTqj5Tw3qy5JuP77 qaIGqcrq6i5iVFCj7Gfn 6x0ZjgX2We9xUswnyIJU l1Qyry7FQb5aNULqJhnF", dict(length=0.24, fade_out=0.1)),
    "engine_slug": ("Water in the cylinder", 60, B, (45, 260), "Dt9zkA3zq4APBdU85SrV nnwU73TZKmmqYEliHtIh WkcAzd0D558w1toJbFnf MP52kuG2lSli9ZG9uDk3", dict(length=0.45, fade_out=0.2, drive=2.0)),
    "belt_tick": ("Joint of the belt running over the pulley", 25, B, (500, 1500), "ltBAaVYvQXsGq3N8m1X6 HmRTQB8zDFaLqyokq3x5", dict(length=0.10, fade_out=0.05)),
    "belt_slap": ("Loose belt slapping", 45, B, (400, 1500), "5uZzEPvrVQs4qk0wg7PX HmRTQB8zDFaLqyokq3x5 CS4mF6IL1R2cOiwwqc21 ltBAaVYvQXsGq3N8m1X6", dict(length=0.22, fade_out=0.1)),
    "belt_rub": ("Belt slipping on the pulley", 45, L, (500, 1500), "QFbP6kwMjFunTFpwIpRk", dict(level=1, ms=120)),
    "hiss_thin": ("Steam through a pinhole", 35, L, (6500, 15000), "RsmrrgpN3q5n8mT9XEkf", dict(level=0.7)),
    "hiss_broad": ("Steam through an open joint", 60, L, (1800, 12000), "2gOAjugkAuQtnufuSi33", dict()),
    "fire_steady": ("Fire with the right air", 40, L, (70, 450), "bm78wYZNqzRt6JUNZSvn", dict(level=0.6)),
    "fire_lazy": ("Fire short of air", 35, L, (55, 210), "vA1OTDBCq36zSepyFXhR", dict(level=0.3, pitch=1.4, squash=4)),
    "fire_howl": ("Fire with far too much air", 45, L, (420, 800), "Uxyq31ip4wpWAZiD7s0Z", dict(level=0.7, pitch=1.4, tonal=True)),
    "boiler_simmer": ("Water boiling quietly", 30, L, (100, 700), "pqBJYiMarbgT8cJHcafq", dict(level=0.7)),
    "boiler_crackle": ("Hot plates with too little water over them", 45, B, (2800, 10000), "YM1zDSvP7WP3vnLMbTMd#1 YM1zDSvP7WP3vnLMbTMd#2 0l5LFQOHzTE4VIqAnljD#1 0l5LFQOHzTE4VIqAnljD#2 rcNJlVbiMt36NBJOthGh#1 rcNJlVbiMt36NBJOthGh#2", dict(length=0.10, fade_out=0.06)),
    "boiler_creak": ("Plates near what they stand", 60, B, (180, 1000), "c4U6K0gFNSizJ7t0guEz aNLmb7Clu7DfwurLRR9F GIN5dKJtDRfxAkMAZFy5 XBtfcIEoYQJMsdxEAeIu", dict(length=1.1, fade_in=0.004, fade_out=0.3, below=10)),
    "valve_pop": ("Safety valve opening", 90, B, (300, 12000), "vrvDcVVKdFZ5FxiNI6Eg 2HQrm7025mOKSeyuKTgf AOe7saamv7qNyY3rRY5i", dict(length=0.8, fade_out=0.4)),
    "valve_blow": ("Safety valve blowing", 90, L, (300, 12000), "bmOIyQuC2AF5gBIicjRw", dict(level=0.5)),
    "valve_shut": ("Safety valve shutting", 60, B, (250, 9000), "Tf8BA3rRgtF5uRuN6MJi uH7AwLCas0mzlhmFwKFJ R3WWCWpGO367Dhne8BSl", dict(length=0.35, fade_out=0.15, below=6)),
    "whistle": ("Steam whistle", 120, L, (400, 7000), "WcWlmJl8A5bHVgjOXP8A", dict(level=0.8, tonal=True)),
    "dynamo_hum": ("Dynamo", 35, L, (90, 1800), "DYMdD95ZHpgmHNQZVutm", dict(level=0.8, pitch=0.8)),
    # The overlap is so long that the beat of the looms goes on over the seam.
    "looms": ("Looms behind a thick wall", 45, L, (80, 900), "THqcse4U4FeKT63fjo03", dict(level=0.3, over=0.631)),
    "thread_snap": ("Threads breaking one after another", 60, B, (450, 3000), "dV29sD2L5gJz8cCIOike jnXTTyqfZfFNCOSjn6be 969j67XHckNl1a9Hza1e", dict(length=0.75, fade_out=0.25)),
    # Without what is above and below it sounds as if it came through the wall.
    "ui_cheer": ("The hands cheer in the next hall", 0, B, (250, 2500), "Z7F3ZWHspmkRQfhx9W2t PYkLeIYMdorAUmiOa7nF LvgbEzpA42Kz41uaZb76", dict(length=6.5, fade_in=0.15, fade_out=1.8, below=20)),
    "ui_click": ("Small brass switch", 0, B, (900, 9000), "w2wm54p94h4VZ2T05FLu yXV5MbdLzClDp68WwY8m O9FNLI9zWWENTQpQHneX", dict(length=0.12, fade_out=0.06)),
    "ui_coin": ("Bell of the till", 0, B, (1000, 12000), "mQjJz6gpNYgDbHcdn6R3 5kdyfeWXTp6qLpzl2Mxi", dict(length=0.9, fade_out=0.5)),
    "ui_warning": ("Alarm bell", 0, B, (700, 9000), "2p7jn9qebyuSHhrWGXFe kvPGWJ6ofs4ZgRIRRshE", dict(length=1.5, fade_in=0.003, fade_out=0.8)),
    "boiler_house": ("The room itself", 0, L, (50, 2500), "HmncaWjgwhvtJUkWaaEy", dict(level=0.4, over=1.5)),
}
# Beats that come faster than one can tell apart: eight a second, for a loop that follows the speed from there on.
ROLLS = {"engine_puff_roll": ("engine_puff", 0.17), "engine_knock_roll": ("engine_knock", 0.12)}
ROLL_RATE = 8
# A loop that comes to a stand or gets going, for whatever has a loop of its own while it runs: its beat becomes slower, as when a belt is thrown
# off, and not only softer. name: (of which loop, what it is, seconds, pace at the beginning and at the end, start in the loop for each take)
RUNS = {"looms_stop": ("looms", "Looms running down behind a wall", 4.5, (1, 0.22), (2.0, 9.0, 17.0)),
        "looms_start": ("looms", "Looms getting going behind a wall", 3.5, (0.25, 1), (5.0, 13.0, 21.0))}

def write(name, x):
    path = os.path.join(OUT, name + ".ogg")
    sf.write(path, x, SR, format="OGG", subtype="VORBIS", compression_level=0.6)

def main():
    book = json.load(open(os.path.join(RAW, "book.txt")))
    sounds, made = {}, {}
    for name, (about, reach, kind, (low, high), takes, how) in TABLE.items():
        files, how = [], dict(how); made[name] = []
        by, dr, lev, ms = how.pop("pitch", 1), how.pop("drive", 0), how.pop("level", 0), how.pop("ms", 250)
        sq = how.pop("squash", 0)
        tonal, over = how.pop("tonal", False), how.pop("over", 0.6)
        for i, gid in enumerate(takes.split()):
            x = drive(pitch(load(gid), by), dr)
            if kind == L:
                # The filter runs twice around, so that it has no beginning at the seam.
                x = around(x, over, tonal); n = len(x); x = band(np.tile(x, 3), low, high)[n:2 * n]; x = squash(level(x, lev, ms), sq)
            else: x = cut(band(x, low, high), how.get("length"), how.get("fade_in", 0.002), how.get("fade_out"), how.get("below", 14))
            x, short = finish(x, kind == L); made[name].append(x)
            file = name if kind == L else f"{name}_{i + 1}"
            write(file, x); files.append(file + ".ogg")
            if short: print(f"{file}: {short:.1f} dB quieter than the others, for its peaks")
        g = book[takes.split()[0].partition("#")[0]]
        sounds[name] = dict(about=about, takes=files, loop=kind == L, reach=reach, band=[low, high], seconds=round(max(len(x) for x in made[name]) / SR, 2),
            origin=dict(maker="ElevenLabs eleven_text_to_sound_v3", prompt=g["prompt"], ids=takes.split(), date=datetime.datetime.fromtimestamp(g["at"] / 1000, datetime.timezone.utc).strftime("%Y-%m-%d")))
    for name, (of, length) in ROLLS.items():
        step = SR // ROLL_RATE; n = 16; y = np.zeros(step * n)
        for k in range(n):
            x = made[of][(k * 3) % len(made[of])][:int(length * SR)].copy(); o = int(0.05 * SR); x[-o:] *= np.linspace(1, 0, o)
            y[(k * step + np.arange(len(x))) % len(y)] += x * (1 - 0.12 * (k * 5 % 4) / 3)
        y, _ = finish(y, True); write(name, y)
        s = sounds[of]; sounds[name] = dict(about=s["about"] + ", eight a second", takes=[name + ".ogg"], loop=True, reach=s["reach"], band=s["band"], seconds=n / ROLL_RATE, rate=ROLL_RATE, origin=dict(maker="made from " + of))
    for name, (of, about, length, (first, last), starts) in RUNS.items():
        s, files = sounds[of], []; n = int(length * SR); t = np.linspace(0, 1, n); loop = made[of][0]
        for i, start in enumerate(starts):
            at = start * SR + np.cumsum(first + (last - first) * t)
            x = band(np.interp(at % len(loop), np.arange(len(loop) + 1), np.append(loop, loop[0])), *s["band"])
            # Slow, it falls below what is let through and what a small loudspeaker plays: so it keeps its strength until it nearly stands, and the loop takes over where it runs.
            x *= np.minimum(1, (t if last > first else 1 - t) / 0.35) * np.minimum(1, (1 - t if last > first else t) / (0.3 if last > first else 0.02))
            x, _ = finish(x, False); write(f"{name}_{i + 1}", x); files.append(f"{name}_{i + 1}.ogg")
        sounds[name] = dict(about=about, takes=files, loop=False, reach=s["reach"], band=s["band"], seconds=length, origin=dict(maker="made from " + of))
    lines = [f'    {json.dumps(k)}: {json.dumps(v, ensure_ascii=False)}' for k, v in sounds.items()]
    with open(os.path.join(OUT, "bank.json"), "w", encoding="utf8") as f:
        f.write('{\n  "about": "Written by Game/Audio/tools/make_sounds.py. The files themselves are not in the repository: the terms they were made under do not allow it.",\n  "sounds": {\n' + ",\n".join(lines) + "\n  }\n}\n")
    size = sum(os.path.getsize(os.path.join(OUT, f)) for f in os.listdir(OUT) if f.endswith(".ogg"))
    print(f"{len(sounds)} sounds, {size / 1024:.0f} KB")

if __name__ == "__main__": main()
