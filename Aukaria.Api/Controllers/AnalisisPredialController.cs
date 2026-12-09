using System.Security.Claims;
using Aukaria.Api.Auth;
using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Exceptions;
using Aukaria.Application.Interfaces;
using Aukaria.Domain.Enums;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text;
using System.Text.Json;

namespace Aukaria.Api.Controllers;

[ApiController]
[Route("api/AnalisisPredial")]
[Authorize(AuthenticationSchemes = $"{AukariaAuthExtensions.SessionScheme},{JwtBearerDefaults.AuthenticationScheme}")]
public sealed class AnalisisPredialController : ControllerBase
{
    private static readonly JsonSerializerOptions SseJsonOptions = new()
    {
        PropertyNamingPolicy = null
    };

    private readonly IAnalisisPredialService _analisisService;
    private readonly IAnalisisJobService _jobService;
    private readonly ILogger<AnalisisPredialController> _logger;

    public AnalisisPredialController(
        IAnalisisPredialService analisisService,
        IAnalisisJobService jobService,
        ILogger<AnalisisPredialController> logger)
    {
        _analisisService = analisisService;
        _jobService = jobService;
        _logger = logger;
    }

    [HttpPost("pre-analisis")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(20_971_520)]
    public async Task<IActionResult> PreAnalizar(
        IFormFile archivoPdf,
        [FromForm] Guid empresaId,
        CancellationToken cancellationToken = default)
    {
        if (archivoPdf is null || archivoPdf.Length == 0)
        {
            return BadRequest("Debe adjuntar un archivo PDF válido.");
        }

        if (!Path.GetExtension(archivoPdf.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("El archivo debe estar en formato PDF.");
        }

        Guid? empresaIdToken = ObtenerEmpresaIdAutenticado();
        if (empresaIdToken is null)
        {
            return Unauthorized("Identificador de empresa no válido en el token.");
        }

        using var stream = archivoPdf.OpenReadStream();
        try
        {
            var resultado = await _analisisService.PreAnalizarFmiAsync(stream, empresaIdToken.Value, cancellationToken);
            return Ok(resultado);
        }
        catch (PdfEscaneadoNoSoportadoException ex)
        {
            return UnprocessableEntity(new { mensaje = ex.Message });
        }
        catch (PdfInvalidoException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPost("procesar")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(20_971_520)]
    public async Task<IActionResult> ProcesarAnalisis(
        IFormFile archivoPdf,
        [FromForm] string? matriculaFmi,
        [FromForm] PropositoAnalisis proposito,
        [FromForm] TipoDocumentoJuridico tipoDocumento,
        [FromForm] Guid empresaId,
        [FromForm] Guid usuarioId,
        [FromForm] string? idioma = "es",
        CancellationToken cancellationToken = default)
    {
        if (archivoPdf is null || archivoPdf.Length == 0)
        {
            return BadRequest("Debe adjuntar un archivo PDF válido.");
        }

        if (!Path.GetExtension(archivoPdf.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("El archivo debe estar en formato PDF.");
        }

        var contexto = ObtenerContextoAutenticado();
        if (contexto is null)
        {
            return Unauthorized("Token inválido: faltan claims de empresa o usuario.");
        }

        var (empresaReal, usuarioReal) = contexto.Value;

        var solicitud = new SolicitudAnalisisRequestDto
        {
            MatriculaFMI = matriculaFmi ?? string.Empty,
            Proposito = proposito,
            TipoDocumento = tipoDocumento,
            EmpresaId = empresaReal,
            UsuarioId = usuarioReal,
            Idioma = idioma ?? "es"
        };

        using var stream = archivoPdf.OpenReadStream();
        try
        {
            var resultado = await _analisisService.ProcesarAnalisisCtlAsync(solicitud, stream, cancellationToken);
            return Ok(resultado);
        }
        catch (PdfEscaneadoNoSoportadoException ex)
        {
            return UnprocessableEntity(new { mensaje = ex.Message });
        }
        catch (PdfInvalidoException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPost("jobs")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(20_971_520)]
    public async Task<IActionResult> EncolarAnalisis(
        IFormFile archivoPdf,
        [FromForm] string? matriculaFmi,
        [FromForm] PropositoAnalisis proposito = PropositoAnalisis.CompraVenta,
        [FromForm] TipoDocumentoJuridico tipoDocumento = TipoDocumentoJuridico.CTL,
        [FromForm] string? idioma = "es",
        CancellationToken cancellationToken = default)
    {
        if (archivoPdf is null || archivoPdf.Length == 0)
        {
            return BadRequest("Debe adjuntar un archivo PDF válido.");
        }

        if (!Path.GetExtension(archivoPdf.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("El archivo debe estar en formato PDF.");
        }

        var contexto = ObtenerContextoAutenticado();
        if (contexto is null)
        {
            return Unauthorized("Token inválido: faltan claims de empresa o usuario.");
        }

        var (empresaReal, usuarioReal) = contexto.Value;
        var solicitud = new SolicitudAnalisisRequestDto
        {
            MatriculaFMI = matriculaFmi ?? string.Empty,
            Proposito = proposito,
            TipoDocumento = tipoDocumento,
            EmpresaId = empresaReal,
            UsuarioId = usuarioReal,
            Idioma = idioma ?? "es"
        };

        using var stream = archivoPdf.OpenReadStream();
        try
        {
            var (job, _) = await _jobService.EncolarAnalisisAsync(solicitud, archivoPdf.FileName, stream, cancellationToken);
            var payload = new
            {
                jobId = job.JobId,
                estado = job.Estado.ToString(),
                etapaActual = job.EtapaActual,
                progreso = job.PorcentajeProgreso,
                analisisPredialId = job.AnalisisPredialId,
                esDuplicado = job.EsDuplicado
            };

            if (job.Estado == EstadoAnalisisJob.Completed)
            {
                return Ok(payload);
            }

            return Accepted(payload);
        }
        catch (PdfInvalidoException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpGet("jobs/{jobId:guid}")]
    public async Task<IActionResult> ObtenerEstadoJob(Guid jobId, CancellationToken cancellationToken = default)
    {
        Guid? empresaIdToken = ObtenerEmpresaIdAutenticado();
        if (empresaIdToken is null)
        {
            return Unauthorized("Identificador de empresa no válido en el token.");
        }

        AnalisisJobResponseDto? job = await _jobService.ObtenerEstadoAsync(jobId, empresaIdToken.Value, cancellationToken);
        if (job is null)
        {
            return NotFound("El trabajo de análisis especificado no fue encontrado.");
        }

        return Ok(job);
    }

    [HttpGet("jobs/{jobId:guid}/stream")]
    public async Task StreamEstadoJob(Guid jobId, CancellationToken cancellationToken = default)
    {
        Guid? empresaIdToken = ObtenerEmpresaIdAutenticado();
        if (empresaIdToken is null)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        AnalisisJobResponseDto? job = await _jobService.ObtenerEstadoAsync(jobId, empresaIdToken.Value, cancellationToken);
        if (job is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        Response.StatusCode = 200;
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        using var sseLock = new SemaphoreSlim(1, 1);
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task heartbeatTask = EjecutarHeartbeatSseAsync(sseLock, TimeSpan.FromSeconds(10), heartbeatCts.Token);

        try
        {
            EstadoAnalisisJob? ultimoEstado = null;
            string? ultimaEtapa = null;
            int ultimoProgreso = -1;

            while (!cancellationToken.IsCancellationRequested)
            {
                if (job is null)
                {
                    await EnviarErrorAsync("El trabajo de análisis dejó de estar disponible.", sseLock);
                    return;
                }

                if (job.Estado != ultimoEstado || job.EtapaActual != ultimaEtapa || job.PorcentajeProgreso != ultimoProgreso)
                {
                    ultimoEstado = job.Estado;
                    ultimaEtapa = job.EtapaActual;
                    ultimoProgreso = job.PorcentajeProgreso;

                    await EnviarEventoAsync("progreso", new ProgresoAnalisisDto
                    {
                        Etapa = job.EtapaActual,
                        Porcentaje = job.PorcentajeProgreso,
                        Mensaje = job.EtapaActual
                    }, sseLock);
                }

                if (job.Estado == EstadoAnalisisJob.Completed)
                {
                    if (job.AnalisisPredialId is Guid analisisId)
                    {
                        AnalisisPredialResponseDto? detalle = await _analisisService.ObtenerDetallePorIdAsync(
                            analisisId, empresaIdToken.Value, cancellationToken, ObtenerUsuarioIdAutenticado());
                        if (detalle is not null)
                        {
                            await EnviarEventoAsync("resultado", detalle, sseLock);
                            return;
                        }
                    }

                    await EnviarErrorAsync("El trabajo finalizó pero no se encontró el dictamen generado.", sseLock);
                    return;
                }

                if (job.Estado == EstadoAnalisisJob.Failed)
                {
                    await EnviarErrorAsync(job.ErrorMensaje ?? "El análisis predial falló durante el procesamiento.", sseLock);
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                job = await _jobService.ObtenerEstadoAsync(jobId, empresaIdToken.Value, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Cliente desconectado; puede reconectar al mismo jobId
        }
        finally
        {
            await heartbeatCts.CancelAsync();
            try
            {
                await heartbeatTask;
            }
            catch (OperationCanceledException)
            {
                // Finalización esperada del heartbeat
            }
        }
    }

    [HttpPost("procesar-sse")]
    [Obsolete("Usar POST /api/AnalisisPredial/jobs y GET /api/AnalisisPredial/jobs/{jobId}/stream.")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(20_971_520)]
    public async Task ProcesarAnalisisStreaming(
        IFormFile archivoPdf,
        [FromForm] string? matriculaFmi,
        [FromForm] PropositoAnalisis proposito,
        [FromForm] TipoDocumentoJuridico tipoDocumento,
        [FromForm] Guid empresaId,
        [FromForm] Guid usuarioId,
        [FromForm] string? idioma = "es",
        CancellationToken cancellationToken = default)
    {
        var contexto = ObtenerContextoAutenticado();
        if (contexto is null)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        Response.StatusCode = 200;
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        if (archivoPdf is null || archivoPdf.Length == 0)
        {
            await EnviarErrorAsync("Debe adjuntar un archivo PDF válido.");
            return;
        }

        if (!Path.GetExtension(archivoPdf.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            await EnviarErrorAsync("El archivo debe estar en formato PDF.");
            return;
        }

        var (empresaReal, usuarioReal) = contexto.Value;

        var solicitud = new SolicitudAnalisisRequestDto
        {
            MatriculaFMI = matriculaFmi ?? string.Empty,
            Proposito = proposito,
            TipoDocumento = tipoDocumento,
            EmpresaId = empresaReal,
            UsuarioId = usuarioReal,
            Idioma = idioma ?? "es"
        };

        using var stream = archivoPdf.OpenReadStream();
        using var sseLock = new SemaphoreSlim(1, 1);
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task heartbeatTask = EjecutarHeartbeatSseAsync(sseLock, TimeSpan.FromSeconds(12), heartbeatCts.Token);

        try
        {
            var resultado = await _analisisService.ProcesarAnalisisCtlStreamingAsync(
                solicitud,
                stream,
                progreso => EnviarEventoAsync("progreso", progreso, sseLock),
                cancellationToken);

            await EnviarEventoAsync("resultado", resultado, sseLock);
        }
        catch (PdfEscaneadoNoSoportadoException ex)
        {
            await EnviarErrorAsync(ex.Message, sseLock);
        }
        catch (PdfInvalidoException ex)
        {
            await EnviarErrorAsync(ex.Message, sseLock);
        }
        catch (OperationCanceledException)
        {
            await EnviarErrorAsync("La solicitud fue cancelada por el cliente.", sseLock);
        }
        catch (Exception ex)
        {
            await EnviarErrorAsync(ex.Message, sseLock);
        }
        finally
        {
            await heartbeatCts.CancelAsync();
            try
            {
                await heartbeatTask;
            }
            catch (OperationCanceledException)
            {
                // Finalización esperada del heartbeat
            }
        }
    }

    private async Task EjecutarHeartbeatSseAsync(SemaphoreSlim sseLock, TimeSpan intervalo, CancellationToken token)
    {
        byte[] pingBytes = Encoding.UTF8.GetBytes(": ping\n\n");
        using var timer = new PeriodicTimer(intervalo);
        while (await timer.WaitForNextTickAsync(token))
        {
            await sseLock.WaitAsync(token);
            try
            {
                await Response.Body.WriteAsync(pingBytes, token);
                await Response.Body.FlushAsync(token);
            }
            finally
            {
                sseLock.Release();
            }
        }
    }

    private async Task EnviarEventoAsync(string evento, object data, SemaphoreSlim? sseLock = null)
    {
        byte[] bytes = ConstruirBloqueSse(evento, data);
        if (sseLock is null)
        {
            await Response.Body.WriteAsync(bytes);
            await Response.Body.FlushAsync();
            return;
        }

        await sseLock.WaitAsync();
        try
        {
            await Response.Body.WriteAsync(bytes);
            await Response.Body.FlushAsync();
        }
        finally
        {
            sseLock.Release();
        }
    }

    private static byte[] ConstruirBloqueSse(string evento, object data)
    {
        string json = JsonSerializer.Serialize(data, SseJsonOptions);
        string bloque = $"event: {evento}\ndata: {json}\n\n";
        return Encoding.UTF8.GetBytes(bloque);
    }

    private async Task EnviarErrorAsync(string detalle, SemaphoreSlim? sseLock = null)
    {
        await EnviarEventoAsync("error", new { detalle }, sseLock);
    }

    [HttpGet("historial")]
    public async Task<IActionResult> ObtenerHistorial(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        Guid? usuarioId = ObtenerUsuarioIdAutenticado();
        if (usuarioId is null)
        {
            return Unauthorized("Identificador de usuario no válido en el token.");
        }

        var historial = await _analisisService.ObtenerHistorialAsync(usuarioId.Value, page, pageSize, cancellationToken);
        return Ok(historial);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> ObtenerPorId(Guid id, CancellationToken cancellationToken = default)
    {
        Guid? empresaIdToken = ObtenerEmpresaIdAutenticado();
        if (empresaIdToken is null)
        {
            return Unauthorized("Identificador de empresa no válido en el token.");
        }

        AnalisisPredialResponseDto? detalle = await _analisisService.ObtenerDetallePorIdAsync(
            id, empresaIdToken.Value, cancellationToken, ObtenerUsuarioIdAutenticado());
        if (detalle is null)
        {
            return NotFound("El análisis predial especificado no fue encontrado.");
        }

        return Ok(detalle);
    }

    [HttpGet("descargar-word/{id:guid}")]
    public async Task<IActionResult> DescargarReporteWord(Guid id, CancellationToken cancellationToken = default)
    {
        Guid? empresaIdToken = ObtenerEmpresaIdAutenticado();
        if (empresaIdToken is null)
        {
            return Unauthorized("Identificador de empresa no válido en el token.");
        }

        try
        {
            ReporteWordDto reporte = await _analisisService.DescargarReporteWordAsync(
                id, empresaIdToken.Value, cancellationToken, ObtenerUsuarioIdAutenticado());
            return File(
                reporte.Archivo,
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                reporte.NombreArchivo);
        }
        catch (KeyNotFoundException)
        {
            return NotFound("El análisis predial especificado no fue encontrado.");
        }
    }

    [HttpGet("descargar-anexo-tracto/{id:guid}")]
    public async Task<IActionResult> DescargarAnexoTracto(Guid id, CancellationToken cancellationToken = default)
    {
        Guid? empresaIdToken = ObtenerEmpresaIdAutenticado();
        if (empresaIdToken is null)
        {
            return Unauthorized("Identificador de empresa no válido en el token.");
        }

        try
        {
            ReporteWordDto reporte = await _analisisService.DescargarAnexoTractoWordAsync(
                id, empresaIdToken.Value, cancellationToken, ObtenerUsuarioIdAutenticado());
            return File(
                reporte.Archivo,
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                reporte.NombreArchivo);
        }
        catch (KeyNotFoundException)
        {
            return NotFound("El análisis predial especificado no fue encontrado.");
        }
    }

    [HttpPost("envia-word/{id:guid}")]
    public async Task<IActionResult> EnviarReporteWord(
        Guid id,
        [FromQuery] string? correo = null,
        CancellationToken cancellationToken = default)
    {
        Guid? empresaIdToken = ObtenerEmpresaIdAutenticado();
        if (empresaIdToken is null)
        {
            return Unauthorized("Identificador de empresa no válido en el token.");
        }

        string? email = !string.IsNullOrWhiteSpace(correo)
            ? correo.Trim()
            : (User.FindFirstValue(ClaimTypes.Email) ?? User.FindFirstValue("email"));

        _logger.LogInformation("Recibida solicitud de envío de reporte por correo. AnalisisId={AnalisisId}, Email={Email}", id, email);
        if (string.IsNullOrWhiteSpace(email))
        {
            return BadRequest(new { mensaje = "Debes ingresar tu correo o iniciar sesión para recibir el informe." });
        }

        try
        {
            await _analisisService.EnviarReportePorCorreoAsync(
                id, empresaIdToken.Value, email, cancellationToken, ObtenerUsuarioIdAutenticado());
            return Ok(new { mensaje = $"Reporte enviado a {email}." });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { mensaje = "El análisis predial especificado no fue encontrado." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { mensaje = ex.Message });
        }
    }

    private (Guid empresaId, Guid usuarioId)? ObtenerContextoAutenticado()
    {
        Guid? empresaId = ObtenerEmpresaIdAutenticado();
        Guid? usuarioId = ObtenerUsuarioIdAutenticado();
        if (empresaId is null || usuarioId is null)
        {
            return null;
        }
        return (empresaId.Value, usuarioId.Value);
    }

    private Guid? ObtenerEmpresaIdAutenticado()
    {
        string? empresaClaim = User.FindFirstValue(AukariaAuthExtensions.ClaimEmpresaId);
        return Guid.TryParse(empresaClaim, out Guid id) ? id : null;
    }

    private Guid? ObtenerUsuarioIdAutenticado()
    {
        string? sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
                      ?? User.FindFirstValue("sub");
        return Guid.TryParse(sub, out Guid id) ? id : null;
    }
}