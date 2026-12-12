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

public sealed class MotionFilterEngine : IMotionFilter
{
    private readonly MotionSettings _settings;
    private double _filteredX;
    private double _filteredY;
    private double _directionX;
    private double _directionY;
    private double _adaptiveThreshold;
    private double _tremorEstimate;
    private double _accumulatedX;
    private double _accumulatedY;
    private long _lastTimestamp;
    private long _trackingStartedTimestamp;
    private bool _tracking;

    public MotionFilterEngine(MotionSettings settings)
    {
        _settings = settings;
        _adaptiveThreshold = GetBaseThreshold();
    }

    public MotionSettings Settings => _settings;

    public FilterResult Process(MotionFrame frame)
    {
        if (!_settings.Enabled)
        {
            return new FilterResult(frame.DeltaX, frame.DeltaY, Magnitude(frame.DeltaX, frame.DeltaY),
                Magnitude(frame.DeltaX, frame.DeltaY), 0, FilterState.Tracking);
        }

        double originalMagnitude = Magnitude(frame.DeltaX, frame.DeltaY);
        double elapsed = _lastTimestamp == 0 ? 0.008 : Math.Clamp((frame.TimestampMilliseconds - _lastTimestamp) / 1000d, 0.001, 0.25);
        _lastTimestamp = frame.TimestampMilliseconds;

        double currentThreshold = GetBaseThreshold();
        if (_settings.AdaptiveMode)
        {
            double tremorSignal = 0;
            if (originalMagnitude > 0.01)
            {
                double directionalAlignment = Math.Abs(_directionX * frame.DeltaX + _directionY * frame.DeltaY) /
                    (Math.Max(1e-6, Magnitude(_directionX, _directionY)) * Math.Max(originalMagnitude, 1e-6));
                tremorSignal = originalMagnitude * (1 - directionalAlignment);
            }

            double estimateAlpha = elapsed / (elapsed + 0.35);
            _tremorEstimate = _tremorEstimate * (1 - estimateAlpha) + tremorSignal * estimateAlpha;
            _adaptiveThreshold = Math.Clamp(_adaptiveThreshold * 0.995 + _tremorEstimate * 0.005,
                GetMinimumThreshold(), GetMaximumThreshold());
            currentThreshold = Math.Max(GetBaseThreshold(), _adaptiveThreshold);
        }

        double alpha = Math.Clamp(_settings.TemporalAlpha, 0.05, 0.95);
        _filteredX = _filteredX * (1 - alpha) + frame.DeltaX * alpha;
        _filteredY = _filteredY * (1 - alpha) + frame.DeltaY * alpha;

        double filteredMagnitude = Magnitude(_filteredX, _filteredY);
        double directionLength = Magnitude(_directionX, _directionY);

        if (directionLength > 0.001)
        {
            double alignment = (_directionX * frame.DeltaX + _directionY * frame.DeltaY) /
                (directionLength * Math.Max(originalMagnitude, 1e-6));
            double directionAlpha = Math.Clamp(alignment, 0, 1) * 0.18;
            _directionX = _directionX * (1 - directionAlpha) + frame.DeltaX * directionAlpha;
            _directionY = _directionY * (1 - directionAlpha) + frame.DeltaY * directionAlpha;
        }
        else
        {
            _directionX = frame.DeltaX;
            _directionY = frame.DeltaY;
        }

        double persistentMagnitude = Magnitude(_directionX, _directionY);
        bool persistent = persistentMagnitude >= currentThreshold * 0.45 &&
            filteredMagnitude >= currentThreshold * (1 - _settings.HysteresisRatio) * 0.55;

        double accumulationAlignment = 0;
        if (originalMagnitude > 0)
        {
            double directionMagnitude = Math.Max(persistentMagnitude, 1e-6);
            accumulationAlignment = (_directionX * frame.DeltaX + _directionY * frame.DeltaY) /
                (directionMagnitude * originalMagnitude);
        }

        if (accumulationAlignment > 0.65)
        {
            _accumulatedX = _accumulatedX * 0.72 + frame.DeltaX;
            _accumulatedY = _accumulatedY * 0.72 + frame.DeltaY;
        }
        else
        {
            _accumulatedX *= 0.45;
            _accumulatedY *= 0.45;
        }

        double accumulatedMagnitude = Magnitude(_accumulatedX, _accumulatedY);
        if (!persistent && accumulatedMagnitude >= currentThreshold * 0.75)
            persistent = true;

        if (_tracking)
        {
            double releaseThreshold = currentThreshold * (1 - _settings.HysteresisRatio);
            if (filteredMagnitude < releaseThreshold && originalMagnitude < releaseThreshold)
                _tracking = false;
        }
        else if (persistent)
        {
            _tracking = true;
            _trackingStartedTimestamp = frame.TimestampMilliseconds;
        }

        FilterState state;
        double outputX;
        double outputY;

        if (_tracking)
        {
            state = FilterState.Tracking;
            double trackGain = GetTrackGain();
            double sensitivity = Math.Clamp(_settings.TremorSensitivityPercent / 100d, 0.05, 1);
            double speed = Math.Clamp(_settings.PointerSpeedPercent / 100d, 0.25, 2.5);
            double precisionScale = _settings.PrecisionMode ? 0.55 : 1;
            double scale = trackGain * speed * precisionScale * (1.12 - sensitivity * 0.12);
            outputX = _filteredX * scale;
            outputY = _filteredY * scale;
        }
        else if (originalMagnitude <= currentThreshold || filteredMagnitude <= currentThreshold)
        {
            state = FilterState.Stationary;
            outputX = 0;
            outputY = 0;
        }
        else
        {
            state = FilterState.Filtering;
            outputX = _filteredX * 0.25;
            outputY = _filteredY * 0.25;
        }

        return new FilterResult(outputX, outputY, originalMagnitude,
            Magnitude(outputX, outputY), currentThreshold, state);
    }

    public void Reset()
    {
        _filteredX = 0;
        _filteredY = 0;
        _directionX = 0;
        _directionY = 0;
        _adaptiveThreshold = GetBaseThreshold();
        _tremorEstimate = 0;
        _accumulatedX = 0;
        _accumulatedY = 0;
        _lastTimestamp = 0;
        _tracking = false;
        _trackingStartedTimestamp = 0;
    }

    private double GetBaseThreshold()
    {
        double stabilization = Math.Clamp(_settings.StabilizationPercent / 100d, 0, 1);
        double sensitivity = Math.Clamp(_settings.TremorSensitivityPercent / 100d, 0.05, 1);
        return Math.Max(0.15, _settings.DeadZonePixels + stabilization * 2.4 + (1 - sensitivity) * 0.8);
    }

    private double GetMinimumThreshold() => 0.15;

    private double GetMaximumThreshold() => 8 + _settings.StabilizationPercent / 25d;

    private double GetTrackGain()
    {
        double stability = Math.Clamp(_settings.StabilizationPercent / 100d, 0, 1);
        return 0.82 + (1 - stability) * 0.18;
    }

    private static double Magnitude(double x, double y) =>
        Math.Sqrt(x * x + y * y);
}
