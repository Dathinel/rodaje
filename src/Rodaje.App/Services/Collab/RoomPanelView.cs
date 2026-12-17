using System.Text;
using Dathinel.Sala;

namespace Rodaje.App.Services.Collab;

/// <summary>Lo que el panel de la sala decide sin WinUI: cuándo hace falta repintarlo y cómo se llaman sus botones.</summary>
public static class RoomPanelView
{
    /// <summary>
    /// Todo lo que el panel enseña, en un texto: si no cambia, no hay nada que repintar (repintar destruye los botones, y con
    /// ellos el foco del teclado y el menú «…» abierto). El diagnóstico de la conexión no entra: se cambia en su sitio.
    /// </summary>
    public static string Signature(RoomState state, IEnumerable<RoomNotice> notices, IEnumerable<UnsettledChange> unsettled, bool showUnsettled, string recoveryProblem, Rol defaultRole)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(unsettled);
        StringBuilder text = new();
        text.Append(state.Phase).Append('|').Append(state.IsHost).Append('|').Append(state.MyKey).Append('|').Append(state.MyRole)
            .Append('|').Append(state.StandbyKey).Append('|').Append(state.Problem).Append('|').Append(defaultRole)
            .Append('|').Append(showUnsettled).Append('|').Append(recoveryProblem).Append('\n');
        foreach (RoomRequest request in state.Requests)
        {
            text.Append("s:").Append(request).Append('\n');
        }

        foreach (RoomMember member in state.Members)
        {
            text.Append("m:").Append(member).Append('\n');
        }

        foreach (RoomNotice notice in notices)
        {
            text.Append("a:").Append(notice.At.UtcTicks).Append('|').Append(notice.IsProblem).Append('|').Append(notice.Text).Append('\n');
        }

        foreach (UnsettledChange change in unsettled)
        {
            text.Append("c:").Append(change.Id).Append('|').Append(change.Description).Append('|').Append(change.Reason).Append('\n');
        }

        return text.ToString();
    }

    // Los nombres accesibles llevan a quién o a qué se refieren: con varias tarjetas, un lector de pantalla las distingue.
    public static string RequestName(RoomRequest request, RoomState state) =>
        CollabNames.AliasTaken(request.Alias, request.Key, state.Members)
        || state.Requests.Any(r => r.Key != request.Key && string.Equals(r.Alias, request.Alias, StringComparison.OrdinalIgnoreCase))
            ? $"{request.Alias} ({request.Phrase})"
            : request.Alias;

    public static string ApproveEditName(string alias) => $"Dejar entrar a {alias} para editar";

    public static string ApproveViewName(string alias) => $"Dejar entrar a {alias} solo para mirar";

    public static string RejectName(string alias) => $"Rechazar a {alias}";

    public static string KeepName(string description) => $"Conservar como nuevo: {description}";

    public static string DiscardName(string description) => $"Descartar: {description}";
}

/// <summary>
/// Decide si el panel se repinta: no, si enseñaría lo mismo; y no mientras haya un menú abierto, porque repintar lo cierra a
/// medio elegir. Lo que llegue entonces queda pendiente y se pinta al cerrarse el menú.
/// </summary>
public sealed class RoomPanelRenderGate
{
    private string? _last;
    private int _holds;
    private bool _pending;

    public bool ShouldRender(string signature)
    {
        if (_holds > 0)
        {
            _pending = true;
            return false;
        }

        if (signature == _last)
        {
            return false;
        }

        _last = signature;
        return true;
    }

    /// <summary>Se abrió un menú del panel.</summary>
    public void Hold() => _holds++;

    /// <summary>Se cerró un menú; <see langword="true"/> si ya no queda ninguno y hay un repintado pendiente.</summary>
    public bool Release()
    {
        if (_holds > 0)
        {
            _holds--;
        }

        return TakePending();
    }

    /// <summary>El panel entero se cerró: ya no puede haber menús abiertos. <see langword="true"/> si quedó un repintado pendiente.</summary>
    public bool Reset()
    {
        _holds = 0;
        return TakePending();
    }

    private bool TakePending()
    {
        if (_holds > 0 || !_pending)
        {
            return false;
        }

        _pending = false;
        return true;
    }
}
