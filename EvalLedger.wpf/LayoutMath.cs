namespace EvalLedger.wpf;

internal static class LayoutMath
{
    public static int Clamp(int value, int minimum, int maximum) => Math.Max(minimum, Math.Min(maximum, value));
    public static double Clamp(double value, double minimum, double maximum) => Math.Max(minimum, Math.Min(maximum, value));
    public static bool IsFinite(double value) => !double.IsInfinity(value) && !double.IsNaN(value);
}
