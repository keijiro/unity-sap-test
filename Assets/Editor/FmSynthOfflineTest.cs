using System.Text;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Audio;

namespace SapTest.Editor {

// Offline verification of the FM synth.
//
// The synth is driven through a manual control context, so the entire signal
// path (message -> pipe -> voice allocation -> Burst rendering) can be rendered
// faster than realtime and measured, instead of having to be listened to.

public static class FmSynthOfflineTest
{
    const int SampleRate = 48000;
    const int BufferSize = 256;

    // Entry point, invoked from the command line.
    public static string RunAll()
    {
        var log = new StringBuilder();

        TestEnvelopeAndSilence(log);
        TestSampleAccurateStart(log);
        TestCarrierFrequency(log);
        TestCarrierHold(log);
        TestModulatorDecay(log);
        TestPitchEnvelope(log);
        TestFeedbackBrightness(log);
        TestVoiceStealing(log);
        TestVoiceCancellation(log);
        TestSequencerTiming(log);

        return log.ToString();
    }

    // Tests

    // A note must sound for its gate plus release, then leave exact silence.
    static void TestEnvelopeAndSilence(StringBuilder log)
    {
        var note = FmNote.Default;
        note.frequency = 440.0f;
        note.duration = 0.2f;
        note.carrierRelease = 0.1f;
        note.startSample = 0;

        var render = Render(4, Seconds(0.4f), ScheduleOnce(note), out _);

        var during = Rms(render, 0, Seconds(0.29f));
        var after = Peak(render, Seconds(0.31f), Seconds(0.4f));

        Check(log, "envelope: sounds during gate+release", during > 0.01f, $"rms={during:F4}");
        Check(log, "envelope: exact silence afterwards", after == 0.0f, $"peak={after:E2}");
    }

    // A note scheduled at a position that is not a buffer boundary must start on
    // exactly that sample.
    static void TestSampleAccurateStart(StringBuilder log)
    {
        const long start = 1000; // Deliberately mid-buffer (3 * 256 + 232)

        var note = FmNote.Default;
        note.frequency = 440.0f;
        note.carrierAttack = 0.0f; // Rise immediately so the onset is detectable
        note.startSample = start;

        var render = Render(4, Seconds(0.4f), ScheduleOnce(note), out _);

        // Nothing at all may leak into the buffers preceding the note, which is
        // what would happen if it were quantized to a buffer boundary.
        var before = Peak(render, 0, (int)start);

        // The waveform starts at phase zero, so the sample exactly at the start
        // position is legitimately 0.0 and the onset shows up one sample later.
        var first = FirstNonZero(render);

        Check(log, "timing: silent until the scheduled sample", before == 0.0f,
              $"peak before={before:E2}");
        Check(log, "timing: starts on the scheduled sample", first - start <= 1,
              $"expected={start} onset={first}");
    }

    // With modulation disabled the carrier must be a plain sine at the note
    // frequency.
    static void TestCarrierFrequency(StringBuilder log)
    {
        var note = Sustained(440.0f);
        note.modulationIndex = 0.0f;

        var render = Render(4, Seconds(0.5f), ScheduleOnce(note), out _);

        // Measure across the sustain portion only.
        var from = Seconds(0.1f);
        var to = Seconds(0.4f);
        var frequency = EstimateFrequency(render, from, to);

        Check(log, "pitch: carrier matches the note frequency",
              math.abs(frequency - 440.0f) < 5.0f, $"measured={frequency:F1}Hz");
    }

    // The carrier holds at full level for the whole gate, so a long note must
    // not sag between its attack and its release.
    static void TestCarrierHold(StringBuilder log)
    {
        var note = Sustained(440.0f);
        note.duration = 1.0f;

        var render = Render(4, Seconds(1.0f), ScheduleOnce(note), out _);

        var early = Rms(render, Seconds(0.05f), Seconds(0.15f));
        var late = Rms(render, Seconds(0.8f), Seconds(0.9f));

        Check(log, "carrier: holds level for the whole gate",
              math.abs(late / early - 1.0f) < 0.01f, $"late/early={late / early:F4}");
    }

