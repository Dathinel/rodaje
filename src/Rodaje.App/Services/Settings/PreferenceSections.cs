namespace Rodaje.App.Services.Settings;

/// <summary>Orden de las páginas de Preferencias. Los identificadores se guardan en los atajos de cada usuario.</summary>
public static class PreferenceSections
{
    public static IReadOnlyList<(string Id, string Name, string Description)> All { get; } =
    [
        ("view.preferences.general", "General", "Autoguardado, actualizaciones, capturas, carpetas, mapeo de rutas y duración de imágenes."),
        ("view.preferences.performance", "Rendimiento", "Generar proxies, usar el proxy en la vista previa, GPU, tarjeta gráfica, HDR, 10 bits y render en caché."),
        ("view.preferences.keyboard", "Teclado", "Elige el estilo de teclado Rodaje, Ágil o Clásico."),
        ("view.preferences.personalization", "Personalización", "Apariencia, acento, relieve suave en los controles, escala, texto, espacio de trabajo, proyecto nuevo y perfil."),
        ("view.preferences.themes", "Temas", "Edita colores, comprueba el contraste, importa o exporta un tema."),
        ("view.preferences.collaboration", "Colaboración", "Nombre en la sala, relé, copias y límite de originales."),
        ("view.preferences.agents", "Agentes", "Control local por IA, MCP, API, CLI, carpetas autorizadas y registro de órdenes."),
    ];
}
