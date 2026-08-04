using System.Collections.Generic;
using Unity.Mathematics;

namespace SapTest {

// A 16 step monophonic sequencer.
//
// Each step carries one note: whether it sounds, its MIDI note number, and how
// long it lasts measured in steps. Nothing is entered as a chord, but a note
// longer than one step overlaps the ones after it, which is what puts any
// pressure on the synth's voice pool.
//
// Neither value is range limited. They are entered as numbers precisely so that
// values well outside anything musical can be thrown at the synth.
//
// Timing is driven entirely by the audio clock: every step is scheduled at an
// absolute DSP sample position, computed by looking ahead of the current audio
// position. Nothing here depends on the frame rate, so a dropped frame delays
// when notes are handed over but never when they actually sound.

public sealed class StepSequencer
{
    // Pattern dimensions

    public const int StepCount = 16;

    // One step of the pattern. Neither value is clamped to a musical range: the
    // point of entering them as numbers is to be able to try extremes.
    public struct Step
    {
        public bool active;
        public int noteNumber; // MIDI note number
        public float length;   // In steps, so it follows the tempo
    }

    // Public state

    public float Bpm { get; set; } = 120.0f;
    public bool IsPlaying => _playing;

    // Step currently being heard, or -1 when stopped. This lags the scheduling
    // position by the lookahead, so the highlight matches what is audible.
    public int PlayingStep { get; private set; } = -1;

    // Length of one step in seconds. Note lengths are expressed in steps, so
    // they follow the tempo.
    public float StepSeconds => 60.0f / math.max(Bpm, 1.0f) / 4.0f;

    public StepSequencer() => Clear();

    // Pattern access

    public Step GetStep(int index) => _steps[index];
    public void SetStep(int index, Step step) => _steps[index] = step;

    public void Clear()
    {
        for (var i = 0; i < StepCount; i++)
            _steps[i] = new Step
              { active = false, noteNumber = DefaultNoteNumber, length = 1.0f };

        PlayingStep = -1;
    }

    // Note number helpers

    // Frequency of a MIDI note number in Hz (equal temperament, A4 = 440Hz).
    public static float NoteFrequency(int noteNumber)
      => 440.0f * math.pow(2.0f, (noteNumber - 69) / 12.0f);

    static readonly string[] NoteNames =
      { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    // Written out for display next to the number. Handles note numbers outside
    // the MIDI range, which the field is free to produce.
    public static string NoteName(int noteNumber)
    {
        var octave = (int)math.floor(noteNumber / 12.0f) - 1;
        return NoteNames[noteNumber - (octave + 1) * 12] + octave;
    }

    // Transport

    // Begins playback. The first step is placed one lookahead ahead of the
    // current audio position so that it starts cleanly rather than part way
    // through.
    public void Play(long currentSample, long lookaheadSamples)
    {
        _playing = true;
        _nextStep = 0;
        _nextStepSample = currentSample + lookaheadSamples;
        _scheduled.Clear();
        PlayingStep = -1;
    }

    public void Stop()
    {
        _playing = false;
        _scheduled.Clear();
        PlayingStep = -1;
    }

    // Scheduling

    // Emits every note that starts within the lookahead window, filling in the
    // pitch and timing of the supplied template. The template carries the whole
    // FM patch, so the synth never has to remember a timbre.
    public void Schedule(long currentSample, long lookaheadSamples, int sampleRate,
                         in FmNote template, List<FmNote> output)
    {
        UpdatePlayingStep(currentSample);

        if (!_playing) return;

        var horizon = currentSample + lookaheadSamples;

        while (_nextStepSample < horizon)
        {
            // Read the tempo fresh on every step, so a BPM change takes effect
            // from the next step onwards without disturbing what is already
            // scheduled.
            var interval = 60.0 / math.max(Bpm, 1.0f) / 4.0 * sampleRate;
            var step = _steps[_nextStep];

            if (step.active)
            {
                var note = template;
                note.startSample = (long)_nextStepSample;
                note.frequency = NoteFrequency(step.noteNumber);
                note.duration = step.length * StepSeconds;
                output.Add(note);
            }

            _scheduled.Enqueue(((long)_nextStepSample, _nextStep));

            // Accumulating in double keeps the grid drift-free.
            _nextStepSample += interval;
            _nextStep = (_nextStep + 1) % StepCount;
        }
    }

    // Private members

    const int DefaultNoteNumber = 60; // C4

    readonly Step[] _steps = new Step[StepCount];
    readonly Queue<(long sample, int step)> _scheduled = new();

    bool _playing;
    int _nextStep;
    double _nextStepSample;

    // Advances the highlight as the audio position passes the steps that were
    // scheduled earlier.
    void UpdatePlayingStep(long currentSample)
    {
        while (_scheduled.Count > 0 && _scheduled.Peek().sample <= currentSample)
            PlayingStep = _scheduled.Dequeue().step;
    }
}

} // namespace SapTest
