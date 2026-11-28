namespace VistaDock.Core.Dock;

public readonly record struct FisheyeParams(
    bool Enabled,
    double MaxMagnification,
    double Radius,
    double CurveIntensity,
    double NeighborInfluence,
    double MaxDockExpansion,
    string ZoomStyle = "bubble");

/// <summary>
/// Pure distance-based RocketDock fisheye magnification curve supporting Bubble and Plateau modes.
/// Shared in principle with the frontend requestAnimationFrame engine so curves are deterministic and testable.
/// </summary>
public static class FisheyeCurve
{
    public static double ComputeScale(double distance, FisheyeParams p)
    {
        if (!p.Enabled || string.Equals(p.ZoomStyle, "none", StringComparison.OrdinalIgnoreCase) || p.MaxMagnification <= 1.0 || p.Radius <= 1.0)
        {
            return 1.0;
        }

        double effectiveRadius = Math.Max(1.0, p.Radius * Math.Clamp(p.NeighborInfluence, 0.2, 2.0));
        double absDist = Math.Abs(distance);
        if (absDist >= effectiveRadius)
        {
            return 1.0;
        }

        bool isPlateau = string.Equals(p.ZoomStyle, "plateau", StringComparison.OrdinalIgnoreCase);
        double weight;
        if (isPlateau)
        {
            // RocketDock Plateau zoom: keeps icons within inner 30% of radius near peak zoom
            double plateauSpan = effectiveRadius * 0.30;
            if (absDist <= plateauSpan)
            {
                weight = 1.0;
            }
            else
            {
                double t = 1.0 - ((absDist - plateauSpan) / (effectiveRadius - plateauSpan));
                double cosineBell = 0.5 * (1.0 + Math.Cos(Math.PI * (1.0 - t)));
                weight = Math.Pow(cosineBell, Math.Clamp(p.CurveIntensity, 0.5, 3.0));
            }
        }
        else
        {
            double t = 1.0 - (absDist / effectiveRadius);
            // C1 smooth raised-cosine bell curve shaped by CurveIntensity (RocketDock Bubble)
            double cosineBell = 0.5 * (1.0 + Math.Cos(Math.PI * (1.0 - t)));
            double gamma = Math.Clamp(p.CurveIntensity, 0.5, 3.0);
            weight = Math.Pow(cosineBell, gamma);
        }

        double ceiling = Math.Min(Math.Clamp(p.MaxMagnification, 1.0, 2.6), Math.Clamp(p.MaxDockExpansion, 1.0, 2.6));
        return 1.0 + (ceiling - 1.0) * weight;
    }

    public static IReadOnlyList<double> ComputeAllScales(
        IReadOnlyList<double> itemCenters,
        double? pointerAxisCoord,
        FisheyeParams p)
    {
        var result = new double[itemCenters.Count];
        if (!pointerAxisCoord.HasValue || !p.Enabled)
        {
            Array.Fill(result, 1.0);
            return result;
        }

        double cursor = pointerAxisCoord.Value;
        for (int i = 0; i < itemCenters.Count; i++)
        {
            result[i] = ComputeScale(itemCenters[i] - cursor, p);
        }
        return result;
    }
}
