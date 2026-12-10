using Rodaje.App.Services.Inspector;

namespace Rodaje.App.Tests.Inspector;

public class KeyframeHintTests
{
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    public void OnlyExplainsDisabledAnimationOutsideTheClip(bool inside, bool animated, bool shown)
    {
        const string note = "Está desactivado.";
        Assert.Equal(shown ? KeyframeHint.OutsideClip + " " + note : note, KeyframeHint.Prepend(note, inside, animated));
        Assert.Equal(shown ? KeyframeHint.OutsideClip : "", KeyframeHint.Prepend("", inside, animated));
    }
}
