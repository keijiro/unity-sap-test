using Unity.Mathematics;

namespace SapTest {

// Exponential fades from 1 to 0 over x in [0,1].
//
// Both are normalized so that they reach exactly 0 at x = 1, which is what lets
// a voice end in silence instead of being cut off, and a pitch envelope land on
// the note's own frequency instead of near it.
//
// Snap is the same shape with a far steeper curve: a tenth of the way in it is
// already down to a fifth of its depth. That is too abrupt for a level, which
// is why the amplitude envelopes do not use it, and exactly what a pitch
// envelope needs to come out as a thump rather than as an audible sweep.

static class FmCurve
{
    const float Curve = 5.0f;
    const float Tail = 0.006737947f; // exp(-Curve)

    const float SnapCurve = 16.0f;
    const float SnapTail = 1.1253517e-7f; // exp(-SnapCurve)

    public static float Fade(float x)
      => (math.exp(-Curve * x) - Tail) / (1.0f - Tail);

    public static float Snap(float x)
      => (math.exp(-SnapCurve * x) - SnapTail) / (1.0f - SnapTail);
}

// A single note-on event.
//
// It carries the complete FM patch alongside the pitch, which is the central
// idea of this synth: no timbre state is stored anywhere, so what a note sounds
// like is fully determined by the event that started it.
//
// The two operators get deliberately different envelope shapes, matching what
// each one actually does. The carrier gates the output, so it is an AR: rise,
// hold for the note, fall. The modulator only colours the tone, so it is a
// single decay from full depth, which is what gives a two operator patch its
// bite. The carrier always runs at the note frequency; only the modulator has a
// ratio.
//
// A third envelope moves the pitch itself, which is what turns this patch into
// a kick drum: a steep drop onto the note frequency is most of what a kick is.
// It is kept to two numbers, how far the pitch moves and how long it takes to
// get there, because a percussive sweep is over before any more detail than
// that could be heard.
//
// Note that level is an output level, not a velocity: nothing in here describes
// how a note was played, only what comes out. A tracker's velocity column would
// be one of the things that map onto it.

public struct FmNote
{
    public long startSample;      // Absolute DSP sample position to start at
    public float frequency;       // Fundamental pitch in Hz
    public float level;           // Peak output level [0,1]
    public float duration;        // Gate length in seconds; release follows it
    public int priority;          // Higher priority wins when stealing voices

    public float modulatorRatio;  // Modulator frequency as a ratio of frequency
    public float modulationIndex; // Peak modulation depth in radians
    public float feedback;        // Modulator self-feedback depth in radians
    public float modulatorDecay;  // Time for the modulation to fall to zero

    public float carrierAttack;   // Time to reach full level (seconds)
    public float carrierRelease;  // Time to fall to silence after the gate

    public float pitchSweep;      // Depth of the pitch envelope in octaves,
                                  // negative to bend up into the note instead
    public float pitchDecay;      // Time for the pitch to arrive at frequency

    // Total time the note occupies a voice, gate plus release.
    public float TotalDuration => duration + carrierRelease;

    // Carrier level: rise over the attack, hold for the rest of the gate, then
    // release from whatever level was actually reached, so a note shorter than
    // its own attack still fades out without a discontinuity.
    public float CarrierLevel(float time)
    {
        if (time < duration) return AttackLevel(time);

        var t = time - duration;
        if (t >= carrierRelease) return 0.0f;

        return AttackLevel(duration) * FmCurve.Fade(t / carrierRelease);
    }

    float AttackLevel(float time)
      => time < carrierAttack ? time / carrierAttack : 1.0f;

    // Modulation depth: full at the note start, decaying to nothing. It ignores
    // the gate, so the tail of a long note settles into a plain sine.
    public float ModulatorLevel(float time)
      => time >= modulatorDecay ? 0.0f : FmCurve.Fade(time / modulatorDecay);

    // Pitch envelope, as a multiplier on the note frequency. Measured in
    // octaves rather than in Hz, so one setting bends every note by the same
    // interval: transposing a kick down does not flatten its sweep with it.
    //
    // Past the decay it is exactly 1, which also covers a decay of zero: the
    // pitch envelope is then simply off.
    public float PitchScale(float time)
      => time >= pitchDecay ? 1.0f
         : math.exp2(pitchSweep * FmCurve.Snap(time / pitchDecay));

    // A serviceable bell-like starting point. Only ever used to fill in an
    // event; the synth itself never stores it.
    //
    // The pitch envelope starts out at no depth, so a fresh patch sounds like it
    // did before there was one, but with a decay already set to something a kick
    // would use: entering a depth is then enough to hear what it does.
    public static FmNote Default => new FmNote
      { level = 0.8f,
        duration = 0.2f,
        priority = 0,
        modulatorRatio = 2.0f,
        modulationIndex = 3.0f,
        feedback = 0.0f,
        modulatorDecay = 0.1f,
        carrierAttack = 0.005f,
        carrierRelease = 0.1f,
        pitchSweep = 0.0f,
        pitchDecay = 0.05f };
}

} // namespace SapTest
