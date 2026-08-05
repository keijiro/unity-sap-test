using UnityEngine;

namespace SapTest {

// The editable state of the test sequencer, round-tripped through PlayerPrefs so
// a play mode session starts where the last one left off.
//
// Deliberately its own type rather than a serialized FmNote: only the values the
// UI actually edits belong here. A note's pitch, start position, length and
// priority are filled in per event, so persisting them would mean nothing.
//
// It all goes into a single key as JSON. One key per value would be a lot of
// string constants to keep in step with the patch, and this way adding a
// parameter is one field.

[System.Serializable]
sealed class SequencerSettings
{
    const string Key = "SapTest.SequencerSettings";

    // Serialized state

    public float bpm;

    public float modulatorRatio;
    public float modulationIndex;
    public float feedback;
    public float modulatorDecay;
    public float carrierAttack;
    public float carrierRelease;
    public float level;
    public float pitchSweep;
    public float pitchDecay;

    public Step[] steps;

    [System.Serializable]
    public struct Step
    {
        public bool active;
        public int noteNumber;
        public float length;
    }

    // Starts out holding the same values a fresh session would, so anything the
    // stored JSON does not mention keeps a sensible default rather than a zero.
    public SequencerSettings()
    {
        var patch = FmNote.Default;

        bpm = 120.0f;
        modulatorRatio = patch.modulatorRatio;
        modulationIndex = patch.modulationIndex;
        feedback = patch.feedback;
        modulatorDecay = patch.modulatorDecay;
        carrierAttack = patch.carrierAttack;
        carrierRelease = patch.carrierRelease;
        level = patch.level;
        pitchSweep = patch.pitchSweep;
        pitchDecay = patch.pitchDecay;
    }

    // Persistence

    public static void Save(SequencerApp app)
    {
        var settings = new SequencerSettings();
        settings.CaptureFrom(app);

        PlayerPrefs.SetString(Key, JsonUtility.ToJson(settings));

        // Leaving play mode is not an application quit, so nothing else is going
        // to flush this for us.
        PlayerPrefs.Save();
    }

    // Returns false when nothing has been stored yet, which is the caller's cue
    // to seed a starting pattern instead.
    public static bool Load(SequencerApp app)
    {
        var json = PlayerPrefs.GetString(Key, null);
        if (string.IsNullOrEmpty(json)) return false;

        // Overwrite rather than deserialize into a new object, so a field added
        // after something was saved keeps its default.
        var settings = new SequencerSettings();
        JsonUtility.FromJsonOverwrite(json, settings);
        settings.ApplyTo(app);

        return true;
    }

    public static void Clear() => PlayerPrefs.DeleteKey(Key);

    // Conversion

    void CaptureFrom(SequencerApp app)
    {
        bpm = app.Sequencer.Bpm;

        modulatorRatio = app.Patch.modulatorRatio;
        modulationIndex = app.Patch.modulationIndex;
        feedback = app.Patch.feedback;
        modulatorDecay = app.Patch.modulatorDecay;
        carrierAttack = app.Patch.carrierAttack;
        carrierRelease = app.Patch.carrierRelease;
        level = app.Patch.level;
        pitchSweep = app.Patch.pitchSweep;
        pitchDecay = app.Patch.pitchDecay;

        steps = new Step[StepSequencer.StepCount];

        for (var i = 0; i < steps.Length; i++)
        {
            var step = app.Sequencer.GetStep(i);
            steps[i] = new Step
              { active = step.active, noteNumber = step.noteNumber, length = step.length };
        }
    }

    void ApplyTo(SequencerApp app)
    {
        app.Sequencer.Bpm = bpm;

        app.Patch.modulatorRatio = modulatorRatio;
        app.Patch.modulationIndex = modulationIndex;
        app.Patch.feedback = feedback;
        app.Patch.modulatorDecay = modulatorDecay;
        app.Patch.carrierAttack = carrierAttack;
        app.Patch.carrierRelease = carrierRelease;
        app.Patch.level = level;
        app.Patch.pitchSweep = pitchSweep;
        app.Patch.pitchDecay = pitchDecay;

        if (steps == null) return;

        // Tolerate a stored pattern of a different length, so changing the step
        // count does not throw away what is there.
        var count = Mathf.Min(steps.Length, StepSequencer.StepCount);

        for (var i = 0; i < count; i++)
            app.Sequencer.SetStep(i, new StepSequencer.Step
              { active = steps[i].active,
                noteNumber = steps[i].noteNumber,
                length = steps[i].length });
    }
}

} // namespace SapTest
