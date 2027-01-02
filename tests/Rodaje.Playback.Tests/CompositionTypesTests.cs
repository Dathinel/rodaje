using Rodaje.Core.Effects;
using Rodaje.Core.Timing;
using Rodaje.Playback.Composition;

namespace Rodaje.Playback.Tests;

/// <summary>Comportamiento de los tipos que el motor entrega al render: anclaje de esquinas, forma, estabilización, capas y composición.</summary>
public sealed class CompositionTypesTests
{
    private static DecodedFrame NewFrame() => new(0, Time.Zero, Time.FromTicks(1), null, 0);

    private static LayerFrame NewLayer(int trackIndex = 0, string clipId = "clip") =>
        new(trackIndex, clipId, NewFrame(), LayerTransform.Identity);

    [Theory]
    [InlineData(1, 0, 0, 0, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 0, 0, 1)]
    [InlineData(0, 0, 0, 0, 0, 1, 0, 0)]
    public void LayerCornerPin_IsNone_SoloSinNingunaEsquinaCorrida(double tlx, double tly, double trx, double try_, double brx, double bry, double blx, double bly)
    {
        Assert.True(default(LayerCornerPin).IsNone);
        Assert.True(new LayerCornerPin(0, 0, 0, 0, 0, 0, 0, 0).IsNone);
        Assert.False(new LayerCornerPin(tlx, tly, trx, try_, brx, bry, blx, bly).IsNone);
    }

    [Fact]
    public void LayerCornerPin_Warp_SinAnclaje_DevuelveNulo()
    {
        Assert.Null(default(LayerCornerPin).Warp(100, 50));
        Assert.Null(new LayerCornerPin(0, 0, 0, 0, 0, 0, 0, 0).Warp(100, 50));
    }

    [Theory]
    [InlineData(5, 5, -5, 5, -5, -5, 5, -5, 100, 100)]
    [InlineData(10, 5, 0, 0, 0, 0, 0, 0, 100, 50)]
    public void LayerCornerPin_Warp_ConCuadrilateroConvexo_LlevaElRectanguloALasEsquinas(
        double tlx, double tly, double trx, double try_, double brx, double bry, double blx, double bly, int width, int height)
    {
        LayerCornerPin pin = new(tlx, tly, trx, try_, brx, bry, blx, bly);

        Homography? warp = pin.Warp(width, height);

        Assert.NotNull(warp);
        Assert.Equal((tlx, tly), Corner(warp, 0, 0));
        Assert.Equal((width + trx, try_), Corner(warp, width, 0));
        Assert.Equal((width + brx, height + bry), Corner(warp, width, height));
        Assert.Equal((blx, height + bly), Corner(warp, 0, height));
    }

    [Theory]
    [InlineData(150, 0, -150, 0, 0, 0, 0, 0)]
    [InlineData(0, 0, -200, 0, 0, 0, 0, 0)]
    public void LayerCornerPin_Warp_ConCuadrilateroCruzado_DevuelveNulo(double tlx, double tly, double trx, double try_, double brx, double bry, double blx, double bly)
    {
        LayerCornerPin pin = new(tlx, tly, trx, try_, brx, bry, blx, bly);

        Assert.Null(pin.Warp(100, 100));
    }

    [Theory]
    [InlineData(10, 10, -90, 10, -90, -90, 10, -90)]
    [InlineData(0, 0, -100, 0, -100, -100, 0, -100)]
    public void LayerCornerPin_Warp_ConCuadrilateroAplastado_DevuelveNulo(double tlx, double tly, double trx, double try_, double brx, double bry, double blx, double bly)
    {
        LayerCornerPin pin = new(tlx, tly, trx, try_, brx, bry, blx, bly);

        Assert.Null(pin.Warp(100, 100));
    }

