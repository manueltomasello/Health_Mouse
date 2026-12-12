# Mouse Stabilizer - tremor and dyskinesia filter for mouse input on Windows
# Copyright (C) 2026 Manuel Tomasello
#
# This program is free software: you can redistribute it and/or modify
# it under the terms of the GNU General Public License as published by
# the Free Software Foundation, either version 3 of the License, or
# (at your option) any later version.
#
# This program is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU General Public License for more details.
#
# You should have received a copy of the GNU General Public License
# along with this program.  If not, see <https://www.gnu.org/licenses/>.
#
# SPDX-License-Identifier: GPL-3.0-or-later

"""Simulazione a ciclo chiuso: un utente virtuale insegue bersagli guardando il cursore,
mentre discinesia coreica (e opzionalmente tremore) si sommano al movimento della mano."""
import math
import numpy as np


class ChoreaGenerator:
    """Movimenti coreici: rumore filtrato passa-banda 0,5-3 Hz, irregolare, con episodi più forti."""
    def __init__(self, rms, rng, dt):
        self.rms = rms; self.rng = rng; self.dt = dt
        self.s = np.zeros((2, 4))   # 2 assi x 4 poli
        self.gain_env = 1.0
        # calibrazione della scala: rumore bianco -> passa-banda
        self.scale = None

    def _bp(self, axis, x):
        # passa-banda: due poli passa-alto 0,5 Hz + due passa-basso 2,5 Hz
        dt = self.dt
        def lp(i, inp, fc):
            tau = 1 / (2 * math.pi * fc); a = dt / (dt + tau)
            self.s[axis, i] += a * (inp - self.s[axis, i]); return self.s[axis, i]
        l1 = lp(0, x, 2.5); l2 = lp(1, l1, 2.5)
        h1 = l2 - lp(2, l2, 0.5); h2 = h1 - lp(3, h1, 0.5)
        return h2

    def step(self):
        if self.rms <= 0: return 0.0, 0.0
        # episodi: inviluppo che vaga lentamente tra 0,3x e 1,7x
        self.gain_env = min(1.7, max(0.3, self.gain_env + self.rng.normal(0, 0.02)))
        x = self._bp(0, self.rng.normal(0, 1)); y = self._bp(1, self.rng.normal(0, 1))
        k = 1.0 / 0.0921   # normalizzazione: rumore passa-banda con RMS 1 (vedi calibrate())
        return self.rms * self.gain_env * x * k, self.rms * self.gain_env * y * k


def calibrate():
    rng = np.random.default_rng(0); g = ChoreaGenerator(1.0, rng, 0.004)
    xs = [g._bp(0, rng.normal(0, 1)) for _ in range(200000)]
    return np.std(xs[5000:])


def run(filter_factory, chorea_rms=30, tremor_amp=0, seconds=60, seed=1, target_radius=10, dwell=0.3,
        record=False):
    rng = np.random.default_rng(seed)
    dt = 0.004
    f = filter_factory() if filter_factory else None
    chorea = ChoreaGenerator(chorea_rms, rng, dt)
    hand = np.zeros(2); hand_v = np.zeros(2)
    raw_prev = np.zeros(2)
    cursor_hist = []           # per il ritardo percettivo
    cursor = np.zeros(2)
    delay = int(0.15 / dt)
    target = None; acquired = 0; inside_since = None; t_target = 0.0; times = []
    ph = 0.0
    rec = []
    screen = 1500

    def new_target():
        ang = rng.uniform(0, 2 * math.pi); dist = rng.uniform(150, 450)
        p = cursor + dist * np.array([math.cos(ang), math.sin(ang)])
        return np.clip(p, -screen, screen)

    target = new_target()
    for i in range(int(seconds / dt)):
        t = i * dt
        cursor_hist.append(cursor.copy())
        seen = cursor_hist[-delay] if len(cursor_hist) > delay else cursor_hist[0]
        err = target - seen
        # l'utente muove la mano per ridurre l'errore visto; satura e ha dinamica muscolare
        want = 4.0 * err
        sp = np.linalg.norm(want)
        if sp > 900: want *= 900 / sp
        hand_v += (want - hand_v) * (dt / (dt + 0.06))
        hand += hand_v * dt + rng.normal(0, 0.05, 2)
        cx, cy = chorea.step()
        ph += 2 * math.pi * 5.0 * dt
        tr = tremor_amp * math.sin(ph)
        phys = hand + np.array([cx + tr, cy + 0.5 * tr])
        d = np.round(phys - raw_prev); raw_prev += d
        if f is None:
            cursor = cursor + d
        else:
            f.push(d[0], d[1], t)
            o = f.update(t)
            if not hasattr(f, '_origin'):
                f._origin = cursor - np.array([o[0], o[1]])
            cursor = f._origin + np.array([o[0], o[1]])
        cursor = np.clip(cursor, -screen, screen)
        inside = np.linalg.norm(cursor - target) <= target_radius
        if inside:
            if inside_since is None: inside_since = t
            if t - inside_since >= dwell:
                acquired += 1; times.append(t - t_target); t_target = t
                target = new_target(); inside_since = None
        else:
            inside_since = None
        if record: rec.append((t, *phys, *cursor, *target))
    res = dict(bersagli=acquired, tempo_medio=round(float(np.mean(times)), 2) if times else None)
    if record: res['rec'] = np.array(rec)
    return res


if __name__ == "__main__":
    print("scala", calibrate())
