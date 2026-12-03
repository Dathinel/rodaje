using Rodaje.Analysis.Video;
using Rodaje.App.Services;
using Rodaje.App.Services.Format;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Inspector;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Media;

namespace Rodaje.App.Views.Analysis;

/// <summary>
/// «Color automático» y «Balance de blancos automático»: miden el color de unos cuadros de cada clip elegido y ajustan su
/// efecto de color, todos en un paso del historial; el resultado se ve en el visor y el aviso trae «Deshacer». Si no se puede medir (el
/// archivo del medio falta o no se lee), avisa con el texto del error, ya escrito para el usuario, como «Seguir»: el aviso
/// genérico de <see cref="LongActionService"/> queda para los fallos inesperados.
/// </summary>
internal static class AutoColorAction
{
    public static async Task RunAsync(EditorSession session, bool levels, LongActionScope scope)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(scope);
        string title = levels ? "Color automático" : "Balance de blancos automático";
        (IReadOnlyList<Clip> clips, IReadOnlyList<string> locked) = QuickTools.VideoTargets(session.Project, session.Sequence, session.SelectedClipIds);
        if (clips.Count == 0)
        {
            session.Notify(NotificationSeverity.Informational, title, locked is [var why, ..] ? why : "Selecciona un clip de video.");
            return;
        }

        bool single = clips.Count + locked.Count == 1;
        var skipped = new List<string>(locked);
        var measured = new List<(string ClipId, ColorSettings Settings)>();
        for (int i = 0; i < clips.Count; i++)
        {
            int index = i;
            scope.Report((double)i / clips.Count, single ? "Midiendo el color…" : $"Midiendo el color: clip {i + 1} de {clips.Count}…");
            try
            {
                ColorEstimate estimate = await ClipVideoSource.AnalyzeColorAsync(session, clips[i],
                    single ? scope.Progress : new Progress<double>(p => scope.Report((index + p) / clips.Count)), scope.Token);
                measured.Add((clips[i].Id, levels ? AutoColor.Auto(estimate) : AutoColor.WhiteBalance(estimate)));
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or MediaException)
            {
                // Un clip que no se puede medir no detiene a los demás: se cuenta al final.
                skipped.Add(ex.Message);
            }
        }

        List<ICommand> commands = [.. measured.Where(m => session.Sequence.FindClip(m.ClipId) is not null)
            .Select(m => (ICommand)VideoAnalysisEdits.Color(session.SequenceId, m.ClipId, m.Settings, levels))];
        if (InspectorTargets.AsOneStep(commands) is not { } step)
        {
            if (skipped.Count > 0)
            {
                session.Notify(NotificationSeverity.Warning, title, QuickTools.Summary(0, skipped));
            }

            return;
        }

        if (!session.Execute(step))
        {
            return;
        }

        ColorSettings settings = measured[0].Settings;
        string message = !single ? QuickTools.Summary(commands.Count, skipped) : string.Create(SpanishNumbers.Format,
            $"Temperatura {settings.Temperature * 100:+0;-0;0} %, matiz {settings.Tint * 100:+0;-0;0} %, exposición {settings.Exposure:+0.00;-0.00;0} EV")
            + (levels ? string.Create(SpanishNumbers.Format, $", contraste {settings.Contrast * 100:+0;-0;0} %.") : ".");
        session.Notify(NotificationSeverity.Success, title, message, new NotificationAction("Deshacer", () => session.Undo()));
    }
}
