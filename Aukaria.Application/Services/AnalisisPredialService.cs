using System.Diagnostics;
using System.Text.Json;
using Aukaria.Application.DTOs;
using Aukaria.Application.DTOs.JsonSchema;
using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Interfaces;
using Aukaria.Application.Mappers;
using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;
using Aukaria.Domain.Models;

namespace Aukaria.Application.Services;

public sealed class AnalisisPredialService : IAnalisisPredialService
{
    private readonly IAnalisisPredialRepository _repository;
    private readonly IPdfExtractorService _pdfExtractorService;
    private readonly IClaudeApiService _claudeApiService;
    private readonly IDocumentClassifierService _documentClassifierService;
    private readonly IDiagnosticoWordGeneratorService _diagnosticoWordGeneratorService;
    private readonly IEmailService _emailService;
    private readonly IAnalisisTelemetry _telemetry;

    public AnalisisPredialService(
        IAnalisisPredialRepository repository,
        IPdfExtractorService pdfExtractorService,
        IClaudeApiService claudeApiService,
        IDocumentClassifierService documentClassifierService,
        IDiagnosticoWordGeneratorService diagnosticoWordGeneratorService,
        IEmailService emailService,
        IAnalisisTelemetry? telemetry = null)
    {
        _repository = repository;
        _pdfExtractorService = pdfExtractorService;
        _claudeApiService = claudeApiService;
        _documentClassifierService = documentClassifierService;
        _diagnosticoWordGeneratorService = diagnosticoWordGeneratorService;
        _emailService = emailService;
        _telemetry = telemetry ?? NullAnalisisTelemetry.Instance;
    }

    private sealed class NullAnalisisTelemetry : IAnalisisTelemetry
    {
        public static readonly NullAnalisisTelemetry Instance = new();
        public IDisposable BeginScope(Guid analisisId, Guid empresaId, string? tipoDocumento = null) => NoopScope.Instance;
        public void LogStage(string etapa, long duracionMs, string detalle) { }
        private sealed class NoopScope : IDisposable
        {
            public static readonly NoopScope Instance = new();
            public void Dispose() { }
        }
    }

    public async Task<PreAnalisisFmiResponseDto> PreAnalizarFmiAsync(
        Stream pdfStream,
        Guid empresaId,
        CancellationToken cancellationToken = default)
    {
        ExtraccionPreAnalisisDto extraccion = await _pdfExtractorService.ExtraerPreAnalisisAsync(pdfStream, cancellationToken);
        string fmiNormalizado = FolioTextoHelper.NormalizarFmi(extraccion.MatriculaFMI);
        extraccion.MatriculaFMI = fmiNormalizado;
        ClasificacionDocumentoDto clasificacion = _documentClassifierService.Clasificar(extraccion.TextoExtraido);

        List<AnalisisPredial> vigentes = string.IsNullOrWhiteSpace(fmiNormalizado)
            ? new List<AnalisisPredial>()
            : await _repository.ListarVigentesPorFmiAsync(fmiNormalizado, empresaId, cancellationToken);

        AnalisisPredial? analisisPrevio = vigentes.FirstOrDefault();

        string accionSugerida = "Nuevo";
        if (vigentes.Count > 0)
        {
            if (extraccion.FechaExpedicionCertificado.HasValue && analisisPrevio?.FechaExpedicionCertificado.HasValue == true)
            {
                if (extraccion.FechaExpedicionCertificado.Value == analisisPrevio.FechaExpedicionCertificado.Value)
                    accionSugerida = "MismaFecha";
                else if (extraccion.FechaExpedicionCertificado.Value > analisisPrevio.FechaExpedicionCertificado.Value)
                    accionSugerida = "Actualizacion";
                else
                    accionSugerida = "VersionAntigua";
            }
            else
            {
                accionSugerida = "Actualizacion";
            }
        }

        return new PreAnalisisFmiResponseDto
        {
            MatriculaFMI = extraccion.MatriculaFMI,
            ExistePrevio = analisisPrevio is not null,
            FechaUltimoAnalisis = analisisPrevio?.FechaAnalisis,
            AnalisisIdPrevio = analisisPrevio?.Id,
            ClasificacionDocumento = clasificacion,
            CedulaCatastral = extraccion.CedulaCatastral,
            Nupre = extraccion.Nupre,
            Orip = extraccion.Orip,
            NombrePredio = extraccion.NombrePredio,
            Municipio = extraccion.Municipio,
            FechaExpedicionCertificado = extraccion.FechaExpedicionCertificado,
            FechaExpedicionPrevio = analisisPrevio?.FechaExpedicionCertificado,
            AccionSugerida = accionSugerida,
            CantidadVigentes = vigentes.Count
        };
    }

