using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MidiVisualizer;

public enum VisualStyle
{
    Rainbow,
    Solid,
    SolidParticles,
    Rgb,
    RgbParticles,
    Fire,
    Lightning,
    Neon,
    Ice,
    Galaxy,
    Velocity
}

public enum KeyStyle
{
    Original,
    Tapered,
    ThinTapered
}

public sealed class VisualizerControl : FrameworkElement
{
    private const double WhiteKeyHeight = 46;
    private const double NoteVerticalGap = 6.0;
    private const double NoteHorizontalInset = 1.2;
    private const double NoteScrollSpeed = 2.4;
    private const double PlaybackPixelsPerMs = 0.22;
    private const double PlaybackLeadInMs = 1800.0;
    private const int MaxParticles = 500;

    private int _minMidiNote = 21;
    private int _maxMidiNote = 108;
    private int _whiteKeyCount = 52;

    private readonly List<NoteBlock> _activeNotes = new(64);
    private readonly List<Particle> _particles = new(MaxParticles);
    private readonly List<PlaybackNote> _playbackNotes = new();
    private readonly Dictionary<int, NoteBlock> _mouseHeldNotes = new();
    private readonly Dictionary<(uint rgb, int alphaBucket), SolidColorBrush> _brushCache = new(256);
    private readonly Dictionary<(uint rgb, int alphaBucket), Pen> _penCache = new(128);
    private readonly Random _rng = new();

    private double _hue;
    private double _playbackTimeMs;
    private DateTime _lastFrame = DateTime.UtcNow;

    public bool IsPlayingBack { get; private set; }
    public event EventHandler? DoubleClickRequested;

