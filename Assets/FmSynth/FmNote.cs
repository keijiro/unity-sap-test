using Unity.Mathematics;

namespace SapTest {

// ADSR envelope parameters.
//
// The level is evaluated as a pure function of the elapsed note time and the
// gate length, so a voice carries no envelope state of its own and no stage
// bookkeeping is needed.

public struct FmEnvelope
{
    public float attack;  // Time to reach full level (seconds)
    public float decay;   // Time to fall from full level to sustain (seconds)
    public float sustain; // Sustain level [0,1]
    public float release; // Time to fall from the gate-off level to silence

    // Exponential fade from 1 to 0 over x in [0,1]. Normalized so that it
    // reaches exactly 0 at x = 1; a voice is therefore guaranteed to end in
    // silence rather than being cut off.
    const float FadeCurve = 5.0f;
    const float FadeTail = 0.006737947f; // exp(-FadeCurve)

    static float Fade(float x)
      => (math.exp(-FadeCurve * x) - FadeTail) / (1.0f - FadeTail);

    // Level during the attack / decay / sustain stages, i.e. while the gate is
    // still open.
    public float LevelWhileGated(float time)
    {
        if (time < attack) return time / attack;
        var t = time - attack;
        if (t >= decay) return sustain;
        return sustain + (1.0f - sustain) * Fade(t / decay);
    }

    // Full envelope level for a note with the given gate length. Returns 0 once
    // the release stage has finished. The release always starts from the level
    // actually reached at gate-off, so short notes fade out from mid-attack
    // without a discontinuity.
    public float Level(float time, float gate)
    {
        if (time < gate) return LevelWhileGated(time);
        var t = time - gate;
        if (t >= release) return 0.0f;
        return LevelWhileGated(gate) * Fade(t / release);
    }
}

// A single note-on event.
//
// It carries the complete FM patch alongside the pitch, which is the central
// idea of this synth: no timbre state is stored anywhere, so what a note sounds
// like is fully determined by the event that started it.

public struct FmNote
{
    public long startSample;      // Absolute DSP sample position to start at
    public float frequency;       // Fundamental pitch in Hz
    public float velocity;        // Output level [0,1]
    public float duration;        // Gate length in seconds; release follows it
    public int priority;          // Higher priority wins when stealing voices

    public float carrierRatio;    // Carrier frequency as a ratio of frequency
    public float modulatorRatio;  // Modulator frequency as a ratio of frequency
    public float modulationIndex; // Peak modulation depth in radians
    public float feedback;        // Modulator self-feedback depth in radians

    public FmEnvelope carrier;    // Shapes the output level
    public FmEnvelope modulator;  // Shapes the modulation depth, i.e. the timbre

    // Total time the note occupies a voice, gate plus carrier release.
    public float TotalDuration => duration + carrier.release;

    // A serviceable bell-like starting point. Only ever used to fill in an
    // event; the synth itself never stores it.
    public static FmNote Default => new FmNote
      { velocity = 0.8f,
        duration = 0.2f,
        priority = 0,
        carrierRatio = 1.0f,
        modulatorRatio = 2.0f,
        modulationIndex = 3.0f,
        feedback = 0.0f,
        carrier = new FmEnvelope
          { attack = 0.005f, decay = 0.15f, sustain = 0.5f, release = 0.1f },
        modulator = new FmEnvelope
          { attack = 0.001f, decay = 0.1f, sustain = 0.2f, release = 0.05f } };
}

} // namespace SapTest
