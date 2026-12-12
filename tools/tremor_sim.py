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

"""Reference simulation of the TremorSuppressionFilter (mirrors the C# implementation)."""
import math
import numpy as np


class OnePole:
    def __init__(self):
        self.y = None

    def reset(self, v=None):
        self.y = v

    def step(self, x, fc, dt):
        if self.y is None:
            self.y = x
            return x
        tau = 1.0 / (2 * math.pi * fc)
        a = dt / (dt + tau)
        self.y += a * (x - self.y)
        return self.y


class Filter:
    def __init__(self, stabilization=55, sensitivity=50, tremor_hz=5.0, adaptive=True,
                 hold_radius=1.2, max_cutoff=4.0, beta=0.012):
        s = stabilization / 100.0
        self.fc_min = 3.0 - 2.4 * s           # 3.0 Hz .. 0.6 Hz
        self.fc_max = max_cutoff
        self.beta = beta                      # Hz per px/s
        sens = sensitivity / 100.0
        self.hold_speed = 15 + 45 * sens      # px/s
        self.release_speed = self.hold_speed * 1.8
        self.hold_radius = hold_radius + 1.5 * sens
        self.tremor_hz = tremor_hz
        self.adaptive = adaptive
        self.reset()

    def reset(self):
        self.rx = self.ry = 0.0
        self.hist = []  # (t, rx, ry)
        self.vx = OnePole(); self.vy = OnePole(); self.vx.reset(0.0); self.vy.reset(0.0)
        self.p1x = OnePole(); self.p1y = OnePole()
        self.p2x = OnePole(); self.p2y = OnePole()
        self.hold = False
        self.anchor = (0.0, 0.0)
        self.last_t = None
        self.freeze_until = -1
        # tremor estimator
        self.res_lp = OnePole()
        self.sign = 0
        self.crossings = []
        self.amp = 0.0; self.ampx = 0.0; self.ampy = 0.0

    def push(self, dx, dy, t):
        if t < self.freeze_until:
            return
        self.rx += dx; self.ry += dy

    def update(self, t):
        if self.last_t is None:
            self.last_t = t
            self.hist.append((t, self.rx, self.ry))
            self.p1x.reset(self.rx); self.p1y.reset(self.ry)
            self.p2x.reset(self.rx); self.p2y.reset(self.ry)
            return self.rx, self.ry, 0.0, self.fc_min, False
        dt = max(1e-4, min(0.05, t - self.last_t)); self.last_t = t
        self.hist.append((t, self.rx, self.ry))
        T = 1.0 / self.tremor_hz
        while len(self.hist) > 2 and self.hist[1][0] <= t - T:
            self.hist.pop(0)
        t0, x0, y0 = self.hist[0]
        span = max(t - t0, dt)
        # comb (moving-average velocity over one tremor period) -> tremor-proof intent velocity
        vx = self.vx.step((self.rx - x0) / span, 2.5, dt)
        vy = self.vy.step((self.ry - y0) / span, 2.5, dt)
        speed = math.hypot(vx, vy)
        fc = min(max(self.fc_min, self.fc_max), self.fc_min + self.beta * speed)
        fc = min(fc, 0.8 * self.tremor_hz)
        p1x = self.p1x.step(self.rx, fc, dt); p1y = self.p1y.step(self.ry, fc, dt)

        # hold / release
        if self.hold:
            moved = math.hypot(p1x - self.anchor[0], p1y - self.anchor[1])
            if speed > self.release_speed or moved > self.hold_radius:
                self.hold = False
        else:
            if speed < self.hold_speed and math.hypot(p1x - self.p2x.y, p1y - self.p2y.y) < 0.5:
                self.hold = True
                self.anchor = (self.p2x.y, self.p2y.y)
        if t < self.freeze_until:
            pass
        elif not self.hold:
            self.p2x.step(p1x, fc, dt); self.p2y.step(p1y, fc, dt)

        # tremor frequency estimate: zero crossings of residual on dominant axis
        rx_, ry_ = self.rx - p1x, self.ry - p1y
        k = dt / (dt + 0.5)
        self.ampx += (abs(rx_) - self.ampx) * k
        self.ampy += (abs(ry_) - self.ampy) * k
        res, self.amp = (rx_, self.ampx) if self.ampx >= self.ampy else (ry_, self.ampy)
        thr = max(0.5, self.amp * 0.5)
        s = 1 if res > thr else (-1 if res < -thr else 0)
        if s != 0 and s != self.sign:
            if self.sign != 0:
                self.crossings.append(t)
            self.sign = s
        self.crossings = [c for c in self.crossings if c > t - 2.0]
        if self.adaptive and len(self.crossings) >= 6:
            f = (len(self.crossings) - 1) / (2 * (self.crossings[-1] - self.crossings[0]))
            if 3.0 <= f <= 9.0:
                self.tremor_hz += (f - self.tremor_hz) * (dt / (dt + 1.0))
        return self.p2x.y, self.p2y.y, speed, fc, self.hold