    // The modulation decays to nothing on its own, so the tail of a long note
    // must end up a plain sine regardless of the modulation index.
    static void TestModulatorDecay(StringBuilder log)
    {
        var note = Sustained(220.0f);
        note.duration = 1.0f;
        note.modulationIndex = 4.0f;
        note.modulatorDecay = 0.3f;

        var render = Render(4, Seconds(1.0f), ScheduleOnce(note), out _);

        // The decay curve is exponential, so it is most of the way down well
        // before the decay time is up. Measure the onset just after the attack,
        // and the tail long after the decay has finished.
        var early = Brightness(render, Seconds(0.008f), Seconds(0.04f));
        var late = Brightness(render, Seconds(0.6f), Seconds(0.9f));

        Check(log, "modulator: decays away, leaving a plain sine", early > late * 2.0f,
              $"brightness {early:F3} (onset) -> {late:F3} (tail)");
    }

    // The pitch envelope must bend the onset and then arrive exactly on the note
    // frequency, in both directions.
    //
    // Measured with a sweep far slower than a kick's, because a kick's own pitch
    // decay is over in fewer cycles than a zero crossing estimate needs. The
    // steepness is checked separately below.
    static void TestPitchEnvelope(StringBuilder log)
    {
        var down = Sustained(440.0f);
        down.pitchSweep = 3.0f;  // Three octaves above the note at the onset
        down.pitchDecay = 0.4f;

        var up = down;
        up.pitchSweep = -3.0f;   // And the same distance below it

        var from = Seconds(0.005f); // Past the attack, so there is signal to read
        var to = Seconds(0.045f);

        var falling = Render(4, Seconds(0.5f), ScheduleOnce(down), out _);
        var rising = Render(4, Seconds(0.5f), ScheduleOnce(up), out _);

        var onset = EstimateFrequency(falling, from, to);
        var onsetUp = EstimateFrequency(rising, from, to);
        var settled = EstimateFrequency(falling, Seconds(0.3f), Seconds(0.45f));

        Check(log, "pitch envelope: bends the onset up", onset > 900.0f,
              $"onset={onset:F1}Hz");
        Check(log, "pitch envelope: a negative sweep bends it down", onsetUp < 300.0f,
              $"onset={onsetUp:F1}Hz");
        Check(log, "pitch envelope: arrives at the note frequency",
              math.abs(settled - 440.0f) < 5.0f, $"settled={settled:F1}Hz");

        // Steepness, which is what separates a kick's thump from an audible
        // sweep: with a kick's own setting the pitch has to be all but home a
        // fifth of the way into the decay, leaving the rest of it inaudible.
        // A gentler curve fails this by a wide margin, which is the point of
        // measuring it: the shape is the sound here, not just the two numbers.
        var kick = Sustained(880.0f); // High enough for 40ms to be many cycles
        kick.pitchSweep = 2.0f;
        kick.pitchDecay = 0.05f;

        var render = Render(4, Seconds(0.3f), ScheduleOnce(kick), out _);
        var rest = EstimateFrequency(render, Seconds(0.01f), Seconds(0.05f));

        Check(log, "pitch envelope: steep enough to be home early in the decay",
              math.abs(rest / 880.0f - 1.0f) < 0.05f,
              $"over the last four fifths of the decay={rest:F1}Hz");
    }

    // Modulator feedback must add harmonics, i.e. make the tone brighter.
    static void TestFeedbackBrightness(StringBuilder log)
    {
        var plain = Sustained(220.0f);
        plain.modulationIndex = 1.0f;
        plain.feedback = 0.0f;

        var fed = plain;
        fed.feedback = 4.0f;

        var from = Seconds(0.1f);
        var to = Seconds(0.4f);

        var a = Brightness(Render(4, Seconds(0.5f), ScheduleOnce(plain), out _), from, to);
        var b = Brightness(Render(4, Seconds(0.5f), ScheduleOnce(fed), out _), from, to);

        Check(log, "feedback: adds harmonics", b > a * 1.2f,
              $"brightness {a:F3} -> {b:F3}");
    }

