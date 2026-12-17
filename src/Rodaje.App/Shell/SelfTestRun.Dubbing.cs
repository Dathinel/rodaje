using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services;
using Rodaje.App.Services.Translate;
using Rodaje.App.Services.Voice;
using Rodaje.App.Views.Transcript;
using Rodaje.App.Views.Translate;
using Rodaje.App.Views.Voice;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.App.Shell;

internal sealed partial class MainWindow
{
    internal EditorServices ServicesForSelfTest => _services;
}

internal static partial class SelfTestRun
{
    /// <summary>Recorrido opcional con Kokoro local, glosario temporal y una conversación de prueba si se suministra.</summary>
    private static async Task DubbingAsync(MainWindow window)
    {
        if (Environment.GetEnvironmentVariable("RODAJE_PRUEBA_DOBLAJE") != "1") return;
        DirectoryInfo temp = Directory.CreateTempSubdirectory("rodaje-doblaje-");
        EditorServices services = window.ServicesForSelfTest;
        EditorSession session = services.Session;
        string? folder = window.Settings.GeneratedMediaFolder;
        VoiceSettings preferences = window.Settings.Voice.ToSettings("");
        int history = session.History.Count;
        string[] selected = [.. session.SelectedClipIds];
        string original = ProjectSerializer.Serialize(session.Project);
        try
        {
            await GlossaryAsync(window, temp.FullName);
            if (Environment.GetEnvironmentVariable("RODAJE_PRUEBA_HABLANTES") is { Length: > 0 } sample)
                await SpeakersAsync(window, sample);

            window.Settings.GeneratedMediaFolder = temp.FullName;
            int tracks = session.Sequence.AudioTracks.Count;
            int imported = session.ImportSubtitles(
                [new(Time.Zero, Time.FromSeconds(0.25), "¿Estamos listos para rodar la escena?"),
                 new(Time.FromSeconds(0.25), Time.FromSeconds(2), "Adelante.")], "Diálogo de prueba");
            if (imported != 2 || session.SubtitleTrackToExport() is not { } track)
                throw new InvalidOperationException("No se pudieron preparar los subtítulos para doblaje.");

            DubbingSource source = DubbingSource.Capture(session.Project, session.Sequence, track);
            Task showing = DubbingDialog.ShowAsync(services, null, initial: new VoiceSettings(""));
            ContentDialog dialog = await SpeechPopupAsync(window, showing, "Doblar pista de subtítulos");
            try
            {
                var panel = (StackPanel)((ScrollViewer)dialog.Content).Content;
                await SpeechReadyAsync(() => dialog.IsPrimaryButtonEnabled, "No se cargaron las voces de Kokoro.", 60);
                ComboBox phrase = panel.Children.OfType<ComboBox>().Single(box => box.Header is "Frase");
                var choices = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<ComboBox>());
                var general = choices.Single(box => box.Header is "Voz general");
                var solo = choices.Single(box => box.Header is "Solo esta frase");
                if (phrase.Items.Count != 2 || solo.Items.Count < 3)
                    throw new InvalidOperationException("El doblaje no mostró dos frases y dos voces disponibles.");
                phrase.SelectedIndex = 1;
                solo.SelectedIndex = general.SelectedIndex == 0 ? 2 : 1;
                await CaptureElementAsync(dialog, "doblaje-voces");
                PressPrimary(dialog);
                await SpeechReadyAsync(() => dialog.PrimaryButtonText == "Insertar doblaje", "No se generó la pista de doblaje.", 120);
                CheckBox accept = panel.Children.OfType<CheckBox>().Single();
                if (dialog.IsPrimaryButtonEnabled || accept.Visibility != Visibility.Visible || phrase.SelectedIndex != 0
                    || !panel.Children.OfType<TextBlock>().Any(t => t.Text.Contains("Exceso +", StringComparison.Ordinal)))
                    throw new InvalidOperationException("El doblaje no pidió revisar y aceptar el exceso de la primera frase.");
                await CaptureElementAsync(dialog, "doblaje-revision");
                accept.IsChecked = true;
                await SpeechReadyAsync(() => dialog.IsPrimaryButtonEnabled, "Aceptar los excesos no permitió insertar el doblaje.");
                PressPrimary(dialog);
                await showing.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                if (!showing.IsCompleted) dialog.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(15));
            }

