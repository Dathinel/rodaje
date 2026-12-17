using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Versions;
using Rodaje.Core.Model;

namespace Rodaje.App.Views.Vision;

/// <summary>El llamador toma la instantánea en el hilo del editor. Solo la copia recibe el nuevo formato y la trayectoria.</summary>
internal static class ReframeVersion
{
    internal static ProjectVersion Save(ProjectVersions store, Project snapshot, ModuleProposal proposal, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var sequence = snapshot.GetSequence(proposal.SequenceId);
        proposal.CreateCommand(snapshot).Apply(snapshot);
        token.ThrowIfCancellationRequested();
        return store.Save(snapshot, FormattableString.Invariant($"Reencuadre {sequence.Width}×{sequence.Height}"));
    }
}
