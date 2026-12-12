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

import sys; sys.path.insert(0,'.')
import numpy as np, math
from tremor_sim import min_jerk
def severe(f, amp=50, rate=250, seed=1, dur=12):
    """Tremore severo: freq 3.5-7 Hz che vaga, ampiezza modulata, 2a armonica, assi accoppiati, scatti."""
    rng=np.random.default_rng(seed); dt=1/rate; ph=0; hz=4.8; a=amp; px=py=0; r=[]
    for i in range(int(dur*rate)):
        t=i*dt
        hz=min(7,max(3.5,hz+rng.normal(0,0.05))); a=min(1.6*amp,max(0.4*amp,a+rng.normal(0,amp*0.02)))
        ph+=2*math.pi*hz*dt+rng.normal(0,0.04)
        w=math.sin(ph)+0.3*math.sin(2*ph+0.7)
        jerk = 0.0
        ix=min_jerk(t,3,2.0,30)+min_jerk(t,6.5,0.7,400)+min_jerk(t,9,2.0,-25)
        iy=min_jerk(t,6.5,0.7,-150)
        x=ix+a*w+rng.normal(0,.5); y=iy+0.6*a*math.sin(ph+1.0+0.4*math.sin(0.5*t))
        dx,dy=round(x-px),round(y-py); px+=dx; py+=dy
        f.push(dx,dy,t); o=f.update(t); r.append((t,px,py,o[0],o[1],ix,iy))
    return np.array(r)
def metrics(a, gain_note=''):
    t=a[:,0]
    def rev(m):
        v=np.diff(a[m,3]); v=v[np.abs(v)>0.05]; return int(np.sum(np.diff(np.sign(v))!=0))
    st=(t>1)&(t<3)
    s1=(t>3)&(t<5.5); s3=(t>9)&(t<11.5)
    base=a[(t>6)&(t<6.5),3].mean(); ox=a[:,3]
    fin=a[(t>8)&(t<9),3].mean()
    onset=t[(t>6.5)&(np.abs(ox-base)>10)][0]-6.5
    arr=t[(t>6.5)&(np.abs(ox-fin)<0.05*abs(fin-base))][0]-6.5
    post=(t>7.6)&(t<9)
    return dict(fermo=round(float(max(np.ptp(a[st,3]),np.ptp(a[st,4]))),1),
                inv_lento=rev(s1)+rev(s3), ptp_dopo_reach=round(float(np.ptp(a[post,3])),1),
                corsa_lenta=round(float(a[(t>5.4)&(t<5.5),3].mean()-a[st,3].mean()),1),
                avvio=round(onset*1000), arrivo=round(arr*1000))
