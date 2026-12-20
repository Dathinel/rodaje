using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.App.Services.Titles;
using Rodaje.Core.Model;
using Rodaje.Packages.Content;

namespace Rodaje.App.Services.MotionTemplates;

/// <summary>
/// De un <c>rodaje.template</c> de títulos a lo que guarda el clip (D-064): instancia con <c>Rodaje.Packages</c> y entrega
/// a Core las capas ya hechas. Cambiar un valor y «Actualizar a X» pasan por aquí.
/// </summary>
public static class TemplateInstances
{
    /// <summary>El generador de un clip nuevo con los valores por defecto.</summary>
    /// <exception cref="PackageContentException">El documento no es una plantilla de títulos válida.</exception>
    public static ClipGenerator NewGenerator(MotionTemplateEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new ClipGenerator
        {
            Kind = GeneratorKinds.Template,
            Template = Create(entry.Document, entry.DocumentText, entry.ProjectSource, entry.Name, new Dictionary<string, JsonElement>()),
        };
    }

    /// <exception cref="PackageContentException">Un valor no corresponde a su parámetro o la plantilla no es de títulos.</exception>
    public static GeneratorTemplate Create(TemplateDocument document, string documentText, string? source, string name,
        IReadOnlyDictionary<string, JsonElement> values)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(values);
        if (document.Kind != TemplateKind.Title)
        {
            throw new PackageContentException("La plantilla no es de títulos.");
        }

        return new GeneratorTemplate
        {
            Source = source,
            Name = name,
            MinSeconds = document.MinSeconds,
            Document = documentText,
            Values = new Dictionary<string, JsonElement>(values),
            Layers = Layers(document, values, source),
        };
    }

    /// <summary>Las capas con esos valores, listas para <c>TemplateEdits.SetValues</c>.</summary>
    /// <exception cref="PackageContentException">Un valor no corresponde a su parámetro.</exception>
    public static List<TemplateLayer> Layers(TemplateDocument document, IReadOnlyDictionary<string, JsonElement> values, string? source)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(values);
        TemplateInstance instance = TemplateInstantiator.Instantiate(document, values.ToDictionary(p => p.Key, p => AsNode(p.Value)));
        return [.. instance.Layers.Select(l => new TemplateLayer
        {
            Id = l.Id,
            Text = l.Text,
            Style = TitleStyles.FromPreset(l.Style, source),
            Box = l.Box is { } box ? new TextFrame { WidthFraction = box.WidthFraction } : null,
            X = l.X,
            Y = l.Y,
            Start = l.Start,
            End = l.End,
        })];
    }

    /// <summary>Los valores del clip con <paramref name="id"/> cambiado a <paramref name="value"/>.</summary>
    public static Dictionary<string, JsonElement> With(IReadOnlyDictionary<string, JsonElement> values, string id, JsonNode value)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(value);
        return new Dictionary<string, JsonElement>(values) { [id] = JsonElement.Parse(value.ToJsonString()) };
    }

    /// <summary>Lo que vale hoy un parámetro: el valor puesto o, si no hay, el de la plantilla.</summary>
    public static JsonNode? Current(TemplateDocument document, IReadOnlyDictionary<string, JsonElement> values, TemplateParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(parameter);
        return values.TryGetValue(parameter.Id, out JsonElement value) ? AsNode(value) : TemplateDefaults.Of(document, parameter);
    }

    /// <summary>
    /// «Actualizar a X»: la plantilla <paramref name="newer"/> con los valores de <paramref name="current"/> cuyo id siga
    /// existiendo y siga valiendo. <c>Reset</c> nombra los que volvieron a su defecto.
    /// </summary>
    /// <exception cref="PackageContentException">La plantilla nueva no es de títulos.</exception>
    public static (GeneratorTemplate Template, IReadOnlyList<string> Reset) Update(GeneratorTemplate current, MotionTemplateEntry newer)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(newer);
        Dictionary<string, TemplateParameter> old = Parameters(current.Document);
        var kept = new Dictionary<string, JsonElement>();
        var reset = new List<string>();
        foreach ((string id, JsonElement value) in current.Values)
        {
            // Mismo id y mismo tipo, y válido junto a los ya conservados (un tamaño y un borde pueden chocar entre sí).
            kept[id] = value;
            if (newer.Document.Parameters.FirstOrDefault(p => p.Id == id) is not { } parameter
                || (old.TryGetValue(id, out TemplateParameter? before) && before.Type != parameter.Type)
                || !IsValid(newer.Document, kept))
            {
                kept.Remove(id);
                reset.Add(old.TryGetValue(id, out TemplateParameter? named) ? named.Label : id);
            }
        }

        return (Create(newer.Document, newer.DocumentText, newer.ProjectSource, newer.Name, kept), reset);
    }

    // Los valores del clip son JsonElement independientes. No hace falta escribirlos como texto y
    // volver a analizarlos en cada refresco. Cada consumidor recibe un nodo nuevo que puede modificar.
    private static JsonNode? AsNode(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => JsonObject.Create(value),
        JsonValueKind.Array => JsonArray.Create(value),
        JsonValueKind.Null => null,
        _ => JsonValue.Create(value),
    };

    private static bool IsValid(TemplateDocument document, Dictionary<string, JsonElement> values)
    {
        try
        {
            _ = TemplateInstantiator.Instantiate(document, values.ToDictionary(p => p.Key, p => AsNode(p.Value)));
            return true;
        }
        catch (PackageContentException)
        {
            return false;
        }
    }

    private static Dictionary<string, TemplateParameter> Parameters(string documentText)
    {
        try
        {
            return ContentReaders.ReadTemplate(documentText).Parameters.ToDictionary(p => p.Id);
        }
        catch (PackageContentException)
        {
            return [];
        }
    }
}
