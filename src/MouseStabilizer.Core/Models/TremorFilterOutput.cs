namespace MouseStabilizer.Core.Models;

/// <summary>
/// Uscita del filtro anti-tremore.
/// X/Y: posizione filtrata (px) relativa all'origine del filtro.
/// IntentSpeed: velocità volontaria stimata (px/s), già depurata dal tremore.
/// CutoffHz: frequenza di taglio applicata in questo istante.
/// TremorHz / TremorAmplitude: stima corrente di frequenza (Hz) e ampiezza (px) del tremore.
/// </summary>
public readonly record struct TremorFilterOutput(
    double X,
    double Y,
    double IntentSpeed,
    double CutoffHz,
    double TremorHz,
    double TremorAmplitude,
    FilterState State)
{
    /// <summary>Valore mostrato come "soglia" nella UI esistente.</summary>
    public double HoldThresholdHint() => CutoffHz;
}
