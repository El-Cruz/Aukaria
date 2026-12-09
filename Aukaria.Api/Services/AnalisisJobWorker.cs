using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Exceptions;
using Aukaria.Application.Interfaces;
using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;

namespace Aukaria.Api.Services;

public sealed class AnalisisJobWorker : BackgroundService
{
    private const int MaxConcurrencia = 2;
    private const int MaxIntentos = 2;
    private static readonly TimeSpan UmbralHuerfano = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IAnalisisJobQueue _jobQueue;
    private readonly ILogger<AnalisisJobWorker> _logger;
    private readonly SemaphoreSlim _semaforoConcurrencia = new(MaxConcurrencia, MaxConcurrencia);

    public AnalisisJobWorker(
        IServiceScopeFactory scopeFactory,
        IAnalisisJobQueue jobQueue,
        ILogger<AnalisisJobWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _jobQueue = jobQueue;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecuperarJobsPendientesAsync(stoppingToken);

        var tareasEnVuelo = new List<Task>();
        try
        {
            await foreach (Guid jobId in _jobQueue.LeerTodosAsync(stoppingToken))
            {
                await _semaforoConcurrencia.WaitAsync(stoppingToken);

                Task tarea = ProcesarConSemaforoAsync(jobId, stoppingToken);
                lock (tareasEnVuelo)
                {
                    tareasEnVuelo.RemoveAll(t => t.IsCompleted);
                    tareasEnVuelo.Add(tarea);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Apagado ordenado del BackgroundService
        }

        Task[] pendientes;
        lock (tareasEnVuelo)
        {
            pendientes = [.. tareasEnVuelo];
        }

        if (pendientes.Length > 0)
        {
            await Task.WhenAll(pendientes);
        }
    }

    private async Task RecuperarJobsPendientesAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IAnalisisJobRepository>();
            List<AnalisisJob> pendientes = await repo.ObtenerJobsPendientesOHuerfanosAsync(UmbralHuerfano, ct);

            if (pendientes.Count > 0)
            {
                _logger.LogInformation("Recuperando {Cantidad} jobs pendientes o huérfanos en AnalisisJobWorker.", pendientes.Count);
                foreach (var job in pendientes)
                {
                    await _jobQueue.EncolarAsync(job.Id, ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Apagado durante arranque
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No fue posible recuperar jobs pendientes al iniciar AnalisisJobWorker.");
        }
    }

    private async Task ProcesarConSemaforoAsync(Guid jobId, CancellationToken stoppingToken)
    {
        try
        {
            await ProcesarJobAsync(jobId, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Cancelado por apagado del host
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error inesperado en el worker procesando el job {JobId}.", jobId);
        }
        finally
        {
            _semaforoConcurrencia.Release();
        }
    }

    private async Task ProcesarJobAsync(Guid jobId, CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var jobRepo = scope.ServiceProvider.GetRequiredService<IAnalisisJobRepository>();
        var analisisService = scope.ServiceProvider.GetRequiredService<IAnalisisPredialService>();

        AnalisisJob? job = await jobRepo.ObtenerPorIdInternoAsync(jobId, stoppingToken);
        if (job is null)
        {
            return;
        }

        if (job.Estado is EstadoAnalisisJob.Completed or EstadoAnalisisJob.Failed)
        {
            EliminarTemporalSeguro(job.RutaArchivoTemporal);
            return;
        }

        bool eliminarTemporalAlFinal = false;

        try
        {
            if (string.IsNullOrWhiteSpace(job.RutaArchivoTemporal) || !File.Exists(job.RutaArchivoTemporal))
            {
                eliminarTemporalAlFinal = true;
                await jobRepo.MarcarFallidoAsync(
                    job.Id,
                    "No se encontró el archivo PDF temporal para procesar el análisis.",
                    job.Intentos + 1,
                    reencolarComoPending: false,
                    stoppingToken);
                return;
            }

            await jobRepo.ActualizarProgresoAsync(job.Id, EstadoAnalisisJob.Processing, "ExtrayendoPDF", 15, stoppingToken);

            var solicitud = new SolicitudAnalisisRequestDto
            {
                MatriculaFMI = job.MatriculaFMI,
                Proposito = job.Proposito,
                TipoDocumento = job.TipoDocumento,
                EmpresaId = job.EmpresaId,
                UsuarioId = job.UsuarioId,
                Idioma = job.Idioma
            };

            int ultimoPorcentajeReportado = 15;
            string ultimaEtapaReportada = "ExtrayendoPDF";

            async Task ReportarProgresoJob(ProgresoAnalisisDto progreso)
            {
                string etapa = progreso.Etapa switch
                {
                    "extracting" => "ExtrayendoPDF",
                    "analyzing" => "AnalizandoIA",
                    "saving" => "GuardandoResultados",
                    "done" => "Completado",
                    _ => "AnalizandoIA"
                };

                int pct = etapa switch
                {
                    "ExtrayendoPDF" => 15,
                    "AnalizandoIA" => Math.Clamp(progreso.Porcentaje, 25, 85),
                    "GuardandoResultados" => 95,
                    "Completado" => 100,
                    _ => Math.Clamp(progreso.Porcentaje, 25, 85)
                };

                if (etapa != ultimaEtapaReportada || pct - ultimoPorcentajeReportado >= 10)
                {
                    ultimaEtapaReportada = etapa;
                    ultimoPorcentajeReportado = pct;
                    await jobRepo.ActualizarProgresoAsync(job.Id, EstadoAnalisisJob.Processing, etapa, pct, stoppingToken);
                }
            }

            await using var pdfStream = new FileStream(
                job.RutaArchivoTemporal,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true);

            AnalisisPredialResponseDto respuesta = await analisisService.ProcesarAnalisisCtlStreamingAsync(
                solicitud,
                pdfStream,
                ReportarProgresoJob,
                stoppingToken);

            await jobRepo.MarcarCompletadoAsync(job.Id, respuesta.Id, stoppingToken);
            eliminarTemporalAlFinal = true;
            _logger.LogInformation("Job {JobId} completado exitosamente (AnalisisPredialId={AnalisisPredialId}).", job.Id, respuesta.Id);
        }
        catch (Exception ex) when (ex is PdfInvalidoException or PdfEscaneadoNoSoportadoException)
        {
            eliminarTemporalAlFinal = true;
            await jobRepo.MarcarFallidoAsync(job.Id, ex.Message, job.Intentos + 1, reencolarComoPending: false, stoppingToken);
            _logger.LogWarning(ex, "Job {JobId} falló por documento inválido/escaneado.", job.Id);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            int nuevoIntento = job.Intentos + 1;
            bool reencolar = nuevoIntento < MaxIntentos;
            eliminarTemporalAlFinal = !reencolar;

            await jobRepo.MarcarFallidoAsync(job.Id, ex.Message, nuevoIntento, reencolarComoPending: reencolar, stoppingToken);
            _logger.LogError(ex, "Job {JobId} falló en intento {Intento}/{MaxIntentos}. Reencolar={Reencolar}.",
                job.Id, nuevoIntento, MaxIntentos, reencolar);

            if (reencolar)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                await _jobQueue.EncolarAsync(job.Id, stoppingToken);
            }
        }
        finally
        {
            if (eliminarTemporalAlFinal)
            {
                EliminarTemporalSeguro(job.RutaArchivoTemporal);
            }
        }
    }

    private static void EliminarTemporalSeguro(string? ruta)
    {
        if (string.IsNullOrWhiteSpace(ruta))
        {
            return;
        }

        try
        {
            if (File.Exists(ruta))
            {
                File.Delete(ruta);
            }
        }
        catch
        {
            // Ignora errores de limpieza
        }
    }

    public override void Dispose()
    {
        _semaforoConcurrencia.Dispose();
        base.Dispose();
    }
}
