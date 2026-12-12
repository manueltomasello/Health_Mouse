"""Reference simulation v2 (mirrors TremorSuppressionFilter.cs v2)."""
import math
from tremor_sim import OnePole, min_jerk


def smoothstep(e0, e1, x):
    u = min(1.0, max(0.0, (x - e0) / (e1 - e0)))
    return u * u * (3 - 2 * u)


class FilterV2:
    def __init__(self, stabilization=55, sensitivity=50, tremor_hz=5.0, adaptive=True,
                 dead_zone=1.2, max_cutoff=4.0, beta=0.012, precision_gain=0.45):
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
            for p, v in ((self.p1x, self.rx), (self.p1y, self.ry), (self.p2x, self.rx), (self.p2y, self.ry)): p.reset(v)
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
        # NEW 1: comb (one-period moving average) position: nulls the tremor exactly
        n = len(self.hist)
        mx = sum(h[1] for h in self.hist) / n; my = sum(h[2] for h in self.hist) / n
        w = smoothstep(self.hold_speed, 6 * self.release_speed, speed)   # 0 = aiming, 1 = reaching
        inx = mx + (self.rx - mx) * w; iny = my + (self.ry - my) * w
        fc = min(max(self.fc_min, self.fc_max), self.fc_min + self.beta * speed)
        fc = min(fc, 0.8 * self.tremor_hz)
        p1x = self.p1x.step(inx, fc, dt); p1y = self.p1y.step(iny, fc, dt)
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
        fx, fy = self.p2x.y, self.p2y.y
        # NEW 3: backlash (no back-and-forth) while aiming
        b = (0.6 + 0.08 * amp_px) * (1 - w)
        ex, ey = fx - self.bx, fy - self.by
        d = math.hypot(ex, ey)
        if d > b:
            k = (d - b) / d; self.bx += ex * k; self.by += ey * k
        # NEW 4: speed-dependent gain (slow = finer)
        g = self.gmin + (1 - self.gmin) * smoothstep(self.hold_speed, 8 * self.release_speed, speed)
        self.cx += (self.bx - self.last_tx) * g; self.cy += (self.by - self.last_ty) * g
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