            Clip[] clips = [.. session.Sequence.AudioTracks.Skip(tracks).SelectMany(t => t.Clips).OrderBy(c => c.Start)];
            if (session.Sequence.AudioTracks.Count != tracks + 2 || clips.Length != 2 || clips[0].End <= clips[1].Start
                || !clips.Select(c => c.Start).SequenceEqual(source.Cues.Select(cue => cue.Start))
                || !source.IsCurrent(session.Project, session.Sequence) || session.History.Count != history + 2)
                throw new InvalidOperationException("El doblaje no conservó los textos, tiempos o el solapamiento de las voces.");
            string[] files = [.. clips.Select(c => session.Project.GetMedia(c.MediaId).Path)];
            if (files.Any(path => !File.Exists(path)) || VoiceFiles.ReadSettings(files[0]) is not { } first
                || VoiceFiles.ReadSettings(files[1]) is not { } second || first.Voice == second.Voice)
                throw new InvalidOperationException("Las dos voces del doblaje no se guardaron por separado.");
            await CaptureAsync(window, "doblaje-pistas");
            if (!session.Undo() || session.Sequence.AudioTracks.Count != tracks || !source.IsCurrent(session.Project, session.Sequence)
                || !session.Redo() || files.Any(path => !File.Exists(path)) || session.Sequence.AudioTracks.Count != tracks + 2
                || !session.Undo() || !session.Undo() || ProjectSerializer.Serialize(session.Project) != original)
                throw new InvalidOperationException("El doblaje alteró el proyecto original después de deshacer y rehacer.");
            Program.Metrics.Note("autoprueba: pista doblada con Kokoro, dos voces, exceso revisado, tiempos, deshacer y rehacer correctos");
        }
        finally
        {
            while (session.History.Count > history && session.Undo()) { }
            session.Select(selected);
            window.Settings.GeneratedMediaFolder = folder;
            window.Settings.Voice.CopyFrom(preferences);
            services.Settings.SaveIfChanged();
            temp.Delete(recursive: true);
        }
    }

    private static async Task GlossaryAsync(MainWindow window, string folder)
    {
        EditorServices services = window.ServicesForSelfTest;
        var store = new TranslationGlossaryStore(folder);
        Task showing = TranslationGlossaryEditor.ShowAsync(window.XamlRoot!, services, new TranslationLanguage("en", "Inglés"),
            store, TranslationGlossary.Empty);
        ContentDialog dialog = await SpeechPopupAsync(window, showing, "Glosario · Inglés");
        try
        {
            var panel = (StackPanel)dialog.Content;
            var pair = panel.Children.OfType<Grid>().Single().Children.OfType<TextBox>();
            var list = panel.Children.OfType<ListView>().Single();
            var apply = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<Button>()).Single(b => b.Content is "Agregar");
            pair.Single(box => box.Header is "Original").Text = "primer plano";
            pair.Single(box => box.Header is "Traducción · Inglés").Text = "close-up";
            await SpeechReadyAsync(() => apply.IsEnabled, "El glosario no permitió agregar el término.");
            new ButtonAutomationPeer(apply).Invoke();
            await SpeechReadyAsync(() => list.Items.Count == 1, "El glosario no añadió la traducción.");
            list.SelectedIndex = 0;
            await SpeechReadyAsync(() => apply.Content is "Actualizar", "El glosario no seleccionó el término.");
            if (list.SelectedItem is not "primer plano → close-up" || dialog.IsPrimaryButtonEnabled == services.Settings.ReadOnly)
                throw new InvalidOperationException("La traducción o los permisos del glosario son incorrectos.");
            await CaptureElementAsync(dialog, "traduccion-glosario");
            if (services.Settings.ReadOnly) dialog.Hide();
            else PressPrimary(dialog);
            await showing.WaitAsync(TimeSpan.FromSeconds(10));
            if (!services.Settings.ReadOnly && store.Load("en").Entries is not [{ Source: "primer plano", Target: "close-up" }])
                throw new InvalidOperationException("El glosario no conservó el término editado.");
            Program.Metrics.Note("autoprueba: glosario de traducción comprobado en carpeta temporal");
        }
        finally
        {
            if (!showing.IsCompleted) dialog.Hide();
            await showing.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task SpeakersAsync(MainWindow window, string sample)
    {
        var media = new MediaRef
        {
            Id = "muestra", Name = "Conversación", Duration = Time.FromSeconds(15), Path = sample, HasAudio = true,
        };
        var transcript = new MediaTranscript
        {
            Id = "palabras", MediaId = media.Id, MediaDuration = media.Duration, Language = "es", Model = "sintético", Created = DateTime.UtcNow,
        };
        string[] words = ["El", "objetivo", "capital", "de", "la", "ciencia", "es", "descifrar", "el", "modo"];
        for (int turn = 0; turn < 6; turn++)
        {
            for (int i = 0; i < 5; i++)
            {
                double start = (turn * 2.5) + (i * 0.4);
                transcript.Words.Add(new SpokenWord
                {
                    Start = Time.FromSeconds(start), End = Time.FromSeconds(start + 0.4), Text = words[((turn % 2) * 5) + i],
                    ParagraphStart = i == 0, Confidence = 1,
                });
            }
        }

        Task<SpeakerDraft?> showing = SpeakerDialog.ShowAsync(window.XamlRoot!, media, transcript, "Aplicar");
        ContentDialog dialog = await SpeechPopupAsync(window, showing, "Detectar hablantes");
        try
        {
            var panel = (StackPanel)dialog.Content;
            var list = panel.Children.OfType<ListView>().Single();
            var name = panel.Children.OfType<TextBox>().Single();
            await SpeechReadyAsync(() => dialog.IsPrimaryButtonEnabled, "El análisis no encontró hablantes.", 30);
            if (list.Items.Count != 6 || name.Visibility != Visibility.Visible)
                throw new InvalidOperationException($"La conversación dio {list.Items.Count} turnos en lugar de seis o faltó el nombre.");
            name.Text = "";
            await SpeechReadyAsync(() => !dialog.IsPrimaryButtonEnabled, "El análisis aceptó una voz sin nombre.");
            name.Text = "Ana";
            await SpeechReadyAsync(() => dialog.IsPrimaryButtonEnabled, "No se pudo nombrar la primera voz.");
            list.SelectedIndex = 1;
            await SpeechReadyAsync(() => name.Text != "Ana", "No se distinguieron las dos voces.");
            name.Text = "Ana";
            await SpeechReadyAsync(() => !dialog.IsPrimaryButtonEnabled, "Se aceptó un nombre duplicado en otra voz.");
            name.Text = "Luis";
            await SpeechReadyAsync(() => dialog.IsPrimaryButtonEnabled, "No se pudo asignar la segunda voz.");
            var group = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<Button>()).Single(b => b.Content is "Toda esta voz");
            new ButtonAutomationPeer(group).Invoke();
            await SpeechReadyAsync(() => list.Items[0].ToString()!.Contains("Ana", StringComparison.Ordinal)
                && list.Items[1].ToString()!.Contains("Luis", StringComparison.Ordinal), "La lista no reflejó los nombres de las voces.");
            await CaptureElementAsync(dialog, "transcripcion-hablantes");
            PressPrimary(dialog);
            SpeakerDraft? draft = await showing.WaitAsync(TimeSpan.FromSeconds(10));
            if (draft is not { Groups: 2, ChangeCount: 30 } || draft.Edited() is not { } edited
                || transcript.Words.Any(w => w.SpeakerId is not null)
                || !edited.Words.Where((_, i) => i % 5 == 0).Select(word => edited.Speakers.Single(s => s.Id == word.SpeakerId).Name)
                    .SequenceEqual(["Ana", "Luis", "Ana", "Luis", "Luis", "Ana"]))
                throw new InvalidOperationException("El análisis de la conversación no respetó los cambios de hablante.");
            Program.Metrics.Note("autoprueba: seis turnos de dos hablantes analizados y renombrados correctamente");
        }
        finally
        {
            if (!showing.IsCompleted) dialog.Hide();
            await showing.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<ContentDialog> SpeechPopupAsync(MainWindow window, Task showing, string title)
    {
        for (int i = 0; i < 100 && !showing.IsCompleted; i++)
        {
            await Task.Delay(50);
            ContentDialog? dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.XamlRoot)
                .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault(d => d.Title as string == title);
            if (dialog is not null) return dialog;
        }

        if (showing.IsCompleted) await showing;
        throw new InvalidOperationException($"No se abrió el diálogo «{title}».");
    }

    private static async Task SpeechReadyAsync(Func<bool> condition, string error, int seconds = 5)
    {
        for (int i = 0; i < seconds * 20 && !condition(); i++) await Task.Delay(50);
        if (!condition()) throw new InvalidOperationException(error);
    }

    private static void PressPrimary(ContentDialog dialog) => PressDialogButton(dialog, secondary: false);

    private static void PressDialogButton(ContentDialog dialog, bool secondary)
    {
        string label = secondary ? dialog.SecondaryButtonText : dialog.PrimaryButtonText;
        string name = secondary ? "SecondaryButton" : "PrimaryButton";
        bool enabled = secondary ? dialog.IsSecondaryButtonEnabled : dialog.IsPrimaryButtonEnabled;
        if (!enabled || Find(dialog) is not { IsEnabled: true } button)
            throw new InvalidOperationException($"No se encontró el botón «{label}» de «{dialog.Title}».");
        new ButtonAutomationPeer(button).Invoke();

        Button? Find(DependencyObject root)
        {
            if (root is Button b && (b.Name == name || b.Content as string == label)) return b;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                if (Find(VisualTreeHelper.GetChild(root, i)) is { } result) return result;
            }

            return null;
        }
    }
}
