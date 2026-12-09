using System.Threading.Channels;
using Aukaria.Application.DTOs.Requests;
using Aukaria.Application.Exceptions;
using Aukaria.Application.Interfaces;
using Aukaria.Application.Services;
using Aukaria.Domain.Entities;
using Aukaria.Domain.Enums;
using Aukaria.Tests.Helpers;
using Xunit;

namespace Aukaria.Tests.UnitTests;

public sealed class AnalisisJobServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"aukaria-job-tests-{Guid.NewGuid():N}");

    private sealed class InMemoryJobRepo : IAnalisisJobRepository
    {
        public List<AnalisisJob> Jobs { get; } = [];

        public Task<AnalisisJob?> ObtenerPorIdAsync(Guid jobId, Guid empresaId, CancellationToken ct = default) =>
            Task.FromResult(Jobs.FirstOrDefault(j => j.Id == jobId && j.EmpresaId == empresaId));

        public Task<AnalisisJob?> ObtenerPorIdInternoAsync(Guid jobId, CancellationToken ct = default) =>
            Task.FromResult(Jobs.FirstOrDefault(j => j.Id == jobId));

        public Task<AnalisisJob?> BuscarExistenteIdempotenteAsync(
            Guid empresaId,
            string sha256Archivo,
            PropositoAnalisis proposito,
            string idioma,
            DateTime desdeUtc,
            CancellationToken ct = default) =>
            Task.FromResult(Jobs.FirstOrDefault(j =>
                j.EmpresaId == empresaId
                && j.Sha256Archivo == sha256Archivo
                && j.Proposito == proposito
                && j.Idioma == idioma
                && ((j.Estado is EstadoAnalisisJob.Pending or EstadoAnalisisJob.Processing)
                    || (j.Estado == EstadoAnalisisJob.Completed && j.UpdatedAt >= desdeUtc))));

        public Task CrearAsync(AnalisisJob job, CancellationToken ct = default)
        {
            Jobs.Add(job);
            return Task.CompletedTask;
        }

        public Task ActualizarProgresoAsync(Guid jobId, EstadoAnalisisJob estado, string etapaActual, int porcentajeProgreso, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task MarcarCompletadoAsync(Guid jobId, Guid analisisPredialId, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task MarcarFallidoAsync(Guid jobId, string errorMensaje, int intentos, bool reencolarComoPending, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task<List<AnalisisJob>> ObtenerJobsPendientesOHuerfanosAsync(TimeSpan umbralHuerfano, CancellationToken ct = default) =>
            Task.FromResult(new List<AnalisisJob>());
    }

    private sealed class SpyJobQueue : IAnalisisJobQueue
    {
        public List<Guid> Encolados { get; } = [];
        private readonly Channel<Guid> _ch = Channel.CreateUnbounded<Guid>();

        public ValueTask EncolarAsync(Guid jobId, CancellationToken ct = default)
        {
            Encolados.Add(jobId);
            return _ch.Writer.WriteAsync(jobId, ct);
        }

        public IAsyncEnumerable<Guid> LeerTodosAsync(CancellationToken ct = default) =>
            _ch.Reader.ReadAllAsync(ct);
    }

    [Fact]
    public async Task EncolarAnalisisAsync_PdfValido_CreaJobPendingYGuardaTemporalYEncola()
    {
        var repo = new InMemoryJobRepo();
        var queue = new SpyJobQueue();
        var svc = new AnalisisJobService(repo, queue, _tempDir);

        byte[] pdfBytes = PdfTestHelper.GenerarPdfMinimoCtl();
        using var stream = new MemoryStream(pdfBytes);

        var solicitud = new SolicitudAnalisisRequestDto
        {
            EmpresaId = Guid.NewGuid(),
            UsuarioId = Guid.NewGuid(),
            Proposito = PropositoAnalisis.CompraVenta,
            TipoDocumento = TipoDocumentoJuridico.CTL,
            Idioma = "es"
        };

        var (jobDto, esNuevo) = await svc.EncolarAnalisisAsync(solicitud, "ctl.pdf", stream);

        Assert.True(esNuevo);
        Assert.False(jobDto.EsDuplicado);
        Assert.Equal(EstadoAnalisisJob.Pending, jobDto.Estado);
        Assert.Single(repo.Jobs);
        Assert.Single(queue.Encolados);
        Assert.Equal(jobDto.JobId, queue.Encolados[0]);
        Assert.True(File.Exists(repo.Jobs[0].RutaArchivoTemporal));
        Assert.Equal(64, repo.Jobs[0].Sha256Archivo.Length);
    }

    [Fact]
    public async Task EncolarAnalisisAsync_MismoArchivoYParametros_RetornaJobIdempotenteSinReencolar()
    {
        var repo = new InMemoryJobRepo();
        var queue = new SpyJobQueue();
        var svc = new AnalisisJobService(repo, queue, _tempDir);

        byte[] pdfBytes = PdfTestHelper.GenerarPdfMinimoCtl();
        var solicitud = new SolicitudAnalisisRequestDto
        {
            EmpresaId = Guid.NewGuid(),
            UsuarioId = Guid.NewGuid(),
            Proposito = PropositoAnalisis.CompraVenta,
            TipoDocumento = TipoDocumentoJuridico.CTL,
            Idioma = "es"
        };

        using var s1 = new MemoryStream(pdfBytes);
        var (primero, esNuevo1) = await svc.EncolarAnalisisAsync(solicitud, "ctl.pdf", s1);

        using var s2 = new MemoryStream(pdfBytes);
        var (segundo, esNuevo2) = await svc.EncolarAnalisisAsync(solicitud, "ctl-copia.pdf", s2);

        Assert.True(esNuevo1);
        Assert.False(esNuevo2);
        Assert.True(segundo.EsDuplicado);
        Assert.Equal(primero.JobId, segundo.JobId);
        Assert.Single(repo.Jobs);
        Assert.Single(queue.Encolados);
        Assert.Single(Directory.GetFiles(_tempDir, "*.pdf"));
    }

    [Fact]
    public async Task EncolarAnalisisAsync_ArchivoSinCabeceraPdf_LanzaPdfInvalidoYNoDejaTemporal()
    {
        var repo = new InMemoryJobRepo();
        var queue = new SpyJobQueue();
        var svc = new AnalisisJobService(repo, queue, _tempDir);

        using var invalido = new MemoryStream(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06 });
        var solicitud = new SolicitudAnalisisRequestDto
        {
            EmpresaId = Guid.NewGuid(),
            UsuarioId = Guid.NewGuid(),
            Proposito = PropositoAnalisis.CompraVenta
        };

        await Assert.ThrowsAsync<PdfInvalidoException>(() =>
            svc.EncolarAnalisisAsync(solicitud, "falso.pdf", invalido));

        Assert.Empty(repo.Jobs);
        Assert.Empty(queue.Encolados);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.pdf"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignora errores de limpieza
        }
    }
}
