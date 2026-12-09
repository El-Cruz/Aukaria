using System.Threading.Channels;
using Aukaria.Application.Interfaces;

namespace Aukaria.Infrastructure.Services;

public sealed class AnalisisJobQueue : IAnalisisJobQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions
    {
        SingleReader = false,
        SingleWriter = false
    });

    public ValueTask EncolarAsync(Guid jobId, CancellationToken ct = default)
    {
        return _channel.Writer.WriteAsync(jobId, ct);
    }

    public IAsyncEnumerable<Guid> LeerTodosAsync(CancellationToken ct = default)
    {
        return _channel.Reader.ReadAllAsync(ct);
    }
}