    [Theory]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(0, double.PositiveInfinity, 0)]
    [InlineData(0, 0, double.NegativeInfinity)]
    public void LayerCornerPin_Warp_ConCoordenadasNoFinitas_DevuelveNulo(double topLeftX, double topLeftY, double topRightX)
    {
        LayerCornerPin pin = new(topLeftX, topLeftY, topRightX, 0, 0, 0, 0, 0);

        Assert.Null(pin.Warp(100, 100));
    }

    [Fact]
    public void LayerShape_None_EsElValorNeutroYElValorPorDefectoNo()
    {
        LayerShape none = LayerShape.None;

        Assert.Equal((0.0, 0.0, 1.0, 1.0, 0.0, 0.0), (none.AnchorX, none.AnchorY, none.ScaleX, none.ScaleY, none.SkewX, none.SkewY));
        Assert.False(none.FlipX || none.FlipY);
        Assert.True(none.IsNone);
        Assert.False(default(LayerShape).IsNone);
    }

    [Theory]
    [InlineData(1, 0, 1, 1, 0, 0, false, false)]
    [InlineData(0, 1, 1, 1, 0, 0, false, false)]
    [InlineData(0, 0, 2, 1, 0, 0, false, false)]
    [InlineData(0, 0, 1, 2, 0, 0, false, false)]
    [InlineData(0, 0, 1, 1, 3, 0, false, false)]
    [InlineData(0, 0, 1, 1, 0, 3, false, false)]
    [InlineData(0, 0, 1, 1, 0, 0, true, false)]
    [InlineData(0, 0, 1, 1, 0, 0, false, true)]
    public void LayerShape_ConCualquierCambio_NoEsNone(double anchorX, double anchorY, double scaleX, double scaleY, double skewX, double skewY, bool flipX, bool flipY)
    {
        LayerShape shape = new(anchorX, anchorY, scaleX, scaleY, skewX, skewY, flipX, flipY);

        Assert.False(shape.IsNone);
    }

    [Fact]
    public void LayerStabilization_Scale_EsLaLongitudDelVector()
    {
        Assert.Equal(5, new LayerStabilization(3, 4, 10, 20).Scale, 9);
        Assert.Equal(1, new LayerStabilization(1, 0, 0, 0).Scale, 9);
        Assert.Equal(0, new LayerStabilization(0, 0, 0, 0).Scale, 9);
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 90)]
    [InlineData(-1, 0, 180)]
    [InlineData(0, -1, -90)]
    [InlineData(1, -1, -45)]
    [InlineData(0, 0, 0)]
    public void LayerStabilization_RotationDegrees_UsaAtan2(double a, double b, double expected)
    {
        Assert.Equal(expected, new LayerStabilization(a, b, 0, 0).RotationDegrees, 9);
    }

    [Fact]
    public void StabilizationTrack_SinCuadros_Lanza()
    {
        Assert.Throws<ArgumentNullException>(() => new StabilizationTrack(0, null!));
        ArgumentException error = Assert.Throws<ArgumentException>(() => new StabilizationTrack(0, []));

        Assert.Equal("frames", error.ParamName);
    }

    [Fact]
    public void StabilizationTrack_At_DentroDelTramo_DevuelveElCuadroDeEseIndice()
    {
        StabilizationTrack track = new(10, [new LayerStabilization(1, 0, 0, 0), new LayerStabilization(2, 0, 0, 0), new LayerStabilization(3, 0, 0, 0)]);

        Assert.Equal(1, track.At(10).A);
        Assert.Equal(2, track.At(11).A);
        Assert.Equal(3, track.At(12).A);
    }

    [Fact]
    public void StabilizationTrack_At_FueraDelTramo_DevuelveElBorde()
    {
        StabilizationTrack track = new(10, [new LayerStabilization(1, 0, 0, 0), new LayerStabilization(2, 0, 0, 0), new LayerStabilization(3, 0, 0, 0)]);

        Assert.Equal(1, track.At(9).A);
        Assert.Equal(1, track.At(-1000).A);
        Assert.Equal(3, track.At(13).A);
        Assert.Equal(3, track.At(long.MaxValue).A);
    }

    [Fact]
    public void StabilizationTrack_At_ConUnSoloCuadro_DevuelveSiempreEse()
    {
        StabilizationTrack track = new(-5, [new LayerStabilization(7, 0, 0, 0)]);

        Assert.Equal(7, track.At(-100).A);
        Assert.Equal(7, track.At(-5).A);
        Assert.Equal(7, track.At(100).A);
    }

    [Theory]
    [InlineData("clipId")]
    [InlineData("frame")]
    [InlineData("content")]
    [InlineData("nested")]
    public void LayerFrame_SinArgumentoObligatorio_LanzaArgumentNullException(string parametro)
    {
        using DecodedFrame frame = NewFrame();

        ArgumentNullException error = Assert.Throws<ArgumentNullException>(() => parametro switch
        {
            "clipId" => new LayerFrame(0, null!, frame, LayerTransform.Identity),
            "frame" => new LayerFrame(0, "clip", (DecodedFrame)null!, LayerTransform.Identity),
            "content" => new LayerFrame(0, "clip", (GeneratedContent)null!, LayerTransform.Identity),
            _ => new LayerFrame(0, "clip", (IReadOnlyList<LayerFrame>)null!, LayerTransform.Identity),
        });

        Assert.Equal(parametro, error.ParamName);
    }

    [Theory]
    [InlineData(-90)]
    [InlineData(1)]
    [InlineData(45)]
    [InlineData(360)]
    public void LayerFrame_ConRotacionInvalida_Lanza(int rotation)
    {
        using DecodedFrame frame = NewFrame();

        ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(
            () => new LayerFrame(0, "clip", frame, LayerTransform.Identity, new Rational(1, 1), rotation));

        Assert.Equal("rotation", error.ParamName);
        Assert.Equal(rotation, error.ActualValue);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void LayerFrame_ConRotacionValida_SeAcepta(int rotation)
    {
        using LayerFrame layer = new(0, "clip", NewFrame(), LayerTransform.Identity, new Rational(1, 1), rotation);

        Assert.Equal(rotation, layer.Rotation);
    }

    [Fact]
    public void LayerFrame_IsPlain_SinNada()
    {
        using LayerFrame plain = NewLayer();

        Assert.True(plain.IsPlain);
    }

    [Theory]
    [InlineData("efectos")]
    [InlineData("mezcla")]
    [InlineData("transición")]
    [InlineData("anidada")]
    [InlineData("anidada sin capas")]
    [InlineData("desenfoque")]
    [InlineData("desenfoque sin muestras")]
    public void LayerFrame_IsPlain_FalsoConAlgoMasQueElCuadro(string que)
    {
        using LayerFrame layer = LayerWith(que);

        Assert.False(layer.IsPlain);
    }

    [Fact]
    public void LayerFrame_Dispose_LibraSuCuadroLasCapasAnidadasYLaEntranteDeLaTransicion()
    {
        DecodedFrame incomingFrame = NewFrame();
        LayerFrame incoming = new(1, "entra", incomingFrame, LayerTransform.Identity);
        DecodedFrame grandchildFrame = NewFrame();
        LayerFrame grandchild = new(0, "nieta", grandchildFrame, LayerTransform.Identity);
        LayerFrame child = new(0, "hija", [grandchild], LayerTransform.Identity);
        LayerFrame outer = new(0, "madre", [child], LayerTransform.Identity)
        {
            Transition = new LayerTransition(1, 0.5f, default, incoming),
        };
        DecodedFrame childFrame = child.Frame;
        DecodedFrame outerFrame = outer.Frame;
        Assert.False(outerFrame.IsReleased || childFrame.IsReleased || grandchildFrame.IsReleased || incomingFrame.IsReleased);

        outer.Dispose();

        Assert.True(outerFrame.IsReleased);
        Assert.True(childFrame.IsReleased);
        Assert.True(grandchildFrame.IsReleased);
        Assert.True(incomingFrame.IsReleased);
    }

    [Fact]
    public void CompositionFrame_SinListaDeCapas_Lanza()
    {
        ArgumentNullException error = Assert.Throws<ArgumentNullException>(() => new CompositionFrame(Time.Zero, 1920, 1080, null!));

        Assert.Equal("layers", error.ParamName);
    }

    [Fact]
    public void CompositionFrame_Dispose_LibraTodasLasCapasConLoQueCuelgaDeEllas()
    {
        DecodedFrame bottomFrame = NewFrame();
        DecodedFrame nestedFrame = NewFrame();
        DecodedFrame incomingFrame = NewFrame();
        LayerFrame nested = new(1, "compuesta", [new LayerFrame(0, "hija", nestedFrame, LayerTransform.Identity)], LayerTransform.Identity);
        LayerFrame withTransition = new(2, "transición", NewFrame(), LayerTransform.Identity)
        {
            Transition = new LayerTransition(1, 0.5f, default, new LayerFrame(2, "entra", incomingFrame, LayerTransform.Identity)),
        };
        CompositionFrame composition = new(Time.Zero, 1920, 1080, [new LayerFrame(0, "base", bottomFrame, LayerTransform.Identity), nested, withTransition]);
        DecodedFrame nestedOuterFrame = nested.Frame;
        DecodedFrame outgoingFrame = withTransition.Frame;

        composition.Dispose();

        Assert.True(bottomFrame.IsReleased);
        Assert.True(nestedOuterFrame.IsReleased);
        Assert.True(nestedFrame.IsReleased);
        Assert.True(outgoingFrame.IsReleased);
        Assert.True(incomingFrame.IsReleased);
    }

    private static LayerFrame LayerWith(string que) => que switch
    {
        "efectos" => new LayerFrame(0, que, NewFrame(), LayerTransform.Identity) { Effects = [new LayerEffect(1, default, null)] },
        "mezcla" => new LayerFrame(0, que, NewFrame(), LayerTransform.Identity) { Blend = BlendMode.Multiply },
        "transición" => new LayerFrame(0, que, NewFrame(), LayerTransform.Identity) { Transition = new LayerTransition(1, 0.5f, default, NewLayer(1, "entra")) },
        "anidada" => new LayerFrame(0, que, [NewLayer(0, "hija")], LayerTransform.Identity),
        "anidada sin capas" => new LayerFrame(0, que, [], LayerTransform.Identity),
        "desenfoque" => new LayerFrame(0, que, NewFrame(), LayerTransform.Identity) { MotionSamples = [LayerTransform.Identity] },
        _ => new LayerFrame(0, que, NewFrame(), LayerTransform.Identity) { MotionSamples = [] },
    };

    private static (double X, double Y) Corner(Homography? warp, double x, double y)
    {
        (double X, double Y) mapped = warp!.Value.Apply(x, y);

        return (Math.Round(mapped.X, 4), Math.Round(mapped.Y, 4)); // Las esquinas van en float.
    }
}
