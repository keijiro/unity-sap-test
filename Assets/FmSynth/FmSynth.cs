using UnityEngine;
using UnityEngine.Audio;

using CreationParameters = UnityEngine.Audio.ProcessorInstance.CreationParameters;
using UpdateSetting = UnityEngine.Audio.ProcessorInstance.UpdateSetting;
using Response = UnityEngine.Audio.ProcessorInstance.Response;

namespace SapTest {

// Application facing handle for the FM synth.
//
// The synth has no concept of a patch or of a currently selected sound: the only
// thing you can do with it is schedule an FmNote, which carries its own timbre
// and the exact sample position at which it should start.

public sealed class FmSynth : System.IDisposable
{
    // Maximum number of simultaneously sounding voices, fixed at construction.
    public int MaxVoices { get; }

    public int SampleRate { get; }

    // Current position of the audio clock in samples. Scheduling is expressed
    // against this rather than against frame time. Only meaningful for a synth
    // attached to the built-in output.
    public long CurrentSample => (long)(AudioSettings.dspTime * SampleRate);

    // Attaches to the built-in main output.
    public FmSynth(int maxVoices, float masterGain = 0.8f, int queueCapacity = 256)
      : this(ControlContext.builtIn, AudioSettings.outputSampleRate,
             maxVoices, masterGain, queueCapacity) {}

    // Attaches to an arbitrary context, which is how the synth can be rendered
    // offline through a manual control context.
    public FmSynth(ControlContext context, int sampleRate, int maxVoices,
                   float masterGain = 0.8f, int queueCapacity = 256)
    {
        (MaxVoices, SampleRate, _context) = (maxVoices, sampleRate, context);

        _rootOutput = _context.AllocateRootOutput(
          new FmSynthRealtime(),
          new FmSynthControl
            { maxVoices = maxVoices,
              queueCapacity = queueCapacity,
              masterGain = masterGain },
          new CreationParameters
            { controlUpdateSetting = UpdateSetting.UpdateIfDataIsAvailable,
              // Always, rather than only when notes arrive: voices are stolen
              // and freed inside the render job, so the diagnostics change on
              // cycles where nothing was sent.
              realtimeUpdateSetting = UpdateSetting.UpdateAlways });
    }

    // Schedules a note. startSample may be in the future; the synth starts it on
    // that exact sample.
    public bool Schedule(in FmNote note)
    {
        var message = note;
        return _context.SendMessage(_rootOutput, ref message) == Response.Handled;
    }

    // Queries the realtime side diagnostics (active voices, stolen and
    // cancelled note counts).
    public FmSynthStatus GetStatus()
    {
        var message = default(FmSynthStatus);
        _context.SendMessage(_rootOutput, ref message);
        return message;
    }

    public void Dispose()
    {
        if (_context.Exists(_rootOutput)) _context.Destroy(_rootOutput);
    }

    // Private members

    ControlContext _context;
    RootOutputInstance _rootOutput;
}

} // namespace SapTest
