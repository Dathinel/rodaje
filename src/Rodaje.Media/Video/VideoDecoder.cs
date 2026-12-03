using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen.Abstractions;
using Rodaje.Core.Timing;
using Rodaje.Media.Gpu;
using Rodaje.Media.Interop;
using Rodaje.Media.Probe;
using Rodaje.Playback;

namespace Rodaje.Media.Video;

/// <summary>Decodificador de video con acceso aleatorio exacto al cuadro.</summary>
/// <remarks>
/// <para>
/// El cuadro <c>n</c> es el que, en orden de presentación, tiene la marca <c>start_time + n / tasa</c>
/// (redondeada al índice más cercano). Pedir el siguiente al último entregado, o uno poco más adelante,
/// sigue decodificando sin seek. Si no, se busca el keyframe anterior con <c>AVSEEK_FLAG_BACKWARD</c>, se
/// comprueba que su marca de presentación no pase del objetivo (el índice del contenedor puede ir por
/// DTS) y se decodifica hacia delante descartando lo anterior.
/// </para>
/// <para>
/// No es seguro entre hilos: las llamadas a <c>GetFrame</c> no pueden solaparse, como garantiza el
/// programador de reproducción. Los cuadros entregados son independientes del decodificador y pueden
/// liberarse en cualquier hilo y después de <see cref="Dispose"/>.
/// </para>
/// </remarks>
public sealed unsafe class VideoDecoder : IVideoFrameSource, IDisposable
{
    private const int MaxSeekAttempts = 24;
    private const int MaxEarlierSeeks = 4;
    private const int MaxConsecutiveErrors = 64;
    private const int MaxDrainFrames = 64;
    private const uint D3D11BindShaderResource = 0x8;
    private const int WorstCaseReferences = 16;
    private const int HwConfigMethodDeviceContext = 0x01; // AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX

    /// <summary>
    /// Superficies que admite un pool de D3D11VA (medido con NVDEC en la RTX 3050: FFmpeg lo deja en 64 y, si se retienen
    /// más cuadros de los que sobran, la decodificación falla o pisa superficies en uso). Las referencias cuentan dentro.
    /// </summary>
    public const int MaxHardwarePoolSurfaces = 64;

    /// <summary>
    /// Con más de 48 superficies, D3D11VA entrega cuadros VP9 negros (medido en una RTX 3050; H.264 y HEVC llegan a 64).
    /// Le pasaba a la reversa de la exportación, que pide el pool más grande que cabe.
    /// </summary>
    public const int MaxVp9HardwarePoolSurfaces = 48;

    private readonly VideoDecoderOptions _options;
    private readonly GpuDevice? _device;

    // GpuDevice solo existe en Windows: con dispositivo, el analizador de plataforma puede dar Windows por hecho.
    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows7.0")]
    private bool HasDevice => _device is not null;
    private readonly int _streamIndex;
    private readonly AVRational _timeBase;
    private readonly long _originTs;
    private readonly long _frameDurationTs;
    private readonly AVColorSpace _streamColorSpace;
    private readonly AVColorRange _streamColorRange;
    private readonly AVColorTransferCharacteristic _streamTransfer;
    private readonly AVColorPrimaries _streamPrimaries;
    private GCHandle _self;
    private AVFormatContext* _format;
    private AVCodecContext* _codec;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private AVFrame* _held;
    private AVFrame* _pending;
    private FrameUploader? _uploader;
    private DecodedFrame? _stillFrame;
    private DecoderSurfacePool? _surfacePool;

    private bool _hasHeld;
    private long _heldSlot;
    private bool _hasPending;
    private bool _packetWaiting;
    private bool _positionValid;
    private bool _inputEnded;
    private bool _drained;
    private long _lastIndex = -1;
    private long _minValidSlot = long.MinValue;
    private int _consecutiveErrors;
    private int _busy;
    private volatile bool _hardwareActive;

    // El hardware rechazó el flujo en get_format: el próximo reset reabre por software con hilos (ver SelectPixelFormat).
    private bool _softwareReopenPending;
    private bool _forceSoftware;
    private long _seeks;
    private long _decodedFrames;
    private long _decodeErrors;
    private long _errorsAtLastReset;
    private bool _damagedFrame;

    // Modo Keyframe en HEVC: cada keyframe se decodifica aparte (ver FeedDecoder).
    private bool _keyframeFed;
    private bool _keyframeDraining;

    // Lo más que se descartó desde el último seek; una petición más exacta obliga a buscar de nuevo.
    private DecodeAccuracy _fedAccuracy;
    private bool _approximate;

