using VistaDock.Core.Dock;

namespace VistaDock.Core.Tests;

public sealed class FisheyeCurveTests
{
    private static readonly FisheyeParams DefaultParams = new(
        Enabled: true,
        MaxMagnification: 1.8,
        Radius: 120,
        CurveIntensity: 1.35,
        NeighborInfluence: 1.0,
        MaxDockExpansion: 1.9);

    [Fact]
    public void CenterIcon_ReachesMaxMagnificationAndIsSymmetric()
    {
        double center = FisheyeCurve.ComputeScale(0, DefaultParams);
        double left = FisheyeCurve.ComputeScale(-40, DefaultParams);
        double right = FisheyeCurve.ComputeScale(40, DefaultParams);
        double outside = FisheyeCurve.ComputeScale(130, DefaultParams);

        Assert.Equal(1.8, center, 3);
        Assert.Equal(left, right, 5);
        Assert.True(left > 1.0 && left < center);
        Assert.Equal(1.0, outside);
    }

    [Fact]
    public void DisabledMagnification_AlwaysReturnsUnitScale()
    {
        var disabled = DefaultParams with { Enabled = false };
        var scales = FisheyeCurve.ComputeAllScales([100, 160, 220, 280], 160, disabled);

        Assert.All(scales, s => Assert.Equal(1.0, s));
    }

    [Fact]
    public void NeighboringIcons_ProgressivelyDecreaseWithDistance()
    {
        var centers = new double[] { 100, 158, 216, 274, 332 };
        var scales = FisheyeCurve.ComputeAllScales(centers, 158, DefaultParams);

        Assert.True(scales[1] > scales[2]);
        Assert.True(scales[2] > scales[3]);
        Assert.Equal(1.0, scales[4]);
    }

    [Fact]
    public void PlateauZoom_HoldsPeakAcrossInnerPlateauZone()
    {
        var plateau = DefaultParams with { ZoomStyle = "plateau" };
        double center = FisheyeCurve.ComputeScale(0, plateau);
        double nearPlateau = FisheyeCurve.ComputeScale(25, plateau); // within 30% of 120px = 36px
        double outer = FisheyeCurve.ComputeScale(80, plateau);

        Assert.Equal(1.8, center, 3);
        Assert.Equal(1.8, nearPlateau, 3);
        Assert.True(outer > 1.0 && outer < 1.8);
    }
}
