using System.Text.Json.Nodes;

namespace Rodaje.Packages.Content;

/// <summary>El valor por defecto de un parámetro: lo que el cuerpo de la plantilla trae en su primer destino.</summary>
public static class TemplateDefaults
{
    public static JsonNode? Of(TemplateDocument document, TemplateParameter parameter)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(parameter);
        return document.CopyDefault(parameter.Targets[0]);
    }
}
