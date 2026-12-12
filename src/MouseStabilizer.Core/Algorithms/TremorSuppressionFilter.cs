using MouseStabilizer.Core.Interfaces;
using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Core.Algorithms;

/// <summary>
/// Separa il tremore (oscillazione 3-9 Hz, media nulla) dal movimento volontario
/// (spostamento netto, banda sotto ~2 Hz) lavorando sulla POSIZIONE virtuale della mano.
///
/// Pipeline (per ogni tick di uscita, ~250 Hz):
///  1. Posizione grezza R = somma dei delta fisici (bloccati a monte, non arrivano a Windows).
///  2. Finestra lunga esattamente un periodo di tremore T:
///     - velocità d'intenzione = (R(t) - R(t-T)) / T  → ~0 per un'oscillazione pura;
///     - posizione media sulla finestra                → annulla il tremore (filtro a pettine).
///     Quando si mira si usa la media, quando ci si sposta veloci si passa gradualmente al grezzo.
///  3. Passa-basso del 2° ordine con frequenza di taglio adattiva alla velocità.
///  4. Blocco da fermo con isteresi (raggio proporzionale all'ampiezza del tremore).
///  5. "Gioco" in uscita mentre si mira: il cursore non torna mai indietro per un residuo.
///  6. Guadagno variabile: nei movimenti lenti il cursore si muove meno della mano (precisione),
///     nei movimenti veloci 1:1.
///  7. Congelamento al click e stima online della frequenza del tremore (solo a mano non in movimento).
/// </summary>
public sealed class TremorSuppressionFilter : IMotionFilter
{
    private const int HistoryCapacity = 2048;
    private const double MinTremorHz = 3.0;
    private const double MaxTremorHz = 9.0;

    private readonly MotionSettings _settings;

    // Posizione grezza virtuale (px, relativa all'origine)
    private double _rawX, _rawY;

    // Storico (t, x, y) per la velocità a finestra di un periodo
    private readonly double[] _histT = new double[HistoryCapacity];
    private readonly double[] _histX = new double[HistoryCapacity];
    private readonly double[] _histY = new double[HistoryCapacity];
    private int _histStart, _histCount;

    private double _histSumX, _histSumY;

    private readonly OnePole _velX = new(), _velY = new();
    private readonly OnePole _residualBiasX = new(), _residualBiasY = new();

    // Uscita: inseguitore con gioco (niente avanti-indietro) e cursore con guadagno variabile
    private double _backlashX, _backlashY;
    private double _lastBacklashX, _lastBacklashY;
    private double _cursorX, _cursorY;
    private readonly OnePole _pos1X = new(), _pos1Y = new();
    private readonly OnePole _pos2X = new(), _pos2Y = new();

    private bool _initialized;
    private double _lastT;
    private bool _holding;
    private double _anchorX, _anchorY;
    private double _freezeUntil = double.NegativeInfinity;

    // Stima del tremore
    private double _tremorHz;
    private double _residualAmplitude;
    private double _amplitudeX, _amplitudeY;
    private double _lastCrossing;
    private int _residualSign;
    private readonly Queue<double> _crossings = new();

    // Per l'interfaccia IMotionFilter (uscita a delta)
    private double _lastOutX, _lastOutY;

    public TremorSuppressionFilter(MotionSettings settings)
    {
        _settings = settings;
        Reset();
    }

    public MotionSettings Settings => _settings;

    public double EstimatedTremorHz => _tremorHz;

    public double EstimatedTremorAmplitude => _residualAmplitude * Math.PI / 2; // da media |x| a ampiezza

    public void Reset()
    {
        _rawX = _rawY = 0;
        _histStart = _histCount = 0;
        _histSumX = _histSumY = 0;
        _velX.Reset(); _velY.Reset();
        _residualBiasX.Reset(0); _residualBiasY.Reset(0);
        _pos1X.Reset(); _pos1Y.Reset();
        _pos2X.Reset(); _pos2Y.Reset();
        _initialized = false;
        _holding = false;
        _freezeUntil = double.NegativeInfinity;
        _tremorHz = Math.Clamp(_settings.TremorFrequencyHz, MinTremorHz, MaxTremorHz);
        _residualAmplitude = 0;
        _amplitudeX = _amplitudeY = 0;
        _lastCrossing = 0;
        _residualSign = 0;
        _crossings.Clear();
        _lastOutX = _lastOutY = 0;
    }