    public async Task<AnalisisPredialResponseDto> ProcesarAnalisisCtlAsync(
        SolicitudAnalisisRequestDto solicitud,
        Stream pdfStream,
        CancellationToken cancellationToken = default)
    {
        Guid analisisId = Guid.NewGuid();
        using var scope = _telemetry.BeginScope(analisisId, solicitud.EmpresaId, solicitud.TipoDocumento.ToString());

        string idioma = ComparadorAnalisisService.NormalizarIdioma(solicitud.Idioma);

        byte[] pdfBytes = await LeerBytesPdfAsync(pdfStream, cancellationToken);
        using var msExtraccion = new MemoryStream(pdfBytes, writable: false);

        var swExtraccion = Stopwatch.StartNew();
        string textoCtl = await _pdfExtractorService.ExtraerTextoCompletoAsync(msExtraccion, cancellationToken);
        swExtraccion.Stop();
        _telemetry.LogStage("Etapa 1 (Extracción PDF)", swExtraccion.ElapsedMilliseconds, $"longitud texto: {textoCtl.Length} chars");

        var swClaude = Stopwatch.StartNew();
        ClaudeAnalisisResultadoDto resultadoClaude;
        if (FolioTextoHelper.EsTextoIlegible(textoCtl))
        {
            _telemetry.LogStage("Etapa 1b (Fallback PDF nativo)", 0, "Texto ilegible por fuente sin mapeo Unicode; usando lectura visual nativa.");
            resultadoClaude = await _claudeApiService.AnalizarPdfNativoAsync(
                pdfBytes,
                solicitud.Proposito,
                solicitud.TipoDocumento,
                null,
                idioma,
                cancellationToken);
        }
        else
        {
            resultadoClaude = await _claudeApiService.AnalizarDocumentoAsync(
                textoCtl,
                solicitud.Proposito,
                solicitud.TipoDocumento,
                idioma,
                cancellationToken);
        }
        swClaude.Stop();
        _telemetry.LogStage("Etapa 2 (Llamada Claude)", swClaude.ElapsedMilliseconds, $"tokens totales: {resultadoClaude.TotalTokens}");

        var swPersistencia = Stopwatch.StartNew();
        AnalisisPredialResponseDto respuesta = await PersistirYConstruirRespuestaAsync(
            solicitud, resultadoClaude.Resultado, resultadoClaude.TotalTokens, cancellationToken, analisisId);
        swPersistencia.Stop();
        _telemetry.LogStage("Etapa 3 (Mapeo y persistencia)", swPersistencia.ElapsedMilliseconds, $"FMI: {respuesta.MatriculaFMI}");

        return respuesta;
    }

