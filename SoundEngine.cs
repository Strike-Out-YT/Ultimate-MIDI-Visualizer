using System.IO;
using System.Reflection;
using MeltySynth;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MidiVisualizer;

public sealed class SoundEngine : IDisposable
{
    private const int SampleRate = 44100;
    private const string DefaultResourceSuffix = "Stein Grand Piano.SF2";

    private readonly object _lock = new();
    private Synthesizer? _synthesizer;
    private WasapiOut? _waveOut;
    private string? _customSf2Path;

    public bool IsEnabled { get; set; } = true;
    public string ActiveSoundFontName { get; private set; } = "Stein Grand Piano (Default)";

    public SoundEngine()
    {
        LoadDefaultSoundFont();
    }

    public void LoadDefaultSoundFont()
    {
        var assembly = Assembly.GetExecutingAssembly();
        string? resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(DefaultResourceSuffix, StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            ActiveSoundFontName = "Default SF2 not found";
            return;
        }

        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            ActiveSoundFontName = "Default SF2 not found";
            return;
        }

        var soundFont = new SoundFont(stream);
        ActivateSynthesizer(new Synthesizer(soundFont, SampleRate), "Stein Grand Piano (Default)");
    }

    public void LoadSoundFont(string sf2Path)
    {
        _customSf2Path = sf2Path;
        var synth = new Synthesizer(sf2Path, SampleRate);
        ActivateSynthesizer(synth, Path.GetFileName(sf2Path));
    }

    public Synthesizer? CreateOfflineSynthesizer()
    {
        if (!string.IsNullOrEmpty(_customSf2Path) && File.Exists(_customSf2Path))
            return new Synthesizer(_customSf2Path, SampleRate);

        var assembly = Assembly.GetExecutingAssembly();
        string? resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(DefaultResourceSuffix, StringComparison.OrdinalIgnoreCase));
        if (resourceName is null) return null;

        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        return stream is null ? null : new Synthesizer(new SoundFont(stream), SampleRate);
    }

    private void ActivateSynthesizer(Synthesizer synth, string displayName)
    {
        var provider = new SynthSampleProvider(synth, _lock);
        var waveOut = new WasapiOut(AudioClientShareMode.Shared, true, 10);
        waveOut.Init(provider);
        waveOut.Play();

        lock (_lock)
        {
            _waveOut?.Stop();
            _waveOut?.Dispose();

            _synthesizer = synth;
            _waveOut = waveOut;
            ActiveSoundFontName = displayName;
        }
    }

    public void NoteOn(int note, int velocity)
    {
        if (!IsEnabled) return;

        lock (_lock)
        {
            _synthesizer?.NoteOn(0, note, velocity);
        }
    }

    public void NoteOff(int note)
    {
        if (!IsEnabled) return;

        lock (_lock)
        {
            _synthesizer?.NoteOff(0, note);
        }
    }

    public void ControlChange(int controller, int value)
    {
        if (!IsEnabled) return;

        lock (_lock)
        {
            _synthesizer?.ProcessMidiMessage(0, 0xB0, controller, value);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _waveOut?.Stop();
            _waveOut?.Dispose();
            _waveOut = null;
            _synthesizer = null;
        }
    }

    private sealed class SynthSampleProvider : ISampleProvider
    {
        private readonly Synthesizer _synth;
        private readonly object _lock;
        private float[] _left = Array.Empty<float>();
        private float[] _right = Array.Empty<float>();

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

        public SynthSampleProvider(Synthesizer synth, object syncLock)
        {
            _synth = synth;
            _lock = syncLock;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int frames = count / 2;
            if (_left.Length < frames)
            {
                _left = new float[frames];
                _right = new float[frames];
            }

            lock (_lock)
            {
                _synth.Render(_left.AsSpan(0, frames), _right.AsSpan(0, frames));
            }

            for (int i = 0; i < frames; i++)
            {
                buffer[offset + i * 2] = _left[i];
                buffer[offset + i * 2 + 1] = _right[i];
            }

            return frames * 2;
        }
    }
}
