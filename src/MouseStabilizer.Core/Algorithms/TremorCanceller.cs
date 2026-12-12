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

namespace MouseStabilizer.Core.Algorithms;

/// <summary>
/// Cancellatore adattivo del tremore BMFLC (Band-limited Multiple Fourier Linear Combiner,
/// Veluvolu &amp; Ang; cfr. WFLC di Riviere). Il tremore viene modellato come somma di sinusoidi
/// tra 3 e 9 Hz (passo 0,25 Hz) i cui pesi sono aggiornati a ogni tick con LMS.
/// La stima viene SOTTRATTA dalla posizione: a differenza di un passa-basso non introduce ritardo
/// sul movimento volontario e segue un tremore di frequenza/ampiezza variabile.
///
/// - Ingresso del LMS: posizione passata in un passa-alto a 2 Hz (toglie il movimento volontario lento).
/// - Durante un movimento volontario (velocità misurata su un passa-basso del 4° ordine a 1 Hz,
///   insensibile al tremore) l'apprendimento si sospende e la stima sfuma a zero, così lo
///   spostamento non viene "imparato" come tremore e i pesi vecchi non aggiungono oscillazioni.
/// </summary>
public sealed class TremorCanceller
{
    private const double FrequencyLow = 3.0;
    private const double FrequencyHigh = 9.0;
    private const double FrequencyStep = 0.25;
    private const double LearningRate = 0.004;       // per tick da 4 ms; scalato con dt
    private const double ReferenceDt = 0.004;
    private const double LeakPerSecond = 4.0;        // decadimento dei pesi quando l'apprendimento è sospeso
    private const double HighPassHz = 2.0;
    private const double VoluntaryLowPassHz = 1.0;
    private const double GateStartSpeed = 20;        // px/s: da qui l'apprendimento rallenta
    private const double GateFullSpeed = 80;         // px/s: da qui è sospeso

    private readonly double[] _frequencies;
    private readonly double[] _phases;
    private readonly double[] _sin;
    private readonly double[] _cos;
    private readonly Axis _x;
    private readonly Axis _y;

    private readonly Pole[] _lowX = { new(), new(), new(), new() };
    private readonly Pole[] _lowY = { new(), new(), new(), new() };
    private double _previousLowX, _previousLowY;
    private double _amplitudeX, _amplitudeY;

    public TremorCanceller()
    {
        int count = (int)Math.Round((FrequencyHigh - FrequencyLow) / FrequencyStep) + 1;
        _frequencies = new double[count];
        for (int i = 0; i < count; i++)
            _frequencies[i] = FrequencyLow + i * FrequencyStep;
        _phases = new double[count];
        _sin = new double[count];
        _cos = new double[count];
        _x = new Axis(count);
        _y = new Axis(count);
    }

    /// <summary>Velocità volontaria (px/s) insensibile al tremore, con ~0,3 s di ritardo.</summary>
    public double VoluntarySpeed { get; private set; }

    /// <summary>Ampiezza del tremore stimata (px) sull'asse dominante.</summary>
    public double Amplitude => Math.Max(_amplitudeX, _amplitudeY) * Math.PI / 2;

    /// <summary>Frequenza dominante del tremore (Hz) dai pesi, o null se non c'è tremore apprezzabile.</summary>
    public double? DominantFrequency { get; private set; }

    /// <summary>Quanto l'apprendimento è attivo (1 = mano non in movimento volontario).</summary>
    public double Adaptation { get; private set; } = 1;

    public void Reset(double x, double y)
    {
        Array.Clear(_phases);
        _x.Reset(x);
        _y.Reset(y);
        foreach (var p in _lowX) p.Reset(x);
        foreach (var p in _lowY) p.Reset(y);
        _previousLowX = x;
        _previousLowY = y;
        _amplitudeX = _amplitudeY = 0;
        VoluntarySpeed = 0;
        DominantFrequency = null;
        Adaptation = 1;
    }