    public async Task<AnalisisPredialResponseDto> ProcesarAnalisisCtlStreamingAsync(
        SolicitudAnalisisRequestDto solicitud,
        Stream pdfStream,
        Func<ProgresoAnalisisDto, Task> onProgreso,
        CancellationToken cancellationToken = default)
    {
        Guid analisisId = Guid.NewGuid();
        using var scope = _telemetry.BeginScope(analisisId, solicitud.EmpresaId, solicitud.TipoDocumento.ToString());

        string idioma = ComparadorAnalisisService.NormalizarIdioma(solicitud.Idioma);
        bool en = idioma == "en";

        await onProgreso(new ProgresoAnalisisDto
        {
            Etapa = "extracting",
            Porcentaje = 1,
            Mensaje = en ? "Extracting text from document..." : "Extrayendo texto del documento..."
        });

        byte[] pdfBytes = await LeerBytesPdfAsync(pdfStream, cancellationToken);
        using var msExtraccion = new MemoryStream(pdfBytes, writable: false);

        var swExtraccion = Stopwatch.StartNew();
        string textoCtl = await _pdfExtractorService.ExtraerTextoCompletoAsync(msExtraccion, cancellationToken);
        swExtraccion.Stop();
        _telemetry.LogStage("Etapa 1 (Extracción PDF streaming)", swExtraccion.ElapsedMilliseconds, $"longitud texto: {textoCtl.Length} chars");

        int ultimoProgreso = -1;

        async Task ReportarProgresoClaude(ProgresoAnalisisDto progreso)
        {
            progreso.Porcentaje = Math.Clamp(progreso.Porcentaje, 25, 90);
            if (progreso.Porcentaje > ultimoProgreso)
            {
                ultimoProgreso = progreso.Porcentaje;
                await onProgreso(progreso);
            }
        }

        var swClaude = Stopwatch.StartNew();
        ClaudeAnalisisResultadoDto resultadoClaude;
        if (FolioTextoHelper.EsTextoIlegible(textoCtl))
        {
            _telemetry.LogStage("Etapa 1b (Fallback PDF nativo streaming)", 0, "Texto ilegible por fuente sin mapeo Unicode; usando lectura visual nativa.");
            resultadoClaude = await _claudeApiService.AnalizarPdfNativoAsync(
                pdfBytes,
                solicitud.Proposito,
                solicitud.TipoDocumento,
                ReportarProgresoClaude,
                idioma,
                cancellationToken);
        }
        else
        {
            resultadoClaude = await _claudeApiService.AnalizarDocumentoStreamingAsync(
                textoCtl,
                solicitud.Proposito,
                solicitud.TipoDocumento,
                ReportarProgresoClaude,
                idioma,
                cancellationToken);
        }
        swClaude.Stop();
        _telemetry.LogStage("Etapa 2 (Llamada Claude streaming)", swClaude.ElapsedMilliseconds, $"tokens totales: {resultadoClaude.TotalTokens}");

        await onProgreso(new ProgresoAnalisisDto
        {
            Etapa = "saving",
            Porcentaje = 95,
            Mensaje = en ? "Saving analysis..." : "Guardando el análisis..."
        });

        var swPersistencia = Stopwatch.StartNew();
        AnalisisPredialResponseDto respuesta = await PersistirYConstruirRespuestaAsync(
            solicitud,
            resultadoClaude.Resultado,
            resultadoClaude.TotalTokens,
            cancellationToken,
            analisisId);
        swPersistencia.Stop();
        _telemetry.LogStage("Etapa 3 (Mapeo y persistencia streaming)", swPersistencia.ElapsedMilliseconds, $"FMI: {respuesta.MatriculaFMI}");

        await onProgreso(new ProgresoAnalisisDto
        {
            Etapa = "done",
            Porcentaje = 100,
            Mensaje = en ? "Analysis completed." : "Análisis completado."
        });

        return respuesta;
    }

