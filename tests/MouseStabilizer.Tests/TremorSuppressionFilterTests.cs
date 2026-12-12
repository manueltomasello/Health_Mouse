using MouseStabilizer.Core.Algorithms;
using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Tests;

/// <summary>
/// Scenario realistico: tremore 4-6 Hz sovrapposto a un raggiungimento volontario
/// (profilo minimum-jerk, 400 px in 600 ms) e a una correzione fine lenta.
/// </summary>
public sealed class TremorSuppressionFilterTests
{
    [Theory]
    [InlineData(125, 8, 4.0)]
    [InlineData(125, 8, 6.0)]
    [InlineData(1000, 8, 5.0)]
    [InlineData(1000, 15, 5.0)]
    public void RestingTremor_IsSuppressed(int rateHz, double amplitude, double tremorHz)
    {
        var trace = Simulate(rateHz, amplitude, tremorHz);
        var still = trace.Where(s => s.T is > 0.8 and < 1.5).ToList();

        double rawPeakToPeak = still.Max(s => s.RawX) - still.Min(s => s.RawX);
        double outPeakToPeak = still.Max(s => s.OutX) - still.Min(s => s.OutX);

        Assert.True(outPeakToPeak < Math.Max(0.5, rawPeakToPeak * 0.05),
            $"Tremore residuo {outPeakToPeak:F1} px vs grezzo {rawPeakToPeak:F1} px");
    }

    [Theory]
    [InlineData(125, 8, 5.0)]
    [InlineData(1000, 8, 5.0)]
    public void VoluntaryReach_StartsQuicklyAndArrives(int rateHz, double amplitude, double tremorHz)
    {
        var trace = Simulate(rateHz, amplitude, tremorHz);
        double baseline = trace.Where(s => s.T is > 0.8 and < 1.5).Average(s => s.OutX);

        double onset = trace.First(s => s.T > 1.5 && s.OutX - baseline > 10).T - 1.5;
        double arrival = trace.First(s => s.T > 1.5 && Math.Abs(s.OutX - 400) < 8).T - 1.5;

        Assert.True(onset < 0.25, $"Il cursore parte dopo {onset * 1000:F0} ms");
        Assert.True(arrival < 0.80, $"Il cursore arriva dopo {arrival * 1000:F0} ms (movimento: 600 ms)");
    }

    [Theory]
    [InlineData(6, 4.5)]
    [InlineData(10, 5.0)]
    [InlineData(15, 6.0)]
    public void SlowApproach_NeverMovesBackwards(double amplitude, double tremorHz)
    {
        // Mano a riposo con tremore, poi avvicinamento lento di 30 px in 2 s (come per centrare un pulsante)
        var settings = new MotionSettings { Enabled = true, TremorFrequencyHz = 5.0 };
        var filter = new TremorSuppressionFilter(settings);
        var random = new Random(3);
        double dt = 1.0 / 250, phase = 0, prevX = 0, prevY = 0;
        var outX = new List<double>();
        var stillX = new List<double>();
        var stillY = new List<double>();

        for (int i = 0; i < 250 * 6; i++)
        {
            double t = i * dt;
            phase += 2 * Math.PI * (tremorHz + 0.5 * Math.Sin(1.3 * t)) * dt;
            double a = amplitude * (1 + 0.3 * Math.Sin(0.7 * t));
            double x = MinJerk(t, 3, 2.0, 30) + a * Math.Sin(phase) + Gaussian(random) * 0.3;
            double y = 0.5 * a * Math.Sin(phase + 1.1);
            double dx = Math.Round(x - prevX), dy = Math.Round(y - prevY);
            prevX += dx; prevY += dy;

            filter.PushRawDelta(dx, dy, t);
            var output = filter.Update(t);
            if (t is > 1 and < 3) { stillX.Add(output.X); stillY.Add(output.Y); }
            if (t is > 3 and < 5.5) outX.Add(output.X);
        }

        Assert.True(stillX.Max() - stillX.Min() < 0.5 && stillY.Max() - stillY.Min() < 0.5,
            "Il cursore deve restare immobile a mano ferma");

        int reversals = 0, lastSign = 0;
        for (int i = 1; i < outX.Count; i++)
        {
            double step = outX[i] - outX[i - 1];
            if (Math.Abs(step) < 0.05) continue;
            int sign = Math.Sign(step);
            if (lastSign != 0 && sign != lastSign) reversals++;
            lastSign = sign;
        }
        Assert.Equal(0, reversals);
        Assert.True(outX[^1] - outX[0] > 5, "L'avvicinamento lento deve comunque muovere il cursore");
    }

