using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MeltySynth;
using NAudio.Wave;

namespace MidiVisualizer;

public static class VideoExporter
{
    public const int Width = 1920;
    public const int Height = 1080;
    public const int Fps = 60;
    private const int SampleRate = 44100;
    private const double LeadInMs = 1800.0;
    private const double TailMs = 2000.0;

    public static string? FindFfmpeg()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(local)) return local;

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }

        string cDrive = @"C:\ffmpeg\bin\ffmpeg.exe";
        if (File.Exists(cDrive)) return cDrive;

        return null;
    }

    public static async Task ExportMp4Async(
        string ffmpegPath,
        string midiFilePath,
        string outputMp4Path,
        SoundEngine soundEngine,
        VisualStyle style,
        Color solidColor,
        double rgbSpeed,
        KeyStyle keyStyle,
        bool showKeys,
        int keyCount,
        IProgress<int> progress)
    {
        var rawNotes = MidiSessionManager.LoadMidiFile(midiFilePath);
        if (rawNotes.Count == 0)
            throw new InvalidOperationException("The selected MIDI file contains no playable notes.");

        double maxEndMs = rawNotes.Max(n => n.EndTimeMs);
        double totalDurationMs = LeadInMs + maxEndMs + TailMs;
        int totalFrames = (int)Math.Ceiling(totalDurationMs / (1000.0 / Fps));

        string tempWav = Path.Combine(Path.GetTempPath(), $"midivis_{Guid.NewGuid():N}.wav");

        try
        {
            // 1. Render offline audio to temp WAV
            await Task.Run(() => RenderAudioWav(tempWav, rawNotes, soundEngine, totalDurationMs));

            // 2. Start FFmpeg process
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-y -f rawvideo -pix_fmt bgra -s {Width}x{Height} -r {Fps} -i - -i \"{tempWav}\" -c:v libx264 -preset fast -crf 18 -pix_fmt yuv420p -c:a aac -b:a 192k -shortest \"{outputMp4Path}\"",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg.exe.");
            _ = process.StandardError.ReadToEndAsync();

            // 3. Render video frames on an STA-compatible offscreen visual
            var offscreen = new VisualizerControl
            {
                VisualStyle = style,
                SolidColor = solidColor,
                RgbSpeed = rgbSpeed,
                KeyStyle = keyStyle,
                ShowKeys = showKeys
            };
            offscreen.SetKeyRange(keyCount);
            offscreen.LoadPlaybackNotes(rawNotes.Select(n => new PlaybackNote
            {
                NoteNumber = n.NoteNumber,
                Velocity = n.Velocity,
                StartTimeMs = n.StartTimeMs,
                EndTimeMs = n.EndTimeMs
            }).ToList());

            var rtb = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            int stride = Width * 4;
            byte[] pixelBuffer = new byte[stride * Height];
            double frameMs = 1000.0 / Fps;

            Stream stdin = process.StandardInput.BaseStream;
            for (int frame = 0; frame < totalFrames; frame++)
            {
                offscreen.StepOfflineFrame(frameMs, Width, Height);
                using (var dc = visual.RenderOpen())
                {
                    offscreen.RenderOffline(dc, Width, Height);
                }

                rtb.Render(visual);
                rtb.CopyPixels(pixelBuffer, stride, 0);
                await stdin.WriteAsync(pixelBuffer, 0, pixelBuffer.Length);

                if (frame % 15 == 0 || frame == totalFrames - 1)
                {
                    progress.Report((int)((frame + 1) * 100.0 / totalFrames));
                }
            }

            await stdin.FlushAsync();
            stdin.Close();
            await process.WaitForExitAsync();

            if (process.ExitCode != 0)
                throw new InvalidOperationException($"FFmpeg exited with code {process.ExitCode}.");
        }
        finally
        {
            if (File.Exists(tempWav))
            {
                try { File.Delete(tempWav); } catch { }
            }
        }
    }

    private static void RenderAudioWav(string wavPath, List<PlaybackNote> notes, SoundEngine soundEngine, double totalDurationMs)
    {
        var synth = soundEngine.CreateOfflineSynthesizer()
            ?? throw new InvalidOperationException("Could not initialize SoundFont synthesizer for offline render.");

        var events = new List<(double TimeMs, bool IsOn, int Note, int Velocity)>(notes.Count * 2);
        foreach (var n in notes)
        {
            events.Add((LeadInMs + n.StartTimeMs, true, n.NoteNumber, n.Velocity));
            events.Add((LeadInMs + n.EndTimeMs, false, n.NoteNumber, 0));
        }
        events.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));

        int totalSamples = (int)Math.Ceiling(totalDurationMs * SampleRate / 1000.0);
        const int blockFrames = 1024;
        float[] left = new float[blockFrames];
        float[] right = new float[blockFrames];
        float[] interleaved = new float[blockFrames * 2];

        using var writer = new WaveFileWriter(wavPath, WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2));
        int eventIndex = 0;
        int renderedFrames = 0;

        while (renderedFrames < totalSamples)
        {
            int frames = Math.Min(blockFrames, totalSamples - renderedFrames);
            double blockEndMs = (renderedFrames + frames) * 1000.0 / SampleRate;

            while (eventIndex < events.Count && events[eventIndex].TimeMs <= blockEndMs)
            {
                var ev = events[eventIndex++];
                if (ev.IsOn)
                    synth.NoteOn(0, ev.Note, ev.Velocity);
                else
                    synth.NoteOff(0, ev.Note);
            }

            synth.Render(left.AsSpan(0, frames), right.AsSpan(0, frames));
            for (int i = 0; i < frames; i++)
            {
                interleaved[i * 2] = left[i];
                interleaved[i * 2 + 1] = right[i];
            }
            writer.WriteSamples(interleaved, 0, frames * 2);
            renderedFrames += frames;
        }
    }
}
