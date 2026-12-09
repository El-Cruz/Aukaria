using System.Buffers;
using System.Security.Cryptography;
using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.DTOs.Responses;
using Aukaria.Application.Exceptions;
using Aukaria.Application.Interfaces;
using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;

namespace Aukaria.Application.Services;

public sealed class AnalisisJobService : IAnalisisJobService
{
    private static readonly byte[] FirmaPdf = "%PDF-"u8.ToArray();

    private readonly IAnalisisJobRepository _jobRepository;
    private readonly IAnalisisJobQueue _jobQueue;
    private readonly string _directorioTemporal;

    public AnalisisJobService(
        IAnalisisJobRepository jobRepository,
        IAnalisisJobQueue jobQueue,
        string? directorioTemporal = null)
    {
        _jobRepository = jobRepository;
        _jobQueue = jobQueue;
        _directorioTemporal = string.IsNullOrWhiteSpace(directorioTemporal)
            ? Path.Combine(Path.GetTempPath(), "aukaria-jobs")
            : directorioTemporal;
    }

    public async Task<(AnalisisJobResponseDto Job, bool EsNuevo)> EncolarAnalisisAsync(
        SolicitudAnalisisRequestDto solicitud,
        string nombreArchivo,
        Stream pdfStream,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(_directorioTemporal);

        Guid jobId = Guid.NewGuid();
        string rutaTemporal = Path.Combine(_directorioTemporal, $"{jobId}.pdf");
        string sha256;

        try
        {
            sha256 = await GuardarYCalcularSha256Async(pdfStream, rutaTemporal, ct);
        }
        catch
        {
            IntentarEliminarArchivo(rutaTemporal);
            throw;
        }

        string idioma = ComparadorAnalisisService.NormalizarIdioma(solicitud.Idioma);
        DateTime desdeUtc = DateTime.UtcNow.AddHours(-24);

        AnalisisJob? existente = await _jobRepository.BuscarExistenteIdempotenteAsync(
            solicitud.EmpresaId,
            sha256,
            solicitud.Proposito,
            idioma,
            desdeUtc,
            ct);

        if (existente is not null)
        {
            IntentarEliminarArchivo(rutaTemporal);
            return (MapearDto(existente, esDuplicado: true), false);
        }

        DateTime ahora = DateTime.UtcNow;
        var nuevoJob = new AnalisisJob
        {
            Id = jobId,
            EmpresaId = solicitud.EmpresaId,
            UsuarioId = solicitud.UsuarioId,
            Sha256Archivo = sha256,
            NombreArchivo = string.IsNullOrWhiteSpace(nombreArchivo) ? "documento.pdf" : Path.GetFileName(nombreArchivo),
            MatriculaFMI = solicitud.MatriculaFMI?.Trim() ?? string.Empty,
            TipoDocumento = solicitud.TipoDocumento,
            Proposito = solicitud.Proposito,
            Idioma = idioma,
            Estado = EstadoAnalisisJob.Pending,
            EtapaActual = "EnCola",
            PorcentajeProgreso = 0,
            RutaArchivoTemporal = rutaTemporal,
            Intentos = 0,
            CreatedAt = ahora,
            UpdatedAt = ahora
        };

        try
        {
            await _jobRepository.CrearAsync(nuevoJob, ct);
            await _jobQueue.EncolarAsync(nuevoJob.Id, ct);
        }
        catch
        {
            IntentarEliminarArchivo(rutaTemporal);
            throw;
        }

        return (MapearDto(nuevoJob, esDuplicado: false), true);
    }

    public async Task<AnalisisJobResponseDto?> ObtenerEstadoAsync(
        Guid jobId,
        Guid empresaId,
        CancellationToken ct = default)
    {
        AnalisisJob? job = await _jobRepository.ObtenerPorIdAsync(jobId, empresaId, ct);
        return job is null ? null : MapearDto(job, esDuplicado: false);
    }

    private static async Task<string> GuardarYCalcularSha256Async(Stream pdfStream, string rutaDestino, CancellationToken ct)
    {
        if (pdfStream.CanSeek)
        {
            pdfStream.Position = 0;
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var fs = new FileStream(
                rutaDestino,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            byte[] cabecera = new byte[FirmaPdf.Length];
            int bytesCabecera = 0;

            int leidos;
            while ((leidos = await pdfStream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)) > 0)
            {
                if (bytesCabecera < FirmaPdf.Length)
                {
                    int faltantes = Math.Min(FirmaPdf.Length - bytesCabecera, leidos);
                    Array.Copy(buffer, 0, cabecera, bytesCabecera, faltantes);
                    bytesCabecera += faltantes;

                    if (bytesCabecera == FirmaPdf.Length && !cabecera.AsSpan().SequenceEqual(FirmaPdf))
                    {
                        throw new PdfInvalidoException("El archivo adjuntado no tiene una cabecera PDF válida (%PDF-).");
                    }
                }

                hasher.AppendData(buffer, 0, leidos);
                await fs.WriteAsync(buffer.AsMemory(0, leidos), ct);
            }

            if (bytesCabecera < FirmaPdf.Length || !cabecera.AsSpan().SequenceEqual(FirmaPdf))
            {
                throw new PdfInvalidoException("El archivo adjuntado no tiene una cabecera PDF válida (%PDF-).");
            }

            await fs.FlushAsync(ct);
            return Convert.ToHexStringLower(hasher.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void IntentarEliminarArchivo(string ruta)
    {
        try
        {
            if (File.Exists(ruta))
            {
                File.Delete(ruta);
            }
        }
        catch
        {
            // Ignora errores de limpieza de archivo temporal
        }
    }

    private static AnalisisJobResponseDto MapearDto(AnalisisJob job, bool esDuplicado)
    {
        return new AnalisisJobResponseDto
        {
            JobId = job.Id,
            Estado = job.Estado,
            EtapaActual = job.EtapaActual,
            PorcentajeProgreso = job.PorcentajeProgreso,
            AnalisisPredialId = job.AnalisisPredialId,
            ErrorMensaje = job.ErrorMensaje,
            EsDuplicado = esDuplicado,
            CreatedAt = job.CreatedAt,
            UpdatedAt = job.UpdatedAt
        };
    }
}
