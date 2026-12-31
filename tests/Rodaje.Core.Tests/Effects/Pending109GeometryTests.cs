using Rodaje.Core.Effects;

namespace Rodaje.Core.Tests.Effects;

public sealed class Pending109GeometryTests
{
    [Fact]
    public void Una_curva_con_abscisas_subnormales_sigue_siendo_finita()
    {
        const string curve = "0,0;1E-45,0.5;1,1";
        Assert.True(double.IsFinite(ToneCurve.Parse(curve).Evaluate(0.5)));
        Assert.All(ToneCurve.Table(curve + "|||"), value => Assert.True(float.IsFinite(value) && value is >= 0 and <= 1));
    }

    [Theory]
    [InlineData(9, 9, 1.5)]
    [InlineData(1920, 1080, 4)]
    public void El_contorno_de_una_cruz_conserva_sus_cuatro_brazos(int width, int height, double tolerance)
    {
        byte[] gray = new byte[width * height];
        int cx = width / 2, cy = height / 2;
        for (int i = -4; i <= 4; i++)
        {
            gray[(cy * width) + cx + i] = 255;
            gray[((cy + i) * width) + cx] = 255;
        }
        MaskVertex[] contour = MaskContour.Trace(gray, width, height, tolerance: tolerance);
        Assert.True(contour.Length >= 4);
        Assert.True(contour.Min(v => v.Point.X) * width <= cx - 3.4);
        Assert.True(contour.Max(v => v.Point.X) * width >= cx + 4.4);
        Assert.True(contour.Min(v => v.Point.Y) * height <= cy - 3.4);
        Assert.True(contour.Max(v => v.Point.Y) * height >= cy + 4.4);
    }
}
