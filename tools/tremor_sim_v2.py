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

"""Reference simulation v2 (mirrors TremorSuppressionFilter.cs v2)."""
import math
from tremor_sim import OnePole, min_jerk


def smoothstep(e0, e1, x):
    u = min(1.0, max(0.0, (x - e0) / (e1 - e0)))
    return u * u * (3 - 2 * u)


class FilterV2:
    def __init__(self, stabilization=55, sensitivity=50, tremor_hz=5.0, adaptive=True,
                 dead_zone=1.2, max_cutoff=4.0, beta=0.012, precision_gain=0.45, fourth_order=False,
                 dysk=False, dysk_tau=0.3, dysk_gmin=0.3, dysk_c0=0.7, dysk_c1=0.95, dysk_project=0.0):
        self.fourth = fourth_order
        self.dysk = dysk; self.dysk_tau = dysk_tau; self.dysk_gmin = dysk_gmin
        self.dysk_c0 = dysk_c0; self.dysk_c1 = dysk_c1; self.dysk_project = dysk_project
        self.mvx = self.mvy = 0.0; self.msp = 0.0; self.coherence = 1.0
        s = stabilization / 100.0
        self.fc_min = 3.0 - 2.4 * s
        self.fc_max = max_cutoff
        self.beta = beta
        sens = sensitivity / 100.0
        self.hold_speed = 15 + 45 * sens
        self.release_speed = self.hold_speed * 1.8
        self.dead_zone = dead_zone
        self.sens = sens
        self.tremor_hz = tremor_hz
        self.adaptive = adaptive
        self.gmin = precision_gain
        self.reset()

    def reset(self):
        self.rx = self.ry = 0.0
        self.hist = []
        self.vx = OnePole(); self.vy = OnePole(); self.vx.reset(0.0); self.vy.reset(0.0)
        self.p1x = OnePole(); self.p1y = OnePole(); self.p2x = OnePole(); self.p2y = OnePole()
        self.q1x = OnePole(); self.q1y = OnePole(); self.q2x = OnePole(); self.q2y = OnePole()
        self.hold = False; self.anchor = (0.0, 0.0)
        self.last_t = None; self.freeze_until = -1
        self.rbx = OnePole(); self.rby = OnePole(); self.rbx.reset(0.0); self.rby.reset(0.0)
        self.sign = 0; self.crossings = []; self.amp = self.ampx = self.ampy = 0.0
        self.cx = self.cy = 0.0          # cursor (after backlash + gain)
        self.bx = self.by = 0.0          # backlash follower on filtered position
        self.last_tx = self.last_ty = 0.0

    def push(self, dx, dy, t):
        if t < self.freeze_until: return
        self.rx += dx; self.ry += dy

    def update(self, t):
        if self.last_t is None:
            self.last_t = t; self.hist.append((t, self.rx, self.ry))
            for p, v in ((self.p1x, self.rx), (self.p1y, self.ry), (self.p2x, self.rx), (self.p2y, self.ry),
                         (self.q1x, self.rx), (self.q1y, self.ry), (self.q2x, self.rx), (self.q2y, self.ry)): p.reset(v)
            self.bx, self.by = self.rx, self.ry; self.cx, self.cy = self.rx, self.ry
            self.last_tx, self.last_ty = self.rx, self.ry
            return self.cx, self.cy, 0, self.fc_min, False
        dt = max(1e-4, min(0.05, t - self.last_t)); self.last_t = t
        self.hist.append((t, self.rx, self.ry))
        T = 1.0 / self.tremor_hz
        while len(self.hist) > 2 and self.hist[1][0] <= t - T: self.hist.pop(0)
        t0, x0, y0 = self.hist[0]
        span = max(t - t0, dt)
        vx = self.vx.step((self.rx - x0) / span, 2.5, dt)
        vy = self.vy.step((self.ry - y0) / span, 2.5, dt)
        speed = math.hypot(vx, vy)
        self.last_speed = speed
        # NEW 1: comb (one-period moving average) position: nulls the tremor exactly
        n = len(self.hist)
        mx = sum(h[1] for h in self.hist) / n; my = sum(h[2] for h in self.hist) / n
        w = smoothstep(self.hold_speed, 6 * self.release_speed, speed)   # 0 = aiming, 1 = reaching
        inx = mx + (self.rx - mx) * w; iny = my + (self.ry - my) * w
        fc = min(max(self.fc_min, self.fc_max), self.fc_min + self.beta * speed)
        fc = min(fc, 0.8 * self.tremor_hz)
        p1x = self.p1x.step(inx, fc, dt); p1y = self.p1y.step(iny, fc, dt)
        if self.fourth:
            p1x = self.q1x.step(p1x, fc, dt); p1y = self.q1y.step(p1y, fc, dt)
        # NEW 2: hold radius scales with measured tremor amplitude
        amp_px = self.amp * math.pi / 2
        radius = max(0.3, self.dead_zone) + 1.5 * self.sens + 0.15 * amp_px
        if self.hold:
            if speed > self.release_speed or math.hypot(p1x - self.anchor[0], p1y - self.anchor[1]) > radius:
                self.hold = False
        elif speed < self.hold_speed and math.hypot(p1x - self.p2x.y, p1y - self.p2y.y) < 0.5:
            self.hold = True; self.anchor = (self.p2x.y, self.p2y.y)
        frozen = t < self.freeze_until
        if not self.hold and not frozen:
            self.p2x.step(p1x, fc, dt); self.p2y.step(p1y, fc, dt)
            if self.fourth:
                self.q2x.step(self.p2x.y, fc, dt); self.q2y.step(self.p2y.y, fc, dt)
        fx, fy = (self.q2x.y, self.q2y.y) if self.fourth else (self.p2x.y, self.p2y.y)
        # NEW 3: backlash (no back-and-forth) while aiming
        b = (0.6 + 0.08 * amp_px) * (1 - w)
        ex, ey = fx - self.bx, fy - self.by
        d = math.hypot(ex, ey)
        if d > b:
            k = (d - b) / d; self.bx += ex * k; self.by += ey * k
        # NEW 4: speed-dependent gain (slow = finer)
        g = self.gmin + (1 - self.gmin) * smoothstep(self.hold_speed, 8 * self.release_speed, speed)
        ddx = (self.bx - self.last_tx) * g; ddy = (self.by - self.last_ty) * g
        if self.dysk:
            # coerenza della direzione: |media dei vettori velocità| / media delle velocità
            k = dt / (dt + self.dysk_tau)
            self.mvx += (vx - self.mvx) * k; self.mvy += (vy - self.mvy) * k
            self.msp += (speed - self.msp) * k
            c = math.hypot(self.mvx, self.mvy) / max(self.msp, 1e-6)
            self.coherence = c
            gd = self.dysk_gmin + (1 - self.dysk_gmin) * smoothstep(self.dysk_c0, self.dysk_c1, c)
            if self.dysk_project > 0 and self.msp > 1e-6:
                # attenua la componente perpendicolare alla direzione media
                n = math.hypot(self.mvx, self.mvy)
                if n > 1e-6:
                    ux, uy = self.mvx / n, self.mvy / n
                    par = ddx * ux + ddy * uy
                    px_, py_ = ddx - par * ux, ddy - par * uy
                    keep = 1 - self.dysk_project
                    ddx = par * ux + keep * px_; ddy = par * uy + keep * py_
            ddx *= gd; ddy *= gd
        self.cx += ddx; self.cy += ddy
        self.last_tx, self.last_ty = self.bx, self.by
        # tremor estimate (same as v1)
        if speed > self.release_speed:
            # durante un movimento volontario il residuo contiene il ritardo del filtro: non stimare
            self.crossings = []; self.sign = 0
            return self.cx, self.cy, speed, fc, self.hold
        rx_, ry_ = self.rx - mx, self.ry - my
        # togli lo scarto lento (ritardo della media durante i movimenti lenti)
        rx_ -= self.rbx.step(rx_, 1.0, dt); ry_ -= self.rby.step(ry_, 1.0, dt)
        kk = dt / (dt + 0.5)
        self.ampx += (abs(rx_) - self.ampx) * kk; self.ampy += (abs(ry_) - self.ampy) * kk
        res, self.amp = (rx_, self.ampx) if self.ampx >= self.ampy else (ry_, self.ampy)
        thr = max(0.5, self.amp * 0.5)
        s = 1 if res > thr else (-1 if res < -thr else 0)
        if s != 0 and s != self.sign:
            if self.sign != 0: self.crossings.append(t)
            self.sign = s
        self.crossings = [c for c in self.crossings if c > t - 2.0]
        if self.adaptive and len(self.crossings) >= 6:
            f = (len(self.crossings) - 1) / (2 * (self.crossings[-1] - self.crossings[0]))
            if 3.0 <= f <= 9.0: self.tremor_hz += (f - self.tremor_hz) * (dt / (dt + 1.0))
        return self.cx, self.cy, speed, fc, self.hold
