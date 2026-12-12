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
