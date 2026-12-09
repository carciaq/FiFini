using System;

namespace Fifini.Core.Time
{
    /// <summary>
    /// A system whose full state can be captured into a flat float buffer and restored, used by the
    /// replay recorder. <see cref="StateSize"/> must stay constant while recording.
    /// </summary>
    public interface IReplayable
    {
        string ReplayId { get; }
        int StateSize { get; }
        void WriteState(Span<float> destination);
        void ReadState(ReadOnlySpan<float> source);
    }
}
