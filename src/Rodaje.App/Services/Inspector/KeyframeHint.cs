namespace Rodaje.App.Services.Inspector;

internal static class KeyframeHint
{
    public const string OutsideClip = "El cursor está fuera del clip: llévalo dentro para poner o cambiar keyframes.";

    public static string Prepend(string note, bool inside, bool animated) =>
        !inside && animated ? (OutsideClip + " " + note).TrimEnd() : note;
}
