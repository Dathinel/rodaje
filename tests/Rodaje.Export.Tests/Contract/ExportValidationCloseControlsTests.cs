using Rodaje.Export.Tests.Support;
using Rodaje.Media.Export;

namespace Rodaje.Export.Tests.Contract;

public sealed class ExportValidationCloseControlsTests
{
    [Fact]
    public void Valid_gop_and_loudness_boundaries_are_still_accepted()
    {
        ExportSettings baseSettings = ExportPresets.YouTube1080p.Settings;
        ExportSettings settings = baseSettings with
        {
            Video = baseSettings.Video! with
            {
                Gop = new GopSettings { KeyframeSeconds = 2, Length = 48, BFrames = 4, References = 0 },
            },
            Audio = baseSettings.Audio! with { Loudness = new LoudnessTarget(-70, -20) },
        };

        IReadOnlyList<ExportProblem> problems = ExportSettingsValidator.Validate(settings, TestEncoders.H264Nvenc, TestEncoders.AacMf);

        Assert.Empty(problems);
    }
}