    private async Task<AnalisisPredialResponseDto> PersistirYConstruirRespuestaAsync(
        SolicitudAnalisisRequestDto solicitud,
        AnalisisResultadoJsonDto resultado,
        int consumoTokens,
        CancellationToken cancellationToken,
        Guid? idPreasignado = null)
    {
        string idioma = ComparadorAnalisisService.NormalizarIdioma(solicitud.Idioma);
        bool en = idioma == "en";

        if (string.IsNullOrWhiteSpace(resultado.MatriculaFMI) && !string.IsNullOrWhiteSpace(solicitud.MatriculaFMI))
        {
            resultado.MatriculaFMI = solicitud.MatriculaFMI.Trim();
        }
        resultado.MatriculaFMI = FolioTextoHelper.NormalizarFmi(resultado.MatriculaFMI);

        AnalisisPredialMapper.AplicarClausulasDeterministas(resultado, idioma);

        DateOnly? fechaCertificado = ComparadorAnalisisService.ParsearFechaCertificado(resultado);
        Guid nuevoId = idPreasignado ?? Guid.NewGuid();
        var idsAReemplazar = new List<Guid>();
        bool nuevoEsReemplazado = false;
        Guid? nuevoReemplazadoPorId = null;
        string? resumenDeduplicacion = null;
        bool? coherenciaVerificada = null;
        var discrepanciasCoherencia = new List<string>();

        if (!string.IsNullOrWhiteSpace(resultado.MatriculaFMI))
        {
            List<AnalisisPredial> vigentes = await _repository.ListarVigentesPorFmiAsync(
                resultado.MatriculaFMI, solicitud.EmpresaId, cancellationToken);

            if (vigentes.Count > 0)
            {
                var mismaFecha = new List<AnalisisPredial>();
                var anteriores = new List<AnalisisPredial>();
                var posteriores = new List<AnalisisPredial>();

                foreach (var v in vigentes)
                {
                    if (fechaCertificado.HasValue && v.FechaExpedicionCertificado.HasValue)
                    {
                        if (v.FechaExpedicionCertificado.Value == fechaCertificado.Value)
                            mismaFecha.Add(v);
                        else if (v.FechaExpedicionCertificado.Value < fechaCertificado.Value)
                            anteriores.Add(v);
                        else
                            posteriores.Add(v);
                    }
                    else
                    {
                        anteriores.Add(v);
                    }
                }

                if (posteriores.Count > 0)
                {
                    nuevoEsReemplazado = true;
                    nuevoReemplazadoPorId = posteriores[0].Id;
                    resumenDeduplicacion = en
                        ? $"A newer analysis for FMI {resultado.MatriculaFMI} already exists ({posteriores[0].FechaExpedicionCertificado:yyyy-MM-dd}). This older version was archived."
                        : $"Ya existe un análisis más reciente para el FMI {resultado.MatriculaFMI} ({posteriores[0].FechaExpedicionCertificado:yyyy-MM-dd}). Esta versión anterior quedó archivada.";
                }
                else
                {
                    if (mismaFecha.Count > 0)
                    {
                        var dtosMismaFecha = mismaFecha
                            .Select(m => JsonSerializer.Deserialize<AnalisisResultadoJsonDto>(m.ResultadoJson) ?? new AnalisisResultadoJsonDto())
                            .ToList();

                        ResultadoComparacionCoherencia comp = ComparadorAnalisisService.CompararCoherencia(resultado, dtosMismaFecha, idioma);
                        coherenciaVerificada = comp.EsCoherente;
                        discrepanciasCoherencia = comp.Discrepancias;

                        if (!comp.EsCoherente)
                        {
                            string fechaTxt = fechaCertificado?.ToString("yyyy-MM-dd") ?? string.Empty;
                            string resumenDisc = string.Join(" ", comp.Discrepancias);
                            resultado.Observaciones.Add(en
                                ? $"⚠ Coherence discrepancy vs analysis dated {fechaTxt}: {resumenDisc}"
                                : $"⚠ Inconsistencia de coherencia vs análisis del {fechaTxt}: {resumenDisc}");

                            resultado.AlertasJuridicas.Add(new AlertaJuridicaDto
                            {
                                NivelRiesgo = en ? "Medium" : "Medio",
                                Descripcion = en
                                    ? $"[Coherence] Discrepancies detected across {mismaFecha.Count + 1} analyses of FMI {resultado.MatriculaFMI} with the same date ({fechaTxt}): {resumenDisc}"
                                    : $"[Coherencia] Se detectaron discrepancias entre {mismaFecha.Count + 1} análisis del FMI {resultado.MatriculaFMI} con la misma fecha ({fechaTxt}): {resumenDisc}",
                                Recomendacion = en
                                    ? "Review the conflicting fields against the original SNR certificate."
                                    : "Revisar los campos con discrepancia directamente contra el certificado SNR original."
                            });
                        }

                        idsAReemplazar.AddRange(mismaFecha.Select(m => m.Id));
                        resumenDeduplicacion = comp.EsCoherente
                            ? (en
                                ? $"Coherence verified across {mismaFecha.Count + 1} files for FMI {resultado.MatriculaFMI} (same date): results are consistent."
                                : $"Coherencia verificada entre {mismaFecha.Count + 1} archivos del FMI {resultado.MatriculaFMI} (misma fecha): los resultados son coherentes.")
                            : (en
                                ? $"Coherence check across {mismaFecha.Count + 1} files for FMI {resultado.MatriculaFMI} found {comp.Discrepancias.Count} discrepancy(ies)."
                                : $"Verificación de coherencia entre {mismaFecha.Count + 1} archivos del FMI {resultado.MatriculaFMI} detectó {comp.Discrepancias.Count} discrepancia(s).");
                    }

                    if (anteriores.Count > 0)
                    {
                        var anteriorReciente = anteriores[0];
                        var dtoAnterior = JsonSerializer.Deserialize<AnalisisResultadoJsonDto>(anteriorReciente.ResultadoJson)
                            ?? new AnalisisResultadoJsonDto();

                        var obsCambio = ComparadorAnalisisService.ConstruirObservacionesCambio(
                            resultado, dtoAnterior, anteriorReciente.FechaExpedicionCertificado, fechaCertificado, idioma);

                        foreach (var obs in obsCambio)
                        {
                            if (!resultado.Observaciones.Any(o => string.Equals(o.Trim(), obs.Trim(), StringComparison.OrdinalIgnoreCase)))
                            {
                                resultado.Observaciones.Add(obs);
                            }
                        }

                        idsAReemplazar.AddRange(anteriores.Select(a => a.Id));
                        if (string.IsNullOrWhiteSpace(resumenDeduplicacion))
                        {
                            resumenDeduplicacion = en
                                ? $"Replaced {anteriores.Count} previous version(s) of FMI {resultado.MatriculaFMI} and transferred pertinent observations to this latest analysis."
                                : $"Se reemplazó {anteriores.Count} versión(es) anterior(es) del FMI {resultado.MatriculaFMI} y se trasladaron las observaciones pertinentes al último análisis.";
                        }
                    }
                }
            }
        }

        var model = resultado.ToDomainModel();

        var analisis = new AnalisisPredial
        {
            Id = nuevoId,
            EmpresaId = solicitud.EmpresaId,
            UsuarioId = solicitud.UsuarioId,
            MatriculaFMI = model.MatriculaFMI,
            ORIP = model.ORIP,
            NombrePredio = model.NombrePredio,
            Proposito = solicitud.Proposito,
            TipoDocumento = solicitud.TipoDocumento,
            Viabilidad = model.Viabilidad,
            ResumenEjecutivo = model.ResumenEjecutivo,
            ResultadoJson = JsonSerializer.Serialize(resultado),
            FechaAnalisis = DateTime.UtcNow,
            FechaExpedicionCertificado = fechaCertificado,
            Reemplazado = nuevoEsReemplazado,
            ReemplazadoPorId = nuevoReemplazadoPorId,
            Idioma = idioma,
            ConsumoTokens = consumoTokens
        };

        await _repository.GuardarDeduplicacionAsync(analisis, idsAReemplazar, nuevoId, cancellationToken);

        return new AnalisisPredialResponseDto
        {
            Id = analisis.Id,
            MatriculaFMI = analisis.MatriculaFMI,
            NombrePredio = analisis.NombrePredio,
            ORIP = model.ORIP,
            Departamento = model.Departamento,
            Municipio = model.Municipio,
            CedulaCatastral = model.CedulaCatastral,
            Proposito = analisis.Proposito,
            TipoDocumento = analisis.TipoDocumento,
            NombreTipoDocumento = analisis.TipoDocumento.ObtenerNombre(),
            Viabilidad = analisis.Viabilidad,
            ResumenEjecutivo = analisis.ResumenEjecutivo,
            Resultado = resultado,
            FechaAnalisis = analisis.FechaAnalisis,
            Idioma = idioma,
            FechaExpedicionCertificado = fechaCertificado,
            Reemplazado = nuevoEsReemplazado,
            ResumenDeduplicacion = resumenDeduplicacion,
            CoherenciaVerificada = coherenciaVerificada,
            DiscrepanciasCoherencia = discrepanciasCoherencia
        };
    }

