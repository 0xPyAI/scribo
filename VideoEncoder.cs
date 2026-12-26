using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Scribo;

internal sealed record MediaInputs(string[] Cameras, string[] Microphones);

internal sealed record RecordingOptions(CaptureArea Area, int FramesPerSecond, bool ShowPointer,
    bool LimitSize, string? Camera = null, string? Microphone = null)
{
    internal (int Width, int Height) VideoSize()
    {
        if (FramesPerSecond is not (15 or 30) || Area.Width is < 64 or > 16384 ||
            Area.Height is < 64 or > 16384 || (long)Area.Width * Area.Height > 32_000_000)
            throw new InvalidOperationException("Select an area at least 64 × 64 pixels and up to 32 megapixels.");
        var scale = LimitSize ? Math.Min(1, Math.Min(1920d / Area.Width, 1080d / Area.Height)) : 1;
        int Even(int original) => Math.Max(2, (int)(scale * original) & ~1);
        return (Even(Area.Width), Even(Area.Height));
    }

    internal string[] Inputs()
    {
        VideoSize();
        List<string> args = ["-thread_queue_size", "8", "-f", "gdigrab",
            "-draw_mouse", ShowPointer ? "1" : "0", "-framerate", FramesPerSecond.ToString(CultureInfo.InvariantCulture),
            "-offset_x", Area.X.ToString(CultureInfo.InvariantCulture), "-offset_y", Area.Y.ToString(CultureInfo.InvariantCulture),
            "-video_size", FormattableString.Invariant($"{Area.Width}x{Area.Height}"), "-i", "desktop"];
        List<string> devices = [];
        if (Camera != null) devices.Add("video=" + DeviceName(Camera));
        if (Microphone != null) devices.Add("audio=" + DeviceName(Microphone));
        if (devices.Count > 0)
            args.AddRange(["-thread_queue_size", "64", "-f", "dshow", "-rtbufsize", "128M", "-i", string.Join(':', devices)]);
        return [.. args];
    }

    private static string DeviceName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny([':', '\r', '\n', '\0']) >= 0)
            throw new InvalidOperationException("This device name is not supported. Select a different device.");
        return name;
    }

    internal string[] Encoding()
    {
        var (width, height) = VideoSize();
        string screen = FormattableString.Invariant($"scale={width}:{height}:flags=bicubic,setsar=1,setpts=PTS-STARTPTS");
        List<string> args = [];
        if (Camera != null)
        {
            int w = Math.Max(2, width / 4 & ~1), h = Math.Max(2, height / 4 & ~1);
            int inset = Math.Clamp(Math.Min(width, height) / 32, 2, 24);
            string camera = FormattableString.Invariant($"scale={w}:{h}:force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1,setpts=PTS-STARTPTS");
            string graph = FormattableString.Invariant($"[0:v]{screen}[base];[1:v]{camera}[cam];[base][cam]overlay=W-w-{inset}:H-h-{inset}:eof_action=pass[video]");
            args.AddRange(["-filter_complex", graph, "-map", "[video]"]);
        }
        else args.AddRange(["-map", "0:v:0", "-vf", screen]);

        if (Microphone != null)
            args.AddRange(["-map", "1:a:0", "-af", "asetpts=PTS-STARTPTS,aresample=async=1", "-c:a", "aac", "-b:a", "128k"]);
        else args.Add("-an");
        args.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "21", "-pix_fmt", "yuv420p",
            "-r", FramesPerSecond.ToString(CultureInfo.InvariantCulture), "-movflags", "+faststart", "-f", "mp4"]);
        return [.. args];
    }
}

internal static class VideoEncoder
{
    internal static string? Find()
    {
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string folder = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            string candidate = Path.Combine(folder, "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    internal static ProcessStartInfo StartInfo(string executable, IEnumerable<string> arguments)
    {
        if (!Path.IsPathFullyQualified(executable) || !string.Equals(Path.GetFileName(executable),
            "ffmpeg.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(executable))
            throw new FileNotFoundException("Choose an installed ffmpeg.exe with gdigrab, DirectShow and libx264 support.");
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (string arg in arguments) info.ArgumentList.Add(arg);
        return info;
    }

    internal static MediaInputs ParseDevices(string output)
    {
        List<string> video = [], audio = [];
        foreach (var line in output.Split('\n'))
        {
            var match = Regex.Match(line, "\"([^\"]+)\"\\s+\\((video|audio)\\)", RegexOptions.CultureInvariant);
            if (match.Success)
                (match.Groups[2].Value == "video" ? video : audio).Add(match.Groups[1].Value);
        }
        return new MediaInputs(video.Distinct().ToArray(), audio.Distinct().ToArray());
    }

    internal static async Task<MediaInputs> DevicesAsync(string executable, CancellationToken token)
    {
        var info = StartInfo(executable, ["-hide_banner", "-nostdin", "-list_devices", "true", "-f", "dshow", "-i", "dummy"]);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("FFmpeg could not start.");
        try
        {
            var output = process.StandardError.ReadToEndAsync(token);
            var discard = process.StandardOutput.ReadToEndAsync(token);
            await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(10), token);
            await discard;
            // Listing DirectShow devices exits with a non-zero code even when successful.
            return ParseDevices(await output);
        }
        finally { if (!process.HasExited) process.Kill(); }
    }
}
