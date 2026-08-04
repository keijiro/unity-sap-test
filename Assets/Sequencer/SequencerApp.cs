using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace SapTest {

// Ties the FM synth, the step sequencer and the UI together.
//
// This is also where the timbre lives. The synth deliberately has nowhere to
// keep it, so the patch is held here and stamped into every note event as it is
// scheduled.

[RequireComponent(typeof(PanelRenderer))]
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

    // Plays one step immediately, so that editing it gives audible feedback.
    public void PlayPreview(int step)
    {
        var entry = Sequencer.GetStep(step);

        var note = Patch;
        note.startSample = Synth.CurrentSample + LookaheadSamples;
        note.frequency = StepSequencer.NoteFrequency(entry.noteNumber);
        note.duration = entry.length * Sequencer.StepSeconds;
        Synth.Schedule(note);
    }

    // MonoBehaviour implementation

    // Built before OnEnable, because the UI reload callback can fire as soon as
    // the callback is registered and it reads both of these.
    void Awake()
    {
        Sequencer = new StepSequencer();
        Synth = new FmSynth(MaxVoices);

        // Pick up where the last session left off, and only fall back to a
        // starting pattern when there is nothing stored.
        if (!SequencerSettings.Load(this)) SeedPattern();
    }

    // PanelRenderer does not expose its root element as a property; it hands it
    // over through this callback, which also fires again on a live reload.
    void OnEnable()
      => GetComponent<PanelRenderer>().RegisterUIReloadCallback(OnUIReload);

    void OnDisable()
      => GetComponent<PanelRenderer>().UnregisterUIReloadCallback(OnUIReload);

    void OnUIReload(PanelRenderer renderer, VisualElement rootElement)
    {
        // Drop the previous tree, so a reload rebuilds rather than stacking a
        // second copy on top.
        _ui?.Root.RemoveFromHierarchy();
        _ui = new SequencerUI(rootElement, this);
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

        // The UI only exists once the reload callback has handed us a root.
        _ui?.Refresh();
    }

    void OnDestroy()
    {
        // Runs both when play mode ends and when a built player quits.
        if (Sequencer != null) SequencerSettings.Save(this);

        Synth?.Dispose();
    }

    // Private members

    SequencerUI _ui;
    readonly List<FmNote> _pending = new();

    long LookaheadSamples => (long)(Lookahead * Synth.SampleRate);

    // A short arpeggio, so there is something to hear without having to enter a
    // pattern first.
    void SeedPattern()
    {
        int[] notes = { 60, 67, 72, 76, 72, 67 }; // C4 up to E5 and back

        for (var i = 0; i < notes.Length; i++)
            Sequencer.SetStep(i * 2, new StepSequencer.Step
              { active = true, noteNumber = notes[i], length = 2.0f });
    }
}

} // namespace SapTest
