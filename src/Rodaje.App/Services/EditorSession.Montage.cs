using Rodaje.Core.Commands;
using Rodaje.Core.Model;

namespace Rodaje.App.Services;

public sealed partial class EditorSession
{
    internal bool AddMontage(Sequence draft, long version, string sourceId)
    {
        VerifyAccess();
        if (IsInGesture || EditVersion != version || SequenceId != sourceId)
        {
            Notify(NotificationSeverity.Warning, "Montaje automático", "El proyecto cambió durante el análisis. Vuelve a montar con el material actualizado.");
            return false;
        }

        return Execute(new AddSequenceCommand(draft)) && OpenMontage(draft.Id);
    }

    internal bool OpenMontage(string id)
    {
        VerifyAccess();
        if (IsInGesture || Project.FindSequence(id) is null)
        {
            return false;
        }

        Pause();
        _sequencePath.Clear();
        if (id != Project.Sequences[0].Id)
        {
            _sequencePath.Add(Project.Sequences[0].Id);
        }

        ShowSequence(id);
        return true;
    }
}
