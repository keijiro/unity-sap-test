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

namespace SapTest {

// Sample that writes a 440Hz sine wave directly to the main output via a root
// output.
// - Realtime part: Generates the actual samples on the audio thread / in a job
//   (Burst-compiled).
// - Control part: Manages settings and buffer lifetime from the main thread.
// - Driver: MonoBehaviour that allocates the root output (Start) and destroys
//   it (OnDestroy).

// Realtime part

[BurstCompile(CompileSynchronously = true)]
struct SineRealtime : RootOutputInstance.IRealtime
{
    // Normalized phase [0,1) accumulator. Kept in a NativeArray so that one
    // sample worth of state is shared between the Burst job and the struct
    // itself.
    internal NativeArray<float> phase;

    internal float phaseIncrement; // Phase step per frame (computed in Configure)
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

        public NativeArray<float> phase;
        public float phaseIncrement;
        public float amplitude;
        public AudioFormat format;
        public NativeArray<float> nativeBuffer;

        public void Execute()
        {
            // Create a ChannelBuffer view backed by nativeBuffer.
            var buffer = new ChannelBuffer(nativeBuffer, format.channelCount);

            for (var frame = 0; frame < buffer.frameCount; frame++)
            {
                // Use Unity.Mathematics math.sin rather than Mathf for Burst.
                var s = math.sin(phase[0] * TwoPi) * amplitude;

                // Duplicate the mono sine wave to all channels.
                for (var channel = 0; channel < buffer.channelCount; channel++)
                    buffer[channel, frame] = s;

                phase[0] += phaseIncrement;
                if (phase[0] >= 1.0f) phase[0] -= 1.0f; // Wrap the phase into [0,1)
            }
        }
    }

    public void Update(UpdatedDataContext context, Pipe pipe) {}

    // Early stage: No pre-processing needed here, so no dependency.
    public JobHandle EarlyProcessing(in RealtimeContext context, Pipe pipe) => default;

    // Processing stage: Offload the heavy work to a job here.
    // input is the combined dependency from the early stages; always chain it.
    public void Process(in RealtimeContext context, Pipe pipe, JobHandle input)
      => _job = new SineJob
           {
               phase = phase,
               phaseIncrement = phaseIncrement,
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
    const float Frequency = 440.0f; // A4
    const float Amplitude = 0.2f;   // About -14dBFS; 1.0 is harsh on the ears.

    // Format negotiation, also invoked on output device changes, headphone
    // connection, etc.
    public JobHandle Configure(ControlContext context, ref SineRealtime realtime, in AudioFormat format)
    {
        realtime.format = format;
        realtime.phaseIncrement = Frequency / format.sampleRate;
        realtime.amplitude = Amplitude;

        // (Re)allocate the scratch buffer. Configure may run again on format
        // changes, so dispose any existing buffers before reallocating.
        if (realtime.nativeBuffer.IsCreated)
        {
            realtime.phase.Dispose();
            realtime.nativeBuffer.Dispose();
        }

        realtime.phase = new NativeArray<float>(1, Allocator.Persistent);
        realtime.nativeBuffer = new NativeArray<float>(
            format.bufferFrameCount * format.channelCount, Allocator.Persistent);

        return default;
    }

    public void Update(ControlContext context, Pipe pipe) {}

    public Response OnMessage(ControlContext context, Pipe pipe, Message message)
      => Response.Unhandled;

    // Reliably release the NativeArrays at the end of the lifetime.
    public void Dispose(ControlContext context, ref SineRealtime realtime)
    {
        if (realtime.phase.IsCreated) realtime.phase.Dispose();
        if (realtime.nativeBuffer.IsCreated) realtime.nativeBuffer.Dispose();
    }
}

// Driver MonoBehaviour

public sealed class SineRootOutputDriver : MonoBehaviour
{
    RootOutputInstance _rootOutput;

    // Allocate the root output and attach it to the main output via the
    // built-in context.
    void Start()
      => _rootOutput = ControlContext.builtIn.AllocateRootOutput(new SineRealtime(), new SineControl());

    // Detach from the main output and destroy. Control.Dispose is invoked and
    // the NativeArrays are released.
    void OnDestroy()
      => ControlContext.builtIn.Destroy(_rootOutput);
}

} // namespace SapTest
