namespace Rodaje.App.Services.Agents;

/// <summary>El catálogo cerrado de órdenes de la v1. La versión cambia solo si se quita algo o cambia de sentido.</summary>
internal static partial class AgentCatalog
{
    public const int ApiVersion = 1;

    public static IReadOnlyList<AgentOrder> Orders { get; } = [];

    public static AgentOrder? Find(string name) => Orders.FirstOrDefault(o => o.Name == name);
}
