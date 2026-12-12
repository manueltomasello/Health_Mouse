// Mouse Stabilizer - tremor and dyskinesia filter for mouse input on Windows
// Copyright (C) 2026 Manuel Tomasello
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later

namespace MouseStabilizer.Core.Models;

/// <summary>
/// Uscita del filtro anti-tremore.
/// X/Y: posizione filtrata (px) relativa all'origine del filtro.
/// IntentSpeed: velocità volontaria stimata (px/s), già depurata dal tremore.
/// CutoffHz: frequenza di taglio applicata in questo istante.
/// TremorHz / TremorAmplitude: stima corrente di frequenza (Hz) e ampiezza (px) del tremore.
/// Coherence: coerenza della direzione del movimento (1 = dritto, 0 = erratico/discinesia).
/// </summary>
public readonly record struct TremorFilterOutput(
    double X,
    double Y,
    double IntentSpeed,
    double CutoffHz,
    double TremorHz,
    double TremorAmplitude,
    FilterState State,
    double Coherence = 1)
{
    /// <summary>Valore mostrato come "soglia" nella UI esistente.</summary>
    public double HoldThresholdHint() => CutoffHz;
}
