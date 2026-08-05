using Unity.Collections;
using Unity.Mathematics;

namespace SapTest {

// Runtime state of a single voice: a two operator FM pair (modulator into
// carrier) with modulator self-feedback.
//
// The note field is the voice's only source of timbre information. Everything
// else here is oscillator state that exists purely because a sine wave has to
// remember its phase.

struct FmVoice
{
    const float TwoPi = 2.0f * math.PI;

    public FmNote note; // The event that started this voice
    public byte active; // 0 while the slot is free

    float _carrierPhase;   // Normalized phase [0,1)
    float _modulatorPhase;
    float _feedback1;      // The last two modulator outputs. Feeding back their
    float _feedback2;      // average keeps the loop from breaking into noise.

    // Starts a note. All oscillator state is reset so that a given event always
    // produces exactly the same waveform.
    public void Trigger(in FmNote n)
    {
        note = n;
        active = 1;
        (_carrierPhase, _modulatorPhase) = (0.0f, 0.0f);
        (_feedback1, _feedback2) = (0.0f, 0.0f);
    }

    // Sample position at which this voice goes silent and frees its slot.
    public long EndSample(float sampleRate)
      => note.startSample + (long)(note.TotalDuration * sampleRate);

    // Renders the voice and accumulates it into a mono buffer.
    //
    // bufferStart is the absolute DSP sample position of frame 0, which is what
    // makes note starts sample-accurate: frames before startSample are simply
    // skipped, so a note can begin in the middle of a buffer.
    public void Render(NativeArray<float> mono, int frameCount, long bufferStart, float sampleRate)
    {
        var dt = 1.0f / sampleRate;
        var total = note.TotalDuration;

        for (var frame = 0; frame < frameCount; frame++)
        {
            // Elapsed note time. The subtraction stays small even for a long
            // running DSP clock, so float precision is fine here.
            var time = (bufferStart + frame - note.startSample) * dt;

            if (time < 0.0f) continue;          // Scheduled later in this buffer
            if (time >= total) { active = 0; return; }

            // The pitch envelope moves the frequency while the note sounds, so
            // the increments are per sample rather than hoisted out of the loop.
            // Both operators follow it: the modulator is a ratio of the carrier,
            // and keeping the two locked is what makes a sweep sound like one
            // voice bending rather than two drifting apart.
            var frequency = note.frequency * note.PitchScale(time);
            var carrierIncrement = frequency * dt; // The carrier is always 1:1
            var modulatorIncrement = frequency * note.modulatorRatio * dt;

            // Modulator with feedback, then the carrier phase-modulated by it.
            var mod = math.sin(TwoPi * _modulatorPhase +
                               note.feedback * (_feedback1 + _feedback2) * 0.5f);
            (_feedback2, _feedback1) = (_feedback1, mod);

            var index = note.modulationIndex * note.ModulatorLevel(time);
            var amplitude = note.level * note.CarrierLevel(time);

            mono[frame] += math.sin(TwoPi * _carrierPhase + mod * index) * amplitude;

            _carrierPhase = math.frac(_carrierPhase + carrierIncrement);
            _modulatorPhase = math.frac(_modulatorPhase + modulatorIncrement);
        }
    }
}

} // namespace SapTest