    /// <summary>Restituisce la stima del tremore da sottrarre alla posizione grezza.</summary>
    public (double X, double Y) Step(double rawX, double rawY, double dt)
    {
        // Velocità volontaria robusta: derivata di un passa-basso del 4° ordine a 1 Hz
        double lx = rawX, ly = rawY;
        foreach (var p in _lowX) lx = p.Step(lx, VoluntaryLowPassHz, dt);
        foreach (var p in _lowY) ly = p.Step(ly, VoluntaryLowPassHz, dt);
        VoluntarySpeed = Math.Sqrt((lx - _previousLowX) * (lx - _previousLowX) +
                                   (ly - _previousLowY) * (ly - _previousLowY)) / dt;
        _previousLowX = lx;
        _previousLowY = ly;

        double u = Math.Clamp((VoluntarySpeed - GateStartSpeed) / (GateFullSpeed - GateStartSpeed), 0, 1);
        Adaptation = 1 - u * u * (3 - 2 * u);

        for (int k = 0; k < _frequencies.Length; k++)
        {
            _phases[k] = (_phases[k] + 2 * Math.PI * _frequencies[k] * dt) % (2 * Math.PI);
            _sin[k] = Math.Sin(_phases[k]);
            _cos[k] = Math.Cos(_phases[k]);
        }

        double gain = 2 * LearningRate * (dt / ReferenceDt) * Adaptation;
        double decay = 1 - LeakPerSecond * (1 - Adaptation) * dt;
        double tx = _x.Step(rawX, dt, gain, decay, _sin, _cos);
        double ty = _y.Step(rawY, dt, gain, decay, _sin, _cos);

        double k2 = dt / (dt + 0.5);
        _amplitudeX += (Math.Abs(tx) - _amplitudeX) * k2;
        _amplitudeY += (Math.Abs(ty) - _amplitudeY) * k2;

        // Frequenza dominante = media delle frequenze pesata per la potenza (asse più forte)
        var (fx, px) = _x.Dominant(_frequencies);
        var (fy, py) = _y.Dominant(_frequencies);
        var (f, power) = px >= py ? (fx, px) : (fy, py);
        DominantFrequency = Math.Sqrt(power) > 1.0 ? f : null;

        return (tx, ty);
    }

    private sealed class Axis
    {
        private readonly double[] _ws;
        private readonly double[] _wc;
        private readonly Pole _hpA = new();
        private readonly Pole _hpB = new();

        public Axis(int count)
        {
            _ws = new double[count];
            _wc = new double[count];
        }

        public void Reset(double value)
        {
            Array.Clear(_ws);
            Array.Clear(_wc);
            _hpA.Reset(value);
            _hpB.Reset(value);
        }

        public double Step(double raw, double dt, double gain, double decay, double[] sin, double[] cos)
        {
            // Passa-alto del 2° ordine: raw - passa-basso(passa-basso(raw))
            double signal = raw - _hpB.Step(_hpA.Step(raw, HighPassHz, dt), HighPassHz, dt);

            double estimate = 0;
            for (int k = 0; k < _ws.Length; k++)
                estimate += _ws[k] * sin[k] + _wc[k] * cos[k];

            double g = gain * (signal - estimate);
            for (int k = 0; k < _ws.Length; k++)
            {
                _ws[k] = _ws[k] * decay + g * sin[k];
                _wc[k] = _wc[k] * decay + g * cos[k];
            }
            return estimate;
        }

        public (double Frequency, double Power) Dominant(double[] frequencies)
        {
            double total = 0, weighted = 0;
            for (int k = 0; k < _ws.Length; k++)
            {
                double p = _ws[k] * _ws[k] + _wc[k] * _wc[k];
                total += p;
                weighted += frequencies[k] * p;
            }
            return total > 1e-9 ? (weighted / total, total) : (0, 0);
        }
    }

    private sealed class Pole
    {
        public double Value { get; private set; }

        public void Reset(double value) => Value = value;

        public double Step(double input, double cutoffHz, double dt)
        {
            double tau = 1.0 / (2 * Math.PI * cutoffHz);
            Value += dt / (dt + tau) * (input - Value);
            return Value;
        }
    }
}