def min_jerk(t, t0, dur, dist):
    if t <= t0: return 0.0
    if t >= t0 + dur: return dist
    u = (t - t0) / dur
    return dist * (10 * u**3 - 15 * u**4 + 6 * u**5)


def run(rate=125, tremor_amp=8.0, tremor_hz=5.0, start_hz=None, **kw):
    f = Filter(tremor_hz=start_hz or tremor_hz, **kw)
    dt = 1.0 / rate
    n = int(6.0 * rate)
    rng = np.random.default_rng(1)
    phase = 0.0
    prev = (0.0, 0.0)
    out = []
    for i in range(n):
        t = i * dt
        # tremor freq drifts a bit
        fhz = tremor_hz + 0.4 * math.sin(2 * math.pi * 0.2 * t)
        phase += 2 * math.pi * fhz * dt
        tx = tremor_amp * math.sin(phase)
        ty = 0.5 * tremor_amp * math.sin(phase + 1.1)
        vx = min_jerk(t, 1.5, 0.6, 400) + min_jerk(t, 3.5, 1.5, 40)  # fast reach then slow fine adjustment
        vy = min_jerk(t, 1.5, 0.6, -150)
        x = vx + tx + rng.normal(0, 0.3); y = vy + ty + rng.normal(0, 0.3)
        dx, dy = round(x - prev[0]), round(y - prev[1])  # integer mouse counts
        prev = (prev[0] + dx, prev[1] + dy)
        f.push(dx, dy, t)
        hold_hz = f.tremor_hz
        ox, oy, sp, fc, hold = f.update(t)
        out.append((t, prev[0], prev[1], vx, vy, ox, oy, sp, fc, hold, f.tremor_hz))
    return np.array(out, dtype=float)


def metrics(a):
    t, rx, ry, vx, vy, ox, oy = a[:, 0], a[:, 1], a[:, 2], a[:, 3], a[:, 4], a[:, 5], a[:, 6]
    still = (t > 0.8) & (t < 1.5)
    raw_jit = np.ptp(rx[still]); out_jit = np.ptp(ox[still])
    # onset: first time output moved 10px beyond pre-reach mean
    base = ox[still].mean()
    onset = t[(t > 1.5) & (ox - base > 10)][0] - 1.5
    reach = t[(t > 1.5) & (np.abs(ox - 400) < 8)][0] - 1.5
    end = (t > 5.3)
    return dict(raw_ptp=raw_jit, out_ptp=out_jit, onset_ms=onset * 1000, reach_ms=reach * 1000,
                end_err=abs(ox[end].mean() - 440), out_ptp_end=np.ptp(ox[end]), f_est=a[-1, 10])


if __name__ == "__main__":
    for rate in (125, 1000):
        for amp in (3, 8, 15):
            for hz in (4.0, 6.0):
                m = metrics(run(rate=rate, tremor_amp=amp, tremor_hz=hz))
                print(rate, amp, hz, {k: round(v, 1) for k, v in m.items()})
