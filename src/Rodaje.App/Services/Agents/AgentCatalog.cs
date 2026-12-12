namespace Rodaje.App.Services.Agents;

/// <summary>El catálogo cerrado de órdenes de la v1. La versión cambia solo si se quita algo o cambia de sentido.</summary>
internal static partial class AgentCatalog
{
    public const int ApiVersion = 1;

    public static IReadOnlyList<AgentOrder> Orders { get; } = Array.AsReadOnly<AgentOrder>(
    [
        StateOrder(), SequenceOrder(), OrdersOrder(), EffectsOrder(), NewProjectOrder(), OpenProjectOrder(), SaveProjectOrder(),
        ImportOrder(), RemoveMediaOrder(), AppendOrder(), SplitOrder(), TrimOrder(), MoveOrder(), DeleteOrder(),
        TransitionOrder(), AddEffectOrder(), ParameterOrder(), TitleOrder(), ExportOrder(),
        JobStateOrder(), JobsOrder(), CancelJobOrder(), UndoOrder(), RedoOrder(),
    ]);

    public static AgentOrder? Find(string name) => Orders.FirstOrDefault(o => o.Name == name);
}
