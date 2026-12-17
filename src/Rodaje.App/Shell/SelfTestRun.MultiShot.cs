using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Views.Vision;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Rodaje.Media.Probe;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    /// <summary>Dos planos del mismo retrato en extremos opuestos. Solo se ejecuta con el vídeo de prueba explícito.</summary>
    private static async Task MultiShotAsync(MainWindow window)
    {
        if (Environment.GetEnvironmentVariable("RODAJE_DOS_PLANOS") is not { Length: > 0 } folder) return;
        EditorServices services = window.ServicesForSelfTest;
        EditorSession session = services.Session;
        string path = Path.GetFullPath(Path.Combine(folder, "cambio.mkv"));
        var media = new MediaRef { Id = "prueba-dos-planos", Name = "Cambio de plano", Path = path };
        MediaInfo info = await Task.Run(() => MediaProbe.Probe(path));
        info.ApplyTo(media);
        if (!media.HasVideo || media.Duration < Time.FromSeconds(3))
            throw new InvalidOperationException("La prueba de seguimiento necesita tres segundos de vídeo en cambio.mkv.");

        int history = session.History.Count;
        string[] selected = [.. session.SelectedClipIds];
        string original = ProjectSerializer.Serialize(session.Project);
        const string left = "prueba-plano-izquierda", right = "prueba-plano-derecha";
        Time cut = Time.FromSeconds(1.5);
        var insert = new SequenceEditCommand("Dos planos de prueba", session.SequenceId, ctx =>
        {
            ctx.Sequence.VideoTracks.Add(new Track
            {
                Kind = TrackKind.Video, Name = "Seguimiento", Id = "prueba-seguimiento",
                Clips =
                [
                    new Clip { Id = left, MediaId = media.Id, Start = Time.Zero, SourceOut = cut },
                    new Clip { Id = right, MediaId = media.Id, Start = cut, SourceIn = cut, SourceOut = Time.FromSeconds(3) },
                ],
            });
        });

        try
        {
            if (!session.Execute(new CompositeCommand("Preparar seguimiento", [new AddMediaCommand(media), insert])))
                throw new InvalidOperationException("No se pudieron preparar los dos planos.");
            string prepared = ProjectSerializer.Serialize(session.Project);
            await ReviewAsync(apply: false);
            if (session.History.Count != history + 1 || ProjectSerializer.Serialize(session.Project) != prepared)
                throw new InvalidOperationException("Cancelar el reencuadre modificó el montaje.");

            await ReviewAsync(apply: true);
            if (session.History.Count != history + 2 || session.Sequence.Width * 16 != session.Sequence.Height * 9
                || Offset(left) <= 0 || Offset(right) >= 0)
                throw new InvalidOperationException("El reencuadre no centró ambos retratos en vertical en un solo paso.");
            await CaptureAsync(window, "reencuadre-dos-planos-aplicado");
            if (!session.Undo() || ProjectSerializer.Serialize(session.Project) != prepared
                || !session.Undo() || ProjectSerializer.Serialize(session.Project) != original)
                throw new InvalidOperationException("Deshacer no recuperó los dos planos y después el montaje original.");
            Program.Metrics.Note("autoprueba: continuidad entre dos planos con YuNet, formato 9:16, cancelación, aplicación y deshacer correctos");
        }
        finally
        {
            while (session.History.Count > history && session.Undo()) { }
            session.Select(selected);
        }

        double Offset(string id)
        {
            EffectInstance transform = session.Sequence.GetClip(id).Clip.Effects.Single(e => e.Type == BuiltInEffects.Transform);
            Parameter x = transform.Parameters[BuiltInEffects.TransformParameters.X];
            return x.Keyframes.Count == 0 ? x.Value : x.Keyframes[0].Value;
        }

        async Task ReviewAsync(bool apply)
        {
            // Elegir en orden inverso comprueba que la continuidad se calcula por tiempo del montaje.
            session.Select([right, left]);
            Task showing = services.LongActions.RunAsync(VisionCommands.Reframe, VisionDialogs.ReframeTitle,
                scope => VisionDialogs.ReframeAsync(services, scope));
            ContentDialog dialog = await SpeechPopupAsync(window, showing, VisionDialogs.ReframeTitle);
            try
            {
                var scroll = (ScrollViewer)dialog.Content;
                var panel = (StackPanel)scroll.Content;
                var lists = panel.Children.OfType<ComboBox>().ToList();
                var aspect = lists.Single(box => box.Header is "Formato");
                var subject = lists.Single(box => box.Header is "Seguir");
                aspect.SelectedIndex = VisionDialogs.ReframeAspects.ToList().FindIndex(a => a.Width == 9 && a.Height == 16);
                subject.SelectedIndex = 0;
                var toggles = panel.Children.OfType<CheckBox>().ToList();
                toggles.Single(c => c.Content is "Guardar como versión independiente").IsChecked = false;
                if (aspect.SelectedIndex < 0 || subject.SelectedItem is not "Rostros (YuNet)"
                    || toggles.Single(c => c.Content is "Seguir al mismo sujeto entre planos").IsChecked != true)
                    throw new InvalidOperationException("Faltan las opciones de seguimiento de rostros entre planos.");
                await Task.Delay(120);
                PressPrimary(dialog);
                await SpeechReadyAsync(() => dialog.PrimaryButtonText == "Aplicar" && dialog.IsPrimaryButtonEnabled,
                    "No se completó el seguimiento de rostros entre planos.", 90);
                var shots = panel.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<CheckBox>())
                    .Where(c => c.Content is TextBlock).ToArray();
                if (shots.Length != 2 || shots.Any(c => c.IsChecked != true))
                    throw new InvalidOperationException("El seguimiento no propuso los dos planos.");
                shots[0].IsChecked = shots[1].IsChecked = false;
                if (dialog.IsPrimaryButtonEnabled) throw new InvalidOperationException("Se permitió aplicar sin planos elegidos.");
                shots[0].IsChecked = shots[1].IsChecked = true;
                scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true);
                await Task.Delay(100);
                if (!apply)
                {
                    await CaptureElementAsync(dialog, "reencuadre-dos-planos");
                    dialog.Hide();
                }
                else
                {
                    PressPrimary(dialog);
                }

                await showing.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                if (!showing.IsCompleted) dialog.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(15));
            }
        }
    }
}
