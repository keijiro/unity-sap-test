using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Audio;

using Pipe = UnityEngine.Audio.ProcessorInstance.Pipe;
using Message = UnityEngine.Audio.ProcessorInstance.Message;
using Response = UnityEngine.Audio.ProcessorInstance.Response;
using UpdatedDataContext = UnityEngine.Audio.ProcessorInstance.UpdatedDataContext;
using CreationParameters = UnityEngine.Audio.ProcessorInstance.CreationParameters;
using UpdateSetting = UnityEngine.Audio.ProcessorInstance.UpdateSetting;

namespace SapTest {

// Sample that plays a one-second downward frequency sweep on every pointer
// click, written directly to the main output via a root output.
// - Driver: MonoBehaviour that detects pointer clicks and notifies the
//   control part with a Message (ControlContext.SendMessage -> OnMessage).
// - Control part: Receives the message on the control thread and forwards the
//   note-on event to the realtime part through the pipe.
// - Realtime part: Runs the oscillator; sweeps the frequency down and fades
//   the amplitude out over one second, sample-accurately, then goes silent.

// Note-on event: Sent as a Message from the driver to the control part, then
// forwarded as-is through the pipe to the realtime part.

struct NoteOn
{
    public float startFrequency;
}

// Realtime part

[BurstCompile(CompileSynchronously = true)]
struct SineRealtime : RootOutputInstance.IRealtime
{
    internal const float SweepDuration = 1.0f; // Note length in seconds
    const float SweepOctaves = 3.0f;           // Total downward sweep range
    const float AttackTime = 0.005f;           // Short ramp to soften the note start

    // Oscillator state shared with the Burst job:
    // [0] = normalized phase [0,1), [1] = time since note-on in seconds.
    // time >= SweepDuration means the voice is silent.
    internal NativeArray<float> state;

    internal float startFrequency; // Sweep start frequency from the last NoteOn
    internal float amplitude;      // Output amplitude (0dBFS is too loud, so keep it down)
    internal AudioFormat format;   // Format received in Configure

    // Scratch buffer written during the processing stage and copied to the
    // output in the end stage.
    internal NativeArray<float> nativeBuffer;

    JobHandle _job;

    [BurstCompile]
    struct SineJob : IJob
    {
        const float TwoPi = 2.0f * math.PI;

        public NativeArray<float> state;
        public float startFrequency;
        public float amplitude;
        public AudioFormat format;
        public NativeArray<float> nativeBuffer;

        public void Execute()
        {
            // Create a ChannelBuffer view backed by nativeBuffer.
            var buffer = new ChannelBuffer(nativeBuffer, format.channelCount);

            var (phase, time) = (state[0], state[1]);
            var dt = 1.0f / format.sampleRate;

            for (var frame = 0; frame < buffer.frameCount; frame++)
            {
                var s = 0.0f;

                if (time < SweepDuration)
                {
                    var t = time / SweepDuration; // Normalized note time [0,1)

                    // Exponential downward sweep. The envelope is a linear
                    // fade-out with a short attack ramp; it reaches zero
                    // exactly at the end of the note, so the voice stops
                    // without a click. (A retrigger mid-note still jumps the
                    // envelope and may tick slightly - good enough here.)
                    var frequency = startFrequency * math.exp2(-SweepOctaves * t);
                    var envelope = math.min(time / AttackTime, 1.0f) * (1.0f - t);

                    s = math.sin(phase * TwoPi) * amplitude * envelope;

                    phase += frequency * dt;
                    if (phase >= 1.0f) phase -= 1.0f; // Wrap the phase into [0,1)
                    time += dt;
                }

                // Duplicate the mono voice to all channels.
                for (var channel = 0; channel < buffer.channelCount; channel++)
                    buffer[channel, frame] = s;
            }

            (state[0], state[1]) = (phase, time);
        }
    }

    // Called on the audio thread when the control part has sent data through
    // the pipe (UpdateIfDataIsAvailable). Rewinds the note clock to restart
    // the sweep; the phase accumulator is left as is.
    public void Update(UpdatedDataContext context, Pipe pipe)
    {
        foreach (var element in pipe.GetAvailableData(context))
            if (element.TryGetData(out NoteOn note))
            {
                startFrequency = note.startFrequency;
                state[1] = 0.0f;
            }
    }

