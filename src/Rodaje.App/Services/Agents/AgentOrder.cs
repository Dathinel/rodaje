using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.App.Services.Settings;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Agents;

internal enum AgentOrderKind
{
    /// <summary>No cambia nada.</summary>
    Query,

    /// <summary>Un paso del historial; admite simulación.</summary>
    Edit,

    /// <summary>Archivos o historial (abrir, guardar, importar, exportar, deshacer).</summary>
    Action,
}

/// <summary>
/// Con qué se construye el comando de una orden de edición. <see cref="Project"/> es el proyecto vivo o, al simular, una
/// copia: el comando solo puede depender de lo que hay aquí y de los argumentos.
/// </summary>
internal sealed record AgentEditContext(Project Project, string SequenceId, AppSettings Settings, IIdGenerator Ids)
{
    public Sequence Sequence => Project.GetSequence(SequenceId);
}

/// <summary>Rutas que un agente puede tocar. Lanza <see cref="AgentException"/> con <c>fuera-de-carpeta</c>.</summary>
internal interface IAgentPaths
{
    /// <summary>Devuelve la ruta completa y normalizada si cae en una carpeta autorizada.</summary>
    string Authorize(string path);
}

/// <summary>Con qué corre una consulta o una acción. Siempre en el hilo de la interfaz.</summary>
internal sealed record AgentRunContext(EditorSession Session, AppSettings Settings, IAgentPaths Paths, bool Confirmed)
{
    /// <summary>Las acciones que crean un paso lo registran por identidad, sin inferirlo del historial.</summary>
    public Action<ICommand>? OwnStep { get; init; }
    public AgentJobs Jobs { get; init; } = new();
    public Views.Export.IExportRunner? ExportRunner { get; init; }
    public Func<string, CancellationToken, Rodaje.Media.Export.ExportReport>? InspectExport { get; init; }
}

/// <summary>
/// Una orden del catálogo (docs/api-agentes.md). Las de edición dan <see cref="Build"/>; las consultas y las acciones,
/// <see cref="Run"/>. Los argumentos mal formados o los ids que no existen lanzan <see cref="AgentException"/> con
/// <c>argumentos</c>; una acción que borra o sobrescribe sin <see cref="AgentRunContext.Confirmed"/> lanza
/// <c>requiere-confirmacion</c> antes de tocar nada.
/// </summary>
internal sealed record AgentOrder(string Name, AgentOrderKind Kind, string Summary, string Arguments)
{
    public Func<AgentEditContext, JsonElement, ICommand>? Build { get; init; }

    public Func<AgentRunContext, JsonElement, CancellationToken, Task<JsonObject>>? Run { get; init; }
}
