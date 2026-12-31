using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.Core.Model;

namespace Rodaje.Core.Serialization;

/// <summary>
/// Lee y escribe proyectos en el formato <c>.rodaje</c>: JSON en UTF-8 descrito en
/// <c>docs/formato-proyecto.md</c> y en el esquema <c>schema/rodaje-proyecto.v16.schema.json</c>.
/// </summary>
public static class ProjectSerializer
{
    /// <summary>Tamaño máximo de un archivo de proyecto al abrirlo (uno real con miles de clips pesa unos pocos MB).</summary>
    public const long MaxProjectFileBytes = 256L << 20;

    /// <summary>Extensión de los archivos de proyecto, con el punto.</summary>
    public const string FileExtension = ".rodaje";

    /// <summary>Sufijo del archivo temporal que se escribe antes de reemplazar el proyecto.</summary>
    public const string TempSuffix = ".tmp";

    /// <summary>Sufijo de la copia de la versión anterior que deja cada guardado.</summary>
    public const string BackupSuffix = ".bak";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Qué obliga a escribir el formato 16. Cada bloque que añade campos al 16 (editar por texto D-061, intercambio
    /// D-062, plantillas D-064, trabajo en grupo D-067) registra aquí una comprobación que es verdadera solo si el
    /// proyecto usa alguno de sus campos; sin ninguna, el archivo se sigue escribiendo en 15, 14 o 13.
    /// </summary>
    internal static readonly Func<Project, bool>[] Format16Uses =
    [
        project => project.Transcripts.Count > 0,
        project => project.Media.Any(m => m.Timecode is not null || m.Reel is not null) || project.Sequences.Any(s => s.StartTimecode is not null),
        project => project.Sequences.SelectMany(s => s.AllTracks).SelectMany(t => t.Clips).Any(c => c.Generator?.Template is not null),
        project => project.Media.Any(m => m.ContentKey is not null || m.ContentHash is not null),
    ];

    /// <summary>
    /// La versión más baja que representa el proyecto, para que una versión anterior de Rodaje lo siga abriendo:
    /// 16 si usa algo del 16, 15 si alguna secuencia es HDR, 14 si hay imágenes fijas y, si no, 13 (D-050).
    /// </summary>
    public static int MinimumSchemaVersion(Project project) => MinimumSchemaVersion(project, Format16Uses);

    internal static int MinimumSchemaVersion(Project project, IReadOnlyList<Func<Project, bool>> format16Uses)
    {
        ArgumentNullException.ThrowIfNull(project);
        return format16Uses.Any(uses => uses(project)) ? 16
            : project.Sequences.Any(sequence => sequence.ColorSpace != SequenceColorSpace.Sdr709) ? 15
            : project.Media.Any(media => media.IsStillImage) ? 14 : 13;
    }

    /// <summary>Convierte el proyecto en texto JSON indentado con saltos de línea LF.</summary>
    /// <exception cref="ProjectFormatException">
    /// Si el proyecto tiene un valor que el archivo no puede guardar tal cual (un número NaN o infinito, o un texto con
    /// un sustituto UTF-16 suelto); el mensaje dice dónde está. Antes, el número daba una <see cref="ArgumentException"/>
    /// sin ruta y el texto se cambiaba en silencio por U+FFFD.
    /// </exception>
    public static string Serialize(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        try
        {
            var document = new Project
            {
                SchemaVersion = MinimumSchemaVersion(project),
                Id = project.Id,
                Name = project.Name,
                Media = project.Media,
                Sequences = project.Sequences,
                Transcripts = project.Transcripts,
            };
            return JsonSerializer.Serialize(document, ProjectJson.WriteInfo);
        }
        catch (JsonException ex)
        {
            string where = SaveCheck.Locate(project) ?? ex.Path ?? "$";
            throw new ProjectFormatException(
                $"No se puede guardar el proyecto: el valor de «{where}» {ex.Message}. " +
                "El archivo anterior, si lo había, queda como estaba.",
                ex);
        }
    }

    /// <summary>
    /// Lee un proyecto desde texto JSON: lo analiza, lo migra a la versión actual, lo convierte en objetos
    /// y comprueba sus reglas con <see cref="ModelValidator"/>.
    /// </summary>
    /// <exception cref="ProjectFormatException">Si el texto no es un proyecto válido; el mensaje lo explica.</exception>
    public static Project Deserialize(string json) => Deserialize(json, ModelValidator.Validate, out ClampSummary _);

    /// <summary>
    /// Igual que <see cref="Deserialize(string)"/>; además dice cuántos valores de la v1.0.0 fuera de rango se acotaron
    /// al leer (<see cref="Rodaje.Core.Effects.ParameterLimits.Normalize(Project)"/> y
    /// <see cref="TimelineLimits.Normalize(Project)"/>). Si es más de cero, el proyecto en
    /// memoria ya no es igual al archivo: quien lo abre debe avisarlo y tratarlo como modificado.
    /// </summary>
    /// <exception cref="ProjectFormatException">Si el texto no es un proyecto válido; el mensaje lo explica.</exception>
    public static Project Deserialize(string json, out int clampedValues)
    {
        Project project = Deserialize(json, ModelValidator.Validate, out ClampSummary clamped);
        clampedValues = clamped.Total;
        return project;
    }

    /// <summary>
    /// Igual que <see cref="Deserialize(string, out int)"/>, pero dice qué se acotó por clase (tasas, clips recortados,
    /// clips quitados y valores) para que el aviso lo cuente.
    /// </summary>
    /// <exception cref="ProjectFormatException">Si el texto no es un proyecto válido; el mensaje lo explica.</exception>
    public static Project Deserialize(string json, out ClampSummary clamped) => Deserialize(json, ModelValidator.Validate, out clamped);

    /// <summary>Igual que <see cref="Deserialize(string)"/> con el validador inyectable, para las pruebas.</summary>
    internal static Project Deserialize(string json, Func<Project, IReadOnlyList<string>> validate) => Deserialize(json, validate, out ClampSummary _);

    private static Project Deserialize(string json, Func<Project, IReadOnlyList<string>> validate, out ClampSummary clamped)
    {
        ArgumentNullException.ThrowIfNull(json);
        clamped = ClampSummary.None;

        JsonObject root = ParseRoot(json);
        ProjectMigrator.Default.Migrate(root);

        Project? project;
        try
        {
            project = root.Deserialize(ProjectJson.ReadInfo);
        }
        catch (JsonException ex) when (ex.Message == FiniteDoubleConverter.ReadProblem)
        {
            // Abrirlo como infinito dejaría editar un proyecto que después no se puede guardar.
            throw new ProjectFormatException(
                $"El valor de «{ex.Path}» {FiniteDoubleConverter.ReadProblem} y no se puede abrir. " +
                "Es posible que se haya editado a mano o que esté dañado.",
                ex);
        }
        catch (JsonException ex)
        {
            // El serializador siempre indica la ruta del dato (por ejemplo $.sequences[0].frameRate).
            throw new ProjectFormatException(
                $"El archivo tiene un dato con un tipo o un valor que no corresponde en «{ex.Path}». " +
                "Es posible que se haya editado a mano o que esté dañado.",
                ex);
        }
        catch (InvalidOperationException ex)
        {
            // Un texto con un sustituto UTF-16 suelto (la mitad de un par) no se puede leer como cadena.
            throw new ProjectFormatException(
                "El archivo tiene un texto que no es UTF-16 válido (un carácter incompleto) y no se puede abrir. " +
                "Es posible que se haya editado a mano o que esté dañado.",
                ex);
        }

        // La raíz ya se comprobó como objeto, así que el resultado nunca es null.
        IReadOnlyList<string> problems;
        try
        {
            problems = FindNullItems(project!);
            if (problems.Count == 0)
            {
                // Lo que la v1.0.0 guardaba sin límite (posición, ancla, giro, tasa de la secuencia, clips más allá del
                // final) se acota al abrir en vez de rechazarse.
                int values = Rodaje.Core.Effects.ParameterLimits.Normalize(project!);
                (int rates, int trimmed, List<Clip> removed) = TimelineLimits.NormalizeByKind(project!);
                clamped = new ClampSummary(rates, trimmed, removed, values);
                problems = validate(project!);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Último recurso: el validador no debería lanzar con ningún dato.
            throw new ProjectFormatException(
                "El proyecto tiene datos que no se pudieron comprobar y no se puede abrir. " +
                "Es posible que se haya editado a mano o que esté dañado.",
                ex);
        }

        if (problems.Count > 0)
        {
            throw new ProjectFormatException(
                "El proyecto tiene datos inconsistentes y no se puede abrir:\n- " + string.Join("\n- ", problems),
                problems);
        }

        // Nombres con mojibake («SubtÃ­tulos»: UTF-8 leído como Latin-1 por una herramienta externa) se reparan al abrir.
        project!.Name = RepairMojibake(project.Name);
        foreach (MediaRef media in project.Media)
        {
            media.Name = RepairMojibake(media.Name);
        }

        // El color del clip se guarda en mayúsculas, como lo deja la edición, aunque el archivo lo traiga en minúsculas.
        foreach (Sequence sequence in project.Sequences)
        {
            sequence.Name = RepairMojibake(sequence.Name);
            foreach (Track track in sequence.VideoTracks.Concat(sequence.AudioTracks))
            {
                track.Name = RepairMojibake(track.Name);
                foreach (Clip clip in track.Clips)
                {
                    clip.Color = clip.Color?.ToUpperInvariant();
                }
            }

            foreach (Marker marker in sequence.Markers)
            {
                marker.Name = RepairMojibake(marker.Name);
            }

            foreach (Region region in sequence.Regions)
            {
                region.Name = RepairMojibake(region.Name);
            }

            foreach (AudioBus bus in sequence.AudioBuses)
            {
                bus.Name = RepairMojibake(bus.Name);
            }
        }

        return project;
    }

    /// <summary>
    /// Repara texto con mojibake UTF-8 leído como ISO-8859-1 (Latin-1) o Windows-1252.
    /// Esto ocurre si un editor externo o script de terceros abre el archivo .rodaje interpretándolo como ANSI/Latin-1
    /// y luego guarda los dos bytes UTF-8 (como 0xC3 0xAD para «í») como caracteres individuales («SubtÃ­tulos»).
    /// Si el texto contiene la marca «Ã» típica de UTF-8 interpretado como Latin-1 y sus caracteres son todos Latin-1,
    /// se reconstruyen los bytes originales y se decodifican como UTF-8 estricto.
    /// </summary>
    internal static string RepairMojibake(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('Ã'))
        {
            return text;
        }

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] > 255)
            {
                return text;
            }
        }

        try
        {
            byte[] bytes = Encoding.Latin1.GetBytes(text);
            return Utf8NoBom.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return text;
        }
    }

    /// <summary>
    /// Guarda el proyecto de forma atómica: si el equipo se apaga a mitad de camino, en disco queda la
    /// versión anterior completa o la nueva completa, nunca un archivo a medias.
    /// </summary>
    /// <remarks>
    /// Primero escribe <c>ruta.tmp</c> en la misma carpeta pidiendo al sistema que lo lleve hasta el disco
    /// (<see cref="FileOptions.WriteThrough"/> y <see cref="FileStream.Flush(bool)"/>). Después, si el
    /// proyecto ya existía, lo cambia por el nuevo con <see cref="File.Replace(string, string, string)"/>
    /// dejando la versión anterior en <c>ruta.bak</c>; si no existía, solo renombra el temporal. Antes de
    /// escribir comprueba que lo guardado se puede volver a abrir; si no, lanza
    /// <see cref="ProjectFormatException"/> y el archivo anterior queda como estaba.
    /// <para>
    /// Los bloqueos pasajeros (antivirus, indexador) se reintentan unas veces. Si el reemplazo deja el
    /// original en <c>ruta.bak</c> sin poner el nuevo, se renombra el temporal; si no se puede, se conserva
    /// y la <see cref="IOException"/> dice dónde está.
    /// </para>
    /// </remarks>
    public static void Save(Project project, string path) =>
        SaveIfUnchanged(project, path, SaveFileSystem.Real, DefaultAcquisitionBudget, expectedLastWrite: null, cancellationToken: CancellationToken.None);

    /// <summary>
    /// Guarda el proyecto solo si la marca de escritura del destino sigue siendo <paramref name="expectedLastWrite"/>.
    /// La comparación se hace dentro de la misma exclusión que la escritura; si la marca esperada no coincide, o el
    /// destino ya no existe o su marca no se puede leer, no se toca el destino ni se crean temporales. La ausencia o
    /// ilegibilidad solo es conflicto cuando se esperaba una marca concreta: con <paramref name="expectedLastWrite"/>
    /// null se guarda siempre. La marca publicada se lee antes de soltar esa exclusión.
    /// </summary>
    /// <returns>
    /// <c>Saved</c> es false si hubo conflicto (y <c>LastWrite</c> trae la marca observada); si es true, <c>LastWrite</c>
    /// trae la marca publicada. Si <paramref name="expectedLastWrite"/> es null, guarda siempre, como
    /// <see cref="Save(Project, string)"/>.
    /// </returns>
    /// <exception cref="SaveAcquisitionTimeoutException">Si vence el presupuesto de adquisición por contención; no se modificó el destino.</exception>
    public static SaveResult SaveIfUnchanged(Project project, string path, DateTimeOffset? expectedLastWrite) =>
        SaveIfUnchanged(project, path, SaveFileSystem.Real, DefaultAcquisitionBudget, expectedLastWrite, CancellationToken.None);

    /// <summary>Resultado de <see cref="SaveIfUnchanged(Project, string, DateTimeOffset?)"/>.</summary>
    /// <param name="Saved">Se publicó el proyecto; si es false hubo conflicto y no se escribió nada.</param>
    /// <param name="LastWrite">Marca del destino observada bajo la exclusión; la publicada si Saved es true.</param>
    public readonly record struct SaveResult(bool Saved, DateTimeOffset? LastWrite);

    private static bool IsReservedDeviceName(string fileName)
    {
        string stem = fileName.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return WindowsFileNames.IsReserved(fileName)
            || stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && stem[3] is (>= '0' and <= '9') or '¹' or '²' or '³');
    }

    // Se lee lo mismo que se va a escribir, con las reglas de abrir: un proyecto que quedó inconsistente (clips fuera
    // de orden, por ejemplo) se rechaza aquí y no al día siguiente, cuando ya pisó la versión buena.
    private static void ThrowIfNotLoadable(string json)
    {
        try
        {
            Deserialize(json);
        }
        catch (ProjectFormatException ex)
        {
            string detail = ex.Problems.Count > 0 ? "\n- " + string.Join("\n- ", ex.Problems) : " " + ex.Message;
            throw new ProjectFormatException(
                "No se puede guardar el proyecto porque después no se podría abrir; el archivo anterior, si lo había, " +
                "queda como estaba. Deshaz el último cambio y vuelve a guardar." + detail,
                ex.Problems,
                ex);
        }
    }

    private static readonly TimeSpan DefaultAcquisitionBudget = TimeSpan.FromSeconds(10);

    /// <summary>Igual que <see cref="Save(Project, string)"/>, con las operaciones de archivo inyectables.</summary>
    internal static void Save(Project project, string path, SaveFileSystem fileSystem) =>
        SaveIfUnchanged(project, path, fileSystem, DefaultAcquisitionBudget, expectedLastWrite: null, cancellationToken: CancellationToken.None);

    /// <summary>
    /// Igual que <see cref="Save(Project, string)"/>, con presupuesto monotónico de adquisición y cancelación
    /// configurables para las pruebas. El presupuesto cubre la franja local y el mutex entre procesos; si vence
    /// o se cancela antes de empezar a escribir, lanza <see cref="SaveAcquisitionTimeoutException"/> o
    /// <see cref="OperationCanceledException"/> sin tocar el destino ni sus temporales.
    /// </summary>
    internal static void Save(Project project, string path, SaveFileSystem fileSystem, TimeSpan acquisitionBudget, CancellationToken cancellationToken) =>
        SaveIfUnchanged(project, path, fileSystem, acquisitionBudget, expectedLastWrite: null, cancellationToken: cancellationToken);

    /// <summary>
    /// Implementación común de <see cref="Save(Project, string)"/> y <see cref="SaveIfUnchanged(Project, string, DateTimeOffset?)"/>.
    /// El presupuesto y la cancelación cubren la adquisición de la exclusión; la comprobación de la marca, la
    /// publicación y la lectura de la marca publicada ocurren bajo esa misma exclusión.
    /// </summary>
    internal static SaveResult SaveIfUnchanged(Project project, string path, SaveFileSystem fileSystem, TimeSpan acquisitionBudget, DateTimeOffset? expectedLastWrite, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(acquisitionBudget, TimeSpan.Zero);

        string fullPath = Path.GetFullPath(path);
        // En Windows «a:b.rodaje» es el flujo «b.rodaje» de un archivo «a» que se crearía vacío y se quedaría al fallar.
        // Y en Windows 10, «CON.rodaje» o «nul.rodaje» son dispositivos, no archivos.
        string fileName = Path.GetFileName(fullPath);
        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || (OperatingSystem.IsWindows() && IsReservedDeviceName(fileName)))
        {
            throw new ArgumentException($"El nombre «{fileName}» no vale como nombre de archivo (caracteres no admitidos o nombre reservado del sistema).", nameof(path));
        }

        string json = Serialize(project);
        ThrowIfNotLoadable(json);
        byte[] bytes = Utf8NoBom.GetBytes(json + "\n");

        // Dos guardados sobre la misma ruta comparten «ruta.tmp» y «ruta.bak»: se serializan desde antes de
        // escribir el temporal hasta terminar el reemplazo o la limpieza. El mismo presupuesto monotónico cubre
        // la franja local y el mutex con nombre de Windows; antes de escribir, vencer o cancelar no toca archivos.
        var watch = Stopwatch.StartNew();
        SemaphoreSlim gate = SaveGate(fullPath);
        bool gateAcquired = false;
        Mutex? crossProcess = null;
        bool mutexAcquired = false;

        try
        {
            ThrowIfAcquisitionCanceled(cancellationToken);
            TimeSpan remaining = RemainingBudget(watch, acquisitionBudget);
            if (remaining <= TimeSpan.Zero)
            {
                throw AcquisitionTimeout(fullPath, acquisitionBudget);
            }

            try
            {
                gateAcquired = gate.Wait(remaining, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw AcquisitionCanceled(cancellationToken);
            }

            if (!gateAcquired)
            {
                throw AcquisitionTimeout(fullPath, acquisitionBudget);
            }

            ThrowIfAcquisitionCanceled(cancellationToken);

            if (OperatingSystem.IsWindows())
            {
                remaining = RemainingBudget(watch, acquisitionBudget);
                if (remaining <= TimeSpan.Zero)
                {
                    throw AcquisitionTimeout(fullPath, acquisitionBudget);
                }

                fileSystem.EnteringCrossProcessWait();

                // La sonda de prueba o una pausa externa puede consumir el saldo: recalcular justo después de ella.
                remaining = RemainingBudget(watch, acquisitionBudget);
                if (remaining <= TimeSpan.Zero)
                {
                    throw AcquisitionTimeout(fullPath, acquisitionBudget);
                }

                crossProcess = AcquireCrossProcessSaveLock(fullPath, remaining, acquisitionBudget, cancellationToken);
                mutexAcquired = true;
            }

            // Recalcular el saldo y comprobar el vencimiento justo antes de SaveLocked en ambas plataformas:
            // cubre la franja local y cualquier demora entre la adquisición del mutex y el inicio de la escritura.
            remaining = RemainingBudget(watch, acquisitionBudget);
            if (remaining <= TimeSpan.Zero)
            {
                throw AcquisitionTimeout(fullPath, acquisitionBudget);
            }

            // Última comprobación antes de empezar a escribir: una vez iniciada la publicación se completa o se
            // devuelve su error real, sin convertirla en cancelación.
            ThrowIfAcquisitionCanceled(cancellationToken);

            // Misma exclusión que SaveLocked: si otra ventana publicó, o el archivo ya no está entre la comprobación
            // previa del editor y esta, no se pisa ni se crea temporal. Si se esperaba una marca concreta y dejó de
            // ser comprobable (destino ausente o fecha ilegible), también es conflicto: no se recrea el destino.
            if (expectedLastWrite is { } expected)
            {
                DateTimeOffset? actual = LastWriteOf(fullPath);
                if (actual is not { } observed || observed != expected)
                {
                    return new SaveResult(Saved: false, actual);
                }
            }

            SaveLocked(fullPath, bytes, fileSystem);

            // Se lee antes de soltar gate/mutex (finally): otro guardado no puede publicar entre medias.
            return new SaveResult(Saved: true, LastWriteOf(fullPath));
        }
        finally
        {
            if (mutexAcquired && crossProcess is not null)
            {
                try
                {
                    crossProcess.ReleaseMutex();
                }
                finally
                {
                    crossProcess.Dispose();
                }
            }

            if (gateAcquired)
            {
                gate.Release();
            }
        }
    }

    private static readonly SemaphoreSlim[] SaveGates = CreateSaveGates();

    private static SemaphoreSlim[] CreateSaveGates()
    {
        var gates = new SemaphoreSlim[64];
        for (int i = 0; i < gates.Length; i++)
        {
            gates[i] = new SemaphoreSlim(1, 1);
        }

        return gates;
    }

    private static SemaphoreSlim SaveGate(string fullPath)
    {
        string key = OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
        int index = key.GetHashCode(StringComparison.Ordinal) & 0x7FFFFFFF;
        return SaveGates[index % SaveGates.Length];
    }

    private static TimeSpan RemainingBudget(Stopwatch watch, TimeSpan budget)
    {
        TimeSpan remaining = budget - watch.Elapsed;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private static DateTimeOffset? LastWriteOf(string path)
    {
        try
        {
            return File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void ThrowIfAcquisitionCanceled(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            throw AcquisitionCanceled(cancellationToken);
        }
    }

    private static SaveAcquisitionTimeoutException AcquisitionTimeout(string fullPath, TimeSpan budget) =>
        new($"No se pudo obtener la exclusión para guardar «{fullPath}» dentro del presupuesto de adquisición de " +
            $"{budget.TotalSeconds:0.###} s; no se modificó el archivo.");

    private static OperationCanceledException AcquisitionCanceled(CancellationToken cancellationToken) =>
        new("Se canceló la espera de exclusión antes de escribir el proyecto; no se modificó el archivo.", cancellationToken);

    private static Mutex AcquireCrossProcessSaveLock(
        string fullPath,
        TimeSpan remainingBudget,
        TimeSpan acquisitionBudget,
        CancellationToken cancellationToken)
    {
        ThrowIfAcquisitionCanceled(cancellationToken);
        if (remainingBudget <= TimeSpan.Zero)
        {
            throw AcquisitionTimeout(fullPath, acquisitionBudget);
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant()));
        var mutex = new Mutex(initiallyOwned: false, @"Local\Rodaje.Save." + Convert.ToHexString(hash));
        bool owned = false;
        try
        {
            int timeoutMilliseconds = ToWaitMilliseconds(remainingBudget);
            try
            {
                if (cancellationToken.CanBeCanceled)
                {
                    using var cancelEvent = new ManualResetEvent(false);
                    using var registration = cancellationToken.Register(
                        static state => ((ManualResetEvent)state!).Set(),
                        cancelEvent);
                    int signaled = WaitHandle.WaitAny([mutex, cancelEvent], timeoutMilliseconds);
                    if (signaled == WaitHandle.WaitTimeout)
                    {
                        throw AcquisitionTimeout(fullPath, acquisitionBudget);
                    }

                    if (signaled == 1)
                    {
                        throw AcquisitionCanceled(cancellationToken);
                    }

                    owned = true;
                }
                else
                {
                    if (!mutex.WaitOne(timeoutMilliseconds))
                    {
                        throw AcquisitionTimeout(fullPath, acquisitionBudget);
                    }

                    owned = true;
                }
            }
            catch (AbandonedMutexException)
            {
                // El proceso anterior terminó con el mutex tomado; la exclusión ya pasa a este hilo.
                owned = true;
            }

            ThrowIfAcquisitionCanceled(cancellationToken);
            return mutex;
        }
        catch
        {
            if (owned)
            {
                mutex.ReleaseMutex();
            }

            mutex.Dispose();
            throw;
        }
    }

    private static int ToWaitMilliseconds(TimeSpan remaining)
    {
        double milliseconds = Math.Ceiling(remaining.TotalMilliseconds);
        if (milliseconds >= int.MaxValue)
        {
            return int.MaxValue;
        }

        return Math.Max(1, (int)milliseconds);
    }

    private static void SaveLocked(string fullPath, byte[] bytes, SaveFileSystem fileSystem)
    {
        string tempPath = fullPath + TempSuffix;
        string backupPath = fullPath + BackupSuffix;
        bool tempComplete = false;
        bool hadOriginal = false;

        try
        {
            Retry(fileSystem, () =>
            {
                using var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            });

            tempComplete = true;
            hadOriginal = fileSystem.FileExists(fullPath);
            if (hadOriginal)
            {
                Retry(fileSystem, () => fileSystem.Replace(tempPath, fullPath, backupPath));
            }
            else
            {
                Retry(fileSystem, () => fileSystem.Move(tempPath, fullPath));
            }
        }
        catch (Exception ex) when (tempComplete && hadOriginal && !fileSystem.FileExists(fullPath))
        {
            // El original ya está en .bak: el temporal es la única copia de la versión nueva.
            if (TryMove(fileSystem, tempPath, fullPath))
            {
                return;
            }

            throw new IOException(
                $"No se pudo terminar de guardar «{fullPath}»: el sistema movió la versión anterior a " +
                $"«{backupPath}» pero no pudo poner la nueva en su lugar. La versión nueva está completa en " +
                $"«{tempPath}»; para recuperarla, cámbiale el nombre a «{Path.GetFileName(fullPath)}». " +
                $"Detalle: {ex.Message}",
                ex);
        }
        catch
        {
            // El destino sigue intacto o nunca existió: el temporal sobra.
            TryDelete(fileSystem, tempPath);
            throw;
        }
    }

    /// <summary>Abre un proyecto desde disco.</summary>
    /// <exception cref="ProjectFormatException">Si el archivo no es un proyecto válido.</exception>
    /// <exception cref="IOException">Si el archivo no existe o no se puede leer.</exception>
    public static Project Load(string path) => Load(path, out ClampSummary _);

    /// <summary>
    /// Abre un proyecto desde disco y dice cuántos valores fuera de rango se acotaron al leerlo (ver
    /// <see cref="Deserialize(string, out int)"/>).
    /// </summary>
    /// <exception cref="ProjectFormatException">Si el archivo no es un proyecto válido.</exception>
    /// <exception cref="IOException">Si el archivo no existe o no se puede leer.</exception>
    public static Project Load(string path, out int clampedValues)
    {
        Project project = Load(path, out ClampSummary clamped);
        clampedValues = clamped.Total;
        return project;
    }

    /// <summary>
    /// Abre un proyecto desde disco y dice qué se acotó al leerlo, por clase (ver
    /// <see cref="Deserialize(string, out ClampSummary)"/>).
    /// </summary>
    /// <exception cref="ProjectFormatException">Si el archivo no es un proyecto válido.</exception>
    /// <exception cref="IOException">Si el archivo no existe o no se puede leer.</exception>
    public static Project Load(string path, out ClampSummary clamped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        clamped = ClampSummary.None;

        string json;
        try
        {
            if (new FileInfo(path).Length > MaxProjectFileBytes)
            {
                throw new ProjectFormatException(
                    $"No se pudo abrir «{Path.GetFileName(path)}»: pesa más de {MaxProjectFileBytes >> 20} MB, demasiado para ser un proyecto de Rodaje.");
            }

            // Sin seguir la marca BOM: File.ReadAllText abriría también un archivo UTF-16 o UTF-32 con la suya.
            ReadOnlySpan<byte> bytes = File.ReadAllBytes(path);
            if (bytes.StartsWith(Encoding.UTF8.Preamble))
            {
                bytes = bytes[Encoding.UTF8.Preamble.Length..];
            }

            json = Utf8NoBom.GetString(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new ProjectFormatException(
                $"No se pudo abrir «{Path.GetFileName(path)}»: el archivo no es texto UTF-8, así que no es un proyecto de Rodaje.",
                ex);
        }

        try
        {
            return Deserialize(json, out clamped);
        }
        catch (ProjectFormatException ex)
        {
            throw new ProjectFormatException($"No se pudo abrir «{Path.GetFileName(path)}». {ex.Message}", ex.Problems, ex);
        }
    }

    private static JsonObject ParseRoot(string json)
    {
        JsonNode? node;
        try
        {
            // Un campo repetido en el mismo objeto es ambiguo (¿cuál vale?), así que se rechaza al analizar.
            node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException ex)
        {
            string where = ex.LineNumber is { } line ? $" (error cerca de la línea {line + 1})" : "";
            throw new ProjectFormatException(
                "El archivo no es un proyecto de Rodaje válido: su contenido no es JSON bien formado o tiene " +
                $"campos repetidos{where}. Puede estar incompleto o dañado; si existe, " +
                $"prueba con la copia «{BackupSuffix}» que deja cada guardado.",
                ex);
        }

        if (node is not JsonObject root)
        {
            throw new ProjectFormatException(
                "El archivo no es un proyecto de Rodaje válido: el JSON no es un objeto.");
        }

        return root;
    }

    /// <summary>
    /// El lector respeta las anotaciones de nulabilidad en las propiedades, pero no dentro de las listas:
    /// <c>"clips": [null]</c> llega como un elemento nulo. Se detecta aquí, antes de validar.
    /// </summary>
    internal static List<string> FindNullItems(Project project)
    {
        var problems = new List<string>();

        void Check<T>(IEnumerable<T?> items, string what)
            where T : class
        {
            if (items.Any(i => i is null))
            {
                problems.Add($"Hay un elemento vacío (null) en la lista de {what}.");
            }
        }

        void CheckEffects(List<EffectInstance> effects)
        {
            Check(effects, "efectos");
            foreach (EffectInstance effect in effects.OfType<EffectInstance>())
            {
                Check(effect.Parameters.Values, "parámetros");
                Check(effect.Options.Values, "opciones");
                foreach (Parameter parameter in effect.Parameters.Values.OfType<Parameter>())
                {
                    Check(parameter.Keyframes, "keyframes");
                }
            }
        }

        Check(project.Media, "medios");
        Check(project.Sequences, "secuencias");
        foreach (Sequence sequence in project.Sequences.OfType<Sequence>())
        {
            Check(sequence.VideoTracks, "pistas de video");
            Check(sequence.AudioTracks, "pistas de audio");
            Check(sequence.Markers, "marcadores");
            Check(sequence.Regions, "regiones");
            Check(sequence.AudioBuses, "buses");
            CheckEffects(sequence.MasterEffects);
            foreach (AudioBus bus in sequence.AudioBuses.OfType<AudioBus>())
            {
                CheckEffects(bus.Effects);
            }

            foreach (Track track in sequence.VideoTracks.Concat(sequence.AudioTracks).OfType<Track>())
            {
                Check(track.Clips, "clips");
                Check(track.Sends, "envíos");
                CheckEffects(track.Effects);
                foreach (Clip clip in track.Clips.OfType<Clip>())
                {
                    CheckEffects(clip.Effects);
                    if (clip.Speed?.Curve is { } curve)
                    {
                        Check(curve.Points, "puntos de la curva de velocidad");
                    }

                    if (clip.Generator?.Style is { } style)
                    {
                        Check(style.Font.Fallback, "fuentes de respaldo");
                        Check(style.ExtraStrokes ?? [], "bordes");
                        Check(style.ExtraShadows ?? [], "sombras");
                        Check(style.Typography?.Features ?? [], "funciones OpenType");
                        Check(style.Fill.Gradient?.Stops ?? [], "paradas del degradado");
                        Check(clip.Generator.Spans ?? [], "tramos de formato");

                        foreach (StyleAnimation animation in new[] { style.In, style.Out }.OfType<StyleAnimation>())
                        {
                            Check(animation.Curves.Values, "curvas de la animación");
                            foreach (List<StyleKey> keys in animation.Curves.Values.OfType<List<StyleKey>>())
                            {
                                Check(keys, "puntos de la animación");
                            }
                        }
                    }
                }

                Check(track.Transitions, "transiciones");
                foreach (TransitionInstance transition in track.Transitions.OfType<TransitionInstance>())
                {
                    Check(transition.Options.Values, "opciones");
                }
            }
        }

        return problems;
    }

    private static void TryDelete(SaveFileSystem fileSystem, string path)
    {
        try
        {
            fileSystem.Delete(path);
        }
        catch (IOException)
        {
            // El temporal sobrante no daña nada: el próximo guardado lo sobrescribe.
        }
        catch (UnauthorizedAccessException)
        {
            // Igual que arriba.
        }
    }

    // Antivirus o indexador que abren el archivo recién escrito: ERROR_SHARING_VIOLATION,
    // ERROR_LOCK_VIOLATION o acceso denegado pasajero.
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    internal static bool IsTransient(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && ex.HResult is SharingViolation or LockViolation);

    private static void Retry(SaveFileSystem fileSystem, Action action)
    {
        IReadOnlyList<TimeSpan> delays = fileSystem.RetryDelays;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < delays.Count && IsTransient(ex))
            {
                fileSystem.Sleep(delays[attempt]);
            }
        }
    }

    private static bool TryMove(SaveFileSystem fileSystem, string source, string destination)
    {
        try
        {
            Retry(fileSystem, () => fileSystem.Move(source, destination));
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Operaciones de archivo de <see cref="Save(Project, string)"/>; las pruebas las reemplazan.</summary>
    internal class SaveFileSystem
    {
        public static readonly SaveFileSystem Real = new();

        private static readonly TimeSpan[] DefaultDelays =
            [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(400)];

        /// <summary>Esperas entre intentos ante un bloqueo pasajero (5 intentos en total).</summary>
        public virtual IReadOnlyList<TimeSpan> RetryDelays => DefaultDelays;

        public virtual void Sleep(TimeSpan delay) => Thread.Sleep(delay);

        public virtual bool FileExists(string path) => File.Exists(path);

        public virtual void Replace(string source, string destination, string backup) => File.Replace(source, destination, backup);

        public virtual void Move(string source, string destination) => File.Move(source, destination);

        public virtual void Delete(string path) => File.Delete(path);

        /// <summary>Punto de prueba invocado justo antes de esperar el mutex entre procesos; por omisión no hace nada.</summary>
        public virtual void EnteringCrossProcessWait()
        {
        }
    }
}
