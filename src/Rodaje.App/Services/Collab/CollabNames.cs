namespace Rodaje.App.Services.Collab;

/// <summary>Claves y nombres de la sala: lo que se acepta y cómo se limpia lo que escribe la persona.</summary>
public static class CollabNames
{
    public const int MaxAlias = 40;

    public static bool IsKey(string? s) => s is { Length: 64 } && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static bool IsAlias(string? s) => s is { Length: >= 1 and <= MaxAlias } && !s.Any(char.IsControl);

    /// <summary>Otra clave de la sala ya usa ese nombre (sin distinguir mayúsculas): el nombre solo no dice quién es.</summary>
    public static bool AliasTaken(string alias, string key, IEnumerable<RoomMember> members) =>
        members.Any(m => m.Key != key && string.Equals(m.Alias, alias, StringComparison.OrdinalIgnoreCase));

    /// <summary>El nombre para una aprobación: con las cuatro palabras de su clave si otra persona de la sala se llama igual.</summary>
    public static string Label(RoomMember member, IReadOnlyCollection<RoomMember> members) =>
        AliasTaken(member.Alias, member.Key, members) ? $"{member.Alias} ({member.Phrase})" : member.Alias;

    /// <summary>Quita espacios y caracteres de control; <c>null</c> si queda vacío o pasa de 40 caracteres.</summary>
    public static string? NormalizeAlias(string? raw)
    {
        if (raw is null)
        {
            return null;
        }

        string clean = string.Join(' ', new string([.. raw.Where(c => !char.IsControl(c) || char.IsWhiteSpace(c))])
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return IsAlias(clean) ? clean : null;
    }
}
