using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Agents;

/// <summary>Órdenes reproducibles a partir de las consultas de la API; no abre ni guarda archivos.</summary>
internal static class AgentChaos
{
    public static (string Name, JsonElement Arguments) Next(Random random, JsonObject sequence, JsonObject state)
    {
        double fps = (double)state["secuencia"]!["fps"]!;
        double duration = (double)state["secuencia"]!["duracion"]!;
        var choices = new List<(string Name, JsonObject Args)>();
        JsonNode[] tracks = sequence["pistas"]!.AsArray().Select(t => t!).ToArray();
        JsonNode[] clips = tracks.SelectMany(t => t["clips"]!.AsArray()).Select(c => c!).ToArray();
        JsonNode[] media = sequence["medios"]!.AsArray().Where(m => (double)m!["duracion"]! > 1 / fps).Select(m => m!).ToArray();

        T Pick<T>(IReadOnlyList<T> items) => items[random.Next(items.Count)];
        double Inside(JsonNode clip) => (Math.Floor((double)clip["inicio"]! * fps) + 1) / fps;
        void Add(string name, JsonObject args) => choices.Add((name, args));

        if (media.Length > 0)
        {
            JsonNode item = Pick(media);
            double length = (double)item["duracion"]!;
            Add("clip.anadir", new JsonObject { ["medio"] = (string)item["id"]!, ["entrada"] = random.Next(2) == 0 ? 0 : length / 4, ["salida"] = length });
        }

        Add("titulo.insertar", new JsonObject { ["texto"] = $"Caos {random.Next(1000)}", ["t"] = Math.Round(random.NextDouble() * duration * fps) / fps, ["duracion"] = random.Next(1, 61) / fps });
        if ((bool)state["puedeDeshacer"]!)
        {
            // Recorrer el historial también forma parte del castigo, sin crecer indefinidamente.
            for (int i = 0; i < 4; i++) Add("deshacer", new JsonObject());
        }
        if ((bool)state["puedeRehacer"]!) Add("rehacer", new JsonObject());

        if (clips.Length > 0)
        {
            JsonNode clip = Pick(clips);
            string id = (string)clip["id"]!;
            Add("clip.borrar", new JsonObject { ["clips"] = new JsonArray(id), ["ripple"] = random.Next(2) == 0 });
            JsonNode track = tracks.First(t => t["clips"]!.AsArray().Contains(clip));
            JsonNode destination = Pick(tracks.Where(t => (string)t["tipo"]! == (string)track["tipo"]!).ToArray());
            Add("clip.mover", new JsonObject { ["clip"] = id, ["t"] = Math.Ceiling(duration * fps) / fps, ["pista"] = (string)destination["id"]! });
            Add("efecto.anadir", new JsonObject { ["clip"] = id, ["efecto"] = (string)track["tipo"]! == "audio" ? BuiltInEffects.Audio : BuiltInEffects.Transform });

            JsonNode[] splittable = clips.Where(c => Inside(c) < (double)c["fin"]! - 1 / fps).ToArray();
            if (splittable.Length > 0)
            {
                JsonNode cut = Pick(splittable);
                double t = Inside(cut);
                Add("clip.cortar", new JsonObject { ["clip"] = (string)cut["id"]!, ["t"] = t });
                Add("clip.recortar", new JsonObject { ["clip"] = (string)cut["id"]!, ["inicio"] = t });
            }

            var cuts = tracks.SelectMany(t => t["clips"]!.AsArray().Zip(t["clips"]!.AsArray().Skip(1)))
                .Where(pair => (double)pair.First!["fin"]! == (double)pair.Second!["inicio"]!).ToArray();
            if (cuts.Length > 0)
            {
                var cut = Pick(cuts);
                Add("transicion.poner", new JsonObject { ["clip"] = (string)cut.First!["id"]!, ["duracion"] = random.Next(1, 5) / fps });
            }

            var effects = clips.SelectMany(c => c["efectos"]!.AsArray().Select(e => (Clip: c, Effect: e!)))
                .Where(e => EffectRegistry.Find((string)e.Effect["tipo"]!)?.Parameters.Length > 0).ToArray();
            if (effects.Length > 0)
            {
                var target = Pick(effects);
                ParameterDefinition parameter = Pick(EffectRegistry.Find((string)target.Effect["tipo"]!)!.Parameters);
                var args = new JsonObject
                {
                    ["clip"] = (string)target.Clip["id"]!, ["efecto"] = (string)target.Effect["id"]!,
                    ["parametro"] = parameter.Name, ["valor"] = parameter.Clamp(parameter.DefaultValue + random.NextDouble()),
                };
                if (parameter.Animatable && random.Next(2) == 0) args["t"] = (double)target.Clip["inicio"]!;
                Add("efecto.parametro", args);
            }
        }

        (string name, JsonObject arguments) = Pick(choices);
        if (random.Next(10) == 0)
        {
            int invalid = random.Next(5);
            (name, arguments) = invalid switch
            {
                0 => ("clip.mover", new JsonObject { ["clip"] = "clip-caos-inexistente", ["t"] = 0 }),
                1 => ("titulo.insertar", new JsonObject { ["texto"] = "Caos", ["t"] = -1, ["duracion"] = 1 }),
                2 when media.Length > 0 => ("clip.anadir", new JsonObject { ["medio"] = (string)media[0]["id"]!, ["entrada"] = (double)media[0]["duracion"]! + 10, ["salida"] = 0 }),
                3 => ("titulo.insertar", new JsonObject { ["texto"] = "Caos", ["t"] = "ayer", ["duracion"] = 1 }),
                _ => (name, arguments),
            };
            if (invalid == 4 || (invalid == 2 && media.Length == 0)) arguments["sobrante"] = true;
        }

        using JsonDocument document = JsonDocument.Parse(arguments.ToJsonString());
        return (name, document.RootElement.Clone());
    }
}
