using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>
/// Limits the size of an upload, and answers one that is too large with an error on its file, as the action does
/// for a file just over the limit (R-009-1). It takes the place of <c>[RequestSizeLimit]</c>, with which the
/// server closes the connection while the file is still being sent: the client then sees a network error and
/// not the answer. Here the rest of the body is read and thrown away first, so nothing over the limit is stored.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class KbUploadLimitAttribute(long maxRequestBytes) : Attribute, IAsyncResourceFilter
{
    public static readonly string TooLarge = $"The file is larger than {KbDocument.MaxFileBytes / (1024 * 1024)} MB.";

    /// <summary>After this, the answer is sent even if the client has not finished.</summary>
    private static readonly TimeSpan DiscardTime = TimeSpan.FromSeconds(30);

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var request = http.Request;
        var body = request.Body;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } serverLimit)
        {
            // The limit is applied below, where the rest of the body can still be read.
            serverLimit.MaxRequestBodySize = null;
        }

        var tooLarge = request.ContentLength > maxRequestBytes;
        if (!tooLarge)
        {
            // Also for a body without a length, sent in chunks.
            request.Body = new LimitedStream(body, maxRequestBytes);
            if (request.HasFormContentType)
            {
                try
                {
                    // Model binding uses the form read here.
                    await request.ReadFormAsync(http.RequestAborted);
                }
                catch (BodyTooLargeException)
                {
                    tooLarge = true;
                }
                catch (Exception error) when (error is InvalidDataException or IOException)
                {
                    // Malformed or cut short: model binding reports it.
                }
            }
        }

        if (!tooLarge)
        {
            await next();
            return;
        }

        await DiscardAsync(body, http.RequestAborted);
        var errors = new ModelStateDictionary();
        errors.AddModelError("file", TooLarge);
        var problem = http.RequestServices.GetRequiredService<ProblemDetailsFactory>()
            .CreateValidationProblemDetails(http, errors, StatusCodes.Status400BadRequest);
        context.Result = new BadRequestObjectResult(problem);
    }

    private static async Task DiscardAsync(Stream body, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(DiscardTime);
        try
        {
            await body.CopyToAsync(Stream.Null, limit.Token);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            // The client left or is too slow: the answer goes out as it can.
        }
    }

    private sealed class BodyTooLargeException : Exception;

    /// <summary>Fails when more than <paramref name="limit"/> bytes are read. The form reader only reads.</summary>
    private sealed class LimitedStream(Stream inner, long limit) : Stream
    {
        private long _read;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await inner.ReadAsync(buffer, cancellationToken);
            _read += count;
            return _read <= limit ? count : throw new BodyTooLargeException();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
