namespace Aukaria.Application.Interfaces;

public interface IAnalisisJobQueue
{
    ValueTask EncolarAsync(Guid jobId, CancellationToken ct = default);
    IAsyncEnumerable<Guid> LeerTodosAsync(CancellationToken ct = default);
}
