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

using MouseStabilizer.Core.Interfaces;
using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Core.Algorithms;

/// <summary>
/// Separa il tremore (oscillazione 3-9 Hz, media nulla) dal movimento volontario
/// (spostamento netto, banda sotto ~2 Hz) lavorando sulla POSIZIONE virtuale della mano.
///
/// Pipeline (per ogni tick di uscita, ~250 Hz):
///  0. Cancellatore adattivo BMFLC (TremorCanceller): stima il tremore 3-9 Hz e lo sottrae
///     senza ritardo; tutto il resto lavora sulla posizione "ripulita".
///  1. Posizione grezza R = somma dei delta fisici (bloccati a monte, non arrivano a Windows).
///  2. Finestra lunga esattamente un periodo di tremore T:
///     - velocità d'intenzione = (R(t) - R(t-T)) / T  → ~0 per un'oscillazione pura;
///     - posizione media sulla finestra                → annulla il tremore (filtro a pettine).
///     Quando si mira si usa la media, quando ci si sposta veloci si passa gradualmente al grezzo.
///  3. Passa-basso del 2° ordine (4° in modalità tremore severo) con taglio adattivo alla velocità.
///  4. Blocco da fermo con isteresi (raggio proporzionale all'ampiezza del tremore).
///  5. "Gioco" in uscita mentre si mira: il cursore non torna mai indietro per un residuo.
///  6. Guadagno variabile: nei movimenti lenti il cursore si muove meno della mano (precisione),
///     nei movimenti veloci 1:1.
///  7. Anti-discinesia: il guadagno scende quando la direzione del movimento è incoerente.
///  8. Congelamento al click e stima online della frequenza del tremore (solo a mano non in movimento).
/// </summary>
public sealed class TremorSuppressionFilter : IMotionFilter
{
    private const int HistoryCapacity = 2048;
    private const double MinTremorHz = 3.0;
    private const double MaxTremorHz = 9.0;
    private const double DyskinesiaWindowSeconds = 0.3;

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

    // Anti-discinesia: coerenza della direzione del movimento
    private double _meanVx, _meanVy, _meanSpeed;
    private double _coherence = 1;
    private readonly OnePole _pos1X = new(), _pos1Y = new();
    private readonly OnePole _pos2X = new(), _pos2Y = new();
    private readonly OnePole _pos1bX = new(), _pos1bY = new();   // 4° ordine (tremore severo)
    private readonly OnePole _pos2bX = new(), _pos2bY = new();
    private readonly TremorCanceller _canceller = new();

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
        _meanVx = _meanVy = _meanSpeed = 0;
        _coherence = 1;
        _pos1X.Reset(); _pos1Y.Reset();
        _pos2X.Reset(); _pos2Y.Reset();
        _pos1bX.Reset(); _pos1bY.Reset();
        _pos2bX.Reset(); _pos2bY.Reset();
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

        // 0) Cancellatore adattivo: sottrae la stima del tremore senza ritardo
        double cleanX = _rawX, cleanY = _rawY;
        bool cancellerOn = _settings.TremorCancellerEnabled;
        if (cancellerOn)
        {
            var (tremorX, tremorY) = _canceller.Step(_rawX, _rawY, dt);
            cleanX -= tremorX;
            cleanY -= tremorY;

            if (_settings.AdaptiveMode && _canceller.DominantFrequency is double f && _canceller.Adaptation > 0.5)
                _tremorHz += (Math.Clamp(f, MinTremorHz, MaxTremorHz) - _tremorHz) * (dt / (dt + 1.0));
        }

        AddHistory(timeSeconds, cleanX, cleanY);

        // 1) Finestra lunga un periodo di tremore: velocità d'intenzione e posizione media.
        //    La media su esattamente un periodo annulla l'oscillazione del tremore.
        double period = 1.0 / _tremorHz;
        while (_histCount > 2 && HistT(1) <= timeSeconds - period)
            RemoveOldestHistory();
        double span = Math.Max(timeSeconds - HistT(0), dt);
        double vx = _velX.Step((cleanX - HistX(0)) / span, 2.5, dt);
        double vy = _velY.Step((cleanY - HistY(0)) / span, 2.5, dt);
        double speed = Math.Sqrt(vx * vx + vy * vy);
        double meanX = _histSumX / _histCount;
        double meanY = _histSumY / _histCount;

        double sensitivity = Math.Clamp(_settings.TremorSensitivityPercent / 100d, 0, 1);
        double holdSpeed = 15 + 45 * sensitivity;            // px/s
        double releaseSpeed = holdSpeed * 1.8;

        // 0 = sto mirando (uso la media che annulla il tremore), 1 = mi sto spostando (uso il grezzo, meno ritardo)
        double reaching = SmoothStep(holdSpeed, 6 * releaseSpeed, speed);
        double inputX = meanX + (cleanX - meanX) * reaching;
        double inputY = meanY + (cleanY - meanY) * reaching;

