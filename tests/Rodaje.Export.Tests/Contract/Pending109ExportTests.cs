using Rodaje.Export.Running;
using Rodaje.Export.Tests.Running;
using Rodaje.Export.Tests.Support;
using Rodaje.Core.Timing;
using Rodaje.Media.Export;

namespace Rodaje.Export.Tests.Contract;

public sealed class Pending109ExportTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(7999)]
    [InlineData(192001)]
    public void PCM_rechaza_la_tasa_fuera_del_rango_de_la_mezcla(int rate)
    {
        var settings = new ExportSettings { Container = ExportContainer.Wav, Audio = new AudioExportSettings { Codec = ExportCodec.Pcm, SampleRate = rate, RateControl = new RateControl { Mode = RateControlMode.Lossless } } };
        Assert.Empty(ExportSettingsValidator.Validate(settings with { Audio = settings.Audio with { SampleRate = 48000 } }, null, TestEncoders.Pcm24));
        Assert.NotEmpty(ExportSettingsValidator.Validate(settings, null, TestEncoders.Pcm24));
        var request = new ExportRequest(ExportPlanTests.Project(Time.FromSeconds(2)), "sec", "salida.wav", settings);
        Assert.Throws<ExportException>(() => ExportPlan.Create(request, [TestEncoders.Pcm24]));
    }
}