    public async Task<ReporteWordDto> DescargarReporteWordAsync(
        Guid analisisId,
        Guid empresaId,
        CancellationToken cancellationToken = default,
        Guid? usuarioId = null)
    {
        using var scope = _telemetry.BeginScope(analisisId, empresaId);

        DiagnosticoPredialModel model = await ObtenerModeloDominioAsync(analisisId, empresaId, usuarioId, cancellationToken);

        var swWord = Stopwatch.StartNew();
        byte[] bytes = await _diagnosticoWordGeneratorService.GenerarDiagnosticoWordAsync(model, cancellationToken);
        swWord.Stop();
        _telemetry.LogStage("Etapa 4 (Generación DOCX diagnóstico)", swWord.ElapsedMilliseconds, $"{bytes.Length} bytes");

        return new ReporteWordDto
        {
            Archivo = bytes,
            NombreArchivo = ConstruirNombreArchivo(model.MatriculaFMI, analisisId)
        };
    }

    public async Task<ReporteWordDto> DescargarAnexoTractoWordAsync(
        Guid analisisId,
        Guid empresaId,
        CancellationToken cancellationToken = default,
        Guid? usuarioId = null)
    {
        using var scope = _telemetry.BeginScope(analisisId, empresaId);

        DiagnosticoPredialModel model = await ObtenerModeloDominioAsync(analisisId, empresaId, usuarioId, cancellationToken);

        var swAnexo = Stopwatch.StartNew();
        byte[] bytes = await _diagnosticoWordGeneratorService.GenerarAnexoTractoWordAsync(model, cancellationToken);
        swAnexo.Stop();
        _telemetry.LogStage("Etapa 4 (Generación DOCX anexo tracto)", swAnexo.ElapsedMilliseconds, $"{bytes.Length} bytes");

        return new ReporteWordDto
        {
            Archivo = bytes,
            NombreArchivo = ConstruirNombreAnexo(model.MatriculaFMI, analisisId)
        };
    }

