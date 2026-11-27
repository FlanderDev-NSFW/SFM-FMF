using System;

namespace FMF.Logic
{
    /// <summary>
    /// The - / + steps of a number setting with a range in the Settings tab: whole numbers move by 1 (by a round 1/50 of a wide
    /// range), decimals by a round 1/40 of the range (0.025 for 0..1, 0.25 for 0..10), clamped to the range.
    /// </summary>
    public static class SettingSteps
    {
        public static double Step(double min, double max, bool whole)
        {
            double span = Math.Abs(max - min);
            if (span <= 0) return whole ? 1 : 0.1;
            if (whole) return Math.Max(1, Round(span / 50));
            return Round(span / 40);
        }

        /// <summary>The value one step up (+1) or down (-1), snapped to the step's grid from <paramref name="min"/> and clamped.</summary>
        public static double Next(double value, double min, double max, bool whole, int direction)
        {
            double step = Step(min, max, whole);
            double snapped = min + Math.Round((value - min) / step) * step;
            double next = snapped + Math.Sign(direction) * step;
            if (Math.Abs(snapped - value) > step * 1e-6 && Math.Sign(snapped - value) == Math.Sign(direction)) next = snapped; // off-grid: to the grid first
            next = Math.Max(Math.Min(min, max), Math.Min(Math.Max(min, max), next));
            return whole ? Math.Round(next) : Math.Round(next, 6);
        }

        /// <summary>1, 2, 2.5 or 5 times a power of ten, the nearest at or below <paramref name="x"/>.</summary>
        private static double Round(double x)
        {
            double p = Math.Pow(10, Math.Floor(Math.Log10(x)));
            double m = x / p;
            return (m >= 5 ? 5 : m >= 2.5 ? 2.5 : m >= 2 ? 2 : 1) * p;
        }
    }
}