    [Fact]
    public void SlowFineAdjustment_IsNotLost()
    {
        var trace = Simulate(1000, 8, 5.0);
        double finalX = trace.Where(s => s.T > 5.3).Average(s => s.OutX);
        Assert.InRange(finalX, 435, 445); // 400 + 40 px di correzione fine
    }

    [Fact]
    public void AdaptiveMode_ConvergesToActualTremorFrequency()
    {
        var trace = Simulate(1000, 8, 6.0, startHz: 5.0);
        Assert.InRange(trace[^1].TremorHz, 5.3, 6.5);
    }

    [Fact]
    public void ClickFreeze_IgnoresClickJerk()
    {
        var settings = new MotionSettings { Enabled = true, ClickFreezeMilliseconds = 150 };
        var filter = new TremorSuppressionFilter(settings);
        double t = 0;
        for (int i = 0; i < 200; i++, t += 0.004)
            filter.Update(t);

        filter.NotifyButton(t);
        for (int i = 0; i < 10; i++, t += 0.004)
        {
            filter.PushRawDelta(3, 0, t); // scatto del dito
            filter.Update(t);
        }
        for (int i = 0; i < 200; i++, t += 0.004)
            filter.Update(t);

        Assert.InRange(filter.Update(t).X, -0.5, 0.5);
    }

    [Fact]
    public void Disabled_PassesThrough()
    {
        var settings = new MotionSettings { Enabled = false };
        var filter = new TremorSuppressionFilter(settings);
        filter.PushRawDelta(12, -7, 0.01);
        var output = filter.Update(0.01);
        Assert.Equal(12, output.X, 6);
        Assert.Equal(-7, output.Y, 6);
    }

    private readonly record struct Sample(double T, double RawX, double OutX, double TremorHz);

    private static List<Sample> Simulate(int rateHz, double amplitude, double tremorHz, double startHz = 5.0)
    {
        var settings = new MotionSettings
        {
            SlowMotionGainPercent = 100, // qui verifichiamo l'inseguimento 1:1
            Enabled = true,
            StabilizationPercent = 55,
            TremorSensitivityPercent = 50,
            TremorFrequencyHz = startHz,
            AdaptiveMode = true,
            ClickFreezeMilliseconds = 150
        };
        var filter = new TremorSuppressionFilter(settings);
        var random = new Random(1);
        var result = new List<Sample>();

        double dt = 1.0 / rateHz;
        double phase = 0;
        double prevX = 0, prevY = 0;
        int count = (int)(6.0 * rateHz);

        for (int i = 0; i < count; i++)
        {
            double t = i * dt;
            double f = tremorHz + 0.4 * Math.Sin(2 * Math.PI * 0.2 * t);
            phase += 2 * Math.PI * f * dt;

            double intentX = MinJerk(t, 1.5, 0.6, 400) + MinJerk(t, 3.5, 1.5, 40);
            double intentY = MinJerk(t, 1.5, 0.6, -150);
            double x = intentX + amplitude * Math.Sin(phase) + Gaussian(random) * 0.3;
            double y = intentY + 0.5 * amplitude * Math.Sin(phase + 1.1) + Gaussian(random) * 0.3;

            // Il mouse riporta conteggi interi
            double dx = Math.Round(x - prevX);
            double dy = Math.Round(y - prevY);
            prevX += dx;
            prevY += dy;

            filter.PushRawDelta(dx, dy, t);
            var output = filter.Update(t);
            result.Add(new Sample(t, prevX, output.X, output.TremorHz));
        }

        return result;
    }

    private static double MinJerk(double t, double start, double duration, double distance)
    {
        if (t <= start) return 0;
        if (t >= start + duration) return distance;
        double u = (t - start) / duration;
        return distance * (10 * Math.Pow(u, 3) - 15 * Math.Pow(u, 4) + 6 * Math.Pow(u, 5));
    }

    private static double Gaussian(Random random)
    {
        double u1 = 1.0 - random.NextDouble();
        double u2 = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
