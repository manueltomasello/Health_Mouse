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

using MouseStabilizer.Core.Algorithms;
using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Tests;

public sealed class MotionFilterEngineTests
{
    [Fact]
    public void PerfectlyStationary_ProducesNoMovement()
    {
        var engine = CreateEngine();

        for (int i = 0; i < 50; i++)
        {
            var result = engine.Process(Frame(i, 0, 0));
            Assert.Equal(0, result.FilteredMagnitude);
        }
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    [InlineData(3.0)]
    public void HighFrequencyTremor_IsReduced(double amplitude)
    {
        var engine = CreateEngine();
        double originalSum = 0;
        double filteredSum = 0;

        for (int i = 0; i < 100; i++)
        {
            double x = i % 2 == 0 ? amplitude : -amplitude;
            var result = engine.Process(Frame(i, x, 0));
            originalSum += result.OriginalMagnitude;
            filteredSum += result.FilteredMagnitude;
        }

        Assert.True(filteredSum < originalSum * 0.75,
            $"Filtered {filteredSum:F1} should be below 75% of original {originalSum:F1}");
    }

    [Theory]
    [InlineData(8, 0)]
    [InlineData(0, 8)]
    [InlineData(6, 6)]
    public void IntentionalMovement_IsFollowed(double x, double y)
    {
        var engine = CreateEngine(stabilization: 20, sensitivity: 70);
        FilterResult last = default;

        for (int i = 0; i < 30; i++)
            last = engine.Process(Frame(i, x, y));

        Assert.True(last.FilteredMagnitude > 2,
            $"Expected intentional movement, got {last.FilteredMagnitude:F2}");
    }

    [Fact]
    public void SlowPreciseMovement_IsNotBlocked()
    {
        var engine = CreateEngine(stabilization: 20, sensitivity: 80);
        double maxFiltered = 0;

        for (int i = 0; i < 100; i++)
        {
            var result = engine.Process(Frame(i, 0.8, 0.2));
            maxFiltered = Math.Max(maxFiltered, result.FilteredMagnitude);
        }

        Assert.True(maxFiltered > 0);
    }

    [Fact]
    public void RapidDirectionAlternation_IsNotTrackedAsIntentional()
    {
        var engine = CreateEngine();
        double filteredMovement = 0;

        for (int i = 0; i < 120; i++)
        {
            double x = i % 2 == 0 ? 5 : -5;
            var result = engine.Process(Frame(i, x, 0));
            filteredMovement += result.FilteredMagnitude;
        }

        Assert.True(filteredMovement < 500);
    }

    [Fact]
    public void TremorOverIntentionalMovement_StillMoves()
    {
        var engine = CreateEngine(stabilization: 35);
        double total = 0;

        for (int i = 0; i < 80; i++)
        {
            double tremor = i % 2 == 0 ? 2 : -2;
            var result = engine.Process(Frame(i, 7 + tremor, 3));
            total += result.FilteredMagnitude;
        }

        Assert.True(total > 20);
    }

    [Fact]
    public void AdaptiveModeChangesThresholdProgressively()
    {
        var engine = CreateEngine(adaptive: true);
        FilterResult initial = engine.Process(Frame(0, 1, 1));
        FilterResult later = initial;

        for (int i = 1; i < 300; i++)
        {
            double value = i % 2 == 0 ? 4 : -4;
            later = engine.Process(Frame(i, value, value * 0.25));
        }

        Assert.True(later.AppliedThreshold >= initial.AppliedThreshold * 0.8);
        Assert.True(later.AppliedThreshold <= 12);
    }

    [Fact]
    public void DisabledFilter_PassesThroughMovement()
    {
        var settings = new MotionSettings { Enabled = false, StabilizationPercent = 100 };
        var engine = new MotionFilterEngine(settings);

        var result = engine.Process(Frame(0, 3, -2));

        Assert.Equal(Math.Sqrt(13), result.FilteredMagnitude, 5);
    }

    [Fact]
    public void Reset_ClearsTrackingAndHistory()
    {
        var engine = CreateEngine();
        for (int i = 0; i < 20; i++)
            engine.Process(Frame(i, 10, 10));

        engine.Reset();
        var result = engine.Process(Frame(21, 0, 0));

        Assert.Equal(FilterState.Stationary, result.State);
        Assert.Equal(0, result.FilteredMagnitude);
    }

    [Fact]
    public void ProgressiveTremorDoesNotDisablePointerControl()
    {
        var engine = CreateEngine(adaptive: true);

        for (int i = 0; i < 200; i++)
        {
            double tremor = (i / 50d) * (i % 2 == 0 ? 1 : -1);
            engine.Process(Frame(i, 10 + tremor, 2));
        }

        var movement = engine.Process(Frame(201, 12, 0));
        Assert.True(movement.FilteredMagnitude > 0);
    }

    private static MotionFilterEngine CreateEngine(double stabilization = 55, double sensitivity = 50, bool adaptive = false)
        => new(new MotionSettings
        {
            Enabled = true,
            StabilizationPercent = stabilization,
            TremorSensitivityPercent = sensitivity,
            AdaptiveMode = adaptive,
            TemporalAlpha = 0.38
        });

    private static MotionFrame Frame(int index, double x, double y)
        => new(x, y, index * 8);
}