    // With every voice busy, an equally important note steals one.
    static void TestVoiceStealing(StringBuilder log)
    {
        var note = Sustained(440.0f);

        var render = Render(2, Seconds(0.5f), (synth, position) =>
        {
            if (position != 0) return;
            for (var i = 0; i < 3; i++)
            {
                var n = note;
                n.frequency = 220.0f * (i + 1);
                n.startSample = 0;
                synth.Schedule(n);
            }
        }, out var status);

        Check(log, "polyphony: third note steals a voice", status.stolenNotes == 1,
              $"stolen={status.stolenNotes} cancelled={status.cancelledNotes}");
        Check(log, "polyphony: still produces output", Rms(render, Seconds(0.1f), Seconds(0.4f)) > 0.01f,
              "");
    }

    // A note less important than everything playing is dropped instead.
    static void TestVoiceCancellation(StringBuilder log)
    {
        var render = Render(1, Seconds(0.5f), (synth, position) =>
        {
            if (position != 0) return;

            var important = Sustained(440.0f);
            important.priority = 5;
            important.startSample = 0;
            synth.Schedule(important);

            var unimportant = Sustained(880.0f);
            unimportant.priority = 0;
            unimportant.startSample = Seconds(0.1f);
            synth.Schedule(unimportant);
        }, out var status);

        Check(log, "priority: lower priority note is cancelled",
              status.cancelledNotes == 1 && status.stolenNotes == 0,
              $"stolen={status.stolenNotes} cancelled={status.cancelledNotes}");

        // The surviving note must be the 440Hz one.
        var frequency = EstimateFrequency(render, Seconds(0.2f), Seconds(0.4f));
        Check(log, "priority: the important note keeps playing",
              math.abs(frequency - 440.0f) < 10.0f, $"measured={frequency:F1}Hz");
    }

    // Drives the real sequencer against the offline clock and checks that steps
    // land on exact sample positions rather than being quantized to buffers.
    static void TestSequencerTiming(StringBuilder log)
    {
        const float bpm = 120.0f;
        var lookahead = Seconds(0.1f);

        // A sixteenth note at 120 BPM is 60/120/4 s exactly. A note of length 1
        // fills its step exactly, so every other step is left as a rest to leave
        // the silence the onset detector needs.
        var expected = (long)(60.0 / bpm / 4.0 * SampleRate) * 2;

        var sequencer = new StepSequencer { Bpm = bpm };
        for (var step = 0; step < StepSequencer.StepCount; step += 2)
            sequencer.SetStep(step, new StepSequencer.Step
              { active = true, noteNumber = 60, length = 1.0f });

        var template = FmNote.Default;
        template.modulationIndex = 0.0f;
        template.carrierAttack = 0.0f;
        template.carrierRelease = 0.002f;

        var notes = new System.Collections.Generic.List<FmNote>();
        sequencer.Play(0, lookahead);

        var render = Render(8, Seconds(3.0f), (synth, position) =>
        {
            notes.Clear();
            sequencer.Schedule(position, lookahead, SampleRate, template, notes);
            foreach (var note in notes) synth.Schedule(note);
        }, out var status);

        var onsets = FindOnsets(render);

        var worst = 0L;
        for (var i = 1; i < onsets.Count; i++)
            worst = math.max(worst, math.abs(onsets[i] - onsets[i - 1] - expected));

        Check(log, "sequencer: enough steps played", onsets.Count >= 11,
              $"onsets={onsets.Count}");
        Check(log, "sequencer: step interval is sample exact", onsets.Count >= 11 && worst == 0,
              $"expected={expected} worst error={worst} samples");
        Check(log, "sequencer: nothing dropped", status.droppedNotes == 0,
              $"dropped={status.droppedNotes}");
    }

    // Rendering