    private VideoDecoder(AVFormatContext* format, string path, VideoDecoderOptions options)
    {
        _format = format;
        _options = options;
        try
        {
            Info = MediaProbe.Probe(format, path, scanTimestamps: true);
            Stream = Info.Video ?? throw new MediaException($"El archivo {path} no tiene un flujo de video.");
            _streamIndex = Stream.StreamIndex;
            AVStream* stream = format->streams[_streamIndex];
            for (int i = 0; i < format->nb_streams; i++)
            {
                if (i != _streamIndex)
                {
                    format->streams[i]->discard = AVDiscard.AVDISCARD_ALL;
                }
            }

            _timeBase = stream->time_base;
            _streamColorSpace = stream->codecpar->color_space;
            _streamColorRange = stream->codecpar->color_range;
            _streamTransfer = stream->codecpar->color_trc;
            _streamPrimaries = stream->codecpar->color_primaries;
            FrameRate = Stream.FrameRate;
            _originTs = Av.FromTime(Stream.StartTime, _timeBase);
            _frameDurationTs = Math.Max(1, (long)Av.RoundDiv((Int128)FrameRate.Den * _timeBase.den, (Int128)FrameRate.Num * _timeBase.num));
            _device = OperatingSystem.IsWindowsVersionAtLeast(7) && options.Device is { IsDisposed: false } device ? device : null;
            OpenCodec(stream);
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
            _held = ffmpeg.av_frame_alloc();
            _pending = ffmpeg.av_frame_alloc();
            if (HasDevice)
            {
                _uploader = new FrameUploader();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public MediaInfo Info { get; }

    public VideoStreamInfo Stream { get; }

    public Rational FrameRate { get; }

    /// <summary>Cantidad de cuadros según el contenedor (o estimada por la duración).</summary>
    public long FrameCount => Stream.FrameCount;

    /// <summary>El último <c>get_format</c> eligió D3D11VA (puede volver a software si el hardware no admite el flujo).</summary>
    public bool UsesHardwareDecoding => _hardwareActive;

    /// <summary>Pool de D3D11VA ya creado (tras el primer cuadro), o <c>null</c> si todavía no hay o se decodifica en la CPU.</summary>
    public DecoderSurfacePool? SurfacePool => _surfacePool;

    public VideoDecoderStatistics Statistics => new(
        Interlocked.Read(ref _seeks), Interlocked.Read(ref _decodedFrames), Interlocked.Read(ref _decodeErrors));

    /// <summary>Abre el flujo de video principal del archivo.</summary>
    /// <exception cref="FfmpegNotFoundException">No se pudo cargar FFmpeg.</exception>
    /// <exception cref="MediaException">El archivo no se puede abrir o no tiene video decodificable.</exception>
    public static VideoDecoder Open(string path, VideoDecoderOptions? options = null) =>
        new(Av.OpenInput(path), path, options ?? new VideoDecoderOptions());

    public ValueTask<DecodedFrame?> GetFrameAsync(long frameIndex, CancellationToken cancellationToken)
    {
        try
        {
            return ValueTask.FromResult(GetFrame(frameIndex, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DecodedFrame?>(cancellationToken);
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            return ValueTask.FromException<DecodedFrame?>(ex);
        }
    }

    /// <summary>Decodifica el cuadro con ese índice exacto; <c>null</c> si el medio no lo tiene.</summary>
    /// <remarks>El llamador recibe la única referencia del cuadro y debe liberarlo.</remarks>
    public DecodedFrame? GetFrame(long frameIndex, CancellationToken cancellationToken = default) =>
        GetFrame(frameIndex, DecodeAccuracy.Exact, cancellationToken);

    /// <summary>Decodifica el cuadro pedido con la exactitud dada; <c>null</c> si el medio no lo tiene.</summary>
    /// <remarks>
    /// Un cuadro aproximado lleva su propio índice (menor o igual al pedido). Tras peticiones aproximadas, la primera
    /// exacta vuelve a buscar el keyframe: los cuadros descartados no se pueden recuperar sin decodificar de nuevo.
    /// </remarks>
    public DecodedFrame? GetFrame(long frameIndex, DecodeAccuracy accuracy, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_format == null, this);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw new InvalidOperationException("Las llamadas a GetFrame del mismo decodificador no pueden solaparse.");
        }

        try
        {
            if (Info.IsStillImage)
            {
                frameIndex = 0;
                if (_stillFrame is { } cached && cached.TryRetain())
                {
                    return cached;
                }
            }

            if (_codec == null)
            {
                ReopenCodec();
            }

            if (_softwareReopenPending)
            {
                // Se reabre en el próximo ResetDecoder; forzar la búsqueda lo provoca ya.
                _forceSoftware = true;
                if (HasDevice)
                {
                    _device!.RememberHardwareRefusal(StreamKey);
                }

                _positionValid = false;
            }

            DecodeAccuracy mode = _options.SkipNonReference ? accuracy : DecodeAccuracy.Exact;
            _approximate = mode != DecodeAccuracy.Exact;
            if (mode == DecodeAccuracy.Keyframe && _options.Keyframes?.AtOrBefore(frameIndex) is { } keyframe)
            {
                frameIndex = keyframe;
            }

            if (mode < _fedAccuracy)
            {
                _positionValid = false;
            }

            if (_positionValid && _hasHeld && frameIndex == _lastIndex)
            {
                return Deliver(frameIndex);
            }

            bool forward = _positionValid && frameIndex > _lastIndex && frameIndex - _lastIndex <= _options.MaxForwardDecodeFrames;
            _fedAccuracy = mode;
            _codec->skip_frame = mode switch
            {
                DecodeAccuracy.SkipNonReference => AVDiscard.AVDISCARD_NONREF,
                DecodeAccuracy.Keyframe => AVDiscard.AVDISCARD_NONKEY,
                _ => AVDiscard.AVDISCARD_DEFAULT,
            };
            long backoff = 0;
            for (int attempt = 0; ; attempt++)
            {
                if (!forward && !Seek(frameIndex, backoff, cancellationToken))
                {
                    return null;
                }

                forward = false;
                if (DecodeUntil(frameIndex, cancellationToken, out DecodedFrame? frame))
                {
                    return frame;
                }

                if (attempt >= MaxEarlierSeeks)
                {
                    return null;
                }

                backoff = backoff == 0 ? _frameDurationTs * 8 : backoff * 4;
            }
        }
        catch
        {
            _positionValid = false;
            throw;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    public void Dispose()
    {
        _stillFrame?.Dispose();
        _stillFrame = null;
        if (_format == null)
        {
            return;
        }

        AVFrame* frame = _frame;
        ffmpeg.av_frame_free(&frame);
        frame = _held;
        ffmpeg.av_frame_free(&frame);
        frame = _pending;
        ffmpeg.av_frame_free(&frame);
        _frame = _held = _pending = null;
        AVPacket* packet = _packet;
        ffmpeg.av_packet_free(&packet);
        _packet = null;
        AVCodecContext* codec = _codec;
        ffmpeg.avcodec_free_context(&codec);
        _codec = null;
        AVFormatContext* format = _format;
        ffmpeg.avformat_close_input(&format);
        _format = null;
        if (HasDevice)
        {
            _uploader?.Dispose();
        }

        _uploader = null;
        _surfacePool?.Close();
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    // ---- Apertura ----

    private void OpenCodec(AVStream* stream)
    {
        AVCodec* codec = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);
        if (codec == null)
        {
            throw new MediaException($"FFmpeg no tiene decodificador para {Stream.Codec}.");
        }

        _codec = ffmpeg.avcodec_alloc_context3(codec);
        Av.Check(ffmpeg.avcodec_parameters_to_context(_codec, stream->codecpar), "avcodec_parameters_to_context");
        _codec->pkt_timebase = _timeBase;
        if (!_forceSoftware && _options.AllowHardwareDecoding && HasDevice && _device!.SupportsHardwareDecoding && WantsHardware(codec))
        {
            _self = GCHandle.Alloc(this);
            _codec->opaque = (void*)GCHandle.ToIntPtr(_self);
            _codec->hw_device_ctx = ffmpeg.av_buffer_ref(_device.HardwareDeviceContext);
            _codec->get_format = new AVCodecContext_get_format_func
            {
                Pointer = (nint)(delegate* unmanaged[Cdecl]<AVCodecContext*, AVPixelFormat*, AVPixelFormat>)&SelectPixelFormat,
            };
            _codec->thread_count = 1;
        }
        else
        {
            _codec->thread_count = Math.Max(0, _options.SoftwareThreads);
            _codec->thread_type = ffmpeg.FF_THREAD_FRAME | ffmpeg.FF_THREAD_SLICE;
        }

        int r = ffmpeg.avcodec_open2(_codec, codec, null);
        if (r < 0)
        {
            throw new MediaException($"No se pudo abrir el decodificador de {Stream.Codec}: {Av.ErrorText(r)}.", r);
        }
    }

    /// <summary>Clave del tipo de flujo para recordar los rechazos del hardware: códec, píxel y bits.</summary>
    private string StreamKey => $"{Stream.Codec}:{Stream.PixelFormat}:{Stream.BitDepth}";

    // Con D3D11VA el decodificador va con un solo hilo; si el hardware no puede con el flujo, se decide aquí y el
    // software arranca con todos los hilos en lugar de heredar ese único hilo.
    [System.Runtime.Versioning.SupportedOSPlatform("windows7.0")]
    private bool WantsHardware(AVCodec* codec)
    {
        if (_device!.HardwareRefused(StreamKey))
        {
            return false;
        }

        HardwareDecodeVerdict verdict = HardwareDecodeSupport.Evaluate(Stream.Codec, Stream.PixelFormat, Stream.BitDepth,
            HasD3D11Va(codec), _device.DecodeProfiles, _device.Vendor);
        return verdict != HardwareDecodeVerdict.Unsupported;
    }

    internal static bool HasD3D11Va(AVCodec* codec)
    {
        for (int i = 0; ; i++)
        {
            AVCodecHWConfig* config = ffmpeg.avcodec_get_hw_config(codec, i);
            if (config == null)
            {
                return false;
            }

            if (config->device_type == AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA
                && (config->methods & HwConfigMethodDeviceContext) != 0)
            {
                return true;
            }
        }
    }

    // get_format como puntero a función: sin delegados ni código generado en ejecución (Native AOT).
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static AVPixelFormat SelectPixelFormat(AVCodecContext* context, AVPixelFormat* formats)
    {
#pragma warning disable CA1031 // Una excepción no puede cruzar a código nativo; NONE hace fallar la decodificación.
        try
        {
            var self = GCHandle.FromIntPtr((nint)context->opaque).Target as VideoDecoder;
            AVPixelFormat software = AVPixelFormat.AV_PIX_FMT_NONE;
            for (AVPixelFormat* p = formats; *p != AVPixelFormat.AV_PIX_FMT_NONE; p++)
            {
                if (*p == AVPixelFormat.AV_PIX_FMT_D3D11 && self is not null && context->hw_device_ctx != null
                    && self.TryCreateHardwareFrames(context))
                {
                    self._hardwareActive = true;
                    return *p;
                }

                bool hardware = (ffmpeg.av_pix_fmt_desc_get(*p)->flags & (ulong)ffmpeg.AV_PIX_FMT_FLAG_HWACCEL) != 0;
                if (!hardware && software == AVPixelFormat.AV_PIX_FMT_NONE)
                {
                    software = *p;
                }
            }

            if (self is not null)
            {
                self._hardwareActive = false;
                if (context->hw_device_ctx != null && !self._forceSoftware)
                {
                    self._softwareReopenPending = true;
                }
            }

            return software;
        }
        catch (Exception)
        {
            return AVPixelFormat.AV_PIX_FMT_NONE;
        }
#pragma warning restore CA1031
    }

    // Pool propio para añadir D3D11_BIND_SHADER_RESOURCE (el renderizador muestrea los planos sin copiar)
    // y texturas de sobra para los cuadros que retienen la caché y la pantalla.
    private bool TryCreateHardwareFrames(AVCodecContext* context)
    {
        AVBufferRef* frames = null;
        if (ffmpeg.avcodec_get_hw_frames_parameters(context, context->hw_device_ctx, AVPixelFormat.AV_PIX_FMT_D3D11, &frames) < 0)
        {
            return false;
        }

        var framesContext = (AVHWFramesContext*)frames->data;
        var d3d = (AVD3D11VAFramesContext*)framesContext->hwctx;
        d3d->BindFlags |= D3D11BindShaderResource;
        int references = framesContext->initial_pool_size;
        if (_options.CompactReferencePool && LevelReferenceFrames(context) is { } levelFrames && references > WorstCaseReferences)
        {
            // FFmpeg reserva 16 referencias más su margen; se cambian las 16 por lo que el nivel permite a este tamaño.
            references = references - WorstCaseReferences + levelFrames;
        }

        int bytesPerSample = framesContext->sw_format == AVPixelFormat.AV_PIX_FMT_P010LE ? 2 : 1;
        long surfaceBytes = (long)framesContext->width * framesContext->height * bytesPerSample * 3 / 2;
        int extra = _options.HardwarePoolSizer is { } sizer
            ? sizer(new HardwarePoolRequest(framesContext->width, framesContext->height, surfaceBytes, references))
            : _options.ExtraHardwareFrames;
        int ceiling = context->codec_id == AVCodecID.AV_CODEC_ID_VP9 ? MaxVp9HardwarePoolSurfaces : MaxHardwarePoolSurfaces;
        framesContext->initial_pool_size = Math.Min(ceiling, references + Math.Max(0, extra));
        if (ffmpeg.av_hwframe_ctx_init(frames) < 0)
        {
            ffmpeg.av_buffer_unref(&frames);
            return false;
        }

        ffmpeg.av_buffer_unref(&context->hw_frames_ctx);
        context->hw_frames_ctx = frames;
        _surfacePool?.Close();
        _surfacePool = new DecoderSurfacePool(framesContext->initial_pool_size, surfaceBytes, references);
        return true;
    }

    /// <summary>
    /// Cuadros que el búfer de imágenes decodificadas puede tener según el nivel declarado (H.264 anexo A, HEVC A.4.2);
    /// <c>null</c> si el códec o el nivel no se conocen. Si el flujo declara más referencias que eso, valen las suyas.
    /// </summary>
    internal static int? LevelReferenceFrames(AVCodecID codec, int width, int height, int level, int declaredReferences)
    {
        if (width <= 0 || height <= 0 || level <= 0)
        {
            return null;
        }

        int? frames = codec switch
        {
            AVCodecID.AV_CODEC_ID_H264 => H264MaxDpbMbs(level) is { } mbs
                ? (int)Math.Min(WorstCaseReferences, mbs / ((long)((width + 15) / 16) * ((height + 15) / 16)))
                : null,
            AVCodecID.AV_CODEC_ID_HEVC => HevcMaxLumaPs(level) is { } luma ? HevcMaxDpbSize((long)width * height, luma) : null,
            _ => null,
        };
        return frames is { } f ? Math.Clamp(Math.Max(f, declaredReferences), 1, WorstCaseReferences) : null;
    }

    private static int? LevelReferenceFrames(AVCodecContext* context) =>
        LevelReferenceFrames(context->codec_id, context->coded_width > 0 ? context->coded_width : context->width,
            context->coded_height > 0 ? context->coded_height : context->height, context->level, context->refs);

    private static long? H264MaxDpbMbs(int levelIdc) => levelIdc switch
    {
        9 or 10 => 396,
        11 => 900,
        12 or 13 or 20 => 2376,
        21 => 4752,
        22 or 30 => 8100,
        31 => 18000,
        32 => 20480,
        40 or 41 => 32768,
        42 => 34816,
        50 => 110400,
        51 or 52 => 184320,
        60 or 61 or 62 => 696320,
        _ => null,
    };

    private static long? HevcMaxLumaPs(int levelIdc) => levelIdc switch
    {
        30 => 36864,
        60 => 122880,
        63 => 245760,
        90 => 552960,
        93 => 983040,
        120 or 123 => 2228224,
        150 or 153 or 156 => 8912896,
        180 or 183 or 186 => 35651584,
        _ => null,
    };

    private static int HevcMaxDpbSize(long pictureSamples, long maxLumaPs)
    {
        const int maxDpbPicBuf = 6;
        if (pictureSamples > maxLumaPs)
        {
            return WorstCaseReferences;
        }

        return pictureSamples <= maxLumaPs >> 2 ? Math.Min(4 * maxDpbPicBuf, WorstCaseReferences)
            : pictureSamples <= maxLumaPs >> 1 ? Math.Min(2 * maxDpbPicBuf, WorstCaseReferences)
            : pictureSamples <= (3 * maxLumaPs) >> 2 ? Math.Min(4 * maxDpbPicBuf / 3, WorstCaseReferences)
            : maxDpbPicBuf;
    }

    // ---- Correspondencia entre índices y marcas de tiempo ----

    // Una marca extrema (cabecera o paquete dañados) no tiene índice: antes se truncaba a uno inventado.
    private bool TrySlot(long timestamp, out long slot) => Av.TryFrameSlot(timestamp, _originTs, _timeBase, FrameRate, out slot);

    private long TimestampOf(long frameIndex) =>
        Av.TryFrameTimestamp(frameIndex, _originTs, _timeBase, FrameRate, out long timestamp)
            ? timestamp
            : throw new MediaException($"El cuadro {frameIndex} no tiene marca en la base {_timeBase.num}/{_timeBase.den}; el archivo puede estar dañado.");

    /// <summary>Índice del cuadro decodificado; <c>null</c> si su marca no tiene índice (el cuadro se descarta).</summary>
    private long? SlotOf(AVFrame* frame)
    {
        long ts = frame->pts != ffmpeg.AV_NOPTS_VALUE ? frame->pts : frame->best_effort_timestamp;
        if (ts == ffmpeg.AV_NOPTS_VALUE)
        {
            return _hasHeld ? _heldSlot + 1 : Math.Max(0, _minValidSlot);
        }

        return TrySlot(ts, out long slot) ? slot : null;
    }

    // ---- Seek ----

    private bool Seek(long frameIndex, long extraBackoff, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _seeks);
        long floor = _originTs - _frameDurationTs;
        long target = TimestampOf(frameIndex) - extraBackoff;
        long step = _frameDurationTs;
        bool fromStart = false;
        for (int attempt = 0; attempt < MaxSeekAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ResetDecoder();
            long ts = Math.Max(target, floor);
            int r = fromStart ? SeekToFileStart() : ffmpeg.av_seek_frame(_format, _streamIndex, ts, ffmpeg.AVSEEK_FLAG_BACKWARD);
            if (r < 0 && !fromStart)
            {
                r = ffmpeg.avformat_seek_file(_format, _streamIndex, long.MinValue, ts, long.MaxValue, 0);
            }

            if (r < 0 && !fromStart)
            {
                // Un formato que no sabe buscar esa marca se lee desde el principio.
                fromStart = true;
                continue;
            }

            if (r < 0)
            {
                throw new MediaException($"No se pudo buscar el cuadro {frameIndex}: {Av.ErrorText(r)}.", r);
            }

            if (!ReadFirstKeyPacket(cancellationToken, out long keyTs))
            {
                if (ts <= floor)
                {
                    if (fromStart)
                    {
                        return false;
                    }

                    // MPEG-TS con un solo keyframe (o sin índice): buscar el primer dts cae después de él. Desde el
                    // principio del archivo sí aparece; antes no se veía ni se exportaba ningún cuadro.
                    fromStart = true;
                    continue;
                }

                target = ts - step;
                step *= 2;
                continue;
            }

            // Un keyframe con marca sin índice no sirve de punto de partida: se busca más atrás, como si pasara del objetivo.
            if (!TrySlot(keyTs, out long keySlot))
            {
                if (ts <= floor)
                {
                    return false;
                }

                target = ts - step;
                step *= 2;
                continue;
            }

            if (keySlot > frameIndex)
            {
                if (ts <= floor)
                {
                    return false;
                }

                target = Math.Min(ts, keyTs) - step;
                step *= 2;
                continue;
            }

            // Lo que sale antes del keyframe en orden de presentación (cuadros iniciales de un GOP abierto)
            // depende de referencias que no se decodificaron.
            _minValidSlot = keySlot;
            _positionValid = true;
            return true;
        }

        throw new MediaException($"No se encontró un keyframe anterior al cuadro {frameIndex} tras {MaxSeekAttempts} intentos.");
    }

    // A byte 0 si el formato lo permite (TS, MKV, AVI); si no, a la marca más baja posible.
    private int SeekToFileStart()
    {
        int r = ffmpeg.av_seek_frame(_format, -1, 0, ffmpeg.AVSEEK_FLAG_BYTE);
        return r >= 0 ? r : ffmpeg.avformat_seek_file(_format, _streamIndex, long.MinValue, long.MinValue, long.MaxValue, 0);
    }

    private bool ReadFirstKeyPacket(CancellationToken cancellationToken, out long keyTimestamp)
    {
        int errors = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int r = ffmpeg.av_read_frame(_format, _packet);
            if (r == ffmpeg.AVERROR_EOF)
            {
                keyTimestamp = 0;
                return false;
            }

            if (r < 0)
            {
                Interlocked.Increment(ref _decodeErrors);
                if (++errors > MaxConsecutiveErrors)
                {
                    keyTimestamp = 0;
                    return false;
                }

                continue;
            }

            long ts = _packet->pts != ffmpeg.AV_NOPTS_VALUE ? _packet->pts : _packet->dts;
            if (_packet->stream_index != _streamIndex || (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) == 0 || ts == ffmpeg.AV_NOPTS_VALUE)
            {
                ffmpeg.av_packet_unref(_packet);
                continue;
            }

            _packetWaiting = true;
            keyTimestamp = ts;
            return true;
        }
    }

    private void ResetDecoder()
    {
        // Tras un paquete dañado, avcodec_flush_buffers no reinicia todo el estado interno del decodificador H.264
        // y hasta un IDR posterior sale mal; reabrir el contexto sí. Se reabre si hubo errores o cuadros marcados como dañados;
        // sin ellos se conserva el flush (reabrir en cada seek cuesta ~20 %).
        if (_codec != null)
        {
            DrainFrameThreads();
        }

        long errors = Interlocked.Read(ref _decodeErrors);
        if (_codec == null || errors != _errorsAtLastReset || _damagedFrame || _softwareReopenPending)
        {
            _softwareReopenPending = false;
            ReopenCodec();
            _errorsAtLastReset = errors;
            _damagedFrame = false;
        }
        else
        {
            ffmpeg.avcodec_flush_buffers(_codec);
            DiscardStaleOutput();
        }

        ffmpeg.av_packet_unref(_packet);
        ffmpeg.av_frame_unref(_frame);
        ffmpeg.av_frame_unref(_held);
        ffmpeg.av_frame_unref(_pending);
        _hasHeld = _hasPending = _packetWaiting = false;
        _inputEnded = _drained = false;
        _keyframeFed = _keyframeDraining = false;
        _positionValid = false;
        _consecutiveErrors = 0;
        _lastIndex = -1;
        _minValidSlot = long.MinValue;
    }

    // Con hilos por cuadro el decodificador retiene hasta ~15 paquetes, y avcodec_flush_buffers se traga los errores
    // de los que aún no devolvieron cuadro. Se vacía antes del flush para ver esos errores y cuadros dañados.
    private void DrainFrameThreads()
    {
        if ((_codec->active_thread_type & ffmpeg.FF_THREAD_FRAME) == 0 || _inputEnded)
        {
            return;
        }

        ffmpeg.av_packet_unref(_packet);
        _packetWaiting = false;
        ffmpeg.avcodec_send_packet(_codec, null);
        for (int i = 0; i < MaxDrainFrames; i++)
        {
            int r = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (r == 0)
            {
                _damagedFrame |= _frame->decode_error_flags != 0 || (_frame->flags & ffmpeg.AV_FRAME_FLAG_CORRUPT) != 0;
                ffmpeg.av_frame_unref(_frame);
                continue;
            }

            if (r != ffmpeg.AVERROR_EOF && r != Av.ErrorAgain)
            {
                Interlocked.Increment(ref _decodeErrors);
                continue;
            }

            break;
        }
    }

    // El decodificador HEVC de FFmpeg (sin hilos por cuadro, como en D3D11VA) pasa a su cola de salida varios cuadros de
    // una vez (todos al llegar al final del flujo o a un IRAP) y avcodec_flush_buffers no vacía esa cola: tras el seek
    // salían primero cuadros del sitio anterior, el objetivo parecía pasado y, tras los reintentos, no se entregaba nada.
    // Sin paquetes nuevos, lo que todavía devuelva el decodificador es de antes del flush.
    private void DiscardStaleOutput()
    {
        for (int i = 0; i < MaxDrainFrames && ffmpeg.avcodec_receive_frame(_codec, _frame) == 0; i++)
        {
            ffmpeg.av_frame_unref(_frame);
        }
    }

    private void ReopenCodec()
    {
        AVDiscard skip = _codec != null ? _codec->skip_frame : AVDiscard.AVDISCARD_DEFAULT;
        AVCodecContext* codec = _codec;
        ffmpeg.avcodec_free_context(&codec);
        _codec = null;
        if (_self.IsAllocated)
        {
            _self.Free();
        }

        _hardwareActive = false;
        try
        {
            OpenCodec(_format->streams[_streamIndex]);
        }
        catch
        {
            // Sin esto el siguiente seek haría flush sobre un contexto sin abrir; ResetDecoder reintenta la apertura.
            codec = _codec;
            ffmpeg.avcodec_free_context(&codec);
            _codec = null;
            throw;
        }

        // GetFrame fija skip_frame antes del seek (aproximado o por keyframes); el contexto nuevo no lo trae.
        _codec->skip_frame = skip;
    }

    // ---- Decodificación ----

    /// <summary>Devuelve <c>false</c> si el primer cuadro decodificado ya pasa del objetivo y hay que buscar antes.</summary>
    private bool DecodeUntil(long frameIndex, CancellationToken cancellationToken, out DecodedFrame? result)
    {
        while (true)
        {
            if (!NextFrame(cancellationToken))
            {
                // Fin del flujo: el último cuadro cubre los índices dentro de la duración (tasa variable) y los que el
                // archivo cuenta (un VFR con marcas repetidas tiene más cuadros que su duración por la tasa nominal).
                if (_hasHeld && (Time.FromFrames(frameIndex, FrameRate) < Stream.Duration || frameIndex < FrameCount))
                {
                    _lastIndex = frameIndex;
                    result = Deliver(frameIndex);
                    return true;
                }

                result = null;
                return true;
            }

            if (SlotOf(_frame) is not { } slot || slot < _minValidSlot)
            {
                ffmpeg.av_frame_unref(_frame);
                continue;
            }

            if (slot <= frameIndex)
            {
                ffmpeg.av_frame_unref(_held);
                ffmpeg.av_frame_move_ref(_held, _frame);
                _hasHeld = true;
                _heldSlot = slot;
                if (slot == frameIndex)
                {
                    _lastIndex = frameIndex;
                    result = Deliver(frameIndex);
                    return true;
                }

                continue;
            }

            if (_hasHeld)
            {
                // Hueco en las marcas (tasa variable): el índice lo cubre el último cuadro anterior.
                ffmpeg.av_frame_move_ref(_pending, _frame);
                _hasPending = true;
                _lastIndex = frameIndex;
                result = Deliver(frameIndex);
                return true;
            }

            ffmpeg.av_frame_unref(_frame);
            result = null;
            return false;
        }
    }

    private bool NextFrame(CancellationToken cancellationToken)
    {
        if (_hasPending)
        {
            ffmpeg.av_frame_move_ref(_frame, _pending);
            _hasPending = false;
            return true;
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_drained)
            {
                return false;
            }

            int r = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (r == 0)
            {
                Interlocked.Increment(ref _decodedFrames);
                _consecutiveErrors = 0;
                if (_frame->decode_error_flags != 0 || (_frame->flags & ffmpeg.AV_FRAME_FLAG_CORRUPT) != 0)
                {
                    _damagedFrame = true;
                }

                return true;
            }

            if (_keyframeDraining && (r == ffmpeg.AVERROR_EOF || r == Av.ErrorAgain))
            {
                // Salió todo lo del keyframe anterior: el siguiente empieza como tras un seek.
                ffmpeg.avcodec_flush_buffers(_codec);
                DiscardStaleOutput();
                _keyframeDraining = _keyframeFed = false;
                continue;
            }

            if (r == ffmpeg.AVERROR_EOF)
            {
                _drained = true;
                return false;
            }

            if (r != Av.ErrorAgain)
            {
                RecordError(r);
                continue;
            }

            if (_inputEnded)
            {
                _drained = true;
                return false;
            }

            FeedDecoder();
        }
    }

    private void FeedDecoder()
    {
        while (true)
        {
            if (!_packetWaiting)
            {
                int read = ffmpeg.av_read_frame(_format, _packet);
                if (read == ffmpeg.AVERROR_EOF)
                {
                    EndInput();
                    return;
                }

                if (read < 0)
                {
                    Interlocked.Increment(ref _decodeErrors);
                    if (++_consecutiveErrors > MaxConsecutiveErrors)
                    {
                        EndInput();
                        return;
                    }

                    continue;
                }

                // En modo keyframe el decodificador descartaría el paquete igual, pero con hilos por cuadro cada descarte
                // pasa por el relevo entre hilos: dejarlo en el demuxer multiplica la velocidad por software.
                if (_packet->stream_index != _streamIndex
                    || (_fedAccuracy == DecodeAccuracy.Keyframe && (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) == 0))
                {
                    ffmpeg.av_packet_unref(_packet);
                    continue;
                }
            }

            if (IsolatesKeyframes && _keyframeFed)
            {
                // Con solo keyframes, un CRA de HEVC (GOP abierto) calcula su POC desde cuadros que se descartaron y
                // choca con el keyframe anterior («Duplicate POC»): FFmpeg lo tira y no sale ningún keyframe más. Se
                // vacía el decodificador y se empieza de nuevo en cada keyframe, como tras un seek.
                _packetWaiting = true;
                ffmpeg.avcodec_send_packet(_codec, null);
                _keyframeDraining = true;
                return;
            }

            int sent = ffmpeg.avcodec_send_packet(_codec, _packet);
            if (sent == Av.ErrorAgain)
            {
                _packetWaiting = true;
                return;
            }

            _packetWaiting = false;
            ffmpeg.av_packet_unref(_packet);
            if (sent < 0)
            {
                // Paquete dañado: se descarta y se sigue con el siguiente.
                RecordError(sent);
                continue;
            }

            _keyframeFed = IsolatesKeyframes;
            return;
        }
    }

    private bool IsolatesKeyframes =>
        _fedAccuracy == DecodeAccuracy.Keyframe && _codec->codec_id == AVCodecID.AV_CODEC_ID_HEVC;

    private void EndInput()
    {
        ffmpeg.av_packet_unref(_packet);
        _packetWaiting = false;
        ffmpeg.avcodec_send_packet(_codec, null);
        _inputEnded = true;
    }

    private void RecordError(int error)
    {
        Interlocked.Increment(ref _decodeErrors);
        if (++_consecutiveErrors > MaxConsecutiveErrors)
        {
            throw new MediaException(
                $"El decodificador de {Stream.Codec} falló {MaxConsecutiveErrors} veces seguidas; el último error fue: {Av.ErrorText(error)}.",
                error);
        }
    }

    // ---- Entrega ----

    // En exacto, un cuadro retenido que cubre un hueco de marcas (tasa variable) es el cuadro pedido; en aproximado,
    // el retenido puede ser anterior por los descartes y lleva su propio índice.
    private DecodedFrame Deliver(long frameIndex) => Wrap(_held, _approximate ? _heldSlot : frameIndex);

    private DecodedFrame Wrap(AVFrame* source, long frameIndex)
    {
        AVFrame* clone = ffmpeg.av_frame_clone(source);
        if (clone == null)
        {
            throw new MediaException("av_frame_clone no pudo reservar memoria para el cuadro.");
        }

        IDisposable payload;
        long sizeBytes;
        VideoColor color = VideoColor.Resolve(clone, _streamColorSpace, _streamColorRange, _streamTransfer, _streamPrimaries);
        try
        {
            if ((AVPixelFormat)clone->format == AVPixelFormat.AV_PIX_FMT_D3D11 && HasDevice)
            {
                D3D11TexturePayload texture = D3D11TexturePayload.FromDecoderFrame(_device!, clone, color, _surfacePool);
                clone = null;
                payload = texture;
                sizeBytes = TextureBytes(texture);
            }
            else if (HasDevice && _uploader is not null && (Info.IsStillImage || FrameUploader.HasAlpha(clone) || FrameUploader.CanUpload(_device!, clone)))
            {
                // Un video con alfa (ProRes 4444, VP9 con alfa, animación QuickTime) sube como las imágenes: NV12 y P010 lo perderían.
                // Cambiar qué píxeles salen de aquí exige subir FrameRecipe.Version: el render en caché guarda los de antes.
                D3D11TexturePayload texture = Info.IsStillImage ? _uploader.UploadImage(_device!, clone)
                    : FrameUploader.HasAlpha(clone) ? _uploader.UploadImage(_device!, clone, video: true)
                    : _uploader.Upload(_device!, clone, color);
                payload = texture;
                sizeBytes = TextureBytes(texture);
            }
            else
            {
                var cpu = new CpuFramePayload(clone, color);
                clone = null;
                payload = cpu;
                AVPixFmtDescriptor* desc = ffmpeg.av_pix_fmt_desc_get((AVPixelFormat)source->format);
                int bytes = desc != null && desc->comp[0].depth > 8 ? 2 : 1;
                sizeBytes = (long)cpu.Width * cpu.Height * bytes * 3 / 2;
            }
        }
        finally
        {
            if (clone != null)
            {
                ffmpeg.av_frame_free(&clone);
            }
        }

        Time pts = Time.FromFrames(frameIndex, FrameRate);
        Time next = Time.FromFrames(frameIndex + 1, FrameRate);
        var result = new DecodedFrame(frameIndex, pts, next - pts, payload, sizeBytes);
        if (Info.IsStillImage)
        {
            result.TryRetain();
            _stillFrame = result;
        }

        return result;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows7.0")]
    private static long TextureBytes(D3D11TexturePayload texture) =>
        (long)texture.CodedWidth * texture.CodedHeight * (texture.PixelFormat switch
        {
            FramePixelFormat.Rgba16 => 16,
            FramePixelFormat.Bgra8 => 8,
            FramePixelFormat.P010 or FramePixelFormat.P016 => 6,
            _ => 3,
        }) / 2;
}

/// <summary>Contadores acumulados de un <see cref="VideoDecoder"/>.</summary>
/// <param name="Seeks">Búsquedas de keyframe (las peticiones secuenciales no cuentan).</param>
/// <param name="DecodedFrames">Cuadros que salieron del decodificador, incluidos los descartados.</param>
/// <param name="DecodeErrors">Paquetes o cuadros dañados que se saltaron.</param>
public readonly record struct VideoDecoderStatistics(long Seeks, long DecodedFrames, long DecodeErrors);
