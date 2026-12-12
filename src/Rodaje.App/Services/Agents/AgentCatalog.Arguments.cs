using System.Text.Json;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Agents;

internal static partial class AgentCatalog
{
    private static AgentException ArgumentsError(string message) => new(AgentErrorCodes.Arguments, message);

    private static void CheckArguments(JsonElement args, params string[] allowed)
    {
        if (args.ValueKind != JsonValueKind.Object)
        {
            throw ArgumentsError("Los argumentos deben ser un objeto JSON.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in args.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal) || !seen.Add(property.Name))
            {
                throw ArgumentsError($"El argumento «{property.Name}» sobra o está repetido. "
                    + (allowed.Length == 0 ? "No admite argumentos." : $"Admite: {string.Join(", ", allowed)}."));
            }
        }
    }

    private static JsonElement Required(JsonElement args, string name) => args.TryGetProperty(name, out JsonElement value)
        ? value : throw ArgumentsError($"Falta el argumento «{name}».");

    private static string Text(JsonElement args, string name) => ReadText(Required(args, name), name);

    private static string ReadText(JsonElement value, string name) => value.ValueKind == JsonValueKind.String
        ? value.GetString()! : throw ArgumentsError($"«{name}» debe ser un texto.");

    private static string? OptionalText(JsonElement args, string name) => args.TryGetProperty(name, out JsonElement value)
        ? ReadText(value, name) : null;

    private static double Number(JsonElement args, string name)
    {
        JsonElement value = Required(args, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number)
            ? number : throw ArgumentsError($"«{name}» debe ser un número finito.");
    }

    private static int? OptionalInteger(JsonElement args, string name)
    {
        if (!args.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number > 0
            ? number : throw ArgumentsError($"«{name}» debe ser un entero positivo.");
    }

    private static bool Boolean(JsonElement args, string name) => Required(args, name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw ArgumentsError($"«{name}» debe ser true o false."),
    };

    private static string[] Texts(JsonElement args, string name)
    {
        JsonElement value = Required(args, name);
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw ArgumentsError($"«{name}» debe ser una lista de textos.");
        }

        return [.. value.EnumerateArray().Select(item => ReadText(item, name))];
    }

    private static Time Seconds(JsonElement args, string name, Sequence sequence)
    {
        try
        {
            return SourceSeconds(args, name).SnapToFrame(sequence.FrameRate);
        }
        catch (OverflowException)
        {
            throw ArgumentsError($"«{name}» está fuera del rango de tiempo.");
        }
    }

    private static Time SourceSeconds(JsonElement args, string name)
    {
        double seconds = Number(args, name);
        if (seconds < 0 || seconds >= (double)long.MaxValue / Time.TicksPerSecond)
        {
            throw ArgumentsError($"«{name}» está fuera del rango de tiempo.");
        }

        try
        {
            return Time.FromSeconds(seconds);
        }
        catch (OverflowException)
        {
            throw ArgumentsError($"«{name}» está fuera del rango de tiempo.");
        }
    }

    private static Time? OptionalSeconds(JsonElement args, string name, Sequence sequence) => args.TryGetProperty(name, out _)
        ? Seconds(args, name, sequence) : null;

    private static Clip FindClip(AgentEditContext ctx, string id) => ctx.Sequence.FindClip(id)?.Clip
        ?? throw ArgumentsError($"No existe el clip «{id}» en la secuencia.");

    private static MediaRef FindMedia(Project project, string id) => project.FindMedia(id)
        ?? throw ArgumentsError($"No existe el medio «{id}» en el proyecto.");

    private static void Completed(bool success, string message)
    {
        if (!success)
        {
            throw new AgentException(AgentErrorCodes.NotPossible, message);
        }
    }

    private static void Completed(string? reason)
    {
        if (reason is not null)
        {
            throw new AgentException(AgentErrorCodes.NotPossible, reason);
        }
    }
}
