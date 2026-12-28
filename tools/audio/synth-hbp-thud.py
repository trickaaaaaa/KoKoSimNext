#!/usr/bin/env python3
"""死球の「当たった鈍い音」を合成する（自作・素材は使わない。issue #3306）。

使い方: python3 tools/audio/synth-hbp-thud.py <出力フォルダ>
  → hit_body_01.wav（体・背中や腕）／hit_leg_01.wav（足）。決定論（固定シード）。
"""
import sys
import wave

import numpy as np

SR = 44100


def thud(kind):
    rng = np.random.default_rng(7)
    n = int(SR * 0.42)
    t = np.arange(n) / SR
    f0, f1, dec = {'soft': (150, 62, 17), 'leg': (230, 95, 26)}[kind]
    f = f1 + (f0 - f1) * np.exp(-t * 45)
    body = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * dec)
    noise = rng.standard_normal(n)
    k = 60 if kind == 'soft' else 26           # 高い音を削る（布と肉の鈍さ）
    lp = np.convolve(noise, np.ones(k) / k, 'same')
    slap = lp / np.abs(lp).max() * np.exp(-t * 55)
    click = rng.standard_normal(n) * np.exp(-t * 900) * (0.12 if kind == 'soft' else 0.3)
    x = 0.95 * body + 0.75 * slap + click
    x[:40] *= np.linspace(0, 1, 40)
    x = np.tanh(x * 1.5)
    return x / np.abs(x).max() * 0.9


def save(path, x):
    with wave.open(path, 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((x * 32767).astype('<i2').tobytes())


if __name__ == '__main__':
    out = sys.argv[1]
    save(out + '/hit_body_01.wav', thud('soft'))
    save(out + '/hit_leg_01.wav', thud('leg'))
    print('ok')