    /// <summary>Aggiunge un movimento fisico (già bloccato verso Windows). Tempo in secondi.</summary>
    public void PushRawDelta(double deltaX, double deltaY, double timeSeconds)
    {
        if (timeSeconds < _freezeUntil)
            return;

        double gain = PointerGain();
        _rawX += deltaX * gain;
        _rawY += deltaY * gain;
    }

    /// <summary>Da chiamare a ogni pressione/rilascio di un tasto del mouse.</summary>
    public void NotifyButton(double timeSeconds)
    {
        double freeze = Math.Clamp(_settings.ClickFreezeMilliseconds, 0, 500) / 1000d;
        _freezeUntil = timeSeconds + freeze;
    }

    /// <summary>Calcola la posizione filtrata al tempo indicato (secondi).</summary>
    public TremorFilterOutput Update(double timeSeconds)
    {
        if (!_settings.Enabled)
        {
            // Pass-through: posizione filtrata = grezza, filtri riallineati per un riaggancio morbido.
            AlignFiltersTo(_rawX, _rawY, timeSeconds);
            return new TremorFilterOutput(_cursorX, _cursorY, 0, 0, _tremorHz, EstimatedTremorAmplitude, FilterState.Tracking);
        }

        if (!_initialized)
        {
            AlignFiltersTo(_rawX, _rawY, timeSeconds);
            _initialized = true;
            return new TremorFilterOutput(_cursorX, _cursorY, 0, MinCutoffHz(), _tremorHz, 0, FilterState.Stationary);
        }

        double dt = Math.Clamp(timeSeconds - _lastT, 1e-4, 0.05);
        _lastT = timeSeconds;
        AddHistory(timeSeconds, _rawX, _rawY);

        // 1) Finestra lunga un periodo di tremore: velocità d'intenzione e posizione media.
        //    La media su esattamente un periodo annulla l'oscillazione del tremore.
        double period = 1.0 / _tremorHz;
        while (_histCount > 2 && HistT(1) <= timeSeconds - period)
            RemoveOldestHistory();
        double span = Math.Max(timeSeconds - HistT(0), dt);
        double vx = _velX.Step((_rawX - HistX(0)) / span, 2.5, dt);
        double vy = _velY.Step((_rawY - HistY(0)) / span, 2.5, dt);
        double speed = Math.Sqrt(vx * vx + vy * vy);
        double meanX = _histSumX / _histCount;
        double meanY = _histSumY / _histCount;

        double sensitivity = Math.Clamp(_settings.TremorSensitivityPercent / 100d, 0, 1);
        double holdSpeed = 15 + 45 * sensitivity;            // px/s
        double releaseSpeed = holdSpeed * 1.8;

        // 0 = sto mirando (uso la media che annulla il tremore), 1 = mi sto spostando (uso il grezzo, meno ritardo)
        double reaching = SmoothStep(holdSpeed, 6 * releaseSpeed, speed);
        double inputX = meanX + (_rawX - meanX) * reaching;
        double inputY = meanY + (_rawY - meanY) * reaching;

        // 2) Passa-basso del 2° ordine con frequenza di taglio adattiva
        double cutoff = MinCutoffHz() + SpeedToCutoffGain() * speed;
        cutoff = Math.Min(cutoff, Math.Max(MinCutoffHz(), _settings.MaxCutoffHz));
        cutoff = Math.Min(cutoff, 0.8 * _tremorHz);

        double p1x = _pos1X.Step(inputX, cutoff, dt);
        double p1y = _pos1Y.Step(inputY, cutoff, dt);

        // 3) Blocco da fermo con isteresi; il raggio cresce con l'ampiezza del tremore misurata
        double tremorAmplitude = EstimatedTremorAmplitude;
        double holdRadius = Math.Max(0.3, _settings.DeadZonePixels) + 1.5 * sensitivity + 0.15 * tremorAmplitude;

        if (_holding)
        {
            double moved = Distance(p1x - _anchorX, p1y - _anchorY);
            if (speed > releaseSpeed || moved > holdRadius)
                _holding = false;
        }
        else if (speed < holdSpeed && Distance(p1x - _pos2X.Value, p1y - _pos2Y.Value) < 0.5)
        {
            _holding = true;
            _anchorX = _pos2X.Value;
            _anchorY = _pos2Y.Value;
        }

        bool frozen = timeSeconds < _freezeUntil;
        if (!_holding && !frozen)
        {
            _pos2X.Step(p1x, cutoff, dt);
            _pos2Y.Step(p1y, cutoff, dt);
        }

        // 4) Gioco meccanico ("backlash") mentre si mira: il cursore si muove solo quando la
        //    posizione filtrata si allontana di più di B px, quindi non torna mai indietro per un residuo.
        double backlash = (0.6 + 0.08 * tremorAmplitude) * (1 - reaching);
        double ex = _pos2X.Value - _backlashX;
        double ey = _pos2Y.Value - _backlashY;
        double gap = Distance(ex, ey);
        if (gap > backlash)
        {
            double k = (gap - backlash) / gap;
            _backlashX += ex * k;
            _backlashY += ey * k;
        }

        // 5) Guadagno variabile: lento = cursore più fine, veloce = 1:1
        double slowGain = Math.Clamp(_settings.SlowMotionGainPercent / 100d, 0.1, 1);
        double gain = slowGain + (1 - slowGain) * SmoothStep(holdSpeed, 8 * releaseSpeed, speed);
        _cursorX += (_backlashX - _lastBacklashX) * gain;
        _cursorY += (_backlashY - _lastBacklashY) * gain;
        _lastBacklashX = _backlashX;
        _lastBacklashY = _backlashY;

        // 6) Stima della frequenza del tremore: solo quando non c'è un movimento volontario
        if (speed > releaseSpeed)
        {
            _crossings.Clear();
            _residualSign = 0;
        }
        else
        {
            double residualX = _rawX - meanX;
            double residualY = _rawY - meanY;
            residualX -= _residualBiasX.Step(residualX, 1.0, dt);
            residualY -= _residualBiasY.Step(residualY, 1.0, dt);
            EstimateTremor(residualX, residualY, timeSeconds, dt);
        }

        FilterState state = frozen || _holding
            ? FilterState.Stationary
            : speed > releaseSpeed ? FilterState.Tracking : FilterState.Filtering;

        return new TremorFilterOutput(_cursorX, _cursorY, speed, cutoff, _tremorHz,
            EstimatedTremorAmplitude, state);
    }

