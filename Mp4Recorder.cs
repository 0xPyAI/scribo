using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Scribo;

internal sealed class Mp4Recorder
{
    private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private int _frames;
    internal bool Started => Volatile.Read(ref _frames) > 0;
    internal TimeSpan Elapsed => _elapsed.Elapsed;
    internal string Destination { get; }
    internal Task Completion { get; }

    internal Mp4Recorder(string executable, string path, RecordingOptions options)
        : this(executable, path, options.Inputs(), options.Encoding()) { }

    // The encoder pipeline can also be exercised with generated test inputs
    // without accessing a monitor, a microphone or a camera.
    internal Mp4Recorder(string executable, string path, string[] inputs, string[] output)
    {
        Destination = Path.GetFullPath(path);
        if (!Destination.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose an MP4 file.");
        string directory = Path.GetDirectoryName(Destination)!;
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("Recording folder not found.");
        string working = Path.Combine(directory, $"Scribo-{Guid.NewGuid():N}.recording.mp4");
        bool overwrite = File.Exists(Destination);

        var info = VideoEncoder.StartInfo(executable, ["-hide_banner", "-nostats", "-loglevel", "warning",
            "-progress", "pipe:1", "-n", .. inputs, .. output, working]);
        var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start FFmpeg.");
        try
        {
            var job = EncoderJob.Attach(process);
            Completion = Task.Run(() => RecordAsync(process, job, working, overwrite));
        }
        catch
        {
            if (!process.HasExited) process.Kill();
            process.Dispose();
            throw;
        }
    }

    internal Task StopAsync()
    {
        _stop.TrySetResult();
        return Completion;
    }

    private async Task ProgressAsync(StreamReader reader)
    {
        while (await reader.ReadLineAsync() is string line)
            if (line.StartsWith("frame=", StringComparison.Ordinal) &&
                int.TryParse(line.AsSpan(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out int frames))
                Volatile.Write(ref _frames, frames);
    }

    private static async Task<string> ReadErrorsAsync(StreamReader reader)
    {
        var lines = new Queue<string>();
        while (await reader.ReadLineAsync() is string line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            lines.Enqueue(line[..Math.Min(line.Length, 220)]);
            if (lines.Count > 4) lines.Dequeue();
        }
        return string.Join(Environment.NewLine, lines);
    }

    private async Task RecordAsync(Process process, EncoderJob job, string working, bool overwrite)
    {
        bool complete = false;
        try
        {
            using (process)
            using (job)
            {
                var log = ReadErrorsAsync(process.StandardError);
                var progress = ProgressAsync(process.StandardOutput);
                var exit = process.WaitForExitAsync();
                var start = Stopwatch.StartNew();
                while (!Started && !exit.IsCompleted && !_stop.Task.IsCompleted && start.Elapsed.TotalSeconds < 20)
                    await Task.WhenAny(exit, _stop.Task, Task.Delay(150));
                if (!Started && !exit.IsCompleted && !_stop.Task.IsCompleted)
                    throw new TimeoutException("No video frames arrived. Check display and device permissions, then try again.");
                if (await Task.WhenAny(exit, _stop.Task) == _stop.Task && !process.HasExited)
                {
                    try
                    {
                        // A normal quit flushes the last frames and writes the MP4 index.
                        await process.StandardInput.WriteLineAsync("q");
                        await process.StandardInput.FlushAsync();
                    }
                    catch (IOException) { }
                    try { await exit.WaitAsync(TimeSpan.FromSeconds(45)); }
                    catch (TimeoutException)
                    {
                        throw new TimeoutException("FFmpeg could not finish the recording within 45 seconds.");
                    }
                }
                await exit;
                await progress;
                string errors = await log;
                if (!_stop.Task.IsCompleted || process.ExitCode != 0 || !Started ||
                    !File.Exists(working) || new FileInfo(working).Length < 128)
                    throw new InvalidOperationException(("Recording stopped before a complete video could be saved. " +
                        "Check FFmpeg and the selected inputs.\n\n" + errors).TrimEnd());
            }
            complete = true;
            try { File.Move(working, Destination, overwrite); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Could not move the finished recording. Your video is available at\n{working}", ex);
            }
        }
        finally
        {
            _elapsed.Stop();
            if (!complete)
            {
                try { File.Delete(working); }
                catch (Exception ex) { Logger.LogException("Incomplete recording cleanup", ex); }
            }
        }
    }
}
