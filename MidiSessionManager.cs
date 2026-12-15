using System.Diagnostics;
using NAudio.Midi;

namespace MidiVisualizer;

public sealed class PlaybackNote
{
    public int NoteNumber { get; init; }
    public int Velocity { get; init; }
    public double StartTimeMs { get; init; }
    public double EndTimeMs { get; init; }
    public bool AudioTriggered { get; set; }
    public bool AudioStopped { get; set; }
    public bool SpawnedHitParticles { get; set; }
}

public sealed class MidiSessionManager
{
    private readonly Stopwatch _recordWatch = new();
    private readonly List<MidiEvent> _recordedEvents = new();
    private const int TicksPerQuarterNote = 480;
    private const int MicrosecondsPerQuarterNote = 500000; // 120 BPM

    public bool IsRecording { get; private set; }

    public void StartRecording()
    {
        _recordedEvents.Clear();
        _recordWatch.Restart();
        IsRecording = true;
    }

    public void RecordRawMessage(int rawMessage)
    {
        if (!IsRecording) return;

        long ticks = (long)(_recordWatch.Elapsed.TotalMilliseconds * (TicksPerQuarterNote / 500.0));
        var midiEvent = MidiEvent.FromRawMessage(rawMessage);
        midiEvent.AbsoluteTime = ticks;
        _recordedEvents.Add(midiEvent);
    }

    public void StopAndSaveRecording(string filePath)
    {
        IsRecording = false;
        _recordWatch.Stop();

        var collection = new MidiEventCollection(1, TicksPerQuarterNote);
        collection.AddEvent(new TempoEvent(MicrosecondsPerQuarterNote, 0), 0);

        foreach (var ev in _recordedEvents)
        {
            collection.AddEvent(ev, 0);
        }

        long endTick = _recordedEvents.Count > 0 ? _recordedEvents[^1].AbsoluteTime + 120 : 120;
        collection.AddEvent(new MetaEvent(MetaEventType.EndTrack, 0, endTick), 0);

        collection.PrepareForExport();
        MidiFile.Export(filePath, collection);
    }

    public void CancelRecording()
    {
        IsRecording = false;
        _recordWatch.Stop();
        _recordedEvents.Clear();
    }

    public static List<PlaybackNote> LoadMidiFile(string filePath)
    {
        var midiFile = new MidiFile(filePath, strictChecking: false);
        var tempoMap = new List<(long Tick, int MicrosecondsPerQuarterNote)> { (0, 500000) };

        for (int track = 0; track < midiFile.Tracks; track++)
        {
            foreach (var ev in midiFile.Events[track])
            {
                if (ev is TempoEvent te)
                    tempoMap.Add((te.AbsoluteTime, te.MicrosecondsPerQuarterNote));
            }
        }
        tempoMap = tempoMap.OrderBy(t => t.Tick).ToList();

        double TicksToMs(long targetTick)
        {
            double ms = 0;
            long lastTick = 0;
            int currentTempo = 500000;

            foreach (var (tick, tempo) in tempoMap)
            {
                if (tick >= targetTick) break;
                ms += ((tick - lastTick) / (double)midiFile.DeltaTicksPerQuarterNote) * (currentTempo / 1000.0);
                lastTick = tick;
                currentTempo = tempo;
            }

            ms += ((targetTick - lastTick) / (double)midiFile.DeltaTicksPerQuarterNote) * (currentTempo / 1000.0);
            return ms;
        }

        var notes = new List<PlaybackNote>();
        for (int track = 0; track < midiFile.Tracks; track++)
        {
            foreach (var ev in midiFile.Events[track])
            {
                if (ev is NoteOnEvent noteOn && noteOn.Velocity > 0 && noteOn.OffEvent is not null)
                {
                    double startMs = TicksToMs(noteOn.AbsoluteTime);
                    double endMs = TicksToMs(noteOn.OffEvent.AbsoluteTime);
                    if (endMs <= startMs) endMs = startMs + 50;

                    notes.Add(new PlaybackNote
                    {
                        NoteNumber = noteOn.NoteNumber,
                        Velocity = noteOn.Velocity,
                        StartTimeMs = startMs,
                        EndTimeMs = endMs
                    });
                }
            }
        }

        return notes.OrderBy(n => n.StartTimeMs).ToList();
    }
}