    /// <summary>
    /// Limita la posizione del cursore (relativa all'origine), es. ai bordi dello schermo,
    /// così spingere contro il bordo non accumula corsa "morta".
    /// </summary>
    public (double X, double Y) ClampOutputPosition(double minX, double minY, double maxX, double maxY)
    {
        _cursorX = Math.Clamp(_cursorX, minX, maxX);
        _cursorY = Math.Clamp(_cursorY, minY, maxY);
        return (_cursorX, _cursorY);
    }

    /// <summary>Compatibilità con IMotionFilter: delta in ingresso, delta filtrato in uscita.</summary>
    public FilterResult Process(MotionFrame frame)
    {
        double t = frame.TimestampMilliseconds / 1000d;
        double originalMagnitude = Distance(frame.DeltaX, frame.DeltaY);
        PushRawDelta(frame.DeltaX, frame.DeltaY, t);
        var output = Update(t);
        double dx = output.X - _lastOutX;
        double dy = output.Y - _lastOutY;
        _lastOutX = output.X;
        _lastOutY = output.Y;
        return new FilterResult(dx, dy, originalMagnitude, Distance(dx, dy), output.HoldThresholdHint(), output.State);
    }

    private void EstimateTremor(double residualX, double residualY, double t, double dt)
    {
        // Asse dominante scelto sull'ampiezza media (non istante per istante,
        // altrimenti il passaggio X↔Y produce falsi attraversamenti dello zero).
        double k = dt / (dt + 0.5);
        _amplitudeX += (Math.Abs(residualX) - _amplitudeX) * k;
        _amplitudeY += (Math.Abs(residualY) - _amplitudeY) * k;
        double residual;
        if (_amplitudeX >= _amplitudeY)
        {
            residual = residualX;
            _residualAmplitude = _amplitudeX;
        }
        else
        {
            residual = residualY;
            _residualAmplitude = _amplitudeY;
        }

        double threshold = Math.Max(0.5, _residualAmplitude * 0.5);
        int sign = residual > threshold ? 1 : residual < -threshold ? -1 : 0;
        if (sign != 0 && sign != _residualSign)
        {
            if (_residualSign != 0)
            {
                _crossings.Enqueue(t);
                _lastCrossing = t;
            }
            _residualSign = sign;
        }

        while (_crossings.Count > 0 && _crossings.Peek() < t - 2.0)
            _crossings.Dequeue();

        if (!_settings.AdaptiveMode)
        {
            _tremorHz = Math.Clamp(_settings.TremorFrequencyHz, MinTremorHz, MaxTremorHz);
            return;
        }

        if (_crossings.Count >= 6)
        {
            double duration = _lastCrossing - _crossings.Peek();
            if (duration > 0.1)
            {
                double f = (_crossings.Count - 1) / (2 * duration);
                if (f >= MinTremorHz && f <= MaxTremorHz)
                    _tremorHz += (f - _tremorHz) * (dt / (dt + 1.0));
            }
        }
    }

