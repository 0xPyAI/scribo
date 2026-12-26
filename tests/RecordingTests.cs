using System.Diagnostics;
using System.IO;
using System.Windows;
using Xunit;

namespace Scribo.Tests;

public class RecordingTests
{
    private static readonly CaptureArea Desktop = new(-1280, -250, 3200, 1330);
    private static readonly RecordingOptions Default = new(Desktop, 30, true, true);

    [Fact]
    public void SelectionUsesPhysicalCoordinatesAndKeepsDevicesOff()
    {
        var area = Desktop.Crop(new Int32Rect(5, 6, 321, 223));
        Assert.Equal(new CaptureArea(-1275, -244, 321, 223), area);
        Assert.True(area.Contains(-1275, -244));
        Assert.False(area.Contains(-1275 + 321, -244));
        Assert.Throws<ArgumentOutOfRangeException>(() => Desktop.Crop(new Int32Rect(0, 0, 3201, 20)));
        var settings = Default with { Area = area };
        var input = settings.Inputs();
        Assert.Contains("-1275", input);
        Assert.Contains("-244", input);
        Assert.Contains("321x223", input);
        Assert.DoesNotContain("dshow", input);
        Assert.Contains("-an", settings.Encoding());
        Assert.Equal((320, 222), settings.VideoSize());
        Assert.Equal((1920, 798), Default.VideoSize());
        Assert.Throws<InvalidOperationException>(() => (Default with { Area = new CaptureArea(0, 0, 12, 3) }).Inputs());
    }

    [Fact]
    public void CameraAndMicrophoneAreExplicitSingleArguments()
    {
        var devices = VideoEncoder.ParseDevices("""
            [dshow @ 123] "Studio camera (USB)" (video)
            [dshow @ 123]   Alternative name "@device_pnp_foo"
            [dshow @ 123] "USB & Audio" (audio)
            [dshow @ 123] "USB & Audio" (audio)
            """);
        var camera = Assert.Single(devices.Cameras);
        var microphone = Assert.Single(devices.Microphones);
        var settings = Default with { Camera = camera, Microphone = microphone };
        Assert.Contains("video=Studio camera (USB):audio=USB & Audio", settings.Inputs());
        Assert.Contains(settings.Encoding(), arg => arg.Contains("overlay="));
        Assert.Contains("1:a:0", settings.Encoding());
        Assert.DoesNotContain("-an", settings.Encoding());
        Assert.DoesNotContain("-filter_complex", (Default with { Microphone = microphone }).Encoding());
        Assert.Contains("-an", (Default with { Camera = camera }).Encoding());
        Assert.Throws<InvalidOperationException>(() => (Default with { Camera = "USB:audio=unselected" }).Inputs());
    }

    [Fact]
    public async Task EncoderFailureLeavesTheDestinationAlone()
    {
        string? exe = VideoEncoder.Find();
        if (exe == null) Assert.Skip("FFmpeg is not installed.");
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string destination = Path.Combine(temp.FullName, "Keep this.mp4");
            File.WriteAllText(destination, "existing video");
            var failure = new Mp4Recorder(exe, destination, ["-f", "lavfi", "-i", "testsrc2=size=64x64"],
                ["-c:v", "not-a-real-codec", "-t", "1"]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failure.Completion);
            Assert.Equal("existing video", File.ReadAllText(destination));
            Assert.Single(temp.GetFiles());
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task EncoderFinalizesSyntheticScreenCameraAndAudio()
    {
        string? exe = VideoEncoder.Find();
        if (exe == null) Assert.Skip("FFmpeg is not installed.");
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string output = Path.Combine(temp.FullName, "Annotated screen & camera.mp4");
            string[] inputs = ["-re", "-f", "lavfi", "-i", "testsrc2=size=480x270:rate=15",
                "-re", "-f", "lavfi", "-i", "color=red:size=160x120:rate=15[out0];sine=frequency=440:sample_rate=48000[out1]"];
            var settings = new RecordingOptions(new CaptureArea(0, 0, 480, 270), 15, true, false, "Camera", "Mic");
            var recorder = new Mp4Recorder(exe, output, inputs, settings.Encoding());
            try
            {
                for (int i = 0; i < 160 && !recorder.Started && !recorder.Completion.IsCompleted; i++)
                    await Task.Delay(75, TestContext.Current.CancellationToken);
            }
            finally { await recorder.StopAsync(); }
            Assert.True(recorder.Started);
            Assert.True(new FileInfo(output).Length > 1024);
            Assert.Single(temp.GetFiles());
            var arguments = new[] { "-hide_banner", "-nostdin", "-v", "error", "-i", output,
                "-map", "0:v:0", "-map", "0:a:0", "-f", "null", "-" };
            using var verify = Process.Start(VideoEncoder.StartInfo(exe, arguments))!;
            var errors = verify.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            await verify.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal("", await errors);
            Assert.Equal(0, verify.ExitCode);
        }
        finally { temp.Delete(true); }
    }
}
