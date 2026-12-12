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

public sealed class MotionSettings
{
    public bool Enabled { get; set; } = false;
    public double StabilizationPercent { get; set; } = 55;
    public double TremorSensitivityPercent { get; set; } = 50;
    public double PointerSpeedPercent { get; set; } = 100;
    public bool PrecisionMode { get; set; }
    public bool AdaptiveMode { get; set; } = true;
    public double DeadZonePixels { get; set; } = 1.2;
    public double TemporalAlpha { get; set; } = 0.38;
    public double DirectionPersistenceSeconds { get; set; } = 0.12;
    public double HysteresisRatio { get; set; } = 0.35;
    public double MaximumLatencyMilliseconds { get; set; } = 12;

    // --- Filtro anti-tremore (TremorSuppressionFilter) ---

    /// <summary>Frequenza del tremore di partenza (Hz). Parkinson a riposo tipicamente 4-6 Hz.</summary>
    public double TremorFrequencyHz { get; set; } = 5.0;

    /// <summary>Frequenza di taglio massima durante i movimenti veloci (Hz).</summary>
    public double MaxCutoffHz { get; set; } = 4.0;

    /// <summary>Cancellatore adattivo del tremore (BMFLC) prima del filtro. Consigliato sempre attivo.</summary>
    public bool TremorCancellerEnabled { get; set; } = true;

    /// <summary>
    /// Modalità tremore severo: filtro del 4° ordine. Più stabile con tremori ampi (&gt; ~15 px),
    /// circa 50-90 ms di ritardo in più all'avvio dei movimenti. La calibrazione la attiva da sola.
    /// </summary>
    public bool SevereTremorMode { get; set; } = false;

    /// <summary>
    /// Anti-discinesia: abbassa la velocità del cursore quando il movimento cambia direzione
    /// in modo incoerente (movimenti coreici da levodopa), lasciandola piena nei movimenti dritti.
    /// </summary>
    public bool DyskinesiaAssist { get; set; } = true;

    /// <summary>Guadagno minimo (%) applicato ai movimenti del tutto incoerenti.</summary>
    public double DyskinesiaMinGainPercent { get; set; } = 30;

    /// <summary>
    /// Guadagno nei movimenti lenti (precisione), in percentuale del movimento della mano.
    /// 100 = disattivato (sempre 1:1). Nei movimenti veloci il guadagno torna sempre al 100%.
    /// </summary>
    public double SlowMotionGainPercent { get; set; } = 45;

    /// <summary>Millisecondi in cui il cursore resta fermo dopo pressione/rilascio di un tasto.</summary>
    public double ClickFreezeMilliseconds { get; set; } = 150;

    /// <summary>
    /// Se true l'app blocca davvero il movimento fisico (hook WH_MOUSE_LL) e muove il cursore
    /// con la posizione filtrata. Se false resta in sola diagnostica.
    /// </summary>
    public bool InterceptPhysicalMovement { get; set; } = true;
}
