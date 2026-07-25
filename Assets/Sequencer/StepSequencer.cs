using System.Collections.Generic;
using Unity.Mathematics;

namespace SapTest {

// A 16 step grid sequencer spanning two octaves.
//
// Timing is driven entirely by the audio clock: every step is scheduled at an
// absolute DSP sample position, computed by looking ahead of the current audio
// position. Nothing here depends on the frame rate, so a dropped frame delays
// when notes are handed over but never when they actually sound.

public sealed class StepSequencer
{
    // Grid dimensions

    public const int StepCount = 16;
    public const int RowCount = 25;    // Two octaves, inclusive of the top note
    public const int BaseNoteNumber = 48; // MIDI note number of row 0 (C3)

    // Cell states. Accented cells get a higher priority so that voice stealing
    // can be exercised from the UI.

    public enum Cell : byte { Off = 0, On = 1, Accent = 2 }

    // Public state

    public float Bpm { get; set; } = 120.0f;
    public bool IsPlaying => _playing;

    // Step currently being heard, or -1 when stopped. This lags the scheduling
    // position by the lookahead, so the highlight matches what is audible.
    public int PlayingStep { get; private set; } = -1;

    // Grid access

    public Cell GetCell(int step, int row) => _cells[step * RowCount + row];

    public void SetCell(int step, int row, Cell value)
      => _cells[step * RowCount + row] = value;

    public void Clear()
    {
        System.Array.Clear(_cells, 0, _cells.Length);
        PlayingStep = -1;
    }

    // Frequency of a grid row in Hz (equal temperament, A4 = 440Hz).
    public static float RowFrequency(int row)
      => 440.0f * math.pow(2.0f, (BaseNoteNumber + row - 69) / 12.0f);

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
            var startSample = (long)_nextStepSample;

            for (var row = 0; row < RowCount; row++)
            {
                var cell = GetCell(_nextStep, row);
                if (cell == Cell.Off) continue;

                var note = template;
                note.startSample = startSample;
                note.frequency = RowFrequency(row);
                if (cell == Cell.Accent) note.priority = template.priority + 1;
                output.Add(note);
            }

            _scheduled.Enqueue((startSample, _nextStep));

            // Read the tempo fresh on every step, so a BPM change takes effect
            // from the next step onwards without disturbing what is already
            // scheduled. Accumulating in double keeps the grid drift-free.
            _nextStepSample += StepIntervalSamples(sampleRate);
            _nextStep = (_nextStep + 1) % StepCount;
        }
    }

    // Number of samples per step. The grid is in sixteenth notes.
    double StepIntervalSamples(int sampleRate)
      => 60.0 / math.max(Bpm, 1.0f) / 4.0 * sampleRate;

    // Private members

    readonly Cell[] _cells = new Cell[StepCount * RowCount];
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