    // Early stage: No pre-processing needed here, so no dependency.
    public JobHandle EarlyProcessing(in RealtimeContext context, Pipe pipe) => default;

    // Processing stage: Offload the heavy work to a job here.
    // input is the combined dependency from the early stages; always chain it.
    public void Process(in RealtimeContext context, Pipe pipe, JobHandle input)
      => _job = new SineJob
           {
               state = state,
               startFrequency = startFrequency,
               amplitude = amplitude,
               format = format,
               nativeBuffer = nativeBuffer
           }.Schedule(input);

    // End stage: Wait for the job to finish, then mix the result into the
    // actual output buffer (overwrite in this case).
    public void EndProcessing(in RealtimeContext context, Pipe pipe, ChannelBuffer output)
    {
        _job.Complete();

        var buffer = new ChannelBuffer(nativeBuffer, format.channelCount);

        // Assumes the format / channel layout matches the output.
        // If they differ, convert / mix here.
        for (var frame = 0; frame < output.frameCount; frame++)
            for (var channel = 0; channel < output.channelCount; channel++)
                output[channel, frame] = buffer[channel, frame];
    }

    // Deallocation happens in Control.Dispose or on re-Configure.
    public void RemovedFromProcessing() {}
}

// Control part

struct SineControl : RootOutputInstance.IControl<SineRealtime>
{
    const float Amplitude = 0.2f; // About -14dBFS; 1.0 is harsh on the ears.

    // Format negotiation, also invoked on output device changes, headphone
    // connection, etc.
    public JobHandle Configure(ControlContext context, ref SineRealtime realtime, in AudioFormat format)
    {
        realtime.format = format;
        realtime.amplitude = Amplitude;

        // (Re)allocate the state and scratch buffers. Configure may run again
        // on format changes, so dispose any existing buffers before
        // reallocating. A note sounding at that moment is simply cut off.
        if (realtime.nativeBuffer.IsCreated)
        {
            realtime.state.Dispose();
            realtime.nativeBuffer.Dispose();
        }

        realtime.state = new NativeArray<float>(2, Allocator.Persistent);
        realtime.nativeBuffer = new NativeArray<float>(
            format.bufferFrameCount * format.channelCount, Allocator.Persistent);

        // Start with the note clock already expired so that the voice stays
        // silent until the first note-on arrives.
        realtime.state[1] = SineRealtime.SweepDuration;

        return default;
    }

    public void Update(ControlContext context, Pipe pipe) {}

    // Receives the note-on Message from the driver on the control thread and
    // relays it to the realtime part through the pipe.
    public Response OnMessage(ControlContext context, Pipe pipe, Message message)
    {
        if (!message.Is<NoteOn>()) return Response.Unhandled;

        var note = message.Get<NoteOn>();
        pipe.SendData(context, in note);

        return Response.Handled;
    }

    // Reliably release the NativeArrays at the end of the lifetime.
    public void Dispose(ControlContext context, ref SineRealtime realtime)
    {
        if (realtime.state.IsCreated) realtime.state.Dispose();
        if (realtime.nativeBuffer.IsCreated) realtime.nativeBuffer.Dispose();
    }
}

// Driver MonoBehaviour

public sealed class SineRootOutputDriver : MonoBehaviour
{
    const float NoteFrequency = 880.0f; // Sweep start frequency (A5)

    RootOutputInstance _rootOutput;

    // Allocate the root output and attach it to the main output via the
    // built-in context. The realtime part only needs to wake up when a
    // note-on arrives through the pipe.
    void Start()
      => _rootOutput = ControlContext.builtIn.AllocateRootOutput(
           new SineRealtime(), new SineControl(),
           new CreationParameters
             { realtimeUpdateSetting = UpdateSetting.UpdateIfDataIsAvailable });

    // Send a note-on Message on every pointer click. The message is evaluated
    // synchronously by SineControl.OnMessage. It is passed by ref because the
    // receiver may modify the content (Message.Get returns a reference).
    void Update()
    {
        if (!Input.GetMouseButtonDown(0)) return;
        var note = new NoteOn { startFrequency = NoteFrequency };
        ControlContext.builtIn.SendMessage(_rootOutput, ref note);
    }

    // Detach from the main output and destroy. Control.Dispose is invoked and
    // the NativeArrays are released.
    void OnDestroy()
      => ControlContext.builtIn.Destroy(_rootOutput);
}

} // namespace SapTest
