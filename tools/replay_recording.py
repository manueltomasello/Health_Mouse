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

"""Ripassa una registrazione reale (CSV t_ms,dx,dy dell'app) attraverso il filtro e mostra il risultato.

Uso:  python replay_recording.py registrazione_YYYYMMDD_HHMMSS.csv [--severo]
Richiede: numpy, matplotlib (pip install numpy matplotlib)
Il filtro è la versione Python di riferimento (tremor_sim_v3.py), identica al C#.
"""
import csv
import sys
import numpy as np
import matplotlib.pyplot as plt
from tremor_sim_v3 import FilterV3


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return
    path = sys.argv[1]
    severe = "--severo" in sys.argv
    rows = []
    with open(path, newline="") as fh:
        for r in csv.DictReader(fh):
            rows.append((int(r["t_ms"]) / 1000.0, float(r["dx"]), float(r["dy"])))
    if not rows:
        print("File vuoto")
        return

    t0 = rows[0][0]
    # stesse impostazioni predefinite dell'app (anti-discinesia attivo)
    f = FilterV3(fourth_order=severe, dysk=True, dysk_tau=0.3, dysk_gmin=0.3, dysk_c0=0.7, dysk_c1=0.95)
    rx = ry = 0.0
    out = []
    # il filtro gira a 250 Hz come nell'app; gli eventi del mouse vengono consegnati quando arrivano
    i = 0
    t = 0.0
    end = rows[-1][0] - t0
    while t <= end:
        while i < len(rows) and rows[i][0] - t0 <= t:
            f.push(rows[i][1], rows[i][2], rows[i][0] - t0)
            rx += rows[i][1]; ry += rows[i][2]
            i += 1
        ox, oy, speed, fc, hold = f.update(t)
        out.append((t, rx, ry, ox, oy, f.tremor_hz))
        t += 0.004
    a = np.array(out)

    print(f"Durata {end:.1f} s, eventi {len(rows)}, frequenza tremore stimata finale {a[-1, 5]:.1f} Hz")
    fig, ax = plt.subplots(2, 1, figsize=(12, 7), sharex=True)
    for k, name in ((0, "X"), (1, "Y")):
        ax[k].plot(a[:, 0], a[:, 1 + k], color="#b5bac2", lw=1, label="Mano (grezzo)")
        ax[k].plot(a[:, 0], a[:, 3 + k], color="#1a73e8", lw=2, label="Cursore filtrato")
        ax[k].set_ylabel(f"Posizione {name} (conteggi)")
        ax[k].legend(frameon=False, loc="upper left")
        ax[k].spines[["top", "right"]].set_visible(False)
    ax[1].set_xlabel("Tempo (s)")
    ax[0].set_title(f"{path}  ·  modalità {'tremore severo' if severe else 'normale'}", loc="left")
    plt.tight_layout()
    png = path.rsplit(".", 1)[0] + "_filtrato.png"
    plt.savefig(png, dpi=120)
    print("Grafico salvato in", png)
    plt.show()


if __name__ == "__main__":
    main()
