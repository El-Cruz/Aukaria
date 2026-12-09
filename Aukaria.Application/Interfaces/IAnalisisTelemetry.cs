namespace Aukaria.Application.Interfaces;

public interface IAnalisisTelemetry
{
    IDisposable BeginScope(Guid analisisId, Guid empresaId, string? tipoDocumento = null);
    void LogStage(string etapa, long duracionMs, string detalle);
}