    // Pre-frozen static brushes & pens for zero-allocation rendering
    private static readonly SolidColorBrush BgBrush = CreateFrozenBrush(Color.FromRgb(0x12, 0x12, 0x19));
    private static readonly LinearGradientBrush WhiteKeyBrush = CreateFrozenGradient(
        Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xDD, 0xDD, 0xE6));
    private static readonly LinearGradientBrush WhiteKeyHeldBrush = CreateFrozenGradient(
        Color.FromRgb(0xB4, 0xAE, 0xFF), Color.FromRgb(0x7C, 0x73, 0xFF));
    private static readonly LinearGradientBrush BlackKeyBrush = CreateFrozenGradient(
        Color.FromRgb(0x30, 0x30, 0x3C), Color.FromRgb(0x0B, 0x0B, 0x10));
    private static readonly SolidColorBrush BlackKeyHeldBrush = CreateFrozenBrush(Color.FromRgb(0x6C, 0x63, 0xFF));
    private static readonly Pen KeyBorderPen = CreateFrozenPen(Color.FromRgb(0x45, 0x45, 0x55), 1.0);
    private static readonly Pen NoteBorderPen = CreateFrozenPen(Color.FromArgb(90, 255, 255, 255), 0.8);
    private static readonly SolidColorBrush WhiteCoreBrush = CreateFrozenBrush(Color.FromArgb(170, 255, 255, 255));

    public VisualStyle VisualStyle { get; set; } = VisualStyle.Rainbow;
    public Color SolidColor { get; set; } = Colors.Red;
    public double RgbSpeed { get; set; } = 1.0;
    public KeyStyle KeyStyle { get; set; } = KeyStyle.Original;
    public bool ShowKeys { get; set; } = true;
    public bool IsTransparent { get; set; }
    public SoundEngine? SoundEngine { get; set; }

    public VisualizerControl()
    {
        ClipToBounds = true;
        Loaded += (_, _) =>
        {
            _lastFrame = DateTime.UtcNow;
            CompositionTarget.Rendering += OnRendering;
        };
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    public int KeyCount { get; private set; } = 88;

    public void SetKeyRange(int keyCount)
    {
        KeyCount = keyCount;
        (_minMidiNote, _maxMidiNote) = keyCount switch
        {
            76 => (28, 103),
            61 => (36, 96),
            49 => (36, 84),
            25 => (48, 72),
            _ => (21, 108)
        };

        int white = 0;
        for (int n = _minMidiNote; n <= _maxMidiNote; n++)
        {
            if (!IsBlackKey(n)) white++;
        }
        _whiteKeyCount = white;
        InvalidateVisual();
    }

    public void LoadPlaybackNotes(List<PlaybackNote> notes)
    {
        StopPlayback();
        _playbackNotes.Clear();
        _playbackNotes.AddRange(notes);
        _playbackTimeMs = -PlaybackLeadInMs;
        IsPlayingBack = _playbackNotes.Count > 0;
    }

    public void PausePlayback() => IsPlayingBack = false;

    public void ResumePlayback()
    {
        if (_playbackNotes.Count > 0)
            IsPlayingBack = true;
    }

    public void StopPlayback()
    {
        IsPlayingBack = false;
        foreach (var note in _playbackNotes)
        {
            if (note.AudioTriggered && !note.AudioStopped)
                SoundEngine?.NoteOff(note.NoteNumber);
            note.AudioTriggered = false;
            note.AudioStopped = false;
            note.SpawnedHitParticles = false;
        }
        _playbackNotes.Clear();
        _playbackTimeMs = 0;
    }

    public void NoteOn(int midiNote, int velocity, bool playAudio = true)
    {
        if (midiNote < _minMidiNote || midiNote > _maxMidiNote) return;

        double keyboardTop = Math.Max(0, ActualHeight - WhiteKeyHeight);

        // Enforce a clean vertical gap between consecutive notes on the same key
        foreach (var existing in _activeNotes)
        {
            if (existing.Note == midiNote && !existing.Held)
            {
                double bottom = existing.Y + existing.Height;
                if (bottom > keyboardTop - NoteVerticalGap)
                {
                    existing.Y = keyboardTop - NoteVerticalGap - existing.Height;
                }
            }
        }

        var block = new NoteBlock(midiNote, velocity, VisualStyle, SolidColor, _hue, keyboardTop, this);
        _activeNotes.Add(block);
        SpawnInitialParticles(block);

        if (playAudio) SoundEngine?.NoteOn(midiNote, velocity);
    }

    public void NoteOff(int midiNote, bool playAudio = true)
    {
        foreach (var block in _activeNotes)
        {
            if (block.Note == midiNote && block.Held)
                block.Held = false;
        }
        if (playAudio) SoundEngine?.NoteOff(midiNote);
    }

    internal void StepOfflineFrame(double elapsedMs, double width, double height)
    {
        double dt = elapsedMs * 0.06;
        if (VisualStyle is VisualStyle.Rgb or VisualStyle.RgbParticles or VisualStyle.Neon)
        {
            _hue = (_hue + RgbSpeed * dt) % 360.0;
        }

        if (IsPlayingBack)
        {
            _playbackTimeMs += elapsedMs;
            double keyboardTop = Math.Max(0, height - WhiteKeyHeight);

            foreach (var pn in _playbackNotes)
            {
                if (pn.NoteNumber < _minMidiNote || pn.NoteNumber > _maxMidiNote) continue;

                if (!pn.AudioTriggered && _playbackTimeMs >= pn.StartTimeMs)
                {
                    pn.AudioTriggered = true;
                    if (!pn.SpawnedHitParticles)
                    {
                        pn.SpawnedHitParticles = true;
                        var tempBlock = new NoteBlock(pn.NoteNumber, pn.Velocity, VisualStyle, SolidColor, _hue, keyboardTop, this, width);
                        SpawnInitialParticles(tempBlock);
                    }
                }
                else if (pn.AudioTriggered && !pn.AudioStopped && _playbackTimeMs >= pn.EndTimeMs)
                {
                    pn.AudioStopped = true;
                }
            }
        }

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Update(dt, _rng);
            if (p.Life <= 0)
            {
                int last = _particles.Count - 1;
                _particles[i] = _particles[last];
                _particles.RemoveAt(last);
            }
        }
    }

    internal void RenderOffline(DrawingContext dc, double w, double h)
    {
        dc.DrawRectangle(BgBrush, null, new Rect(0, 0, w, h));

        if (_playbackNotes.Count > 0)
        {
            double keyboardTop = Math.Max(0, h - WhiteKeyHeight);
            foreach (var pn in _playbackNotes)
            {
                if (pn.NoteNumber < _minMidiNote || pn.NoteNumber > _maxMidiNote) continue;
                double bottomY = keyboardTop - (pn.StartTimeMs - _playbackTimeMs) * PlaybackPixelsPerMs;
                double topY = keyboardTop - (pn.EndTimeMs - _playbackTimeMs) * PlaybackPixelsPerMs;
                if (bottomY < -20 || topY > keyboardTop + 20) continue;

                double clampedBottom = Math.Min(bottomY, keyboardTop);
                double noteH = Math.Max(4.0, (clampedBottom - topY) - 3.0);
                if (topY >= clampedBottom) continue;

                double x = GetNoteXPosition(pn.NoteNumber, w);
                double nw = GetNoteWidth(pn.NoteNumber, w);
                var rect = new Rect(x + NoteHorizontalInset, topY, Math.Max(2.0, nw - NoteHorizontalInset * 2.0), noteH);
                var temp = new NoteBlock(pn.NoteNumber, pn.Velocity, VisualStyle, SolidColor, _hue, keyboardTop, this, w);
                dc.DrawRoundedRectangle(GetBlockBrush(temp), NoteBorderPen, rect, 3.5, 3.5);
            }
        }

        foreach (var p in _particles)
        {
            DrawParticle(dc, p);
        }

        if (ShowKeys)
        {
            DrawPiano(dc, w, h);
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        double elapsedMs = Math.Clamp((now - _lastFrame).TotalMilliseconds, 4.0, 50.0);
        double dt = elapsedMs * 0.06; // 60fps normalized
        _lastFrame = now;

        if (VisualStyle is VisualStyle.Rgb or VisualStyle.RgbParticles or VisualStyle.Neon)
        {
            _hue = (_hue + RgbSpeed * dt) % 360.0;
        }

        if (IsPlayingBack)
        {
            _playbackTimeMs += elapsedMs;
            double keyboardTop = Math.Max(0, ActualHeight - WhiteKeyHeight);
            double w = ActualWidth;

            foreach (var pn in _playbackNotes)
            {
                if (pn.NoteNumber < _minMidiNote || pn.NoteNumber > _maxMidiNote) continue;

                if (!pn.AudioTriggered && _playbackTimeMs >= pn.StartTimeMs)
                {
                    pn.AudioTriggered = true;
                    SoundEngine?.NoteOn(pn.NoteNumber, pn.Velocity);

                    if (!pn.SpawnedHitParticles)
                    {
                        pn.SpawnedHitParticles = true;
                        var tempBlock = new NoteBlock(pn.NoteNumber, pn.Velocity, VisualStyle, SolidColor, _hue, keyboardTop, this);
                        SpawnInitialParticles(tempBlock);
                    }
                }
                else if (pn.AudioTriggered && !pn.AudioStopped && _playbackTimeMs >= pn.EndTimeMs)
                {
                    pn.AudioStopped = true;
                    SoundEngine?.NoteOff(pn.NoteNumber);
                }
            }
        }

        double width = ActualWidth;
        for (int i = _activeNotes.Count - 1; i >= 0; i--)
        {
            var block = _activeNotes[i];
            block.Update(dt, width, this);

            if (block.Held)
            {
                SpawnContinuousParticles(block, dt);
            }

            if (block.Y + block.Height < -20 || block.Age > 300)
            {
                _activeNotes.RemoveAt(i);
            }
        }

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Update(dt, _rng);
            if (p.Life <= 0)
            {
                // Swap-remove for O(1) removal
                int last = _particles.Count - 1;
                _particles[i] = _particles[last];
                _particles.RemoveAt(last);
            }
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.DrawRectangle(IsTransparent ? Brushes.Transparent : BgBrush, null, new Rect(0, 0, w, h));

        if (_playbackNotes.Count > 0)
        {
            double keyboardTop = Math.Max(0, h - WhiteKeyHeight);
            foreach (var pn in _playbackNotes)
            {
                if (pn.NoteNumber < _minMidiNote || pn.NoteNumber > _maxMidiNote) continue;
                double bottomY = keyboardTop - (pn.StartTimeMs - _playbackTimeMs) * PlaybackPixelsPerMs;
                double topY = keyboardTop - (pn.EndTimeMs - _playbackTimeMs) * PlaybackPixelsPerMs;
                if (bottomY < -20 || topY > keyboardTop + 20) continue;

                double clampedBottom = Math.Min(bottomY, keyboardTop);
                double noteH = Math.Max(4.0, (clampedBottom - topY) - 3.0);
                if (topY >= clampedBottom) continue;

                double x = GetNoteXPosition(pn.NoteNumber, w);
                double nw = GetNoteWidth(pn.NoteNumber, w);
                var rect = new Rect(x + NoteHorizontalInset, topY, Math.Max(2.0, nw - NoteHorizontalInset * 2.0), noteH);
                var temp = new NoteBlock(pn.NoteNumber, pn.Velocity, VisualStyle, SolidColor, _hue, keyboardTop, this);
                dc.DrawRoundedRectangle(GetBlockBrush(temp), NoteBorderPen, rect, 3.5, 3.5);
            }
        }

        foreach (var block in _activeNotes)
        {
            DrawNoteBlock(dc, block);
        }

        foreach (var p in _particles)
        {
            DrawParticle(dc, p);
        }

        if (ShowKeys)
        {
            DrawPiano(dc, w, h);
        }
    }

    private void DrawNoteBlock(DrawingContext dc, NoteBlock block)
    {
        double drawX = block.X + NoteHorizontalInset;
        double drawW = Math.Max(2.0, block.Width - NoteHorizontalInset * 2.0);
        var rect = new Rect(drawX, block.Y, drawW, block.Height);

        Brush fill = GetBlockBrush(block);
        dc.DrawRoundedRectangle(fill, NoteBorderPen, rect, 3.5, 3.5);

        // Subtle bright inner core for Lightning and Neon styles
        if (block.Style is VisualStyle.Lightning or VisualStyle.Neon && drawW > 6 && block.Height > 8)
        {
            double coreW = Math.Max(1.5, drawW * 0.28);
            var coreRect = new Rect(drawX + (drawW - coreW) * 0.5, block.Y + 2, coreW, Math.Max(2, block.Height - 4));
            dc.DrawRoundedRectangle(WhiteCoreBrush, null, coreRect, 1.5, 1.5);
        }
    }

    private Brush GetBlockBrush(NoteBlock block)
    {
        switch (block.Style)
        {
            case VisualStyle.Rainbow:
            {
                double h = (block.Note - _minMidiNote) * 4.2;
                return GetCachedBrush(HslToColor(h, 0.85, 0.52), 255);
            }
            case VisualStyle.Solid:
            case VisualStyle.SolidParticles:
            {
                Color top = Lighten(SolidColor, 0.22);
                Color bot = Darken(SolidColor, 0.25);
                return new LinearGradientBrush(top, bot, 90);
            }
            case VisualStyle.Rgb:
            case VisualStyle.RgbParticles:
            {
                Color c1 = HslToColor(_hue, 0.95, 0.55);
                Color c2 = HslToColor(_hue + 40, 0.95, 0.45);
                return new LinearGradientBrush(c1, c2, 90);
            }
            case VisualStyle.Fire:
            {
                double flicker = _rng.NextDouble() * 16.0;
                var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                grad.GradientStops.Add(new GradientStop(HslToColor(8 + flicker, 1.0, 0.42), 0.0));
                grad.GradientStops.Add(new GradientStop(HslToColor(28 + flicker, 1.0, 0.52), 0.55));
                grad.GradientStops.Add(new GradientStop(HslToColor(52 + flicker, 1.0, 0.72), 1.0));
                return grad;
            }
            case VisualStyle.Lightning:
            {
                return new LinearGradientBrush(
                    Color.FromRgb(0x00, 0xB8, 0xFF),
                    Color.FromRgb(0x80, 0xF5, 0xFF),
                    90);
            }
            case VisualStyle.Neon:
            {
                Color c1 = HslToColor((block.Note - _minMidiNote) * 5 + _hue * 0.4, 1.0, 0.58);
                Color c2 = HslToColor((block.Note - _minMidiNote) * 5 + _hue * 0.4 + 60, 1.0, 0.48);
                return new LinearGradientBrush(c1, c2, 90);
            }
            case VisualStyle.Ice:
            {
                return new LinearGradientBrush(
                    Color.FromRgb(0xD8, 0xF6, 0xFF),
                    Color.FromRgb(0x28, 0x9E, 0xE6),
                    90);
            }
            case VisualStyle.Galaxy:
            {
                var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x2E, 0x16, 0x6B), 0.0));
                grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x7A, 0x28, 0xCB), 0.5));
                grad.GradientStops.Add(new GradientStop(Color.FromRgb(0xE0, 0x4F, 0xB8), 1.0));
                return grad;
            }
            case VisualStyle.Velocity:
            {
                double t = Math.Clamp(block.Velocity / 127.0, 0.0, 1.0);
                // Cool cyan/blue (soft) -> emerald -> gold -> hot crimson (hard)
                double hue = (1.0 - t) * 200.0;
                return GetCachedBrush(HslToColor(hue, 0.92, 0.52), 255);
            }
            default:
                return GetCachedBrush(Colors.White, 255);
        }
    }

    private void SpawnInitialParticles(NoteBlock block)
    {
        int count = block.Style switch
        {
            VisualStyle.SolidParticles or VisualStyle.RgbParticles => 14,
            VisualStyle.Fire or VisualStyle.Lightning or VisualStyle.Neon => 10,
            VisualStyle.Ice or VisualStyle.Galaxy => 10,
            VisualStyle.Velocity when block.Velocity >= 85 => 12,
            _ => 0
        };
        if (count == 0) return;

        double cx = block.X + block.Width * 0.5;
        double cy = block.Y;

        for (int i = 0; i < count; i++)
        {
            if (_particles.Count >= MaxParticles) break;

            var (color, kind) = GetParticleAppearance(block);
            double angle = -Math.PI * _rng.NextDouble(); // upward fan
            double speed = 1.2 + _rng.NextDouble() * 3.2;

            _particles.Add(new Particle
            {
                X = cx + (_rng.NextDouble() - 0.5) * block.Width * 0.7,
                Y = cy,
                Vx = Math.Cos(angle) * speed,
                Vy = Math.Sin(angle) * speed - 0.6,
                Size = 2.0 + _rng.NextDouble() * 3.2,
                Life = 1.0,
                Decay = 0.02 + _rng.NextDouble() * 0.02,
                Color = color,
                Kind = kind
            });
        }
    }

    private void SpawnContinuousParticles(NoteBlock block, double dt)
    {
        if (_particles.Count >= MaxParticles) return;

        bool shouldSpawn = block.Style is VisualStyle.Fire or VisualStyle.Lightning or VisualStyle.Ice or VisualStyle.Galaxy or VisualStyle.Neon
            || (block.Style is VisualStyle.SolidParticles or VisualStyle.RgbParticles && _rng.NextDouble() < 0.45 * dt);

        if (!shouldSpawn) return;

        int spawnCount = block.Style is VisualStyle.Fire or VisualStyle.Lightning ? 2 : 1;
        double cx = block.X + block.Width * 0.5;
        double cy = block.Y;

        for (int i = 0; i < spawnCount; i++)
        {
            if (_particles.Count >= MaxParticles) break;
            var (color, kind) = GetParticleAppearance(block);

            _particles.Add(new Particle
            {
                X = cx + (_rng.NextDouble() - 0.5) * block.Width * 0.8,
                Y = cy + (_rng.NextDouble() - 0.5) * 4,
                Vx = (_rng.NextDouble() - 0.5) * 1.8,
                Vy = kind == ParticleKind.Ice ? -0.4 - _rng.NextDouble() * 1.2 : -1.2 - _rng.NextDouble() * 2.4,
                Size = 1.8 + _rng.NextDouble() * 2.8,
                Life = 1.0,
                Decay = 0.022 + _rng.NextDouble() * 0.018,
                Color = color,
                Kind = kind
            });
        }
    }

    private (Color color, ParticleKind kind) GetParticleAppearance(NoteBlock block) => block.Style switch
    {
        VisualStyle.SolidParticles => (_rng.NextDouble() < 0.3 ? Colors.White : Lighten(SolidColor, 0.25), ParticleKind.Spark),
        VisualStyle.RgbParticles => (HslToColor(_hue + _rng.NextDouble() * 45, 1.0, 0.6), ParticleKind.Spark),
        VisualStyle.Fire => (HslToColor(_rng.NextDouble() * 42, 1.0, 0.55 + _rng.NextDouble() * 0.2), ParticleKind.Ember),
        VisualStyle.Lightning => (_rng.NextDouble() < 0.35 ? Colors.White : Color.FromRgb(0x38, 0xEE, 0xFF), ParticleKind.Lightning),
        VisualStyle.Neon => (HslToColor((block.Note - _minMidiNote) * 5 + _hue * 0.4, 1.0, 0.65), ParticleKind.Spark),
        VisualStyle.Ice => (_rng.NextDouble() < 0.4 ? Colors.White : Color.FromRgb(0x7A, 0xE6, 0xFF), ParticleKind.Ice),
        VisualStyle.Galaxy => (_rng.NextDouble() < 0.45 ? Colors.White : Color.FromRgb(0xD5, 0x7A, 0xFF), ParticleKind.Star),
        VisualStyle.Velocity => (HslToColor((1.0 - Math.Clamp(block.Velocity / 127.0, 0, 1)) * 200.0, 0.95, 0.6), ParticleKind.Spark),
        _ => (Colors.White, ParticleKind.Spark)
    };

    private void DrawParticle(DrawingContext dc, Particle p)
    {
        byte alpha = (byte)Math.Clamp(p.Life * 255, 0, 255);
        if (alpha < 8) return;

        switch (p.Kind)
        {
            case ParticleKind.Lightning:
            {
                var pen = GetCachedPen(p.Color, alpha, 1.5);
                double midX = p.X + (_rng.NextDouble() - 0.5) * 10;
                double midY = p.Y - 6;
                double endX = midX + (_rng.NextDouble() - 0.5) * 12;
                double endY = midY - 7;
                dc.DrawLine(pen, new Point(p.X, p.Y), new Point(midX, midY));
                dc.DrawLine(pen, new Point(midX, midY), new Point(endX, endY));
                break;
            }
            case ParticleKind.Star:
            case ParticleKind.Ice:
            {
                var pen = GetCachedPen(p.Color, alpha, 1.2);
                double r = p.Size * 1.3;
                dc.DrawLine(pen, new Point(p.X - r, p.Y), new Point(p.X + r, p.Y));
                dc.DrawLine(pen, new Point(p.X, p.Y - r), new Point(p.X, p.Y + r));
                if (p.Kind == ParticleKind.Ice)
                {
                    double d = r * 0.65;
                    dc.DrawLine(pen, new Point(p.X - d, p.Y - d), new Point(p.X + d, p.Y + d));
                    dc.DrawLine(pen, new Point(p.X - d, p.Y + d), new Point(p.X + d, p.Y - d));
                }
                break;
            }
            case ParticleKind.Ember:
            {
                var halo = GetCachedBrush(p.Color, (byte)(alpha / 3));
                var core = GetCachedBrush(p.Color, alpha);
                dc.DrawEllipse(halo, null, new Point(p.X, p.Y), p.Size * 1.8, p.Size * 1.8);
                dc.DrawEllipse(core, null, new Point(p.X, p.Y), p.Size * 0.85, p.Size * 0.85);
                break;
            }
            default:
            {
                var halo = GetCachedBrush(p.Color, (byte)(alpha / 4));
                var core = GetCachedBrush(p.Color, alpha);
                dc.DrawEllipse(halo, null, new Point(p.X, p.Y), p.Size * 1.6, p.Size * 1.6);
                dc.DrawEllipse(core, null, new Point(p.X, p.Y), p.Size * 0.8, p.Size * 0.8);
                break;
            }
        }
    }

    private SolidColorBrush GetCachedBrush(Color color, byte alpha)
    {
        int bucket = alpha >> 4; // 16 buckets for cache efficiency
        uint rgb = (uint)((color.R << 16) | (color.G << 8) | color.B);
        var key = (rgb, bucket);

        if (!_brushCache.TryGetValue(key, out var brush))
        {
            if (_brushCache.Count > 512) _brushCache.Clear();
            byte quantizedAlpha = (byte)Math.Min(255, bucket * 17);
            brush = CreateFrozenBrush(Color.FromArgb(quantizedAlpha, color.R, color.G, color.B));
            _brushCache[key] = brush;
        }
        return brush;
    }

    private Pen GetCachedPen(Color color, byte alpha, double thickness)
    {
        int bucket = alpha >> 4;
        uint rgb = (uint)((color.R << 16) | (color.G << 8) | color.B);
        var key = (rgb, bucket);

        if (!_penCache.TryGetValue(key, out var pen))
        {
            if (_penCache.Count > 256) _penCache.Clear();
            var brush = GetCachedBrush(color, alpha);
            pen = new Pen(brush, thickness);
            pen.Freeze();
            _penCache[key] = pen;
        }
        return pen;
    }

    private void DrawPiano(DrawingContext dc, double width, double height)
    {
        double whiteW = GetWhiteKeyWidth(width);
        double blackW = GetBlackKeyWidth(width);
        double whiteX = GetKeyboardOffset(width);
        double blackH = WhiteKeyHeight * 0.64;
        double top = height - WhiteKeyHeight;

        for (int note = _minMidiNote; note <= _maxMidiNote; note++)
        {
            if (IsBlackKey(note)) continue;

            Brush fill = IsNoteHeld(note) ? WhiteKeyHeldBrush : WhiteKeyBrush;
            if (KeyStyle == KeyStyle.Original)
            {
                dc.DrawRectangle(fill, KeyBorderPen, new Rect(whiteX, top, whiteW, WhiteKeyHeight));
            }
            else
            {
                dc.DrawRectangle(fill, KeyBorderPen, new Rect(whiteX, top, whiteW, WhiteKeyHeight));
                dc.DrawRectangle(fill, null, new Rect(whiteX + blackW / 2.0, top, whiteW - blackW, blackH));
            }

            whiteX += whiteW;
        }

        for (int note = _minMidiNote; note <= _maxMidiNote; note++)
        {
            if (!IsBlackKey(note)) continue;

            double x = GetNoteXPosition(note, width);
            dc.DrawRoundedRectangle(
                IsNoteHeld(note) ? BlackKeyHeldBrush : BlackKeyBrush,
                null,
                new Rect(x, top, blackW, blackH),
                1.5, 1.5);
        }
    }

    private bool IsNoteHeld(int note)
    {
        foreach (var b in _activeNotes)
        {
            if (b.Note == note && b.Held) return true;
        }
        if (IsPlayingBack)
        {
            foreach (var pn in _playbackNotes)
            {
                if (pn.NoteNumber == note && pn.StartTimeMs <= _playbackTimeMs && pn.EndTimeMs > _playbackTimeMs)
                    return true;
            }
        }
        return false;
    }

    internal double GetWhiteKeyWidth(double canvasWidth)
    {
        double baseW = canvasWidth / _whiteKeyCount;
        return KeyStyle == KeyStyle.ThinTapered ? baseW * 0.95 : baseW;
    }

    internal double GetBlackKeyWidth(double canvasWidth) => GetWhiteKeyWidth(canvasWidth) * 0.6;

    internal double GetKeyboardOffset(double canvasWidth)
    {
        if (KeyStyle == KeyStyle.ThinTapered)
            return (canvasWidth - GetWhiteKeyWidth(canvasWidth) * _whiteKeyCount) / 2.0;
        return 0;
    }

    internal static bool IsBlackKey(int midiNote) => (midiNote % 12) is 1 or 3 or 6 or 8 or 10;

    internal double GetNoteXPosition(int midiNote, double canvasWidth)
    {
        int whiteIndex = 0;
        for (int i = _minMidiNote; i < midiNote; i++)
        {
            if (!IsBlackKey(i)) whiteIndex++;
        }

        if (IsBlackKey(midiNote))
        {
            int prevWhite = midiNote - 1;
            while (IsBlackKey(prevWhite)) prevWhite--;
            double whitePos = GetNoteXPosition(prevWhite, canvasWidth);
            return whitePos + GetWhiteKeyWidth(canvasWidth) - GetBlackKeyWidth(canvasWidth) / 2.0;
        }

        return GetKeyboardOffset(canvasWidth) + whiteIndex * GetWhiteKeyWidth(canvasWidth);
    }

    internal double GetNoteWidth(int midiNote, double canvasWidth) =>
        IsBlackKey(midiNote) ? GetBlackKeyWidth(canvasWidth) : GetWhiteKeyWidth(canvasWidth);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pos = e.GetPosition(this);
        if (e.ClickCount == 2 && (!ShowKeys || pos.Y < ActualHeight - WhiteKeyHeight))
        {
            DoubleClickRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (ShowKeys && pos.Y >= ActualHeight - WhiteKeyHeight)
        {
            int? note = HitTestPianoKey(pos);
            if (note.HasValue)
            {
                CaptureMouse();
                NoteOn(note.Value, 100);
                _mouseHeldNotes[0] = _activeNotes[^1];
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_mouseHeldNotes.TryGetValue(0, out var block))
        {
            NoteOff(block.Note);
            _mouseHeldNotes.Remove(0);
        }
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private int? HitTestPianoKey(Point pos)
    {
        double w = ActualWidth;
        double blackH = WhiteKeyHeight * 0.64;
        double top = ActualHeight - WhiteKeyHeight;

        if (pos.Y <= top + blackH)
        {
            double blackW = GetBlackKeyWidth(w);
            for (int note = _minMidiNote; note <= _maxMidiNote; note++)
            {
                if (!IsBlackKey(note)) continue;
                double x = GetNoteXPosition(note, w);
                if (pos.X >= x && pos.X <= x + blackW) return note;
            }
        }

        double whiteW = GetWhiteKeyWidth(w);
        double whiteX = GetKeyboardOffset(w);
        for (int note = _minMidiNote; note <= _maxMidiNote; note++)
        {
            if (IsBlackKey(note)) continue;
            if (pos.X >= whiteX && pos.X <= whiteX + whiteW) return note;
            whiteX += whiteW;
        }

        return null;
    }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush CreateFrozenGradient(Color top, Color bottom)
    {
        var g = new LinearGradientBrush(top, bottom, 90);
        g.Freeze();
        return g;
    }

    private static Pen CreateFrozenPen(Color c, double thickness)
    {
        var p = new Pen(CreateFrozenBrush(c), thickness);
        p.Freeze();
        return p;
    }

    private static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)Math.Clamp(c.R + (255 - c.R) * amount, 0, 255),
        (byte)Math.Clamp(c.G + (255 - c.G) * amount, 0, 255),
        (byte)Math.Clamp(c.B + (255 - c.B) * amount, 0, 255));

    private static Color Darken(Color c, double amount) => Color.FromRgb(
        (byte)Math.Clamp(c.R * (1 - amount), 0, 255),
        (byte)Math.Clamp(c.G * (1 - amount), 0, 255),
        (byte)Math.Clamp(c.B * (1 - amount), 0, 255));

    internal static Color HslToColor(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = l - c / 2.0;

        double r1, g1, b1;
        if (h < 60) { r1 = c; g1 = x; b1 = 0; }
        else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
        else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
        else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
        else { r1 = c; g1 = 0; b1 = x; }

        return Color.FromRgb(
            (byte)Math.Clamp((r1 + m) * 255, 0, 255),
            (byte)Math.Clamp((g1 + m) * 255, 0, 255),
            (byte)Math.Clamp((b1 + m) * 255, 0, 255));
    }

    private enum ParticleKind
    {
        Spark,
        Ember,
        Lightning,
        Star,
        Ice
    }

    private sealed class Particle
    {
        public double X;
        public double Y;
        public double Vx;
        public double Vy;
        public double Size;
        public double Life;
        public double Decay;
        public Color Color;
        public ParticleKind Kind;

        public void Update(double dt, Random rng)
        {
            X += Vx * dt;
            Y += Vy * dt;

            if (Kind == ParticleKind.Ember)
            {
                Vx += (rng.NextDouble() - 0.5) * 0.25 * dt;
                Vy -= 0.04 * dt; // buoyancy
            }
            else if (Kind == ParticleKind.Spark)
            {
                Vx *= Math.Pow(0.95, dt);
                Vy += 0.04 * dt; // subtle gravity
            }

            Size *= Math.Pow(0.975, dt);
            Life -= Decay * dt;
        }
    }

    private sealed class NoteBlock
    {
        public int Note { get; }
        public int Velocity { get; }
        public VisualStyle Style { get; }
        public double X { get; private set; }
        public double Y { get; set; }
        public double Width { get; private set; }
        public double Height { get; private set; }
        public bool Held { get; set; } = true;
        public double Age { get; private set; }

        public NoteBlock(int note, int velocity, VisualStyle style, Color solidColor, double hue, double keyboardTop, VisualizerControl owner, double? overrideWidth = null)
        {
            Note = note;
            Velocity = velocity;
            Style = style;
            double w = overrideWidth ?? owner.ActualWidth;
            X = owner.GetNoteXPosition(note, w);
            Width = owner.GetNoteWidth(note, w);
            Height = 4;
            Y = keyboardTop - Height;
        }

        public void Update(double dt, double canvasWidth, VisualizerControl owner)
        {
            X = owner.GetNoteXPosition(Note, canvasWidth);
            Width = owner.GetNoteWidth(Note, canvasWidth);

            double delta = NoteScrollSpeed * dt;
            if (Held)
            {
                Height += delta;
                Y -= delta;
            }
            else
            {
                Y -= delta;
                Age += dt;
            }
        }
    }
}
