using System.Buffers;
using System.Text;

namespace LogAnalyzer.Services;

/// <summary>
/// Byte ceilings for data that arrives from somewhere untrusted: an HTTP response, an upload, a ZIP
/// entry. Every cap here fails loudly with <see cref="InvalidDataException"/> instead of truncating,
/// because silently shortened data is worse than an error the user can act on.
/// </summary>
internal static class ByteCaps
{
    /// <summary>
    /// Reads a whole HTTP body as UTF-8 text, refusing it once it passes <paramref name="maxBytes"/>.
    /// The declared <c>Content-Length</c> is checked first so an oversized body is refused before a
    /// single byte of it is buffered, but the running count is what is trusted: a server can lie
    /// about the length or send the body chunked.
    /// </summary>
    /// <exception cref="InvalidDataException">The body is larger than <paramref name="maxBytes"/>.</exception>
    public static async Task<string> ReadStringCappedAsync(
        HttpContent content, long maxBytes, string what, CancellationToken ct)
    {
        if (content.Headers.ContentLength is { } declared && declared > maxBytes)
            throw TooLarge(what, maxBytes);

        await using var source = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var capped = new CappedReadStream(source, maxBytes, what);
        using var buffer = new MemoryStream();
        await capped.CopyToAsync(buffer, ct).ConfigureAwait(false);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// Reads at most <paramref name="maxBytes"/> of a body for an error message. Unlike
    /// <see cref="ReadStringCappedAsync"/> this one truncates on purpose: the text only decorates a
    /// failure that is already being reported, and the failure must not itself fail — or allocate
    /// without bound — because the error page was huge.
    /// </summary>
    public static async Task<string> ReadSnippetAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var source = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[maxBytes];
        var read = 0;
        while (read < maxBytes)
        {
            var n = await source.ReadAsync(buffer.AsMemory(read, maxBytes - read), ct).ConfigureAwait(false);
            if (n == 0) break;
            read += n;
        }

        return Encoding.UTF8.GetString(buffer, 0, read);
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/>, aborting as soon as more
    /// than <paramref name="maxBytes"/> have arrived. Returns the bytes copied. Whatever was already
    /// written stays written; deleting the partial result is the caller's job, as with any failed copy.
    /// </summary>
    /// <exception cref="InvalidDataException">The source is larger than <paramref name="maxBytes"/>.</exception>
    public static async Task<long> CopyCappedAsync(
        Stream source, Stream destination, long maxBytes, string what, CancellationToken ct,
        Action<long>? onProgress = null)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maxBytes) throw TooLarge(what, maxBytes);
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                onProgress?.Invoke(total);
            }

            return total;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>The error every cap in this file raises, worded once so all of them read the same.</summary>
    public static InvalidDataException TooLarge(string what, long maxBytes) =>
        new($"{what} is larger than the {LoadEstimate.FormatBytes(maxBytes)} limit and was refused.");
}

/// <summary>
/// A read-only wrapper that counts the bytes passing through and refuses the read that takes the
/// total past a ceiling. Used where the consumer drives the reading (a JSON parser, an SDK) and the
/// cap therefore has to live in the stream itself.
/// </summary>
internal sealed class CappedReadStream(Stream inner, long maxBytes, string what,
                                       Action<long>? onBytes = null) : Stream
{
    private long _read;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = inner.Read(buffer, offset, count);
        Count(read);
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Count(read);
        return read;
    }

    private void Count(int read)
    {
        if (read <= 0) return;
        _read += read;
        onBytes?.Invoke(read);
        if (_read > maxBytes) throw ByteCaps.TooLarge(what, maxBytes);
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// A write-only wrapper that refuses the write that takes the total past a ceiling, for producers
/// that write to a stream they are handed (a converter, an exporter) rather than being copied from.
/// </summary>
internal sealed class CappedWriteStream(Stream inner, long maxBytes, string what) : Stream
{
    private long _written;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() => inner.Flush();

    public override void Write(byte[] buffer, int offset, int count)
    {
        Count(count);
        inner.Write(buffer, offset, count);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Count(buffer.Length);
        await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    private void Count(int count)
    {
        _written += count;
        if (_written > maxBytes) throw ByteCaps.TooLarge(what, maxBytes);
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Caps every response body that flows through it, for HTTP clients whose reading is done by a
/// vendor SDK: the SDK gets a stream that refuses to hand over more than the ceiling, so a provider
/// (or a gateway in front of it) cannot make the app buffer an unbounded answer.
/// </summary>
internal sealed class CappedResponseHandler(long maxBytes, string what, HttpMessageHandler inner)
    : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Content is null) return response;

        if (response.Content.Headers.ContentLength is { } declared && declared > maxBytes)
        {
            response.Dispose();
            throw ByteCaps.TooLarge(what, maxBytes);
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var capped = new StreamContent(new CappedReadStream(stream, maxBytes, what));
        foreach (var header in response.Content.Headers)
        {
            // The length is deliberately not copied: the capped stream cannot promise it, and a
            // declared length past the cap must not invite the reader to pre-allocate for it.
            if (!header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                capped.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        response.Content = capped;
        return response;
    }
}
