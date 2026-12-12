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

"""v3: BMFLC adaptive tremor canceller in front of the v2 pipeline (mirrors C# v3)."""
import math
from tremor_sim import OnePole
from tremor_sim_v2 import FilterV2


class HighPass2:
    """2nd-order high-pass = input - two cascaded one-pole low-pass."""
    def __init__(self):
        self.a = OnePole(); self.b = OnePole()

    def reset(self, v):
        self.a.reset(v); self.b.reset(v)

    def step(self, x, fc, dt):
        return x - self.b.step(self.a.step(x, fc, dt), fc, dt)


class Bmflc:
    """Band-limited Multiple Fourier Linear Combiner (Veluvolu & Ang). One per axis."""
    def __init__(self, f_lo=3.0, f_hi=13.0, step=0.25, mu=0.008, leak=4.0):
        self.freqs = [f_lo + i * step for i in range(int(round((f_hi - f_lo) / step)) + 1)]
        self.leak = leak
        self.mu = mu
        self.reset()

    def reset(self):
        n = len(self.freqs)
        self.ph = [0.0] * n; self.ws = [0.0] * n; self.wc = [0.0] * n

    def step(self, s, dt, adapt=1.0):
        est = 0.0
        sins = []; coss = []
        for k, f in enumerate(self.freqs):
            self.ph[k] = (self.ph[k] + 2 * math.pi * f * dt) % (2 * math.pi)
            sk, ck = math.sin(self.ph[k]), math.cos(self.ph[k])
            sins.append(sk); coss.append(ck)
            est += self.ws[k] * sk + self.wc[k] * ck
        e = s - est
        g = 2 * self.mu * (dt / 0.004) * adapt * e   # indipendente dalla frequenza di campionamento
        decay = 1 - self.leak * (1 - adapt) * dt   # sospeso → la stima sfuma (non resta "vecchia")
        for k in range(len(self.freqs)):
            self.ws[k] = self.ws[k] * decay + g * sins[k]; self.wc[k] = self.wc[k] * decay + g * coss[k]
        return est

    def dominant(self):
        p = [self.ws[k] ** 2 + self.wc[k] ** 2 for k in range(len(self.freqs))]
        tot = sum(p)
        if tot <= 1e-9: return None, 0.0
        return sum(f * q for f, q in zip(self.freqs, p)) / tot, math.sqrt(tot)


class FilterV3:
    def __init__(self, hp_hz=2.0, hp_order=2, mu=0.004, f_hi=9.0, leak=4.0, gate_on=20.0, gate_full=80.0, **kw):
        self.inner = FilterV2(**kw)
        self.hp_hz = hp_hz; self.hp_order = hp_order
        self.bx = Bmflc(mu=mu, f_hi=f_hi, leak=leak); self.by = Bmflc(mu=mu, f_hi=f_hi, leak=leak)
        self.hpx = [HighPass2() for _ in range(hp_order // 2)]
        self.hpy = [HighPass2() for _ in range(hp_order // 2)]
        self.lpx = [OnePole() for _ in range(4)]; self.lpy = [OnePole() for _ in range(4)]
        self.prev_lp = None
        self.gate_on = gate_on; self.gate_full = gate_full
        self.rx = self.ry = 0.0
        self.last_t = None
        self.vol_speed = 0.0

    def push(self, dx, dy, t):
        if t < self.inner.freeze_until: return
        self.rx += dx; self.ry += dy

    def update(self, t):
        if self.last_t is None:
            self.last_t = t
            for h in self.hpx: h.reset(self.rx)
            for h in self.hpy: h.reset(self.ry)
            for p in self.lpx: p.reset(self.rx)
            for p in self.lpy: p.reset(self.ry)
            self.prev_lp = (self.rx, self.ry)
            self.inner.rx, self.inner.ry = self.rx, self.ry
            return self.inner.update(t)
        dt = max(1e-4, min(0.05, t - self.last_t)); self.last_t = t
        sx = self._hp(self.hpx, self.rx, dt); sy = self._hp(self.hpy, self.ry, dt)
        # tremor-proof voluntary speed: derivative of 4th-order 1 Hz low-pass
        lx = self.rx; ly = self.ry
        for p in self.lpx: lx = p.step(lx, 1.0, dt)
        for p in self.lpy: ly = p.step(ly, 1.0, dt)
        self.vol_speed = math.hypot(lx - self.prev_lp[0], ly - self.prev_lp[1]) / dt
        self.prev_lp = (lx, ly)
        u = min(1.0, max(0.0, (self.vol_speed - self.gate_on) / (self.gate_full - self.gate_on)))
        adapt = 1 - u * u * (3 - 2 * u)
        tx = self.bx.step(sx, dt, adapt); ty = self.by.step(sy, dt, adapt)
        self.inner.rx = self.rx - tx; self.inner.ry = self.ry - ty
        # frequenza del tremore dai pesi del cancellatore (asse con più potenza)
        fx, ax = self.bx.dominant(); fy, ay = self.by.dominant()
        f, amp = (fx, ax) if ax >= ay else (fy, ay)
        k = dt / (dt + 0.5)
        self.amp_s = getattr(self, 'amp_s', 0.0) + (amp - getattr(self, 'amp_s', 0.0)) * k
        inn = self.inner
        if f is not None and amp > 1.0 and adapt > 0.5:
            inn.tremor_hz += (min(9.0, max(3.0, f)) - inn.tremor_hz) * (dt / (dt + 1.0))
        inn.adaptive = False   # la stima interna (sul residuo) è disattivata
        inn.tremor_hz_fixed = True
        return inn.update(t)

    def _hp(self, stages, x, dt):
        for h in stages:
            x = h.step(x, self.hp_hz, dt)
        return x

    @property
    def tremor_hz(self):
        return self.inner.tremor_hz
