using Unity.Collections;

namespace SapTest {

// A fixed set of voices plus the queue of notes waiting to start.
//
// All state lives in NativeArrays so that a copy of this struct handed to a
// Burst job still mutates the same memory.
//
// The voice count is fixed when the synth is initialized. Once every voice is
// busy, an incoming note either steals a less important one or is cancelled.

struct FmVoicePool
{
    public NativeArray<FmVoice> voices;
    public NativeArray<FmNote> queue; // FIFO of scheduled notes, time-ordered
    public NativeArray<int> counters;

    const int Count = 0, Dropped = 1, Stolen = 2, Cancelled = 3;
    internal const int CounterCount = 4;

    // Number of notes dropped because the queue was full, plus how many were
    // stolen or cancelled by the priority rules. Reported back to the control
    // side for diagnostics.
    public int dropped => counters[Dropped];
    public int stolen => counters[Stolen];
    public int cancelled => counters[Cancelled];

    public int ActiveVoiceCount()
    {
        var count = 0;
        for (var i = 0; i < voices.Length; i++) count += voices[i].active;
        return count;
    }

    // Notes scheduled but not yet started.
    public int QueuedCount() => counters[Count];

    // Queues a note scheduled for a future sample position. Called from the
    // realtime update when the control side has sent one.
    public void Enqueue(in FmNote note)
    {
        if (counters[Count] >= queue.Length)
        {
            counters[Dropped]++;
            return;
        }

        queue[counters[Count]++] = note;
    }

    // Starts every queued note that falls inside this buffer, then renders all
    // active voices into the mono buffer.
    public void Render(NativeArray<float> mono, int frameCount, long bufferStart, float sampleRate)
    {
        var bufferEnd = bufferStart + frameCount;

        // Start every note due in this buffer, earliest first so that priority
        // decisions come out the same regardless of the order the notes arrived
        // in. The queue only ever holds a lookahead's worth of notes, so the
        // scan is cheap.
        while (true)
        {
            var next = -1;

            for (var i = 0; i < counters[Count]; i++)
            {
                if (queue[i].startSample >= bufferEnd) continue;
                if (next < 0 || queue[i].startSample < queue[next].startSample) next = i;
            }

            if (next < 0) break;

            Trigger(queue[next], sampleRate);

            // Swap-remove, which is why the queue needs no ordering.
            counters[Count]--;
            queue[next] = queue[counters[Count]];
        }

        for (var i = 0; i < voices.Length; i++)
        {
            if (voices[i].active == 0) continue;

            // NativeArray hands out copies, so read, render and write back.
            var voice = voices[i];
            voice.Render(mono, frameCount, bufferStart, sampleRate);
            voices[i] = voice;
        }
    }

    // Assigns a voice to a note. A free slot is used if there is one; otherwise
    // the least important voice is stolen, and if the note is less important
    // than everything currently playing it is cancelled instead.
    void Trigger(in FmNote note, float sampleRate)
    {
        var target = -1;

        for (var i = 0; i < voices.Length; i++)
            if (voices[i].active == 0) { target = i; break; }

        if (target < 0)
        {
            // Pick the lowest priority voice, breaking ties by whichever has
            // the least time left to play.
            var lowest = int.MaxValue;
            var earliestEnd = long.MaxValue;

            for (var i = 0; i < voices.Length; i++)
            {
                var priority = voices[i].note.priority;
                var end = voices[i].EndSample(sampleRate);
                if (priority > lowest) continue;
                if (priority == lowest && end >= earliestEnd) continue;
                (target, lowest, earliestEnd) = (i, priority, end);
            }

            // Nothing playing is less important than this note, so drop it.
            // Equal priority still steals, otherwise a full pool would reject
            // every following note.
            if (note.priority < lowest)
            {
                counters[Cancelled]++;
                return;
            }

            counters[Stolen]++;
        }

        var voice = voices[target];
        voice.Trigger(note);
        voices[target] = voice;
    }
}

} // namespace SapTest