    private void AlignFiltersTo(double x, double y, double t)
    {
        _pos1X.Reset(x); _pos1Y.Reset(y);
        _pos2X.Reset(x); _pos2Y.Reset(y);
        _velX.Reset(0); _velY.Reset(0);
        _backlashX = _lastBacklashX = _cursorX = x;
        _backlashY = _lastBacklashY = _cursorY = y;
        _histStart = _histCount = 0;
        _histSumX = _histSumY = 0;
        AddHistory(t, x, y);
        _lastT = t;
        _holding = false;
    }

    private void AddHistory(double t, double x, double y)
    {
        if (_histCount == HistoryCapacity)
            RemoveOldestHistory();
        int index = (_histStart + _histCount) % HistoryCapacity;
        _histT[index] = t;
        _histX[index] = x;
        _histY[index] = y;
        _histSumX += x;
        _histSumY += y;
        _histCount++;
    }

    private void RemoveOldestHistory()
    {
        _histSumX -= _histX[_histStart];
        _histSumY -= _histY[_histStart];
        _histStart = (_histStart + 1) % HistoryCapacity;
        _histCount--;
    }

    private double HistT(int i) => _histT[(_histStart + i) % HistoryCapacity];
    private double HistX(int i) => _histX[(_histStart + i) % HistoryCapacity];
    private double HistY(int i) => _histY[(_histStart + i) % HistoryCapacity];

    /// <summary>Stabilizzazione 0% → 3,0 Hz (filtro leggero), 100% → 0,6 Hz (filtro forte).</summary>
    private double MinCutoffHz()
    {
        double s = Math.Clamp(_settings.StabilizationPercent / 100d, 0, 1);
        return 3.0 - 2.4 * s;
    }

    /// <summary>Hz di taglio aggiunti per ogni px/s di velocità volontaria.</summary>
    private double SpeedToCutoffGain() => 0.012;

    private double PointerGain()
    {
        double speed = Math.Clamp(_settings.PointerSpeedPercent / 100d, 0.25, 2.5);
        return speed * (_settings.PrecisionMode ? 0.5 : 1.0);
    }

    private static double Distance(double x, double y) => Math.Sqrt(x * x + y * y);

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        double u = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return u * u * (3 - 2 * u);
    }

    /// <summary>Passa-basso del primo ordine; due in cascata = 2° ordine smorzato criticamente.</summary>
    private sealed class OnePole
    {
        private bool _hasValue;
        public double Value { get; private set; }

        public void Reset(double? value = null)
        {
            _hasValue = value.HasValue;
            Value = value ?? 0;
        }

        public double Step(double input, double cutoffHz, double dt)
        {
            if (!_hasValue)
            {
                _hasValue = true;
                Value = input;
                return Value;
            }
            double tau = 1.0 / (2 * Math.PI * Math.Max(0.05, cutoffHz));
            double alpha = dt / (dt + tau);
            Value += alpha * (input - Value);
            return Value;
        }
    }
}
