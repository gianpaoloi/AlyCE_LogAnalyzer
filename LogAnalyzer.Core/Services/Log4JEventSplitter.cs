using System.Buffers;
using System.Text;

namespace LogAnalyzer.Services;

/// <summary>
/// Turns the bytes arriving from one sender into whole <c>&lt;log4j:event&gt;</c> fragments.
/// <para>
/// A datagram usually carries exactly one complete event, but it cannot be relied on: NLog's
/// network target splits a payload larger than <c>maxMessageSize</c> (65 000 bytes by default)
/// across several sends, so one event can arrive in pieces, and several small events can share a
/// send. Both cases are the same problem — find the event boundaries in a stream of bytes — so the
/// listener keeps one of these per sender and feeds everything through it.
/// </para>
/// <para>
/// The buffer is a growable char array with a read offset, and the closing-tag search resumes where
/// the last one stopped instead of rescanning the whole partial event. Concatenating strings and
/// rescanning from zero made every small datagram cost a copy and a scan of the whole buffered
/// partial, so a sender trickling bytes into a near-cap buffer amplified its own traffic into CPU.
/// </para>
/// <para>
/// Not thread-safe, and not meant to be: it is used from the receive loop only.
/// </para>
/// </summary>
public sealed class Log4JEventSplitter
{
    private const string StartTag = "<log4j:event";
    private const string EndTag = "</log4j:event>";

    /// <summary>
    /// Ceiling on an event still waiting for its closing tag. Generous next to the 65 000-byte
    /// default message size, but bounded: without it, a sender that streams anything *other* than
    /// log4j XML at the port would grow this buffer for as long as the app listens.
    /// </summary>
    public const int DefaultMaxBufferedChars = 1024 * 1024;

    private readonly int _maxBufferedChars;

    /// <summary>
    /// Kept across calls so a multi-byte character split across two datagrams still decodes —
    /// the same reason <see cref="LogWatcher"/> keeps one for its chunked file reads.
    /// </summary>
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();

    // Buffered text is _buffer[_start .. _start+_length). _scanFrom is where the next search for
    // the closing tag resumes (relative to _start); everything before it is known to hold no
    // closing tag. _startTagAt caches the opening tag's offset, -1 while none has been seen in the
    // current partial — the opening tag, once seen, cannot move, so it is searched for once.
    private char[] _buffer = [];
    private int _start;
    private int _length;
    private int _scanFrom;
    private int _startTagAt = -1;
    private int _startTagSearchedTo;

    public Log4JEventSplitter(int maxBufferedChars = DefaultMaxBufferedChars) =>
        _maxBufferedChars = maxBufferedChars;

    /// <summary>
    /// Bytes thrown away as unusable: a closing tag with nothing opening it (the head of a split
    /// payload was lost, which UDP allows), or a buffer that grew past
    /// <see cref="DefaultMaxBufferedChars"/> without ever closing an event.
    /// </summary>
    public long Discarded { get; private set; }

    /// <summary>True while a partially received event is still buffered.</summary>
    public bool HasPartial => _length > 0;

    /// <summary>Characters currently buffered, so the listener can cap the total across senders.</summary>
    public int BufferedChars => _length;

    /// <summary>Decodes and buffers one received payload.</summary>
    public void Append(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty) return;

