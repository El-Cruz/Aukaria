using Aukaria.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Aukaria.Infrastructure.Services;

public sealed class AnalisisTelemetry : IAnalisisTelemetry
{
    private readonly ILogger<AnalisisTelemetry> _logger;

    public AnalisisTelemetry(ILogger<AnalisisTelemetry> logger)
    {
        _logger = logger;
    }

    public IDisposable BeginScope(Guid analisisId, Guid empresaId, string? tipoDocumento = null)
    {
        var state = new Dictionary<string, object>
        {
            ["AnalisisId"] = analisisId,
            ["EmpresaId"] = empresaId
        };
        if (!string.IsNullOrWhiteSpace(tipoDocumento))
        {
            state["TipoDocumento"] = tipoDocumento;
        }
        return _logger.BeginScope(state) ?? NoopDisposable.Instance;
    }

    public void LogStage(string etapa, long duracionMs, string detalle)
    {
        _logger.LogInformation("{Etapa} completada en {DuracionMs} ms ({Detalle}).", etapa, duracionMs, detalle);
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }
}
