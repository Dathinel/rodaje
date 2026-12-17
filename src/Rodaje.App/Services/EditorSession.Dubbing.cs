using Rodaje.App.Services.Voice;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services;

public sealed partial class EditorSession
{
    /// <summary>Una pista nueva por cada capa de audio simultánea. Se conservan todas las frases, incluso al solaparse.</summary>
    internal bool InsertDubbing(DubbingWorkspace workspace, DubbingReview review)
    {
        VerifyAccess();
        if (!review.Source.IsCurrent(Project, Sequence))
        {
            Notify(NotificationSeverity.Warning, "Cambió la pista de subtítulos",
                "Vuelve a generar el doblaje con los tiempos, hablantes y textos actuales.");
            return false;
        }

        var files = new Dictionary<string, MediaRef>(StringComparer.OrdinalIgnoreCase);
        foreach (DubbedLine line in review.Lines)
        {
            DubbedAudio audio = line.Audio;
            if (files.ContainsKey(audio.Path)) continue;
            if (!File.Exists(audio.Path) || !File.Exists(VoiceFiles.SidecarOf(audio.Path)))
            {
                Notify(NotificationSeverity.Warning, "Falta una frase del doblaje", "Vuelve a generar el doblaje antes de insertarlo.");
                return false;
            }

            files.Add(audio.Path, VoiceMedia(audio.Path, audio.Settings, audio.Frames, audio.SampleRate));
        }

        var place = new SequenceEditCommand("Doblar pista de subtítulos", SequenceId, ctx =>
        {
            var tracks = new Track[review.Tracks];
            for (int i = 0; i < tracks.Length; i++)
            {
                tracks[i] = new Track { Id = ctx.Ids.NewId("track"), Kind = TrackKind.Audio, Name = UniqueTrackName("Doblaje") };
                ctx.Sequence.AudioTracks.Add(tracks[i]);
            }

            var ids = new List<string>(review.Lines.Count);
            foreach (DubbedLine line in review.Lines)
            {
                MediaRef media = files[line.Audio.Path];
                var clip = new Clip
                {
                    Id = ctx.Ids.NewId("clip"),
                    MediaId = media.Id,
                    SourceIn = Time.Zero,
                    SourceOut = media.Duration,
                    Start = line.Cue.Start,
                };
                // Ya vienen ordenados y repartidos en pistas libres. Una sola validación para todo el montaje.
                tracks[line.Lane].Clips.Add(clip);
                ids.Add(clip.Id);
            }

            ctx.EnsureValid();
            return ids;
        }, _ids);

        Project project = Project;
        MediaRef[] mediaFiles = [.. files.Values];
        try
        {
            if (!Execute(new CompositeCommand(place.Description, [new AddDubbingFiles(mediaFiles), place]))) return false;
        }
        finally
        {
            // Un observador de ProjectEdited puede fallar después de haberse confirmado la edición.
            if (project.Media.Contains(mediaFiles[0])) workspace.Keep(review);
        }

        Select([place.CreatedIds[0]]);
        return true;
    }

    // AddMediaCommand valida el proyecto entero por cada medio. Aquí el coste de validarlo se paga una vez por pista.
    private sealed class AddDubbingFiles(MediaRef[] media) : ICommand
    {
        public string Description => "Importar voces del doblaje";

        public void Apply(Project project)
        {
            int start = project.Media.Count;
            project.Media.AddRange(media);
            try
            {
                if (ModelValidator.Validate(project) is [string error, ..]) throw new EditException(error);
            }
            catch
            {
                project.Media.RemoveRange(start, media.Length);
                throw;
            }
        }

        public void Revert(Project project)
        {
            var added = media.ToHashSet();
            project.Media.RemoveAll(added.Contains);
        }

        public bool TryMerge(ICommand following) => false;
    }
}
