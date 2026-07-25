using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace SapTest {

// Ties the FM synth, the step sequencer and the UI together.
//
// This is also where the timbre lives. The synth deliberately has nowhere to
// keep it, so the patch is held here and stamped into every note event as it is
// scheduled.

[RequireComponent(typeof(UIDocument))]
public sealed class SequencerApp : MonoBehaviour
{
    [field:SerializeField, Range(1, 32)]
    public int MaxVoices { get; set; } = 8;

    // How far ahead of the audio clock notes are handed to the synth. It only
    // has to cover the gap between two control updates, so a frame hitch cannot
    // make a note late; the note itself still lands on its exact sample.
    [field:SerializeField, Range(0.02f, 0.5f)]
    public float Lookahead { get; set; } = 0.1f;

    // The patch stamped into every scheduled note. A field rather than a
    // property so the UI can nudge individual parameters.
    public FmNote Patch = FmNote.Default;

    public StepSequencer Sequencer { get; private set; }
    public FmSynth Synth { get; private set; }
    public FmSynthStatus Status { get; private set; }

    // Transport

    public void TogglePlay()
    {
        if (Sequencer.IsPlaying)
            Sequencer.Stop();
        else
            Sequencer.Play(Synth.CurrentSample, LookaheadSamples);
    }

    // Plays a single note immediately, so that editing the grid gives audible
    // feedback.
    public void PlayPreview(int row, bool accent)
    {
        var note = Patch;
        note.startSample = Synth.CurrentSample + LookaheadSamples;
        note.frequency = StepSequencer.RowFrequency(row);
        if (accent) note.priority = Patch.priority + 1;
        Synth.Schedule(note);
    }

    // MonoBehaviour implementation

    void Start()
    {
        Sequencer = new StepSequencer();
        Synth = new FmSynth(MaxVoices);

        SeedPattern();

        _ui = new SequencerUI(GetComponent<UIDocument>().rootVisualElement, this);
    }

    void Update()
    {
        // Hand over every note that falls inside the lookahead window. Timing
        // comes from the audio clock, so this does not have to be called at any
        // particular rate.
        _pending.Clear();
        Sequencer.Schedule(Synth.CurrentSample, LookaheadSamples,
                           Synth.SampleRate, Patch, _pending);

        foreach (var note in _pending) Synth.Schedule(note);

        Status = Synth.GetStatus();
        _ui.Refresh();
    }

    void OnDestroy() => Synth?.Dispose();

    // Private members

    SequencerUI _ui;
    readonly List<FmNote> _pending = new();

    long LookaheadSamples => (long)(Lookahead * Synth.SampleRate);

    // A short arpeggio, so there is something to hear without having to draw a
    // pattern first.
    void SeedPattern()
    {
        int[] rows = { 0, 7, 12, 16, 12, 7 };
        for (var step = 0; step < rows.Length; step++)
            Sequencer.SetCell(step * 2, rows[step], StepSequencer.Cell.On);
    }
}

} // namespace SapTest
