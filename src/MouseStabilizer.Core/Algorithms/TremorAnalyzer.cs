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
/// Analisi offline di una traccia registrata a mano "ferma" (fase 1 della calibrazione):
/// stima frequenza dominante e ampiezza del tremore.
/// </summary>
public static class TremorAnalyzer
{
    public readonly record struct TremorEstimate(double FrequencyHz, double AmplitudePixels, bool Detected);

    /// <param name="samples">Campioni (tempo s, posizione X px, posizione Y px) cumulativi.</param>
    public static TremorEstimate Analyze(IReadOnlyList<(double T, double X, double Y)> samples)
    {
        if (samples.Count < 20)
            return new TremorEstimate(0, 0, false);

        double duration = samples[^1].T - samples[0].T;
        if (duration < 1.0)
            return new TremorEstimate(0, 0, false);

        // Rimuovi la deriva lenta con una media mobile centrata di 0,5 s
        var residualX = Detrend(samples, s => s.X, 0.5);
        var residualY = Detrend(samples, s => s.Y, 0.5);
        var residual = Variance(residualX) >= Variance(residualY) ? residualX : residualY;

        double meanAbs = residual.Average(Math.Abs);
        double amplitude = meanAbs * Math.PI / 2;
        if (amplitude < 0.75)
            return new TremorEstimate(0, amplitude, false);

        double threshold = meanAbs * 0.5;
        int sign = 0;
        var crossings = new List<double>();
        for (int i = 0; i < residual.Length; i++)
        {
            int s = residual[i] > threshold ? 1 : residual[i] < -threshold ? -1 : 0;
            if (s != 0 && s != sign)
            {
                if (sign != 0)
                    crossings.Add(samples[i].T);
                sign = s;
            }
        }

        if (crossings.Count < 4)
            return new TremorEstimate(0, amplitude, false);

        double hz = (crossings.Count - 1) / (2 * (crossings[^1] - crossings[0]));
        bool plausible = hz is >= 3 and <= 9;
        return new TremorEstimate(hz, amplitude, plausible);
    }

    private static double[] Detrend(IReadOnlyList<(double T, double X, double Y)> samples,
        Func<(double T, double X, double Y), double> selector, double window)
    {
        var result = new double[samples.Count];
        int lo = 0, hi = 0;
        double sum = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            double t = samples[i].T;
            while (hi < samples.Count && samples[hi].T <= t + window / 2)
                sum += selector(samples[hi++]);
            while (samples[lo].T < t - window / 2)
                sum -= selector(samples[lo++]);
            result[i] = selector(samples[i]) - sum / (hi - lo);
        }
        return result;
    }

    private static double Variance(double[] values)
    {
        double mean = values.Average();
        return values.Sum(v => (v - mean) * (v - mean)) / values.Length;
    }
}