        var max = _decoder.GetCharCount(payload, flush: false);
        if (max == 0) return;
        EnsureRoom(max);
        var count = _decoder.GetChars(payload, _buffer.AsSpan(_start + _length, max), flush: false);
        _length += count;
    }

    /// <summary>
    /// Makes room for <paramref name="more"/> chars at the end of the buffered text, compacting
    /// first and growing geometrically only when compaction is not enough.
    /// </summary>
    private void EnsureRoom(int more)
    {
        if (_start + _length + more <= _buffer.Length) return;

        if (_length + more <= _buffer.Length)
        {
            _buffer.AsSpan(_start, _length).CopyTo(_buffer);
            _start = 0;
            return;
        }

        var bigger = new char[Math.Max(_length + more, Math.Max(1024, _buffer.Length * 2))];
        _buffer.AsSpan(_start, _length).CopyTo(bigger);
        _buffer = bigger;
        _start = 0;
    }

    /// <summary>
    /// Takes the next complete event, or returns false when the buffer holds no closing tag yet.
    /// Garbage between events is dropped here rather than handed on, so a caller can loop on this
    /// until it returns false and be sure it has seen everything that arrived.
    /// </summary>
    public bool TryTake(out string eventXml)
    {
        while (true)
        {
            var text = _buffer.AsSpan(_start, _length);
            var found = text[_scanFrom..].IndexOf(EndTag, StringComparison.Ordinal);
            if (found < 0)
            {
                // Resume the next search where this one stopped, backing up only far enough that
                // a closing tag split across datagrams is still found whole.
                _scanFrom = Math.Max(_scanFrom, _length - (EndTag.Length - 1));

                // Nothing closed yet: either the rest is still on its way, or this is not an event
                // at all. Anything that cannot still turn into one goes now rather than sitting in
                // the buffer until the cap — that is what lets the listener report it as ignored
                // instead of looking idle.
                if (!CouldStillBecomeAnEvent(text) || _length > _maxBufferedChars)
                {
                    Discarded += _length;
                    Clear();
                }

                eventXml = "";
                return false;
            }

            var end = _scanFrom + found;
            var stop = end + EndTag.Length;
            if (_startTagAt < 0 && _startTagSearchedTo < end)
            {
                var from = Math.Max(0, _startTagSearchedTo - (StartTag.Length - 1));
                var foundStart = text[from..end].IndexOf(StartTag, StringComparison.Ordinal);
                if (foundStart >= 0) _startTagAt = from + foundStart;
            }

            var taken = _startTagAt >= 0 ? new string(text[_startTagAt..stop]) : null;

            // Everything up to the closing tag is consumed either way, including any preamble
            // before the opening tag (a stray BOM, or the tail of a dropped event).
            Discarded += taken is null ? stop : _startTagAt;
            Consume(stop);

            if (taken is not null)
            {
                eventXml = taken;
                return true;
            }
        }
    }

    /// <summary>Drops the first <paramref name="count"/> buffered chars and resets the search state.</summary>
    private void Consume(int count)
    {
        _start += count;
        _length -= count;
        _scanFrom = 0;
        _startTagAt = -1;
        _startTagSearchedTo = 0;
        if (_length == 0) _start = 0;
    }

    private void Clear()
    {
        _start = 0;
        _length = 0;
        _scanFrom = 0;
        _startTagAt = -1;
        _startTagSearchedTo = 0;
    }

    /// <summary>
    /// Whether what is buffered could still grow into an event: it already holds an opening tag, or
    /// it ends part-way through one (a datagram may be cut anywhere, including inside
    /// <c>&lt;log4j:event</c>).
    /// </summary>
    private bool CouldStillBecomeAnEvent(ReadOnlySpan<char> text)
    {
        if (_startTagAt >= 0) return true;

        // Searched incrementally like the closing tag: garbage ending in half an opening tag
        // stays buffered, and rescanning it whole on every datagram would be quadratic again.
        var from = Math.Max(0, _startTagSearchedTo - (StartTag.Length - 1));
        var found = text[from..].IndexOf(StartTag, StringComparison.Ordinal);
        _startTagSearchedTo = text.Length;
        if (found >= 0)
        {
            _startTagAt = from + found;
            return true;
        }

        var longestPrefix = Math.Min(text.Length, StartTag.Length - 1);
        for (var length = longestPrefix; length > 0; length--)
        {
            if (text[^length..].SequenceEqual(StartTag.AsSpan(0, length)))
                return true;
        }

        return false;
    }

    /// <summary>Forgets any partial event, e.g. when the listener is restarted.</summary>
    public void Reset()
    {
        Clear();
        _decoder.Reset();
    }
}