    public async Task<List<AnalisisHistorialItemDto>> ObtenerHistorialAsync(
        Guid usuarioId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        return await _repository.ObtenerHistorialPorUsuarioAsync(usuarioId, page, pageSize, cancellationToken);
    }

    public async Task<AnalisisPredialResponseDto?> ObtenerDetallePorIdAsync(
        Guid analisisId,
        Guid empresaId,
        CancellationToken cancellationToken = default,
        Guid? usuarioId = null)
    {
        AnalisisPredial? analisis = await _repository.ObtenerPorIdAsync(analisisId, cancellationToken);
        if (analisis is null || !await TieneAccesoAsync(analisis, empresaId, usuarioId, cancellationToken))
        {
            return null;
        }

        string idioma = ComparadorAnalisisService.NormalizarIdioma(analisis.Idioma);
        var dto = JsonSerializer.Deserialize<AnalisisResultadoJsonDto>(analisis.ResultadoJson)
            ?? new AnalisisResultadoJsonDto();
        AnalisisPredialMapper.AplicarClausulasDeterministas(dto, idioma);
        var model = dto.ToDomainModel();

        return new AnalisisPredialResponseDto
        {
            Id = analisis.Id,
            MatriculaFMI = analisis.MatriculaFMI,
            NombrePredio = analisis.NombrePredio,
            ORIP = model.ORIP,
            Departamento = model.Departamento,
            Municipio = model.Municipio,
            CedulaCatastral = model.CedulaCatastral,
            Proposito = analisis.Proposito,
            TipoDocumento = analisis.TipoDocumento,
            NombreTipoDocumento = analisis.TipoDocumento.ObtenerNombre(),
            Viabilidad = analisis.Viabilidad,
            ResumenEjecutivo = analisis.ResumenEjecutivo,
            Resultado = dto,
            FechaAnalisis = analisis.FechaAnalisis,
            Idioma = idioma,
            FechaExpedicionCertificado = analisis.FechaExpedicionCertificado,
            Reemplazado = analisis.Reemplazado
        };
    }