        // 2) Passa-basso del 2° ordine con frequenza di taglio adattiva
        double cutoff = MinCutoffHz() + SpeedToCutoffGain() * speed;
        cutoff = Math.Min(cutoff, Math.Max(MinCutoffHz(), _settings.MaxCutoffHz));
        cutoff = Math.Min(cutoff, 0.8 * _tremorHz);

        double p1x = _pos1X.Step(inputX, cutoff, dt);
        double p1y = _pos1Y.Step(inputY, cutoff, dt);
        bool fourthOrder = _settings.SevereTremorMode;
        if (fourthOrder)
        {
            p1x = _pos1bX.Step(p1x, cutoff, dt);
            p1y = _pos1bY.Step(p1y, cutoff, dt);
        }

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
            if (fourthOrder)
            {
                _pos2bX.Step(_pos2X.Value, cutoff, dt);
                _pos2bY.Step(_pos2Y.Value, cutoff, dt);
            }
        }
        double filteredX = fourthOrder ? _pos2bX.Value : _pos2X.Value;
        double filteredY = fourthOrder ? _pos2bY.Value : _pos2Y.Value;

        // 4) Gioco meccanico ("backlash") mentre si mira: il cursore si muove solo quando la
        //    posizione filtrata si allontana di più di B px, quindi non torna mai indietro per un residuo.
        double backlash = (0.6 + 0.08 * tremorAmplitude) * (1 - reaching);
        double ex = filteredX - _backlashX;
        double ey = filteredY - _backlashY;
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
        double stepX = (_backlashX - _lastBacklashX) * gain;
        double stepY = (_backlashY - _lastBacklashY) * gain;

        // 6) Anti-discinesia (stile "Angle Mouse", Wobbrock et al. 2009): la discinesia coreica
        //    è irregolare e cambia direzione di continuo, il movimento voluto va dritto al bersaglio.
        //    Coerenza = |media dei vettori velocità| / media delle velocità su ~0,3 s (1 = dritto).
        //    Se il movimento è incoerente il guadagno scende, e i movimenti involontari spostano poco il cursore.
        if (_settings.DyskinesiaAssist)
        {
            double k = dt / (dt + DyskinesiaWindowSeconds);
            _meanVx += (vx - _meanVx) * k;
            _meanVy += (vy - _meanVy) * k;
            _meanSpeed += (speed - _meanSpeed) * k;
            _coherence = Math.Sqrt(_meanVx * _meanVx + _meanVy * _meanVy) / Math.Max(_meanSpeed, 1e-6);
            double minGain = Math.Clamp(_settings.DyskinesiaMinGainPercent / 100d, 0.05, 1);
            double dyskinesiaGain = minGain + (1 - minGain) * SmoothStep(0.7, 0.95, _coherence);
            stepX *= dyskinesiaGain;
            stepY *= dyskinesiaGain;
        }

        _cursorX += stepX;
        _cursorY += stepY;
        _lastBacklashX = _backlashX;
        _lastBacklashY = _backlashY;

        // 7) Stima della frequenza del tremore: solo quando non c'è un movimento volontario
        if (speed > releaseSpeed)
        {
            _crossings.Clear();
            _residualSign = 0;
        }
        else
        {
            double residualX = cleanX - meanX;
            double residualY = cleanY - meanY;
            residualX -= _residualBiasX.Step(residualX, 1.0, dt);
            residualY -= _residualBiasY.Step(residualY, 1.0, dt);
            // Con il cancellatore attivo la frequenza arriva dai suoi pesi; qui solo l'ampiezza residua
            EstimateTremor(residualX, residualY, timeSeconds, dt, updateFrequency: !cancellerOn);
        }

        FilterState state = frozen || _holding
            ? FilterState.Stationary
            : speed > releaseSpeed ? FilterState.Tracking : FilterState.Filtering;

        return new TremorFilterOutput(_cursorX, _cursorY, speed, cutoff, _tremorHz,
            DisplayedTremorAmplitude, state, _coherence);
    }

    /// <summary>Ampiezza del tremore da mostrare: quella vera (cancellatore) o il residuo.</summary>
    private double DisplayedTremorAmplitude =>
        _settings.TremorCancellerEnabled ? _canceller.Amplitude : EstimatedTremorAmplitude;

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

    private void EstimateTremor(double residualX, double residualY, double t, double dt, bool updateFrequency)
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

        if (!updateFrequency)
            return;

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
        _pos1bX.Reset(x); _pos1bY.Reset(y);
        _pos2bX.Reset(x); _pos2bY.Reset(y);
        _canceller.Reset(x, y);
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