    // Renders the synth offline through a manual control context. schedule is
    // called once per mix cycle with that cycle's sample position, mirroring how
    // the sequencer schedules ahead at runtime.
    static float[] Render(int maxVoices, int totalFrames,
                          System.Action<FmSynth, long> schedule,
                          out FmSynthStatus status)
    {
        var format = new AudioFormat(AudioSpeakerMode.Mono, SampleRate, BufferSize);
        var manual = ControlContext.CreateManualControlContext(format);
        var buffer = new NativeArray<float>(BufferSize, Allocator.Persistent);
        var output = new float[totalFrames];
        var synth = new FmSynth(manual.context, SampleRate, maxVoices);

        status = default;

        try
        {
            for (var position = 0L; position < totalFrames; position += BufferSize)
            {
                schedule(synth, position);

                // Submits queued commands so the audio side can see them.
                manual.Update();

                var context = manual.BeginMix((ulong)position);
                if (!context.HasValue) continue;

                manual.EndMix(new ChannelBuffer(buffer, 1));

                var count = math.min(BufferSize, totalFrames - (int)position);
                NativeArray<float>.Copy(buffer, 0, output, (int)position, count);
            }

            manual.Update();
            status = synth.GetStatus();
        }
        finally
        {
            synth.Dispose();
            manual.Update();
            buffer.Dispose();
            manual.Dispose();
        }

        return output;
    }

    // Helpers

    static int Seconds(float t) => (int)(t * SampleRate);

    // A note that holds a flat level, so measurements are taken on a steady
    // signal. Modulation is off by default, making it a pure sine whose pitch the
    // zero crossing estimate can read reliably.
    static FmNote Sustained(float frequency)
    {
        var note = FmNote.Default;
        note.frequency = frequency;
        note.duration = 1.0f;
        note.modulationIndex = 0.0f;
        note.carrierAttack = 0.005f;
        note.carrierRelease = 0.01f;

        // Far longer than any measurement window, so what modulation there is
        // stays effectively constant across it.
        note.modulatorDecay = 20.0f;

        return note;
    }

    static System.Action<FmSynth, long> ScheduleOnce(FmNote note)
      => (synth, position) => { if (position == 0) synth.Schedule(note); };

    static float Rms(float[] data, int from, int to)
    {
        var sum = 0.0;
        for (var i = from; i < to; i++) sum += data[i] * data[i];
        return math.sqrt((float)(sum / math.max(1, to - from)));
    }

    static float Peak(float[] data, int from, int to)
    {
        var peak = 0.0f;
        for (var i = from; i < to; i++) peak = math.max(peak, math.abs(data[i]));
        return peak;
    }

    // Start position of each burst of sound. A new onset only counts after a run
    // of near-silence, so the zero crossings inside a tone are not mistaken for
    // note boundaries.
    static System.Collections.Generic.List<long> FindOnsets(float[] data)
    {
        const int SilenceRun = 64;
        const float Threshold = 1e-4f;

        var onsets = new System.Collections.Generic.List<long>();
        var silentFor = SilenceRun; // Treat the very beginning as silence

        for (var i = 0; i < data.Length; i++)
        {
            if (math.abs(data[i]) <= Threshold) { silentFor++; continue; }

            if (silentFor >= SilenceRun) onsets.Add(i);
            silentFor = 0;
        }

        return onsets;
    }

    static long FirstNonZero(float[] data)
    {
        for (var i = 0; i < data.Length; i++) if (data[i] != 0.0f) return i;
        return -1;
    }

    // Fundamental estimate from the zero crossing rate. Adequate here because
    // the test signals are simple and steady.
    static float EstimateFrequency(float[] data, int from, int to)
    {
        var crossings = 0;
        for (var i = from + 1; i < to; i++)
            if ((data[i - 1] < 0.0f) != (data[i] < 0.0f)) crossings++;
        return crossings * 0.5f * SampleRate / math.max(1, to - from);
    }

    // Ratio of the first difference energy to the signal energy: a cheap proxy
    // for spectral centroid, i.e. how bright the tone is.
    static float Brightness(float[] data, int from, int to)
    {
        var signal = Rms(data, from, to);
        if (signal <= 0.0f) return 0.0f;

        var sum = 0.0;
        for (var i = from + 1; i < to; i++)
        {
            var d = data[i] - data[i - 1];
            sum += d * d;
        }

        return math.sqrt((float)(sum / math.max(1, to - from - 1))) / signal;
    }

    static void Check(StringBuilder log, string name, bool passed, string detail)
      => log.AppendLine($"{(passed ? "PASS" : "FAIL")}  {name}  {detail}");
}

} // namespace SapTest.Editor
