using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

namespace SimpleFences.Capture;

/// <summary>Outcome of a recording.</summary>
public sealed record RecordingResult(string Path, TimeSpan Duration, int Frames, bool ReachedLimit);

/// <summary>Windows has no H.264/MP4 encoder that can be used (for example an "N" edition without the Media Feature Pack).</summary>
public sealed class EncoderUnavailableException(string reason)
    : InvalidOperationException($"The video encoder is not available ({reason}).")
{
    public string Reason { get; } = reason;
}

/// <summary>
/// Screen recording to MP4 (H.264, no audio). Frames come from Windows.Graphics.Capture and are encoded by Media
/// Foundation through MediaTranscoder (hardware encoder when the GPU has one): no codec is shipped with the app.
/// Stops at the time limit, when <see cref="Stop"/> is called, or when the captured window closes.
/// </summary>
public sealed class ScreenRecorder : IDisposable
{
    /// <summary>A still screen repeats its picture this often (5 times a second: tiny frames, correct video length).</summary>
    private static readonly TimeSpan RepeatAfter = TimeSpan.FromMilliseconds(200);

    private readonly GraphicsCaptureItem _item;
    private readonly TimeSpan _limit;
    private readonly bool _includeCursor;
    private readonly int _fps;
    private readonly object _gate = new();
    private readonly AutoResetEvent _frameReady = new(false);
    private readonly System.Diagnostics.Stopwatch _wallClock = new();
    private IDirect3DDevice? _device;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private Direct3D11CaptureFrame? _latest;
    private HeldFrame? _held;
    private volatile bool _running;
    private TimeSpan _start;
    private TimeSpan _lastSample = TimeSpan.MinValue;
    private volatile bool _stopping;
    private int _frames;
    private bool _reachedLimit;

    private ScreenRecorder(GraphicsCaptureItem item, TimeSpan limit, bool includeCursor, int fps, bool hardwareEncoding)
    {
        _item = item;
        _limit = limit;
        _includeCursor = includeCursor;
        _fps = fps;
        _hardwareEncoding = hardwareEncoding;
        item.Closed += (_, _) => Stop();
    }

    private readonly bool _hardwareEncoding;

    public static ScreenRecorder ForMonitor(IntPtr hmonitor, TimeSpan limit, bool includeCursor, int fps = 30, bool hardwareEncoding = true) =>
        new(CaptureInterop.ForMonitor(hmonitor), limit, includeCursor, fps, hardwareEncoding);

    public static ScreenRecorder ForWindow(IntPtr hwnd, TimeSpan limit, bool includeCursor, int fps = 30, bool hardwareEncoding = true) =>
        new(CaptureInterop.ForWindow(hwnd), limit, includeCursor, fps, hardwareEncoding);

    /// <summary>Time recorded so far (for the indicator).</summary>
    public TimeSpan Elapsed { get; private set; }

    /// <summary>
    /// Records until the limit or <see cref="Stop"/>; the file is complete when the task ends. Throws
    /// <see cref="EncoderUnavailableException"/> when Windows has no usable H.264 encoder (the empty file is removed).
    /// Continuations do not need the caller's thread, so a UI thread may wait for the task while shutting down.
    /// </summary>
    public async Task<RecordingResult> RecordAsync(string path)
    {
        _running = true;
        try
        {
            return await RecordCoreAsync(path).ConfigureAwait(false);
        }
        catch
        {
            TryDeleteEmpty(path);
            throw;
        }
        finally
        {
            Cleanup();
            _running = false;
        }
    }