    public async Task EnviarReportePorCorreoAsync(Guid analisisId, Guid empresaId, string destinatario, CancellationToken cancellationToken = default, Guid? usuarioId = null)
    {
        using var scope = _telemetry.BeginScope(analisisId, empresaId);

        AnalisisPredial? analisis = await _repository.ObtenerPorIdAsync(analisisId, cancellationToken);
        if (analisis is null || !await TieneAccesoAsync(analisis, empresaId, usuarioId, cancellationToken))
        {
            throw new KeyNotFoundException("El análisis predial solicitado no existe.");
        }

        DiagnosticoPredialModel model = ConvertirAModeloDominio(analisis);

        var swWord = Stopwatch.StartNew();
        byte[] bytes = await _diagnosticoWordGeneratorService.GenerarDiagnosticoWordAsync(model, cancellationToken);
        swWord.Stop();
        _telemetry.LogStage("Etapa 4 (Generación DOCX para correo)", swWord.ElapsedMilliseconds, $"{bytes.Length} bytes");

        string nombreArchivo = ConstruirNombreArchivo(model.MatriculaFMI, analisisId);

        bool enviado = await _emailService.EnviarReporteAsync(destinatario, nombreArchivo, bytes, analisis.MatriculaFMI ?? string.Empty, cancellationToken);
        if (!enviado)
        {
            throw new InvalidOperationException("No se pudo enviar el correo. Por favor verifica las credenciales de correo en el servidor o intenta más tarde.");
        }
    }

    private async Task<DiagnosticoPredialModel> ObtenerModeloDominioAsync(Guid analisisId, Guid empresaId, Guid? usuarioId, CancellationToken cancellationToken)
    {
        AnalisisPredial? analisis = await _repository.ObtenerPorIdAsync(analisisId, cancellationToken);

        if (analisis is null || !await TieneAccesoAsync(analisis, empresaId, usuarioId, cancellationToken))
        {
            throw new KeyNotFoundException("El análisis predial solicitado no existe.");
        }

        return ConvertirAModeloDominio(analisis);
    }

    private async Task<bool> TieneAccesoAsync(AnalisisPredial analisis, Guid empresaId, Guid? usuarioId, CancellationToken cancellationToken)
    {
        if (analisis.EmpresaId == empresaId)
        {
            return true;
        }

        return usuarioId.HasValue && await _repository.UsuarioTieneAccesoAsync(analisis.Id, usuarioId.Value, cancellationToken);
    }

    private static async Task<byte[]> LeerBytesPdfAsync(Stream pdfStream, CancellationToken cancellationToken)
    {
        if (pdfStream.CanSeek)
        {
            pdfStream.Position = 0;
        }

        using var ms = new MemoryStream();
        await pdfStream.CopyToAsync(ms, cancellationToken);
        return ms.ToArray();
    }

    private static DiagnosticoPredialModel ConvertirAModeloDominio(AnalisisPredial analisis)
    {
        var dto = JsonSerializer.Deserialize<AnalisisResultadoJsonDto>(analisis.ResultadoJson)
            ?? new AnalisisResultadoJsonDto();

        var model = dto.ToDomainModel();
        model.Idioma = ComparadorAnalisisService.NormalizarIdioma(analisis.Idioma);
        return model;
    }

    private static string ConstruirNombreArchivo(string matriculaFmi, Guid analisisId)
    {
        string fmi = new string((matriculaFmi ?? string.Empty).Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();

        return string.IsNullOrWhiteSpace(fmi)
            ? $"Informe_Juridico_Predial_{analisisId}.docx"
            : $"Informe_Juridico_Predial_FMI_{fmi}.docx";
    }

    private static string ConstruirNombreAnexo(string matriculaFmi, Guid analisisId)
    {
        string fmi = new string((matriculaFmi ?? string.Empty).Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();

        return string.IsNullOrWhiteSpace(fmi)
            ? $"Anexo_Tracto_Sucesivo_{analisisId}.docx"
            : $"Anexo_Tracto_Sucesivo_FMI_{fmi}.docx";
    }
}