    private static void TryDeleteEmpty(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length == 0)
            {
                info.Delete(); // only the empty file this recorder created itself
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind; harmless (0 bytes).
        }
    }

    private async Task<RecordingResult> RecordCoreAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        int width = _item.Size.Width, height = _item.Size.Height;
        _device = CaptureInterop.CreateDevice();
        // 3 buffers: one held for repeating a still picture, one being encoded, one for the next change.
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, _item.Size);
        _session = _pool.CreateCaptureSession(_item);
        ScreenCapture.Configure(_session, _includeCursor);
        _pool.FrameArrived += OnFrameArrived;

        var source = new MediaStreamSource(new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height)))
        {
            BufferTime = TimeSpan.Zero,
        };
        source.Starting += OnStarting;
        source.SampleRequested += OnSampleRequested;

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p); // H.264 in MP4
        profile.Audio = null; // no microphone, no system sound
        profile.Video.Width = (uint)(width & ~1);
        profile.Video.Height = (uint)(height & ~1);
        profile.Video.Bitrate = (uint)Math.Clamp(width * height * _fps / 8, 2_000_000, 20_000_000);
        profile.Video.FrameRate.Numerator = (uint)_fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Video.PixelAspectRatio.Numerator = 1;
        profile.Video.PixelAspectRatio.Denominator = 1;

        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = _hardwareEncoding };
        await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite)) // never overwrites
        {
            var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, file.AsRandomAccessStream(), profile).AsTask().ConfigureAwait(false);
            if (!prepared.CanTranscode)
            {
                throw new EncoderUnavailableException(prepared.FailureReason.ToString());
            }

            _session.StartCapture();
            await prepared.TranscodeAsync().AsTask().ConfigureAwait(false);
        }

        return new RecordingResult(path, Elapsed, _frames, _reachedLimit);
    }

    public void Stop()
    {
        _stopping = true;
        _frameReady.Set();
    }

    public void Dispose()
    {
        Stop();
        if (!_running)
        {
            Cleanup();
            _frameReady.Dispose();
        }

        // Still encoding (closing the app): RecordAsync releases everything itself when the encoder finishes.
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        var frame = sender.TryGetNextFrame();
        if (frame is null)
        {
            return;
        }

        lock (_gate)
        {
            _latest?.Dispose(); // the encoder only wants the newest picture
            _latest = frame;
        }

        _frameReady.Set();
    }

    /// <summary>The next new picture; null when stopping, or after <paramref name="idle"/> without a change.</summary>
    private Direct3D11CaptureFrame? WaitForFrame(TimeSpan? idle = null)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!_stopping)
        {
            // Windows sends a frame only when the picture changes: a still screen must also end at the limit.
            if (_wallClock.IsRunning && _wallClock.Elapsed >= _limit)
            {
                _reachedLimit = true;
                _stopping = true;
                break;
            }

            _frameReady.WaitOne(TimeSpan.FromMilliseconds(50));
            lock (_gate)
            {
                if (_latest is { } frame)
                {
                    _latest = null;
                    return frame;
                }
            }

            if (idle is { } limit && waited.Elapsed >= limit)
            {
                return null;
            }
        }

        return null;
    }

    private void OnStarting(MediaStreamSource sender, MediaStreamSourceStartingEventArgs args)
    {
        var first = WaitForFrame();
        if (first is null)
        {
            return;
        }

        _start = first.SystemRelativeTime;
        _firstFrame = first; // also the first picture of the video (a still screen sends no further frames)
        _wallClock.Start();
        args.Request.SetActualStartPosition(_start);
    }

    private Direct3D11CaptureFrame? _firstFrame;

    private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
    {
        var interval = TimeSpan.FromSeconds(1.0 / _fps);
        while (true)
        {
            var frame = Interlocked.Exchange(ref _firstFrame, null) ?? WaitForFrame(_held is null ? null : RepeatAfter);
            if (frame is null)
            {
                if (_stopping || _held is not { } held)
                {
                    args.Request.Sample = null; // end of the video
                    return;
                }

                // The picture did not change: the previous one is shown again, so a still screen keeps its real
                // length in the video instead of collapsing to a single frame.
                var now = _start + _wallClock.Elapsed;
                if (now - _start >= _limit)
                {
                    _reachedLimit = true;
                    _stopping = true;
                    args.Request.Sample = null;
                    return;
                }

                if (now <= _lastSample)
                {
                    continue;
                }

                _lastSample = now;
                Elapsed = now - _start;
                args.Request.Sample = CreateSample(held, now);
                _frames++;
                return;
            }

            var time = frame.SystemRelativeTime;
            Elapsed = time - _start;
            if (Elapsed >= _limit)
            {
                _reachedLimit = true;
                frame.Dispose();
                _stopping = true;
                args.Request.Sample = null;
                return;
            }

            if (_lastSample != TimeSpan.MinValue && time - _lastSample < interval * 0.9)
            {
                frame.Dispose(); // above the frame rate: skip (less CPU/GPU for the encoder)
                continue;
            }

            _lastSample = time;
            args.Request.Sample = CreateSample(Hold(frame), time);
            _frames++;
            return;
        }
    }

    /// <summary>The newest frame given to the encoder is kept (to repeat it); the one before is released once encoded.</summary>
    private HeldFrame Hold(Direct3D11CaptureFrame frame)
    {
        var next = new HeldFrame(frame);
        lock (_gate)
        {
            if (_held is { } previous)
            {
                previous.Replaced = true;
                previous.DisposeIfDone();
            }

            _held = next;
        }

        return next;
    }

    private MediaStreamSample CreateSample(HeldFrame held, TimeSpan time)
    {
        lock (_gate)
        {
            held.Pending++;
        }

        var sample = MediaStreamSample.CreateFromDirect3D11Surface(held.Frame.Surface, time);
        sample.Processed += (_, _) =>
        {
            lock (_gate)
            {
                held.Pending--;
                held.DisposeIfDone(); // the capture buffer goes back to the pool once encoded and replaced
            }
        };
        return sample;
    }

    private void Cleanup()
    {
        if (_pool is { } pool)
        {
            pool.FrameArrived -= OnFrameArrived;
        }

        Interlocked.Exchange(ref _firstFrame, null)?.Dispose();
        lock (_gate)
        {
            _latest?.Dispose();
            _latest = null;
            _held?.ForceDispose();
            _held = null;
        }

        _session?.Dispose();
        _session = null;
        _pool?.Dispose();
        _pool = null;
    }

    /// <summary>A captured frame used by one or more samples (the same picture repeated while the screen is still).</summary>
    private sealed class HeldFrame(Direct3D11CaptureFrame frame)
    {
        private bool _disposed;

        public Direct3D11CaptureFrame Frame { get; } = frame;

        public int Pending { get; set; }

        public bool Replaced { get; set; }

        public void DisposeIfDone()
        {
            if (Replaced && Pending <= 0)
            {
                ForceDispose();
            }
        }

        public void ForceDispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                Frame.Dispose();
            }
        }
    }

    /// <summary>
    /// Self-test of the encoding half without capturing anything: <paramref name="seconds"/> of generated, moving
    /// frames go through the same Media Foundation H.264/MP4 pipeline.
    /// </summary>
    public static async Task<int> EncodeTestPatternAsync(string path, int width, int height, int fps, int seconds)
    {
        int total = fps * seconds, index = 0;
        var source = new MediaStreamSource(new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height)))
        {
            BufferTime = TimeSpan.Zero,
        };
        var frameTime = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / fps);
        source.SampleRequested += (_, args) =>
        {
            if (index >= total)
            {
                args.Request.Sample = null;
                return;
            }

            var pixels = new byte[width * height * 4];
            int square = height / 4, left = (int)((width - square) * (index / (double)total)), top = (height - square) / 2;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int p = (y * width + x) * 4;
                    bool inside = x >= left && x < left + square && y >= top && y < top + square;
                    pixels[p] = (byte)(inside ? 40 : 90 + y * 100 / height);      // B
                    pixels[p + 1] = (byte)(inside ? 80 : 60);                     // G
                    pixels[p + 2] = (byte)(inside ? 240 : 30 + x * 120 / width);  // R
                    pixels[p + 3] = 255;
                }
            }

            var sample = MediaStreamSample.CreateFromBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(pixels), frameTime * index);
            sample.Duration = frameTime;
            args.Request.Sample = sample;
            index++;
        };

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
        profile.Audio = null;
        profile.Video.Width = (uint)width;
        profile.Video.Height = (uint)height;
        profile.Video.FrameRate.Numerator = (uint)fps;
        profile.Video.FrameRate.Denominator = 1;
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite);
        var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, file.AsRandomAccessStream(), profile);
        if (!prepared.CanTranscode)
        {
            throw new InvalidOperationException($"The video encoder is not available ({prepared.FailureReason}).");
        }

        await prepared.TranscodeAsync();
        return index;
    }
}
